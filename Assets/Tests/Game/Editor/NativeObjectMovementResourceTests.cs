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
    using NUnit.Framework;
    using UnityEngine;
#if PAL3
    using Map = GamePlay.Pal3SceneNavigationMap;
    using Snapshot = GamePlay.Pal3SceneNavigationMap.ObjectSnapshot;
#elif PAL3A
    using Map = GameSystems.Minimap.NativeMinimapObjectMap;
    using Snapshot = GameSystems.Minimap.NativeMinimapObjectMap.ObjectSnapshot;
#endif

    [Category("LocalGameData")]
    public sealed class NativeObjectMovementResourceTests
    {
        [Test]
        public void AllInstalledScenesAuditNativeOwnerResourcesBeyondMazes()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                int scenes = 0;
                int built = 0;
                var types = new Dictionary<SceneType, int>();
                var missingNav = new List<string>();
                var unsupported = new List<string>();
                foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(reader, 936);
                    scenes++;
                    types[scn.SceneInfo.SceneType] = types.GetValueOrDefault(scn.SceneInfo.SceneType) + 1;
                    string scene = $"{scn.SceneInfo.CityName}/{scn.SceneInfo.SceneName}".ToLowerInvariant();
                    string navPath = FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model);
                    if (!files.FileExists(navPath))
                    {
                        missingNav.Add(scene);
                        continue;
                    }
                    using var navReader = new SafeBinaryReader(files.ReadAllBytes(navPath));
                    NavFile nav = new NavFileReader().Read(navReader, 936);
                    Map map = Map.FromAuthoredScene(scn, nav, files, 936);
                    built++;
                    foreach (int id in map.UnsupportedObjectIds)
                    {
                        ScnObjectInfo info = scn.ObjectInfos.First(info => info.Id == id);
                        unsupported.Add($"{scene} id{id} type{(int)info.Type} '{info.Name}' active{info.InitActive}");
                    }
                }
#if PAL3
                Assert.That(scenes, Is.EqualTo(533));
                Assert.That(built, Is.EqualTo(533));
                Assert.That(types[SceneType.OutDoor], Is.EqualTo(40));
                Assert.That(types[SceneType.InDoor], Is.EqualTo(386));
                Assert.That(missingNav, Is.Empty);
                Assert.That(unsupported, Is.Empty, string.Join("\n", unsupported));
#elif PAL3A
                Assert.That(scenes, Is.EqualTo(367));
                Assert.That(built, Is.EqualTo(366));
                Assert.That(types[SceneType.OutDoor], Is.EqualTo(54));
                Assert.That(types[SceneType.InDoor], Is.EqualTo(223));
                Assert.That(missingNav, Is.EquivalentTo(new[] { "q01/1" }),
                    "This archived scene has no installed NAV; constructing its formal Tilemap is already unavailable.");
                Assert.That(unsupported, Is.EquivalentTo(new[]
                {
                    "m02/1 id26 type25 '' active0", "q02/qn08y id4 type25 '' active1", "q02/qn08y id5 type25 '' active1",
                }), "These empty-model records remain explicitly unsupported; this audit must not invent cube bounds.");
#endif
                Assert.That(types[SceneType.Maze], Is.EqualTo(
#if PAL3
                    107
#elif PAL3A
                    90
#endif
                ));
                TestContext.Progress.WriteLine($"Native owner resource audit: scenes={scenes}, built={built}, unsupported={unsupported.Count}");
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

#if PAL3
        [TestCase("q03", "q03", 59, 1000f, 0f, 0f)]
        [TestCase("q13", "n09", 9, 0f, 10f, 0f)]
#elif PAL3A
        [TestCase("q04", "wnn02", 5, -98.6f, 80f, -5f)]
        [TestCase("q04", "wn", 58, 0f, -39f, 0f)]
        [TestCase("q04", "wb", 25, -91f, 130.04f, -22f)]
