// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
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
    using Core.DataReader.Cvd;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using Engine.Extensions;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    [Category("LocalGameData")]
    public sealed class NativeRoadResourceTests
    {
        [Test]
        public void AllAuthoredRoadsHaveActualBoundsNavigationAndProductionCreateCango()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                int scenes = 0;
                int roads = 0;
                int pol = 0;
                int cvd = 0;
                int writers = 0;
                int initiallyBlocked = 0;
                int zeroDistanceCvd = 0;
                int upper = 0;
                foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(reader, 936);
                    ScnObjectInfo[] candidates = scn.ObjectInfos.Where(info => info.Type == SceneObjectType.RoadElevatorOrBlocker).ToArray();
                    if (candidates.Length == 0)
                        continue;
                    scenes++;
                    NavFile nav = ReadNav(files, scn);
                    NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scn, nav, files, 936);
                    foreach (ScnObjectInfo info in candidates)
                    {
                        var road = new RoadElevatorOrBlockerObject(info, scn.SceneInfo);
                        string key = $"{scn.SceneInfo.CityName}/{scn.SceneInfo.SceneName} id{info.Id}";
                        Assert.That(info.LayerIndex, Is.LessThan(nav.Layers.Length), key);
                        Assert.That(files.FileExists(road.ModelFileVirtualPath), Is.True, key);
                        NativeMinimapObjectMap.NativeObb bounds = ReadBounds(files, road);
                        Assert.That(new[] { bounds.Size.x, bounds.Size.y, bounds.Size.z }.All(value =>
                            !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f), Is.True, key);
                        Assert.That(map.UnsupportedObjectIds.Contains(info.Id), Is.False, key);
                        Assert.That(OwnedCells(map, nav, Array.FindIndex(scn.ObjectInfos, item => item.Id == info.Id),
                            info.LayerIndex), Is.Not.Empty, key);
                        bool nativeCango = info.GetParameterValue(5) > 0f;
                        Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(road), Is.EqualTo(nativeCango), key);
                        Assert.That(NativeMinimapObjectMap.Capture(road, info).NonBlocking, Is.EqualTo(nativeCango), key);
                        Assert.That(NativeMinimapObjectMap.Capture(road, info).InteractionCount, Is.Zero, key);
                        Assert.That(info.IsNonBlocking, Is.EqualTo(1), "The raw serialized bit is not the native Create rule: " + key);
                        if (!nativeCango)
                            initiallyBlocked++;
                        if (info.Parameters[4] > 0)
                            writers++;
                        if (info.LayerIndex == 1)
                            upper++;
                        if (road.ModelType == SceneObjectModelType.PolModel)
                            pol++;
                        else
                        {
                            Assert.That(road.ModelType, Is.EqualTo(SceneObjectModelType.CvdModel), key);
                            cvd++;
                            if (info.GetParameterValue(2) == 0f)
                                zeroDistanceCvd++;
                        }
                        roads++;
                        TestContext.Progress.WriteLine($"NativeRoad resource: {key}; model={road.ModelFileVirtualPath}; " +
                            $"bounds={bounds.Size}; layer={info.LayerIndex}; cango={nativeCango}; p4={info.GetParameterValue(4)}");
                    }
                }
                Assert.That(scenes, Is.EqualTo(8));
                Assert.That(roads, Is.EqualTo(63));
                Assert.That(pol, Is.EqualTo(45));
                Assert.That(cvd, Is.EqualTo(18));
                Assert.That(writers, Is.EqualTo(19));
                Assert.That(roads - writers, Is.EqualTo(44));
                Assert.That(initiallyBlocked, Is.EqualTo(8));
                Assert.That(zeroDistanceCvd, Is.EqualTo(6));
                Assert.That(upper, Is.EqualTo(6));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [TestCase("m06", "2", 1)]
        [TestCase("m06", "2", 44)]
        [TestCase("m18", "1", 1)]
        [TestCase("m18", "2", 14)]
        [TestCase("m17", "4", 8)]
        [TestCase("m05", "3", 4)]
        [TestCase("m21", "1", 17)]
        public void ActualRoadMetadataUsesProductionCaptureForAllCountBitsCangoAndHiddenQueries(string city, string scene, int id)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile scn = ReadScene(files, city, scene);
                NavFile nav = ReadNav(files, scn);
                int index = Array.FindIndex(scn.ObjectInfos, info => info.Id == id);
                ScnObjectInfo authored = scn.ObjectInfos[index];
                var road = new RoadElevatorOrBlockerObject(authored, scn.SceneInfo) { IsActivated = true };
                NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scn, nav, files, 936,
                    i => i == index ? NativeMinimapObjectMap.Capture(road, authored) : Authored(scn.ObjectInfos[i]));
                List<Vector2Int> cells = OwnedCells(map, nav, index, authored.LayerIndex);
                Assert.That(cells, Is.Not.Empty, "This actual model must own a query cell in its authored layer.");
                Vector2Int point = cells[0];
                NavTile tile = nav.Layers[authored.LayerIndex].Tiles[point.x + point.y * nav.Layers[authored.LayerIndex].Width];
                int[] grid = Grid(map, nav);
                map.BeginNativeObjectPoseUpdate(id);
                foreach (int countBits in new[] { 0, 1, 2, -1, int.MinValue, int.MaxValue })
                {
                    foreach (bool cango in new[] { false, true })
                    {
                        // This is record-metadata restoration, not the typed
                        // OnLoad cango/p5/completed overwrite or an animation run.
                        ScnObjectInfo savedInfo = authored;
                        savedInfo.GameBoxPosition.Y -= 7.25f;
                        road = new RoadElevatorOrBlockerObject(savedInfo, scn.SceneInfo) { IsActivated = true };
                        road.RestoreNativeRoadState(Bundle(countBits, cango));
                        NativeMinimapObjectMap.ObjectSnapshot snapshot = NativeMinimapObjectMap.Capture(road, authored);
                        Assert.That(snapshot.InteractionCount, Is.EqualTo(countBits));
                        Assert.That(snapshot.NonBlocking, Is.EqualTo(cango));
                        map.Refresh();
                        CollectionAssert.AreEqual(grid, Grid(map, nav));
                        float expectedHeight = !cango ? 0f : countBits > 0 && (countBits & 1) != 0
                            ? savedInfo.GameBoxPosition.Y : tile.DistanceToNearestObstacle >= 2 ? tile.GameBoxYPosition : 0f;
                        Assert.That(map.GetGroundHeight(authored.LayerIndex, CellPosition(nav, authored.LayerIndex, point)),
                            Is.EqualTo(expectedHeight / 20f).Within(0.00001f));
                        Assert.That(map.CanGoMovementTile(authored.LayerIndex, point.x, point.y, tile.DistanceToNearestObstacle),
                            Is.EqualTo(tile.DistanceToNearestObstacle > 1 && cango));
                        road.IsActivated = false;
                        map.Refresh();
                        CollectionAssert.AreEqual(grid, Grid(map, nav));
                        Assert.That(map.GetGroundHeight(authored.LayerIndex, CellPosition(nav, authored.LayerIndex, point)),
                            Is.EqualTo(tile.GameBoxYPosition / 20f).Within(0.00001f));
                        Assert.That(map.CanGoMovementTile(authored.LayerIndex, point.x, point.y, tile.DistanceToNearestObstacle),
                            Is.EqualTo(tile.DistanceToNearestObstacle > 1));
                        road.IsActivated = true;
                        map.Refresh();
                        CollectionAssert.AreEqual(grid, Grid(map, nav));
                    }
                }
                map.EndNativeObjectPoseUpdate(id);
                Assert.That(map.Refresh(), Is.False);
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void ActualCvdCurrentPoseClearKeepsItsAuthoredIslandAndErasesALaterAllocation()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile source = ReadScene(files, "m18", "1");
                NavFile nav = ReadNav(files, source);
                ScnObjectInfo authored = source.ObjectInfos.First(info => info.Id == 4);
                var isolated = new ScnFile(source.SceneInfo, Array.Empty<ScnNpcInfo>(), new[] { authored });
                NativeMinimapObjectMap initialMap = NativeMinimapObjectMap.FromAuthoredScene(isolated, nav, files, 936);
                List<Vector2Int> original = OwnedCells(initialMap, nav, 0, authored.LayerIndex);
                Assert.That(original, Is.Not.Empty);
                ScnObjectInfo saved = authored;
                List<Vector2Int> current = null;
                // Deliberately controlled saved X/Z pose on actual NAV/model;
                // native49 motion itself is vertical. Disjoint islands expose
                // accidentally clearing a created/cached pose during OnLoad.
                foreach (float fraction in new[] { .25f, .5f, .75f })
                {
                    NavLayer layer = nav.Layers[authored.LayerIndex];
                    saved.GameBoxPosition.X = layer.GameBoxMinWorldPosition.X + layer.Width * 12f * fraction;
                    saved.GameBoxPosition.Z = layer.GameBoxMinWorldPosition.Z + layer.Height * 12f * fraction;
                    var candidate = new ScnFile(source.SceneInfo, Array.Empty<ScnNpcInfo>(), new[] { saved });
                    NativeMinimapObjectMap candidateMap = NativeMinimapObjectMap.FromAuthoredScene(candidate, nav, files, 936);
                    current = OwnedCells(candidateMap, nav, 0, authored.LayerIndex);
                    if (current.Count > 0 && !current.Intersect(original).Any())
                        break;
                }
                Assert.That(current, Is.Not.Empty);
                Assert.That(current.Intersect(original), Is.Empty);
                var later = new ScnObjectInfo
                {
                    Id = 254,
                    Type = SceneObjectType.AutoTrigger,
                    Name = string.Empty,
                    InitActive = 1,
                    Times = 255,
                    LayerIndex = authored.LayerIndex,
                    Parameters = new int[6],
                    TileMapTriggerRect = new GameBoxRect(current.Min(point => point.x), current.Min(point => point.y),
                        current.Max(point => point.x), current.Max(point => point.y)),
                };
                var scn = new ScnFile(source.SceneInfo, Array.Empty<ScnNpcInfo>(), new[] { authored, later });
                var road = new RoadElevatorOrBlockerObject(authored, source.SceneInfo) { IsActivated = true };
                NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scn, nav, files, 936,
                    i => i == 0 ? NativeMinimapObjectMap.Capture(road, authored) : Authored(later));
                Assert.That(current.All(point => map.GetOwner(authored.LayerIndex, point.x, point.y) == 1), Is.True);
                map.BeginNativeObjectPoseUpdate(authored.Id);
                road.ObjectInfo = saved;
                road.RestoreNativeRoadState(Bundle(1, true));
                map.WriteNativeRoadFootprint(authored.Id, clear: true, effectiveMapLayer: road.NativeMapLayer);
                Assert.That(original.All(point => map.GetOwner(authored.LayerIndex, point.x, point.y) == 0), Is.True);
                Assert.That(current.All(point => map.GetOwner(authored.LayerIndex, point.x, point.y) == -1), Is.True);
                road.RestoreNativeRoadState(Bundle(1, false));
                map.WriteNativeRoadFootprint(authored.Id, clear: false, effectiveMapLayer: road.NativeMapLayer);
                map.EndNativeObjectPoseUpdate(authored.Id);
                Assert.That(original.All(point => map.GetOwner(authored.LayerIndex, point.x, point.y) == 0), Is.True);
                Assert.That(current.All(point => map.GetOwner(authored.LayerIndex, point.x, point.y) == 0), Is.True);
                Assert.That(map.Refresh(), Is.False);
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void ActualLegacyCountOnlyRoadKeepsItsLivePoseAndDoesNotOptIntoNativeOnLoad()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile scn = ReadScene(files, "m06", "2");
                NavFile nav = ReadNav(files, scn);
                int index = Array.FindIndex(scn.ObjectInfos, info => info.Id == 1);
                ScnObjectInfo authored = scn.ObjectInfos[index];
                GameBoxVector3 legacyPosition = authored.GameBoxPosition;
                legacyPosition.Y -= 200f;
                var legacy = new SceneObjectStateOverride
                {
                    RoadMechanismInteractionCount = 2,
                    SwitchState = 1,
                    GameBoxPosition = legacyPosition,
                };
                Assert.That(NativeScriptObjectRestore.Create(authored, legacy), Is.Null,
                    "An old count/position/switch record does not contain the new native bundle.");
                var road = new RoadElevatorOrBlockerObject(legacy.ApplyOverrides(authored), scn.SceneInfo) { IsActivated = true };
                road.RestoreNativeRoadState(legacy);
                Assert.That(road.HasNativeRoadState, Is.False);
                Assert.That(NativeMinimapObjectMap.Capture(road, authored).InteractionCount, Is.EqualTo(2));
                Assert.That(NativeMinimapObjectMap.Capture(road, authored).Info.GameBoxPosition, Is.EqualTo(legacyPosition));
                NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scn, nav, files, 936,
                    i => i == index ? NativeMinimapObjectMap.Capture(road, authored) : Authored(scn.ObjectInfos[i]));
                Assert.That(OwnedCells(map, nav, index, authored.LayerIndex), Is.Not.Empty);
                Assert.That(map.Refresh(), Is.False);
                Assert.That(scn.ObjectInfos[index].GameBoxPosition, Is.EqualTo(authored.GameBoxPosition));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static SceneObjectStateOverride Bundle(int countBits, bool nonBlocking) => new()
        {
            RoadMechanismInteractionCount = countBits,
            RoadInteractionState = 0,
            RoadNonBlocking = nonBlocking,
            InteractionAnimationCompleted = false,
            ScriptMovementSpecialState = 0,
        };

        private static NativeMinimapObjectMap.ObjectSnapshot Authored(ScnObjectInfo info) => new(info, info.InitActive != 0,
            new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z), NativeMinimapObjectMap.NativeRotation(info));

        private static List<Vector2Int> OwnedCells(NativeMinimapObjectMap map, NavFile nav, int index, int layer)
        {
            var result = new List<Vector2Int>();
            for (int y = 0; y < nav.Layers[layer].Height; y++)
                for (int x = 0; x < nav.Layers[layer].Width; x++)
                    if (map.GetOwner(layer, x, y) == index)
                        result.Add(new Vector2Int(x, y));
            return result;
        }

        private static Vector3 CellPosition(NavFile nav, int layer, Vector2Int point) => new GameBoxVector3(
            nav.Layers[layer].GameBoxMinWorldPosition.X + point.x * 12f + 6f, 0f,
            nav.Layers[layer].GameBoxMinWorldPosition.Z + point.y * 12f + 6f).ToUnityPosition();

        private static int[] Grid(NativeMinimapObjectMap map, NavFile nav)
        {
            var result = new List<int>();
            for (int layer = 0; layer < nav.Layers.Length; layer++)
                for (int y = 0; y < nav.Layers[layer].Height; y++)
                    for (int x = 0; x < nav.Layers[layer].Width; x++)
                        result.Add(map.GetOwner(layer, x, y));
            return result.ToArray();
        }

        private static NativeMinimapObjectMap.NativeObb ReadBounds(CpkFileSystem files, RoadElevatorOrBlockerObject road)
        {
            byte[] bytes = files.ReadAllBytes(road.ModelFileVirtualPath);
            using var reader = new SafeBinaryReader(bytes);
            NativeMinimapObjectMap.NativeObb? bounds = road.ModelType switch
            {
                SceneObjectModelType.CvdModel => NativeMinimapObjectMap.FromCvd(new CvdFileReader().Read(reader, 936), bytes),
                SceneObjectModelType.PolModel => NativeMinimapObjectMap.FromPol(new PolFileReader().Read(reader, 936)),
                _ => null,
            };
            Assert.That(bounds.HasValue, Is.True, road.ModelFileVirtualPath);
            return bounds.Value;
        }

        private static ScnFile ReadScene(CpkFileSystem files, string city, string scene)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath(city, scene)));
            return new ScnFileReader().Read(reader, 936);
        }

        private static NavFile ReadNav(CpkFileSystem files, ScnFile scn)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model)));
            return new NavFileReader().Read(reader, 936);
        }

        private static CpkFileSystem OpenFiles()
        {
            string root = Environment.GetEnvironmentVariable("PAL3A_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/PAL3A");
            if (!Directory.Exists(root))
                Assert.Ignore("Original PAL3A data is required.");
            var hash = new Crc32Hash();
            hash.Init();
            var files = new CpkFileSystem(root, hash, 936);
            files.Mount("basedata/basedata.cpk", 936);
            foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "scene")).Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, path), 936);
            return files;
        }
    }
}
#endif
