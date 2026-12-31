// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using UnityEngine;

    public sealed class GeneralSceneBarrierTests
    {
#if PAL3
        private const string Variant = "PAL3";
#elif PAL3A
        private const string Variant = "PAL3A";
#endif

        [TestCase(23, 61, 0)]
#if PAL3A
        [TestCase(0, 347, 89)]
        [TestCase(0, 138, 3)]
        [TestCase(0, 221, 7)]
        [TestCase(-17, 126, -42)]
#endif
        public void SceneRotationReflectsTheSameAxesAsModelVertices(float pitch, float yaw, float roll)
        {
            var angles = new GameBoxVector3(pitch, yaw, roll);
            var info = new ScnObjectInfo { GameBoxXRotation = pitch, GameBoxYRotation = yaw };
#if PAL3
            Matrix4x4 collision = GamePlay.Pal3SceneNavigationMap.NativeRotation(info);
#elif PAL3A
            info.GameBoxZRotation = roll;
            Matrix4x4 collision = GameSystems.Minimap.NativeMinimapObjectMap.NativeRotation(info);
#endif
            // GameBox uses row vectors. The model stack prepends each rotation
            // after translation, so a local vertex experiences Z, then X, then Y.
            var native = System.Numerics.Matrix4x4.CreateRotationZ(roll * Mathf.Deg2Rad) *
                System.Numerics.Matrix4x4.CreateRotationX(pitch * Mathf.Deg2Rad) *
                System.Numerics.Matrix4x4.CreateRotationY(yaw * Mathf.Deg2Rad);
            foreach (var axis in new[] { System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitZ })
            {
                var expected = System.Numerics.Vector3.Transform(axis, native);
                var actual = angles.ToUnityQuaternion() * new Vector3(-axis.X, axis.Y, axis.Z);
                Assert.That(Vector3.Distance(actual, new Vector3(-expected.X, expected.Y, expected.Z)), Is.LessThan(.00001f));
                var projected = collision.MultiplyVector(new Vector3(axis.X, axis.Y, axis.Z));
                Assert.That(Vector3.Distance(projected, new Vector3(expected.X, expected.Y, expected.Z)), Is.LessThan(.00001f));
            }
        }

        [Test]
        public void StationaryNpcSamplesTheClosestSurfaceOnItsOwnLayerOnly()
        {
            var mesh = new NavMeshData
            {
                GameBoxVertices = new[]
                {
                    new GameBoxVector3(0, -80, 0), new GameBoxVector3(4, -80, 0), new GameBoxVector3(0, -80, 4),
                    new GameBoxVector3(0, 10, 0), new GameBoxVector3(4, 14, 0), new GameBoxVector3(0, 18, 4)
                },
                GameBoxTriangles = new[] { 0, 1, 2, 3, 5, 4 }
            };
            var map = new Tilemap(new NavFile(new NavLayer[2], new[] { mesh, default }));
            Assert.That(map.StationaryNpcHeight(0, new GameBoxVector3(1, 0, 1), 12), Is.EqualTo(13));
            Assert.That(map.StationaryNpcHeight(0, new GameBoxVector3(1, 0, 1), -78), Is.EqualTo(-80));
            Assert.That(map.StationaryNpcHeight(0, new GameBoxVector3(1, -70, 1), 12), Is.EqualTo(-80));
            Assert.That(map.StationaryNpcHeight(0, new GameBoxVector3(4, 0, 4), 12), Is.Zero);
            Assert.That(map.StationaryNpcHeight(1, new GameBoxVector3(1, 9, 1), 12), Is.EqualTo(9));
        }

        [Test]
        public void ScriptApproachesBlockedSceneryOnlyOnReachableUnoccupiedFloor()
        {
            var layer = new NavLayer { Width = 11, Height = 9, Tiles = new NavTile[99] };
            for (int x = 0; x <= 4; x++)
                layer.Tiles[4 * layer.Width + x].DistanceToNearestObstacle = 3;
            // This closer floor is on the far side of the prop.
            layer.Tiles[4 * layer.Width + 9].DistanceToNearestObstacle = 3;
            var map = new Tilemap(new NavFile(new[] { layer }, null));
            var start = new Vector2Int(0, 4);
            var goal = new Vector2Int(7, 4);
            var approach = new Vector2Int(4, 4);
            var actors = new HashSet<Vector2Int>();

            Assert.That(map.FindPathToTilePositionThreadSafe(start, goal, 0, actors), Is.Empty);
            var path = map.FindPathToTilePositionThreadSafe(start, goal, 0, actors, allowNearbyDestination: true);
            Assert.That(path[^1], Is.EqualTo(approach));
            actors.Add(approach);
            Assert.That(map.FindPathToTilePositionThreadSafe(start, goal, 0, actors, allowNearbyDestination: true), Is.Empty);
        }

        [Test]
        public void RotatedSolidOnlyOccupiesTheFloorAtPlayerHeight()
        {
            var layer = new NavLayer { Width = 9, Height = 9, Tiles = new NavTile[81] };
            for (int i = 0; i < layer.Tiles.Length; i++)
                layer.Tiles[i].DistanceToNearestObstacle = 3;
            var map = new Tilemap(new NavFile(new[] { layer }, null));
            var center = new Vector2Int(4, 4);
            var point = map.GetWorldPosition(center, 0);
            var bounds = new Bounds(Vector3.zero, new Vector3(1.6f, 1f, .4f));
            var cells = new HashSet<Vector2Int>();
            map.CollectGeneralBarrierCells(0, point + Vector3.up * 4f, Quaternion.identity, bounds, cells);
            map.CollectGeneralBarrierCells(0, point - Vector3.up * 2f, Quaternion.identity, bounds, cells);
            map.CollectGeneralBarrierCells(0, point + Vector3.up * .35f, Quaternion.identity,
                new Bounds(Vector3.zero, new Vector3(2, .01f, 2)), cells);
            Assert.That(cells, Is.Empty);
            map.CollectGeneralBarrierCells(0, point + Vector3.up, Quaternion.Euler(90, 0, 0),
                new Bounds(Vector3.zero, new Vector3(2f, .2f, 2f)), cells);
            Assert.That(cells, Is.EquivalentTo(new[] { center, center + Vector2Int.left, center + Vector2Int.right }));
            cells.Clear();
            map.CollectGeneralBarrierCells(0, point + Vector3.up * .5f, Quaternion.Euler(0, 90, 0), bounds, cells);
            Assert.That(cells, Is.EquivalentTo(new[] { center, center + Vector2Int.up, center + Vector2Int.down }));
            Assert.That(map.AddConnectedBarriers(0, cells, new()), Is.EquivalentTo(cells));

            // Covering a bank-to-bank strip would create a disconnected pocket.
            for (int y = 0; y < layer.Height; y++)
                cells.Add(new Vector2Int(4, y));
            Assert.That(map.AddConnectedBarriers(0, cells, new()), Is.Empty);
        }

        [TestCase(0, 35, 0)]
        [TestCase(72, 23, 14)]
        [TestCase(0, 42, 90)]
        public void ProjectedSearchIncludesAllRotatedCellsNearTheMapEdge(int pitch, int yaw, int roll)
        {
            var layer = new NavLayer { Width = 13, Height = 11, Tiles = new NavTile[143] };
            for (int i = 0; i < layer.Tiles.Length; i++)
                layer.Tiles[i].DistanceToNearestObstacle = 3;
            var map = new Tilemap(new NavFile(new[] { layer }, null));
            var bounds = new Bounds(new Vector3(.8f, .7f, -.6f), new Vector3(1.1f, 6f, .5f));
            var rotation = Quaternion.Euler(pitch, yaw, roll);
            var position = map.GetWorldPosition(new Vector2Int(1, 4), 0) + new Vector3(.22f, .75f, -.12f) - rotation * bounds.center;
            var cells = new HashSet<Vector2Int>();
            map.CollectGeneralBarrierCells(0, position, rotation, bounds, cells);

            // Reference scan without any horizontal bounds.
            var expected = new HashSet<Vector2Int>();
            var inverse = Quaternion.Inverse(rotation);
            for (int i = 0; i < layer.Tiles.Length; i++)
            {
                var tile = new Vector2Int(i % layer.Width, i / layer.Width);
                var foot = inverse * (map.GetWorldPosition(tile, 0) + Vector3.up * .3f - position);
                if (bounds.Contains(foot) || bounds.IntersectRay(new Ray(foot, inverse * Vector3.up), out float distance) &&
                    distance >= 0f && distance < 1.1f)
                    expected.Add(tile);
            }
            Assert.That(expected, Is.Not.Empty);
            Assert.That(cells, Is.EquivalentTo(expected));
        }

#if PAL3
        [TestCase("m22", "3", 45, "_g.pol")]
#elif PAL3A
        [TestCase("q04", "wn", 18, "_1.pol")]
        [TestCase("q04", "wn", 19, "_2.pol")]
        [TestCase("m19", "1", 1, "_1.pol")]
        [TestCase("m19", "1", 2, "_2.pol")]
        [TestCase("m16", "2", 43, "_a1.pol")]
        [TestCase("m16", "2", 44, "_a1.pol")]
        [TestCase("m16", "2", 45, "_a1.pol")]
#endif
        public void PassableSceneryDoesNotBlockNavigation(string city, string room, int id, string model)
        {
            var info = new ScnObjectInfo { Id = (byte)id, Type = SceneObjectType.General, Name = model, Parameters = new int[6] };
            var scene = new ScnSceneInfo { CityName = city, SceneName = room, Model = room };
            Assert.That(new GeneralSceneObject(info, scene).UsesNavigationBarrier, Is.False);
        }

        [Test, Category("LocalGameData"), Timeout(240000)]
        public void AllInstalledScenesPreserveConnectedFloorsAndReachableExits()
        {
            string root = Environment.GetEnvironmentVariable(Variant + "_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/" + Variant);
            if (!Directory.Exists(root))
                Assert.Ignore("Original " + Variant + " data is required.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            foreach (string archive in Directory.EnumerateFiles(Path.Combine(root, "scene"))
                .Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, archive), 936);
            int scenes = 0;
            int layers = 0;
            int blocked = 0;
            try
            {
                foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    var scn = new ScnFileReader().Read(reader, 936);
                    string navPath = FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model);
#if PAL3A
                    // The unused q01/1 scene record has no NAV in the shipped archive.
                    if (scn.SceneInfo.Is("q01", "1") && !files.FileExists(navPath))
                        continue;
#endif
                    using var navReader = new SafeBinaryReader(files.ReadAllBytes(navPath));
                    var map = new Tilemap(new NavFileReader().Read(navReader, 936));
                    scenes++;
                    var initial = new HashSet<Vector2Int>[map.GetLayerCount()];
                    var combined = new HashSet<Vector2Int>[map.GetLayerCount()];
                    for (int layer = 0; layer < map.GetLayerCount(); layer++)
                    {
                        layers++;
                        var active = new HashSet<Vector2Int>();
                        var all = new HashSet<Vector2Int>();
                        foreach (var info in scn.ObjectInfos)
                        {
                            if (info.LayerIndex != layer || info.Type != SceneObjectType.General)
                                continue;
                            var obj = new GeneralSceneObject(info, scn.SceneInfo);
                            if (!obj.UsesNavigationBarrier)
                                continue;
                            using var model = new SafeBinaryReader(files.ReadAllBytes(obj.ModelFileVirtualPath));
                            var pol = new PolFileReader().Read(model, 936);
                            var bounds = new Bounds(pol.Meshes[0].VertexInfo.GameBoxPositions[0].ToUnityPosition(), Vector3.zero);
                            foreach (var mesh in pol.Meshes)
                            {
                                foreach (var vertex in mesh.VertexInfo.GameBoxPositions)
                                    bounds.Encapsulate(vertex.ToUnityPosition());
                            }
                            var cells = new HashSet<Vector2Int>();
                            map.CollectGeneralBarrierCells(layer, info.GameBoxPosition.ToUnityPosition(), obj.ObjectInfoRotation,
                                bounds, cells, obj.NavigationOpening);
                            all.UnionWith(cells);
                            if (info.InitActive != 0)
                                active.UnionWith(cells);
                        }
                        if (all.Count == 0)
                            continue;
                        string context = path + " layer " + layer;
                        var nav = map.GetLayer(layer);
                        int[] before = LabelFloors(nav, new());
                        initial[layer] = map.AddConnectedBarriers(layer, active, new());
                        combined[layer] = map.AddConnectedBarriers(layer, all, new());
                        CheckConnectivity(nav, before, initial[layer], context);
                        CheckConnectivity(nav, before, combined[layer], context);
                        blocked += combined[layer].Count;
                    }
                    CheckEntrances(map, scn, initial, path);
                    CheckEntrances(map, scn, combined, path);
                }
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
            TestContext.Progress.WriteLine($"{Variant}: {scenes} scenes, {layers} layers, {blocked} occupied cells");
            Assert.That(scenes, Is.GreaterThan(300));
            Assert.That(blocked, Is.GreaterThan(200));
        }

        private static void CheckEntrances(Tilemap map, ScnFile scene, HashSet<Vector2Int>[] blocked, string path)
        {
            if (!blocked.Any(cells => cells is { Count: > 0 }))
                return;

            for (int layer = 0; layer < blocked.Length; layer++)
            {
                var nav = map.GetLayer(layer);
                foreach (var info in scene.ObjectInfos)
                {
                    if (info.LayerIndex != layer || info.TileMapTriggerRect.IsEmpty ||
                        info.Type is not (SceneObjectType.AutoTrigger or SceneObjectType.Door or SceneObjectType.Trap or SceneObjectType.JumpableArea))
                        continue;
                    var rect = info.TileMapTriggerRect;
                    if (blocked[layer]?.Any(tile => rect.IsPointInsideRect(tile.x, tile.y)) == true)
                        Assert.That(Walkable(rect).Any(tile => !blocked[layer].Contains(tile)), Is.True,
                            $"{path} layer {layer} closed {info.Type} #{info.Id}");
                }

                for (int i = 0; i < (nav.Portals?.Length ?? 0); i++)
                {
                    if (!map.HasPortalPair(i))
                        continue;
                    bool hadRoute = false;
                    bool remainsOpen = false;
                    foreach (var tile in Walkable(nav.Portals[i]))
                    {
                        if (!map.TryProjectPortal(layer, map.GetWorldPosition(tile, layer), i, out var landing))
                            continue;
                        hadRoute = true;
                        if (blocked[layer]?.Contains(tile) != true &&
                            blocked[1 - layer]?.Contains(map.GetTilePosition(landing, 1 - layer)) != true)
                        {
                            remainsOpen = true;
                            break;
                        }
                    }
                    Assert.That(!hadRoute || remainsOpen, Is.True, $"{path} layer {layer} closed portal {i}");
                }

                IEnumerable<Vector2Int> Walkable(Core.Primitives.GameBoxRect rect)
                {
                    for (int y = Math.Max(rect.Top, 0); y <= Math.Min(rect.Bottom, nav.Height - 1); y++)
                    {
                        for (int x = Math.Max(rect.Left, 0); x <= Math.Min(rect.Right, nav.Width - 1); x++)
                        {
                            if (nav.Tiles[y * nav.Width + x].IsWalkable())
                                yield return new Vector2Int(x, y);
                        }
                    }
                }
            }
        }

        private static void CheckConnectivity(NavLayer layer, int[] before, HashSet<Vector2Int> blocked, string context)
        {
            if (blocked.Count == 0)
                return;
            int[] after = LabelFloors(layer, blocked);
            var surviving = new Dictionary<int, int>();
            for (int i = 0; i < before.Length; i++)
            {
                if (after[i] == 0)
                    continue;
                if (!surviving.TryAdd(before[i], after[i]) && surviving[before[i]] != after[i])
                    Assert.Fail($"{context} split at ({i % layer.Width},{i / layer.Width})");
            }
            foreach (var tile in blocked)
            {
                int original = before[tile.x + tile.y * layer.Width];
                Assert.That(surviving.ContainsKey(original), Is.True, $"{context} no exit from {tile}");
            }
        }

        // Label the entire NAV independently of the bounded local footprint check.
        private static int[] LabelFloors(NavLayer layer, HashSet<Vector2Int> blocked)
        {
            var labels = new int[layer.Tiles.Length];
            int component = 0;
            var queue = new Queue<int>();
            for (int seed = 0; seed < labels.Length; seed++)
            {
                if (!Open(seed))
                    continue;
                labels[seed] = ++component;
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    int index = queue.Dequeue();
                    if (index % layer.Width > 0)
                        Visit(index, index - 1);
                    if (index % layer.Width + 1 < layer.Width)
                        Visit(index, index + 1);
                    if (index >= layer.Width)
                        Visit(index, index - layer.Width);
                    if (index + layer.Width < labels.Length)
                        Visit(index, index + layer.Width);
                }
            }
            return labels;

            bool Open(int index) => labels[index] == 0 && layer.Tiles[index].IsWalkable() &&
                !blocked.Contains(new Vector2Int(index % layer.Width, index / layer.Width));

            void Visit(int from, int next)
            {
                if (Open(next) && Mathf.Abs(layer.Tiles[next].GameBoxYPosition - layer.Tiles[from].GameBoxYPosition) <= 44f)
                {
                    labels[next] = component;
                    queue.Enqueue(next);
                }
            }
        }
    }
}