#endif
        public void AuthoredCityMovementUsesRealModelBoundsForClearAndFill(string city, string scene, int id,
            float x, float y, float z)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath(city, scene)));
                ScnFile scn = new ScnFileReader().Read(reader, 936);
                Assert.That(scn.SceneInfo.SceneType, Is.Not.EqualTo(SceneType.Maze));
                using var navReader = new SafeBinaryReader(files.ReadAllBytes(
                    FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model)));
                NavFile nav = new NavFileReader().Read(navReader, 936);
                Snapshot[] states = scn.ObjectInfos.Select(State).ToArray();
                int index = Array.FindIndex(scn.ObjectInfos, info => info.Id == id);
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                ScnObjectInfo authored = scn.ObjectInfos[index];
                Map map = Map.FromAuthoredScene(scn, nav, files, 936, capture: i => states[i]);
                map.BeginScriptObjectMovement(id);
                Assert.That(CountOwner(map, nav, index), Is.Zero);
                Vector3 start = states[index].Position;
                var offset = new Vector3(x, y, z);
                ScnObjectInfo midway = authored;
                midway.GameBoxPosition = new GameBoxVector3(start.x + x * 0.5f, start.y + y * 0.5f, start.z + z * 0.5f);
                states[index] = State(midway);
                Assert.That(map.Refresh(), Is.True);
                Assert.That(CountOwner(map, nav, index), Is.Zero, "An intermediate controlled pose cannot repaint the clear phase.");
                ScnObjectInfo final = authored;
                final.GameBoxPosition = new GameBoxVector3(start.x + offset.x, start.y + offset.y, start.z + offset.z);
                states[index] = State(final);
                map.EndScriptObjectMovement(id);
                Assert.That(map.UnsupportedObjectIds.Contains(id), Is.False);
#if PAL3
                if (scn.SceneInfo.Is("q03", "q03"))
                    Assert.That(CountOwner(map, nav, index), Is.Zero,
                        "This authored 1000GB move carries the model outside NAV; clipping must leave no owner cells.");
                else
#endif
                Assert.That(CountOwner(map, nav, index), Is.GreaterThan(0), "The installed city's actual native model must fill its endpoint.");
                Assert.That(map.Refresh(), Is.False);
                Assert.That(scn.ObjectInfos[index].GameBoxPosition, Is.EqualTo(authored.GameBoxPosition));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void AuthoredPlatformEndpointTransfersItsActualCarriedModelUsingTheOldInfoProjection()
        {
#if PAL3
            const string city = "m17";
            const string scene = "7";
            const int platformId = 3;
            const int carriedId = 9;
#elif PAL3A
            const string city = "m11";
            const string scene = "4";
            const int platformId = 8;
            const int carriedId = 14;
#endif
            CpkFileSystem files = OpenFiles();
            try
            {
                using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath(city, scene)));
                ScnFile scn = new ScnFileReader().Read(reader, 936);
                using var navReader = new SafeBinaryReader(files.ReadAllBytes(
                    FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model)));
                NavFile nav = new NavFileReader().Read(navReader, 936);
                Snapshot[] states = scn.ObjectInfos.Select(State).ToArray();
                int platformIndex = Array.FindIndex(scn.ObjectInfos, info => info.Id == platformId);
                int carriedIndex = Array.FindIndex(scn.ObjectInfos, info => info.Id == carriedId);
                ScnObjectInfo platform = scn.ObjectInfos[platformIndex];
                ScnObjectInfo carried = scn.ObjectInfos[carriedIndex];
                Assert.That(platform.Parameters[2], Is.EqualTo(carriedId));
                Assert.That(platform.LayerIndex, Is.Zero);
                Assert.That(carried.LayerIndex, Is.Zero);
                Assert.That(nav.Layers.Length, Is.EqualTo(2));
                Map map = Map.FromAuthoredScene(scn, nav, files, 936, capture: i => states[i]);
                map.BeginNativeObjectPoseUpdate(platformId);
                map.BeginNativeObjectPoseUpdate(carriedId);
                platform.LayerIndex = 1;
                Vector3 platformPosition = states[platformIndex].Position;
                platformPosition.y = platform.GetParameterValue(0);
                states[platformIndex] = new Snapshot(platform, true, platformPosition, Map.NativeRotation(platform));
                map.TransferNativeObjectLayer(platformId, 0, 1, 1);
                Vector3 carriedPosition = states[carriedIndex].Position;
                carriedPosition.y = platformPosition.y;
