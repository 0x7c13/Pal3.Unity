// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Dev;
    using GameSystems.Inventory;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private static GameScene LoadMazeMechanismScene(string city, string room)
        {
            GameScene scene = Get<SceneManager>().LoadScene(city, room);
            Call(Get<ScriptManager>(), "ClearScripts");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Physics.SyncTransforms();
            return scene;
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionSwitchBasesLeaveAnExitAlongTheWall()
        {
            yield return BootAndEnter();
#if PAL3
            CheckExit("m17", "2", 1, 32, 58, 40, 58);
            CheckExit("m17", "2", 2, 49, 3, 49, 11);
            CheckExit("m17", "6", 3, 211, 219, 211, 225);
            CheckExit("m17", "7", 12, 308, 209, 314, 209);
#elif PAL3A
            CheckExit("m02", "1", 35, 18, 168, 24, 168);
            CheckExit("m06", "1", 10, 72, 331, 72, 337);
            CheckExit("m06", "1", 11, 75, 26, 81, 26);
            CheckExit("m10", "2", 9, 254, 167, 254, 173);
            CheckExit("m11", "9", 6, 35, 25, 44, 25);
            CheckExit("m14", "3", 6, 228, 159, 232, 159);
            CheckExit("m14", "3", 8, 354, 14, 354, 24);
            CheckExit("m15", "1", 18, 288, 11, 288, 14);
#endif

            void CheckExit(string city, string room, int id, int x, int y, int endX, int endY)
            {
                var scene = LoadMazeWithoutCombatNpcs(city, room);
                Physics.SyncTransforms();
                var box = scene.GetSceneObject(id).GetGameEntity().GetComponent<BoxCollider>();
                Assert.That(box.enabled && !box.isTrigger, Is.True);
                var map = scene.GetTilemap();
                var from = new Vector2Int(x, y);
                var to = new Vector2Int(endX, endY);
                int steps = Mathf.Abs(endX - x) + Mathf.Abs(endY - y);
                var step = (to - from) / steps;
                for (int i = 0; i <= steps; i++)
                {
                    var tile = from + i * step;
                    string label = $"{city}/{room} switch {id}, tile {tile}";
                    Assert.That(map.TryGetTile(tile, 0, out var nav) && nav.IsWalkable(), Is.True, label);
                    Vector3 point = map.GetWorldPosition(tile, 0);
                    point.y = box.bounds.center.y;
                    Assert.That(Vector3.Distance(point, box.ClosestPoint(point)), Is.GreaterThan(.5f), label);
                }
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionWellSwitchKeepsBothSidesPassableAfterUseAndReload()
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            var scene = LoadMazeWithoutCombatNpcs("m15", "3");
            Pal3.Instance.Execute(new ActorActivateCommand(2, 1));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
            Pal3.Instance.Execute(new ActorActivateCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(2, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 19, 141));
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            yield return null;
            yield return Wait(() => scene.GetSceneObject(3).ObjectInfo.Times == 0 &&
                Get<ScriptManager>().GetNumberOfRunningScripts() == 0 &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "well switch script");

            yield return WalkTo(16, 141);
            yield return WalkTo(16, 139);
            yield return WalkTo(29, 139);
            yield return WalkTo(29, 146);

            // Reload at the closed end of the spur and leave on the opposite side.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 16, 141));
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Native17Save99();
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            var control = scene.GetSceneObject(3);
            Assert.That(control.ObjectInfo.Times, Is.Zero);
            var box = control.GetGameEntity().GetComponent<BoxCollider>();
            Assert.That(box.enabled && !box.isTrigger, Is.True);
            var center = scene.GetTilemap().GetWorldPosition(new Vector2Int(23, 141), 0);
            center.y += .5f;
            Assert.That(box.ClosestPoint(center), Is.EqualTo(center));
            yield return WalkTo(16, 144);
            yield return WalkTo(29, 144);
            yield return WalkTo(29, 146);

            IEnumerator WalkTo(int x, int y)
            {
                var movement = scene.GetActorGameEntity(2).GetComponent<ActorMovementController>();
                var tile = new Vector2Int(x, y);
                Vector3 goal = scene.GetTilemap().GetWorldPosition(tile, 0);
                for (int i = 0; i < 80 && Vector3.Distance(movement.GetWorldPosition(), goal) > .01f; i++)
                {
                    movement.MoveTowards(goal, MovementMode.Walk, false, .125f, 1f);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                }

                Assert.That(movement.GetTilePosition(), Is.EqualTo(tile));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionEmptyPortalsCannotExtendTheFloor()
        {
            yield return BootAndEnter();
            foreach (var (city, room, x, y) in new[] { ("m01", "3", 3, 16), ("m15", "a", 58, 32) })
            {
                var scene = LoadMazeWithoutCombatNpcs(city, room);
                var map = scene.GetTilemap();
                var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
                var from = new Vector2Int(x, y);
                var edge = from + Vector2Int.down;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
                for (int step = 0; step < 8; step++)
                    movement.MoveTowards(map.GetWorldPosition(edge, 0), MovementMode.Walk, false, .1f, 1f);
                Assert.That(movement.GetTilePosition(), Is.EqualTo(from), city);

                // Recreate a checkpoint inside the old gap and walk back out.
                var floor = map.GetWorldPosition(from, 0);
                var inside = map.GetWorldPosition(edge, 0);
                inside.y = floor.y;
                scene.GetActorGameEntity(0).Transform.Position = inside;
                for (int step = 0; step < 8; step++)
                    movement.MoveTowards(floor, MovementMode.Walk, false, .1f, 1f);
                Assert.That(movement.GetTilePosition(), Is.EqualTo(from), city);
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionFlowerStopsWhenLeavingTheRoom()
        {
            yield return BootAndEnter();
#if PAL3
            const string city = "m10";
            const int flower = 32;
#elif PAL3A
            const string city = "m08";
            const int flower = 1;
#endif
            LoadMazeMechanismScene(city, "1");
            LogAssert.ignoreFailingMessages = false;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(flower));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            var destination = LoadMazeMechanismScene("m01", "1");
            var player = destination.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = movement.GetTilePosition();
            yield return null;
            yield return null;
            yield return null;
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(destination));
            Assert.That(movement.GetTilePosition(), Is.EqualTo(start));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionNavigationBeeOnlyConsumesWithRoute()
        {
            yield return BootAndEnter();
#if PAL3
            const string city = "m08", noRoute = "3", withRoute = "1a";
            const int treasureTab = 1;
#elif PAL3A
            const string city = "m16", noRoute = "2", withRoute = "1";
            const int treasureTab = 2;
#endif
            const int bee = 6401;
            var inventory = Get<InventoryManager>();
            var menu = Get<MainMenu>();
            var scripts = Get<ScriptManager>();
            Assert.That(inventory.TryAdd(bee, 1), Is.True);
            int quantity = inventory.GetQuantity(bee);

            LoadMazeMechanismScene(city, noRoute);
            menu.ShowMenu();
            menu.ShowNativeInventory(treasureTab, selected: bee);
            ButtonFor("使用").onClick.Invoke();
            Assert.That(inventory.GetQuantity(bee), Is.EqualTo(quantity));
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            Assert.That(NativeLabel("Dialog body"), Is.EqualTo("此处无法使用引路蜂。"));
            ButtonFor("确定").onClick.Invoke();
            Assert.That(NativeLabel("DetailName"), Is.EqualTo("引路蜂"));
            menu.HideMenu();

            LoadMazeMechanismScene(city, withRoute);
            menu.ShowMenu();
            menu.ShowNativeInventory(treasureTab, selected: bee);
            ButtonFor("使用").onClick.Invoke();
            Assert.That(inventory.GetQuantity(bee), Is.EqualTo(quantity - 1));
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.EqualTo(1));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionEarthOrbRequiresSceneScript()
        {
            yield return BootAndEnter();
            LoadMazeMechanismScene("q08", "q08f");
            var menu = Get<MainMenu>();
            Assert.That(Call(menu, "CanUseEarthOrb"), Is.False);
            LoadMazeMechanismScene("m01", "1");
            Assert.That(Call(menu, "CanUseEarthOrb"), Is.True);
        }

        private static IEnumerator StandOnMazePlatform(GameScene scene, int id)
        {
            var platform = scene.GetSceneObject(id).GetGameEntity();
            var position = platform.Transform.Position;
            position.y = platform.GetComponent<StandingPlatformController>().GetPlatformHeight();
            scene.GetActorGameEntity(0).Transform.Position = position;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionElevatorPedalStopsWhenLeavingTheRoom()
        {
            yield return BootAndEnter();
            foreach (bool duringTravel in new[] { false, true })
            {
                var scene = LoadMazeMechanismScene("m15", "c");
                var pedal = scene.GetSceneObject(3);
                var position = pedal.GetGameEntity().Transform.Position;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
                scene.GetActorGameEntity(0).Transform.Position = position;
                Physics.SyncTransforms();
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                if (duringTravel)
                    yield return Wait(() => Mathf.Abs(pedal.GetGameEntity().Transform.Position.y - position.y) > 0.1f,
                        "pedal has started moving");

                var destination = LoadMazeMechanismScene("m15", "c1");
                yield return null;
                yield return null;
                yield return null;
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(destination));
                Assert.That(pedal.ObjectInfo.LayerIndex, Is.EqualTo(1), "canceled ride must not commit its endpoint");
                Assert.That(pedal.ObjectInfo.SwitchState, Is.EqualTo(1));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }

            var returned = LoadMazeMechanismScene("m15", "c");
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            yield return StandOnMazePlatform(returned, 3);
            var elevator = returned.GetSceneObject(3);
            yield return Wait(() => elevator.ObjectInfo.LayerIndex == 0 &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "ride after returning");
            Assert.That(elevator.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(elevator.GetGameEntity().GetComponent<StandingPlatformController>().LayerIndex, Is.Zero);
            var movement = returned.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(13, 76)));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionLiftingPlatformStopsWhenLeavingTheRoom()
        {
            yield return BootAndEnter();
            foreach (bool duringTravel in new[] { false, true })
            {
                var scene = LoadMazeMechanismScene("m17", "7");
                var lift = scene.GetSceneObject(3);
                float initialY = lift.GetGameEntity().Transform.Position.y;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                if (duringTravel)
                    yield return Wait(() => Mathf.Abs(lift.GetGameEntity().Transform.Position.y - initialY) > 0.1f,
                        "tower lift has started moving");

                var destination = LoadMazeMechanismScene("m17", "9");
                yield return null;
                yield return null;
                yield return null;
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(destination));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(lift.ObjectInfo.SwitchState, Is.Zero, "interrupted lift must not commit its destination");

                var returned = LoadMazeMechanismScene("m17", "7");
                foreach (int id in new[] { 3, 9 })
                {
                    var obj = returned.GetSceneObject(id);
                    Assert.That(obj.ObjectInfo.LayerIndex, Is.Zero);
                    Assert.That(obj.GetGameEntity().Transform.Position.y, Is.EqualTo(initialY).Within(0.01f));
                }
                LoadMazeMechanismScene("m17", "9");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionCarriedSwitchCommitsOnlyWhenLiftArrives() => CheckTowerLiftInterruptions(9, 3, true);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionFixedSwitch10ControlsLift7() => CheckTowerLiftInterruptions(10, 7, false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionFixedSwitch11ControlsLift5() => CheckTowerLiftInterruptions(11, 5, false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionFixedSwitch12ControlsLift6() => CheckTowerLiftInterruptions(12, 6, false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionFixedSwitch13ControlsLift4() => CheckTowerLiftInterruptions(13, 4, false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionFixedSwitch14ControlsLift8() => CheckTowerLiftInterruptions(14, 8, false);

        private IEnumerator CheckTowerLiftInterruptions(int controlId, int liftId, bool carried)
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m17", "7");

            Vector3 anchor = scene.GetSceneObject(controlId).GetGameEntity().Transform.Position;
            float lowerY = scene.GetSceneObject(liftId).GetGameEntity().Transform.Position.y;

            void AssertEndpoint(int layer)
            {
                var lift = scene.GetSceneObject(liftId);
                var handle = scene.GetSceneObject(controlId);
                Assert.That(lift.ObjectInfo.LayerIndex, Is.EqualTo(layer));
                Assert.That(lift.ObjectInfo.SwitchState, Is.EqualTo(layer));
                float expectedY = layer == 0 ? lowerY : lift.ObjectInfo.GetParameterValue(0).ToUnityYPosition();
                Assert.That(lift.GetGameEntity().Transform.Position.y, Is.EqualTo(expectedY).Within(0.01f));
                Assert.That(handle.ObjectInfo.LayerIndex, Is.EqualTo(carried ? layer : 0));
                Assert.That(handle.NativeMapLayer, Is.EqualTo(carried ? layer : 0));
                if (!carried)
                    Assert.That(Vector3.Distance(handle.GetGameEntity().Transform.Position, anchor), Is.LessThan(0.01f));
                Assert.That(handle.ObjectInfo.SwitchState, Is.EqualTo(layer));
                Assert.That(handle.IsDirectlyInteractable(0), Is.True);
                var renderer = handle.GetCvdModelRenderer();
                Assert.That(renderer.GetCurrentAnimationTime(),
                    Is.EqualTo(layer == 1 ? renderer.GetDefaultAnimationDuration() : 0f).Within(0.001f));
            }

            foreach (int layer in new[] { 0, 1 })
            {
                AssertEndpoint(layer);
                var lift = scene.GetSceneObject(liftId);
                float start = lift.GetGameEntity().Transform.Position.y;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(controlId));
                yield return Wait(() => Mathf.Abs(lift.GetGameEntity().Transform.Position.y - start) > 0.1f,
                    "lift leaves its stop after the switch animation");
                Assert.That(scene.GetSceneObject(controlId).ObjectInfo.SwitchState, Is.EqualTo(layer));

                LoadMazeMechanismScene("m17", "9");
                yield return null;
                yield return null;
                scene = LoadMazeMechanismScene("m17", "7");
                AssertEndpoint(layer);

                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(controlId));
                yield return Wait(() => scene.GetSceneObject(liftId).ObjectInfo.LayerIndex == 1 - layer &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "retry reaches the other stop");
                AssertEndpoint(1 - layer);

                // Older saves could retain the previous handle position after a canceled ride.
                LoadMazeMechanismScene("m17", "9");
                Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m17", "7", controlId, (byte)layer));
                scene = LoadMazeMechanismScene("m17", "7");
                AssertEndpoint(1 - layer);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionTowerResetFromSixSurvivesReload() => CheckTowerReturn("6", false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionTowerNewStopAfterResetSurvivesReload() => CheckTowerReturn("6", true);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionTowerReturnFromEightKeepsStops() => CheckTowerReturn("8", false);

        private IEnumerator CheckTowerReturn(string via, bool operateAfterReset)
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            var scene = LoadMazeWithoutCombatNpcs("m17", "7");
            var pairs = new[] { (9, 3), (10, 7), (11, 5), (12, 6), (13, 4), (14, 8) };
            Vector3 Position(int id) => scene.GetSceneObject(id).GetGameEntity().Transform.Position;
            var initial = Enumerable.Range(3, 25).ToDictionary(id => id, Position);

            IEnumerator Raise(int control, int deck)
            {
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(control));
                yield return Wait(() => scene.GetSceneObject(deck).ObjectInfo.LayerIndex == 1 &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, $"lift {deck} arrives");
            }

            IEnumerator Enter(int trigger, string room)
            {
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(trigger));
                yield return null;
                yield return Wait(() => Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m17", room) &&
                    Get<ScriptManager>().GetNumberOfRunningScripts() == 0 &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, $"enter M17/{room}");
                scene = Get<SceneManager>().GetCurrentScene();
            }

            foreach (var (control, deck) in pairs)
                yield return Raise(control, deck);

            // Script 182 resets the carriers too. Stage each at the far end of its path.
            for (int id = 15; id <= 27; id++)
            {
                var carrier = scene.GetSceneObject(id);
                var path = carrier.ObjectInfo.Path;
                carrier.GetGameEntity().Transform.Position = path.GameBoxWaypoints[path.NumberOfWaypoints - 1].ToUnityPosition();
                carrier.SaveCurrentPosition();
            }
            var raised = initial.Keys.ToDictionary(id => id, Position);
            Pal3.Instance.Execute(new SceneSaveGlobalObjectActivationStateCommand("m17", "7", 28, false));
            yield return Enter(via == "6" ? 1 : 2, via);
            yield return Enter(2, "7");

            void AssertRoom(bool newStop)
            {
                foreach (var (control, deck) in pairs)
                {
                    int layer = via == "8" || (newStop && control == 10) ? 1 : 0;
                    var expected = layer == 1 ? raised : initial;
                    var lift = (LiftingPlatformObject)scene.GetSceneObject(deck);
                    var handle = scene.GetSceneObject(control);
                    Assert.That(lift.ObjectInfo.SwitchState, Is.EqualTo(layer), $"lift {deck}");
                    Assert.That(lift.NativeMapLayer, Is.EqualTo(layer));
                    Assert.That(lift.RuntimeNonBlocking, Is.True);
                    Assert.That(handle.ObjectInfo.SwitchState, Is.EqualTo(layer), $"switch {control}");
                    Assert.That(handle.NativeMapLayer, Is.EqualTo(control == 9 ? layer : 0));
                    Assert.That(Vector3.Distance(Position(deck), expected[deck]), Is.LessThan(0.01f));
                    Assert.That(Vector3.Distance(Position(control), expected[control]), Is.LessThan(0.01f));
                }
                for (int id = 15; id <= 27; id++)
                {
                    var expected = via == "8" ? raised[id] : initial[id];
                    Assert.That(Vector3.Distance(Position(id), expected), Is.LessThan(0.01f), $"carrier {id}");
                }
                Assert.That(scene.GetSceneObject(28).IsActivated, Is.False, "collected item outside the reset group");
            }

            AssertRoom(false);
            if (operateAfterReset)
                yield return Raise(10, 7);
            Assert.That(Get<SaveManager>().CanSaveWithoutShortcut(), Is.True);
            Native17Save99();
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            AssertRoom(operateAfterReset);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionFixedLiftHandlesRepairAndResaveMismatchedStops()
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            var scene = LoadMazeMechanismScene("m17", "7");
            var saves = Get<SaveManager>();
            var store = (SaveSlotStore)Field(saves, "_slots");
            var controls = new[] { 10, 11, 12, 13, 14 };
            var anchors = controls.ToDictionary(id => id, id => scene.GetSceneObject(id).GetGameEntity().Transform.Position);
            foreach (bool legacy in new[] { false, true })
            {
                // Mix upper and lower stops, then invert them for the older checkpoint policy.
                byte Stop(int id) => (byte)((id + (legacy ? 1 : 0)) % 2);
                foreach (int id in controls)
                {
                    int lift = scene.GetSceneObject(id).ObjectInfo.LinkedObjectId;
                    Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m17", "7", lift, Stop(id)));
                    Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m17", "7", id, (byte)(1 - Stop(id))));
                }
                var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                if (legacy)
                {
                    StripType17MetadataForLegacyFixture(snapshot);
                    snapshot.KeepSceneEntryObjectChanges = null;
                }
                Assert.That(store.Write(99, snapshot, value => (bool)Call(saves, "ValidateSnapshot", value)), Is.True);
                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                foreach (int id in controls)
                {
                    var handle = scene.GetSceneObject(id);
                    var lift = scene.GetSceneObject(handle.ObjectInfo.LinkedObjectId);
                    Assert.That(lift.ObjectInfo.LayerIndex, Is.EqualTo(Stop(id)));
                    Assert.That(handle.ObjectInfo.SwitchState, Is.EqualTo(Stop(id)));
                    Assert.That(handle.ObjectInfo.LayerIndex, Is.Zero);
                    Assert.That(handle.NativeMapLayer, Is.Zero);
                    Assert.That(Vector3.Distance(handle.GetGameEntity().Transform.Position, anchors[id]), Is.LessThan(0.01f));
                    var renderer = handle.GetCvdModelRenderer();
                    Assert.That(renderer.GetCurrentAnimationTime(),
                        Is.EqualTo(Stop(id) == 1 ? renderer.GetDefaultAnimationDuration() : 0f).Within(0.001f));
                }

                Native17Save99();
                var resaved = ObjectMovementRead99();
                foreach (int id in controls)
                {
                    var record = resaved.World.Single(item => scene.GetSceneInfo().Is(item.City, item.Scene) && item.Id == id);
                    Assert.That(record.State.SwitchState, Is.EqualTo(Stop(id)));
                }
                Get<MainMenu>().HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionLegacyCheckpointRestoresCarriedSwitchAtLiftStop()
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            var scene = LoadMazeMechanismScene("m17", "7");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(9));
            yield return Wait(() => scene.GetSceneObject(3).ObjectInfo.LayerIndex == 1 &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "tower lift reaches the upper stop");

            var saves = Get<SaveManager>();
            var legacy = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            StripType17MetadataForLegacyFixture(legacy);
            legacy.KeepSceneEntryObjectChanges = null;
            var savedHandle = legacy.World.Single(item => scene.GetSceneInfo().Is(item.City, item.Scene) && item.Id == 9);
            savedHandle.State.SwitchState = 0;
            savedHandle.State.LayerIndex = null;
            Assert.That(((SaveSlotStore)Field(saves, "_slots")).Write(99, legacy,
                snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
            yield return ObjectMovementRestore99();

            scene = Get<SceneManager>().GetCurrentScene();
            var handle = scene.GetSceneObject(9);
            Assert.That(scene.GetSceneObject(3).ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(handle.ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(handle.ObjectInfo.LayerIndex, Is.EqualTo(1));
            Assert.That(handle.IsDirectlyInteractable(0), Is.True);
            Native17Save99();
            var saved = ObjectMovementRead99().World.Single(item => scene.GetSceneInfo().Is(item.City, item.Scene) && item.Id == 9);
            Assert.That(saved.State.SwitchState, Is.EqualTo(1));
            Assert.That(saved.State.LayerIndex, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionLeavingDuringPlateDescentAllowsAnotherAttempt()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            foreach (var (city, room, id) in new[] { ("m19", "2", 7), ("m24", "3", 9) })
            {
                var scene = LoadMazeWithoutCombatNpcs(city, room);
                var plate = scene.GetSceneObject(id);
                var origin = plate.GetGameEntity().Transform.Position;
                int liftId = plate.ObjectInfo.LinkedObjectId;
                yield return StandOnMazePlatform(scene, id);
                yield return Wait(() => plate.GetGameEntity().Transform.Position.y < origin.y - .03f, "plate descending");
                LoadMazeMechanismScene(city, "1");
                yield return null;
                yield return null;
                yield return null;

                scene = LoadMazeWithoutCombatNpcs(city, room);
                plate = scene.GetSceneObject(id);
                Assert.That(plate.ObjectInfo.Times, Is.EqualTo(1));
                Assert.That(plate.GetGameEntity().Transform.Position, Is.EqualTo(origin));
                Assert.That(scene.GetSceneObject(liftId).ObjectInfo.SwitchState, Is.Zero);
                yield return StandOnMazePlatform(scene, id);
                yield return Wait(() => scene.GetSceneObject(liftId).ObjectInfo.SwitchState == 1, "linked lift activated");
                Assert.That(plate.ObjectInfo.Times, Is.Zero);
                LoadMazeMechanismScene(city, "1");
                yield return null;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionLeavingDuringLinkedBridgeDoesNotTouchNextRoom()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            var scene = LoadMazeWithoutCombatNpcs("m01", "1");
            var bridge = scene.GetSceneObject(11);
            yield return StandOnMazePlatform(scene, 10);
            yield return Wait(() => bridge.ObjectInfo.Times == 0, "bridge has started lowering");
            var destination = LoadMazeMechanismScene("m01", "3");
            yield return new WaitForSecondsRealtime(3f);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(destination));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));

            scene = LoadMazeWithoutCombatNpcs("m01", "1");
            Assert.That(scene.GetSceneObject(10).ObjectInfo.Times, Is.Zero);
            bridge = scene.GetSceneObject(11);
            Assert.That(bridge.ObjectInfo.Times, Is.Zero);
            Assert.That(bridge.GetGameEntity().GetComponent<StandingPlatformController>(), Is.Not.Null);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionLinkedGateSurvivesLeavingDuringCameraMove()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            var scene = LoadMazeWithoutCombatNpcs("m15", "2");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(11));
            LoadMazeMechanismScene("m15", "a");
            yield return null;
            yield return null;
            scene = LoadMazeWithoutCombatNpcs("m15", "2");
            Assert.That(scene.GetSceneObject(11).ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(10).ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(10).ObjectInfo.SwitchState, Is.Zero);

            // The gate is out of sight. Leave after its camera pan has begun.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 193, 18));
            var gate = scene.GetSceneObject(10);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(11));
            yield return Wait(() => gate.ObjectInfo.Times == 0, "gate started moving");
            LoadMazeMechanismScene("m15", "a");
            yield return new WaitForSecondsRealtime(3f);
            scene = LoadMazeWithoutCombatNpcs("m15", "2");
            Assert.That(scene.GetSceneObject(11).ObjectInfo.Times, Is.Zero);
            Assert.That(scene.GetSceneObject(10).ObjectInfo.Times, Is.Zero);
            Assert.That(scene.GetSceneObject(10).ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionDrainKeepsPassageOpenWhenLeavingDuringTravel()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            var scene = LoadMazeWithoutCombatNpcs("m09", "2");
            var water = scene.GetSceneObject(33).GetGameEntity().Transform;
            var initial = water.Position.y;
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(15));
            yield return Wait(() => Mathf.Abs(water.Position.y - initial) > .02f, "water starts draining");
            LoadMazeWithoutCombatNpcs("m09", "1");
            yield return null;
            yield return null;
            scene = LoadMazeWithoutCombatNpcs("m09", "2");
            Assert.That(scene.GetSceneObject(15).ObjectInfo.Times, Is.Zero);
            Assert.That(scene.GetSceneObject(33).IsActivated, Is.False);
            Assert.That(scene.GetTilemap().TryGetTile(new Vector2Int(12, 83), 0, out var floor) && floor.IsWalkable(), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionInterruptedIslandSwitchStillCountsTowardTheGate()
        {
            yield return BootAndEnter();
            LogAssert.ignoreFailingMessages = false;
            LoadMazeWithoutCombatNpcs("m11", "2");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(9));
            LoadMazeMechanismScene("m11", "1");
            yield return null;
            yield return null;
            var scene = LoadMazeWithoutCombatNpcs("m11", "2");
            Assert.That(scene.GetSceneObject(9).ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(9).ObjectInfo.SwitchState, Is.Zero);
            foreach (int id in new[] { 9, 10, 11, 12 })
            {
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay &&
                    Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "island switch " + id);
                Assert.That(scene.GetSceneObject(id).ObjectInfo.Times, Is.Zero);
                Assert.That(scene.GetSceneObject(13).ObjectInfo.SwitchState, Is.EqualTo(id == 12 ? 1 : 0));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionOneUseLiftsSurviveLeavingDuringTravel()
        {
            yield return BootAndEnter();
            foreach (string room in new[] { "2", "3" })
            {
                var scene = LoadMazeMechanismScene("m24", room);
                if (room == "2")
                {
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    LoadMazeMechanismScene("m24", "1");
                    yield return null;
                    yield return null;
                    scene = LoadMazeMechanismScene("m24", room);
                    Assert.That(scene.GetSceneObject(3).ObjectInfo.Times, Is.EqualTo(1));
                    Assert.That(scene.GetSceneObject(3).ObjectInfo.SwitchState, Is.Zero);
                    Assert.That(scene.GetSceneObject(4).ObjectInfo.SwitchState, Is.Zero);
                }

                // Room 2 starts with the one-use switch. Room 3 starts with the
                // first of the two linked lifts and exits before the second moves.
                int first = room == "2" ? 4 : 3;
                var lift = scene.GetSceneObject(first);
                float initialY = lift.GetGameEntity().Transform.Position.y;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
                yield return Wait(() => Mathf.Abs(lift.GetGameEntity().Transform.Position.y - initialY) > 0.1f,
                    "one-use lift is moving");
                LoadMazeMechanismScene("m24", "1");
                yield return null;
                yield return null;
                yield return null;
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));

                var returned = LoadMazeMechanismScene("m24", room);
                for (int id = first; id <= 4; id++)
                {
                    var restored = returned.GetSceneObject(id);
                    Assert.That(restored.ObjectInfo.Times, Is.Zero);
                    Assert.That(restored.ObjectInfo.SwitchState, Is.EqualTo(1));
                    Assert.That(restored.GetGameEntity().Transform.Position.y,
                        Is.EqualTo(restored.ObjectInfo.Parameters[0] / 20f).Within(0.01f));
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(240000)]
        public IEnumerator MazeRegressionDivineWellBridgesSurviveRepeatedMidspanLoads()
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            var scenes = Get<SceneManager>();
            var scripts = Get<ScriptManager>();
            var scene = LoadMazeWithoutCombatNpcs("m15", "d1");

            IEnumerator Trigger(int id, string room)
            {
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                yield return null;
                yield return Wait(() => scenes.GetCurrentScene().GetSceneInfo().Is("m15", room) &&
                    scripts.GetNumberOfRunningScripts() == 0 &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, $"M15/{room} via {id}");
                scene = scenes.GetCurrentScene();
                yield return Wait(() => !scene.GetSceneObjects().Any(obj => obj.HasPendingScriptMovement), "well bridge motion");
            }

            IEnumerator RoundTrip(int first, int second)
            {
                Vector3 Position(int id) => scene.GetSceneObject(id).GetGameEntity().Transform.Position;

                Vector3 left = Position(first);
                Vector3 right = Position(second);
                for (int pass = 0; pass < 2; pass++)
                {
                    Assert.That(Get<SaveManager>().CanSaveWithoutShortcut(), Is.True);
                    Native17Save99();
                    yield return ObjectMovementRestore99();
                    scene = scenes.GetCurrentScene();
                    Assert.That(Vector3.Distance(left, Position(first)), Is.LessThan(0.01f));
                    Assert.That(Vector3.Distance(right, Position(second)), Is.LessThan(0.01f));
                }
            }

            IEnumerator WalkTo(int y)
            {
                var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
                var tile = new Vector2Int(17, y);
                var goal = scene.GetTilemap().GetWorldPosition(tile, 1);
                for (int step = 0; step < 240; step++)
                {
                    goal.y = movement.GetWorldPosition().y;
                    if (Vector3.Distance(goal, movement.GetWorldPosition()) < 0.01f)
                        break;
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    movement.MoveTowards(goal, MovementMode.Walk, false, 0.125f, 1f);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                }

                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Assert.That(movement.GetTilePosition(), Is.EqualTo(tile));
            }

            yield return Trigger(3, "d1");
            LoadMazeWithoutCombatNpcs("m15", "b");
            yield return Trigger(3, "c");
            Assert.That(scene.GetScriptSwitchState("D1", 3), Is.EqualTo(1));
            yield return WalkTo(16);
            yield return WalkTo(60);
            yield return RoundTrip(10, 14);
            yield return WalkTo(27);
            yield return WalkTo(60);
            yield return WalkTo(95);

            // D1 moves its bridges in the transition, not the scene entry.
            // Its checkpoint must retain the moved positions.
            yield return Trigger(9, "c");
            LoadMazeWithoutCombatNpcs("m15", "a1");
            yield return Trigger(4, "d1");
            Assert.That(scene.GetScriptSwitchState("C", 9), Is.EqualTo(1));
            yield return RoundTrip(4, 7);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionSwordBridgeExtendsOnceAndRemainsWalkable()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m24", "3");
            var first = scene.GetSceneObject(17).GetGameEntity().Transform.Position;
            var second = scene.GetSceneObject(10).GetGameEntity().Transform.Position;
            yield return StandOnMazePlatform(scene, 8);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "gravity switch returns");
            Assert.That(scene.GetSceneObject(8).ObjectInfo.Times, Is.Zero);
            void AssertExtended()
            {
                Assert.That(Vector3.Distance(first, scene.GetSceneObject(17).GetGameEntity().Transform.Position),
                    Is.EqualTo(6f).Within(0.01f));
                Assert.That(Vector3.Distance(second, scene.GetSceneObject(10).GetGameEntity().Transform.Position),
                    Is.EqualTo(6f).Within(0.01f));
            }

            AssertExtended();
            LoadMazeMechanismScene("m24", "1");
            yield return null;
            // Contact encounters on the bridge suspend field input.
            scene = LoadMazeWithoutCombatNpcs("m24", "3");
            AssertExtended();

            Vector2Int[] route =
            {
                new(45, 98), new(55, 98), new(70, 100), new(78, 97), new(84, 95),
                new(96, 90), new(99, 86), new(101, 85), new(107, 85),
            };
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, route[0].x, route[0].y));
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            for (int direction = 0; direction < 2; direction++)
            {
                foreach (var cell in route)
                {
                    var goal = scene.GetTilemap().GetWorldPosition(cell, 0);
                    for (int step = 0; step < 60; step++)
                    {
                        var delta = goal - movement.GetWorldPosition();
                        delta.y = 0;
                        if (delta.sqrMagnitude < 0.0001f)
                            break;
                        Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                        movement.MoveTowards(goal, MovementMode.Run, false, 0.24f, 1f);
                        Physics.SyncTransforms();
                        yield return new WaitForFixedUpdate();
                    }
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    Assert.That(movement.GetTilePosition(), Is.EqualTo(cell), $"Bridge crossing {direction}");
                }
                System.Array.Reverse(route);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionMouseWalksToCarriedSwitchOnBothLayers() => WalkToTowerSwitch(false);

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionMouseWalksToCarriedSwitchFromCorridor() => WalkToTowerSwitch(true);

        private IEnumerator WalkToTowerSwitch(bool fromCorridor)
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m17", "7");
            var rider = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            var carried = scene.GetSceneObject(9);
            var gameplay = Get<GamePlay.PlayerGamePlayManager>();
            foreach (int layer in new[] { 0, 1 })
            {
                if (fromCorridor && layer == 1)
                {
                    Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 307, 274));
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                    yield return null;
                }
                else
                    yield return StandOnMazePlatform(scene, 3);
                Assert.That(rider.GetCurrentLayerIndex(), Is.EqualTo(layer));
                var start = rider.GetTilePosition();
                Assert.That(start, Is.EqualTo(fromCorridor && layer == 1 ? new Vector2Int(307, 274) : new Vector2Int(323, 273)));
                Assert.That(carried.ObjectInfo.SwitchState, Is.EqualTo(layer));

                // Keep the real mouse click out of the right-half touch interaction area.
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                var camera = Camera.main;
                Vector3 center = carried.GetRendererBounds().center;
                camera.transform.position = center + new Vector3(6, 7, -9);
                camera.transform.LookAt(center);
                Vector2 point = new(Screen.width * .3f, Screen.height * .5f);
                float depth = camera.WorldToScreenPoint(center).z;
                camera.transform.position += center - camera.ScreenToWorldPoint(new Vector3(point.x, point.y, depth));
                Assert.That(gameplay.GetFieldCursor(point), Is.EqualTo(UI.FieldCursor.Check));

                yield return NpcPointerMouseClick(point);
                yield return Wait(() => carried.ObjectInfo.SwitchState != layer &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "mouse approaches and operates the carried switch");
                yield return new WaitForFixedUpdate();
                Assert.That(rider.GetTilePosition(), Is.Not.EqualTo(start));
                Assert.That(rider.GetCurrentLayerIndex(), Is.EqualTo(1 - layer));
                Assert.That(carried.ObjectInfo.LayerIndex, Is.EqualTo(1 - layer));
                Assert.That(gameplay.IsApproachingNpcByPointer, Is.False);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MazeRegressionLiftingPlatformTransfersRiderAndSwitch()
        {
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            var scene = LoadMazeMechanismScene("m17", "7");
            var startY = scene.GetSceneObject(3).GetGameEntity().Transform.Position.y;
            var player = scene.GetActorGameEntity(0);
            var rider = player.GetComponent<ActorMovementController>();

            IEnumerator PressSwitch()
            {
                var target = scene.GetSceneObject(9);
                var facing = target.GetGameEntity().Transform.Position - player.Transform.Position;
                facing.y = 0;
                player.Transform.Forward = facing.normalized;
                Physics.SyncTransforms();
                yield return null;
                byte before = target.ObjectInfo.SwitchState;
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return Wait(() => target.ObjectInfo.SwitchState != before &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "tower switch and platform finish");
                yield return new WaitForFixedUpdate();
            }

            void AssertLayer(int layer)
            {
                var lift = scene.GetSceneObject(3);
                var carried = scene.GetSceneObject(9);
                Assert.That(lift.ObjectInfo.LayerIndex, Is.EqualTo(layer));
                Assert.That(lift.NativeMapLayer, Is.EqualTo(layer));
                Assert.That(lift.GetGameEntity().GetComponent<StandingPlatformController>().LayerIndex, Is.EqualTo(layer));
                Assert.That(carried.ObjectInfo.LayerIndex, Is.EqualTo(layer));
                Assert.That(carried.NativeMapLayer, Is.EqualTo(layer));
                Assert.That(carried.GetGameEntity().Transform.Position.y,
                    Is.EqualTo(lift.GetGameEntity().Transform.Position.y).Within(0.01f));
            }

            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            yield return StandOnMazePlatform(scene, 3);
            var atSwitch = Vector3.Lerp(player.Transform.Position,
                scene.GetSceneObject(9).GetGameEntity().Transform.Position, 0.6f);
            atSwitch.y = player.Transform.Position.y;
            player.Transform.Position = atSwitch;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            void AssertRider(int layer, int expectedOwner = 3)
            {
                AssertLayer(layer);
                Assert.That(rider.GetCurrentLayerIndex(), Is.EqualTo(layer));
                var tile = rider.GetTilePosition();
                var map = Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
                Assert.That(map.TryGetObjectOwnerId(layer, tile.x, tile.y, out int owner) && owner == expectedOwner,
                    Is.True, $"platform ownership at {tile} on layer {layer}, actual owner {owner}");
                float liftY = scene.GetSceneObject(3).GetGameEntity().Transform.Position.y;
                Assert.That(player.Transform.Position.y, Is.EqualTo(atSwitch.y + liftY - startY).Within(0.05f));
            }

            AssertRider(0);
            yield return PressSwitch();
            AssertRider(1);
            Native17Save99();
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            player = scene.GetActorGameEntity(0);
            rider = player.GetComponent<ActorMovementController>();
            AssertRider(1);
            yield return PressSwitch();
            AssertRider(0);
            Assert.That(scene.GetSceneObject(3).GetGameEntity().Transform.Position.y, Is.EqualTo(startY).Within(0.01f));
            // Walk into the carried switch's footprint without teleporting
            // through its collider. The lift still supports the player there.
            foreach (var tile in new[] { new Vector2Int(325, 270), new Vector2Int(325, 266) })
            {
                var goal = scene.GetTilemap().GetWorldPosition(tile, 0);
                for (int step = 0; step < 30; step++)
                {
                    goal.y = rider.GetWorldPosition().y;
                    if (Vector3.Distance(goal, rider.GetWorldPosition()) < 0.01f)
                        break;
                    rider.MoveTowards(goal, MovementMode.Walk, false, 0.125f, 1f);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                }
            }
            Assert.That(rider.GetTilePosition(), Is.EqualTo(new Vector2Int(325, 268)));
            AssertRider(0, 9);
            yield return PressSwitch();
            AssertRider(1, 9);

            // Older saves could have the right height and switch state but
            // no object layer overrides and a stale player layer.
            Native17Save99();
            var legacy = ObjectMovementRead99();
            Assert.That(legacy.Actors[legacy.Player].Layer, Is.EqualTo(1));
            legacy.Actors[legacy.Player].Layer = 0;
            foreach (var entry in legacy.World)
            {
                if (scene.GetSceneInfo().Is(entry.City, entry.Scene) && entry.Id is 3 or 9)
                    entry.State.LayerIndex = null;
            }
            var saves = Get<SaveManager>();
            Assert.That(((SaveSlotStore)Field(saves, "_slots")).Write(99, legacy,
                snapshot => (bool)Call(saves, "ValidateSnapshot", snapshot)), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            player = scene.GetActorGameEntity(0);
            rider = player.GetComponent<ActorMovementController>();
            yield return new WaitForFixedUpdate();
            yield return null;
            AssertRider(1, 9);
            yield return PressSwitch();
            AssertRider(0, 9);

            yield return scene.GetSceneObject(13).InteractAsync(new InteractionContext
            {
                InitObjectId = 13,
                CurrentScene = scene,
                PlayerActorGameEntity = player,
            });
            Assert.That(scene.GetSceneObject(4).ObjectInfo.LayerIndex, Is.EqualTo(1));
            Assert.That(rider.GetCurrentLayerIndex(), Is.Zero);
            yield return PressSwitch();
            LoadMazeMechanismScene("m17", "9");
            yield return null;
            scene = LoadMazeMechanismScene("m17", "7");
            AssertLayer(1);
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionLiftingPlatformStopsWhenLeavingTheRoom()
        {
            yield return BootAndEnter();
            foreach (bool linked in new[] { false, true })
            {
                var scene = LoadMazeMechanismScene("m11", linked ? "4" : "8");
                var lift = scene.GetSceneObject(linked ? 8 : 5);
                if (linked)
                {
                    var gameplay = Get<GamePlay.PlayerGamePlayManager>();
                    var interaction = (IEnumerator)Call(gameplay, "InteractWithSceneObjectAsync", scene.GetSceneObject(14), true);
                    Call(gameplay, "StartInteraction", interaction);
                }
                else
                {
                    Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(5));
                }
                yield return Wait(() => lift.ScriptMovementSpecialState == 1, "lift is moving");
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));

                var destination = LoadMazeMechanismScene("m05", "2");
                yield return null;
                yield return null;
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(destination));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionEmptyLaddersCannotMovePlayerToOrigin()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m05", "2");
            Assert.That(scene.GetSceneObject(1).IsDirectlyInteractable(1f), Is.True);
            var map = Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
            var layer = scene.GetTilemap().GetLayer(0);
            var exploration = new GameSystems.Minimap.MinimapLayerExploration(0, layer.Width, layer.Height);
            exploration.Reveal(236, 161);
            exploration.Reveal(22, 299);
            Assert.That(map.GetClimbableMarkerCenters(0, exploration), Is.Empty);
            exploration.Reveal(157, 270);
            Assert.That(map.GetClimbableMarkerCenters(0, exploration),
                Is.EqualTo(new[] { new Vector2Int(134, 222) }));

            foreach (int id in new[] { 2, 3 })
            {
                var ladder = scene.GetSceneObject(id);
                Assert.That(ladder.IsActivated, Is.True);
                Assert.That(ladder.IsDirectlyInteractable(1f), Is.False);
                var player = scene.GetActorGameEntity(0);
                var start = id == 2 ? new Vector2Int(237, 161) : new Vector2Int(21, 298);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, start.x, start.y));
                player.Transform.Forward = id == 2 ? Vector3.right : Vector3.left;
                Physics.SyncTransforms();
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return null;
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                yield return ladder.InteractAsync(new InteractionContext
                {
                    CurrentScene = scene,
                    InitObjectId = id,
                    PlayerActorGameEntity = player,
                });
                Assert.That(player.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(start));
            }
        }
#endif
    }
}
