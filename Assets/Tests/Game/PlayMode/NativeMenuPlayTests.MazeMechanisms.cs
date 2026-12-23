// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Camera;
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
#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierTapRoundsTheBankCornerAndReturns() =>
            TapCarrierBothWays("m17", "7", 19, new Vector2Int(108, 138));

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeLeizhouWalkingModelInterpolatesWithoutChangingNavigationHeight()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q09", "ca");
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            foreach (var start in new[] { new Vector2Int(50, 66), new Vector2Int(57, 96) })
            {
                var mode = start.x == 50 ? MovementMode.Run : MovementMode.Walk;
                player.GetComponent<ActorActionController>().PerformAction(scene.GetActor(0).GetMovementAction(mode));
                yield return null;
                var root = (Transform)player.Transform.NativeObject;
                var mesh = root.GetComponentInChildren<MeshRenderer>().transform;
                var shadow = root.Find("Shadow");
                player.Transform.Position = map.GetWorldPosition(start, 0);
                var goal = map.GetWorldPosition(start + Vector2Int.up * 10, 0);
                float previous = player.Transform.Position.y;
                for (int step = 0; step < 48; step++)
                {
                    movement.MoveTowards(goal, mode, false, .125f, Mathf.PI);
                    Call(movement, "OnLateUpdateGameEntity", 1f / 60f);
                    var position = player.Transform.Position;
                    Assert.That(position.y, Is.EqualTo(map.GetWorldPosition(map.GetTilePosition(position, 0), 0).y).Within(.001f));
                    Assert.That(Mathf.Abs(mesh.position.y - previous), Is.LessThan(.1f));
                    if (shadow != null)
                        Assert.That(shadow.position.y - mesh.position.y, Is.EqualTo(.07f).Within(.001f));
                    previous = mesh.position.y;
                }
                Assert.That(previous, Is.EqualTo(goal.y).Within(.01f));
            }

            // The two neighbouring tiles below this step straddle the height cutoff.
            var from = map.GetWorldPosition(new Vector2Int(53, 64), 0) + new Vector3(-.2375f, 0, -.288f);
            var to = map.GetWorldPosition(new Vector2Int(54, 64), 0) + new Vector3(.2375f, 0, -.288f);
            float before = from.y + map.WalkingModelOffset(from, 0);
            float after = to.y + map.WalkingModelOffset(to, 0);
            Assert.That(Mathf.Abs(after - before), Is.LessThan(.1f), "Walking across the slope edge");
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeLinfengChairsBlockTheBackrestButLeaveTheAisleOpen()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("q09", "cn11");
            var map = scene.GetTilemap();
            foreach (var (id, row, direction) in new[] { (3, 24, -1), (4, 9, 1) })
            {
                var from = map.GetWorldPosition(new Vector2Int(11, row), 0);
                var back = map.GetWorldPosition(new Vector2Int(11, row + direction), 0);
                Assert.That(map.TryResolvePlayerStep(0, from, back, out _), Is.False, $"chair {id}");
                Assert.That(map.TryResolvePlayerStep(0, back, from, out _), Is.True, "An old save can walk out.");
                var aisle = map.GetWorldPosition(new Vector2Int(16, row), 0);
                Assert.That(map.TryResolvePlayerStep(0, aisle, aisle + back - from, out _), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierTapPassesTheNearRaftAndBoardsTheSelectedOne() =>
            TapCarrierBothWays("m17", "7", 18, new Vector2Int(123, 138));

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierTapFromWaterSideWalksPastRaft19() =>
            TapCarrierBothWays("m17", "7", 18, new Vector2Int(119, 138), Vector3.forward * .2f, run: false);

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierTapFromWaterSideRunsPastRaft18() =>
            TapCarrierBothWays("m17", "7", 19, new Vector2Int(86, 138), Vector3.forward * .2f);

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierTapFromSideBankAtThirtyFps()
        {
            float previous = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 30f;
                yield return TapCarrierBothWays("m17", "7", 21, new Vector2Int(180, 217));
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierTapRoundsTheBankCornerAndReturns() =>
            TapCarrierBothWays("m07", "3", 3, new Vector2Int(133, 122));
#endif

        private static IEnumerator TapCarrierBothWays(string city, string room, int id, Vector2Int from,
            Vector3 offset = default, bool run = true)
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs(city, room);
            var carrier = scene.GetSceneObject(id);
            var deck = carrier.GetGameEntity().GetComponent<StandingPlatformController>();
            var path = carrier.ObjectInfo.Path;
            var far = path.GameBoxWaypoints[path.NumberOfWaypoints - 1].ToUnityPosition();
            int layer = carrier.ObjectInfo.LayerIndex;
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            movement.SetNavLayer(layer);
            actor.Transform.Position = scene.GetTilemap().GetWorldPosition(from, layer) + offset;
            Physics.SyncTransforms();
            var states = Get<GameStateManager>();
            foreach (var stop in new[] { far, deck.Transform.Position })
            {
                yield return new WaitForFixedUpdate();
                yield return null;
                var target = deck.Transform.Position;
                target.y = deck.GetPlatformHeight();
                Assert.That(movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
                {
                    [layer] = (target, true),
                }, run, deck), Is.True);
                yield return Wait(() => states.GetCurrentState() == GameState.Cutscene ||
                    !movement.IsMovementInProgress(), "tap to board");
                yield return new WaitForFixedUpdate();
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), $"stopped at {actor.Transform.Position}");
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay, "disembark");
                Assert.That(Vector3.Distance(deck.Transform.Position, stop), Is.LessThan(.1f));
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LavaCarrierCanBeBoardedFromTheBankOnTheWayToTheFireGhostHall() =>
            RideCarrierBothWays("m20", "4", 7, new Vector2Int(112, 37));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaCarrierEightLeavesTheThirdFloorBank() =>
            RideCarrierBothWays("m20", "3", 8, new Vector2Int(172, 23));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaCarrierNineCanBeBoardedOnTheReturnTrip() =>
            RideCarrierBothWays("m20", "3", 9, new Vector2Int(57, 81));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaCarrierThirtyTwoCrossesTheShortGap() =>
            RideCarrierBothWays("m20", "3", 32, new Vector2Int(218, 37));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeCarrierTowerCrossesFromTheNorthBank() =>
            RideCarrierBothWays("m17", "7", 21, new Vector2Int(175, 211));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeCarrierTowerLeavesTheCornerBank() =>
            RideCarrierBothWays("m17", "6", 7, new Vector2Int(220, 90));

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierNewImmortalRealmReturnsOnTheUpperLayer() =>
            RideCarrierBothWays("m25", "2", 7, new Vector2Int(224, 67), returnTrip: true);

        private static IEnumerator RideCarrierBothWays(string city, string room, int id, Vector2Int from, bool returnTrip = false)
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs(city, room);
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var carrier = scene.GetSceneObject(id);
            var deck = carrier.GetGameEntity();
            var path = carrier.ObjectInfo.Path;
            var start = deck.Transform.Position;
            var destination = path.GameBoxWaypoints[path.NumberOfWaypoints - 1].ToUnityPosition();
            if (returnTrip)
            {
                (start, destination) = (destination, start);
                deck.Transform.Position = start;
            }

            int layer = carrier.ObjectInfo.LayerIndex;
            actor.GetComponent<ActorMovementController>().SetNavLayer(layer);
            var states = Get<GameStateManager>();
            actor.Transform.Position = map.GetWorldPosition(from, layer);
            Physics.SyncTransforms();
            _activeFieldInput.AddDevice<UnityEngine.InputSystem.Touchscreen>();
            yield return null;

            IEnumerator Ride()
            {
                var heading = (deck.Transform.Position - actor.Transform.Position).normalized;
                var joystick = ((UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view")).Joystick;
                var origin = new Vector2(Screen.width * .25f, Screen.height * .5f);
                var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
                {
                    pointerId = 5,
                    position = origin,
                };
                var right = Get<CameraManager>().GetCameraTransform().Right;
                var forward = Vector3.Cross(right, Vector3.up);
                joystick.OnPointerDown(pointer);
                pointer.position += new Vector2(Vector3.Dot(heading, right), Vector3.Dot(heading, forward)) * Screen.width;
                joystick.OnDrag(pointer);
                float deadline = Time.realtimeSinceStartup + 3f;
                while (states.GetCurrentState() == GameState.Gameplay && Time.realtimeSinceStartup < deadline)
                    yield return null;
                joystick.OnPointerUp(pointer);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), $"stopped at {actor.Transform.Position}");
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay, "disembark on the opposite bank");
                Assert.That(map.TryGetTile(actor.Transform.Position, layer, out var bank) && bank.IsWalkable(), Is.True);
            }

            yield return Ride();
            Assert.That(Vector3.Distance(deck.Transform.Position, destination), Is.LessThan(.1f));
            yield return Ride();
            Assert.That(Vector3.Distance(deck.Transform.Position, start), Is.LessThan(.1f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierWalkingAlongTheBankDoesNotStartARide()
        {
            yield return BootAndEnter();
            foreach (var (city, room, id, stop, from, to, run) in new[]
            {
                ("m17", "7", 25, 0, new Vector2Int(166, 288), new Vector2Int(184, 288), false),
                ("m17", "7", 21, 3, new Vector2Int(179, 278), new Vector2Int(193, 278), false),
                ("m25", "2", 8, 7, new Vector2Int(224, 106), new Vector2Int(224, 118), false),
                ("m17", "7", 21, 3, new Vector2Int(162, 278), new Vector2Int(196, 278), true),
                ("m17", "7", 19, 1, new Vector2Int(180, 221), new Vector2Int(180, 186), true),
                ("m25", "2", 7, 7, new Vector2Int(224, 61), new Vector2Int(224, 68), true),
            })
            {
                var scene = LoadMazeWithoutCombatNpcs(city, room);
                var carrier = scene.GetSceneObject(id);
                carrier.GetGameEntity().Transform.Position = carrier.ObjectInfo.Path.GameBoxWaypoints[stop].ToUnityPosition();
                int layer = carrier.ObjectInfo.LayerIndex;
                var actor = scene.GetActorGameEntity(0);
                var movement = actor.GetComponent<ActorMovementController>();
                movement.SetNavLayer(layer);
                var map = scene.GetTilemap();
                actor.Transform.Position = map.GetWorldPosition(from, layer);
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                var states = Get<GameStateManager>();
                Assert.That(movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
                {
                    [layer] = (map.GetWorldPosition(to, layer), false),
                }, run), Is.True);
                yield return Wait(() => !movement.IsMovementInProgress() ||
                    states.GetCurrentState() != GameState.Gameplay, $"walk along {city}/{room} past carrier {id}");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay), $"carrier {id}");
                Assert.That(movement.GetTilePosition(), Is.EqualTo(to), $"carrier {id}");
                Assert.That(actor.Transform.Position.y, Is.EqualTo(map.GetWorldPosition(to, layer).y).Within(.05f),
                    $"bank height beside carrier {id}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierTowerWaitsForTheSwitchAndRemainsEnabledAfterReload()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m17", "6");
            var carrier = (MovableCarrierObject)scene.GetSceneObject(10);
            var actor = scene.GetActorGameEntity(0);
            actor.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(145, 178), 0);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(carrier.CanBoard(), Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));

            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(6));
            yield return Wait(() => carrier.CanBoard() &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "summon carrier");
            scene = LoadMazeWithoutCombatNpcs("m17", "6");
            carrier = (MovableCarrierObject)scene.GetSceneObject(10);
            Assert.That(carrier.CanBoard(), Is.True);
            var stop = carrier.ObjectInfo.Path.GameBoxWaypoints[3].ToUnityPosition();
            Assert.That(Vector3.Distance(carrier.GetGameEntity().Transform.Position, stop), Is.LessThan(.1f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeBishanSuspensionBridgeMeetsBothBanksAtSmallSteps()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m01", "1");
            var start = new Vector2Int(174, 49);
            var end = new Vector2Int(188, 49);
            yield return CheckPlatformCrossing(scene, start, end, false);
            yield return StandOnMazePlatform(scene, 10);
            yield return Wait(() => scene.GetSceneObject(11).GetGameEntity().GetComponent<StandingPlatformController>() != null &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "lower suspension bridge");
            yield return CheckPlatformCrossing(scene, start, end, true, stride: .05f);
            yield return CheckPlatformCrossing(scene, end, start, true, stride: .05f);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazePenglaiFloatingBridgeMeetsBothBanks()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m06", "3");
            var start = new Vector2Int(162, 155);
            var end = new Vector2Int(144, 172);
            yield return CheckPlatformCrossing(scene, start, end, false);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(9));
            yield return Wait(() => scene.GetSceneObject(10).ObjectInfo.SwitchState == 1 &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "raise floating bridge");
            yield return CheckPlatformCrossing(scene, start, end, true);
            yield return CheckPlatformCrossing(scene, end, start, true, tap: true);
        }

        private static IEnumerator CheckPlatformCrossing(GameScene scene, Vector2Int from, Vector2Int to,
            bool open, bool tap = false, Vector3 offset = default, float stride = .125f)
        {
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            var start = map.GetWorldPosition(from, 0) + offset;
            var goal = map.GetWorldPosition(to, 0) + offset;
            var tick = new WaitForFixedUpdate();
            movement.CancelMovement();
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return tick;
            yield return tick;

            if (tap)
                Assert.That(movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
                {
                    [0] = (goal, false),
                }, false), Is.True);

            int stalled = 0;
            int maxTicks = Mathf.Max(360, Mathf.CeilToInt(Vector3.Distance(start, goal) / stride) + 30);
            for (int i = 0; i < maxTicks && stalled < 15 && movement.GetTilePosition() != to; i++)
            {
                var before = player.Transform.Position;
                if (!tap)
                    movement.MoveTowards(goal, MovementMode.Walk, false, stride, Mathf.PI);
                yield return tick;
                stalled = Vector3.Distance(before, player.Transform.Position) < .005f ? stalled + 1 : 0;
                Assert.That(player.Transform.Position.y, Is.GreaterThan(Mathf.Min(start.y, goal.y) - 1f), "Fell off the platform");
            }
            movement.CancelMovement();
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            string route = $"{from} to {to}, tap={tap}, stopped at {movement.GetTilePosition()}";
            if (open)
                Assert.That(movement.GetTilePosition(), Is.EqualTo(to), route);
            else
            {
                Assert.That(stalled, Is.EqualTo(15), route);
                Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.GreaterThan(2f), route);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeLingshanNorthwestBridgeNeedsTheBluePlateAndStaysOpenOnReturn()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m19", "2");
            var north = new Vector2Int(51, 16);
            var south = new Vector2Int(51, 58);
            var bridge = scene.GetSceneObject(3);
            yield return CheckPlatformCrossing(scene, north, south, false);
            yield return StandOnMazePlatform(scene, 7);
            yield return Wait(() => bridge.ObjectInfo.SwitchState == 1 && !bridge.HasPendingMotion &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "northwest bridge raised");
            yield return CheckPlatformCrossing(scene, north, south, true, stride: .05f);
            LoadMazeMechanismScene("m19", "1");
            yield return null;
            scene = LoadMazeWithoutCombatNpcs("m19", "2");
            yield return CheckPlatformCrossing(scene, south, north, true, tap: true);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRaisedBridgeConnectsBothBanksInLingshanCave() =>
            CrossRaisedBridge("m19", "2", 8, 4, new Vector2Int(103, 7), new Vector2Int(140, 7));

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRaisedBridgeConnectsBothBanksInSwordTomb() =>
            CrossRaisedBridge("m24", "3", 6, 18, new Vector2Int(79, 113), new Vector2Int(84, 134));

        private static IEnumerator CrossRaisedBridge(string city, string room, int switchId, int bridgeId,
            Vector2Int start, Vector2Int end)
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs(city, room);
            var bridge = scene.GetSceneObject(bridgeId);
            if (city == "m24")
            {
                yield return CheckPlatformCrossing(scene, start, end, false);
                yield return CheckPlatformCrossing(scene, end, start, false, tap: true);
            }
            yield return StandOnMazePlatform(scene, switchId);
            yield return Wait(() => bridge.ObjectInfo.SwitchState == 1 && !bridge.HasPendingMotion &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "bridge raised");

            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            actor.Transform.Position = map.GetWorldPosition(start, 0);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();

            foreach (var bank in new[] { end, start })
            {
                var goal = map.GetWorldPosition(bank, 0);
                for (int i = 0; i < 240 && movement.GetTilePosition() != bank; i++)
                {
                    movement.MoveTowards(goal, MovementMode.Run, false, .125f, 1f);
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(movement.GetTilePosition(), Is.EqualTo(bank));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionTowerCarrierReturnsToTheNorthBank()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m17", "7");
            var actor = scene.GetActorGameEntity(0);
            var carrier = scene.GetSceneObject(21);
            var deck = carrier.GetGameEntity();
            deck.Transform.Position = carrier.ObjectInfo.Path.GameBoxWaypoints[3].ToUnityPosition();
            actor.Transform.Position = deck.Transform.Position;
            Physics.SyncTransforms();
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Cutscene, "board");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "disembark");
            var map = scene.GetTilemap();
            var movement = actor.GetComponent<ActorMovementController>();
            Assert.That(map.GetTilePosition(deck.Transform.Position, 0), Is.EqualTo(new Vector2Int(175, 217)));
            Assert.That(movement.GetTilePosition().y, Is.LessThan(213));
            Assert.That(map.TryGetTile(actor.Transform.Position, 0, out var bank) && bank.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(new Vector2Int(175, 213), 0, out var edge) && edge.IsWalkable(), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeTowerCarrierTurnsBackWhenTheLandingIsRaised()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m17", "7");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(11));
            yield return Wait(() => scene.GetSceneObject(5).ObjectInfo.LayerIndex == 1 &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "raise destination");
            var deck = scene.GetSceneObject(22).GetGameEntity();
            var initial = deck.Transform.Position;
            var actor = scene.GetActorGameEntity(0);
            actor.Transform.Position = initial;
            Physics.SyncTransforms();
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Cutscene, "board");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "return");
            Assert.That(Vector3.Distance(deck.Transform.Position, initial), Is.LessThan(.1f));
            Assert.That(Vector3.Distance(actor.Transform.Position, initial), Is.GreaterThan(3f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionBishanLotusBankCanBeCrossedBothWays()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m01", "1");
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            actor.Transform.Position = map.GetWorldPosition(new Vector2Int(224, 240), 0);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            foreach (var cell in new[] { new Vector2Int(224, 234), new Vector2Int(224, 240) })
            {
                var goal = map.GetWorldPosition(cell, 0);
                for (int i = 0; i < 80 && movement.GetTilePosition() != cell; i++)
                    movement.MoveTowards(goal, MovementMode.Walk, false, .125f, 1f);
                Assert.That(movement.GetTilePosition(), Is.EqualTo(cell));
            }

            Assert.That(map.TryGetTile(new Vector2Int(214, 111), 0, out var jump) && jump.IsWalkable(), Is.False);
            Assert.That(map.TryGetTile(new Vector2Int(224, 233), 0, out var margin) && margin.IsWalkable(), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeTowerBaguaBasesAndLiftEdgesKeepTheirPhysicalBounds()
        {
            yield return BootAndEnter();
            foreach (var room in new[] { "4", "6" })
            {
                var scene = LoadMazeWithoutCombatNpcs("m17", room);
                foreach (int id in room == "4" ? new[] { 1 } : new[] { 3, 5, 6 })
                {
                    var panel = scene.GetSceneObject(id);
                    var box = panel.GetGameEntity().GetComponent<BoxCollider>();
                    bool alongWall = room == "6" && id == 3;
                    Assert.That(box.size.x, Is.GreaterThan(alongWall ? 5.9f : 7f), $"{room}/{id}");
                    Assert.That(box.size.z, Is.GreaterThan(alongWall ? 1.4f : 1.8f));
                    Assert.That(panel.IsDirectlyInteractable(2f), Is.True);
                    var indicator = box.transform.Find("Switch_Interaction_Indicator");
                    Assert.That(indicator, Is.Not.Null);
                    var meshes = indicator.GetComponentsInChildren<MeshRenderer>(true);
                    Assert.That(meshes, Is.Not.Empty);
                    Assert.That(meshes.All(mesh => mesh.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off), Is.True);
                }
            }
            var lifts = LoadMazeWithoutCombatNpcs("m17", "7");
            Physics.SyncTransforms();
            for (int id = 3; id <= 8; id++)
            {
                var deck = lifts.GetSceneObject(id).GetGameEntity().GetComponent<StandingPlatformController>();
                var pose = deck.GetCollider().transform;
                var inside = pose.TransformPoint(6.8f, 0f, 0f);
                var outside = pose.TransformPoint(7.2f, 0f, 0f);
                Assert.That(deck.AllowsStandingAt(inside, 0), Is.True);
                Assert.That(deck.CanStepOnDeck(inside, outside, 0, lifts.GetTilemap()), Is.False);
                Assert.That(deck.CanStepOnDeck(outside, inside, 0, lifts.GetTilemap()), Is.True);
                if (id == 3)
                {
                    var player = lifts.GetActorGameEntity(0);
                    var movement = player.GetComponent<ActorMovementController>();
                    movement.SetNavLayer(1);
                    outside.y = deck.GetPlatformHeight();
                    player.Transform.Position = outside;
                    ((LiftingPlatformObject)lifts.GetSceneObject(id)).RestoreLegacyRiderLayer(lifts, 0);
                    Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                    Assert.That(deck.AllowsStandingAt(player.Transform.Position, 0), Is.True);
                    Assert.That(Vector3.Distance(player.Transform.Position, outside), Is.LessThan(.5f));
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeTowerChestWallAndRaisedStonesKeepTheCrossingOpen()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m17", "3");
            var map = scene.GetTilemap();
            for (int x = 25; x <= 37; x++)
            {
                Assert.That(map.TryGetTile(new Vector2Int(x, 22), 0, out var wall) && wall.IsWalkable(), Is.False);
                Assert.That(map.TryGetTile(new Vector2Int(x, 23), 0, out var path) && path.IsWalkable(), Is.True);
            }
            var leader = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            leader.SetNavLayer(0);
            foreach (float offset in new[] { 0f, -.27f })
            {
                var old = map.GetWorldPosition(new Vector2Int(30, 22), 0) + Vector3.forward * offset;
                var recovered = leader.RestoreSavedPosition(old);
                Assert.That(map.GetTilePosition(recovered, 0), Is.EqualTo(new Vector2Int(30, 23)));
                Assert.That(leader.RestoreSavedPosition(recovered), Is.EqualTo(recovered));
            }

            // M17/1503 swaps the submerged scenery for two rotating bridges.
            foreach (int id in new[] { 1, 2 })
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
            foreach (int id in new[] { 23, 24 })
            {
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
                var deck = scene.GetSceneObject(id).GetGameEntity().GetComponent<StandingPlatformController>();
                var pose = deck.GetCollider().transform;
                Assert.That(deck.AllowsStandingAt(pose.TransformPoint(1.8f, 0, 0), 1), Is.False);
                Assert.That(deck.AllowsStandingAt(pose.TransformPoint(1.1f, 0, 1.8f), 1), Is.False);
                Assert.That(deck.AllowsStandingAt(pose.TransformPoint(0, 0, 1.8f), 1), Is.True);
                var actor = scene.GetActorGameEntity(0);
                var movement = actor.GetComponent<ActorMovementController>();
                movement.SetNavLayer(1);
                Vector3 bank = map.GetWorldPosition(new Vector2Int(87, id == 23 ? 90 : 49), 1);
                Vector3 other = map.GetWorldPosition(new Vector2Int(87, id == 23 ? 123 : 81), 1);
                actor.Transform.Position = bank;
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                var target = pose.TransformPoint(1f, 0, 0);
                target.y = deck.GetPlatformHeight();
                var center = pose.TransformPoint(Vector3.zero);
                center.y = target.y;
                var offsetBank = map.GetWorldPosition(id == 23 ? new Vector2Int(88, 123) : new Vector2Int(85, 81), 1);
                var offsetStart = map.GetWorldPosition(id == 23 ? new Vector2Int(89, 90) : new Vector2Int(86, 49), 1);
                var startSide = map.GetWorldPosition(new Vector2Int(88, id == 23 ? 90 : 49), 1);
                var farSide = map.GetWorldPosition(new Vector2Int(88, id == 23 ? 123 : 81), 1);
                // Both hits are ordinary bank tiles. Neither supplies a tapped platform.
                foreach (var goal in new[] { target, other, center, offsetBank, center, offsetStart, center, startSide, farSide, startSide, bank })
                {
                    bool onDeck = goal == target || goal == center;
                    Assert.That(movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
                    {
                        [1] = (goal, onDeck)
                    }, true, onDeck ? deck : null), Is.True);
                    yield return Wait(() => !movement.IsMovementInProgress(), "tower bridge tap");
                    Assert.That(Vector3.Distance(actor.Transform.Position, goal), Is.LessThan(.25f),
                        $"{id} stopped at {pose.InverseTransformPoint(actor.Transform.Position)}, goal {pose.InverseTransformPoint(goal)}");
                }

                // Older saves could leave the rider beside the narrow link between stones.
                var edge = pose.TransformPoint(1.2f, 0f, 1.775f);
                edge.y = deck.GetPlatformHeight();
                var farStone = pose.TransformPoint(1.2f, 0f, 7.206f);
                farStone.y = deck.GetPlatformHeight();
                foreach (var goal in new[] { farStone, farSide, bank })
                {
                    actor.Transform.Position = movement.RestoreSavedPosition(edge);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                    bool onDeck = goal == farStone;
                    Assert.That(movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
                    {
                        [1] = (goal, onDeck)
                    }, false, onDeck ? deck : null), Is.True);
                    yield return Wait(() => !movement.IsMovementInProgress(), "leave old stone edge");
                    Assert.That(Vector3.Distance(actor.Transform.Position, goal), Is.LessThan(.25f));
                }
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeCarrierYangmingCanReboardFromTheUpperLanding()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m07", "3");
            var carrier = scene.GetSceneObject(7);
            var deck = carrier.GetGameEntity();
            var upper = deck.Transform.Position;
            var lower = carrier.ObjectInfo.Path.GameBoxWaypoints[3].ToUnityPosition();
            deck.Transform.Position = lower;
            var actor = scene.GetActorGameEntity(0);
            actor.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(167, 141), 0);
            Physics.SyncTransforms();
            var game = Get<GamePlay.PlayerGamePlayManager>();
            var states = Get<GameStateManager>();
            foreach (var stop in new[] { upper, lower })
            {
                yield return new WaitForFixedUpdate();
                // Keep aiming at the deck. A fixed joystick heading can slide around
                // the blocked corner even when the direct return path is cut off.
                for (int i = 0; i < 60 && states.GetCurrentState() == GameState.Gameplay; i++)
                {
                    var direction = deck.Transform.Position - actor.Transform.Position;
                    direction.y = 0f;
                    Call(game, "PlayerActorMoveTowards", direction.normalized, MovementMode.Run, 1f / 60f);
                    yield return new WaitForFixedUpdate();
                }
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), $"stopped at {actor.Transform.Position}");
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay, "disembark");
                Assert.That(Vector3.Distance(deck.Transform.Position, stop), Is.LessThan(.1f));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeYangmingEmptyCarrierFollowsItsOwnBendsAndCanReverse()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m07", "2");
            var source = scene.GetSceneObject(9);
            var other = (MovableCarrierObject)scene.GetSceneObject(10);
            var deck = other.GetGameEntity().Transform;
            var start = deck.Position;
            var path = other.ObjectInfo.Path.GameBoxWaypoints;
            var corner = path[1].ToUnityPosition();
            var ctx = new InteractionContext
            {
                CurrentScene = scene,
                InitObjectId = 9,
                PlayerActorGameEntity = scene.GetActorGameEntity(0),
            };
            void Trigger()
            {
                var trip = source.InteractAsync(ctx);
                Assert.That(trip.MoveNext(), Is.True);
                (trip as System.IDisposable)?.Dispose();
            }

            Trigger();
            Assert.That(deck.Position, Is.EqualTo(start));
            Assert.That(other.CanBoard(), Is.False);
            other.TickEmptyTrip(1f);
            Assert.That(deck.Position.z, Is.EqualTo(corner.z).Within(.02f));
            Assert.That(Vector3.Distance(deck.Position, corner), Is.InRange(3f, 3.2f));
            var midway = deck.Position;
            Trigger();
            Assert.That(deck.Position, Is.EqualTo(midway));
            other.TickEmptyTrip(2f);
            Assert.That(deck.Position, Is.EqualTo(start));
            Assert.That(other.CanBoard(), Is.True);
            Trigger();
            other.TickEmptyTrip(.2f);
            var reloaded = ObjectMovementLoad("m07", "2").GetSceneObject(10);
            ObjectMovementAssertPosition(reloaded, path[3].ToUnityPosition());
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeYangmingThirdEntranceFacesIntoTheNiche()
        {
            yield return BootAndEnter();
            LoadMazeWithoutCombatNpcs("m07", "2");
            var scene = LoadMazeWithoutCombatNpcs("m07", "3");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(-1, 173, 83));
            yield return null;
            var camera = Camera.main;
            Vector3 player = scene.GetActorGameEntity(0).Transform.Position;
            Assert.That(camera.transform.position.x, Is.GreaterThan(player.x));
            Assert.That(camera.transform.position.z, Is.LessThan(player.z));
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(camera.transform.eulerAngles.y, 307.35f)), Is.LessThan(.1f));
            ScreenEffectsPlayTests.CaptureCamera(camera, "Yangming-third-entrance");

            // Reload the same model so the cached entrance view competes with the explicit pose.
            Pal3.Instance.Execute(new CameraSetInitialStateOnNextSceneLoadCommand(30f, 127f, 0f, 0));
            LoadMazeWithoutCombatNpcs("m07", "3");
            yield return null;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(camera.transform.eulerAngles.y, 127f)), Is.LessThan(.1f));
            LoadMazeWithoutCombatNpcs("m07", "2");
            LoadMazeWithoutCombatNpcs("m07", "3");
            yield return null;
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(camera.transform.eulerAngles.y, 307.35f)), Is.LessThan(.1f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionTowerBaguaSwitchesBlockTheirWholeBase()
        {
            yield return BootAndEnter();
            foreach (var (room, id) in new[] { ("4", 9), ("5", 7), ("7", 4) })
            {
                var scene = LoadMazeWithoutCombatNpcs("m11", room);
                Physics.SyncTransforms();
                var obj = scene.GetSceneObject(id);
                var box = obj.GetGameEntity().GetComponent<BoxCollider>();
                Assert.That(box.enabled && !box.isTrigger, Is.True);
                Assert.That(box.size.x, Is.GreaterThan(6f), room);
                Assert.That(box.size.z, Is.GreaterThan(1.5f), room);
                Assert.That(obj.IsDirectlyInteractable(2f), Is.True, room);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionTowerTapAroundTheBankCorner()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m11", "8");
            var lift = scene.GetSceneObject(5);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(5));
            yield return Wait(() => lift.ScriptMovementSpecialState == 2 && !lift.HasPendingScriptMovement &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "stones raised");

            var deck = lift.GetGameEntity().GetComponent<StandingPlatformController>();
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var pose = deck.GetCollider().transform;
            var stone = pose.TransformPoint(.5f, 0f, 3.603f);
            var lastStone = pose.TransformPoint(.5f, 0f, 7.206f);
            var corner = pose.TransformPoint(.9f, 0f, 8.1f);
            stone.y = deck.GetPlatformHeight();
            lastStone.y = stone.y;
            corner.y = stone.y;
            var bank = scene.GetTilemap().GetWorldPosition(new Vector2Int(90, 81), 1);
            var besideExit = scene.GetTilemap().GetWorldPosition(new Vector2Int(84, 86), 1);
            var otherSide = scene.GetTilemap().GetWorldPosition(new Vector2Int(89, 88), 1);
            var oppositeEdge = pose.TransformPoint(-.5f, 0f, 3.603f);
            oppositeEdge.y = stone.y;
            var link = pose.TransformPoint(-.44f, 0f, 5.5f);
            link.y = stone.y;
            movement.SetNavLayer(1);
            actor.Transform.Position = stone;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(movement.IsRidingPlatform(deck), Is.True);
            var camera = UnityEngine.Camera.main;
            var restore = Get<CameraManager>().BeginManualView(55f);
            try
            {
                foreach (var target in new[] { bank, lastStone, bank, corner, bank, stone, besideExit, oppositeEdge, otherSide, link, otherSide })
                {
                    camera.transform.position = target + new Vector3(0, 10, -5);
                    camera.transform.LookAt(target);
                    Physics.SyncTransforms();
                    float previous = pose.InverseTransformPoint(actor.Transform.Position).z;
                    yield return NpcPointerMouseClick(camera.WorldToScreenPoint(target));
                    yield return Wait(() =>
                    {
                        if (target == link || target == otherSide)
                        {
                            float z = pose.InverseTransformPoint(actor.Transform.Position).z;
                            Assert.That(target == link ? previous - z : z - previous, Is.GreaterThanOrEqualTo(-.01f),
                                $"reversed from {previous} to {z} on the last stone");
                            previous = z;
                        }
                        return !movement.IsMovementInProgress();
                    }, "crossing the bank corner");
                    Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene), "stay on floor eight");
                    Assert.That(Vector3.Distance(actor.Transform.Position, target), Is.LessThan(.2f),
                        $"stopped at {actor.Transform.Position}, target {target}");
                }
            }
            finally
            {
                restore();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionTowerTapCrossesTheNarrowGapsBetweenStones()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m11", "8");
            var lift = scene.GetSceneObject(6);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(6));
            yield return Wait(() => lift.ScriptMovementSpecialState == 2 && !lift.HasPendingScriptMovement &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "stones raised");

            var deck = lift.GetGameEntity().GetComponent<StandingPlatformController>();
            var pose = deck.GetCollider().transform;
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            Vector3 Top(float x, float z)
            {
                var point = pose.TransformPoint(x, 0f, z);
                point.y = deck.GetPlatformHeight();
                return point;
            }

            movement.SetNavLayer(1);
            actor.Transform.Position = Top(.95f, -7.206f);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(movement.IsRidingPlatform(deck), Is.True);
            foreach (var goal in new[]
            {
                Top(.95f, -3.603f), Top(-.95f, 7.206f), Top(.95f, -7.206f),
                // Turn back from the narrow link to the side of the same stone.
                Top(.44f, -5.46f), Top(.95f, -6.40f),
            })
            {
                Assert.That(deck.AllowsStandingAt(goal, 1), Is.True);
                Assert.That(movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
                {
                    [1] = (goal, true)
                }, true), Is.True);
                yield return Wait(() => !movement.IsMovementInProgress(), "crossing stones");
                Assert.That(Vector3.Distance(actor.Transform.Position, goal), Is.LessThan(.2f),
                    $"stopped at {pose.InverseTransformPoint(actor.Transform.Position)}");
            }

            var bank = scene.GetTilemap().GetWorldPosition(new Vector2Int(86, 91), 1);
            actor.Transform.Position = bank;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(movement.IsRidingPlatform(deck), Is.False);

            var camera = UnityEngine.Camera.main;
            var restore = Get<CameraManager>().BeginManualView(55f);
            try
            {
                // The far bank overlaps the end of the last stone, including ground outside its corners.
                var farBank = scene.GetTilemap().GetWorldPosition(new Vector2Int(89, 122), 1);
                farBank.z -= .2f;
                Assert.That(deck.AllowsStandingAt(farBank, 1), Is.False);
                var nearEdge = scene.GetTilemap().GetWorldPosition(new Vector2Int(89, 94), 1);
                var nearBank = scene.GetTilemap().GetWorldPosition(new Vector2Int(89, 93), 1);
                var besideStairs = scene.GetTilemap().GetWorldPosition(new Vector2Int(89, 84), 1);
                var lowerBank = Top(1.864f, -11.531f);
                lowerBank.y = scene.GetTilemap().GetWorldPosition(new Vector2Int(84, 88), 1).y;
                foreach (Vector3 target in new[]
                {
                    Top(.95f, -3.603f), bank, Top(-.95f, 3.603f), farBank, Top(-.95f, 3.603f), nearEdge, nearBank,
                    // A straight crossing just inside the gap still has to clear the low bank corner.
                    Top(.205f, -4.518f), lowerBank, Top(-.5f, -3.603f), besideStairs
                })
                {
                    camera.transform.position = target + new Vector3(0, 10, -5);
                    camera.transform.LookAt(target);
                    Physics.SyncTransforms();
                    yield return NpcPointerMouseClick(camera.WorldToScreenPoint(target));
                    yield return Wait(() =>
                    {
                        // A short step along the bank needs no detour towards the centre of the stone.
                        if (target == nearBank)
                            Assert.That(actor.Transform.Position.x, Is.EqualTo(nearBank.x).Within(.2f));
                        return !movement.IsMovementInProgress();
                    }, "crossing between bank and stones");
                    Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene), "stay on floor eight");
                    Assert.That(Vector3.Distance(actor.Transform.Position, target), Is.LessThan(.2f),
                        $"stopped at {pose.InverseTransformPoint(actor.Transform.Position)}, target {pose.InverseTransformPoint(target)}");
                }
            }
            finally
            {
                restore();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TowerLiftExposedEdgesKeepFeetOnTheDeckAtBothStops()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m11", "4");
            var map = scene.GetTilemap();
            for (int id = 3; id <= 8; id++)
            {
                var lift = scene.GetSceneObject(id);
                var deck = lift.GetGameEntity().GetComponent<StandingPlatformController>();
                var pose = deck.GetCollider().transform;
                foreach (int layer in new[] { 0, 1 })
                {
                    if (layer == 1)
                    {
                        var top = pose.position;
                        top.y = lift.ObjectInfo.GetParameterValue(0).ToUnityYPosition();
                        pose.position = top;
                        deck.SetLayerIndex(layer);
                    }
                    Physics.SyncTransforms();
                    // M11/4's _d.pol deck ends at 6.977 by 5.856 in local space.
                    foreach (float x in new[] { -7f, 7f })
                    {
                        foreach (float z in new[] { -5.88f, 5.88f })
                            Assert.That(deck.AllowsStandingAt(pose.TransformPoint(x, 0f, z), layer), Is.False);
                    }
                    foreach (var direction in new[] { Vector3.left, Vector3.right, Vector3.back, Vector3.forward })
                    {
                        float extent = direction.x == 0f ? 5.856f : 6.977f;
                        Vector3 At(float offset) => pose.TransformPoint(direction * (extent + offset));
                        Vector3 bank = At(.6f);
                        if (layer == 1 && map.TryGetTile(bank, layer, out var tile) && tile.IsWalkable() &&
                            Mathf.Abs(tile.GameBoxYPosition.ToUnityYPosition() - bank.y) <= scene.MaxWalkingStep)
                        {
                            Assert.That(deck.CanStepOnDeck(At(-.2f), At(.2f), layer, map), Is.True, $"bridge {id}");
                            continue;
                        }

                        string edge = $"lift {id} layer {layer} direction {direction}";
                        Assert.That(deck.AllowsStandingAt(At(-.02f), layer), Is.True, edge);
                        Assert.That(deck.CanStepOnDeck(At(-.02f), At(.02f), layer, map), Is.False, edge);
                        Assert.That(deck.CanStepOnDeck(At(.02f), At(-.02f), layer, map), Is.True, edge);
                    }
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionTowerLiftEdgesFollowTheDeck()
        {
            yield return BootAndEnter();
            foreach (var (room, id, halfWidth) in new[] { ("4", 3, 6.97f), ("4", 8, 6.97f), ("8", 5, 1.58f) })
            {
                var scene = LoadMazeWithoutCombatNpcs("m11", room);
                Physics.SyncTransforms();
                var deck = scene.GetSceneObject(id).GetGameEntity().GetComponent<StandingPlatformController>();
                var pose = deck.GetCollider().transform;
                bool Allows(float x, float z) => deck.AllowsStandingAt(pose.TransformPoint(x, 0f, z), deck.LayerIndex);
                Assert.That(Allows(halfWidth - .1f, 0f), Is.True, room);
                Assert.That(Allows(halfWidth + .2f, 0f), Is.False, room);
                Vector3 outside = pose.TransformPoint(halfWidth + .3f, 0f, 0f);
                Vector3 inward = pose.TransformPoint(halfWidth + .2f, 0f, 0f);
                Assert.That(deck.CanStepOnDeck(outside, inward, 0, scene.GetTilemap()), Is.True, "old save on padded edge");
                Assert.That(deck.CanStepOnDeck(inward, outside, 0, scene.GetTilemap()), Is.False);
                Vector3 raised = pose.position;
                raised.y = scene.GetSceneObject(id).ObjectInfo.GetParameterValue(0).ToUnityYPosition();
                pose.position = raised;
                deck.SetLayerIndex(1);
                Physics.SyncTransforms();
                Assert.That(deck.AllowsStandingAt(raised, 0), Is.False);
                Assert.That(deck.AllowsStandingAt(raised, 1), Is.True);
                if (id == 3 || id == 8)
                {
                    var approach = id == 3 ? new Vector3(7.25f, 0f, 0f) : new Vector3(0f, 0f, -5.95f);
                    Assert.That(deck.AllowsStandingAt(pose.TransformPoint(approach), 1), Is.True, $"bridge {id}");
                    Assert.That(deck.AllowsStandingAt(pose.TransformPoint(-approach), 1), Is.False);
                }

                if (room == "8")
                {
                    Assert.That(Allows(1.3f, 1.5f), Is.False);
                    for (int i = -86; i <= 86; i++)
                        Assert.That(Allows(0, i * .1f), Is.True, $"bridge centre {i}");
                }
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeTowerDeactivatedStonesReleaseTheirDeckImmediately()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = LoadMazeWithoutCombatNpcs("m17", "3");
            const int id = 23;
#elif PAL3A
            var scene = LoadMazeWithoutCombatNpcs("m11", "8");
            const int id = 5;
#endif
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            var deck = scene.GetSceneObject(id).GetGameEntity().GetComponent<StandingPlatformController>();
            var pose = deck.GetCollider().transform;
            var middle = pose.position;
            var edge = pose.TransformPoint(1f, 0, 0);
            var far = pose.TransformPoint(1f, 0, 7.2f);
            var turns = new System.Collections.Generic.List<Vector3>();
            Assert.That(deck.AllowsStandingAt(middle, deck.LayerIndex), Is.True);
            deck.AppendTapWayPoints(edge, far, turns);
            Assert.That(turns, Is.Not.Empty);

            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
            Assert.That(deck.AllowsStandingAt(middle, deck.LayerIndex), Is.False);
            turns.Clear();
            deck.AppendTapWayPoints?.Invoke(edge, far, turns);
            Assert.That(turns, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LooseItemsWithMissingNormalsHaveLitFacesAndKeepTheirSceneAnchors()
        {
            yield return BootAndEnter();
#if PAL3
            Check("q09", "c", 30, itemLighting: false); // Boat stored alongside item models.
            Check("q01", "x", 13, itemLighting: false);
            Check("q13", "q13", 37, itemLighting: false); // Same sign, classified as General here.
            Check("q05", "n10", 3); // An actual item with authored normals.
            Check("q01", "x", 6);
            Check("m10", "5", 16);
            Check("q01", "yn09", 5);
            Check("m01", "1", 15);
            Check("m17", "7", 28);
#elif PAL3A
            Check("q01", "q01", 62);
            Check("q09", "s", 7);
            Check("q10", "q10", 33);
            Check("q09", "bn08", 3);
            Check("q09", "x", 27);
            var mouse = Check("q09", "sn01c", 2);
            var bounds = mouse.GetRendererBounds();
            Assert.That(bounds.center.z, Is.EqualTo(-4.72f).Within(.02f));
            Assert.That(bounds.min.y, Is.EqualTo(.87f).Within(.02f));
            var inventory = Get<InventoryManager>();
            var scene = Get<SceneManager>().GetCurrentScene();
            int item = mouse.ObjectInfo.Parameters[0];
            int quantity = inventory.GetQuantity(item);
            yield return mouse.InteractAsync(new InteractionContext
            {
                StartedByPlayer = true,
                CurrentScene = scene,
                PlayerActorGameEntity = scene.GetActorGameEntity(0),
                InitObjectId = mouse.ObjectInfo.Id
            });
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(quantity + 1));
#endif

            SceneObject Check(string city, string room, int id, bool itemLighting = true)
            {
                var scene = LoadMazeMechanismScene(city, room);
                var obj = scene.GetSceneObject(id);
                if (!obj.IsActivated)
                    Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
                var entity = obj.GetGameEntity();
                Assert.That(entity.Transform.Position, Is.EqualTo(obj.ObjectInfo.GameBoxPosition.ToUnityPosition()));
                var meshes = entity.GetComponentsInChildren<MeshFilter>();
                Assert.That(meshes, Is.Not.Empty);
                foreach (var filter in meshes)
                {
                    var material = filter.GetComponent<MeshRenderer>().sharedMaterial;
                    if (!material.HasProperty("_IsCharacter"))
                        continue;
                    Assert.That(material.GetFloat("_IsCharacter"), Is.EqualTo(itemLighting ? 1f : 0f), $"{city}/{room} #{id}");
                    if (itemLighting)
                        Assert.That(filter.sharedMesh.normals.Distinct().Count(), Is.GreaterThan(1));
                }

                return obj;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionLiftKeepsUpperStopInViewBothWays()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = LoadMazeMechanismScene("m17", "7");
            const int id = 3;
#elif PAL3A
            var scene = ObjectMovementLoad("m11", "8");
            const int id = 5;
#endif
            var camera = Get<CameraManager>();
            var lift = scene.GetSceneObject(id);
            var deck = lift.GetGameEntity().Transform;
            Vector3 upper = deck.Position;
            upper.y = lift.ObjectInfo.GetParameterValue(0).ToUnityYPosition();
            float lower = deck.Position.y;
            foreach (float destination in new[] { upper.y, lower })
            {
                float start = deck.Position.y;
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(id));
                yield return Wait(() => Mathf.Abs(deck.Position.y - start) > .1f, "platform started moving");
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(upper));
                Assert.That(Field(camera, "_lookAtGameEntity"), Is.Null);
                yield return Wait(() => Mathf.Abs(deck.Position.y - destination) < .001f, "platform arrived");
                yield return new WaitForSeconds(.5f);
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(upper));
                Assert.That(Vector3.Distance((Vector3)Field(camera, "_actualLookAtPoint"), upper), Is.LessThan(.1f));
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "control restored");
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeRegressionDelayedCameraReleaseRespectsNewerAndScriptedViews()
        {
            yield return BootAndEnter();
            var camera = Get<CameraManager>();
            var point = new Vector3(10f, 2f, 3f);
            using var first = camera.BeginMechanismFocus(point);
            using var next = camera.BeginMechanismFocus(point);
#if PAL3
            first.Complete();
#endif
            first.Dispose();
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(point));
            var scripted = point.ToGameBoxPosition();
            Pal3.Instance.Execute(new CameraFocusOnPositionCommand(scripted.X, scripted.Y, scripted.Z));
#if PAL3
            next.Complete();
#endif
            next.Dispose();
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(point));
            Assert.That(camera.BeginMechanismFocus(Vector3.zero), Is.Null);
            camera.ReturnToPlayer();
#if PAL3A
            using var beforeSpring = camera.BeginMechanismFocus(point);
            Assert.That(beforeSpring, Is.Not.Null);
            camera.BindNativeThreePhasePoint(Vector3.up);
            beforeSpring.Dispose();
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(Vector3.up));
            camera.ReturnToPlayer();
            using var beforeGhost = camera.BeginMechanismFocus(point);
            Assert.That(beforeGhost, Is.Not.Null);
            camera.BindGhostNativePlayer();
            Assert.That(Field(camera, "_mechanismFocus"), Is.Null);
#endif
            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            Assert.That(camera.BeginMechanismFocus(point), Is.Null);
            camera.ReturnToPlayer();
        }

        private static IEnumerator CheckMechanismReturnPan(GameScene scene, Vector3 destination)
        {
            var camera = Get<CameraManager>();
            var player = scene.GetActorGameEntity(0);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "control restored");
            bool intermediate = false;
            yield return Wait(() =>
            {
                Vector3 focus = camera.CaptureCheckpointFocus().ToUnityPosition();
                float distance = Vector3.Distance(focus, player.Transform.Position);
                intermediate |= distance > 2f && Vector3.Distance(focus, destination) > 2f;
                return distance < .1f;
            }, "camera caught up with the player");
            Assert.That(camera.IsNativeSpringActive, Is.False);
            Assert.That(intermediate, Is.True, "Releasing the last mechanism must pan back across gameplay resume.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazePlacementAndFocusInOneFramePanFromTheNewPlayerPosition()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m19", "1");
#elif PAL3A
            var scene = ObjectMovementLoad("m17", "2");
#endif
            var camera = Get<CameraManager>();
            var player = scene.GetActorGameEntity(0);
            var tile = player.GetComponent<ActorMovementController>().GetTilePosition();
            const float step = 1f / 60f;
            foreach (bool mechanism in new[] { true, false })
            {
                camera.ReturnToPlayer();
                player.Transform.Position += Vector3.back * 20f;
                camera.SynchronizeAfterGameplayResume();
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
                Vector3 start = player.Transform.Position;
                Vector3 target = start + Vector3.right * (mechanism ? 40f : 5f);
                using var focus = mechanism ? camera.BeginMechanismFocus(target) : null;
                if (!mechanism)
                {
                    var point = target.ToGameBoxPosition();
                    Pal3.Instance.Execute(new CameraFocusOnPositionCommand(point.X, point.Y, point.Z));
                }

                camera.LateUpdate(step);
                Vector3 actual = camera.CaptureCheckpointFocus().ToUnityPosition();
                Assert.That(actual.x, Is.InRange(start.x + .01f, start.x + 1f));
                Assert.That(actual.z, Is.EqualTo(start.z).Within(.01f));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeMechanismReturnYieldsToPlayerTeleport()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m19", "1");
#elif PAL3A
            var scene = ObjectMovementLoad("m17", "2");
#endif
            var camera = Get<CameraManager>();
            var player = scene.GetActorGameEntity(0);
            var map = scene.GetTilemap();
            var layer = map.GetLayer(0);
            const float step = 1f / 60f;
            foreach (var (nearby, afterHandoff) in new[] { (true, false), (false, false), (true, true), (false, true) })
            {
                Vector3 start = player.Transform.Position;
                Vector2Int tile = Enumerable.Range(0, layer.Tiles.Length)
                    .Where(i => layer.Tiles[i].DistanceToNearestObstacle > 1)
                    .Select(i => new Vector2Int(i % layer.Width, i / layer.Width))
                    .First(t =>
                    {
                        float distance = Vector3.Distance(start, map.GetWorldPosition(t, 0));
                        // Stay on the intended side of the 7 m snap threshold even
                        // when the camera still trails the player by up to 3.5 m.
                        return nearby ? distance > .1f && distance < 3.5f : distance > 12f;
                    });
                camera.SynchronizeAfterGameplayResume();
                Vector3 target = start + Vector3.right * 40f;
#if PAL3
                using var focus = camera.BeginMechanismFocus(target);
#elif PAL3A
                var point = target.ToGameBoxPosition();
                camera.Execute(new CameraMoveToLookAtPointCommand(point.X, point.Y, point.Z, 0));
#endif
                for (int i = 0; i < 90; i++)
                    camera.LateUpdate(step);
#if PAL3
                focus.Complete();
#elif PAL3A
                camera.Execute(new CameraMoveToDefaultLookAtPointCommand(1));
#endif
                camera.LateUpdate(step);
                Assert.That(camera.IsNativeSpringActive, Is.True);

                // Switching twice in a single tick deactivates the original leader
                // but does not place them on a new tile.
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                camera.LateUpdate(step);
                Assert.That(camera.IsNativeSpringActive, Is.True, "Leader changes must preserve the pan.");

                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
                camera.LateUpdate(step);
                Assert.That(camera.IsNativeSpringActive, Is.True);
                Pal3.Instance.Execute(new ActorSetWorldPositionCommand(1, 100000f, 100000f));
                camera.LateUpdate(step);
                Assert.That(camera.IsNativeSpringActive, Is.True, "Rejected placement must preserve the pan.");

                if (afterHandoff)
                {
                    for (int i = 0; i < 120 && camera.IsNativeSpringActive; i++)
                        camera.LateUpdate(step);
                    Assert.That(camera.IsNativeSpringActive, Is.False);
                    Assert.That(Vector3.Distance(camera.CaptureCheckpointFocus().ToUnityPosition(), start), Is.InRange(1f, 3.5f));
                }

                // SetCtrl and SetPosition can run in the same script tick.
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                Vector3 destination = map.GetWorldPosition(tile, 0);
                if (nearby)
                    Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
                else
                    Pal3.Instance.Execute(new ActorSetWorldPositionCommand(0, destination.x, destination.z));
                Assert.That(Vector3.Distance(player.Transform.Position, destination), Is.LessThan(.01f));
                // A stale follow velocity only moves the camera on the frame after the snap.
                for (int frame = 0; frame < 6; frame++)
                {
                    camera.LateUpdate(step);
                    Assert.That(camera.IsNativeSpringActive, Is.False);
                    Assert.That(Vector3.Distance(camera.CaptureCheckpointFocus().ToUnityPosition(), destination),
                        Is.LessThan(.01f), $"Camera drift after teleport on frame {frame}.");
                }
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeMechanismReturnSurvivesLateControlRelease()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m19", "1");
            var camera = Get<CameraManager>();
            var states = Get<GameStateManager>();
            Vector3 start = scene.GetActorGameEntity(0).Transform.Position;
            camera.SynchronizeAfterGameplayResume();
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            using var focus = camera.BeginMechanismFocus(start + Vector3.right * 3f);
            const float step = 1f / 60f;
            for (int i = 0; i < 90; i++)
                camera.LateUpdate(step);
            focus.Complete();
            camera.LateUpdate(step);
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            camera.LateUpdate(step);
            Assert.That(Vector3.Distance(camera.CaptureCheckpointFocus().ToUnityPosition(), start), Is.InRange(1f, 3f));
            Assert.That(camera.IsNativeSpringActive, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionRotatingBridgesPassFocusDirectlyToNextSpan()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m19", "3");
            var camera = Get<CameraManager>();
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(5));
            for (int id = 2; id <= 4; id++)
            {
                var bridge = scene.GetSceneObject(id);
                var pivot = bridge.GetGameEntity().Transform.Position;
                float initial = bridge.ObjectInfo.GameBoxYRotation;
                yield return Wait(() => Field(camera, "_fixedLookAtPoint") is Vector3 point && point == pivot, "focus bridge " + id);
                yield return Wait(() => bridge.ObjectInfo.GameBoxYRotation != initial, "rotate bridge " + id);
                Assert.That(bridge.ObjectInfo.GameBoxYRotation, Is.EqualTo(initial + 90f));
                yield return new WaitForSeconds(.25f);
                var expected = scene.GetSceneObject(Mathf.Min(id + 1, 4)).GetGameEntity().Transform.Position;
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(expected));
            }
            Vector3 lastSpan = scene.GetSceneObject(4).GetGameEntity().Transform.Position;
            yield return Wait(() => Field(camera, "_fixedLookAtPoint") == null, "final bridge released camera");
            yield return CheckMechanismReturnPan(scene, lastSpan);
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeScriptCameraTakesOverTheVisibleMechanismFocus()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m17", "2");
            var camera = Get<CameraManager>();
            camera.SynchronizeAfterGameplayResume();
            const float step = 1f / 60f;
            Vector3 start = scene.GetActorGameEntity(0).Transform.Position;
            Vector3 focus = start + Vector3.right * 40f;
            using var mechanism = camera.BeginMechanismFocus(focus);
            for (int i = 0; i < 90; i++)
                camera.LateUpdate(step);

            var first = (focus + Vector3.forward * 10f).ToGameBoxPosition();
            camera.Execute(new CameraMoveToLookAtPointCommand(first.X, first.Y, first.Z, 0));
            var point = (focus + Vector3.forward * 20f).ToGameBoxPosition();
            camera.Execute(new CameraMoveToLookAtPointCommand(point.X, point.Y, point.Z, 0));
            mechanism.Dispose();
            camera.LateUpdate(step);
            Vector3 visible = camera.CaptureCheckpointFocus().ToUnityPosition();
            Assert.That(Vector3.Distance(visible, focus), Is.InRange(.1f, 3f));

            // Freeze before reaching the new target. With the camera position
            // locked, the visible focus cannot be inferred from the offset.
            camera.Execute(new CameraLockLegacyPositionCommand(1f, 2f, 3f));
            camera.LateUpdate(step);
            visible = camera.CaptureCheckpointFocus().ToUnityPosition();
            var states = Get<GameStateManager>();
            if (states.GetCurrentState() != GameState.Cutscene)
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            camera.Execute(new CameraFollowPlayerCommand(0));
            camera.Execute(new CameraMoveToDefaultLookAtPointCommand(1));
            if (states.GetCurrentState() != GameState.Gameplay)
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            camera.LateUpdate(step);
            float travel = Vector3.Distance(visible, camera.CaptureCheckpointFocus().ToUnityPosition());
            Assert.That(travel, Is.InRange(.1f, 5f));
            camera.Execute(new CameraUnlockLegacyPositionCommand());
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeScriptCameraReturnsFromTheLastScriptedPose()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m17", "2");
            var camera = Get<CameraManager>();
            var states = Get<GameStateManager>();
            camera.SynchronizeAfterGameplayResume();
            Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
            camera.Execute(new CameraSetTransformCommand(-45f, -25f, 664f, 2759f, 434f, 4799f));
            Vector3 shot = camera.CaptureCheckpointFocus().ToUnityPosition();
            float distance = Vector3.Distance(shot, scene.GetActorGameEntity(0).Transform.Position);
            Assert.That(distance, Is.GreaterThan(10f));
            camera.Execute(new CameraMoveToDefaultLookAtPointCommand(1));
            if (states.GetCurrentState() != GameState.Gameplay)
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            camera.LateUpdate(1f / 60f);
            float travel = Vector3.Distance(camera.CaptureCheckpointFocus().ToUnityPosition(), shot);
            Assert.That(travel, Is.InRange(.01f, distance * .2f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeShushanPedalPansToGateAndBackAcrossGameplayResume()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m10", "1");
            var camera = Get<CameraManager>();
            var player = scene.GetActorGameEntity(0);
            var gate = scene.GetSceneObject(1);
            Vector3 destination = gate.GetGameEntity().Transform.Position;
            var pedal = scene.GetSceneObject(8).GetGameEntity().GetComponent<StandingPlatformController>();
            Physics.SyncTransforms();
            Vector3 start = pedal.GetCollider().bounds.center;
            start.y = pedal.GetPlatformHeight();
            player.Transform.Position = start;
            Physics.SyncTransforms();

            Vector3 Focus() => camera.CaptureCheckpointFocus().ToUnityPosition();
            bool BetweenEndpoints() => Vector3.Distance(Focus(), destination) > 5f &&
                Vector3.Distance(Focus(), player.Transform.Position) > 5f;

            // M10/1301 issues 188, hides gate 1 after 0.9 s, then ends on 189.
            yield return Wait(() => Field(camera, "_fixedLookAtPoint") != null, "pedal 8 started the gate pan");
            bool pannedOut = false;
            yield return Wait(() =>
            {
                pannedOut |= BetweenEndpoints();
                return !gate.IsActivated;
            }, "gate 1 opened");
            Assert.That(pannedOut, Is.True, "The camera must travel to the distant gate.");
            Assert.That(Vector3.Distance(Focus(), destination), Is.LessThan(4f));
            yield return Wait(() => Field(camera, "_fixedLookAtPoint") == null, "script returned to player");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "gameplay resumed");
            Assert.That(Get<GamePlay.PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
            yield return CheckMechanismReturnPan(scene, destination);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeScriptCameraRetargetsAndReleasesWhileLeaderRunsAway()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m17", "2");
            var camera = Get<CameraManager>();
            var player = scene.GetActorGameEntity(0);
            player.Transform.Position = scene.GetSceneObject(4).GetGameEntity().Transform.Position;
            camera.SynchronizeAfterGameplayResume();
            Vector3 Focus() => camera.CaptureCheckpointFocus().ToUnityPosition();

            // M17/1301 changes the fixed point without returning to the player.
            const float step = 1f / 60f;
            camera.Execute(new CameraMoveToLookAtPointCommand(-570.51f, 0f, 636.82f, 0));
            for (int i = 0; i < 12; i++)
                camera.LateUpdate(step);
            Vector3 previous = Focus();
            camera.Execute(new CameraMoveToLookAtPointCommand(-190.51f, 0f, 840.82f, 0));
            Vector3 next = (Vector3)Field(camera, "_fixedLookAtPoint");
            camera.LateUpdate(step);
            Assert.That(Vector3.Distance(Focus(), previous), Is.InRange(.01f, Vector3.Distance(previous, next) * .5f));
            for (int i = 1; i < 90; i++)
                camera.LateUpdate(step);
            Assert.That(Vector3.Distance(Focus(), next), Is.LessThan(.1f));

            camera.Execute(new CameraMoveToDefaultLookAtPointCommand(1));
            Vector3 origin = player.Transform.Position;
            Vector3 velocity = (origin - next).normalized * scene.GetActor(0).GetMovementSpeed(MovementMode.Run);
            for (int i = 0; i < 120; i++)
            {
                player.Transform.Position += velocity * step;
                camera.LateUpdate(step);
            }

            // Ordinary follow still lags a runner, but must instantly track
            // a subsequent teleport instead of continuing the return pan.
            Assert.That(Vector3.Distance(Focus(), player.Transform.Position), Is.LessThan(3f));
            player.Transform.Position = origin;
            camera.LateUpdate(step);
            Assert.That(Vector3.Distance(Focus(), origin), Is.LessThan(.01f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeRegressionLinkedCameraUsesNativeRoomAndTargetPairs()
        {
            yield return BootAndEnter();
            foreach (var (city, room, sourceId, expected) in new[]
            {
                ("m05", "1", 20, false), ("m05", "4", 1, true), ("m06", "2", 35, false),
                ("m09", "2", 14, false), ("m10", "2", 9, true), ("m11", "4", 9, false),
                ("m11", "5", 7, true), ("m14", "3", 6, true), ("m17", "2", 4, false),
            })
            {
                var scene = ObjectMovementLoad(city, room);
                var source = scene.GetSceneObject(sourceId);
                var target = scene.GetSceneObject(source.ObjectInfo.LinkedObjectId);
                Assert.That(ElementMechanismRules.ShowsLinkedObject(source, target), Is.EqualTo(expected), $"{city}/{room} #{sourceId}");
            }
        }
#endif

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

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombTapStopsAtInterveningBox()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var obstacle = scene.GetSceneObject(29).GetGameEntity();
            var start = obstacle.Transform.Position;
            var target = scene.GetSceneObject(16).GetGameEntity().Transform.Position;
            player.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(120, 164), 0);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
            {
                [0] = (target, false),
            }, false);
            float limit = Time.realtimeSinceStartup + 4f;
            while (movement.IsMovementInProgress() && Time.realtimeSinceStartup < limit)
                yield return null;
            Assert.That(movement.IsMovementInProgress(), Is.False, $"Blocked by 29 at {player.Transform.Position} moving toward {target} with collision={movement.IsDuringCollision()}");
            Assert.That(obstacle.Transform.Position, Is.EqualTo(start));
            Assert.That(Vector3.Distance(player.Transform.Position, start), Is.LessThan(2.6f));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            var away = player.Transform.Position + Vector3.back;
            Assert.That(movement.MoveTowards(away, MovementMode.Walk, false, .125f, 1f), Is.Not.EqualTo(MovementResult.Blocked));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackShortTapStepsStopAtOffsetBoxContact()
        {
            yield return BootAndEnter();
            foreach (var leader in new[] { PlayerActorId.XueJian, PlayerActorId.ChangQing })
            {
                Get<GameSystems.Team.TeamManager>().AddActor(leader);
                var scene = LoadMazeWithoutCombatNpcs("m24", "3");
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)leader));
                var player = scene.GetActorGameEntity((int)leader);
                var movement = player.GetComponent<ActorMovementController>();
                var box = scene.GetSceneObject(29).GetGameEntity();
                var start = box.Transform.Position;
                player.Transform.Rotation = Quaternion.identity;
                player.Transform.Position = start + Vector3.back * 1.85f;
                movement.SetupPath(new[] { start }, MovementMode.Walk, Engine.Navigation.EndOfPathActionType.Idle, false);
                var capsule = player.GetComponent<ActorActionController>().GetCollider();
                var obstacle = box.GetComponent<BoxCollider>();
                var center = capsule.transform.TransformVector(capsule.center);
                // The walking capsule reaches the box before the next short step
                // can bring a probe based on the character origin to its face.
                float distance = obstacle.size.z * .5f + capsule.radius + center.z + .005f;
                player.Transform.Position = start + Vector3.back * distance;
                Physics.SyncTransforms();
                Call(movement, "OnCollisionEnterGameEntity", box);
                var contact = player.Transform.Position;
                Call(movement, "OnUpdateGameEntity", 1f / 240f);
                Assert.That(movement.IsMovementInProgress(), Is.False, leader.ToString());
                Assert.That(player.Transform.Position, Is.EqualTo(contact));
                Assert.That(box.Transform.Position, Is.EqualTo(start));

                // Even with the capsule pressed against the face, a nearly
                // parallel tap must still let the player slide out.
                player.Transform.Position = contact + Vector3.forward * .006f;
                var along = player.Transform.Position + Vector3.right + Vector3.forward * .05f;
                movement.SetupPath(new[] { along }, MovementMode.Walk, Engine.Navigation.EndOfPathActionType.Idle, false);
                Physics.SyncTransforms();
                Call(movement, "OnUpdateGameEntity", 1f / 240f);
                Assert.That(player.Transform.Position.x, Is.GreaterThan(contact.x));
                Assert.That(movement.IsMovementInProgress(), Is.True);

                movement.SetupPath(new[] { contact + Vector3.back }, MovementMode.Walk, Engine.Navigation.EndOfPathActionType.Idle, false);
                Call(movement, "OnUpdateGameEntity", 1f / 240f);
                Assert.That(player.Transform.Position.z, Is.LessThan(contact.z));
                Call(movement, "OnCollisionExitGameEntity", box);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackBoxContactEndsATapEvenWhenAnotherColliderArrivesFirst()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var box = scene.GetSceneObject(29).GetGameEntity();
            var start = box.Transform.Position;
            float radius = player.GetComponent<ActorActionController>().GetCollider().radius;
            player.Transform.Position = start + Vector3.back * (1.25f + radius);
            var blocker = Engine.Core.Implementation.GameEntityFactory.Create("QA adjacent obstacle",
                Get<SceneManager>().GetSceneRootGameEntity(), worldPositionStays: false);
            try
            {
                // Two contacts at the seam can be delivered in either order.
                var wall = blocker.AddComponent<BoxCollider>();
                wall.size = new Vector3(.5f, 3f, .5f);
                blocker.Transform.Position = start + Vector3.up + Vector3.back;
                Physics.SyncTransforms();
                movement.SetupPath(new[] { start }, MovementMode.Walk, Engine.Navigation.EndOfPathActionType.Idle, false);
                Call(movement, "OnCollisionEnterGameEntity", blocker);
                var origin = player.Transform.Position;
                Call(movement, "OnUpdateGameEntity", .05f);
                Assert.That(player.Transform.Position, Is.EqualTo(origin));
                Assert.That(movement.IsMovementInProgress(), Is.True, "Ordinary contact can clear on the next frame.");

                Call(movement, "OnCollisionEnterGameEntity", box);
                Call(movement, "OnUpdateGameEntity", .05f);
                Assert.That(movement.IsMovementInProgress(), Is.False, "The box also blocks this step.");
                Assert.That(box.Transform.Position, Is.EqualTo(start));
                Assert.That(movement.MoveTowards(origin + Vector3.back, MovementMode.Walk, false, .125f, 1f),
                    Is.Not.EqualTo(MovementResult.Blocked));
            }
            finally
            {
                Call(movement, "OnCollisionExitGameEntity", blocker);
                Call(movement, "OnCollisionExitGameEntity", box);
                blocker.Destroy();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSummitPatrolRestoresAnAirborneCheckpointOnTheGround()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeMechanismScene("m11", "2");
            var actor = scene.GetActorGameEntity(29);
            var movement = actor.GetComponent<ActorMovementController>();
            var points = ((Engine.Navigation.Path)Field(movement, "_currentPath")).GetAllWayPoints();
            Vector3 position = Vector3.Lerp(points[0], points[1], .5f);
            Assert.That(scene.GetTilemap().TryGetTile(position, 0, out var floor) && floor.IsWalkable(), Is.True);
            position.y = floor.GameBoxYPosition.ToUnityYPosition() + .5f;
            Assert.That(movement.RestoreMonsterPosition(position), Is.EqualTo(position));
            position.y = floor.GameBoxYPosition.ToUnityYPosition() + 25.6f;
            actor.Transform.Position = position;
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            Assert.That(ObjectMovementRead99().Actors[29].Y, Is.EqualTo(position.y).Within(.01f));

            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            Vector3 restored = scene.GetActorGameEntity(29).Transform.Position;
            Assert.That(scene.GetTilemap().TryGetTile(restored, 0, out var ground) && ground.IsWalkable(), Is.True);
            Assert.That(restored.y, Is.EqualTo(ground.GameBoxYPosition.ToUnityYPosition()).Within(.01f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackLegacyPatrolRestoresLowAndHighWaypoints()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            foreach (var (city, room, id) in new[] { ("m11", "2", 22), ("m08", "1a", 11) })
            {
                var scene = SceneStorageLoad(city, room);
                var info = scene.GetActor(id).Info;
                Assert.That(info.InitBehaviour, Is.EqualTo(ActorBehaviourType.PathFollow));
                Vector3 old = info.Path.GameBoxWaypoints[1].ToUnityPosition();
                Assert.That(scene.GetTilemap().TryGetTile(old, 0, out var floor) && floor.IsWalkable(), Is.True);
                Assert.That(Mathf.Abs(old.y - floor.GameBoxYPosition.ToUnityYPosition()), Is.GreaterThan(scene.MaxWalkingStep));
                scene.GetActorGameEntity(id).Transform.Position = old;
                Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                Assert.That(ObjectMovementRead99().Actors[id].Y, Is.EqualTo(old.y).Within(.01f));

                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                Vector3 restored = scene.GetActorGameEntity(id).Transform.Position;
                Assert.That(scene.GetTilemap().TryGetTile(restored, 0, out var ground) && ground.IsWalkable(), Is.True);
                Assert.That(restored.y, Is.EqualTo(ground.GameBoxYPosition.ToUnityYPosition()).Within(.01f), city);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackTowerPatrolTurnsOnTheWalkableSideAfterReload()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = SceneStorageLoad("m17", "5");
            var actor = scene.GetActorGameEntity(11);
            var old = scene.GetActor(11).Info.Path.GameBoxWaypoints[1].ToUnityPosition();
            Assert.That(scene.GetTilemap().TryGetTile(old, 0, out var edge) && !edge.IsWalkable(), Is.True);
            var bank = new Vector2Int(112, 11);
            // On the way to the low endpoint, older builds could already
            // be inside the wall while retaining the height of the walkway.
            foreach (float height in new[] { old.y, scene.GetTilemap().GetWorldPosition(bank, 0).y })
            {
                actor.Transform.Position = new Vector3(old.x, height, old.z);
                Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                Assert.That(ObjectMovementRead99().Actors[11].Y, Is.EqualTo(height).Within(.01f));

                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                actor = scene.GetActorGameEntity(11);
                var restored = scene.GetTilemap();
                // The patrol may already have advanced along the walkway by the first frame.
                Assert.That(restored.GetTilePosition(actor.Transform.Position, 0).y, Is.EqualTo(bank.y), $"Saved height {height}");
                Assert.That(restored.TryGetTile(actor.Transform.Position, 0, out var floor) && floor.IsWalkable(), Is.True);
                Assert.That(actor.Transform.Position.y, Is.EqualTo(floor.GameBoxYPosition.ToUnityYPosition()).Within(.01f));
            }

            var movement = actor.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            var path = (Engine.Navigation.Path)Field(movement, "_currentPath");
            var points = path.GetAllWayPoints();
            var end = points[1];
            Assert.That(map.GetTilePosition(end, 0), Is.EqualTo(bank));
            Assert.That(end.y, Is.EqualTo(points[0].y).Within(.01f));
            actor.Transform.Position = end;
            movement.SetupPath(new[] { end, points[0] }, MovementMode.Walk, Engine.Navigation.EndOfPathActionType.WaitAndReverse, true);
            Call(movement, "OnUpdateGameEntity", .1f);
            Assert.That(actor.Transform.Position.x, Is.LessThan(end.x));
            Assert.That(actor.Transform.Position.y, Is.EqualTo(end.y).Within(.01f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombRestoresMonsterOutsideFixedPanel()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = SceneStorageLoad("m24", "1");
            var map = scene.GetTilemap();
            var tile = new Vector2Int(29, 162);
            Assert.That(map.IsMonsterBarrier(tile, 0), Is.True);
            scene.GetActorGameEntity(15).Transform.Position = map.GetWorldPosition(tile, 0);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);

            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            var actor = scene.GetActorGameEntity(15);
            var movement = actor.GetComponent<ActorMovementController>();
            Assert.That(scene.GetTilemap().IsMonsterTileWalkable(movement.GetTilePosition(), 0), Is.True);
            var start = actor.Transform.Position;
            Call(movement, "OnUpdateGameEntity", .1f);
            Assert.That(Vector3.Distance(start, actor.Transform.Position), Is.GreaterThan(.01f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombLegacyBoxesCanLeaveOtherLedges()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            // The same box retains its last position across loads. Measure both
            // legacy offsets from the original lane, before saving either layout.
            var starts = new[] { 13, 29 }.ToDictionary(id => id, id => scene.GetSceneObject(id).GetGameEntity().Transform.Position);
            var isolatedSquare = Vector3.right * 19 + Vector3.forward;
            foreach (var (id, offset, turns) in new[]
            {
                (13, isolatedSquare, new[] { Vector3.left, Vector3.left, Vector3.left }),
                (13, Vector3.right * 16 + Vector3.back * 4, new[] { Vector3.right, Vector3.forward, Vector3.right }),
                // Box 13 at its original position obstructs the last step of box 29's return.
                (29, Vector3.left * 5, new[] { Vector3.back, Vector3.back }),
            })
            {
                var box = scene.GetSceneObject(id);
                var size = box.GetPolyModelRenderer().GetMeshBounds().size;
                float step = (size.x + size.z) * .5f;
                var position = starts[id] + offset * step;
                box.GetGameEntity().Transform.Position = position;
                box.SaveCurrentPosition(updateAnchor: true);
                Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);

                yield return ObjectMovementRestore99();
                scene = Get<SceneManager>().GetCurrentScene();
                box = scene.GetSceneObject(id);
                var player = scene.GetActorGameEntity(0);
                Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, position), Is.LessThan(.01f));
                if (offset == isolatedSquare)
                {
                    Physics.SyncTransforms();
                    Assert.That((bool)Call(box, "CanPushTo", Vector3.back, step), Is.False,
                        "The nearest supported square has no exit.");
                }
                foreach (var direction in turns)
                {
                    player.Transform.Position = position - direction * (step * .8f);
                    Physics.SyncTransforms();
                    Assert.That((bool)Call(box, "CanPushTo", -direction, step), Is.False, $"Away from safety, box {id} at {position}");
                    Assert.That((bool)Call(box, "CanPushTo", direction, step), Is.True, $"Toward safety, box {id} at {position}");
                    Call(box, "OnPlayerActorEntered", null, player);
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "leave ledge");
                    position += direction * step;
                    Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, position), Is.LessThan(.01f));
                }

                Assert.That((bool)Call(box, "CanPushTo", -turns[^1], step), Is.False, $"Back onto ledge, box {id}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombLegacyBoxCanBypassABlockedExit()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            // Box 29 either blocks the short exit immediately or leaves only
            // two connected squares where box 13 would be trapped.
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var starts = new[] { 13, 29 }.ToDictionary(id => id, id => scene.GetSceneObject(id).GetGameEntity().Transform.Position);
            var size = scene.GetSceneObject(13).GetPolyModelRenderer().GetMeshBounds().size;
            float step = (size.x + size.z) * .5f;
            Vector3 Place(int id, Vector3 offset)
            {
                var box = scene.GetSceneObject(id);
                var transform = box.GetGameEntity().Transform;
                transform.Position = starts[id] + offset * step;
                box.SaveCurrentPosition(updateAnchor: true);
                return transform.Position;
            }

            foreach (var (offset, startX) in new[]
            {
                (Vector3.right * 14 + Vector3.back * 6, 17),
                (Vector3.right * 13 + Vector3.back * 4, 17),
                // A save may already be on the two-square landing.
                (Vector3.right * 13 + Vector3.back * 4, 18),
            })
            {
                var position = Place(13, Vector3.right * startX + Vector3.back * 3);
                var obstacle = Place(29, offset);
                for (int x = startX; x > 15; x--)
                {
                    Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                    yield return ObjectMovementRestore99();
                    scene = Get<SceneManager>().GetCurrentScene();
                    var box = scene.GetSceneObject(13);
                    var player = scene.GetActorGameEntity(0);
                    Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, position), Is.LessThan(.01f));
                    player.Transform.Position = position + Vector3.right * (step * .8f);
                    Physics.SyncTransforms();
                    Assert.That((bool)Call(box, "CanPushTo", Vector3.right, step), Is.False);
                    Assert.That((bool)Call(box, "CanPushTo", Vector3.left, step), Is.True,
                        $"A longer way off the ledge must remain available at {position}.");
                    Call(box, "OnPlayerActorEntered", null, player);
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "bypass blocked exit");
                    position += Vector3.left * step;
                    Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, position), Is.LessThan(.01f));
                    Assert.That(Vector3.Distance(scene.GetSceneObject(29).GetGameEntity().Transform.Position, obstacle), Is.LessThan(.01f));
                }
                Assert.That((bool)Call(scene.GetSceneObject(13), "CanPushTo", Vector3.right, step), Is.False);
            }

            // The landing with two squares is still useful when it is the only
            // option. The other box can then be moved to reopen the lane.
            Place(13, Vector3.right + Vector3.forward);
            Place(29, Vector3.left * 5 + Vector3.back * 2);
            Physics.SyncTransforms();
            Assert.That((bool)Call(scene.GetSceneObject(29), "CanPushTo", Vector3.back, step), Is.False,
                "Do not leave solid ground if reaching the next landing would require changing sides.");

            Place(29, Vector3.left * 5);
            Physics.SyncTransforms();
            Assert.That((bool)Call(scene.GetSceneObject(29), "CanPushTo", Vector3.back, step), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombLegacyBoxCanStillSlideAlongAnIsolatedEdge()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var box = scene.GetSceneObject(15);
            var size = box.GetPolyModelRenderer().GetMeshBounds().size;
            float step = (size.x + size.z) * .5f;
            var position = box.GetGameEntity().Transform.Position + (Vector3.back * 7 + Vector3.left * 4) * step;
            box.GetGameEntity().Transform.Position = position;
            box.SaveCurrentPosition(updateAnchor: true);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);

            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            box = scene.GetSceneObject(15);
            var player = scene.GetActorGameEntity(0);
            foreach (var direction in new[] { Vector3.back, Vector3.forward })
            {
                player.Transform.Position = position - direction * (step * .8f);
                Physics.SyncTransforms();
                if (direction == Vector3.back)
                    Assert.That((bool)Call(box, "CanPushTo", Vector3.forward, step), Is.False,
                        "A move into a dead end must not be allowed.");
                Assert.That((bool)Call(box, "CanPushTo", direction, step), Is.True, $"Along edge at {position}");
                Call(box, "OnPlayerActorEntered", null, player);
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "slide along edge");
                position += direction * step;
                Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, position), Is.LessThan(.01f));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombLegacyBoxCanReturnFromTheLedge()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var box = scene.GetSceneObject(13);
            var size = box.GetPolyModelRenderer().GetMeshBounds().size;
            float step = (size.x + size.z) * .5f;
            var home = box.GetGameEntity().Transform.Position;
            box.GetGameEntity().Transform.Position = home + Vector3.back * (7 * step);
            box.SaveCurrentPosition(updateAnchor: true);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);

            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            box = scene.GetSceneObject(13);
            var player = scene.GetActorGameEntity(0);
            for (int remaining = 7; remaining > 0; remaining--)
            {
                if (remaining == 2)
                {
                    // Progress back from a legacy position must survive another save.
                    Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
                    yield return ObjectMovementRestore99();
                    scene = Get<SceneManager>().GetCurrentScene();
                    box = scene.GetSceneObject(13);
                    player = scene.GetActorGameEntity(0);
                }

                var current = box.GetGameEntity().Transform.Position;
                Assert.That(Vector3.Distance(current, home + Vector3.back * (remaining * step)), Is.LessThan(.01f));
                player.Transform.Position = current + Vector3.back * (step * .8f);
                Physics.SyncTransforms();
                Assert.That((bool)Call(box, "CanPushTo", Vector3.back, step), Is.False);
                Assert.That((bool)Call(box, "CanPushTo", Vector3.forward, step), Is.True, $"Steps left {remaining}");
                Call(box, "OnPlayerActorEntered", null, player);
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "return from ledge");
            }

            Assert.That(Vector3.Distance(box.GetGameEntity().Transform.Position, home), Is.LessThan(.01f));
            Assert.That((bool)Call(box, "CanPushTo", Vector3.back, step), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSummitPatrolStartsOnTheGround()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m11", "2");
            var map = scene.GetTilemap();
            foreach (int id in new[] { 18, 19, 29 })
            {
                var actor = scene.GetActorGameEntity(id);
                var movement = actor.GetComponent<ActorMovementController>();
                var path = (Engine.Navigation.Path)Field(movement, "_currentPath");
                var points = path.GetAllWayPoints();
                Assert.That(points.Length, Is.GreaterThan(1), $"Patrol {id}");
                foreach (var point in points)
                {
                    Assert.That(map.TryGetTile(point, 0, out var floor) && floor.IsWalkable(), Is.True);
                    Assert.That(point.y, Is.EqualTo(floor.GameBoxYPosition.ToUnityYPosition()).Within(.01f));
                }

                Vector3 start = actor.Transform.Position;
                Call(movement, "OnUpdateGameEntity", .1f);
                Assert.That(Vector3.ProjectOnPlane(actor.Transform.Position - start, Vector3.up).magnitude,
                    Is.GreaterThan(.01f), $"Move along the path instead of rising in place, actor {id}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombMonstersRespectClosedGatesAndFixedPanels()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m24", "1");
            var map = scene.GetTilemap();
            Vector3 Cell(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);
            bool Crosses(int y) => map.HasDirectMonsterRoute(0, Cell(16, y), Cell(43, y), barriersOnly: true);

            Assert.That(Crosses(95), Is.False);
            Assert.That(Crosses(162), Is.False);
            Assert.That(Crosses(229), Is.False);
            Assert.That(map.HasDirectMonsterRoute(0, Cell(64, 95), Cell(92, 95), barriersOnly: true), Is.False);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "open one gate");
            Assert.That(Crosses(95), Is.True);
            Assert.That(Crosses(162), Is.False);
            Assert.That(Crosses(229), Is.False);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            map = scene.GetTilemap();
            Assert.That(Crosses(95), Is.True);
            Assert.That(Crosses(162), Is.False);
            scene.DeactivateSceneObject(15);
            Assert.That(Crosses(162), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackSwordTombBoxRefusesTheLedgeAndEndsBlockedTap()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m24", "3");
            var box = scene.GetSceneObject(13);
            var entity = box.GetGameEntity();
            var size = box.GetPolyModelRenderer().GetMeshBounds().size;
            float step = (size.x + size.z) * .5f;
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = entity.Transform.Position;

            // A sideways push would leave a corner over empty space,
            // although the centre still has a valid NAV tile.
            Assert.That(scene.GetTilemap().TryGetTile(start + Vector3.back * step, 0, out var tile) &&
                tile.IsWalkable(), Is.True);
            Assert.That((bool)Call(box, "CanPushTo", Vector3.back, step), Is.False);

            for (int i = 0; i < 2; i++)
            {
                player.Transform.Position = entity.Transform.Position + Vector3.right * (step * .8f);
                Physics.SyncTransforms();
                Call(box, "OnPlayerActorEntered", null, player);
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "push to edge");
                Assert.That(Vector3.Distance(entity.Transform.Position, start + Vector3.left * (step * (i + 1))),
                    Is.LessThan(.01f));
            }

            var edge = entity.Transform.Position;
            player.Transform.Position = edge + Vector3.right * (step * .8f);
            Physics.SyncTransforms();
            Call(box, "OnPlayerActorEntered", null, player);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
            {
                [0] = (edge, false),
            }, false);
            yield return Wait(() => !movement.IsMovementInProgress(), "refused push must end the tap");
            Assert.That(entity.Transform.Position, Is.EqualTo(edge));
            var away = player.Transform.Position + Vector3.right;
            Assert.That(movement.MoveTowards(away, MovementMode.Walk, false, .125f, 1f), Is.Not.EqualTo(MovementResult.Blocked));
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeFeedbackShushanCarrierLandsOnWalkableGroundAndReleasesOldPositions()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m10", "2");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var carrier = scene.GetSceneObject(19);
            player.Transform.Position = carrier.GetGameEntity().Transform.Position;
            Physics.SyncTransforms();
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Cutscene, "board Shushan carrier");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "leave Shushan carrier");
            Assert.That((movement.GetTilePosition() - new Vector2Int(137, 65)).sqrMagnitude, Is.LessThanOrEqualTo(1));
            Assert.That(map.TryGetTile(player.Transform.Position, 0, out var floor) && floor.DistanceToNearestObstacle >= 2,
                Is.True);
            var old = map.GetWorldPosition(new Vector2Int(139, 62), 0);
            player.Transform.Position = old;
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            map = scene.GetTilemap();
            player = scene.GetActorGameEntity(0);
            movement = player.GetComponent<ActorMovementController>();
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(139, 62)));
            Assert.That(movement.RecoverStuckPlayer(scene), Is.EqualTo("已移至最近的可通行位置。"));
            Assert.That(map.TryGetTile(player.Transform.Position, 0, out var bank) && bank.IsWalkable(), Is.True);
            movement.MoveToTapPoint(new System.Collections.Generic.Dictionary<int, (Vector3, bool)>
            {
                [0] = (map.GetWorldPosition(new Vector2Int(137, 65), 0), false),
            }, false);
            yield return Wait(() => !movement.IsMovementInProgress(), "walk away from old carrier landing");
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(137, 65)));
            player.Transform.Position = old + Vector3.up;
            movement.RecoverPlayerAtNavEdge();
            Assert.That(player.Transform.Position, Is.EqualTo(old + Vector3.up));
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MazeRegressionSwitchBasesLeaveAnExitAlongTheWall()
        {
            yield return BootAndEnter();
#if PAL3
            CheckExit("m17", "2", 1, 32, 59, 40, 59);
            CheckExit("m17", "2", 2, 49, 3, 49, 11);
            CheckExit("m17", "6", 3, 212, 219, 212, 224);
            CheckExit("m17", "7", 12, 308, 209, 313, 209);
#elif PAL3A
            CheckExit("m02", "1", 35, 19, 169, 24, 169);
            CheckExit("m06", "1", 10, 71, 331, 71, 336);
            CheckExit("m06", "1", 11, 78, 26, 81, 26);
            CheckExit("m10", "2", 9, 253, 168, 253, 174);
            CheckExit("m11", "9", 6, 35, 26, 44, 26);
            CheckExit("m14", "3", 6, 228, 158, 232, 158);
            CheckExit("m14", "3", 8, 353, 15, 353, 23);
            CheckExit("m15", "1", 18, 285, 11, 285, 15);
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
        public IEnumerator MazeTowerCarrierDismountsBeyondTheDeckOnWalkableGround()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m17", "6");
            var player = scene.GetActorGameEntity(0);
            var carrier = scene.GetSceneObject(7);
            player.Transform.Position = carrier.GetGameEntity().Transform.Position;
            Physics.SyncTransforms();
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Cutscene, "board tower carrier");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "leave tower carrier");
            var movement = player.GetComponent<ActorMovementController>();
            Assert.That(scene.GetTilemap().TryGetTile(player.Transform.Position, movement.GetCurrentLayerIndex(), out var tile) &&
                tile.IsWalkable(), Is.True, movement.GetTilePosition().ToString());
            Assert.That((movement.GetTilePosition() - new Vector2Int(150, 134)).sqrMagnitude, Is.LessThanOrEqualTo(2));
        }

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

            yield return WalkTo(17, 141);
            yield return WalkTo(17, 139);
            yield return WalkTo(29, 139);
            yield return WalkTo(29, 146);

            // Reload at the closed end of the spur and leave on the opposite side.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 17, 141));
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
            yield return WalkTo(17, 143);
            yield return WalkTo(29, 143);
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
            foreach (var (city, room, x, y) in new[] { ("m01", "3", 3, 17), ("m15", "a", 58, 32) })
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

                // Old checkpoints can lie on the margin or in the former gap.
                // Recovery is explicit and must keep the player on the same bank.
                var floor = map.GetWorldPosition(from, 0);
                var gap = city == "m01" ? edge + Vector2Int.down : edge;
                foreach (var cell in new[] { edge, gap }.Distinct())
                {
                    var inside = map.GetWorldPosition(cell, 0);
                    inside.y = floor.y;
                    scene.GetActorGameEntity(0).Transform.Position = inside;
                    Assert.That(movement.RecoverStuckPlayer(scene), Is.EqualTo("已移至最近的可通行位置。"), city);
                    Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                    var recovered = movement.GetTilePosition();
                    Assert.That(map.TryGetTile(recovered, 0, out var tile) && tile.IsWalkable(), Is.True, city);
                    Assert.That((recovered - cell).sqrMagnitude, Is.LessThanOrEqualTo((from - cell).sqrMagnitude), city);
                }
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
            using var slots = new SceneStorageSlotScope(allowMazeSaving: true);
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
            Assert.That(Get<SaveManager>().CanSave(), Is.True);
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
        public IEnumerator MazeRegressionLinkedGateKeepsPlayerViewAndSurvivesLeavingDuringAnimation()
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

            // The gate is out of sight. Type 23 leaves the camera under player control.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 193, 18));
            var gate = scene.GetSceneObject(10);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(11));
            yield return Wait(() => gate.ObjectInfo.Times == 0, "gate started moving");
            Assert.That(Field(Get<CameraManager>(), "_cameraFollowPlayer"), Is.True);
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
        public IEnumerator MazeRegressionSwordTombLiftArrivalPlaysShakeAndOnlyHoldsOnce()
        {
            yield return BootAndEnter();
            var camera = Get<CameraManager>();
            foreach (string room in new[] { "2", "3" })
            {
                var scene = LoadMazeWithoutCombatNpcs("m24", room);
                var lift = (LiftingPlatformObject)scene.GetSceneObject(4);
                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
                yield return Wait(() => lift.RuntimeNonBlocking, "last lift reached the upper stop");
                double arrival = Engine.Services.GameTimeProvider.Instance.TimeSinceStartup;
                if (room == "2")
                {
                    yield return Wait(() => Field(camera, "_cameraPositionBeforeShake") != null, "arrival script 507");
                    Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Not.Null);
                }
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "lift released input");
                Assert.That(Engine.Services.GameTimeProvider.Instance.TimeSinceStartup - arrival, Is.InRange(1.8d, 3d));
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
                yield return CheckMechanismReturnPan(scene, lift.GetGameEntity().Transform.Position);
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
            using var slots = new SceneStorageSlotScope(allowMazeSaving: true);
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
                    Assert.That(Get<SaveManager>().CanSave(), Is.True);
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
                var camera = UnityEngine.Camera.main;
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeTowerDisabledLiftReleasesRiderDuringLayerChange()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m17", "7");
            var rider = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            yield return StandOnMazePlatform(scene, 3);
            var deck = scene.GetSceneObject(3).GetGameEntity().GetComponent<StandingPlatformController>();
            Assert.That(rider.IsRidingPlatform(deck), Is.True);

            // Disable the lift before LateUpdate reconciles the two layers.
            byte layer = (byte)(1 - deck.LayerIndex);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(3, 0));
            Assert.That(rider.CanRecoverOnFoot, Is.True);
            yield return null;
            Assert.That(rider.GetCurrentLayerIndex(), Is.EqualTo(layer));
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