#if PAL3A
                carried.GameBoxPosition.Y = platformPosition.y;
#endif
                states[carriedIndex] = new Snapshot(carried, true, carriedPosition, Map.NativeRotation(carried));
                map.TransferNativeObjectLayer(carriedId, 0, 1, 0);
                carried.LayerIndex = 1;
                states[carriedIndex] = new Snapshot(carried, true, carriedPosition, Map.NativeRotation(carried));
                map.EndNativeObjectPoseUpdate(platformId);
                map.EndNativeObjectPoseUpdate(carriedId);
                Assert.That(CountOwner(map, nav, carriedIndex, 0), Is.Zero);
                Assert.That(CountOwner(map, nav, carriedIndex, 1), Is.GreaterThan(0));
                Assert.That(map.UnsupportedObjectIds.Contains(carriedId), Is.False);
                Assert.That(map.Refresh(), Is.False);
                Assert.That(scn.ObjectInfos[carriedIndex].LayerIndex, Is.Zero);
#if PAL3
                Assert.That(scn.ObjectInfos[carriedIndex].GameBoxPosition.Y, Is.EqualTo(18f).Within(0.001f));
#elif PAL3A
                Assert.That(scn.ObjectInfos[carriedIndex].GameBoxPosition.Y, Is.EqualTo(12f).Within(0.001f));
#endif
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

