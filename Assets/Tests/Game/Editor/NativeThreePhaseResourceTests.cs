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
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.FileSystem;
    using Core.Primitives;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    [Category("LocalGameData")]
    public sealed class NativeThreePhaseResourceTests
    {
        [Test]
        public void AllThirtyAuthoredBridgesHaveRealPolBoundsAndNavigationWithTheThreeP5Exceptions()
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                int bridges = 0;
                int scenes = 0;
                var metadataOnly = new HashSet<string>();
                foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", StringComparison.OrdinalIgnoreCase)))
                {
                    using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                    ScnFile scn = new ScnFileReader().Read(reader, 936);
                    ScnObjectInfo[] candidates = scn.ObjectInfos.Where(info => info.Type == SceneObjectType.ThreePhaseBridge).ToArray();
                    if (candidates.Length == 0)
                        continue;
                    scenes++;
                    NavFile nav = ReadNav(files, scn);
                    NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(scn, nav, files, 936);
                    foreach (ScnObjectInfo info in candidates)
                    {
                        var bridge = new ThreePhaseBridgeObject(info, scn.SceneInfo);
                        string key = $"{scn.SceneInfo.CityName.ToLowerInvariant()}/{scn.SceneInfo.SceneName.ToLowerInvariant()} id{info.Id}";
                        Assert.That(bridge.ModelType, Is.EqualTo(SceneObjectModelType.PolModel), key);
                        Assert.That(files.FileExists(bridge.ModelFileVirtualPath), Is.True, key);
                        using var modelReader = new SafeBinaryReader(files.ReadAllBytes(bridge.ModelFileVirtualPath));
                        NativeMinimapObjectMap.NativeObb? raw = NativeMinimapObjectMap.FromPol(new PolFileReader().Read(modelReader, 936));
                        Assert.That(raw.HasValue, Is.True, key);
                        Assert.That(new[] { raw.Value.Size.x, raw.Value.Size.y, raw.Value.Size.z }.All(value =>
                            !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f), Is.True, key);
                        Assert.That(info.LayerIndex, Is.Zero, key);
                        Assert.That(info.GameBoxPosition, Is.EqualTo(new GameBoxVector3(0f, 0f, 0f)), key);
                        Assert.That(map.UnsupportedObjectIds.Contains(info.Id), Is.False, key);
                        Assert.That(map.TryGetNativeThreePhaseStoredRect(info.Id, out GameBoxRect stored), Is.True, key);
                        Assert.That(stored.Right, Is.LessThan(nav.Layers[0].Width), key);
                        Assert.That(stored.Bottom, Is.LessThan(nav.Layers[0].Height), key);
                        if (info.GetParameterValue(5) > 0f)
                            metadataOnly.Add(key);
                        bridges++;
                        TestContext.Progress.WriteLine($"NativeThreePhase resource: {key}; model={bridge.ModelFileVirtualPath}; " +
                            $"bounds={raw.Value.Size}; rect={stored.Left},{stored.Top},{stored.Right},{stored.Bottom}; p5={info.GetParameterValue(5)}");
                    }
                }
                Assert.That(scenes, Is.EqualTo(4));
                Assert.That(bridges, Is.EqualTo(30));
                CollectionAssert.AreEquivalent(new[] { "m13/1 id21", "m13/2 id19", "m13/4 id14" }, metadataOnly);
                Assert.That(bridges - metadataOnly.Count, Is.EqualTo(27));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [TestCase("1", 14, 1)]
        [TestCase("2", 12, 1)]
        [TestCase("3", 2, 0)]
        [TestCase("4", 2, 1)]
        public void ActualBridgeCallbacksUseProductionCaptureAndKeepMetadataOnlyModelsOutOfTheGrid(
            string room, int expectedBridges, int expectedMetadataOnly)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile source = ReadScene(files, "m13", room);
                int count = 0;
                int metadataOnly = 0;
                foreach (ScnObjectInfo authored in source.ObjectInfos.Where(info => info.Type == SceneObjectType.ThreePhaseBridge))
                {
                    // Actual model and NAV, isolated from unrelated allocations.
                    // This controlled metadata pose is not an animation/flow run.
                    NavFile nav = ReadNav(files, source);
                    var bridge = new ThreePhaseBridgeObject(authored, source.SceneInfo) { IsActivated = true };
                    var isolated = new ScnFile(source.SceneInfo, Array.Empty<ScnNpcInfo>(), new[] { authored });
                    NativeMinimapObjectMap map = NativeMinimapObjectMap.FromAuthoredScene(isolated, nav, files, 936,
                        _ => NativeMinimapObjectMap.Capture(bridge, authored));
                    Assert.That(map.TryGetNativeThreePhaseStoredRect(authored.Id, out GameBoxRect created), Is.True);
                    var updatedInfo = bridge.ObjectInfo;
                    updatedInfo.TileMapTriggerRect = created;
                    bridge.ObjectInfo = updatedInfo;
                    Assert.That(map.Refresh(), Is.False, "Fresh Info.rect synchronization is not a map callback.");
                    bool writes = authored.GetParameterValue(5) <= 0f;
                    int[] initial = Grid(map, nav);
                    if (!writes)
                        Assert.That(Owners(map, nav), Is.Empty);
                    ScnObjectInfo controller = source.ObjectInfos.First(info => info.Type == SceneObjectType.ThreePhaseSwitch &&
                        (int)info.GetParameterValue(0) == (byte)authored.LinkedObjectGroupId);
                    int axis = (int)controller.GetParameterValue(1);
                    Assert.That(axis, Is.InRange(0, 1));
                    GameBoxVector3 pose = authored.GameBoxPosition;
                    if (axis == 0)
                        pose.X += controller.GetParameterValue(2) * .5f;
                    else
                        pose.Y += controller.GetParameterValue(2) * .5f;
                    map.BeginNativeObjectPoseUpdate(authored.Id);
                    var updatedInfo2 = bridge.ObjectInfo;
                    updatedInfo2.GameBoxPosition = pose;
                    bridge.ObjectInfo = updatedInfo2;
                    NativeMinimapObjectMap.ObjectSnapshot captured = NativeMinimapObjectMap.Capture(bridge, authored);
                    Assert.That(captured.Info.GameBoxPosition, Is.EqualTo(pose));
                    Assert.That(captured.Position, Is.EqualTo(new Vector3(pose.X, pose.Y, pose.Z)));
                    Assert.That(captured.ModelPath, Is.EqualTo(bridge.ModelFileVirtualPath));
                    Assert.That(map.UpdateNativeThreePhaseFootprint(authored.Id, bridge.NativeMapLayer,
                        created, out GameBoxRect next), Is.True);
                    var updatedInfo3 = bridge.ObjectInfo;
                    updatedInfo3.TileMapTriggerRect = next;
                    bridge.ObjectInfo = updatedInfo3;
                    if (writes)
                    {
                        int x = (Math.Max(0, next.Left) + next.Right) / 2;
                        int y = (Math.Max(0, next.Top) + next.Bottom) / 2;
                        Assert.That(map.GetOwner(0, x, y), Is.Zero);
                        Assert.That(map.GetDistance(0, x, y, 0), Is.EqualTo(3));
                        Assert.That(Owners(map, nav), Is.Not.Empty);
                    }
                    else
                    {
                        metadataOnly++;
                        CollectionAssert.AreEqual(initial, Grid(map, nav));
                    }
                    int[] after = Grid(map, nav);
                    bridge.IsActivated = false;
                    map.Refresh();
                    CollectionAssert.AreEqual(after, Grid(map, nav), "Visibility alone cannot allocate or clear a bridge footprint.");
                    bridge.IsActivated = true;
                    map.EndNativeObjectPoseUpdate(authored.Id);
                    map.Refresh();
                    CollectionAssert.AreEqual(after, Grid(map, nav));
                    Assert.That(map.TryGetNativeThreePhaseStoredRect(authored.Id, out GameBoxRect stored), Is.True);
                    Assert.That(stored, Is.EqualTo(next));
                    count++;
                }
                Assert.That(count, Is.EqualTo(expectedBridges));
                Assert.That(metadataOnly, Is.EqualTo(expectedMetadataOnly));
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(255)]
        public void ActualBridgeAndSwitchCaptureRestoredNativeCangoButPreserveLegacyFallback(int nativeByte)
        {
            CpkFileSystem files = OpenFiles();
            try
            {
                ScnFile source = ReadScene(files, "m13", "1");
                foreach (SceneObjectType type in new[] { SceneObjectType.ThreePhaseBridge, SceneObjectType.ThreePhaseSwitch })
                {
                    ScnObjectInfo authored = source.ObjectInfos.First(info => info.Type == type);
                    NativeThreePhaseObject runtime = type == SceneObjectType.ThreePhaseBridge
                        ? new ThreePhaseBridgeObject(authored, source.SceneInfo)
                        : new ThreePhaseSwitchObject(authored, source.SceneInfo);
                    runtime.IsActivated = true;
                    var process = new NativeThreePhaseProcessState();
                    runtime.BindNativeThreePhase(process, Array.FindIndex(source.ObjectInfos, info => info.Id == authored.Id));
                    Assert.That(runtime.ObjectInfo.IsNonBlocking, Is.Zero, "Native Create precedes restoring the archived byte.");
                    Assert.That(NativeMinimapObjectMap.Capture(runtime, authored).NonBlocking, Is.False);
                    runtime.RestoreNativeThreePhaseRecord(new SceneObjectStateOverride
                    {
                        NativeThreePhaseRecord = new NativeThreePhaseObjectRecord { NonBlocking = (byte)nativeByte },
                        ScriptMovementSpecialState = 0,
                    });
                    Assert.That(runtime.ObjectInfo.IsNonBlocking, Is.EqualTo(nativeByte));
                    Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(runtime), Is.EqualTo(nativeByte != 0));
                    Assert.That(NativeMinimapObjectMap.Capture(runtime, authored).NonBlocking, Is.EqualTo(nativeByte != 0));
                    process.RestoreCycle(null);
                    Assert.That(runtime.IsNativeThreePhase, Is.False);
                    Assert.That(NativeMinimapObjectMap.ResolveRuntimeNonBlocking(runtime), Is.Null,
                        "An older v2 session is not silently upgraded to the native live-byte query contract.");
                    Assert.That(NativeMinimapObjectMap.Capture(runtime, authored).NonBlocking, Is.False);
                }
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        private static IEnumerable<int> Owners(NativeMinimapObjectMap map, NavFile nav)
        {
            for (int y = 0; y < nav.Layers[0].Height; y++)
                for (int x = 0; x < nav.Layers[0].Width; x++)
                    if (map.GetOwner(0, x, y) >= 0)
                        yield return map.GetOwner(0, x, y);
        }

        private static int[] Grid(NativeMinimapObjectMap map, NavFile nav)
        {
            var result = new List<int>();
            for (int layer = 0; layer < nav.Layers.Length; layer++)
                for (int y = 0; y < nav.Layers[layer].Height; y++)
                    for (int x = 0; x < nav.Layers[layer].Width; x++)
                    {
                        result.Add(map.GetOwner(layer, x, y));
                        result.Add(map.GetDistance(layer, x, y, nav.Layers[layer].Tiles[x + y * nav.Layers[layer].Width].DistanceToNearestObstacle));
                    }
            return result.ToArray();
        }

        private static ScnFile ReadScene(CpkFileSystem files, string city, string room)
        {
            using var reader = new SafeBinaryReader(files.ReadAllBytes(FileConstants.GetScnFileVirtualPath(city, room)));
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
