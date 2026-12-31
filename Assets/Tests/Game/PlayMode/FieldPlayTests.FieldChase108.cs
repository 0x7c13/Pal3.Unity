// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Engine.Extensions;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TangManorBoxesProtectThePaintingOnlyOutsideTheStoryWalk()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q05", "n02");
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var moves = actor.GetComponent<ActorMovementController>();
            Vector3 Point(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);

            foreach (int x in new[] { 21, 22 })
            {
                var painting = Point(x, 1);
                foreach (float step in new[] { .12f, .62f, 5f })
                {
                    actor.Transform.Position = Point(x, 8);
                    for (int i = 0; i < 40; i++)
                    {
                        if (moves.MoveTowards(painting, MovementMode.Run, false, step, Mathf.PI) == MovementResult.Blocked)
                            break;
                    }
                    Assert.That(moves.GetTilePosition().y, Is.GreaterThanOrEqualTo(5), $"column {x}, step {step}");
                }
                var restored = moves.RestoreSavedPosition(painting);
                Assert.That(restored, Is.EqualTo(Point(x, 6)));
                Assert.That(moves.RestoreSavedPosition(restored), Is.EqualTo(restored));
                actor.Transform.Position = restored;
                Assert.That(moves.MoveTowards(Point(x, 8), MovementMode.Walk, false, .12f, Mathf.PI),
                    Is.EqualTo(MovementResult.InProgress));
            }

            var blocked = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, blocked);
            Assert.That(blocked, Does.Contain(new Vector2Int(21, 3)));
            Assert.That(blocked, Does.Contain(new Vector2Int(24, 3)));
            foreach (var cell in blocked)
            {
                if (map.TryGetTile(cell, 0, out var floor) && floor.IsWalkable())
                    Assert.That(moves.RestoreSavedPosition(Point(cell.x, cell.y)), Is.EqualTo(Point(cell.x, 6)), cell.ToString());
            }
            foreach (int id in new[] { 7, 8 })
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
            Assert.That(map.TryResolvePlayerStep(0, Point(21, 8), Point(21, 2), out _), Is.True);
            Assert.That(moves.RestoreSavedPosition(Point(21, 2)), Is.EqualTo(Point(21, 2)));
            foreach (int id in new[] { 7, 8 })
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            Assert.That(map.TryResolvePlayerStep(0, Point(21, 8), Point(21, 2), out _), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TangManorBoxFollowsScriptMovementAfterPointerMapIsCached()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q05", "n02");
            var map = scene.GetTilemap();
            Pal3.Instance.Execute(new SceneActivateObjectCommand(8, 0));
            var before = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, before);
            Assert.That(before, Is.Not.Empty);

            var offset = new Vector2Int(0, 10);
            Vector3 origin = map.GetWorldPosition(new Vector2Int(21, 3), 0);
            Vector3 target = map.GetWorldPosition(new Vector2Int(21, 3) + offset, 0);
            var delta = (target - origin).ToGameBoxPosition();
            var box = scene.GetSceneObject(7).GetGameEntity();
            var position = box.Transform.Position;
            scene.Execute(new SceneMoveObjectCommand(7, delta.X, 0, delta.Z, .04f));
            scene.TickScriptObjectMovements(.1f);
            Assert.That(Vector3.Distance(box.Transform.Position, position), Is.GreaterThan(5f));

            var after = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, after);
            Assert.That(after.Contains(new Vector2Int(21, 3) + offset), Is.True);
            Assert.That(after.Overlaps(before), Is.False);

            // Wall margins differ at the destination. Compare against a fresh
            // obstacle map at the new pose, not a translation of the old cells.
            var fresh = new Tilemap(new Core.DataReader.Nav.NavFile(new[] { map.GetLayer(0) }, null));
            scene.Patch.ConfigureNavigation(fresh);
            var obstacle = scene.GetSceneObject(7);
            fresh.SetPlayerBarrier(obstacle, true);
            var expected = new HashSet<Vector2Int>();
            fresh.CapturePointerMap(0, expected);
            fresh.SetPlayerBarrier(obstacle, false);
            Assert.That(after, Is.EquivalentTo(expected));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(7, 0));
            var cleared = new HashSet<Vector2Int>();
            map.CapturePointerMap(0, cleared);
            Assert.That(cleared, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TangManorBoxesRecoverOnlyTheLeaderFromAnOldSave()
        {
            yield return BootAndEnter();
            Get<Script.IUserVariableStore<ushort, int>>().Set(32768, 121200);
            var scene = SceneStorageLoad("q05", "n02");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 22, 8));
            yield return null;

            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            var stuck = scene.GetTilemap().GetWorldPosition(new Vector2Int(21, 1), 0);
            snapshot.Actors[1].Active = false;
            foreach (int id in new[] { 0, 1 })
            {
                var actor = snapshot.Actors[id];
                actor.Layer = 0;
                actor.X = stuck.x;
                actor.Y = stuck.y;
                actor.Z = stuck.z;
            }

            Assert.That((bool)Call(saves, "ValidateSnapshot", snapshot), Is.True);
            Pal3.Instance.Execute(ActorEnablePlayerControlCommand.ForBindingOnly(1));
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(1));
            Call(saves, "RestoreWithRecovery", snapshot, (System.Action)(() => { }), null, null, false, null);
            yield return Wait(() => !saves.IsRestoring, "restore old save by the painting");
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(0));
            scene = Get<SceneManager>().GetCurrentScene();
            var leader = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Assert.That(leader.GetTilePosition(), Is.EqualTo(new Vector2Int(21, 6)));
            Assert.That(scene.GetActorGameEntity(1).Transform.Position, Is.EqualTo(stuck));
            var target = new Vector2Int(22, 12);
            Assert.That(leader.MoveToTapPoint(new()
            {
                [0] = (scene.GetTilemap().GetWorldPosition(target, 0), false)
            }, false), Is.True);
            yield return Wait(() => leader.GetTilePosition() == target, "walk out of the aisle");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator LeizhouShakingCandleAllowsImmediateRetreatDuringAnimation()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q09", "cn10");
            var player = scene.GetActorGameEntity(0);
            var game = Get<PlayerGamePlayManager>();
            var states = Get<State.GameStateManager>();
            var candle = scene.GetSceneObject(5).GetCvdModelRenderer();
            Vector3 start = scene.GetTilemap().GetWorldPosition(new Vector2Int(8, 9), 0);
            Vector3 corner = scene.GetTilemap().GetWorldPosition(new Vector2Int(3, 3), 0);
            player.Transform.Position = start;
            yield return new WaitForFixedUpdate();

            bool touched = false;
            for (int i = 0; i < 90; i++)
            {
                Assert.That(states.GetCurrentState(), Is.EqualTo(State.GameState.Gameplay));
                Vector3 delta = (touched ? start : corner) - player.Transform.Position;
                if (touched && delta.magnitude < .1f)
                    break;

                Call(game, "PlayerActorMoveTowards", delta.normalized, MovementMode.Run, 1f / 60f);
                yield return new WaitForFixedUpdate();
                touched |= candle.GetCurrentAnimationTime() > 0f;
            }

            Assert.That(touched, Is.True);
            Assert.That(Vector3.Distance(start, player.Transform.Position), Is.LessThan(.1f));

            var movement = player.GetComponent<ActorMovementController>();
            Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (corner, false) }, true), Is.True);
            for (int i = 0; i < 120 && movement.IsMovementInProgress(); i++)
                yield return new WaitForFixedUpdate();

            Assert.That(movement.IsMovementInProgress(), Is.False, "A tap through the solid candle must not run in place.");
            Assert.That(Vector3.Distance(start, player.Transform.Position), Is.GreaterThan(1f));
            Assert.That(states.GetCurrentState(), Is.EqualTo(State.GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator LeizhouTrainingHallQuiverAllowsRetreatAlongRackAfterFallingAndReload()
        {
            yield return BootAndEnter();
            // Keep each collision step paired with a rendered animation update.
            float previousDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = Time.fixedDeltaTime;
                yield return RunLeizhouQuiverRetreat();
            }
            finally
            {
                Time.captureDeltaTime = previousDelta;
            }
        }

        private IEnumerator RunLeizhouQuiverRetreat()
        {
            using var files = new SceneStorageSlotScope();
            var saves = Get<State.SaveManager>();
            GameScene scene = SceneStorageLoad("q09", "cn12");
            var map = scene.GetTilemap();
            var item = scene.GetSceneObject(3);
            var player = scene.GetActorGameEntity(0);
            var game = Get<PlayerGamePlayManager>();
            Vector3 Point(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);
            Vector3 hall = Point(9, 9);
            Vector3 alongRack = Vector3.back * .26f;
            player.Transform.Position = hall;
            yield return new WaitForFixedUpdate();

            IEnumerator RunTowards(Vector3 target, int steps, bool untilContact = false)
            {
                for (int i = 0; i < steps; i++)
                {
                    Vector3 direction = target - player.Transform.Position;
                    direction.y = 0;
                    if (direction.magnitude < .085f || (untilContact && item.GetCvdModelRenderer().GetCurrentAnimationTime() > 0f))
                        break;
                    Call(game, "PlayerActorMoveTowards", direction.normalized, MovementMode.Run, 1f / 60f);
                    yield return new WaitForFixedUpdate();
                }
            }

            yield return RunTowards(Point(8, 4) + alongRack, 60);
            Assert.That(item.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.Zero);
            yield return RunTowards(Point(2, 4) + alongRack, 70, untilContact: true);
            // PAL3 does not set Info.switch on contact. Only the live quiver
            // falls, so verify the animation before testing the escape route.
            yield return new WaitForSeconds(2.8f);
            var renderer = item.GetCvdModelRenderer();
            Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(renderer.GetDefaultAnimationDuration()).Within(.001f));
            Assert.That(item.ObjectInfo.SwitchState, Is.Zero);
            yield return RunTowards(Point(2, 4) + alongRack, 18);
            Vector3 corner = player.Transform.Position;
            Assert.That(map.GetTilePosition(corner, 0), Is.EqualTo(new Vector2Int(3, 4)));
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            yield return RunTowards(hall, 65);
            Assert.That(Vector3.Distance(player.Transform.Position, hall), Is.LessThan(.2f));

            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "restore the player behind the fallen quiver");
            scene = Get<SceneManager>().GetCurrentScene();
            item = scene.GetSceneObject(3);
            player = scene.GetActorGameEntity(0);
            Assert.That(item.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(item.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.Zero);
            Assert.That(scene.GetTilemap().GetTilePosition(player.Transform.Position, 0), Is.EqualTo(new Vector2Int(3, 4)));
            yield return new WaitForFixedUpdate();
            yield return RunTowards(hall, 65);
            Assert.That(Vector3.Distance(player.Transform.Position, hall), Is.LessThan(.2f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AncientVineFlowerFacesAwayFromTheDestinationAfterEmerging()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m10", "1");
            var source = scene.GetSceneObject(32);
            var destination = scene.GetSceneObject(33);
            var ctx = MechanismContact(scene, 32);
            var player = ctx.PlayerActorGameEntity.Transform;
            player.Forward = Vector3.left;
            yield return source.InteractAsync(ctx);
            var exit = player.Position - destination.GetGameEntity().Transform.Position;
            exit.y = 0f;
            Assert.That(Vector3.Dot(exit.normalized, player.Forward), Is.GreaterThan(.99f));
            Assert.That(scene.GetTilemap().GetTilePosition(player.Position, 0), Is.EqualTo(new Vector2Int(268, 67)));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator StoryNpcSpeedsFollowTheBambooGroveAndHeavenGateScripts()
        {
            yield return BootAndEnter();
            foreach (var (city, room, id) in new[] { ("q01", "b", 12), ("q10", "q10", 13) })
            {
                var npc = SceneStorageLoad(city, room).GetAllActors()[id];
                Assert.That(npc.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(4f), city);
                Assert.That(npc.GetMovementSpeed(MovementMode.Run), Is.EqualTo(10f), city);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PenglaiUndergroundWallKeepsPlayerClearAndAllowsManualRecovery()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m06", "3");
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var moves = actor.GetComponent<ActorMovementController>();
            Vector3 Point(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);
            foreach (var (row, inward, last) in new[] { (211, 1, 146), (230, -1, 159) })
            {
                foreach (int x in new[] { 41, 100, last })
                {
                    Vector3 wall = (Point(x, row) + Point(x, row - inward)) * .5f;
                    foreach (float step in new[] { 1f / 12f, 1f / 6f, 1f / 3f })
                    {
                        actor.Transform.Position = Point(x, row + 4 * inward);
                        for (int i = 0; i < 45; i++)
                        {
                            if (moves.MoveTowards(Point(x, row - 3 * inward), MovementMode.Run, false, step, Mathf.PI) == MovementResult.Blocked)
                                break;
                        }
                        Assert.That((actor.Transform.Position.z - wall.z) * inward, Is.InRange(.59f, .95f), $"({x},{row}), step {step}");
                        Assert.That(moves.MoveTowards(Point(x, row + 5 * inward), MovementMode.Run, false, step, Mathf.PI), Is.EqualTo(MovementResult.InProgress));
                    }
                    actor.Transform.Position = wall + .02f * inward * Vector3.forward;
                    Assert.That(moves.RecoverStuckPlayer(scene), Does.Contain("已移至"));
                    Vector3 recovered = actor.Transform.Position;
                    Assert.That(map.TryGetTile(moves.GetTilePosition(), 0, out var floor) && floor.IsWalkable(), Is.True);
                    Assert.That(moves.RecoverStuckPlayer(scene), Does.Contain("无需"));
                    Assert.That(actor.Transform.Position, Is.EqualTo(recovered));
                }
            }
            // The east edge of the corridor is also inside the one-tile wall margin.
            actor.Transform.Position = Point(160, 229);
            Assert.That(moves.RecoverStuckPlayer(scene), Does.Contain("已移至"));
            Assert.That(moves.GetTilePosition(), Is.EqualTo(new Vector2Int(159, 229)));

            foreach (int x in new[] { 38, 218 })
            {
                actor.Transform.Position = Point(x, 229);
                Assert.That(moves.MoveTowards(Point(x, 232), MovementMode.Run, false, 2f, Mathf.PI), Is.EqualTo(MovementResult.Completed));
            }

            foreach (var (outside, inside) in new[] { (40, 41), (147, 146) })
            {
                actor.Transform.Position = Point(outside, 211);
                Assert.That(moves.MoveTowards(Point(inside, 211) + .01f * Vector3.forward,
                    MovementMode.Walk, false, 1f, Mathf.PI), Is.EqualTo(MovementResult.Blocked));
            }
            actor.Transform.Position = Point(106, 212);
            Assert.That(moves.MoveTowards(Point(118, 212), MovementMode.Run, false, 9f, Mathf.PI), Is.EqualTo(MovementResult.Completed));
            foreach (int x in new[] { 38, 152 })
            {
                actor.Transform.Position = Point(x, 212);
                Assert.That(moves.MoveTowards(Point(x, 209), MovementMode.Run, false, 2f, Mathf.PI), Is.EqualTo(MovementResult.Completed));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PenglaiHallXuejianApproachesTheBrazierForHerDialogue()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q04", "n01");
            var moves = scene.GetActorGameEntity(1).GetComponent<ActorMovementController>();
            Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(1, 33, 66));
            // Script 431 sends Xuejian into the brazier's blocked footprint.
            Pal3.Instance.Execute(new ActorPathToCommand(1, 41, 17, 1));
            yield return Wait(() => !moves.HasScriptedMovement, "Xuejian reaches the brazier");
            Assert.That(moves.GetTilePosition(), Is.EqualTo(new Vector2Int(41, 19)));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PenglaiHallBackWallKeepsPlayerClearAndAllowsManualRecovery()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q04", "n01");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var moves = player.GetComponent<ActorMovementController>();
            foreach (int x in new[] { 25, 33, 42 })
            {
                var wall = new Vector2Int(x, 1);
                Vector3 inside = map.GetWorldPosition(wall, 0);
                Vector3 safe = map.GetWorldPosition(wall + Vector2Int.up, 0);
                player.Transform.Position = safe;
                moves.MoveTowards(inside, MovementMode.Run, false, 1f, Mathf.PI);
                Assert.That(moves.GetTilePosition().y, Is.GreaterThan(1));
                player.Transform.Position = inside;
                Assert.That(moves.RecoverStuckPlayer(scene), Does.Contain("已移至"));
                Assert.That(moves.GetTilePosition(), Is.EqualTo(wall + Vector2Int.up));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PenglaiUndergroundPointerApproachAvoidsWallAfterRecovery()
        {
            yield return BootAndEnter();
            Get<GameSystems.Team.TeamManager>().AddActor(PlayerActorId.ZiXuan);
            var scene = SceneStorageLoad("m06", "3");
            var map = scene.GetTilemap();
            var game = Get<PlayerGamePlayManager>();
            var target = scene.GetSceneObject(12);
            var player = scene.GetActorGameEntity(0);

            // A nearby patrol can interrupt the second approach with a battle.
            foreach (var enemy in scene.GetAllActors().Values.Where(a => a.Info.Type == ActorType.CombatNpc && a.IsActive).ToArray())
            {
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 0));
            }

            // From the side passage, the original straight line clips the margin.
            player.Transform.Position = map.GetWorldPosition(new Vector2Int(147, 212), 0);
            yield return null;
            yield return (IEnumerator)Call(game, "ApproachObjectFromPointerAsync", target, null);
            Vector3 center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
            Assert.That(target.IsDirectlyInteractable(Vector3.Distance(center, target.GetRendererBounds().ClosestPoint(center))), Is.True);
            Assert.That(player.GetComponent<ActorMovementController>().GetTilePosition().y, Is.GreaterThan(211));

            // A legacy save may be closer to the exit than its own tile centre.
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)PlayerActorId.ZiXuan));
            var ziXuan = scene.GetActorGameEntity((int)PlayerActorId.ZiXuan);
            ziXuan.Transform.Position = map.GetWorldPosition(new Vector2Int(106, 211), 0) + .15f * Vector3.forward;
            yield return null;
            Assert.That(ziXuan.GetComponent<ActorMovementController>().RecoverStuckPlayer(scene), Does.Contain("已移至"));
            Assert.That(target.IsActivated, Is.True);
            yield return (IEnumerator)Call(game, "ApproachObjectFromPointerAsync", target, null);
            Assert.That(target.IsActivated, Is.False, "Zi Xuan should reach and clear the seal.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GrassSeaFallenRockBlocksTheWallAfterLeaderChangeAndReload()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m18", "2");
            var map = scene.GetTilemap();
            Vector3 start = map.GetWorldPosition(new Vector2Int(149, 44), 0);
            Vector3 end = map.GetWorldPosition(new Vector2Int(165, 44), 0);
            Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.True);
            // One slow frame would land at (144,38), skipping trigger columns 141..143.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 140, 38));
            yield return null;
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Vector3 goal = map.GetWorldPosition(new Vector2Int(165, 38), 0);
            movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (goal, false) }, true);
            Call(movement, "OnUpdateGameEntity", .24f);
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(141, 38)));
            Get<PlayerGamePlayManager>().Update(.24f);
            yield return new WaitForSeconds(2.2f);
            Assert.That(scene.GetSceneObject(26).ObjectInfo.Times, Is.Zero);
            Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.False);

            Vector3 fringe = map.GetWorldPosition(new Vector2Int(151, 44), 0);
            Vector3 inside = map.GetWorldPosition(new Vector2Int(152, 44), 0);
            Assert.That(map.TryResolvePlayerStep(0, fringe, inside, out _), Is.False);
            Assert.That(map.TryResolvePlayerStep(0, inside, fringe, out _), Is.True);
            Assert.That(map.TryResolvePlayerStep(0, fringe, end, out _), Is.False);
            // The former escape along row 31 is itself in the native wall margin.
            Assert.That(map.TryGetTile(new Vector2Int(156, 31), 0, out var wall) && wall.IsWalkable(), Is.False);
            Assert.That(map.TryResolvePlayerStep(0, inside, end, out _), Is.False,
                "An actor inside the footprint must not be routed through the solid rock.");

            Get<GameSystems.Team.TeamManager>().AddActor(PlayerActorId.LongKui);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 149, 44));
            yield return null;
            var players = Get<PlayerActorManager>();
            for (int change = 0; change < 8; change++)
            {
                int previous = players.GetPlayerActorId();
                Pal3.Instance.Execute(new SwitchPlayerActorRequest());
                int id = players.GetPlayerActorId();
                Assert.That(id, Is.Not.EqualTo(previous));
                var moves = scene.GetActorGameEntity(id).GetComponent<ActorMovementController>();
                for (int step = 0; step < 18; step++)
                    moves.MoveTowards(end, MovementMode.Run, false, .12f, Mathf.PI);
                yield return new WaitForFixedUpdate();
                Assert.That(moves.GetTilePosition(), Is.EqualTo(new Vector2Int(151, 44)));
                Assert.That(moves.MoveTowards(end, MovementMode.Run, false, 12f, Mathf.PI), Is.EqualTo(MovementResult.Blocked));
            }

            SceneStorageLoad("m18", "1");
            scene = SceneStorageLoad("m18", "2");
            Assert.That(scene.GetTilemap().TryResolvePlayerStep(0, end, start, out _), Is.False);
            scene.DeactivateSceneObject(26);
            Assert.That(scene.GetTilemap().TryResolvePlayerStep(0, end, start, out _), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DivineTreePoisonFogClosesBranchEdgeUntilCleared()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m16", "1");
            var map = scene.GetTilemap();
            Vector3 start = map.GetWorldPosition(new Vector2Int(104, 106), 0);
            Vector3 end = map.GetWorldPosition(new Vector2Int(115, 106), 0);
            var actor = scene.GetActorGameEntity(0);
            var moves = actor.GetComponent<ActorMovementController>();
            actor.Transform.Position = map.GetWorldPosition(new Vector2Int(106, 78), 0);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            Vector3 flower = map.GetWorldPosition(new Vector2Int(110, 80), 0);
            flower.y = scene.GetSceneObject(10).GetGameEntity().Transform.Position.y - .05f;
            Assert.That(moves.MoveTowards(flower, MovementMode.Run, false, 3f, Mathf.PI), Is.EqualTo(MovementResult.Blocked));
            actor.Transform.Position = map.GetWorldPosition(new Vector2Int(106, 104), 0);
            Vector3 across = map.GetWorldPosition(new Vector2Int(110, 104), 0);
            Assert.That(moves.MoveTowards(across, MovementMode.Run, false, 3f, Mathf.PI), Is.EqualTo(MovementResult.Blocked));

            actor.Transform.Position = start;
            for (int step = 0; step < 80; step++)
            {
                if (moves.MoveTowardsOnCurrentLayer(end, MovementMode.Run, .12f, Mathf.PI) != MovementResult.InProgress)
                    break;
            }
            Assert.That(moves.GetTilePosition().x, Is.LessThan(106));
            scene.DeactivateSceneObject(32);
            Assert.That(moves.MoveTowardsOnCurrentLayer(end, MovementMode.Run, 10f, Mathf.PI), Is.EqualTo(MovementResult.Completed));
            scene.ActivateSceneObject(32);
            Assert.That(map.TryResolvePlayerStep(0, end, start, out _), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator JiulongCliffTimbersSealBothEdgesUntilEitherIsCleared()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var map = scene.GetTilemap();
            Vector3 Tile(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);

            Vector3 edge = Tile(187, 122) + Vector3.left * .28f;
            Vector3 exit = Tile(187, 132) + Vector3.left * .28f;
            Assert.That(map.TryResolvePlayerStep(0, edge, exit, out _), Is.False);
            Assert.That(map.TryResolvePlayerStep(0, exit, edge, out _), Is.False);
            var player = scene.GetActorGameEntity(0);
            var moves = player.GetComponent<ActorMovementController>();
            player.Transform.Position = edge;
            for (int step = 0; step < 70; step++)
                moves.MoveTowards(exit, MovementMode.Run, false, .1f, Mathf.PI);
            Assert.That(moves.GetTilePosition().y, Is.LessThan(127));

            foreach (var (id, x) in new[] { (19, 184), (20, 179) })
            {
                Vector3 start = Tile(x, 121);
                Vector3 end = Tile(x, 133);
                Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.False);
                scene.DeactivateSceneObject(id);
                Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.True, $"open {id}");
                scene.ActivateSceneObject(id);
                Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.False);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator JiulongFourTimbersBlockTheCentreSeamAndOpenIndependently()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var map = scene.GetTilemap();
            Vector3 Tile(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);

            // The player used to slip between 8 and 6 by steering left and right.
            Vector3 entry = Tile(388, 85);
            Vector3 exit = Tile(392, 94);
            Assert.That(map.TryResolvePlayerStep(0, entry, exit, out _), Is.False);
            Assert.That(map.TryResolvePlayerStep(0, exit, entry, out _), Is.False);
            Assert.That(map.TryResolvePlayerStep(0, Tile(389, 87), Tile(389, 88), out _), Is.False);
            for (int y = 90; y > 87; y--)
                Assert.That(map.TryResolvePlayerStep(0, Tile(389, y), Tile(389, y - 1), out _), Is.True,
                    "An old save between the timbers must be able to retreat.");

            foreach (var (id, start, end) in new[]
            {
                (9, Tile(378, 92), Tile(388, 97)),
                (8, Tile(385, 86), Tile(389, 95)),
                (6, Tile(390, 85), Tile(394, 94)),
                (11, Tile(395, 82), Tile(399, 92))
            })
            {
                Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.False, $"closed {id}");
                scene.DeactivateSceneObject(id);
                Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.True, $"open {id}");
                scene.ActivateSceneObject(id);
                Assert.That(map.TryResolvePlayerStep(0, start, end, out _), Is.False, $"restored {id}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator OpeningOneTimberLeavesRoomForThePlayerCapsule()
        {
            yield return BootAndEnter();
            foreach (var (city, id, x, z, endX, endZ) in new[]
            {
                ("m02", 8, -100.3f, -62.7f, -103.1f, -57.4f),
                ("m03", 25, 85.15f, 89.85f, 88.65f, 94.75f),
                ("m03", 26, 82.75f, 92.75f, 87.35f, 96.65f)
            })
            {
                GameScene scene = SceneStorageLoad(city, "1");
                var log = scene.GetSceneObject(id);
                BoxCollider timber = log.GetGameEntity().GetComponent<BoxCollider>();
                float y = timber.transform.TransformPoint(timber.center).y;
                Vector3 start = new(x, y, z);
                Vector3 end = new(endX, y, endZ);
                Physics.SyncTransforms();
                Assert.That(Blocks(timber), Is.True, $"{city} {id} closed");
                scene.DeactivateSceneObject(id);
                foreach (var other in scene.GetAllSceneObjects().Values.OfType<Scene.SceneObjects.SpecialSwitchObject>().Where(o => o.IsActivated))
                {
                    Assert.That(Blocks(other.GetGameEntity().GetComponent<BoxCollider>()), Is.False,
                        $"{city} opening {id} still blocked by {other.ObjectInfo.Id}");
                }

                bool Blocks(BoxCollider box)
                {
                    for (int step = 0; step <= 120; step++)
                    {
                        Vector3 point = Vector3.Lerp(start, end, step / 120f);
                        if (Vector3.Distance(point, box.ClosestPoint(point)) < .5f)
                            return true;
                    }
                    return false;
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MonsterRoutesRespectActiveTimberAndPoisonFog()
        {
            yield return BootAndEnter();
            foreach (var (city, room, id) in new[] { ("m02", "1", 8), ("m03", "1", 7), ("m16", "2", 24) })
            {
                GameScene scene = SceneStorageLoad(city, room);
                var map = scene.GetTilemap();
                BoxCollider box = scene.GetSceneObject(id).GetGameEntity().GetComponent<BoxCollider>();
                var tile = map.GetTilePosition(box.transform.TransformPoint(box.center), 0);
                Vector3 center = map.GetWorldPosition(tile, 0);
                Assert.That(map.HasDirectMonsterRoute(0, center, center), Is.False, $"{city} {id} blocked");
                Assert.That(map.HasClearSight(0, tile, tile, monster: true), Is.False);
                scene.DeactivateSceneObject(id);
                Assert.That(map.HasDirectMonsterRoute(0, center, center), Is.True, $"{city} {id} cleared");
                Assert.That(map.HasClearSight(0, tile, tile, monster: true), Is.True);
                scene.ActivateSceneObject(id);
                Assert.That(map.HasDirectMonsterRoute(0, center, center), Is.False);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ALongMonsterStepCannotCrossAClosedTimberBetweenWalkableEndpoints()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m03", "1");
            var map = scene.GetTilemap();
            var npc = scene.GetActorGameEntity(20);
            var movement = npc.GetComponent<ActorMovementController>();
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            var first = new Vector2Int(351, 41);
            var last = new Vector2Int(354, 51);
            Vector3 start = map.GetWorldPosition(first, 0);
            Vector3 end = map.GetWorldPosition(last, 0);
            Assert.That(map.IsMonsterTileWalkable(first, 0), Is.True);
            Assert.That(map.IsMonsterTileWalkable(last, 0), Is.True);
            npc.Transform.Position = start;
            Assert.That(map.HasDirectMonsterRoute(0, start, end), Is.False);
            Assert.That(map.HasClearSight(0, first, last, monster: true), Is.False);
            Assert.That(movement.MoveTowardsOnCurrentLayer(end, MovementMode.Walk, 10f, 10f), Is.EqualTo(MovementResult.Blocked));
            Assert.That(npc.Transform.Position, Is.EqualTo(start));

            scene.DeactivateSceneObject(7);
            Assert.That(map.HasDirectMonsterRoute(0, start, end), Is.True);
            Assert.That(map.HasClearSight(0, first, last, monster: true), Is.True);
            Assert.That(movement.MoveTowardsOnCurrentLayer(end, MovementMode.Walk, 10f, 10f), Is.EqualTo(MovementResult.Completed));
            Assert.That(Vector3.Distance(npc.Transform.Position, end), Is.LessThan(.01f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BishanIdleMonsterUsesTheOriginalPursuitStartSpeed()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("m01", "1");
            var gameplay = Get<PlayerGamePlayManager>();
            GameActor enemy = scene.GetAllActors()[11];
            var entity = scene.GetActorGameEntity(enemy.Id);
            var movement = entity.GetComponent<ActorMovementController>();
            var player = scene.GetActorGameEntity(0);
            var map = scene.GetTilemap();
            int layer = movement.GetCurrentLayerIndex();
            const float chaseCap = 210f;
            Assert.That(enemy.Info.InitBehaviour, Is.EqualTo(ActorBehaviourType.None));
            Assert.That(enemy.Info.MonsterIds[0], Is.EqualTo(7301));
            var type = Get<GameResourceProvider>().GetCombatActorInfos()[7301];
            Assert.That(type.MoveSpeedLevel, Is.Zero);
            Assert.That(type.ChaseSpeedLevel, Is.EqualTo(1));
            Assert.That(enemy.IsActive, Is.True);

            Vector3 home = entity.Transform.Position;
            Vector2Int start = map.GetTilePosition(home, layer);
            Vector3 target = Vector3.zero;
            float longest = 0f;
            for (int z = -24; z <= 24; z++)
            {
                for (int x = -24; x <= 24; x++)
                {
                    Vector2Int end = start + new Vector2Int(x, z);
                    if (!map.TryGetTile(end, layer, out var tile) || !tile.IsWalkable())
                        continue;

                    Vector3 candidate = map.GetWorldPosition(end, layer);
                    float distance = Vector2.Distance(new Vector2(home.x, home.z), new Vector2(candidate.x, candidate.z));
                    if (distance <= longest || distance < 4.9f || distance > 5.96f ||
                        Mathf.Abs(candidate.y - home.y) > 0.2f ||
                        !map.HasDirectMonsterRoute(layer, home, candidate))
                        continue;

                    target = candidate;
                    longest = distance;
                }
            }
            Assert.That(longest, Is.AtLeast(4.9f), "The real spawn needs a clear pursuit corridor.");

            Camera camera = Camera.main;
            var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
            System.Action restoreCamera = cameraManager.BeginManualView(55f);
            Vector3 oldPlayer = player.Transform.Position;
            Vector3 oldForward = entity.Transform.Forward;
            var activeOthers = scene.GetAllActors().Values
                .Where(actor => actor.IsActive && actor.Id != enemy.Id && actor.Info.Type == ActorType.CombatNpc)
                .ToList();
            try
            {
                foreach (var actor in activeOthers)
                    actor.IsActive = false;
                Vector3 direction = target - home;
                direction.y = 0f;
                Vector3 center = (home + target) * 0.5f;
                player.Transform.Position = target;
                // A 250 ms frame exercises the native 18-unit step cap as the monster accelerates.
                foreach (int rate in new[] { 4, 30, 60, 120 })
                {
                    Call(gameplay, "ResetFieldItemPresentation");
                    entity.Transform.Position = home;
                    entity.Transform.Forward = direction.normalized;
                    Vector3 cameraPosition = center + Vector3.Cross(Vector3.up, direction.normalized) * 6f + Vector3.up * 8f;
                    Vector3 focus = center + Vector3.up;
                    cameraManager.SetManualView(cameraPosition, Quaternion.LookRotation(focus - cameraPosition), 55f);
                    camera.ResetWorldToCameraMatrix();
                    float speed = 0f;
                    float nativeDistance = 0f;
                    int steps = rate * 3 / 4;
                    for (int frame = 0; frame < steps; frame++)
                    {
                        Call(gameplay, "UpdateFieldMonsters", 1f / rate);
                        if (frame == 0)
                        {
                            Assert.That(((IDictionary)Field(gameplay, "_pursuingMonsters")).Contains(enemy.Id), Is.True,
                                "Expected the real scene actor to acquire the nearby player.");
                            Assert.That(entity.Transform.Position, Is.EqualTo(home),
                                "Native steering starts advancing on the tick after acquisition.");
                        }
                        if (frame > 0)
                            speed += Mathf.Min(chaseCap - speed, 800f) / rate;
                        nativeDistance += Mathf.Min(speed / rate, 18f);
                    }
                    float distance = Vector2.Distance(new Vector2(home.x, home.z),
                        new Vector2(entity.Transform.Position.x, entity.Transform.Position.z));
                    Assert.That(distance, Is.EqualTo(nativeDistance.ToUnityDistance()).Within(0.05f), $"{rate} Hz");
                }
            }
            finally
            {
                Call(gameplay, "ResetFieldItemPresentation");
                entity.Transform.Position = home;
                entity.Transform.Forward = oldForward;
                player.Transform.Position = oldPlayer;
                foreach (var actor in activeOthers)
                    actor.IsActive = true;
                restoreCamera();
            }
        }
    }
}
#endif