#if PAL3A
        [TestCase(true, 2)]
        [TestCase(false, 2)]
        [TestCase(true, 0)]
        [TestCase(true, 1)]
        public void DependentPlatformRecordsClearTheirActualPreCopyOwnerMapInTheFullNativeSequence(bool dependencyOpen,
            int savedState)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath("m11", "8")));
                ScnFile scn = new ScnFileReader().Read(reader, 936);
                using var navReader = new SafeBinaryReader(files.ReadAllBytes(
                    FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model)));
                NavFile nav = new NavFileReader().Read(navReader, 936);
                Snapshot[] states = scn.ObjectInfos.Select(State).ToArray();
                Snapshot[] referenceStates = scn.ObjectInfos.Select(State).ToArray();
                Map actual = Map.FromAuthoredScene(scn, nav, files, 936, capture: i => states[i]);
                Map reference = Map.FromAuthoredScene(scn, nav, files, 936, capture: i => referenceStates[i]);
                int[] ids = { 5, 6 };
                int[] effectiveMaps = new int[scn.ObjectInfos.Length];
                int[] referenceMaps = new int[scn.ObjectInfos.Length];
                foreach (int id in ids)
                {
                    int index = Array.FindIndex(scn.ObjectInfos, info => info.Id == id);
                    ScnObjectInfo info = scn.ObjectInfos[index];
                    Assert.That(info.DependentSceneName, Is.EqualTo("9"));
                    Assert.That(info.DependentObjectId, Is.EqualTo(6));
                    Assert.That(info.GetParameterValue(0), Is.EqualTo(99.5f));
                    if (dependencyOpen)
                    {
                        ApplyOpenDependency(actual, states, effectiveMaps, index);
                        ApplyOpenDependency(reference, referenceStates, referenceMaps, index);
                    }
                }
                foreach (int id in ids)
                {
                    int index = Array.FindIndex(scn.ObjectInfos, info => info.Id == id);
                    actual.BeginNativeObjectPoseUpdate(id);
                    reference.BeginNativeObjectPoseUpdate(id);
                    int preMap = effectiveMaps[index];
                    int[] beforeOtherLayer = OwnerLayer(actual, nav, 1 - preMap);
                    object token = savedState == 2 ? actual.CaptureScriptObjectRestore(id, preMap) : null;
                    // The independent reference executes native OnLoad's clear
                    // immediately BEFORE copying Info, as the original does.
                    if (savedState == 2)
                        reference.BeginScriptObjectMovement(id);
                    ScnObjectInfo saved = scn.ObjectInfos[index];
                    if (savedState == 2)
                    {
                        saved.LayerIndex = 1;
                        saved.GameBoxPosition.Y = 99.5f;
                    }
                    Vector3 currentPose = states[index].Position;
                    states[index] = new Snapshot(saved, true, currentPose, Map.NativeRotation(saved));
                    referenceStates[index] = new Snapshot(saved, true, currentPose, Map.NativeRotation(saved));
                    if (savedState == 2)
                    {
                        actual.ReplayScriptObjectRestore(id, GameSystems.Minimap.NativeObjectRestorePlacement.ClearCreated,
                            clearBeforeRecordCopy: true, preCopyToken: token);
                        Assert.That(CountOwner(actual, nav, index, preMap), Is.Zero,
                            "The record's pre-copy clear uses the current effective pmap after fresh dependencies.");
                        CollectionAssert.AreEqual(beforeOtherLayer, OwnerLayer(actual, nav, 1 - preMap),
                            "Pre-copy clearing cannot substitute the authored/saved layer for the effective owner map.");
                    }
                    if (dependencyOpen)
                    {
                        // Native MoveLayer still selects last0 from state2, even
                        // when the pre-copy effective pmap was already layer1.
                        ApplyOpenDependency(actual, states, effectiveMaps, index);
                        ApplyOpenDependency(reference, referenceStates, referenceMaps, index);
                    }
                    // This dependent branch goes straight to the generic flag
                    // tail. There is no extra ordinary-state2 final fill here.
                    actual.ReplayScriptObjectRestore(id, GameSystems.Minimap.NativeObjectRestorePlacement.RetainCreated);
                    reference.ReplayScriptObjectRestore(id, GameSystems.Minimap.NativeObjectRestorePlacement.RetainCreated);
                    actual.EndNativeObjectPoseUpdate(id);
                    reference.EndNativeObjectPoseUpdate(id);
                    for (int layer = 0; layer < nav.Layers.Length; layer++)
                        CollectionAssert.AreEqual(OwnerLayer(reference, nav, layer), OwnerLayer(actual, nav, layer),
                            "Compare the full post-dependent sequence, not an intermediate overlap as a final gameplay claim.");
                    Assert.That(actual.Refresh(), Is.False);
                }
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static void ApplyOpenDependency(Map map, Snapshot[] states, int[] effectiveMaps, int index)
        {
            ScnObjectInfo info = states[index].Info;
            info.GameBoxPosition.Y = info.GetParameterValue(0);
            info.LayerIndex = 1;
            Vector3 pose = states[index].Position;
            pose.y = info.GetParameterValue(0);
            states[index] = new Snapshot(info, true, pose, Map.NativeRotation(info));
            map.TransferNativeObjectLayer(info.Id, 0, 1, 1);
            effectiveMaps[index] = 1;
        }

        private static int[] OwnerLayer(Map map, NavFile nav, int layer)
        {
            var owners = new int[nav.Layers[layer].Width * nav.Layers[layer].Height];
            for (int y = 0; y < nav.Layers[layer].Height; y++)
                for (int x = 0; x < nav.Layers[layer].Width; x++)
                    owners[x + y * nav.Layers[layer].Width] = map.GetOwner(layer, x, y);
            return owners;
        }
#endif

