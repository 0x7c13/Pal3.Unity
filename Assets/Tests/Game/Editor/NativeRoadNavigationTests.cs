// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Extensions;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class NativeRoadNavigationTests
    {
        [Test]
        public void ExplicitRoadWriterUsesTheCurrentPoseRatherThanCreatedOrPreviouslyObservedPose()
        {
            ScnObjectInfo road = Road(1);
            ScnObjectInfo covered = Road(2);
            covered.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            var states = new[] { State(road), State(covered) };
            NativeMinimapObjectMap map = Create(new[] { road, covered }, states);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(1));
            map.BeginNativeObjectPoseUpdate(road.Id);
            road.GameBoxPosition = new GameBoxVector3(600f, 45f, 600f);
            states[0] = State(road);
            // No Refresh intervenes: the explicit native callback must capture now.
            map.WriteNativeRoadFootprint(road.Id, clear: true, effectiveMapLayer: 0);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero, "This clear must not use the authored or cached footprint.");
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(-1), "Native clear erases the other allocation at the current pose.");
            states[0] = State(road, count: 1, nonBlocking: false);
            map.WriteNativeRoadFootprint(road.Id, clear: false, effectiveMapLayer: 0);
            map.EndNativeObjectPoseUpdate(road.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            Assert.That(map.CanGoMovementTile(0, 50, 50, 3), Is.False);
            Assert.That(map.Refresh(), Is.False, "Releasing the observer must not repaint a second time.");
        }

        [Test]
        public void MotionCancellationAndHiddenQueryUpdatesDoNotCreateAnImplicitWriter()
        {
            ScnObjectInfo road = Road(1);
            ScnObjectInfo later = Road(2);
            var states = new[] { State(road), State(later) };
            NativeMinimapObjectMap map = Create(new[] { road, later }, states);
            int[] initial = Grid(map);
            map.BeginNativeObjectPoseUpdate(road.Id);
            foreach (float height in new[] { 30f, 80f, -20f })
            {
                road.GameBoxPosition.Y = height;
                states[0] = State(road, count: 1, nonBlocking: false, active: height >= 0f);
                map.Refresh();
                CollectionAssert.AreEqual(initial, Grid(map),
                    "Info/render motion, cango and visibility are query changes while the native observer is held.");
            }
            map.EndNativeObjectPoseUpdate(road.Id);
            Assert.That(map.Refresh(), Is.False);
            CollectionAssert.AreEqual(initial, Grid(map), "Cancellation/p4<=0 must not fill an endpoint.");
            states[0] = State(road, count: 2, nonBlocking: true);
            map.Refresh();
            CollectionAssert.AreEqual(initial, Grid(map));
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1), "The later owner survives the entire motion.");
        }

        [Test]
        public void ExplicitRoadFillDoesNotReleaseAnIndependentPendingCommon90Clear()
        {
            ScnObjectInfo road = Road(1);
            var states = new[] { State(road) };
            NativeMinimapObjectMap map = Create(new[] { road }, states);
            map.BeginScriptObjectMovement(road.Id);
            map.BeginNativeObjectPoseUpdate(road.Id);
            road.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            states[0] = State(road);
            map.WriteNativeRoadFootprint(road.Id, clear: true, effectiveMapLayer: 0);
            map.WriteNativeRoadFootprint(road.Id, clear: false, effectiveMapLayer: 0);
            map.EndNativeObjectPoseUpdate(road.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero, "Explicit Road fill still executes during Common suppression.");
            road.GameBoxPosition = new GameBoxVector3(720f, 0f, 720f);
            states[0] = State(road);
            map.Refresh();
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            Assert.That(map.GetOwner(0, 60, 60), Is.EqualTo(-1), "Only the pending Common fill can release its clear phase.");
            map.EndScriptObjectMovement(road.Id);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero, "Native fill does not remove an older explicit Road island.");
            Assert.That(map.GetOwner(0, 60, 60), Is.Zero);
        }

        [Test]
        public void RoadClearJournalsEvenIdenticalEmptyWritesForLegacyRewind()
        {
            ScnObjectInfo drift = Road(1);
            ScnObjectInfo retained = Road(2);
            var states = new[] { State(drift), State(retained) };
            NativeMinimapObjectMap map = Create(new[] { drift, retained }, states);
            object checkpoint = map.CaptureLegacyObjectOwnership();
            map.WriteNativeRoadFootprint(drift.Id, clear: true, effectiveMapLayer: 0);
            map.WriteNativeRoadFootprint(retained.Id, clear: true, effectiveMapLayer: 0);
            map.RestoreLegacyObjectOwnership(checkpoint, new[] { (int)drift.Id });
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1),
                "At this writer-primitive boundary, retained FF-over-FF must erase the restored baseline owner.");
            Assert.That(map.Refresh(), Is.False);
        }

        [Test]
        public void CurrentInfoProjectionAndEffectiveOwnerLayerRemainIndependent()
        {
            ScnObjectInfo road = Road(1);
            var states = new[] { State(road) };
            NativeMinimapObjectMap map = Create(new[] { road }, states,
                new[] { Layer(64), Layer(40, new GameBoxVector3(120f, 0f, 120f)) });
            map.BeginNativeObjectPoseUpdate(road.Id);
            road.LayerIndex = 1;
            states[0] = State(road);
            map.WriteNativeRoadFootprint(road.Id, clear: false, effectiveMapLayer: 0);
            Assert.That(map.GetOwner(0, 20, 20), Is.Zero, "Projection follows copied Info layer1 origin.");
            Assert.That(map.GetOwner(1, 20, 20), Is.EqualTo(-1), "A copied Info.layer does not itself change m_pmap.");
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            map.WriteNativeRoadFootprint(road.Id, clear: true, effectiveMapLayer: 0);
            Assert.That(map.GetOwner(0, 20, 20), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            map.EndNativeObjectPoseUpdate(road.Id);
        }

        [Test]
        public void InvalidRoadWriterTargetsCannotModifyAnotherAllocationOrLayer()
        {
            ScnObjectInfo road = Road(1);
            ScnObjectInfo other = Road(2);
            other.Type = SceneObjectType.Shakeable;
            var states = new[] { State(road), State(other) };
            NativeMinimapObjectMap map = Create(new[] { road, other }, states);
            int[] initial = Grid(map);
            map.WriteNativeRoadFootprint(255, true, 0);
            map.WriteNativeRoadFootprint(other.Id, true, 0);
            map.WriteNativeRoadFootprint(road.Id, true, -1);
            map.WriteNativeRoadFootprint(road.Id, true, 2);
            road.LayerIndex = byte.MaxValue;
            states[0] = State(road);
            map.WriteNativeRoadFootprint(road.Id, true, 0);
            CollectionAssert.AreEqual(initial, Grid(map));
        }

        [Test]
        public void OwnerQueryReturnsAuthoredIdsRatherThanAllocationIndexesAndDoesNotAssumeTheAabbOwner()
        {
            ScnObjectInfo road = Road(44);
            ScnObjectInfo later = Road(63);
            var states = new[] { State(road), State(later) };
            NativeMinimapObjectMap map = Create(new[] { road, later }, states);
            Assert.That(map.TryGetObjectOwnerId(0, 30, 30, out int id), Is.True);
            Assert.That(id, Is.EqualTo(63), "The later allocation owns this overlap, not the first Road's AABB.");
            Assert.That(map.TryGetObjectOwnerId(1, 30, 30, out _), Is.False);
            Assert.That(map.TryGetObjectOwnerId(0, 1, 1, out _), Is.False);
            Assert.That(map.TryGetObjectOwnerId(0, -1, 30, out _), Is.False);
            Assert.That(map.TryGetObjectOwnerId(2, 30, 30, out _), Is.False);
            map.WriteNativeRoadFootprint(later.Id, true, 0);
            Assert.That(map.TryGetObjectOwnerId(0, 30, 30, out _), Is.False,
                "Clearing cannot reveal a previously overwritten allocation.");
        }

        [Test]
        public void RoadOwnerAndOrdinaryPassabilityAreSeparateFromAnotherOwnerOrAnUnownedTile()
        {
            ScnObjectInfo road = Road(44);
            ScnObjectInfo other = Road(63);
            other.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            var states = new[] { State(road), State(other) };
            NativeMinimapObjectMap map = Create(new[] { road, other }, states);
            Assert.That(map.TryGetNativeRoadPassability(road.Id, 0, 30, 30, 3, out bool passable), Is.True);
            Assert.That(passable, Is.True);
            Assert.That(map.TryGetNativeRoadPassability(road.Id, 0, 30, 30, 1, out passable), Is.True);
            Assert.That(passable, Is.False, "The same owner at NAV distance1 is a blocked match, not a fallback.");
            states[0] = State(road, nonBlocking: false);
            map.Refresh();
            Assert.That(map.TryGetNativeRoadPassability(road.Id, 0, 30, 30, 3, out passable), Is.True);
            Assert.That(passable, Is.False);
            Assert.That(map.TryGetNativeRoadPassability(road.Id, 0, 50, 50, 3, out passable), Is.False);
            Assert.That(passable, Is.False, "Another active Road cannot supply this Road's height.");
            Assert.That(map.TryGetNativeRoadPassability(road.Id, 0, 1, 1, 3, out _), Is.False);
        }

        [TestCase(0, true, 3, 17f)]
        [TestCase(1, true, 1, -30f)]
        [TestCase(2, true, 3, 17f)]
        [TestCase(3, true, 3, -30f)]
        [TestCase(-1, true, 3, 17f)]
        [TestCase(int.MinValue, true, 3, 17f)]
        [TestCase(int.MaxValue, true, 1, -30f)]
        [TestCase(1, false, 3, 0f)]
        public void RoadGroundHeightUsesSignedCountAndLiveCango(int countBits, bool nonBlocking, int distance,
            float expectedGameBoxHeight)
        {
            ScnObjectInfo road = Road(1);
            road.GameBoxPosition.Y = -30f;
            var states = new[] { State(road, count: countBits, nonBlocking: nonBlocking) };
            NavLayer layer = Layer(64);
            for (int i = 0; i < layer.Tiles.Length; i++)
            {
                layer.Tiles[i].DistanceToNearestObstacle = (byte)distance;
                layer.Tiles[i].GameBoxYPosition = 17f;
            }
            NativeMinimapObjectMap map = Create(new[] { road }, states, new[] { layer });
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            float height = map.GetGroundHeight(0, new GameBoxVector3(366f, 0f, 366f).ToUnityPosition());
            Assert.That(height, Is.EqualTo(expectedGameBoxHeight / 20f).Within(0.00001f));
        }

        private static NativeMinimapObjectMap Create(ScnObjectInfo[] objects,
            NativeMinimapObjectMap.ObjectSnapshot[] states, NavLayer[] layers = null) => new(
                new ScnSceneInfo { CityName = "m06", SceneName = "2", SceneType = SceneType.Maze },
                layers ?? new[] { Layer(64), Layer(64) }, objects, index => states[index],
                _ => new NativeMinimapObjectMap.NativeObb(new Vector3(72f, 48f, 72f), Matrix4x4.identity));

        private static NavLayer Layer(int size, GameBoxVector3 min = default)
        {
            var layer = new NavLayer { Width = size, Height = size, GameBoxMinWorldPosition = min, Tiles = new NavTile[size * size] };
            for (int i = 0; i < layer.Tiles.Length; i++)
                layer.Tiles[i].DistanceToNearestObstacle = 3;
            return layer;
        }

        private static ScnObjectInfo Road(byte id) => new()
        {
            Id = id,
            Type = SceneObjectType.RoadElevatorOrBlocker,
            Name = "road.pol",
            InitActive = 1,
            Times = 255,
            GameBoxPosition = new GameBoxVector3(360f, 0f, 360f),
            Parameters = new[] { -10, 0, 30, 0, 1, 1 },
        };

        private static NativeMinimapObjectMap.ObjectSnapshot State(ScnObjectInfo info, int count = 0,
            bool nonBlocking = true, bool active = true) => new(info, active,
                new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z),
                NativeMinimapObjectMap.NativeRotation(info), count, nonBlocking);

        private static int[] Grid(NativeMinimapObjectMap map) => Enumerable.Range(0, 2)
            .SelectMany(layer => Enumerable.Range(0, 64 * 64).Select(at => map.GetOwner(layer, at % 64, at / 64))).ToArray();
    }
}
#endif
