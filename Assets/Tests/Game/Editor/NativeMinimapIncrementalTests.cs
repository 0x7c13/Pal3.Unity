// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Core.Implementation;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    public sealed class NativeMinimapIncrementalTests
    {
        private static readonly Vector3 SamplePosition = new(-18, 0, 18);

        [TestCase(64, 311)]
        [TestCase(427, 48)]
        public void TerrainSnapshotUsesUniqueProjectedSamplesAndDetectsRawWrites(int width, int height)
        {
            var layer = new NavLayer { Width = width, Height = height, Tiles = new NavTile[width * height] };
            var mask = new MinimapLayerExploration(1, width, height);
            var state = new MinimapTextureCreator.PaintState();
            state.BeginPaint(layer);
            for (int y = 0; y < 256; y++)
                for (int x = 0; x < 256; x++)
                    state.Sample(x, y, x * width / 256, y * height / 256, 0);
            state.Record(mask, 1, null, 1);
            Assert.That(state.Matches(layer, mask, 1, null, 1), Is.True);
            Assert.That(state.Matches(layer, mask, 1, null, 2), Is.False);
            layer.Tiles[width / 2 + height / 2 * width].DistanceToNearestObstacle = 1;
            Assert.That(state.Matches(layer, mask, 1, null, 1, checkTerrain: false), Is.True);
            Assert.That(state.Matches(layer, mask, 1, null, 1), Is.False);
        }

        [Test]
        public void StationaryTextureMatchesFullRepaintAfterQueriesConsumeObjectChanges()
        {
            using var fixture = new Fixture();
            var layer = Fixture.Layer();
            var creator = new MinimapTextureCreator(new UnityTextureFactory()) { ObjectMap = fixture.Map };
            var exploration = new MinimapLayerExploration(0, 64, 64);
            var texture = creator.CreateMinimapTexture(layer, exploration);
            var reference = creator.CreateMinimapTexture(layer, exploration);
            try
            {
                var native = (Texture2D)texture.NativeObject;
                var expected = (Texture2D)reference.NativeObject;
                void Check(int x)
                {
                    creator.Reveal(texture, layer, exploration, x, 30);
                    var full = new MinimapTextureCreator(new UnityTextureFactory()) { ObjectMap = fixture.Map };
                    full.Reveal(reference, layer, exploration.Copy(), x, 30);
                    CollectionAssert.AreEqual(expected.GetPixels32(), native.GetPixels32());
                }

                Check(30);
                Check(30);
                var cyan = native.GetPixel(120, 135);
                fixture.Road.InteractionCount = 0;
                fixture.Map.SyncPendingChanges();
                Assert.That(fixture.Map.SyncPendingChanges(), Is.False);
                Check(30);
                Assert.That(native.GetPixel(120, 135), Is.Not.EqualTo(cyan));
                Check(48);
                fixture.Map.WriteNativeRoadFootprint(1, clear: true, 0);
                Check(48);
                fixture.Road.InteractionCount = 1;
                fixture.Map.SyncPendingChanges();
                fixture.Map.WriteNativeRoadFootprint(1, clear: false, 0);
                Check(48);
            }
            finally
            {
                texture.Destroy();
                reference.Destroy();
            }
        }

        [Test]
        public void UnchangedQueriesDoNotCaptureAndSameFrameStateWritesAreImmediatelyVisible()
        {
            using var fixture = new Fixture();
            for (int i = 0; i < 100; i++)
                Assert.That(fixture.Map.SyncPendingChanges(), Is.False);
            Assert.That(fixture.Captures, Is.Empty);
            Assert.That(fixture.Map.GetGroundHeight(0, SamplePosition), Is.EqualTo(1f));
            fixture.Road.InteractionCount = 2;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.GetGroundHeight(0, SamplePosition), Is.Zero);
            fixture.Road.InteractionCount = 1;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.GetGroundHeight(0, SamplePosition), Is.EqualTo(1f));
            ScnObjectInfo changed = fixture.Road.ObjectInfo;
            changed.IsNonBlocking = 0;
            fixture.Road.ObjectInfo = changed;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 3), Is.False);
            fixture.Road.IsActivated = false;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 3), Is.True);
            fixture.Map.AssertSynchronized();
        }

        [Test]
        public void ParameterArrayEditsNotifyEvenWhenTheStructSharesItsArrayStorage()
        {
            using var fixture = new Fixture();
            ScnObjectInfo info = fixture.Road.ObjectInfo;
            info.Type = (SceneObjectType)11;
            info.Parameters[0] = 0;
            fixture.Road.ObjectInfo = info;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 0), Is.False);
            fixture.Captures.Clear();
            info.Parameters[0] = 1;
            fixture.Road.ObjectInfo = info;
            fixture.Map.SyncPendingChanges();
            CollectionAssert.AreEqual(new[] { 0 }, fixture.Captures);
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 0), Is.True);
        }

        [Test]
        public void ReverseDirtyNotificationsKeepAllocationOrderAndDuplicateIdOwnership()
        {
            using var fixture = new Fixture(2);
            using NativeMinimapObjectMap full = fixture.CreateMap();
            foreach (int index in new[] { 1, 0 })
            {
                ScnObjectInfo info = fixture.Scene.GetNativeAllocation(index).ObjectInfo;
                info.GameBoxPosition = new GameBoxVector3(600, 40, 600);
                fixture.Scene.GetNativeAllocation(index).ObjectInfo = info;
            }
            fixture.Map.SyncPendingChanges();
            full.Refresh();
            CollectionAssert.AreEqual(new[] { 0, 1 }, fixture.Captures);
            CollectionAssert.AreEqual(Grid(full), Grid(fixture.Map));
            Assert.That(fixture.Map.GetOwner(0, 50, 50), Is.EqualTo(1));
            fixture.Captures.Clear();
            fixture.Scene.GetNativeAllocation(1).IsActivated = false;
            fixture.Map.SyncPendingChanges();
            CollectionAssert.AreEqual(new[] { 1 }, fixture.Captures,
                "Duplicate IDs must not alias the first allocation's dirty slot.");
        }

        [Test]
        public void PoseObservationTracksHeightWithoutInventingAWriter()
        {
            using var fixture = new Fixture();
            int[] before = Grid(fixture.Map);
            fixture.Map.BeginNativeObjectPoseUpdate(1);
            ScnObjectInfo info = fixture.Road.ObjectInfo;
            info.GameBoxPosition.Y = 80;
            fixture.Road.ObjectInfo = info;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.GetGroundHeight(0, SamplePosition), Is.EqualTo(4f));
            CollectionAssert.AreEqual(before, Grid(fixture.Map));
            fixture.Map.EndNativeObjectPoseUpdate(1);
            fixture.Map.SyncPendingChanges();
            CollectionAssert.AreEqual(before, Grid(fixture.Map));
            fixture.Map.AssertSynchronized();
        }

        [Test]
        public void ExplicitRoadWriterDoesNotFlushAnIntermediateImplicitFootprint()
        {
            using var fixture = new Fixture();
            using NativeMinimapObjectMap full = fixture.CreateMap();
            fixture.Map.BeginNativeObjectPoseUpdate(1);
            full.BeginNativeObjectPoseUpdate(1);
            ScnObjectInfo info = fixture.Road.ObjectInfo;
            info.GameBoxPosition = new GameBoxVector3(600, 80, 600);
            fixture.Road.ObjectInfo = info;
            fixture.Map.WriteNativeRoadFootprint(1, true, 0);
            full.WriteNativeRoadFootprint(1, true, 0);
            fixture.Map.WriteNativeRoadFootprint(1, false, 0);
            full.WriteNativeRoadFootprint(1, false, 0);
            fixture.Map.EndNativeObjectPoseUpdate(1);
            full.EndNativeObjectPoseUpdate(1);
            fixture.Map.SyncPendingChanges();
            full.Refresh();
            CollectionAssert.AreEqual(Grid(full), Grid(fixture.Map));
            Assert.That(fixture.Map.GetOwner(0, 30, 30), Is.Zero,
                "The explicit writer must leave the original island, as full polling did.");
        }

        [Test]
        public void LegacyProcessPolicyChangesInvalidateAlreadyBoundThreePhaseObjects()
        {
            using var fixture = new Fixture();
            ScnObjectInfo info = fixture.Road.ObjectInfo;
            info.Type = SceneObjectType.ThreePhaseBridge;
            var process = new NativeThreePhaseProcessState();
            var bridge = new ThreePhaseBridgeObject(info, Fixture.SceneInfo) { IsActivated = true };
            bridge.ObjectInfo = info;
            bridge.BindNativeThreePhase(process, 0);
            fixture.Replace(fixture.Road, bridge);
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 0), Is.True);
            process.RestoreCycle(null);
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 0), Is.False);
            process.ResetStoryPolicy();
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 0), Is.True);
            fixture.Map.AssertSynchronized();
        }

        [Test]
        public void ChestModeReconfigurationInvalidatesItsRuntimePassability()
        {
            using var fixture = new Fixture();
            ScnObjectInfo info = fixture.Road.ObjectInfo;
            info.Type = SceneObjectType.RareChest;
            var chest = new RareChestObject(info, Fixture.SceneInfo) { IsActivated = true };
            fixture.Replace(fixture.Road, chest);
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 3), Is.True);
            chest.ConfigureNativeChest(new SceneObjectStateOverride { ChestState = 3 });
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.CanGoMovementTile(0, 30, 30, 3), Is.False);
            fixture.Map.AssertSynchronized();
        }

        [Test]
        public void AllocationReplacementObservesTheNewInstanceAndRetiresTheOldOne()
        {
            using var fixture = new Fixture();
            RoadElevatorOrBlockerObject retired = fixture.Road;
            var replacement = new RoadElevatorOrBlockerObject(retired.ObjectInfo, Fixture.SceneInfo)
            {
                IsActivated = true,
                InteractionCount = 1,
            };
            bool replaced = (bool)typeof(SceneBase).GetMethod("ReplaceSceneObjectAllocation",
                BindingFlags.Instance | BindingFlags.NonPublic).Invoke(fixture.Scene, new object[] { retired, replacement });
            Assert.That(replaced, Is.True);
            fixture.Map.SyncPendingChanges();
            fixture.Captures.Clear();
            retired.InteractionCount = 2;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Captures, Is.Empty);
            replacement.InteractionCount = 2;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Map.GetGroundHeight(0, SamplePosition), Is.Zero);
            CollectionAssert.AreEqual(new[] { 0 }, fixture.Captures);
        }

        [Test]
        public void LiveWrapperAliasesAndHiddenRetainedPoseInvalidateWithinTheSameFrame()
        {
            using var fixture = new Fixture();
            var entity = new GameEntity("Observed native object");
            fixture.ExtraRoots.Add((GameObject)entity.NativeObject);
            entity.Transform.Position = SamplePosition + Vector3.up;
            typeof(SceneObject).GetField("_sceneObjectGameEntity", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(fixture.Road, entity);
            fixture.Road.IsActivated = true;
            fixture.Map.SyncPendingChanges();
            fixture.Captures.Clear();
            new GameEntity((GameObject)entity.NativeObject).Transform.Position += Vector3.right;
            fixture.Map.SyncPendingChanges();
            CollectionAssert.AreEqual(new[] { 0 }, fixture.Captures);
            fixture.Road.Deactivate();
            fixture.Map.SyncPendingChanges();
            fixture.Captures.Clear();
            fixture.Road.SetRuntimeMovementPosition(new Vector3(-20, 3, 20));
            fixture.Map.SyncPendingChanges();
            CollectionAssert.AreEqual(new[] { 0 }, fixture.Captures);
            fixture.Map.AssertSynchronized();
        }

        [Test]
        public void UnobservableClosureSourcesContinuePollingAndDisposedObserversStopCapturing()
        {
            using var fixture = new Fixture();
            int count = 1;
            using var external = new NativeMinimapObjectMap(Fixture.SceneInfo, new[] { Fixture.Layer() },
                new[] { fixture.Road.ObjectInfo }, _ =>
                {
                    ScnObjectInfo info = fixture.Road.ObjectInfo;
                    return new NativeMinimapObjectMap.ObjectSnapshot(info, true,
                        new Vector3(360, 20, 360), Matrix4x4.identity, count, true);
                }, _ => Fixture.Bounds());
            Assert.That(external.GetGroundHeight(0, SamplePosition), Is.EqualTo(1f));
            count = 2;
            external.SyncPendingChanges();
            Assert.That(external.GetGroundHeight(0, SamplePosition), Is.Zero);
            fixture.Map.Dispose();
            fixture.Road.InteractionCount = 2;
            fixture.Map.SyncPendingChanges();
            Assert.That(fixture.Captures, Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StationaryClimbableMarkerRepaintsWhenScriptOrEndpointChanges(bool changeScript)
        {
            using var fixture = new Fixture();
            var info = fixture.Road.ObjectInfo;
            info.Type = SceneObjectType.Climbable;
            info.ScriptId = 0;
            fixture.Road.ObjectInfo = info;
            fixture.Map.SyncPendingChanges();
            var layer = Fixture.Layer();
            var mask = new MinimapLayerExploration(0, 64, 64);
            var creator = new MinimapTextureCreator(new UnityTextureFactory()) { ObjectMap = fixture.Map };
            var full = new MinimapTextureCreator(new UnityTextureFactory()) { ObjectMap = fixture.Map };
            var texture = creator.CreateMinimapTexture(layer, mask);
            var reference = full.CreateMinimapTexture(layer, mask);
            try
            {
                creator.Reveal(texture, layer, mask, 30, 30);
                var native = (Texture2D)texture.NativeObject;
                var withoutMarker = native.GetPixels32();
                Assert.That(fixture.Map.GetClimbableMarkerCenters(0, mask), Is.Empty);
                if (changeScript)
                {
                    info.ScriptId = 1;
                }
                else
                {
                    info.Parameters[0] = 1;
                }
                fixture.Road.ObjectInfo = info;
                fixture.Map.SyncPendingChanges();
                Assert.That(fixture.Map.GetClimbableMarkerCenters(0, mask).Count(), Is.EqualTo(1));
                creator.Reveal(texture, layer, mask, 30, 30);
                full.Reveal(reference, layer, mask.Copy(), 30, 30);
                var withMarker = native.GetPixels32();
                CollectionAssert.AreEqual(((Texture2D)reference.NativeObject).GetPixels32(), withMarker);
                Assert.That(withMarker.SequenceEqual(withoutMarker), Is.False);

                info.ScriptId = 0;
                info.Parameters[0] = 0;
                fixture.Road.ObjectInfo = info;
                fixture.Map.SyncPendingChanges();
                creator.Reveal(texture, layer, mask, 30, 30);
                Assert.That(fixture.Map.GetClimbableMarkerCenters(0, mask), Is.Empty);
                CollectionAssert.AreEqual(withoutMarker, native.GetPixels32());
            }
            finally
            {
                texture.Destroy();
                reference.Destroy();
            }
        }

        private static int[] Grid(NativeMinimapObjectMap map) =>
            Enumerable.Range(0, 64 * 64).Select(i => map.GetOwner(0, i % 64, i / 64)).ToArray();

        private sealed class Fixture : IDisposable
        {
            internal static readonly ScnSceneInfo SceneInfo = new()
            {
                CityName = "m06",
                SceneName = "2",
                SceneType = SceneType.Maze,
            };

            private readonly GameObject _root = new("Native ownership fixture");
            private readonly ScnObjectInfo[] _authored;
            internal readonly GameScene Scene;
            internal readonly NativeMinimapObjectMap Map;
            internal readonly List<int> Captures = new();
            internal readonly List<GameObject> ExtraRoots = new();

            internal RoadElevatorOrBlockerObject Road => (RoadElevatorOrBlockerObject)Scene.GetNativeAllocation(0);

            internal Fixture(int count = 1)
            {
                Scene = _root.AddComponent<GameScene>();
                _authored = new ScnObjectInfo[count];
                for (int i = 0; i < count; i++)
                {
                    _authored[i] = new ScnObjectInfo
                    {
                        Id = 1,
                        Type = SceneObjectType.RoadElevatorOrBlocker,
                        Name = "test.pol",
                        InitActive = 1,
                        Times = 255,
                        IsNonBlocking = 1,
                        Parameters = new[] { 0, 0, 0, 0, 0, 1 },
                        GameBoxPosition = new GameBoxVector3(360, 20, 360),
                    };
                    var road = new RoadElevatorOrBlockerObject(_authored[i], SceneInfo)
                    {
                        IsActivated = true,
                        InteractionCount = 1,
                    };
                    typeof(SceneBase).GetMethod("RegisterSceneObjectAllocation", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(Scene, new object[] { road });
                }
                Map = new NativeMinimapObjectMap(SceneInfo, new[] { Layer() }, _authored, i =>
                {
                    Captures.Add(i);
                    return NativeMinimapObjectMap.Capture(Scene.GetNativeAllocation(i), _authored[i]);
                }, _ => Bounds());
                Map.TrackChanges(Enumerable.Range(0, count).Select(Scene.GetNativeAllocation).ToArray(), Scene);
                Map.SyncPendingChanges();
                Captures.Clear();
            }

            internal NativeMinimapObjectMap CreateMap() => new(SceneInfo, new[] { Layer() }, _authored,
                i => NativeMinimapObjectMap.Capture(Scene.GetNativeAllocation(i), _authored[i]), _ => Bounds());

            internal void Replace(SceneObject previous, SceneObject replacement)
            {
                bool replaced = (bool)typeof(SceneBase).GetMethod("ReplaceSceneObjectAllocation",
                    BindingFlags.Instance | BindingFlags.NonPublic).Invoke(Scene, new object[] { previous, replacement });
                Assert.That(replaced, Is.True);
            }

            internal static NativeMinimapObjectMap.NativeObb Bounds() =>
                new(new Vector3(96, 12, 96), Matrix4x4.identity);

            internal static NavLayer Layer() => new()
            {
                Width = 64,
                Height = 64,
                Tiles = Enumerable.Range(0, 64 * 64).Select(_ => new NavTile { DistanceToNearestObstacle = 3 }).ToArray(),
            };

            public void Dispose()
            {
                Map.Dispose();
                UnityEngine.Object.DestroyImmediate(_root);
                foreach (GameObject root in ExtraRoots)
                    if (root != null)
                        UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
#endif
