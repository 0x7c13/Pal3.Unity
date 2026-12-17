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
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class NativeDoorNavigationTests
    {
        [Test]
        public void CangoAndVisibilityChangesPreserveBothDoorAndLaterOwners()
        {
            ScnObjectInfo door = Door();
            ScnObjectInfo later = Obstacle();
            var states = new[] { State(door), State(later) };
            NativeMinimapObjectMap map = Create(new[] { door, later }, states);
            int[] owners = Owners(map);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(1));
            Assert.That(map.GetOwner(0, 27, 30), Is.Zero);
            foreach (bool active in new[] { true, false, true })
            {
                foreach (bool open in new[] { true, false })
                {
                    door.SwitchState = open ? (byte)1 : (byte)0;
                    states[0] = State(door, open, active);
                    map.Refresh();
                    CollectionAssert.AreEqual(owners, Owners(map),
                        "Changing cango or visibility cannot insert an earlier owner over a later one.");
                    Assert.That(map.CanGoMovementTile(0, 27, 30, 3), Is.EqualTo(open || !active));
                    var closed = map.GetClosedDoorTiles(0);
                    Assert.That(closed.Contains(new Vector2Int(27, 30)), Is.EqualTo(active && !open));
                    Assert.That(closed.Contains(new Vector2Int(30, 30)), Is.False, "Only the current owner can block as a door.");
                    Assert.That(map.CanGoMovementTile(0, 27, 30, 1), Is.False,
                        "A door never replaces the NAV distance>1 requirement with OR.");
                    Assert.That(map.CanGoMovementTile(0, 30, 30, 3), Is.False,
                        "The later active obstacle remains the owner regardless of the door state.");
                }
            }
        }

        [Test]
        public void CangoChangesDoNotReleaseAnExplicitCommonClearPhase()
        {
            ScnObjectInfo door = Door();
            var states = new[] { State(door) };
            NativeMinimapObjectMap map = Create(new[] { door }, states);
            map.BeginScriptObjectMovement(door.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            foreach (bool active in new[] { false, true })
            {
                states[0] = State(door, true, active);
                map.Refresh();
                Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
                Assert.That(map.CanGoMovementTile(0, 30, 30, 3), Is.True);
            }
            map.EndScriptObjectMovement(door.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            states[0] = State(door);
            map.Refresh();
            Assert.That(map.GetOwner(0, 30, 30), Is.Zero);
            Assert.That(map.CanGoMovementTile(0, 30, 30, 3), Is.False);
        }

        [Test]
        public void LegacyRewindKeepsNonDriftClearHistoryWhileSynchronizingDoorCango()
        {
            ScnObjectInfo door = Door();
            ScnObjectInfo later = Obstacle();
            var states = new[] { State(door), State(later) };
            NativeMinimapObjectMap map = Create(new[] { door, later }, states);
            int doorCount = Owners(map).Count(owner => owner == 0);
            object checkpoint = map.CaptureLegacyObjectOwnership();
            map.BeginScriptObjectMovement(later.Id);
            int[] cleared = Owners(map);
            int remaining = Array.FindIndex(cleared, owner => owner == 0);
            Assert.That(remaining, Is.GreaterThanOrEqualTo(0), "The narrow later clear must leave some of the wider door footprint.");
            Assert.That(cleared.Count(owner => owner == 0), Is.LessThan(doorCount),
                "The later native clear must also erase part of the earlier door.");
            var remainingCell = new Vector2Int(remaining % 64, remaining / 64);
            states[0] = State(door, true);
            map.Refresh();
            map.RestoreLegacyObjectOwnership(checkpoint, new[] { (int)door.Id });
            CollectionAssert.AreEqual(cleared, Owners(map),
                "Rewinding a door must replay the other writer's unconditional clear, including erased door cells.");
            Assert.That(map.Refresh(), Is.False);
            CollectionAssert.AreEqual(cleared, Owners(map));
            Assert.That(map.CanGoMovementTile(0, remainingCell.x, remainingCell.y, 3), Is.True,
                "The restored ownership history and the current live cango are separate state.");
            states[0] = State(door);
            map.Refresh();
            CollectionAssert.AreEqual(cleared, Owners(map));
            Assert.That(map.CanGoMovementTile(0, remainingCell.x, remainingCell.y, 3), Is.False);
        }

        [Test]
        public void DoorCangoRefreshDoesNotUndoTransferredLayerOrRetainPlacement()
        {
            ScnObjectInfo door = Door();
            var states = new[] { State(door) };
            NativeMinimapObjectMap map = Create(new[] { door }, states);
            map.BeginNativeObjectPoseUpdate(door.Id);
            door.LayerIndex = 1;
            states[0] = State(door);
            map.TransferNativeObjectLayer(door.Id, 0, 1, 1);
            map.EndNativeObjectPoseUpdate(door.Id);
            Assert.That(map.GetOwner(0, 30, 30), Is.EqualTo(-1));
            Assert.That(map.GetOwner(1, 30, 30), Is.Zero);
            Assert.That(map.GetClosedDoorTiles(0), Is.Empty);
            Assert.That(map.GetClosedDoorTiles(1), Does.Contain(new Vector2Int(30, 30)));
            int[] owners = Owners(map);
            states[0] = State(door, true);
            map.ReplayScriptObjectRestore(door.Id, NativeObjectRestorePlacement.RetainCreated);
            map.Refresh();
            CollectionAssert.AreEqual(owners, Owners(map));
            Assert.That(map.CanGoMovementTile(1, 30, 30, 3), Is.True);
            Assert.That(map.GetClosedDoorTiles(1), Is.Empty);
            Assert.That(map.CanGoMovementTile(1, 30, 30, 1), Is.False);
        }

        private static NativeMinimapObjectMap Create(ScnObjectInfo[] objects,
            NativeMinimapObjectMap.ObjectSnapshot[] states)
        {
            var layers = new[] { Layer(), Layer() };
            return new NativeMinimapObjectMap(new ScnSceneInfo { CityName = "m19", SceneName = "2" },
                layers, objects, index => states[index],
                info => new NativeMinimapObjectMap.NativeObb(
                    info.Type == SceneObjectType.Door ? new Vector3(96f, 60f, 96f) : new Vector3(36f, 60f, 36f),
                    Matrix4x4.identity));
        }

        private static NavLayer Layer()
        {
            var layer = new NavLayer { Width = 64, Height = 64, Tiles = new NavTile[64 * 64] };
            for (int i = 0; i < layer.Tiles.Length; i++)
                layer.Tiles[i].DistanceToNearestObstacle = 3;
            return layer;
        }

        private static ScnObjectInfo Door() => new()
        {
            Id = 9,
            Type = SceneObjectType.Door,
            Name = "_B.CVD",
            InitActive = 1,
            Times = 255,
            GameBoxPosition = new GameBoxVector3(360f, 0f, 360f),
            Parameters = new[] { 0, 1, 1, 0, 0, 0 },
        };

        private static ScnObjectInfo Obstacle() => new()
        {
            Id = 20,
            Type = SceneObjectType.AutoTrigger,
            Name = "obstacle.pol",
            InitActive = 1,
            Times = 255,
            GameBoxPosition = new GameBoxVector3(360f, 0f, 360f),
            TileMapTriggerRect = new GameBoxRect(30, 30, 32, 32),
            Parameters = new int[6],
        };

        private static NativeMinimapObjectMap.ObjectSnapshot State(ScnObjectInfo info, bool open = false,
            bool active = true) => new(info, active,
                new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z),
                NativeMinimapObjectMap.NativeRotation(info), nonBlocking: open);

        private static int[] Owners(NativeMinimapObjectMap map)
        {
            var result = new int[64 * 64 * 2];
            for (int layer = 0; layer < 2; layer++)
                for (int y = 0; y < 64; y++)
                    for (int x = 0; x < 64; x++)
                        result[layer * 64 * 64 + x + y * 64] = map.GetOwner(layer, x, y);
            return result;
        }
    }
}
#endif
