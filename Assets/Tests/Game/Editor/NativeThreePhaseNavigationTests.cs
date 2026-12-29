// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Extensions;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class NativeThreePhaseNavigationTests
    {
        [Test]
        public void RestoreClearsTheLiveStoredRectBeforeCopyAndTheSavedStoredRectAfterCopy()
        {
            ScnObjectInfo bridge = Bridge(10, 240f);
            bridge.TileMapTriggerRect = new GameBoxRect(3, 3, 5, 5);
            ScnObjectInfo later = Overlay(20, new GameBoxRect(0, 0, 63, 63));
            var states = new[] { State(bridge), State(later) };
            NativeMinimapObjectMap map = Create(new[] { bridge, later }, states);
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(1));
            Assert.That(map.GetOwner(0, 20, 20), Is.EqualTo(1));
            Assert.That(map.PrepareNativeThreePhaseRestore(bridge.Id, 0), Is.True);
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(-1));
            Assert.That(map.GetDistance(0, 4, 4, 7), Is.Zero);
            Assert.That(map.GetOwner(0, 20, 20), Is.Zero,
                "Pre-copy SetRectFloor reasserts the current rect even during a clear.");
            Assert.That(map.GetOwner(0, 36, 36), Is.EqualTo(1));
            bridge.GameBoxPosition = new GameBoxVector3(600f, 40f, 600f);
            bridge.TileMapTriggerRect = new GameBoxRect(35, 35, 37, 37);
            states[0] = State(bridge);
            Assert.That(map.UpdateNativeThreePhaseFootprint(bridge.Id, 0, bridge.TileMapTriggerRect, out GameBoxRect next), Is.True);
            Assert.That(next, Is.EqualTo(new GameBoxRect(47, 47, 52, 52)));
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(-1));
            Assert.That(map.GetOwner(0, 20, 20), Is.Zero);
            Assert.That(map.GetOwner(0, 36, 36), Is.EqualTo(-1));
            Assert.That(map.GetDistance(0, 36, 36, 7), Is.Zero);
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            Assert.That(map.GetDistance(0, 50, 50, 7), Is.EqualTo(3));
            Assert.That(map.GetOwner(0, 40, 40), Is.EqualTo(1));
            bridge.TileMapTriggerRect = next;
            states[0] = State(bridge);
            Assert.That(map.Refresh(), Is.False, "Info.rect synchronization alone is not another native writer.");
        }

        [Test]
        public void InitialStoredRectSynchronizationDoesNotRepaintAnOverwrittenCreateFootprint()
        {
            ScnObjectInfo bridge = Bridge(10, 360f);
            bridge.TileMapTriggerRect = new GameBoxRect(3, 3, 5, 5);
            ScnObjectInfo later = Overlay(20, new GameBoxRect(27, 27, 32, 32));
            var states = new[] { State(bridge), State(later) };
            NativeMinimapObjectMap map = Create(new[] { bridge, later }, states);
            Assert.That(map.TryGetNativeThreePhaseStoredRect(bridge.Id, out GameBoxRect stored), Is.True);
            Assert.That(stored, Is.EqualTo(new GameBoxRect(27, 27, 32, 32)));
            bridge.TileMapTriggerRect = stored;
            states[0] = State(bridge);
            Assert.That(map.Refresh(), Is.False);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1),
                "Copying the native Create rect into live Info is metadata, not a second FillMapRect.");
        }

        [Test]
        public void AZeroMovementCallbackPreservesTheFourOwnerWritesAndTwoDistanceWrites()
        {
            ScnObjectInfo bridge = Bridge(10, 360f);
            bridge.TileMapTriggerRect = new GameBoxRect(27, 27, 32, 32);
            ScnObjectInfo later = Overlay(20, bridge.TileMapTriggerRect);
            var states = new[] { State(bridge), State(later) };
            NativeMinimapObjectMap map = Create(new[] { bridge, later }, states);
            object checkpoint = map.CaptureLegacyObjectOwnership();
            Assert.That(map.UpdateNativeThreePhaseFootprint(bridge.Id, 0, bridge.TileMapTriggerRect, out GameBoxRect next), Is.True);
            Assert.That(next, Is.EqualTo(bridge.TileMapTriggerRect));
            CollectionAssert.AreEqual(new[] { -1, 0, 0, 0 }, MutationValues(checkpoint, distance: false, at: 30 + 30 * 64));
            CollectionAssert.AreEqual(new[] { 0, 3 }, MutationValues(checkpoint, distance: true, at: 30 + 30 * 64));
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            map.DiscardLegacyObjectOwnership(checkpoint);
        }

        [TestCase(1f)]
        [TestCase(.25f)]
        public void PositiveRawP5UpdatesTheStoredRectWithoutTouchingAnyOwnerOrDistance(float p5)
        {
            ScnObjectInfo bridge = Bridge(10, 360f);
            bridge.RawParameters[5] = p5;
            bridge.Parameters[5] = Convert.ToInt32(p5);
            bridge.TileMapTriggerRect = new GameBoxRect(3, 3, 5, 5);
            ScnObjectInfo later = Overlay(20, new GameBoxRect(0, 0, 63, 63));
            var states = new[] { State(bridge), State(later) };
            NativeMinimapObjectMap map = Create(new[] { bridge, later }, states);
            int[] before = Grid(map);
            map.BeginNativeObjectPoseUpdate(bridge.Id);
            Assert.That(map.PrepareNativeThreePhaseRestore(bridge.Id, 0), Is.True);
            bridge.GameBoxPosition = new GameBoxVector3(600f, -50f, 600f);
            states[0] = State(bridge, active: false);
            Assert.That(map.UpdateNativeThreePhaseFootprint(bridge.Id, 0, bridge.TileMapTriggerRect, out GameBoxRect next), Is.True);
            Assert.That(next, Is.EqualTo(new GameBoxRect(47, 47, 52, 52)));
            Assert.That(map.TryGetNativeThreePhaseStoredRect(bridge.Id, out GameBoxRect stored), Is.True);
            Assert.That(stored, Is.EqualTo(next));
            CollectionAssert.AreEqual(before, Grid(map));
            bridge.TileMapTriggerRect = next;
            states[0] = State(bridge, active: false);
            map.EndNativeObjectPoseUpdate(bridge.Id);
            Assert.That(map.Refresh(), Is.False);
            CollectionAssert.AreEqual(before, Grid(map));
        }

        [TestCase(1f)]
        [TestCase(.25f)]
        public void PositiveRawP5StartsWithNoFootprintAndCommon90CannotWriteCells(float p5)
        {
            ScnObjectInfo bridge = Bridge(10, 240f);
            bridge.RawParameters[5] = p5;
            bridge.Parameters[5] = Convert.ToInt32(p5);
            bridge.TileMapTriggerRect = new GameBoxRect(3, 3, 5, 5);
            var states = new[] { State(bridge) };
            NativeMinimapObjectMap map = Create(new[] { bridge }, states);
            int[] untouched = Enumerable.Range(0, 64 * 64).SelectMany(_ => new[] { -1, 7 }).ToArray();
            CollectionAssert.AreEqual(untouched, Grid(map),
                "Native Create stores the rect but does not paint even when the integer view rounded p5 to zero.");
            object checkpoint = map.CaptureLegacyObjectOwnership();
            map.BeginScriptObjectMovement(bridge.Id);
            CollectionAssert.AreEqual(untouched, Grid(map), "Common54 clear with positive raw p5 is also metadata-only.");
            bridge.GameBoxPosition = new GameBoxVector3(600f, 20f, 600f);
            states[0] = State(bridge);
            map.Refresh();
            map.EndScriptObjectMovement(bridge.Id);
            CollectionAssert.AreEqual(untouched, Grid(map), "The pending Common54 fill must not write any owner or distance.");
            Assert.That(map.TryGetNativeThreePhaseStoredRect(bridge.Id, out GameBoxRect current), Is.True);
            Assert.That(current, Is.EqualTo(new GameBoxRect(47, 47, 52, 52)));
            Assert.That(map.Refresh(), Is.False);
            CollectionAssert.AreEqual(Array.Empty<int>(), MutationValues(checkpoint, distance: false, at: 50 + 50 * 64));
            CollectionAssert.AreEqual(Array.Empty<int>(), MutationValues(checkpoint, distance: true, at: 50 + 50 * 64));
            map.DiscardLegacyObjectOwnership(checkpoint);
        }

        [Test]
        public void LiveAndSavedP5AreConsumedAtTheirOwnRestoreStage()
        {
            ScnObjectInfo bridge = Bridge(10, 240f);
            bridge.TileMapTriggerRect = new GameBoxRect(3, 3, 5, 5);
            ScnObjectInfo later = Overlay(20, new GameBoxRect(0, 0, 63, 63));
            var states = new[] { State(bridge), State(later) };
            NativeMinimapObjectMap map = Create(new[] { bridge, later }, states);
            Assert.That(map.PrepareNativeThreePhaseRestore(bridge.Id, 0), Is.True);
            bridge.RawParameters = (float[])bridge.RawParameters.Clone();
            bridge.RawParameters[5] = 1f;
            bridge.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            bridge.TileMapTriggerRect = new GameBoxRect(35, 35, 37, 37);
            states[0] = State(bridge);
            Assert.That(map.UpdateNativeThreePhaseFootprint(bridge.Id, 0, bridge.TileMapTriggerRect, out _), Is.True);
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(-1), "The live p5=0 pre-copy clear already happened.");
            Assert.That(map.GetOwner(0, 36, 36), Is.EqualTo(1), "The saved p5=1 callback does not clear its old rect.");
            Assert.That(map.GetOwner(0, 50, 50), Is.EqualTo(1));
        }

        [Test]
        public void InfoProjectionStoredRightBottomAndEffectiveOwnerLayerRemainIndependent()
        {
            ScnObjectInfo bridge = Bridge(10, 180f);
            bridge.LayerIndex = 1;
            bridge.TileMapTriggerRect = new GameBoxRect(2, 2, 3, 3);
            var states = new[] { State(bridge) };
            NativeMinimapObjectMap map = Create(new[] { bridge }, states,
                new[] { Layer(64), Layer(32, new GameBoxVector3(120f, 0f, 120f)) });
            map.BeginNativeObjectPoseUpdate(bridge.Id);
            bridge.GameBoxPosition = new GameBoxVector3(480f, 0f, 480f);
            states[0] = State(bridge);
            Assert.That(map.UpdateNativeThreePhaseFootprint(bridge.Id, 0, bridge.TileMapTriggerRect, out GameBoxRect next), Is.True);
            Assert.That(next, Is.EqualTo(new GameBoxRect(27, 27, 31, 31)));
            Assert.That(map.GetOwner(0, 32, 30), Is.Zero,
                "SetRectFloor uses the current untrimmed rect for the owner reassertion.");
            Assert.That(map.GetDistance(0, 32, 30, 7), Is.EqualTo(7),
                "The distance writer uses the stored rect, trimmed to projection layer1.");
            Assert.That(map.GetDistance(0, 30, 30, 7), Is.EqualTo(3));
            Assert.That(map.GetDistance(1, 30, 30, 7), Is.EqualTo(7));
            Assert.That(map.GetOwner(1, 30, 30), Is.EqualTo(-1));
            bridge.GameBoxPosition = new GameBoxVector3(108f, 0f, 108f);
            bridge.TileMapTriggerRect = next;
            states[0] = State(bridge);
            Assert.That(map.UpdateNativeThreePhaseFootprint(bridge.Id, 0, next, out next), Is.True);
            Assert.That(next.Left, Is.EqualTo(-3));
            Assert.That(next.Top, Is.EqualTo(-3));
            map.EndNativeObjectPoseUpdate(bridge.Id);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FreshAndCommonFillClipStoredDistanceToTheProjectionLayerButKeepTheCurrentRect(bool moveWithCommon)
        {
            ScnObjectInfo bridge = Bridge(10, moveWithCommon ? 180f : 480f);
            bridge.LayerIndex = 1;
            var states = new[] { State(bridge) };
            NativeMinimapObjectMap map = Create(new[] { bridge }, states,
                new[] { Layer(64), Layer(32, new GameBoxVector3(120f, 0f, 120f)) });
            if (moveWithCommon)
            {
                map.BeginScriptObjectMovement(bridge.Id);
                bridge.GameBoxPosition = new GameBoxVector3(480f, 0f, 480f);
                states[0] = State(bridge);
                map.Refresh();
                map.EndScriptObjectMovement(bridge.Id);
            }
            Assert.That(map.TryGetNativeThreePhaseStoredRect(bridge.Id, out GameBoxRect stored), Is.True);
            Assert.That(stored, Is.EqualTo(new GameBoxRect(27, 27, 31, 31)));
            Assert.That(map.GetOwner(1, 30, 30), Is.Zero);
            Assert.That(map.GetDistance(0, 30, 30, 7), Is.EqualTo(3));
            Assert.That(map.GetDistance(0, 32, 30, 7), Is.EqualTo(7),
                "Native distance uses the cropped Info rect N, not the wider current rect C.");
        }

        [Test]
        public void ACallbackAndObserverLeaseDoNotReleasePendingCommon90Suppression()
        {
            ScnObjectInfo bridge = Bridge(10, 240f);
            var states = new[] { State(bridge) };
            NativeMinimapObjectMap map = Create(new[] { bridge }, states);
            map.BeginScriptObjectMovement(bridge.Id);
            map.BeginNativeObjectPoseUpdate(bridge.Id);
            bridge.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            states[0] = State(bridge);
            Assert.That(map.UpdateNativeThreePhaseFootprint(bridge.Id, 0, new GameBoxRect(17, 17, 22, 22), out GameBoxRect next), Is.True);
            bridge.TileMapTriggerRect = next;
            states[0] = State(bridge);
            map.EndNativeObjectPoseUpdate(bridge.Id);
            bridge.GameBoxPosition = new GameBoxVector3(720f, 0f, 720f);
            states[0] = State(bridge);
            map.Refresh();
            Assert.That(map.GetOwner(0, 50, 50), Is.Zero);
            Assert.That(map.GetOwner(0, 60, 60), Is.EqualTo(-1));
            map.EndScriptObjectMovement(bridge.Id);
            Assert.That(map.GetOwner(0, 60, 60), Is.Zero);
        }

        [Test]
        public void LegacyRewindKeepsRetainedEmptyOverEmptyWritesAndRestoresDriftRectMetadata()
        {
            ScnObjectInfo drift = Bridge(10, 240f);
            ScnObjectInfo retained = Bridge(20, 360f);
            ScnObjectInfo later = Overlay(30, new GameBoxRect(3, 3, 5, 5));
            var states = new[] { State(drift), State(retained), State(later) };
            NativeMinimapObjectMap map = Create(new[] { drift, retained, later }, states);
            object checkpoint = map.CaptureLegacyObjectOwnership();
            drift.GameBoxPosition = new GameBoxVector3(600f, 0f, 600f);
            states[0] = State(drift);
            Assert.That(map.UpdateNativeThreePhaseFootprint(drift.Id, 0, later.TileMapTriggerRect, out _), Is.True);
            Assert.That(map.UpdateNativeThreePhaseFootprint(retained.Id, 0, later.TileMapTriggerRect, out _), Is.True);
            drift.GameBoxPosition = new GameBoxVector3(240f, 0f, 240f);
            states[0] = State(drift);
            map.RestoreLegacyObjectOwnership(checkpoint, new[] { (int)drift.Id });
            Assert.That(map.GetOwner(0, 4, 4), Is.EqualTo(-1));
            Assert.That(map.GetDistance(0, 4, 4, 7), Is.Zero);
            Assert.That(map.TryGetNativeThreePhaseStoredRect(drift.Id, out GameBoxRect restored), Is.True);
            Assert.That(restored, Is.EqualTo(new GameBoxRect(17, 17, 22, 22)));
            Assert.That(map.TryGetNativeThreePhaseStoredRect(retained.Id, out GameBoxRect kept), Is.True);
            Assert.That(kept, Is.EqualTo(new GameBoxRect(27, 27, 32, 32)));
        }

        [TestCase(0f, 17f)]
        [TestCase(.999f, 17f)]
        [TestCase(1f, 52f)]
        [TestCase(1.9f, 52f)]
        [TestCase(2f, 17f)]
        public void GroundHeightUsesTruncatedGroupAxisAndIncludesHiddenSwitches(float axis, float expected)
        {
            ScnObjectInfo bridge = Bridge(10, 360f);
            bridge.GameBoxPosition.Y = 35f;
            // The native group is one byte. High padding is covered by the
            // raw reader regression; the former managed258 could not exist.
            bridge.LinkedObjectGroupId = 2;
            ScnObjectInfo source = Overlay(20, new GameBoxRect(0, 0, 0, 0));
            source.Type = SceneObjectType.ThreePhaseSwitch;
            source.RawParameters = new[] { 2.9f, axis, 74.6f, 0f, 0f, 0f };
            source.Parameters = Array.ConvertAll(source.RawParameters, Convert.ToInt32);
            var states = new[] { State(bridge), State(source, active: false) };
            NativeMinimapObjectMap map = Create(new[] { bridge, source }, states);
            Assert.That(map.GetGroundHeight(0, new GameBoxVector3(366f, 0f, 366f).ToUnityPosition()),
                Is.EqualTo(expected / 20f).Within(.00001f));
        }

        [Test]
        public void VerticalBridgeMovementInvalidatesMonsterRoutesWithoutRepainting()
        {
            var layers = new[] { Layer(64) };
            var bridge = Bridge(10, 360f);
            var states = new[] { State(bridge) };
            var owners = Create(new[] { bridge }, states, layers);
            var map = new Scene.Tilemap(new NavFile(layers, null)) { GroundOwners = owners };
            long version = map.MonsterRouteVersion;
            long paint = owners.PaintVersion;
            owners.BeginNativeObjectPoseUpdate(bridge.Id);
            bridge.GameBoxPosition.Y += 35f;
            states[0] = State(bridge);
            owners.EndNativeObjectPoseUpdate(bridge.Id);
            Assert.That(owners.PaintVersion, Is.EqualTo(paint));
            Assert.That(map.MonsterRouteVersion, Is.GreaterThan(version));
        }

        [Test]
        public void InvalidTargetsAndUnavailableBoundsCannotModifyTheGridOrReplaceTheInputRect()
        {
            ScnObjectInfo bridge = Bridge(10, 360f);
            ScnObjectInfo other = Overlay(20, new GameBoxRect(3, 3, 5, 5));
            var states = new[] { State(bridge), State(other) };
            NativeMinimapObjectMap map = Create(new[] { bridge, other }, states);
            int[] before = Grid(map);
            Assert.That(map.TryGetNativeThreePhaseStoredRect(255, out _), Is.False);
            Assert.That(map.TryGetNativeThreePhaseStoredRect(other.Id, out _), Is.False);
            GameBoxRect old = new(1, 2, 3, 4);
            foreach ((int id, int layer) in new[] { (255, 0), ((int)other.Id, 0), ((int)bridge.Id, -1), ((int)bridge.Id, 2) })
            {
                Assert.That(map.PrepareNativeThreePhaseRestore(id, layer), Is.False);
                Assert.That(map.UpdateNativeThreePhaseFootprint(id, layer, old, out GameBoxRect next), Is.False);
                Assert.That(next, Is.EqualTo(old));
            }
            CollectionAssert.AreEqual(before, Grid(map));
            var missing = new NativeMinimapObjectMap(Scene(), new[] { Layer(64) }, new[] { bridge },
                _ => State(bridge), _ => null);
            Assert.That(missing.TryGetNativeThreePhaseStoredRect(bridge.Id, out _), Is.False);
            Assert.That(missing.PrepareNativeThreePhaseRestore(bridge.Id, 0), Is.False);
            Assert.That(missing.UpdateNativeThreePhaseFootprint(bridge.Id, 0, old, out _), Is.False);
            Assert.That(missing.UnsupportedObjectIds, Does.Contain((int)bridge.Id));
        }

        private static NativeMinimapObjectMap Create(ScnObjectInfo[] objects,
            NativeMinimapObjectMap.ObjectSnapshot[] states, NavLayer[] layers = null) => new(
            Scene(), layers ?? new[] { Layer(64) }, objects, index => states[index],
            _ => new NativeMinimapObjectMap.NativeObb(new Vector3(72f, 48f, 72f), Matrix4x4.identity));

        private static ScnSceneInfo Scene() => new() { CityName = "m13", SceneName = "1", SceneType = SceneType.Maze };

        private static NavLayer Layer(int size, GameBoxVector3 min = default)
        {
            var layer = new NavLayer { Width = size, Height = size, GameBoxMinWorldPosition = min, Tiles = new NavTile[size * size] };
            for (int i = 0; i < layer.Tiles.Length; i++)
            {
                layer.Tiles[i].DistanceToNearestObstacle = 7;
                layer.Tiles[i].GameBoxYPosition = 17f;
            }
            return layer;
        }

        private static ScnObjectInfo Bridge(byte id, float coordinate) => new()
        {
            Id = id,
            Type = SceneObjectType.ThreePhaseBridge,
            Name = "bridge.pol",
            InitActive = 1,
            Times = 255,
            GameBoxPosition = new GameBoxVector3(coordinate, 0f, coordinate),
            Parameters = new int[6],
            RawParameters = new float[6],
        };

        private static ScnObjectInfo Overlay(byte id, GameBoxRect rect) => new()
        {
            Id = id,
            Type = SceneObjectType.AutoTrigger,
            Name = string.Empty,
            InitActive = 1,
            Times = 255,
            TileMapTriggerRect = rect,
            Parameters = new int[6],
            RawParameters = new float[6],
        };

        private static NativeMinimapObjectMap.ObjectSnapshot State(ScnObjectInfo info, bool active = true) => new(info, active,
            new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z), NativeMinimapObjectMap.NativeRotation(info));

        private static int[] Grid(NativeMinimapObjectMap map) => Enumerable.Range(0, 64 * 64)
            .SelectMany(at => new[] { map.GetOwner(0, at % 64, at / 64), map.GetDistance(0, at % 64, at / 64, 7) }).ToArray();

        private static int[] MutationValues(object checkpoint, bool distance, int at)
        {
            var values = new List<int>();
            foreach (object mutation in (IEnumerable)checkpoint.GetType().GetField("Mutations", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(checkpoint))
            {
                Type type = mutation.GetType();
                if ((bool)type.GetField("Distance", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mutation) == distance &&
                    (int)type.GetField("At", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mutation) == at)
                    values.Add((int)type.GetField("Value", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(mutation));
            }
            return values.ToArray();
        }
    }
}
#endif
