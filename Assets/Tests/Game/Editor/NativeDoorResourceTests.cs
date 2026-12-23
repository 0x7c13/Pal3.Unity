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
    public sealed class NativeDoorResourceTests
    {
        [Test]
        public void AllStatefulDoorsHaveActualNativeModelBoundsAndNavigationResources()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                int scenes = 0;
                int allDoors = 0;
                int stateful = 0;
                int cvd = 0;
                int pol = 0;
                var dependent = new List<string>();
                foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(reader, 936);
                    scenes++;
                    allDoors += scn.ObjectInfos.Count(info => info.Type == SceneObjectType.Door);
                    ScnObjectInfo[] candidates = scn.ObjectInfos.Where(info =>
                        info.Type == SceneObjectType.Door && info.GetParameterValue(1) != 0f).ToArray();
                    if (candidates.Length == 0)
                        continue;
                    NavFile nav = ReadNav(files, scn);
                    NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scn, nav, files, 936);
                    foreach (ScnObjectInfo info in candidates)
                    {
                        string key = $"{scn.SceneInfo.CityName}/{scn.SceneInfo.SceneName} id{info.Id}".ToLowerInvariant();
                        var door = new DoorObject(info, scn.SceneInfo);
                        Assert.That(info.Parameters[1], Is.EqualTo(1), key);
                        Assert.That(info.Parameters[2], Is.EqualTo(1), key);
                        Assert.That(info.LayerIndex, Is.LessThan(nav.Layers.Length), key);
                        string modelPath = door.ModelFileVirtualPath;
                        Assert.That(files.FileExists(modelPath), Is.True, key + " " + modelPath);
                        NativeMinimapObjectMap.NativeObb box = ReadBounds(files, door);
                        Assert.That(IsFiniteNonnegative(box.Size.x) && IsFiniteNonnegative(box.Size.y) &&
                            IsFiniteNonnegative(box.Size.z), Is.True, key);
                        Assert.That(map.UnsupportedObjectIds.Contains(info.Id), Is.False, key);
                        if (door.ModelType == SceneObjectModelType.CvdModel)
                            cvd++;
                        else if (door.ModelType == SceneObjectModelType.PolModel)
                            pol++;
                        else
                            Assert.Fail(key + " unexpected model type " + door.ModelType);
                        if (!string.IsNullOrEmpty(info.DependentSceneName) && info.DependentObjectId != byte.MaxValue)
                            dependent.Add(key);
                        stateful++;
                        TestContext.Progress.WriteLine($"NativeDoors resource: {key}; model={modelPath}; " +
                            $"bounds={box.Size}; layer={info.LayerIndex}; ownerCells={OwnedCells(map, nav, Array.IndexOf(scn.ObjectInfos, info)).Count}");
                    }
                }
                Assert.That(scenes, Is.EqualTo(367));
                Assert.That(allDoors, Is.EqualTo(483));
                Assert.That(stateful, Is.EqualTo(55));
                Assert.That(cvd, Is.EqualTo(38));
                Assert.That(pol, Is.EqualTo(17));
                Assert.That(dependent, Is.EquivalentTo(new[] { "m19/2 id9", "m19/2 id10", "m19/2 id11", "m19/2 id14" }));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void EveryAuthoredDoorUsesNativeCreateCangoThroughProductionCapture()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                int doors = 0;
                int nonStateful = 0;
                foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(reader, 936);
                    foreach (ScnObjectInfo info in scn.ObjectInfos.Where(info => info.Type == SceneObjectType.Door))
                    {
                        var door = new DoorObject(info, scn.SceneInfo);
                        bool expected = info.GetParameterValue(2) <= 0f;
                        string key = $"{scn.SceneInfo.CityName}/{scn.SceneInfo.SceneName} id{info.Id}";
                        Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(door), Is.EqualTo(expected), key);
                        Assert.That(NativeMinimapObjectMap.Capture(door, info).NonBlocking, Is.EqualTo(expected), key);
                        doors++;
                        if (info.GetParameterValue(1) == 0f)
                            nonStateful++;
                    }
                }
                Assert.That(doors, Is.EqualTo(483));
                Assert.That(nonStateful, Is.EqualTo(428));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [TestCase(9, 50, 30)]
        [TestCase(10, 48, 32)]
        // Doors 11 and 14 are tilted before they turn. Their OBBs also cover
        // fixed NAV obstacles, which stay blocked when the doors open.
        [TestCase(11, 33, 18)]
        [TestCase(14, 40, 28)]
        public void DependentDoorRestoredCangoFlowsThroughProductionCaptureWithoutRepainting(
            int id, int expectedOwnerCells, int expectedOpenCells)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile scn = ReadScene(files, "m19", "2");
                NavFile nav = ReadNav(files, scn);
                int index = Array.FindIndex(scn.ObjectInfos, info => info.Id == id);
                ScnObjectInfo authored = scn.ObjectInfos[index];
                var door = new DoorObject(authored, scn.SceneInfo) { IsActivated = true };
                NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scn, nav, files, 936,
                    i => i == index ? NativeMinimapObjectMap.Capture(door, authored) : Authored(scn.ObjectInfos[i]));
                int[] grid = Grid(map, nav);
                List<Vector2Int> cells = OwnedCells(map, nav, index);
                Assert.That(cells.Count, Is.EqualTo(expectedOwnerCells));
                Assert.That(CountPassable(map, nav, authored.LayerIndex, cells), Is.Zero,
                    "No saved record leaves the authored state closed; this fixture does not execute fresh binding.");
                NativeMinimapObjectMap.NativeObb raw = ReadBounds(files, door);
                Matrix4x4 transform = Matrix4x4.Translate(new Vector3(authored.GameBoxPosition.X,
                    authored.GameBoxPosition.Y, authored.GameBoxPosition.Z)) * NativeMinimapObjectMap.NativeRotation(authored) * raw.Transform;
                // The native parallel-plane branch can reject a world-vertical
                // ray after this model's raw OBB rotation. Use a nonparallel ray
                // through the raw local center to isolate state/cango changes.
                Vector3 localDirection = new Vector3(1f, 2f, 3f).normalized;
                Vector3 nativeOrigin = transform.MultiplyPoint3x4(-localDirection * (raw.Size.magnitude + 24f));
                Vector3 nativeDirection = transform.MultiplyVector(localDirection);
                var ray = new Ray(new GameBoxVector3(nativeOrigin.x, nativeOrigin.y, nativeOrigin.z).ToUnityPosition(),
                    new GameBoxVector3(nativeDirection.x, nativeDirection.y, nativeDirection.z).ToUnityPosition());
                Assert.That(map.TryGetInvestigationRayHit(id, ray, out Vector3 initialCenter), Is.True);
                float initialHeight = map.GetGroundHeight(authored.LayerIndex, CellPosition(nav, authored.LayerIndex, cells[0]));

                foreach (bool? completed in new bool?[] { false, true, null })
                {
                    foreach (byte ownSwitch in new byte[] { 0, 1 })
                    {
                        // Each scene load creates a new native-default object before
                        // copying Info and restoring its own record. Reuse only the
                        // map to detect accidental writes from query state changes;
                        // never inherit cango from the preceding matrix case.
                        ScnObjectInfo restoredInfo = authored;
                        restoredInfo.SwitchState = ownSwitch;
                        door = new DoorObject(restoredInfo, scn.SceneInfo) { IsActivated = true };
                        door.RestoreNativeDoorState(new SceneObjectStateOverride
                        {
                            InteractionAnimationCompleted = completed,
                            DoorNonBlocking = completed.HasValue ? false : null,
                        });
                        bool expectedOpen = completed ?? ownSwitch != 0;
                        Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(door), Is.EqualTo(expectedOpen));
                        Assert.That(NativeMinimapObjectMap.Capture(door, authored).NonBlocking, Is.EqualTo(expectedOpen));
                        map.Refresh();
                        CollectionAssert.AreEqual(grid, Grid(map, nav));
                        Assert.That(CountPassable(map, nav, authored.LayerIndex, cells),
                            Is.EqualTo(expectedOpen ? expectedOpenCells : 0), $"completed={completed}, ownSwitch={ownSwitch}");
                        Assert.That(map.TryGetInvestigationRayHit(id, ray, out Vector3 currentCenter), Is.True);
                        Assert.That(currentCenter, Is.EqualTo(initialCenter));
                        Assert.That(map.GetGroundHeight(authored.LayerIndex, CellPosition(nav, authored.LayerIndex, cells[0])),
                            Is.EqualTo(initialHeight));
                        door.IsActivated = false;
                        map.Refresh();
                        Assert.That(map.TryGetInvestigationRayHit(id, ray, out _), Is.False);
                        Assert.That(CountPassable(map, nav, authored.LayerIndex, cells), Is.EqualTo(expectedOpenCells));
                        CollectionAssert.AreEqual(grid, Grid(map, nav));
                        door.IsActivated = true;
                        map.Refresh();
                        CollectionAssert.AreEqual(grid, Grid(map, nav));
                        Assert.That(CountPassable(map, nav, authored.LayerIndex, cells),
                            Is.EqualTo(expectedOpen ? expectedOpenCells : 0));
                        Assert.That(door.ObjectInfo.SwitchState, Is.EqualTo(ownSwitch),
                            "Native completed/cango restoration cannot invent a write to own Info.switch.");
                    }
                }
                Assert.That(scn.ObjectInfos[index].SwitchState, Is.Zero);
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void ActualPolDoorVisibilityAndSwitchChangesCannotRepaintAControlledLaterOwner()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile authored = ReadScene(files, "m10", "1");
                NavFile nav = ReadNav(files, authored);
                int index = Array.FindIndex(authored.ObjectInfos, info => info.Id == 1);
                ScnObjectInfo info = authored.ObjectInfos[index];
                var door = new DoorObject(info, authored.SceneInfo) { IsActivated = true };
                Assert.That(door.ModelType, Is.EqualTo(SceneObjectModelType.PolModel));
                NativeMinimapObjectMap originalMap = NativeMinimapObjectMap.FromAuthoredScene(authored, nav, files, 936);
                List<Vector2Int> originalCells = OwnedCells(originalMap, nav, index);
                Assert.That(originalCells.Count, Is.EqualTo(96));
                Vector2Int covered = originalCells.First(cell =>
                    nav.Layers[info.LayerIndex].Tiles[cell.x + cell.y * nav.Layers[info.LayerIndex].Width].DistanceToNearestObstacle > 1);
                // The real installed POL/NAV are unchanged. Append one explicitly
                // controlled allocation to exercise overwrite history; this is
                // not a claim that this extra object exists in the authored SCN.
                var later = new ScnObjectInfo
                {
                    Id = 254,
                    Name = string.Empty,
                    Type = SceneObjectType.AutoTrigger,
                    InitActive = 1,
                    Times = 255,
                    LayerIndex = info.LayerIndex,
                    Parameters = new int[6],
                    TileMapTriggerRect = new GameBoxRect(covered.x, covered.y, covered.x + 1, covered.y + 1),
                };
                Assert.That(authored.ObjectInfos.Any(item => item.Id == later.Id), Is.False);
                var scene = new ScnFile(authored.SceneInfo, authored.NpcInfos, authored.ObjectInfos.Concat(new[] { later }).ToArray());
                int last = scene.ObjectInfos.Length - 1;
                NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scene, nav, files, 936,
                    i => i == index ? NativeMinimapObjectMap.Capture(door, info) : Authored(scene.ObjectInfos[i]));
                Assert.That(map.GetOwner(info.LayerIndex, covered.x, covered.y), Is.EqualTo(last));
                Vector2Int visibleDoorCell = originalCells.First(cell =>
                    map.GetOwner(info.LayerIndex, cell.x, cell.y) == index &&
                    nav.Layers[info.LayerIndex].Tiles[cell.x + cell.y * nav.Layers[info.LayerIndex].Width].DistanceToNearestObstacle > 1);
                int[] grid = Grid(map, nav);
                foreach (bool active in new[] { false, true, false, true })
                {
                    door.IsActivated = active;
                    var updatedInfo = door.ObjectInfo;
                    updatedInfo.SwitchState = active ? (byte)0 : (byte)1;
                    door.ObjectInfo = updatedInfo;
                    map.Refresh();
                    CollectionAssert.AreEqual(grid, Grid(map, nav));
                    Assert.That(map.CanGoMovementTile(info.LayerIndex, covered.x, covered.y, 3), Is.False,
                        "The controlled later active allocation must survive the POL visibility toggle.");
                    Assert.That(map.CanGoMovementTile(info.LayerIndex, visibleDoorCell.x, visibleDoorCell.y, 3), Is.EqualTo(!active));
                    Assert.That(map.CanGoMovementTile(info.LayerIndex, visibleDoorCell.x, visibleDoorCell.y, 1), Is.False);
                }
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static bool IsFiniteNonnegative(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= 0f;

        private static NativeMinimapObjectMap.ObjectSnapshot Authored(ScnObjectInfo info) => new(info,
            info.InitActive != 0, new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z),
            NativeMinimapObjectMap.NativeRotation(info));

        private static List<Vector2Int> OwnedCells(NativeMinimapObjectMap map, NavFile nav, int index)
        {
            var cells = new List<Vector2Int>();
            for (int layer = 0; layer < nav.Layers.Length; layer++)
                for (int y = 0; y < nav.Layers[layer].Height; y++)
                    for (int x = 0; x < nav.Layers[layer].Width; x++)
                        if (map.GetOwner(layer, x, y) == index)
                            cells.Add(new Vector2Int(x, y));
            return cells;
        }

        private static int CountPassable(NativeMinimapObjectMap map, NavFile nav, int layer, IEnumerable<Vector2Int> cells) =>
            cells.Count(point => map.CanGoMovementTile(layer, point.x, point.y,
                nav.Layers[layer].Tiles[point.x + point.y * nav.Layers[layer].Width].DistanceToNearestObstacle));

        private static Vector3 CellPosition(NavFile nav, int layer, Vector2Int cell) => new GameBoxVector3(
            nav.Layers[layer].GameBoxMinWorldPosition.X + cell.x * 12f + 6f, 0f,
            nav.Layers[layer].GameBoxMinWorldPosition.Z + cell.y * 12f + 6f).ToUnityPosition();

        private static int[] Grid(NativeMinimapObjectMap map, NavFile nav)
        {
            var result = new List<int>();
            for (int layer = 0; layer < nav.Layers.Length; layer++)
                for (int y = 0; y < nav.Layers[layer].Height; y++)
                    for (int x = 0; x < nav.Layers[layer].Width; x++)
                        result.Add(map.GetOwner(layer, x, y));
            return result.ToArray();
        }

        private static NativeMinimapObjectMap.NativeObb ReadBounds(CpkFileSystem files, DoorObject door)
        {
            byte[] bytes = files.ReadAllBytes(door.ModelFileVirtualPath);
            using var reader = new SafeBinaryReader(bytes);
            NativeMinimapObjectMap.NativeObb? bounds = door.ModelType switch
            {
                SceneObjectModelType.CvdModel => NativeMinimapObjectMap.FromCvd(new CvdFileReader().Read(reader, 936), bytes),
                SceneObjectModelType.PolModel => NativeMinimapObjectMap.FromPol(new PolFileReader().Read(reader, 936)),
                _ => null,
            };
            Assert.That(bounds.HasValue, Is.True, door.ModelFileVirtualPath);
            return bounds.Value;
        }

        private static ScnFile ReadScene(CpkFileSystem files, string city, string scene)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath(city, scene)));
            return new ScnFileReader().Read(reader, 936);
        }

        private static NavFile ReadNav(CpkFileSystem files, ScnFile scn)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(
                FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model)));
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
            foreach (string archive in Directory.EnumerateFiles(Path.Combine(root, "scene"))
                .Where(path => path.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                files.Mount(Path.GetRelativePath(root, archive), 936);
            return files;
        }
    }
}
#endif
