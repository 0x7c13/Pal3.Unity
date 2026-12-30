// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using Command.Extensions;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;

    public sealed class ScenePatchTests
    {
        private static ScenePatch Room(string city, string room) =>
            ScenePatch.For(new ScnSceneInfo { CityName = city, SceneName = room });

        [Test]
        public void EarthOrbExclusionsMatchTheEntireCity()
        {
#if PAL3
            Assert.That(Room("M22", "1").CanUseEarthOrb(null), Is.False);
            Assert.That(Room("m22", "4").CanUseEarthOrb(null), Is.False);
            Assert.That(Room("M11", "1").CanUseEarthOrb(null), Is.True);
#elif PAL3A
            Assert.That(Room("m08", "1").CanUseEarthOrb(null), Is.False);
            Assert.That(Room("M11", "4").CanUseEarthOrb(null), Is.False);
            Assert.That(Room("m12", "1").CanUseEarthOrb(null), Is.True);
            using var variables = new Script.UserVariableManager();
            var mountain = Room("M02", "2");
            variables.Set(Core.Contract.Constants.ScriptConstants.MainStoryVariableId, 170900);
            Assert.That(mountain.CanUseEarthOrb(variables), Is.False);
            variables.Set(Core.Contract.Constants.ScriptConstants.MainStoryVariableId, 170901);
            Assert.That(mountain.CanUseEarthOrb(variables), Is.True);
#endif
        }

        [Test]
        public void PickupRequiresMatchingRoomObjectAndCurrentItem()
        {
#if PAL3
            var patch = Room("Q01", "Bn07");
            var item = new ScnObjectInfo { Id = 3, Parameters = new[] { 6005, 1 } };
#elif PAL3A
            var patch = Room("Q01", "N01");
            var item = new ScnObjectInfo { Id = 2, Parameters = new[] { 6341, 0 } };
#endif
            Assert.That(patch.PickupReach(item), Is.EqualTo(5.4f));
            Assert.That(Room("q01", "q01").PickupReach(item), Is.Null);
            item.Id++;
            Assert.That(patch.PickupReach(item), Is.Null);
            item.Id--;
            item.Parameters[0]++;
            Assert.That(patch.PickupReach(item), Is.Null);
#if PAL3
            item.Parameters[0]--;
            item.Parameters[1] = 0;
            Assert.That(patch.PickupReach(item), Is.Null);
#endif
        }

        [Test]
        public void NavigationUsesPrivateTilesAndComposesWithObjectRulesOnReentry()
        {
#if PAL3
            var patch = Room("M01", "1");
            const int width = 227, height = 239, x = 223, y = 235;
#elif PAL3A
            var patch = Room("M03", "1");
            const int width = 449, height = 518, x = 139, y = 230;
#endif
            var tiles = new NavTile[width * height];
            int index = y * width + x;
            tiles[index] = new NavTile { DistanceToNearestObstacle = 3, FloorType = FloorType.Jumpable };
            var source = new NavFile(new[] { new NavLayer { Width = width, Height = height, Tiles = tiles } }, null);
            for (int visit = 0; visit < 2; visit++)
            {
                var map = new Tilemap(source);
                patch.ConfigureNavigation(map);
                var changed = map.GetLayer(0).Tiles;
                Assert.That(changed, Is.Not.SameAs(tiles));
                patch.ConfigureNavigation(map);
                Assert.That(map.GetLayer(0).Tiles, Is.SameAs(changed));
#if PAL3
                Assert.That(changed[index].FloorType, Is.EqualTo(FloorType.Grass));
                Assert.That(patch.SuspensionBridgeBounds(default).center.z, Is.EqualTo(.3f));
#elif PAL3A
                Assert.That(changed[index].DistanceToNearestObstacle, Is.Zero);
                Assert.That(patch.UsesMeshCollider(new ScnObjectInfo { Id = 46 }), Is.True);
#endif
                Assert.That(tiles[index].FloorType, Is.EqualTo(FloorType.Jumpable));
                Assert.That(tiles[index].DistanceToNearestObstacle, Is.EqualTo(3));
                var other = new Tilemap(source);
                Room("M01", "2").ConfigureNavigation(other);
                Assert.That(other.GetLayer(0).Tiles, Is.SameAs(tiles));
            }
        }

        [Test]
        public void EmptyNavigationHasNoTilesToPatchOrRecover()
        {
            var map = new Tilemap(new NavFile(System.Array.Empty<NavLayer>(), null));
#if PAL3
            Room("m01", "1").ConfigureNavigation(map);
            Room("m17", "3").ConfigureNavigation(map);
            Room("q05", "n02").ConfigureNavigation(map);
            Assert.That(map.RestoreMainActorPosition(Vector3.one, 0, true), Is.EqualTo(Vector3.one));
#elif PAL3A
            Room("m03", "1").ConfigureNavigation(map);
            Assert.That(map.RestoreExitPosition(Vector3.one, 0), Is.EqualTo(Vector3.one));
#endif
        }

#if PAL3
        [Test]
        public void TombObjectIdsDoNotChangeOtherRoomsOrReplacementScripts()
        {
            var walkway = Room("M24", "3");
            var other = Room("m24", "2");
            var plate = new ScnObjectInfo { Id = 8, Times = byte.MaxValue, Name = "WZ05.CVD" };
            Assert.That(walkway.GravitySwitchUses(plate), Is.EqualTo(1));
            Assert.That(other.GravitySwitchUses(plate), Is.Null);
            plate.ScriptId = 1;
            Assert.That(walkway.GravitySwitchUses(plate), Is.Null);
            plate.ScriptId = 0;
            plate.Times = 2;
            Assert.That(walkway.GravitySwitchUses(plate), Is.Null);

            var box = new ScnObjectInfo { Id = 13 };
            Assert.That(walkway.AlignedLane(box.Id, -49.04671f), Is.EqualTo(-47.5f));
            Assert.That(other.AlignedLane(box.Id, -49.04671f), Is.Null);
            var deck = new Bounds(Vector3.one, new Vector3(3.5f, .7f, 1.3f));
            Assert.That(walkway.BoxDeck(box, default, deck).size.z, Is.EqualTo(deck.size.x));
            Assert.That(other.BoxDeck(box, default, deck), Is.EqualTo(deck));
        }

        [Test]
        public void BridgeCheckpointSkipsOnlyTheReplayedPair()
        {
            using var state = new State.SceneStateManager();
            var skipped = new HashSet<int> { 5 };
            var bridge = Room("M15", "c");
            bridge.BeforeRestore(state, false, skipped);
            Room("m15", "C1").BeforeRestore(state, true, skipped);
            Assert.That(skipped, Is.EquivalentTo(new[] { 5 }));

            bridge.BeforeRestore(state, true, skipped);
            Assert.That(skipped, Is.EquivalentTo(new[] { 5, 10, 14 }));
            Assert.That(bridge.MarksScriptObjectMoved(), Is.False);
            Assert.That(Room("m15", "C1").MarksScriptObjectMoved(), Is.False);
            Assert.That(Room("m14", "C").MarksScriptObjectMoved(), Is.True);
        }

        [Test]
        public void TowerResetOnlyForgetsSkippedStopsOnTransition()
        {
            using var state = new State.SceneStateManager();
            var skipped = new HashSet<int> { 2, 3, 27, 28 };
            foreach (int id in new[] { 2, 3, 4, 27, 28 })
                state.Execute(new SceneSaveGlobalObjectTimesCountCommand("m17", "7", id, 1));
            bool Saved(int id) => state.TryGetSceneObjectStateOverride("m17", "7", id, out _);

            var lift = Room("M17", "7");
            lift.AfterRestore(state, false, skipped);
            Assert.That(Saved(3) && Saved(27), Is.True);
            lift.AfterRestore(state, true, skipped);
            Assert.That(Saved(3) || Saved(27), Is.False);
            Assert.That(Saved(2) && Saved(4) && Saved(28), Is.True);
        }

        [TestCase("m19", .7f)]
        [TestCase("M20", .7f)]
        [TestCase("m25", .7f)]
        [TestCase("m21", 0f)]
        public void EncampLightMatchesTheCityAcrossRooms(string city, float expected)
        {
            var patch = ScenePatch.For(new ScnSceneInfo { CityName = city, SceneName = "1", LightMap = 1 });
            Assert.That(patch.EncampEmissiveFactor, Is.EqualTo(expected));
        }

        [Test]
        public void OnlyTheClosedFlowerSelectsTheExitSide()
        {
            var flower = new ScnObjectInfo { Id = 6, Parameters = new[] { 0 } };
            var center = new Vector2Int(14, 18);
            var room = Room("m16", "2");
            var south = room.BarrierExitSide(flower, center);
            Assert.That(south(center), Is.True);
            Assert.That(south(center + Vector2Int.down), Is.False);
            Assert.That(Room("m16", "3").BarrierExitSide(flower, center), Is.Null);
            flower.Id = 27;
            Assert.That(room.BarrierExitSide(flower, center), Is.Null);
        }

        [Test]
        public void TowerCarrierContactsAndBoardingAreIndependent()
        {
            var lift = Room("m17", "7");
            Assert.That(lift.HasTowerLifts, Is.True);
            Assert.That(lift.RequiresFootContact(26), Is.True);
            Assert.That(lift.BoardingPadding(26), Is.LessThan(lift.BoardingPadding(21)));
            Assert.That(lift.RequiresFootContact(22), Is.False);
            Assert.That(Room("m17", "6").RequiresCarrierSwitch(10), Is.True);
            Assert.That(lift.RequiresCarrierSwitch(10), Is.False);
        }

        [Test]
        public void StoryStayChecksTheOriginalFileAndStageTogether()
        {
            const string inn = @"DEALSCRIPT\rest\q13rest.txt";
            Assert.That(ScenePatch.StayDestination(inn, 120301)?.Camera, Is.EqualTo(2));
            Assert.That(ScenePatch.StayDestination(inn, 120302), Is.Null);
            Assert.That(ScenePatch.StayDestination("q13rest.txt", 120301), Is.Null);
        }

        [Test]
        public void NightFerryKeepsOtherTriggersAndReplacementScripts()
        {
            var quay = Room("Q01", "BA");
            var side = new ScnObjectInfo { Id = 54, ScriptId = 287 };
            Assert.That(quay.TriggerScript(side), Is.EqualTo(313u));
            Assert.That(Room("Q01", "B").TriggerScript(side), Is.Null);
            side.Id = 55;
            Assert.That(quay.TriggerScript(side), Is.Null);
            side.Id = 54;
            side.ScriptId = 313;
            Assert.That(quay.TriggerScript(side), Is.Null);
        }
#elif PAL3A
        [Test]
        public void LinkedCameraRequiresMatchingSourceAndTargetTypes()
        {
            // The M21/1 entry has no script in the distributed CPK.
            // Check its native rule independently of loading that room.
            var road = Room("M21", "1");
            Assert.That(road.ShowLinkedObject(false, SceneObjectType.RoadElevatorOrBlocker), Is.True);
            Assert.That(road.ShowLinkedObject(true, SceneObjectType.RoadElevatorOrBlocker), Is.False);
            Assert.That(road.ShowLinkedObject(false, SceneObjectType.Door), Is.False);
            Assert.That(Room("M21", "2").ShowLinkedObject(false, SceneObjectType.RoadElevatorOrBlocker), Is.False);
            var door = Room("M18", "2");
            Assert.That(door.ShowLinkedObject(true, SceneObjectType.Door), Is.True);
            Assert.That(door.ShowLinkedObject(false, SceneObjectType.Door), Is.False);
        }

        [Test]
        public void EntryCameraDependsOnBothEndsOfTheTransition()
        {
            var source = new ScnSceneInfo { CityName = "M07", SceneName = "2" };
            Assert.That(Room("M07", "3").EntryCamera(source), Is.EqualTo((180f, 0)));
            Assert.That(Room("M07", "3").EntryCamera(null), Is.Null);
            Assert.That(Room("M07", "2").EntryCamera(source), Is.Null);
        }

        [Test]
        public void MapUsesCurrentRoadAndLiftState()
        {
            var road = Room("M06", "2");
            Assert.That(road.ShowRoadSurface(0), Is.False);
            Assert.That(road.ShowRoadSurface(1), Is.True);
            Assert.That(Room("M18", "2").ShowRoadSurface(1), Is.False);
            var lift = Room("M05", "4");
            Assert.That(lift.ShowLiftSurface(2, false), Is.True);
            Assert.That(lift.ShowLiftSurface(2, true), Is.False);
            Assert.That(lift.ShowLiftSurface(3, false), Is.False);
            Assert.That(Room("M05", "3").ShowLiftSurface(3, false), Is.True);
        }
#endif
    }
}