#if PAL3
        [TestCase("m11", "1", 4, 2)]
        [TestCase("q03", "q03", 59, 1)]
        public void NativeIdlePoseKeepsAuthoredAndExplicitOwnerHistoryAcrossFlagTailAndLegacyRestore(
            string city, string scene, int id, int idleMode)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath(city, scene)));
                ScnFile scn = new ScnFileReader().Read(reader, 936);
                using var navReader = new SafeBinaryReader(files.ReadAllBytes(
                    FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model)));
                NavFile nav = new NavFileReader().Read(navReader, 936);
                Snapshot[] states = scn.ObjectInfos.Select(State).ToArray();
                int index = Array.FindIndex(scn.ObjectInfos, info => info.Id == id);
                ScnObjectInfo authored = scn.ObjectInfos[index];
                Assert.That((int)authored.Type, Is.EqualTo(17));
                Assert.That(authored.Parameters[2], Is.EqualTo(idleMode));
                Map map = Map.FromAuthoredScene(scn, nav, files, 936, capture: i => states[i]);
                HashSet<string> created = OwnedCells(map, nav, index);
                Assert.That(created, Is.Not.Empty);
                if (id == 4)
                    Assert.That(created.Count, Is.EqualTo(20), "This is the actual m11/1 model from the failing Play fixture.");
                float centerX = nav.Layers[authored.LayerIndex].GameBoxMinWorldPosition.X +
                    nav.Layers[authored.LayerIndex].Width * 6f;
                float centerZ = nav.Layers[authored.LayerIndex].GameBoxMinWorldPosition.Z +
                    nav.Layers[authored.LayerIndex].Height * 6f;
                // The real ship is long in X. Move across its narrow Z axis so
                // this regression intentionally exercises two separate islands.
                Vector3 offset = idleMode == 1
                    ? new Vector3(0f, 0f, centerZ > authored.GameBoxPosition.Z ? 312.5f : -312.5f)
                    : new Vector3(centerX > authored.GameBoxPosition.X ? 312.5f : -312.5f, 0f, 0f);
                ScnObjectInfo saved = authored;
                saved.GameBoxPosition.X += offset.x;
                saved.GameBoxPosition.Z += offset.z;
                saved.ScriptMoved = 1;
                states[index] = State(saved);
                map.ReplayScriptObjectRestore(id, GameSystems.Minimap.NativeObjectRestorePlacement.RetainCreated);
                for (int tick = 0; tick < 4; tick++)
                {
                    saved.GameBoxYRotation += idleMode == 2 ? 20f : 0f;
                    Vector3 pose = new(saved.GameBoxPosition.X, saved.GameBoxPosition.Y + (idleMode == 1 ? tick + 1f : 0f),
                        saved.GameBoxPosition.Z);
                    states[index] = new Snapshot(saved, true, pose, Map.NativeRotation(saved));
                    Assert.That(map.Refresh(), Is.True);
                    CollectionAssert.AreEquivalent(created, OwnedCells(map, nav, index),
                        "Native17 idle motion updates query pose but never invokes FillMapRect.");
                }
                AssertCurrentNativeModelRay(map, files, scn.SceneInfo, saved, states[index].Position);
                object checkpoint = map.CaptureLegacyObjectOwnership();
                map.BeginNativeObjectPoseUpdate(id);
                map.EndNativeObjectPoseUpdate(id);
                map.RestoreLegacyObjectOwnership(checkpoint, new[] { id });
                saved.GameBoxYRotation += idleMode == 2 ? 25f : 0f;
                states[index] = new Snapshot(saved, true,
                    new Vector3(saved.GameBoxPosition.X, saved.GameBoxPosition.Y + 6f, saved.GameBoxPosition.Z), Map.NativeRotation(saved));
                map.Refresh();
                CollectionAssert.AreEquivalent(created, OwnedCells(map, nav, index),
                    "Neither checkpoint metadata nor releasing an ordinary pose observer may enable implicit idle writes.");
                map.BeginScriptObjectMovement(id);
                HashSet<string> afterClear = OwnedCells(map, nav, index);
                Assert.That(afterClear.IsSubsetOf(created), Is.True, "A native clear cannot insert new owner cells.");
                if (idleMode == 2)
                    CollectionAssert.AreEquivalent(created, afterClear,
                        "The actual small rotating model has two disjoint islands; a clear at its query pose cannot touch its authored island.");
                saved.GameBoxPosition.X += offset.x;
                saved.GameBoxPosition.Z += offset.z;
                states[index] = State(saved);
                map.EndScriptObjectMovement(id);
                HashSet<string> explicitlyFilled = OwnedCells(map, nav, index);
                Assert.That(afterClear.IsSubsetOf(explicitlyFilled), Is.True,
                    "An explicit native fill must retain the owner cells which survived its preceding clear.");
                Assert.That(explicitlyFilled.Except(afterClear).Any(), Is.True,
                    "An explicit Common fill must still write new cells after an idle flag-only restore.");
                if (idleMode == 2)
                    Assert.That(explicitlyFilled.Count, Is.GreaterThan(created.Count),
                        "The actual rotating model retains its authored island and writes a separate endpoint island.");
                saved.GameBoxYRotation += idleMode == 2 ? 40f : 0f;
                states[index] = new Snapshot(saved, true,
                    new Vector3(saved.GameBoxPosition.X, saved.GameBoxPosition.Y + 3f, saved.GameBoxPosition.Z), Map.NativeRotation(saved));
                map.Refresh();
                CollectionAssert.AreEquivalent(explicitlyFilled, OwnedCells(map, nav, index),
                    "Idle observation cannot rewrite even an explicitly filled CommonOwned footprint.");
                AssertCurrentNativeModelRay(map, files, scn.SceneInfo, saved, states[index].Position);
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static void AssertCurrentNativeModelRay(Map map, CpkFileSystem files, ScnSceneInfo scene,
            ScnObjectInfo info, Vector3 pose)
        {
            string path = info.Name.StartsWith('_') ? FileConstants.GetGameObjectModelFileVirtualPath(scene, info.Name) :
                info.Name.Contains('.') ? FileConstants.GetGameObjectModelFileVirtualPath(info.Name) :
                FileConstants.GetGameItemModelFileVirtualPath(info.Name);
            using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
            Map.NativeObb box = Map.FromPol(new PolFileReader().Read(reader, 936)).Value;
            Vector3 center = (Matrix4x4.Translate(pose) * Map.NativeRotation(info) * box.Transform).MultiplyPoint3x4(Vector3.zero);
            Vector3 origin = center + Vector3.up * 10000f;
            var ray = new Ray(new Vector3(-origin.x, origin.y, origin.z) / 20f, Vector3.down);
            Assert.That(map.TryGetInvestigationRayHit(info.Id, ray, out Vector3 queryCenter), Is.True);
            Assert.That(Vector3.Distance(queryCenter, new Vector3(-pose.x, pose.y, pose.z) / 20f), Is.LessThan(0.0001f),
                "The raw OBB ray query must follow the new pose even while ownership remains where native code last wrote it.");
        }

        private static HashSet<string> OwnedCells(Map map, NavFile nav, int owner)
        {
            var cells = new HashSet<string>();
            for (int layer = 0; layer < nav.Layers.Length; layer++)
                for (int y = 0; y < nav.Layers[layer].Height; y++)
                    for (int x = 0; x < nav.Layers[layer].Width; x++)
                        if (map.GetOwner(layer, x, y) == owner)
                            cells.Add($"{layer}:{x},{y}");
            return cells;
        }
#endif

        private static Snapshot State(ScnObjectInfo info) => new(info, info.InitActive != 0,
            new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z), Map.NativeRotation(info));

        private static int CountOwner(Map map, NavFile nav, int owner, int? onlyLayer = null)
        {
            int count = 0;
            for (int layer = 0; layer < nav.Layers.Length; layer++)
            {
                if (onlyLayer.HasValue && onlyLayer.Value != layer)
                    continue;
                for (int y = 0; y < nav.Layers[layer].Height; y++)
                    for (int x = 0; x < nav.Layers[layer].Width; x++)
                        if (map.GetOwner(layer, x, y) == owner)
                            count++;
            }
            return count;
        }

        private static CpkFileSystem OpenFiles()
        {
#if PAL3
            const string variant = "PAL3";
#elif PAL3A
            const string variant = "PAL3A";
#endif
            string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/" + variant);
            if (!Directory.Exists(root))
                Assert.Ignore("Original " + variant + " data is required.");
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
