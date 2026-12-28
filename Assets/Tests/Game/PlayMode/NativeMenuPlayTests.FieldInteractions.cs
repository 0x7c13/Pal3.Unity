// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Input;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShushanCampCaptionUsesTheOriginalTwoRowFrame()
        {
            yield return BootAndEnter();
            var captions = Get<GameSystems.Caption.CaptionRenderer>();
            try
            {
                captions.Execute(new UIDisplayCaptionCommand("S81", 13, 1));
                captions.Execute(new UIDisplayNextCaptionCommand("S82", 14));
                yield return null;
                Canvas.ForceUpdateCanvases();
                var page = (GameObject)Field(captions, "_page");
                var columns = page.GetComponentsInChildren<UnityEngine.UI.RawImage>();
                Assert.That(columns.Length, Is.EqualTo(29));
                float scale = Mathf.Min(Screen.width / 800f, Screen.height / 600f);
                Vector2 origin = new((Screen.width - 800f * scale) / 2f, (Screen.height + 600f * scale) / 2f);
                CheckColumn(0, 760, 50);
                CheckColumn(13, 214, 50);
                CheckColumn(14, 760, 312);
                CheckColumn(28, 172, 312);

                void CheckColumn(int index, int right, int top)
                {
                    var corners = new Vector3[4];
                    columns[index].rectTransform.GetWorldCorners(corners);
                    Assert.That(corners[2].x, Is.EqualTo(origin.x + right * scale).Within(1f));
                    Assert.That(corners[2].y, Is.EqualTo(origin.y - top * scale).Within(1f));
                    Assert.That(corners[2].x - corners[0].x, Is.EqualTo(42 * scale).Within(1f));
                    Assert.That(corners[2].y - corners[0].y, Is.EqualTo(256 * scale).Within(1f));
                }
            }
            finally
            {
                captions.Execute(new ResetGameStateCommand());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShushanLibraryCaptionFitsTheFourteenVisibleColumns()
        {
            yield return BootAndEnter();
            var captions = Get<GameSystems.Caption.CaptionRenderer>();
            try
            {
                captions.Execute(new UIDisplayCaptionCommand("S5", 13, 0));
                yield return null;
                Canvas.ForceUpdateCanvases();
                var page = (GameObject)Field(captions, "_page");
                var columns = page.GetComponentsInChildren<UnityEngine.UI.RawImage>();
                Assert.That(columns.Length, Is.EqualTo(14));
                Assert.That(columns[0].texture.width, Is.GreaterThanOrEqualTo(588));
                Assert.That(columns[13].uvRect.xMin, Is.GreaterThanOrEqualTo(0f));
                Assert.That(columns[0].uvRect.xMax, Is.EqualTo(1f).Within(.0001f));
                Assert.That(columns[13].uvRect.xMin, Is.EqualTo(1f - 588f / columns[0].texture.width).Within(.0001f));
                Assert.That(columns[13].rectTransform.anchorMin.x, Is.EqualTo(0f).Within(.0001f));
                Assert.That(columns[0].rectTransform.rect.width / columns[0].rectTransform.rect.height,
                    Is.EqualTo(42f / columns[0].texture.height).Within(.001f));
            }
            finally
            {
                captions.Execute(new ResetGameStateCommand());
            }
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairWallSlideCannotRotateInputIntoTheUpperFloor()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q01", "bn07");
            var player = scene.GetActorGameEntity(0);
            player.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(38, 16), 0) + Vector3.left * .26f;
            Call(Get<PlayerGamePlayManager>(), "PlayerActorMoveTowards", Vector3.left, Core.Contract.Enums.MovementMode.Run, 1f / 60f);
            Assert.That(player.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.Zero);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairApproachCannotClimbACliffUsingTargetHeight()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m20", "1");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = map.GetWorldPosition(new Vector2Int(98, 39), 0);
            var target = map.GetWorldPosition(new Vector2Int(95, 39), 0);
            player.Transform.Position = start;
            movement.MoveTowards(target, Core.Contract.Enums.MovementMode.Run, false, .87f, Mathf.PI);
            Assert.That(player.Transform.Position, Is.EqualTo(start));
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OverlappingStairsHonorThePortalSelectedByTheTap()
        {
            yield return BootAndEnter();
            var map = SceneStorageLoad("m11", "1").GetTilemap();
            var position = map.GetWorldPosition(new Vector2Int(159, 351), 0);
            Assert.That(map.FindPortal(0, position, out var approach, out _), Is.EqualTo(4));
            Assert.That(approach, Is.EqualTo(position));
            var target = map.GetWorldPosition(new Vector2Int(201, 366), 1);
            var heading = target - position;
            heading.y = 0f;
            Assert.That(map.TryGetPortalLanding(0, position, heading.normalized, out _), Is.False, "The first overlapping slot projects onto a different height.");
            Assert.That(map.TryGetPortalLanding(0, position, heading.normalized, out var selected, 4), Is.True);
            Assert.That(map.GetTilePosition(selected, 1).x, Is.EqualTo(201));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpPromptFollowsLeaderAndScriptedAreaReactivation()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            yield return BootAndEnter();
#if PAL3
            var scene = LoadMazeWithoutCombatNpcs("m10", "2");
            const int area = 37;
            const int layer = 1;
            var tile = new Vector2Int(90, 38);
#elif PAL3A
            var scene = LoadMazeWithoutCombatNpcs("m16", "3");
            const int area = 19;
            const int layer = 0;
            var tile = new Vector2Int(48, 195);
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            int Contacts() => (int)Field(gameplay, "_jumpableAreaEnterCount");

            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            yield return Wait(() => Contacts() == 1, "one jump area at the starting tile");

            Pal3.Instance.Execute(new ActorActivateCommand(1, 0));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
            yield return null;
            var leader = scene.GetActorGameEntity(1).GetComponent<ActorMovementController>();
            Assert.That(leader.GetTilePosition(), Is.EqualTo(tile));
            Assert.That(leader.GetCurrentLayerIndex(), Is.EqualTo(layer));
            Assert.That(Contacts(), Is.EqualTo(1), "Changing leader must not count the same area twice.");

            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            scene.DeactivateSceneObject(area);
            Assert.That(Contacts(), Is.Zero);
            scene.ActivateSceneObject(area);
            yield return null;
            Assert.That(Contacts(), Is.Zero, "Reactivation must wait for field control.");
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            yield return null;
            Assert.That(Contacts(), Is.EqualTo(1));
            scene.DeactivateSceneObject(area);
            Assert.That(Contacts(), Is.Zero);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldTeleportUsesTheDestinationLayerGrid()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q01", "bn07");
            var target = new Vector2Int(8, 10);
            var upstairs = new Vector2Int(8, 7);
#elif PAL3A
            var scene = SceneStorageLoad("q01", "n03");
            var target = new Vector2Int(3, 30);
            var upstairs = new Vector2Int(11, 3);
#endif
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            // Both grids contain this index, but only the lower one covers
            // the requested world point. Their origins differ.
            var destination = map.GetWorldPosition(target, 0);
            Assert.That(map.TryGetTile(target, 0, out var lower) && lower.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(target, 1, out var upper) && upper.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(destination, 1, out _), Is.False);
            movement.SetNavLayer(1);
            actor.Transform.Position = map.GetWorldPosition(target, 1);
            Pal3.Instance.Execute(new ActorSetWorldPositionCommand(0, destination.x, destination.z));
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            Assert.That(actor.Transform.Position, Is.EqualTo(destination));

            // On the return trip the lower grid covers the point, but has no floor there.
            var back = map.GetWorldPosition(upstairs, 1);
            Assert.That(map.TryGetTile(back, 0, out var below) && below.DistanceToNearestObstacle == 0, Is.True);
            Pal3.Instance.Execute(new ActorSetWorldPositionCommand(0, back.x, back.z));
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(actor.Transform.Position, Is.EqualTo(back));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InvalidLayerCommandKeepsTheCurrentFloorAndMovement()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "1");
            Assert.That(scene.GetTilemap().GetLayerCount(), Is.EqualTo(1));
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var before = movement.GetTilePosition();
            movement.SetupPath(new[] { actor.Transform.Position + Vector3.right }, Core.Contract.Enums.MovementMode.Walk,
                Engine.Navigation.EndOfPathActionType.Idle, false);
            try
            {
                foreach (int layer in new[] { 1, -1 })
                {
                    Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
                    Assert.That(movement.GetTilePosition(), Is.EqualTo(before));
                    Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                    Assert.That(movement.IsMovementInProgress(), Is.True);
                }
            }
            finally
            {
                movement.SetNavLayer(0);
                movement.CancelMovement();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldTeleportOutsideSingleLayerLeavesTheActorInPlace()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "1");
            Assert.That(scene.GetTilemap().GetLayerCount(), Is.EqualTo(1));
            var actor = scene.GetActorGameEntity(0);
            var before = actor.Transform.Position;
            Pal3.Instance.Execute(new ActorSetWorldPositionCommand(0, 100000f, 100000f));
            Assert.That(actor.Transform.Position, Is.EqualTo(before));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GroundTapMustEnterTheSelectedTileEvenAfterClimbingStairs()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q01", "bn07");
            var entrance = new Vector2Int(36, 16);
#elif PAL3A
            var scene = SceneStorageLoad("q01", "n03");
            var entrance = new Vector2Int(3, 30);
#endif
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            float speed = scene.GetActor(0).GetMovementSpeed(Core.Contract.Enums.MovementMode.Walk);
            var lower = map.GetWorldPosition(entrance, 0);
            Assert.That(map.TryProjectPortal(0, lower, 0, out var upper), Is.True);
            var landing = map.GetTilePosition(upper, 1);
            var target = landing + Vector2Int.right;
            // The last .04 units straddle the boundary between two tiles.
            var goal = upper + Vector3.left * .32f;
            Assert.That(map.GetTilePosition(goal, 1), Is.EqualTo(target));
            foreach (bool climb in new[] { false, true })
            {
                movement.SetNavLayer(climb ? 0 : 1);
                actor.Transform.Position = climb ? lower : upper;
                Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [1] = (goal, false) }, false), Is.True);
                if (climb)
                    Call(movement, "OnUpdateGameEntity", .1f);
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Call(movement, "OnUpdateGameEntity", .28f / speed);
                Assert.That(movement.GetTilePosition(), Is.EqualTo(landing));
                Assert.That(movement.IsMovementInProgress(), Is.True, $"Stopped before entering {target}, climb={climb}");
                Call(movement, "OnUpdateGameEntity", .1f / speed);
                Assert.That(movement.GetTilePosition(), Is.EqualTo(target));
                Assert.That(movement.IsMovementInProgress(), Is.False);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairPortalsRequireEntryAndFacingAndAllowBothDirections()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q01", "bn07");
            var lower = new Vector2Int(35, 16);
#elif PAL3A
            var scene = SceneStorageLoad("q01", "n03");
            var lower = new Vector2Int(3, 30);
#endif
            var map = scene.GetTilemap();
            var entity = scene.GetActorGameEntity(0);
            var moves = entity.GetComponent<ActorMovementController>();
            var first = map.GetWorldPosition(lower, 0);
            var upper = map.GetLayer(1).Portals[0];
            var second = map.GetWorldPosition(new Vector2Int((upper.Left + upper.Right) / 2, upper.Top), 1);
            var facing = second - first;
            facing.y = 0f;
            facing.Normalize();
            Assert.That(map.TryGetPortalLanding(0, first, -facing, out _), Is.False);
            Assert.That(map.TryGetPortalLanding(0, first + 5f * Vector3.up, facing, out _), Is.False);
            Assert.That(map.IsPositionInsidePortalArea(map.GetWorldPosition(lower + Vector2Int.up, 0), 0), Is.False);
            Assert.That(map.TryGetPortalLanding(0, first, facing, out var landing), Is.True);
            entity.Transform.Position = first;
            moves.MoveTowards(landing, Core.Contract.Enums.MovementMode.Walk, false, .01f, Mathf.PI);
            Assert.That(moves.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(entity.Transform.Position, Is.EqualTo(landing));
            moves.MoveTowards(first, Core.Contract.Enums.MovementMode.Walk, false, .01f, Mathf.PI);
            Assert.That(moves.GetCurrentLayerIndex(), Is.Zero);
            Assert.That(entity.Transform.Position, Is.EqualTo(first));

            entity.Transform.Position = first + Vector3.right * 10f;
            Assert.That(map.FindPortal(0, entity.Transform.Position, out _, out _), Is.EqualTo(-1));
            moves.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [1] = (landing, false) }, false);
            Assert.That(moves.IsMovementInProgress(), Is.False, "Do not walk under an unreachable upstairs click.");
            var gameplay = Get<PlayerGamePlayManager>();
            var taps = (Dictionary<int, (Vector3, bool)>)Field(gameplay, "_validTapPoints");
            var path = (Engine.Navigation.Path)Field(moves, "_currentPath");
            taps.Clear();
            taps[0] = (first, false);
            Call(gameplay, "StartTapMovement", false, null);
            taps.Clear();
            taps[1] = (landing, false);
            Call(gameplay, "StartTapMovement", false, null);
            Call(gameplay, "OnDoubleTapPerformed", default(InputAction.CallbackContext));
            Assert.That(taps, Is.Empty);
            Assert.That(path.MovementMode, Is.EqualTo(Core.Contract.Enums.MovementMode.Walk));
            moves.CancelMovement();

            entity.Transform.Position = first;
            taps[1] = (landing, false);
            Call(gameplay, "StartTapMovement", false, null);
            var route = path.GetAllWayPoints();
            taps[0] = (first, true);
            Call(gameplay, "OnDoubleTapPerformed", default(InputAction.CallbackContext));
            Assert.That(path.MovementMode, Is.EqualTo(Core.Contract.Enums.MovementMode.Run));
            Assert.That(path.GetAllWayPoints(), Is.EqualTo(route), "Release must not select a different floor.");
            for (int tick = 0; tick < 90 && moves.IsMovementInProgress(); tick++)
                Call(moves, "OnUpdateGameEntity", 1f / 60f);
            Assert.That(moves.IsMovementInProgress(), Is.False);
            Assert.That(moves.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(Vector3.Distance(entity.Transform.Position, landing), Is.LessThan(.08f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairTapUsesThePlannedLandingEvenNearAnEntranceBoundary()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m03", "1");
            var cell = new Vector2Int(275, 180);
#elif PAL3A
            var scene = SceneStorageLoad("m10", "1");
            var cell = new Vector2Int(215, 146);
#endif
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var center = map.GetWorldPosition(cell, 0);
            int portal = map.FindPortal(0, center, out var approach, out var landing);
            Assert.That(approach, Is.EqualTo(center));
            Assert.That(portal, Is.GreaterThanOrEqualTo(0));
            var near = center + Vector3.left * .04f;
            Assert.That(map.TryProjectPortal(0, near, portal, out var adjacent), Is.True);
            Assert.That(map.GetTilePosition(adjacent, 1), Is.Not.EqualTo(map.GetTilePosition(landing, 1)));

            // Start inside the usual waypoint tolerance, then enter it after
            // a walking tick. Check the first landing before any corrective step.
            foreach (var start in new[] { near, near + Vector3.left * .2f })
            {
                movement.SetNavLayer(0);
                player.Transform.Position = start;
                Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [1] = (landing, false) }, false), Is.True);
                for (int tick = 0; tick < 5 && movement.GetCurrentLayerIndex() == 0; tick++)
                    Call(movement, "OnUpdateGameEntity", .04f);
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Assert.That(movement.GetTilePosition(), Is.EqualTo(map.GetTilePosition(landing, 1)));
                Assert.That(movement.IsMovementInProgress(), Is.False);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairMouseRayChoosesUpperFloorAndReturnsToLowerFloor()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q01", "bn07");
            var lower = new Vector2Int(36, 18);
            var upper = new Vector2Int(8, 6);
            var topStep = new Vector2Int(8, 14);
#elif PAL3A
            var scene = SceneStorageLoad("q01", "n03");
            var lower = new Vector2Int(3, 33);
            var upper = new Vector2Int(3, 15);
            var topStep = new Vector2Int(3, 31);
#endif
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var camera = Camera.main;
            var restore = Get<global::Pal3.Game.Camera.CameraManager>().BeginManualView(55f);
            try
            {
                foreach (int destination in new[] { 1, 0 })
                {
                    player.Transform.Position = destination == 1
                        ? map.GetWorldPosition(lower, 0) : map.GetWorldPosition(topStep, 1);
                    var goal = map.GetWorldPosition(destination == 1 ? upper : lower, destination);
                    camera.transform.position = goal + new Vector3(0, 6, destination == 1 ? -12 : 8);
                    camera.transform.LookAt(goal);
                    Physics.SyncTransforms();
                    Vector2 screen = camera.WorldToScreenPoint(goal);
                    var hits = new (Vector3 point, Engine.Core.Abstraction.IGameEntity entity)[10];
                    int count = Get<IPhysicsManager>().CameraRaycastFromScreenPoint(screen, hits);
                    var layers = hits.Take(count).Select(hit => hit.entity.GetComponent<Scene.NavMesh>())
                        .Where(mesh => mesh != null).Select(mesh => mesh.NavLayerIndex).ToArray();
                    Assert.That(layers, Does.Contain(0));
                    if (destination == 1)
                        Assert.That(layers, Does.Contain(1), "The upward ray must hit both floors.");

                    yield return NpcPointerMouseClick(screen);
                    yield return Wait(() => !movement.IsMovementInProgress(), "finish stair click");
                    Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(destination));
                    Assert.That(Vector3.Distance(player.Transform.Position, goal), Is.LessThan(.4f));
                }
            }
            finally
            {
                restore();
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator M03VineInteractionChecksTheOriginBeforeClimbingBothWays()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m03", "1");
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var state = Get<GameStateManager>();
            var vine = (ClimbableObject)scene.GetSceneObject(18);
            void FaceVine()
            {
                Vector3 toward = vine.GetGameEntity().Transform.Position - player.Transform.Position;
                toward.y = 0f;
                player.Transform.Forward = toward.normalized;
            }

            // The side of the vine is within the old renderer reach at both tiles.
            // The first is beyond the native radius, the second behind the player.
            foreach (int x in new[] { 362, 363 })
            {
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, 388));
                FaceVine();
                if (x == 363)
                    player.Transform.Forward = -player.Transform.Forward;
                yield return null;
                Vector3 center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
                Assert.That(vine.IsDirectlyInteractable(Vector3.Distance(center, vine.GetRendererBounds().ClosestPoint(center))), Is.True);
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
                yield return null;
                Assert.That(state.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(x, 388)));
            }

            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 363, 395));
            foreach (int destination in new[] { 372, 363 })
            {
                FaceVine();
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
                yield return Wait(() => state.GetCurrentState() == GameState.Gameplay &&
                    movement.GetTilePosition() == new Vector2Int(destination, 395), "climb M03 vine 18 to the opposite end");
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator M04EntranceReturnsToFirstAreaOnInvestigation()
        {
            yield return BootAndEnter();
            ObjectMovementLoad("m04", "1");
            var scenes = Get<SceneManager>();
            var state = Get<GameStateManager>();
            bool Arrived(string room, int x, int y) =>
                scenes.GetCurrentScene() is { } scene && scene.GetSceneInfo().Is("m04", room) &&
                state.GetCurrentState() == GameState.Gameplay &&
                scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetTilePosition() == new Vector2Int(x, y);

            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(2));
            yield return Wait(() => Arrived("2", 219, 418), "enter M04/2 through script 1001");

            // Object 16 is the arrow. The return script belongs to investigation box 125.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 218, 425));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 0));
            yield return null;
            Assert.That(Arrived("2", 218, 425), Is.True);
            Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
            yield return Wait(() => Arrived("1", 199, 75), "return to M04/1 through script 1002");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NalinCaveExitWallBlocksMovementAndRecoveryAvoidsTheSealedStrip()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m06", "2");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Vector3 At(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);
            foreach (int x in new[] { 38, 39, 42, 50 })
            {
                player.Transform.Position = At(x, 334);
                Assert.That(movement.MoveTowards(At(x, 337), Core.Contract.Enums.MovementMode.Run, false, .87f, Mathf.PI),
                    Is.EqualTo(MovementResult.Blocked));
                Assert.That(movement.RecoverStuckPlayer(scene), Does.Contain("无需"));
            }
            foreach (var cell in new[] { (38, 336), (38, 337), (42, 336), (50, 336) })
            {
                player.Transform.Position = At(cell.Item1, cell.Item2);
                Assert.That(movement.RecoverStuckPlayer(scene), Does.Contain("已移至"), cell.ToString());
                Assert.That(movement.GetTilePosition().y, Is.LessThanOrEqualTo(334));
                Assert.That(movement.RecoverStuckPlayer(scene), Does.Contain("无需"));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairGroundClickUsesTheFloorWhenTheRayHitsABuriedTriangle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m06", "1");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            player.Transform.Position = map.GetWorldPosition(new Vector2Int(218, 202), 0);
            var target = map.GetWorldPosition(new Vector2Int(219, 202), 0);
            var ray = new Ray(target + Vector3.up * 10f, Vector3.down);
            Assert.That(scene.TryRaycastNavLayer(ray, 0, out var hit), Is.True);
            Assert.That(target.y - hit.y, Is.GreaterThan(scene.MaxWalkingStep));
            movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (hit, false) }, true);
            Call(movement, "OnUpdateGameEntity", .1f);
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
            Assert.That(Vector3.Distance(player.Transform.Position, target), Is.LessThan(.05f));

            var path = new List<Vector3>();
            var a = map.GetWorldPosition(new Vector2Int(91, 163), 0);
            var b = map.GetWorldPosition(new Vector2Int(91, 167), 0);
            Assert.That(map.AppendStairRoute(0, a, b, scene.MaxWalkingStep, path), Is.True);
            Assert.That(path.Count, Is.GreaterThan(1), "The two banks require a detour.");
            var original = path.ToArray();
            path.Clear();
            Assert.That(map.AppendStairRoute(0, b, a, scene.MaxWalkingStep, path), Is.True);
            Assert.That(path[^1], Is.EqualTo(a));
            path.Clear();
            Assert.That(map.AppendStairRoute(0, a + Vector3.up * 10f, a, scene.MaxWalkingStep, path), Is.False);
            Assert.That(map.AppendStairRoute(0, a, b, scene.MaxWalkingStep, path), Is.True);
            Assert.That(path, Is.EqualTo(original));

            player.Transform.Position = a;
            Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (b, false) }, true), Is.True);
            for (int i = 0; i < 400 && movement.IsMovementInProgress(); i++)
                Call(movement, "OnUpdateGameEntity", .03f);
            Assert.That(Vector3.Distance(player.Transform.Position, b), Is.LessThan(.05f));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DiagonalWalkChecksTheShortSegmentThroughTheWallMargin()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "2");
            var cell = new Vector2Int(18, 4);
#elif PAL3A
            var scene = SceneStorageLoad("m02", "2");
            var cell = new Vector2Int(129, 4);
#endif
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            var origin = map.GetWorldPosition(cell, 0);
            var right = map.GetWorldPosition(cell + Vector2Int.right, 0) - origin;
            var up = map.GetWorldPosition(cell + Vector2Int.up, 0) - origin;
            Assert.That(map.TryGetTile(cell + Vector2Int.right, 0, out var wall) && !wall.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(cell + Vector2Int.up, 0, out var open) && open.IsWalkable(), Is.True);

            // Both segments start and end on the same two tiles. Only the
            // first crosses the margin, between 30% and 40% of the step.
            var start = origin + .2f * right + .1f * up;
            var end = start + right + up;
            Assert.That(map.TryGetTile((start + end) * .5f, 0, out var middle) && middle.IsWalkable(), Is.True);
            player.Transform.Position = start;
            Assert.That(movement.MoveTowardsOnCurrentLayer(end, Core.Contract.Enums.MovementMode.Run, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(start));
            player.Transform.Position = end;
            Assert.That(movement.MoveTowards(start, Core.Contract.Enums.MovementMode.Run, false, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(end));

            var clear = origin + .1f * right + .2f * up;
            player.Transform.Position = clear;
            Assert.That(movement.MoveTowards(clear + right + up, Core.Contract.Enums.MovementMode.Run, false, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Completed));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ExactCornerCannotCutAcrossTheWallBetweenWalkableTiles()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "2");
            var cell = new Vector2Int(35, 44);
#elif PAL3A
            var scene = SceneStorageLoad("m02", "2");
            var cell = new Vector2Int(129, 4);
#endif
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            var start = map.GetWorldPosition(cell, 0);
            var goal = map.GetWorldPosition(cell + Vector2Int.one, 0);
            Assert.That(map.TryGetTile(start, 0, out var a) && a.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(goal, 0, out var b) && b.IsWalkable(), Is.True);
            Assert.That(map.HasDirectTeamRoute(0, start, goal, null), Is.False);
            player.Transform.Position = start;
            Assert.That(movement.MoveTowardsOnCurrentLayer(goal, Core.Contract.Enums.MovementMode.Run, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(start));
            player.Transform.Position = goal;
            Assert.That(movement.MoveTowards(start, Core.Contract.Enums.MovementMode.Run, false, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(goal));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CornerTraceUsesTheSameMapEdgeAsSingleSteps()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m24", "3");
            var first = new Vector2Int(0, 69);
            var along = Vector2Int.up;
            var outward = Vector3.right;
#elif PAL3A
            var scene = SceneStorageLoad("q02", "xn06");
            var first = new Vector2Int(11, 0);
            var along = Vector2Int.right;
            var outward = Vector3.back;
#endif
            var map = scene.GetTilemap();
            var center = map.GetWorldPosition(first, 0);
            var edge = center + outward * .45f;
            var next = map.GetWorldPosition(first + along, 0);
            Assert.That(map.GetTilePosition(edge, 0), Is.EqualTo(first));
            Assert.That(map.TryGetTile(edge, 0, out var tile) && tile.IsWalkable(), Is.True);
            Assert.That(map.HasDirectWalkingRoute(0, edge, next), Is.True);
            Assert.That(map.HasDirectWalkingRoute(0, next, edge), Is.True);
            Assert.That(map.HasDirectTeamRoute(0, edge, next, null), Is.True);
            Assert.That(map.HasDirectMonsterRoute(0, next, edge), Is.True);

            var outside = center + outward;
            Assert.That(map.TryGetTile(outside, 0, out _), Is.False);
            Assert.That(map.HasDirectWalkingRoute(0, next, outside), Is.False);
            Assert.That(map.HasDirectWalkingRoute(0, outside, next), Is.False);
        }

        [TestCase(-1.25f, 1.25f)]
        [TestCase(1.25f, -1.25f)]
        public void CornerTraceCrossesTheZeroCellOnlyOnce(float start, float end)
        {
            var trace = new Tilemap.TileTrace(new Vector2(start, .5f), new Vector2(end, .5f));
            trace.Advance(out _);
            Assert.That(trace.Cell, Is.EqualTo(Vector2Int.zero));
            Assert.That(trace.Midpoint, Is.EqualTo(.5f).Within(.0001f));
            trace.Advance(out _);
            Assert.That(trace.Cell, Is.EqualTo(trace.Target));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CornerTraceSurvivesRoundTripFromTileCenters()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "2");
            var cell = new Vector2Int(18, 4);
#elif PAL3A
            var scene = SceneStorageLoad("m10", "1");
            var cell = new Vector2Int(171, 18);
#endif
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = map.GetWorldPosition(cell, 0);
            var end = map.GetWorldPosition(cell + Vector2Int.one, 0);
            Assert.That(map.TryGetTile(cell + Vector2Int.right, 0, out var wall) && !wall.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(cell + Vector2Int.up, 0, out var open) && open.IsWalkable(), Is.True);

            // World coordinates lose a few bits when converted back to grid
            // space. The centre-to-centre diagonal still touches the wall.
            Assert.That(map.HasDirectTeamRoute(0, start, end, null), Is.False);
            Assert.That(map.HasDirectMonsterRoute(0, end, start), Is.False);
            var path = new List<Vector3>();
            Assert.That(map.AppendStairRoute(0, start, end, scene.MaxWalkingStep, path), Is.True);
            Assert.That(path, Is.EqualTo(new[] { map.GetWorldPosition(cell + Vector2Int.up, 0), end }));
            player.Transform.Position = start;
            const Core.Contract.Enums.MovementMode run = Core.Contract.Enums.MovementMode.Run;
            Assert.That(movement.MoveTowardsOnCurrentLayer(end, run, .9f, Mathf.PI), Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(start));

            // A small, intentional offset onto the clear side must still pass.
            Vector3 offset = Vector3.forward * .001f;
            Assert.That(map.HasDirectTeamRoute(0, start + offset, end + offset, null), Is.True);
            player.Transform.Position = start + offset;
            Assert.That(movement.MoveTowardsOnCurrentLayer(end + offset, run, .9f, Mathf.PI), Is.EqualTo(MovementResult.Completed));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NarrowDiagonalAfterAnOpenCornerAllowsLongAndShortSteps()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m02", "1");
            var middle = new Vector2Int(417, 13);
            var step = new Vector2Int(1, -1);
#elif PAL3A
            var scene = SceneStorageLoad("q05", "q05");
            var middle = new Vector2Int(337, 127);
            var step = new Vector2Int(-1, 1);
#endif
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var first = map.GetWorldPosition(middle - step, 0);
            var goal = map.GetWorldPosition(middle + step, 0);
            // Start just before the open vertex. A full step reaches past
            // the next vertex, where only the diagonal has enough clearance.
            var start = Vector3.Lerp(first, goal, .24f);
            start.y = first.y;
            Assert.That(map.IsNarrowStep(0, middle, middle + step), Is.True);
            Assert.That(map.HasDirectWalkingRoute(0, start, goal), Is.True);
            Assert.That(map.HasDirectTeamRoute(0, start, goal, null), Is.False);
            foreach (float distance in new[] { .12f, ActorMovementController.MaxGroundStep })
            {
                actor.Transform.Position = start;
                var result = MovementResult.InProgress;
                for (int i = 0; i < 16 && result == MovementResult.InProgress; i++)
                {
                    result = movement.MoveTowards(goal, Core.Contract.Enums.MovementMode.Run, false, distance, Mathf.PI);
                    Assert.That(map.TryGetTile(movement.GetTilePosition(), 0, out var tile) && tile.IsWalkable(), Is.True);
                }
                Assert.That(result, Is.EqualTo(MovementResult.Completed), $"Step length {distance}");
                Assert.That(movement.GetTilePosition(), Is.EqualTo(middle + step));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairLongStepKeepsProgressAcrossTwoLegalRises()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m03", "1");
            var cell = new Vector2Int(87, 76);
#elif PAL3A
            var scene = SceneStorageLoad("q01", "q01");
            var cell = new Vector2Int(81, 335);
#endif
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = map.GetWorldPosition(cell, 0);
            var middle = map.GetWorldPosition(cell + Vector2Int.right, 0);
            var goal = map.GetWorldPosition(cell + 2 * Vector2Int.right, 0);
            var inset = (middle - start) / 3f;
            inset.y = 0;
            start += inset;
            goal -= inset;
            Assert.That(Mathf.Abs(goal.y - start.y), Is.GreaterThan(scene.MaxWalkingStep));
            var path = new List<Vector3>();
            Assert.That(map.AppendStairRoute(0, start, goal, scene.MaxWalkingStep, path), Is.True);
            Assert.That(path, Is.EqualTo(new[] { goal }));

            const Core.Contract.Enums.MovementMode run = Core.Contract.Enums.MovementMode.Run;
            player.Transform.Position = start;
            Assert.That(movement.MoveTowardsOnCurrentLayer(goal, run, .4f, Mathf.PI), Is.EqualTo(MovementResult.InProgress));
            Assert.That(movement.GetTilePosition(), Is.EqualTo(cell + Vector2Int.right));
            Assert.That(movement.MoveTowardsOnCurrentLayer(goal, run, .5f, Mathf.PI), Is.EqualTo(MovementResult.Completed));

            // A slow frame can span both edges. Keep the height limit
            // without dropping the path or marking it as finished early.
            player.Transform.Position = start;
            Assert.That(movement.MoveTowardsOnCurrentLayer(goal, run, .9f, Mathf.PI), Is.EqualTo(MovementResult.InProgress));
            Assert.That(movement.GetTilePosition(), Is.EqualTo(cell + Vector2Int.right));
            Assert.That(player.Transform.Position.y, Is.EqualTo(middle.y).Within(.0001f));
            Assert.That(movement.MoveTowardsOnCurrentLayer(goal, run, .9f, Mathf.PI), Is.EqualTo(MovementResult.Completed));
            Assert.That(player.Transform.Position, Is.EqualTo(goal));
            Assert.That(movement.MoveTowards(start, run, false, .9f, Mathf.PI), Is.EqualTo(MovementResult.InProgress));
            Assert.That(movement.GetTilePosition(), Is.EqualTo(cell + Vector2Int.right));
            Assert.That(movement.MoveTowards(start, run, false, .9f, Mathf.PI), Is.EqualTo(MovementResult.Completed));
            Assert.That(player.Transform.Position, Is.EqualTo(start));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DiagonalCliffStepChecksConsecutiveHeightsInBothDirections()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m03", "1");
            var cell = new Vector2Int(91, 72);
#elif PAL3A
            var scene = SceneStorageLoad("m06", "2");
            var cell = new Vector2Int(128, 281);
#endif
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var center = map.GetWorldPosition(cell, 0);
            var right = map.GetWorldPosition(cell + Vector2Int.right, 0);
            var up = map.GetWorldPosition(cell + Vector2Int.up, 0);
            var opposite = map.GetWorldPosition(cell + Vector2Int.one, 0);
            Assert.That(Mathf.Abs(center.y - right.y), Is.GreaterThan(scene.MaxWalkingStep));
            Assert.That(Mathf.Abs(opposite.y - right.y), Is.LessThan(scene.MaxWalkingStep));
            Assert.That(Mathf.Abs(opposite.y - center.y), Is.LessThan(scene.MaxWalkingStep));

            // Both endpoints are close to the middle height. The last edge
            // of the reverse step still exceeds the native walking limit.
            var offset = .2f * (right - center) + .1f * (up - center);
            offset.y = 0;
            var start = opposite + offset;
            var end = center + offset;
            player.Transform.Position = start;
            Assert.That(movement.MoveTowardsOnCurrentLayer(end, Core.Contract.Enums.MovementMode.Run, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(start));
            player.Transform.Position = end;
            Assert.That(movement.MoveTowards(start, Core.Contract.Enums.MovementMode.Run, false, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(end));

            offset = .1f * (right - center) + .2f * (up - center);
            offset.y = 0;
            player.Transform.Position = opposite + offset;
            Assert.That(movement.MoveTowardsOnCurrentLayer(center + offset, Core.Contract.Enums.MovementMode.Run, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Completed));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ExactCornerCliffRequiresADetourOnTheConnectedSide()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m03", "1");
            var cell = new Vector2Int(97, 77);
#elif PAL3A
            var scene = SceneStorageLoad("m06", "2");
            var cell = new Vector2Int(109, 129);
#endif
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = map.GetWorldPosition(cell, 0);
            var goal = map.GetWorldPosition(cell + Vector2Int.one, 0);
            player.Transform.Position = start;
            Assert.That(movement.MoveTowardsOnCurrentLayer(goal, Core.Contract.Enums.MovementMode.Run, .9f, Mathf.PI),
                Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(start));
            var path = new List<Vector3>();
            Assert.That(map.AppendStairRoute(0, start, goal, scene.MaxWalkingStep, path), Is.True);
            Assert.That(path.Count, Is.EqualTo(2));
            Assert.That(map.HasDirectMonsterRoute(0, start, goal), Is.False);
            var monsterRoute = new Queue<Vector3>();
            map.BuildMonsterRoute(0, start, goal, monsterRoute);
            Assert.That(monsterRoute, Is.EqualTo(path));

            var obstacles = new HashSet<Vector2Int>();
            var pointerMap = map.CapturePointerMap(0, obstacles);
            var end = cell + Vector2Int.one;
            var expected = path.Select(point => map.GetTilePosition(point, 0)).ToArray();
            Assert.That(pointerMap.FindPointerRoute(cell, end, 0, obstacles, default), Is.EqualTo(expected));
            Assert.That(NpcPointerApproachPath.FindPath(pointerMap, 0, cell, path[^1], .2f, obstacles), Is.EqualTo(expected));
            foreach (var point in path)
                Assert.That(movement.MoveTowardsOnCurrentLayer(point, Core.Contract.Enums.MovementMode.Run, .9f, Mathf.PI),
                    Is.EqualTo(MovementResult.Completed));
#if PAL3A
            // The M06/2 destination is owned by a Road. Its standing
            // height includes the native two-unit offset above NAV.
            goal.y += 2f / 20f;
#endif
            Assert.That(player.Transform.Position, Is.EqualTo(goal));
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NpcWorldPointerStrictDetourAroundAStaticCliff()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q01", "q01");
            var map = scene.GetTilemap();
            var start = new Vector2Int(82, 335);
            var end = new Vector2Int(81, 336);
            var obstacles = new HashSet<Vector2Int>();
            var snapshot = map.CapturePointerMap(0, obstacles);
            var route = snapshot.FindPointerRoute(start, end, 0, obstacles, default);
            Assert.That(route, Is.EqualTo(new[] { new Vector2Int(81, 335), end }));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairWallSlideMustCheckTheWholeStep()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m01", "2");
            var cell = new Vector2Int(35, 44);
#elif PAL3A
            var scene = SceneStorageLoad("m02", "2");
            var cell = new Vector2Int(60, 10);
#endif
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            var start = map.GetWorldPosition(cell, 0) + Vector3.left * .15f;
            player.Transform.Position = start;
            Assert.That(map.TryGetTile(cell + Vector2Int.right, 0, out var wall) && !wall.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(cell + Vector2Int.right * 2, 0, out var beyond) && beyond.IsWalkable(), Is.True);
            var slide = Quaternion.Euler(0f, 2f, 0f) * Vector3.left;
            Assert.That(movement.MoveTowardsOnCurrentLayer(start + slide, Core.Contract.Enums.MovementMode.Run,
                .9f, Mathf.PI), Is.EqualTo(MovementResult.Blocked));
            Assert.That(player.Transform.Position, Is.EqualTo(start));
            Call(Get<PlayerGamePlayManager>(), "PlayerActorMoveTowards", Vector3.left, Core.Contract.Enums.MovementMode.Run, .1f);
            Assert.That(movement.GetTilePosition(), Is.Not.EqualTo(cell + Vector2Int.right * 2));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StairLongStepCannotSkipTheEntrance()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m03", "1");
            var cell = new Vector2Int(275, 179);
            var direction = Vector3.forward;
#elif PAL3A
            var scene = SceneStorageLoad("m10", "1");
            var cell = new Vector2Int(160, 351);
            var direction = Vector3.left;
#endif
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var start = scene.GetTilemap().GetWorldPosition(cell, 0) + direction * .15f;
            player.Transform.Position = start;
            movement.MoveTowards(start + direction, Core.Contract.Enums.MovementMode.Run, false, .9f, Mathf.PI);
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PointerPickupWalksThroughASupportedNarrowDiagonal()
        {
            yield return BootAndEnter();
#if PAL3
            var samples = new[] { ("m18", "1", 96, 29, 33), ("m18", "2", 89, 257, 43) };
#elif PAL3A
            var samples = new[] { ("m13", "1", 63, 11, 5), ("m06", "1", 139, 351, 17) };
#endif
            foreach (var (city, room, x, y, id) in samples)
            {
                var scene = SceneStorageLoad(city, room);
                var target = scene.GetSceneObject(id);
                foreach (var actor in scene.GetAllActors().Values.Where(a => a.Info.Type == Core.Contract.Enums.ActorType.CombatNpc && a.IsActive).ToArray())
                    Pal3.Instance.Execute(new ActorActivateCommand(actor.Id, 0));
                var player = scene.GetActorGameEntity(0);
                player.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(x, y), 0);
                yield return null;
                Assert.That(target.IsActivated, Is.True);
                yield return (IEnumerator)Call(Get<PlayerGamePlayManager>(), "ApproachObjectFromPointerAsync", target, null);
                var current = player.GetComponent<ActorMovementController>().GetTilePosition();
                Assert.That(current, Is.Not.EqualTo(new Vector2Int(x, y)), $"{city}/{room} #{id}");
#if PAL3
                if (target is RareChestObject chest)
                {
                    // A rare chest remains visible and the attempt may fail.
                    Assert.That(chest.Pal3ChestCompleted || Get<SceneStateManager>().TryGetSceneObjectStateOverride(
                        city, room, id, out var state) && state.RareChestFailures == 1, Is.True);
                    continue;
                }
#endif
                Assert.That(target.IsActivated, Is.False, $"{city}/{room} #{id} at {current}");
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SettingsRecoveryRecognizesTheDiagonalExitAtTheEndOfANarrowPath()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m20", "1");
            var start = new Vector2Int(146, 40);
            var corner = new Vector2Int(146, 39);
            var exit = new Vector2Int(147, 38);
#elif PAL3A
            var scene = SceneStorageLoad("m16", "1");
            var start = new Vector2Int(207, 88);
            var corner = new Vector2Int(206, 88);
            var exit = new Vector2Int(205, 87);
#endif
            var map = scene.GetTilemap();
            var position = map.GetWorldPosition(start, 0);
            Assert.That(map.IsNarrowStep(0, corner, exit), Is.True);
            var turn = map.GetWorldPosition(corner, 0);
            var end = map.GetWorldPosition(exit, 0);
            Assert.That(map.HasDirectWalkingRoute(0, turn, end), Is.True);
            Assert.That(map.HasDirectTeamRoute(0, turn, end, null), Is.False);
            Assert.That(map.AppendStairRoute(0, position, map.GetWorldPosition(exit, 0),
                scene.MaxWalkingStep, new List<Vector3>()), Is.True);
            Assert.That(map.TryFindRecovery(position, 0, scene.MaxWalkingStep,
                new HashSet<Vector2Int>(), _ => false, _ => false, out _, out var stuck), Is.False);
            Assert.That(stuck, Is.False);

            // Automatic displacement must stop at its radius even if every
            // nearby cell is blocked. Manual recovery may still search farther.
            bool BlockNearby(Vector3 candidate)
            {
                Assert.That(Vector3.Distance(position, candidate), Is.LessThanOrEqualTo(.2f));
                return true;
            }

            Assert.That(map.TryFindRecovery(position, 0, scene.MaxWalkingStep,
                new HashSet<Vector2Int>(), BlockNearby, _ => false, out _, out stuck,
                maxDistance: .2f), Is.False);
            Assert.That(stuck, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SettingsRecoveryAvoidsLargeActorsBeyondTheAdjacentCells()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            Vector3 outside = map.GetWorldPosition(new Vector2Int(-2, movement.GetTilePosition().y), 0);
            outside.y = player.Transform.Position.y;
            player.Transform.Position = outside;
            movement.RecoverStuckPlayer(scene);
            Vector3 landing = player.Transform.Position;
            Assert.That(landing, Is.Not.EqualTo(outside));

            var blocker = scene.GetAllActorGameEntities().Values.First(entity =>
                entity.GetComponent<ActorController>().IsActive &&
                entity.GetComponent<ActorController>().GetActor().Info.Type != Core.Contract.Enums.ActorType.MainActor &&
                !entity.GetComponent<ActorActionController>().AllowsActorOverlap &&
                entity.GetComponent<ActorActionController>().GetCollider() is { isTrigger: false });
            var npc = blocker.GetComponent<ActorMovementController>();
            npc.CancelMovement();
            npc.SetNavLayer(0);
            var other = blocker.GetComponent<ActorActionController>().GetCollider();
            other.radius = 1.5f;
            other.center = Vector3.up * other.center.y;
            blocker.Transform.Position = landing + Vector3.back * 1.2f;
            Physics.SyncTransforms();
            var capsule = player.GetComponent<ActorActionController>().GetCollider();
            bool OverlapsActor() => Physics.ComputePenetration(capsule, capsule.transform.position, capsule.transform.rotation,
                other, other.transform.position, other.transform.rotation, out _, out _);

            Assert.That(scene.GetAllActiveActorBlockingTilePositions(0, new[] { 0 }),
                Has.No.Member(map.GetTilePosition(landing, 0)));
            Assert.That(OverlapsActor(), Is.True, "The original landing overlaps the larger capsule.");
            movement.RecoverStuckPlayer(scene);
            Assert.That(player.Transform.Position, Is.EqualTo(landing), "An NPC alone must not authorize recovery.");

            player.Transform.Position = outside;
            movement.RecoverStuckPlayer(scene);
            Assert.That(player.Transform.Position, Is.Not.EqualTo(outside));
            Assert.That(OverlapsActor(), Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SettingsRecoveryOnlyRelocatesAStuckPlayer()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var menu = Get<MainMenu>();
            Vector3 safe = player.Transform.Position;
            var layer = map.GetLayer(0);
            Vector2Int start = map.GetTilePosition(safe, 0);
            var wall = Enumerable.Range(0, layer.Tiles.Length)
                .Where(i => layer.Tiles[i].DistanceToNearestObstacle == 1)
                .Select(i => new Vector2Int(i % layer.Width, i / layer.Width))
                .OrderBy(tile => (tile - start).sqrMagnitude).First();
            var stuck = map.GetWorldPosition(wall, 0);
            stuck.y = safe.y;
            menu.ShowMenu();
            Vector3 outside = map.GetWorldPosition(new Vector2Int(-2, start.y), 0);
            outside.y = safe.y;
            var progress = Get<GameSystems.Team.PlayerProgressManager>();
            progress.GetFieldPoison(0);
            var saved = progress.CaptureProgress();
            saved[0].SetFieldPoison(Core.Contract.Enums.ActorCombatStateType.PoisonEarth);
            saved[0].FieldPoisonCounter = 12;
            saved[0].FieldPoisonDistance = 800f;
            foreach (var position in new[] { safe, stuck, outside })
            {
                player.Transform.Position = position;
                saved[0].FieldPoisonLastPosition = position.ToGameBoxPosition();
                progress.RestoreProgress(saved);
                Call(menu, "ShowNativeSettings");
                ButtonFor("游戏").onClick.Invoke();
                ButtonFor("脱困：检查并脱困").onClick.Invoke();
                Assert.That(View().Title, Is.EqualTo("脱困"));
                var after = progress.CaptureProgress()[0];
                Assert.That(after.FieldPoisonLastPosition.HasValue, Is.EqualTo(position == safe));
                Assert.That(after.FieldPoisonDistance, Is.EqualTo(800f));
                Assert.That(after.FieldPoisonCounter, Is.EqualTo(12));
                if (position == safe)
                    Assert.That(player.Transform.Position, Is.EqualTo(safe));
                else
                    Assert.That(player.Transform.Position, Is.Not.EqualTo(position));
                Assert.That(map.TryGetTile(player.Transform.Position, 0, out var tile) && tile.IsWalkable(), Is.True);
            }
        }

        // PlayMode runs one case at a time. Static input helpers, including boot,
        // share its scope even before the game has registered an InputManager.
        private static FieldInputScope _activeFieldInput;

        [SetUp]
        public void BeginFieldInput()
        {
            FieldInputScope.Begin();
        }

        // Unity can abandon nested iterators without running their finally blocks.
        [TearDown]
        public void DisposeActiveFieldInput()
        {
            DisposeFieldInputUntil(null);
        }

        private static void DisposeFieldInputUntil(FieldInputScope parent)
        {
            while (_activeFieldInput != parent)
                _activeFieldInput.Dispose();
        }

        private static T CreateTestDevice<T>() where T : InputDevice =>
            _activeFieldInput.AddDevice<T>(makeActive: false);

        private sealed class FieldInputScope : System.IDisposable
        {
            private readonly FieldInputScope _parent = _activeFieldInput;
            private readonly InputDevice _previousDevice = ServiceLocator.GetExisting<InputManager>()?.GetLastActiveInputDevice();
            private readonly Gamepad _previousGamepad = Gamepad.current;
            private readonly Touchscreen _previousTouchscreen = Touchscreen.current;
            private readonly Keyboard _previousKeyboard = Keyboard.current;
            private readonly Mouse _previousMouse = Mouse.current;
            private readonly Pointer _previousPointer = Pointer.current;
            private readonly bool _previousCursorVisible = Cursor.visible;
            private readonly List<InputDevice> _temporaryDevices = new();

            private FieldInputScope()
            {
            }

            internal static FieldInputScope Begin() => _activeFieldInput = new FieldInputScope();

            internal T Own<T>(T device) where T : InputDevice
            {
                _temporaryDevices.Add(device);
                return device;
            }

            internal T AddDevice<T>(bool makeActive = true) where T : InputDevice
            {
                var device = Own(InputSystem.AddDevice<T>());
                if (makeActive)
                    Get<InputManager>().RecordActiveDevice(device);
                return device;
            }

            public void Dispose()
            {
                if (_activeFieldInput != this)
                    return;

                _activeFieldInput = _parent;
                foreach (var device in _temporaryDevices)
                {
                    if (device.added)
                        InputSystem.RemoveDevice(device);
                }

                ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(_previousDevice is { added: true } ? _previousDevice : null);
                // Removal can select a different device of the same type. Restore
                // the pointer last since Touchscreen.MakeCurrent also changes it.
                if (_previousKeyboard is { added: true } && Keyboard.current != _previousKeyboard)
                    _previousKeyboard.MakeCurrent();
                if (_previousGamepad is { added: true } && Gamepad.current != _previousGamepad)
                    _previousGamepad.MakeCurrent();
                if (_previousTouchscreen is { added: true } && Touchscreen.current != _previousTouchscreen)
                    _previousTouchscreen.MakeCurrent();
                if (_previousMouse is { added: true } && Mouse.current != _previousMouse)
                    _previousMouse.MakeCurrent();
                if (_previousPointer is { added: true } && Pointer.current != _previousPointer)
                    _previousPointer.MakeCurrent();
                Cursor.visible = _previousCursorVisible;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldInputRestoresMousePointerAndCursor()
        {
            yield return BootAndEnter();
            var input = Get<InputManager>();
            var mouse = CreateTestDevice<Mouse>();
            var keyboard = NaturalOpeningKeyboard();
            input.RecordActiveDevice(keyboard);
            Cursor.visible = true;
            var before = InputSystem.devices.ToArray();
            var parent = _activeFieldInput;
            using (FieldInputScope.Begin())
            {
                var pointer = CreateTestDevice<Mouse>();
                var pad = CreateTestDevice<Gamepad>();
                Assert.That(input.GetLastActiveInputDevice(), Is.SameAs(keyboard));
                input.RecordActiveDevice(pointer);
                input.RecordActiveDevice(pad);
                Assert.That(Cursor.visible, Is.False);
            }
            Assert.That(Pointer.current, Is.SameAs(mouse));
            Assert.That(Cursor.visible, Is.True);

            // Simulate an aborted iterator with two unclosed device scopes.
            FieldInputScope.Begin();
            CreateTestDevice<Keyboard>();
            FieldInputScope.Begin();
            var touch = CreateTestDevice<Touchscreen>();
            input.RecordActiveDevice(touch);
            Assert.That(Pointer.current, Is.SameAs(touch));
            DisposeFieldInputUntil(parent);
            Assert.That(InputSystem.devices.ToArray(), Is.EquivalentTo(before));
            Assert.That(_activeFieldInput, Is.SameAs(parent));
            Assert.That(input.GetLastActiveInputDevice(), Is.SameAs(keyboard));
            Assert.That(Mouse.current, Is.SameAs(mouse));
            Assert.That(Pointer.current, Is.SameAs(mouse));
            Assert.That(Cursor.visible, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelingPortraitHoldReleasesItsPressedVisual()
        {
            yield return BootAndEnter();
            _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var portrait = ((UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view")).MenuButton;
            portrait.OnPointerDown(new PointerEventData(EventSystem.current) { pointerId = 41 });
            Assert.That(Call(portrait, "IsPressed"), Is.True);
            portrait.CancelHold();
            Assert.That(Call(portrait, "IsPressed"), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RemovingTouchscreenReleasesFieldPointersWithoutActivatingThem()
        {
            yield return BootAndEnter();
            var screen = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            var joystick = view.Joystick;
            var interaction = view.InteractionArea;
            Assert.That(view.TouchVisible, Is.True);
            void Press(Touchscreen device, int id, float x) =>
                InputSystem.QueueStateEvent(device, new UnityEngine.InputSystem.LowLevel.TouchState
                {
                    touchId = id,
                    phase = UnityEngine.InputSystem.TouchPhase.Began,
                    position = new Vector2(Screen.width * x, Screen.height * .4f),
                });
            Press(screen, 41, .25f);
            Press(screen, 42, .75f);
            yield return null;
            Assert.That(joystick.HasCapture, Is.True);
            Assert.That(interaction.HasCapture, Is.True);
            InputSystem.RemoveDevice(screen);
            yield return null;
            Assert.That(Get<InputManager>().GetLastActiveInputDevice(), Is.Not.SameAs(screen));
            Assert.That(joystick.HasCapture, Is.False);
            Assert.That(interaction.HasCapture, Is.False);
            var replacement = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            Press(replacement, 43, .25f);
            Press(replacement, 44, .75f);
            yield return null;
            Assert.That(joystick.HasCapture, Is.True);
            Assert.That(interaction.HasCapture, Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator FieldJoystickFullDeflectionReachesThePaintedRing()
        {
            if (!Application.isBatchMode)
                yield return GameplayFeedbackFocusGameView();
            yield return BootAndEnter();
            var manager = Get<InputManager>();
            var previousDevice = manager.GetLastActiveInputDevice();
            using (var input = FieldInputScope.Begin())
            {
                input.AddDevice<Touchscreen>();
                yield return null;
                var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
                var joystick = view.Joystick;
                var surface = (RectTransform)Field(joystick, "_base");
                var handle = (RectTransform)Field(joystick, "_handle");
                var glow = (RectTransform)Field(joystick, "_glow");
                var trail = (RectTransform)Field(joystick, "_trail");
                var origin = new Vector2(Screen.width * .25f, Screen.height * .5f);
                var pointer = new PointerEventData(EventSystem.current) { pointerId = 5, position = origin };
                joystick.OnPointerDown(pointer);
                Assert.That(surface.gameObject.activeSelf, Is.True);
                float radius = surface.rect.width * 118f / 256f;
                var area = (RectTransform)joystick.transform;
                pointer.position = origin + Vector2.right * (18f * area.lossyScale.x);
                joystick.OnDrag(pointer);
                Assert.That(handle.anchoredPosition.x, Is.EqualTo(radius * .5f).Within(.01f));
                var stick = (InputControl<Vector2>)joystick.control;
                Assert.That(stick.ReadValue().x, Is.Positive, "The drag is available before the next input update.");
                foreach (Vector2 direction in new[] { Vector2.right, Vector2.up, new Vector2(3, 4).normalized })
                {
                    pointer.position = origin + direction * Screen.width;
                    joystick.OnDrag(pointer);
                    Assert.That(Vector2.Distance(handle.anchoredPosition, direction * radius), Is.LessThan(.01f));
                    Assert.That(glow.anchoredPosition, Is.EqualTo(handle.anchoredPosition));
                    Assert.That(trail.sizeDelta.y, Is.EqualTo(radius).Within(.01f));
                }
                if (!Application.isBatchMode && System.Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS") is { } folder)
                {
                    yield return new WaitForEndOfFrame();
                    Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
                    try
                    {
                        System.IO.Directory.CreateDirectory(folder);
                        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "joystick.png"), frame.EncodeToPNG());
                    }
                    finally
                    {
                        Object.Destroy(frame);
                    }
                }
                joystick.OnPointerUp(pointer);
                Assert.That(stick.ReadValue(), Is.EqualTo(Vector2.zero));
                Assert.That(handle.anchoredPosition, Is.EqualTo(Vector2.zero));
                Assert.That(trail.sizeDelta.y, Is.Zero);
                Assert.That(surface.gameObject.activeSelf, Is.False);
            }
            yield return NaturalOpeningInputUpdate();
            Assert.That(manager.GetLastActiveInputDevice(), Is.SameAs(previousDevice));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TeamTransitionCanWaitAndCancelAfterACompanionIsDestroyed()
        {
            yield return BootAndEnter();
            SceneStorageLoad("m02", "1");
            var team = Get<GameSystems.Team.TeamManager>();
            team.RestoreFormation(new Dictionary<int, int> { [0] = 0, [1] = 1 });
            team.Execute(new TeamOpenOnSceneChangeCommand());
            var transition = Field(team, "_sceneTransition");
            Assert.That(transition, Is.Not.Null);
            var movements = (List<(ActorMovementController, int)>)Field(transition, "Movements");
            var waiter = (Script.Waiter.WaitUntilCanceled)Field(transition, "Waiter");

            // Scene teardown can destroy the component before its lazy
            // GameEntity property has ever been read.
            var temporary = new GameObject("Unloaded companion");
            temporary.SetActive(false);
            var unloaded = temporary.AddComponent<ActorMovementController>();
            movements.Insert(0, (unloaded, 0));
            Object.DestroyImmediate(temporary);
            var poll = (IEnumerator)Call(team, "WaitForSceneTransition", transition);
            Assert.That(poll.MoveNext(), Is.True, "The remaining companion is still moving.");
            Call(team, "EndSceneTransition", true);
            Assert.That(waiter.ShouldWait(), Is.False);
            Assert.That(poll.MoveNext(), Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TeamOpenWalksFromOneEntryInRoleOrderAndClosesAgain()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("m22", "1");
            Vector3 origin = scene.GetTilemap().GetWorldPosition(new Vector2Int(59, 16), 0);
            Quaternion rotation = Quaternion.Euler(0, 45, 0);
            var offsets = new[]
            {
                new Vector2(21.59f, -37.31f), new Vector2(-42.37f, -32.08f), new Vector2(-25.69f, -73.67f),
            };
#elif PAL3A
            var scene = SceneStorageLoad("m02", "2");
            Vector3 origin = scene.GetTilemap().GetWorldPosition(new Vector2Int(27, 15), 0);
            Quaternion rotation = Quaternion.Euler(0, 90, 0);
            var offsets = new[]
            {
                new Vector2(45.59f, -67.31f), new Vector2(-18.37f, -62.08f), new Vector2(-1.69f, -103.67f),
            };
#endif
            Get<GameSystems.Team.TeamManager>().RestoreFormation(new Dictionary<int, int>
            {
                [3] = 0,
                [0] = 2,
                [2] = 3,
                [1] = 4,
            });
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            var leader = scene.GetActorGameEntity(0);
            var companions = new[] { 1, 2, 3 }.Select(id => scene.GetActorGameEntity(id)).ToArray();
            var movements = companions.Select(actor => actor.GetComponent<ActorMovementController>()).ToArray();
            var destinations = offsets.Select(p => rotation * new Vector3(p.x, 0, p.y) / 20f).ToArray();
            Vector3 rear = rotation * Vector3.back * .6f;
            leader.Transform.Position = origin;
            leader.Transform.Rotation = rotation;
            Pal3.Instance.Execute(new TeamOpenCommand());
            foreach (var actor in companions)
            {
                Assert.That(actor.GetComponent<ActorController>().IsActive, Is.True);
                Assert.That(Vector3.Distance(actor.Transform.Position, origin + rear), Is.LessThan(.001f));
            }

            yield return Wait(() => movements.All(m => !m.HasScriptedMovement), "team spread");
            for (int i = 0; i < companions.Length; i++)
            {
                Vector3 error = companions[i].Transform.Position - origin - destinations[i];
                error.y = 0;
                Assert.That(error.magnitude, Is.LessThan(.001f), $"role {i + 1}");
#if PAL3
                Assert.That(Vector3.Dot(companions[i].Transform.Forward, (rear - destinations[i]).normalized),
                    Is.GreaterThan(.999f), "Turn back along the original walk direction.");
#endif
            }

            Pal3.Instance.Execute(new TeamCloseCommand());
            yield return Wait(() => companions.All(actor => !actor.GetComponent<ActorController>().IsActive), "team close");
            Assert.That(movements.All(m => !m.HasScriptedMovement), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TeamOpenSeparatesCompanionsWhenTheWallBlocksTheirSlots()
        {
            yield return BootAndEnter();
#if PAL3
            yield return Check("q12", "q12", 52, 2, 0);
            yield return Check("m20", "5", 2, 1, 270);
#elif PAL3A
            yield return Check("m11", "4", 83, 118, 45);
            yield return Check("m11", "4", 88, 120, 0);
            yield return Check("q04", "n", 185, 5, 45);
#endif

            IEnumerator Check(string city, string room, int x, int y, int angle)
            {
                var scene = SceneStorageLoad(city, room);
                Get<GameSystems.Team.TeamManager>().RestoreFormation(new Dictionary<int, int>
                {
                    [3] = 0,
                    [0] = 2,
                    [2] = 3,
                    [1] = 4,
                });
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                var leader = scene.GetActorGameEntity(0);
                leader.Transform.Position = scene.GetTilemap().GetWorldPosition(new Vector2Int(x, y), 0);
                leader.Transform.Rotation = Quaternion.Euler(0, angle, 0);
                var actors = new[] { 1, 2, 3 }.Select(id => scene.GetActorGameEntity(id)).ToArray();
                Pal3.Instance.Execute(new TeamOpenCommand());
                yield return Wait(() => actors.All(a => !a.GetComponent<ActorMovementController>().HasScriptedMovement),
                    $"spread at {city}/{room}");

                var bodies = actors.Prepend(leader).Select(a => a.GetComponent<ActorActionController>().GetCollider()).ToArray();
                Assert.That(bodies, Has.None.Null);
                for (int i = 0; i < bodies.Length; i++)
                {
                    for (int j = i + 1; j < bodies.Length; j++)
                    {
                        var a = bodies[i];
                        var b = bodies[j];
                        Assert.That(Physics.ComputePenetration(a, a.transform.position, a.transform.rotation,
                            b, b.transform.position, b.transform.rotation, out _, out float depth), Is.False,
                            $"{city}/{room} roles {i} and {j} overlap by {depth}");
                    }
                }

                Pal3.Instance.Execute(new TeamCloseCommand());
                yield return Wait(() => actors.All(a => !a.GetComponent<ActorController>().IsActive),
                    $"close at {city}/{room}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TeamOpenKeepsCompanionsOnTheLeadersSideOfCliffsAndSwitches()
        {
            yield return BootAndEnter();
#if PAL3
            yield return Check("m22", "3", 68, 64, 180);
            yield return Check("m22", "3", 69, 62, 25);
            // This single low tile has no exit except a jump. Stay with the leader.
            yield return Check("m20", "1", 98, 39, 0, isolated: true);
            yield return Check("m15", "3", 19, 141, 120, 3);
            yield return Check("m15", "3", 24, 143, 295, 3);
            yield return Check("m15", "3", 24, 143, 305, 3);
#elif PAL3A
            yield return Check("m01", "2", 64, 21, 135);
            yield return Check("m01", "2", 27, 109, 0);
            yield return Check("m12", "1", 173, 32, 135);
#endif

            IEnumerator Check(string city, string room, int x, int y, int angle, int switchId = -1, bool isolated = false)
            {
                var scene = LoadMazeWithoutCombatNpcs(city, room);
                var map = scene.GetTilemap();
                Get<GameSystems.Team.TeamManager>().RestoreFormation(new Dictionary<int, int> { [0] = 2, [1] = 4 });
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                var leader = scene.GetActorGameEntity(0);
                var companion = scene.GetActorGameEntity(1);
                var movement = companion.GetComponent<ActorMovementController>();
                var start = new Vector2Int(x, y);
                leader.Transform.Position = map.GetWorldPosition(start, 0);
                leader.Transform.Rotation = Quaternion.Euler(0, angle, 0);
                Pal3.Instance.Execute(new TeamOpenCommand());
                var box = switchId < 0 ? null : scene.GetSceneObject(switchId).GetGameEntity().GetComponent<BoxCollider>();
                while (true)
                {
                    var position = companion.Transform.Position;
                    var ground = map.GetWorldPosition(movement.GetTilePosition(), 0);
                    Assert.That(Mathf.Abs(ground.y - position.y), Is.LessThanOrEqualTo(scene.MaxWalkingStep), city);
                    if (box != null)
                    {
                        position.y = box.bounds.center.y;
                        Assert.That(Vector3.Distance(position, box.ClosestPoint(position)), Is.GreaterThanOrEqualTo(.5f));
                    }
                    if (!movement.HasScriptedMovement)
                        break;
                    yield return null;
                }

                Assert.That(leader.Transform.Position, Is.EqualTo(map.GetWorldPosition(start, 0)), city);
                Assert.That(movement.GetTilePosition() == start, Is.EqualTo(isolated), city);
                Assert.That(map.TryGetTile(movement.GetTilePosition(), 0, out var tile) && tile.IsWalkable(), Is.True, city);
                Assert.That(companion.Transform.Position.y,
                    Is.EqualTo(map.GetWorldPosition(movement.GetTilePosition(), 0).y).Within(.01f), city);
                Pal3.Instance.Execute(new TeamCloseCommand());
                yield return Wait(() => !companion.GetComponent<ActorController>().IsActive, $"team close in {city}/{room}");
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator WujiHallTeamOpenKeepsCompanionsBehindJingTianUntilDialogue()
        {
            yield return BootAndEnter();
            Get<GameSystems.Team.TeamManager>().RestoreFormation(new Dictionary<int, int>
            {
                [3] = 0,
                [0] = 2,
                [2] = 3,
                [1] = 4,
            });
            Get<IUserVariableStore<ushort, int>>().Set(32768, 131001);
            var scene = SceneStorageLoad("q08", "hn01");
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(1503), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Wuji Hall entry");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 16, 13));

            var leader = scene.GetActorGameEntity(0);
            var companions = new[] { 1, 2, 3 }.Select(id => scene.GetActorGameEntity(id)).ToArray();
            var dialogue = (CanvasGroup)Field(Get<GameSystems.Dialogue.DialogueManager>(), "_dialogueCanvasGroup");
            Assert.That(scripts.AddScript(1045), Is.True);
            yield return Wait(() =>
            {
                foreach (var actor in companions)
                {
                    if (actor.GetComponent<ActorController>().IsActive)
                    {
                        Vector3 delta = actor.Transform.Position - leader.Transform.Position;
                        Assert.That(Vector3.Dot(delta, leader.Transform.Forward), Is.LessThan(0f),
                            "A companion crossed in front of Jing Tian on the way to the dialogue.");
                    }
                }
                return dialogue.alpha > .9f;
            }, "Chang Qing greets Xue Jian");

            var targets = new[] { new Vector2Int(16, 8), new Vector2Int(19, 14), new Vector2Int(20, 9) };
            for (int i = 0; i < companions.Length; i++)
            {
                var movement = companions[i].GetComponent<ActorMovementController>();
                Assert.That(movement.GetTilePosition(), Is.EqualTo(targets[i]));
                Assert.That(movement.HasScriptedMovement, Is.False);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AnningVillageFlyingFollowerLeavesTheCornerExitOpen()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q07", "q07a");
            Get<GameSystems.Team.TeamManager>().RestoreFormation(new Dictionary<int, int>
            {
                [3] = 0,
                [0] = 2,
                [2] = 3,
                [1] = 4,
            });
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
            var leader = scene.GetActorGameEntity(0);
            Vector2Int corner = new(83, 2);
            leader.Transform.Position = scene.GetTilemap().GetWorldPosition(corner, 0);
            leader.Transform.Rotation = Quaternion.Euler(0, 315, 0);
            Pal3.Instance.Execute(new HuaYingSwitchBehaviourModeCommand(1));
            scene.GetActorGameEntity((int)Core.Contract.Enums.PlayerActorId.HuaYing).Transform.Position =
                scene.GetTilemap().GetWorldPosition(new Vector2Int(83, 4), 0) + Vector3.up * 2;
            Pal3.Instance.Execute(new TeamOpenCommand());
            var movers = new[] { 1, 2, 3 }.Select(id =>
                scene.GetActorGameEntity(id).GetComponent<ActorMovementController>()).ToArray();
            yield return Wait(() => movers.All(m => !m.HasScriptedMovement), "spread out of the corner");
            Assert.That(movers.Select(m => m.GetTilePosition()).Append(corner).Distinct().Count(), Is.EqualTo(4));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AnxiArrivalKeepsEntryScriptCompanions()
        {
            yield return BootAndEnter();
            var team = Get<GameSystems.Team.TeamManager>();
            team.RestoreFormation(new Dictionary<int, int> { [0] = 2, [1] = 4, [2] = 3, [3] = 0 });
            var variables = Get<IUserVariableStore<ushort, int>>();
            variables.Set(32768, 131100);
            variables.Set(32805, 0);
            variables.Set(32808, 0);
            Assert.That(Get<GameSystems.Inventory.InventoryManager>().TryAdd(6304, 1), Is.True);
            var scene = SceneStorageLoad("q16", "q16");
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(1501), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Anxi entry");
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 377, 82));
            AssertPlaced();
            Pal3.Instance.Execute(new TeamOpenOnSceneChangeCommand());
            yield return Wait(() => Field(team, "_sceneTransition") == null, "Anxi arrival");
            AssertPlaced();

            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            foreach (int id in new[] { 1, 2, 3 })
            {
                snapshot.Actors[id].Active = false;
                snapshot.Actors[id].X = snapshot.Actors[0].X;
                snapshot.Actors[id].Z = snapshot.Actors[0].Z;
            }

            bool restored = false;
            Call(saves, "RestoreWithRecovery", snapshot, (System.Action)(() => { }),
                (System.Action)(() => restored = true), (System.Func<GameSaveSnapshot>)null, false);
            yield return Wait(() => !saves.IsRestoring, "Anxi checkpoint");
            Assert.That(restored, Is.True);
            scene = Get<SceneManager>().GetCurrentScene();
            AssertPlaced();

            variables.Set(32805, 1);
            variables.Set(32808, 1);
            variables.Set(32768, 140200);
            scene = SceneStorageLoad("q16", "q16");
            Assert.That(scripts.AddScript(1501), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Anxi after the events");
            foreach (int id in new[] { 1, 2, 3 })
                Assert.That(scene.IsAnxiEventCompanion(id), Is.False);

            void AssertPlaced()
            {
                foreach (var (id, tile) in new[] { (1, new Vector2Int(266, 55)), (2, new Vector2Int(186, 245)), (3, new Vector2Int(28, 114)) })
                {
                    var entity = scene.GetActorGameEntity(id);
                    Assert.That(entity.GetComponent<ActorController>().IsActive, Is.True, $"actor {id}");
                    Assert.That(entity.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(tile));
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GuchengAltarKeepsBothCompanionsWhenCheckpointHidThem()
        {
            yield return BootAndEnter();
            var team = Get<GameSystems.Team.TeamManager>();
            team.AddActor(Core.Contract.Enums.PlayerActorId.LongKui);
            team.AddActor(Core.Contract.Enums.PlayerActorId.ZiXuan);
            Get<IUserVariableStore<ushort, int>>().Set(32768, 110600);
            SceneStorageLoad("q12", "n06");
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(120), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "leaving the town elder's house");
            AssertAltar();

            // Script 2044 opens the team before Q12's entry script places the companions.
            SceneStorageLoad("m19", "3");
            Assert.That(scripts.AddScript(2044), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "returning via Lingshan");
            AssertAltar();

            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            snapshot.Actors[2] = new SavedSceneActor { Active = false };
            snapshot.Actors[3] = new SavedSceneActor { Active = false };
            bool restored = false;
            Call(saves, "RestoreWithRecovery", snapshot, (System.Action)(() => { }),
                (System.Action)(() => restored = true), (System.Func<GameSaveSnapshot>)null, false);
            yield return Wait(() => !saves.IsRestoring, "altar checkpoint");
            Assert.That(restored, Is.True);
            AssertAltar();

            void AssertAltar()
            {
                var scene = Get<SceneManager>().GetCurrentScene();
                Assert.That(scene.GetSceneInfo().Is("q12", "q12"), Is.True);
                foreach (var (id, tile) in new[] { (2, new Vector2Int(239, 254)), (3, new Vector2Int(238, 243)) })
                {
                    var entity = scene.GetActorGameEntity(id);
                    Assert.That(entity.GetComponent<ActorController>().IsActive, Is.True, $"actor {id}");
                    Assert.That(entity.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(tile));
                    Assert.That(((Transform)entity.Transform.NativeObject).GetComponentsInChildren<Renderer>().Any(r => r.enabled), Is.True);
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AnimalSoundInteractionsKeepFacingAndWalkingAnimation()
        {
            yield return BootAndEnter();
            Get<IUserVariableStore<ushort, int>>().Set(32768, 110600);
            foreach (var (city, ids) in new[] { ("q11", new[] { 25, 26 }), ("q03", new[] { 38, 39 }), ("q07", new[] { 29 }) })
            {
                var scene = SceneStorageLoad(city, city);
                yield return null;
                foreach (int id in ids)
                {
                    var animal = scene.GetActorGameEntity(id);
                    var action = animal.GetComponent<ActorActionController>();
                    var rotation = animal.Transform.Rotation;
                    string previous = action.GetCurrentAction();
                    scene.GetActorGameEntity(0).Transform.Position = animal.Transform.Position + Vector3.left * 1.8f;
                    if (id == 26)
                    {
                        var movement = animal.GetComponent<ActorMovementController>();
                        Assert.That(movement.WaitForPointerTalk(animal.Transform.Position + Vector3.left * 6f), Is.True);
                        Assert.That(Quaternion.Angle(animal.Transform.Rotation, rotation), Is.LessThan(.1f));
                        movement.ResumeAfterPointerTalk();
                        Assert.That(action.GetCurrentAction(), Is.EqualTo(previous));
                    }

                    var interaction = (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithActorAsync", id, animal);
                    try
                    {
                        Assert.That(interaction.MoveNext(), Is.True);
                        Assert.That(Quaternion.Angle(animal.Transform.Rotation, rotation), Is.LessThan(.1f), $"{city} actor {id}");
                        Assert.That(action.GetCurrentAction(), Is.EqualTo(previous));
                        yield return interaction.Current;
                        Assert.That(interaction.MoveNext(), Is.False);
                    }
                    finally
                    {
                        (interaction as System.IDisposable)?.Dispose();
                    }
                }
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DeyangArrivalPreservesLongKuiAtTheWellAndRepairsHiddenSave()
        {
            yield return BootAndEnter();
            var story = Get<IUserVariableStore<ushort, int>>();
            Get<GameSystems.Team.TeamManager>().AddActor(Core.Contract.Enums.PlayerActorId.LongKui);
            story.Set(32768, 40400);
            story.Set(32781, 0);
            SceneStorageLoad("m08", "1b");
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(2018), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Jiudingshan arrival in Deyang");
            AssertWell();

            var saves = Get<SaveManager>();
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(snapshot.Actors[2].Script, Is.EqualTo(1253));
            snapshot.Actors[2] = new SavedSceneActor { Active = false, Script = 1253 };
            bool restored = false;
            Call(saves, "RestoreWithRecovery", snapshot, (System.Action)(() => { }),
                (System.Action)(() => restored = true), (System.Func<GameSaveSnapshot>)null, false);
            yield return Wait(() => !saves.IsRestoring, "Deyang checkpoint");
            Assert.That(restored, Is.True);
            AssertWell();

            void AssertWell()
            {
                var scene = Get<SceneManager>().GetCurrentScene();
                Assert.That(scene.GetSceneInfo().Is("q06", "q06"), Is.True);
                Assert.That(scene.GetActorGameEntity(13).GetComponent<ActorController>().IsActive, Is.True);
                var actor = scene.GetActorGameEntity(2);
                Assert.That(actor.GetComponent<ActorController>().IsActive, Is.True);
                Assert.That(actor.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(new Vector2Int(24, 125)));
                Assert.That(((Transform)actor.Transform.NativeObject).GetComponentsInChildren<Renderer>().Any(r => r.enabled), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeizhouFlyingActorShowsHeartAboveItsBody()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q09", "ca");
            Pal3.Instance.Execute(new ActorActivateCommand(11, 1));
            yield return null;
            var actor = scene.GetActorGameEntity(11).GetComponent<ActorActionController>();
            Bounds bounds = actor.GetMeshBounds();
            Assert.That(bounds.min.y, Is.GreaterThan(0f));
            actor.Execute(new ActorShowEmojiCommand(11, 6));
            yield return null;
            yield return null;
            var overlay = Get<global::Pal3.Game.Camera.CameraManager>().SceneOverlay;
            var heart = (UnityEngine.UIElements.Image)overlay[0];
            var camera = UnityEngine.Camera.main;
            Vector2 expected = camera.WorldToScreenPoint(actor.transform.TransformPoint(Vector3.up * bounds.max.y));
            Assert.That(heart.visible, Is.True);
            Assert.That(Vector2.Distance(new Vector2(heart.worldBound.center.x, Screen.height - heart.worldBound.yMax), expected), Is.LessThan(1f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NvwaTempleCaptionFitsVisibleColumnsWithoutScalingItsTransparentMargin()
        {
            yield return BootAndEnter();
            var captions = Get<GameSystems.Caption.CaptionRenderer>();
            try
            {
                captions.Execute(new UIDisplayCaptionCommand("10D", 15));
                yield return null;
                Canvas.ForceUpdateCanvases();
                var page = (GameObject)Field(captions, "_page");
                var columns = page.GetComponentsInChildren<UnityEngine.UI.RawImage>();
                Assert.That(columns.Length, Is.EqualTo(16));
                var first = columns[0];
                var last = columns[15];
                var bounds = (RectTransform)page.transform;
                // Exercise both limits of FitInParent without resizing the Game view.
                foreach (var size in new[] { bounds.rect.size, new Vector2(1024, 768), new Vector2(3840, 1080) })
                {
                    bounds.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
                    bounds.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
                    Canvas.ForceUpdateCanvases();
                    float expectedWidth = Mathf.Min(size.x / 16f, size.y * 42f / 256f);
                    Assert.That(first.rectTransform.rect.width, Is.EqualTo(expectedWidth).Within(.01f), $"10D at {size}");
                }

                Assert.That(first.uvRect.xMax, Is.EqualTo(1f).Within(.0001f));
                Assert.That(last.uvRect.xMin, Is.EqualTo(1f - 16f * 42f / 1024f).Within(.0001f));
                Assert.That(first.rectTransform.anchorMax.x, Is.EqualTo(1f));
                Assert.That(last.rectTransform.anchorMin.x, Is.EqualTo(0f).Within(.0001f));
            }
            finally
            {
                captions.Execute(new ResetGameStateCommand());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpTapCanLandOnTheAdjacentM01Tile()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "2");
            var map = scene.GetTilemap();
            var start = map.GetWorldPosition(new Vector2Int(64, 113), 0);
            var near = map.GetWorldPosition(new Vector2Int(64, 114), 0);
            var aimed = PlayerGamePlayManager.FindJumpLanding(scene, 0, start, Vector3.forward, near);
            Assert.That(aimed.layer, Is.Zero);
            Assert.That(aimed.position, Is.EqualTo(near));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpTapJustBeyondTheFarBankTriggerCanWalkBackToJumpAgain()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m01", "1");
            var map = scene.GetTilemap();
            var start = map.GetWorldPosition(new Vector2Int(240, 114), 0);
            var edge = new Vector2Int(240, 123);
            var target = new Vector2Int(240, 124);
            var landing = map.GetWorldPosition(target, 0);
            Assert.That(scene.IsPositionInsideJumpableArea(0, target), Is.False);
            Assert.That(scene.IsPositionInsideJumpableArea(0, edge), Is.True);
            Assert.That(map.HasDirectWalkingRoute(0, landing, start), Is.False);
            Assert.That(map.HasDirectWalkingRoute(0, landing, map.GetWorldPosition(edge, 0)), Is.True);
            Assert.That(PlayerGamePlayManager.FindJumpLanding(scene, 0, start, Vector3.forward, landing).position,
                Is.EqualTo(landing));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpPrefersFirstBankAcrossTheGapUnlessAimingAtThisBank()
        {
            yield return BootAndEnter();
            foreach (var (city, x, y, farY) in new[] { ("m01", 240, 123, 114), ("m02", 324, 208, 197) })
            {
                var scene = SceneStorageLoad(city, "1");
                var map = scene.GetTilemap();
                var start = map.GetWorldPosition(new Vector2Int(x, y), 0);
                var near = map.GetWorldPosition(new Vector2Int(x, y - 2), 0);
                var aimed = PlayerGamePlayManager.FindJumpLanding(scene, 0, start, Vector3.back, near);
                Assert.That(aimed.position, Is.EqualTo(near));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
                var player = scene.GetActorGameEntity(0);
                player.Transform.Forward = Vector3.back;
                yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), city);
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land across gap");
                Assert.That(map.GetTilePosition(player.Transform.Position, 0), Is.EqualTo(new Vector2Int(x, farY)));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpSkipsNotchesConnectedToTheTakeoffBank()
        {
            yield return BootAndEnter();
            foreach (var (city, x, y) in new[] { ("m01", 134, 210), ("m20", 114, 165) })
            {
                var scene = SceneStorageLoad(city, "1");
                var map = scene.GetTilemap();
                var start = map.GetWorldPosition(new Vector2Int(x, y), 0);
                var target = map.GetWorldPosition(new Vector2Int(x - 12, y), 0);
                var aimed = PlayerGamePlayManager.FindJumpLanding(scene, 0, start, Vector3.right, target);
                Assert.That(aimed.position, Is.EqualTo(target), city);
                var forward = PlayerGamePlayManager.FindJumpLanding(scene, 0, start, Vector3.right);
                Assert.That(forward.layer, Is.Zero);
                Assert.That(map.GetTilePosition(forward.position, 0).x, Is.InRange(x - 13, x - 12), city);
                if (city == "m01")
                {
                    // The far lip has ground, but no room to stand on this ray.
                    var rim = map.GetWorldPosition(new Vector2Int(213, 110), 0);
                    var landing = PlayerGamePlayManager.FindJumpLanding(scene, 0, rim, Vector3.left);
                    Assert.That(map.TryGetTile(new Vector2Int(219, 110), 0, out var lip) && lip.HasGround(), Is.True);
                    Assert.That(lip.IsWalkable(), Is.False);
                    Assert.That(map.GetTilePosition(landing.position, 0), Is.EqualTo(new Vector2Int(216, 110)));

                    var takeoff = map.GetWorldPosition(new Vector2Int(217, 112), 0);
                    var farBank = map.GetWorldPosition(new Vector2Int(228, 112), 0);
                    var jump = PlayerGamePlayManager.FindJumpLanding(scene, 0, takeoff, Vector3.left, farBank);
                    Assert.That(jump.position, Is.EqualTo(farBank));
                }
                else
                {
                    // The path around this diagonal notch starts with a sideways step.
                    var corner = map.GetWorldPosition(new Vector2Int(88, 172), 0);
                    var across = map.GetWorldPosition(new Vector2Int(80, 180), 0);
                    Vector3 diagonal = (Vector3.right + Vector3.forward).normalized;
                    var landing = PlayerGamePlayManager.FindJumpLanding(scene, 0, corner, diagonal);
                    Assert.That(map.GetTilePosition(landing.position, 0), Is.EqualTo(new Vector2Int(80, 180)));
                    aimed = PlayerGamePlayManager.FindJumpLanding(scene, 0, corner, diagonal, across);
                    Assert.That(aimed.position, Is.EqualTo(across));
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpAvoidsTwoCellIslandAndCliffFoot()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var map = scene.GetTilemap();
            var start = map.GetWorldPosition(new Vector2Int(193, 182), 0);
            var bank = PlayerGamePlayManager.FindJumpLanding(scene, 0, start, Vector3.left);
            Assert.That(map.GetTilePosition(bank.position, 0).x, Is.Not.InRange(197, 198));

            scene = SceneStorageLoad("m10", "2");
            map = scene.GetTilemap();
            // Approach the upper bank from two different depths on the lower bank.
            foreach (var tile in new[] { new Vector2Int(14, 84), new Vector2Int(17, 84), new Vector2Int(17, 82) })
            {
                start = map.GetWorldPosition(tile, 1);
                bank = PlayerGamePlayManager.FindJumpLanding(scene, 1, start, Vector3.back);
                Assert.That(bank.layer, Is.EqualTo(1));
                Assert.That(map.GetTilePosition(bank.position, 1).y, Is.InRange(75, 78), tile.ToString());
            }
            // Column 18 has only wall margin above the cliff. A straight
            // jump stays on the lower bank. Aiming inward clears the gap.
            var upper = map.GetWorldPosition(new Vector2Int(17, 77), 1);
            foreach (int y in new[] { 84, 81 })
            {
                start = map.GetWorldPosition(new Vector2Int(18, y), 1);
                bank = PlayerGamePlayManager.FindJumpLanding(scene, 1, start, Vector3.back);
                Assert.That(bank.layer, Is.EqualTo(1));
                Assert.That(map.GetTilePosition(bank.position, 1), Is.EqualTo(new Vector2Int(18, y == 84 ? 82 : 81)));
                bank = PlayerGamePlayManager.FindJumpLanding(scene, 1, start, Vector3.back, upper);
                Assert.That(bank.position, Is.EqualTo(upper));
            }

            start = map.GetWorldPosition(new Vector2Int(18, 84), 1);
            var near = map.GetWorldPosition(new Vector2Int(18, 82), 1);
            var aimed = PlayerGamePlayManager.FindJumpLanding(scene, 1, start, Vector3.back, near);
            Assert.That(aimed.position, Is.EqualTo(near));
            bank = PlayerGamePlayManager.FindJumpLanding(scene, 1, map.GetWorldPosition(new Vector2Int(17, 76), 1), Vector3.forward);
            Assert.That(map.GetTilePosition(bank.position, 1).y, Is.InRange(80, 84));

            start = map.GetWorldPosition(new Vector2Int(15, 83), 1);
            var diagonal = Quaternion.Euler(0f, 202.5f, 0f) * Vector3.forward;
            bank = PlayerGamePlayManager.FindJumpLanding(scene, 1, start, diagonal);
            Assert.That(map.GetTilePosition(bank.position, 1).y, Is.InRange(75, 78));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelledHoldCannotChangeTheNextAnimation()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m10", "2");
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            var player = scene.GetActorGameEntity(0);
            var action = player.GetComponent<ActorActionController>();
            var model = player.GetComponent<Rendering.Renderer.Mv3ModelRenderer>();

            // Jing Tian's jump has a real hold event. Cancel it before that frame.
            action.PerformAction("c04", overwrite: true, loopCount: -2);
            Pal3.Instance.Execute(new ActorStopActionCommand(0));
            yield return null;
            yield return null;
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
            Assert.That(model.IsActionInHoldState(), Is.False, "The cancelled jump cannot hold the new idle.");

            var events = new List<string>();
            void RecordEvent(object sender, string name) => events.Add(name.ToLowerInvariant());
            model.AnimationEventTriggered += RecordEvent;
            action.PerformAction("c04", overwrite: true, loopCount: -2);
            // Cross both takeoff and hold in one update.
            model.SetAnimationTimeScale(1000f);
            yield return Wait(model.IsActionInHoldState, "jump reaches its hold frame");
            Assert.That(Field(model, "_lastGeometryTick"), Is.EqualTo(Field(model, "_heldAt")),
                "The held pose must reach the event tick even if the last update overshot it.");
            Pal3.Instance.Execute(new ActorStopActionCommand(0));
            Assert.That(model.IsActionInHoldState(), Is.False, "A hold can be resumed only once.");
            yield return Wait(() => action.CurrentActionLoopCount == -1, "resumed jump returns to idle");
            model.AnimationEventTriggered -= RecordEvent;
            Assert.That(events.Where(name => name is "holds" or "hold"), Is.EqualTo(new[] { "holds", "hold" }),
                "Resuming the tail must not replay takeoff or the hold.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpPauseInALongFrameKeepsTheLandingAnimation()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m10", "2");
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            var player = scene.GetActorGameEntity(0);
            var action = player.GetComponent<ActorActionController>();
            var model = player.GetComponent<Rendering.Renderer.Mv3ModelRenderer>();
            var waiter = new Script.Waiter.WaitUntilCanceled();
            int holds = 0;
            void Freeze(object sender, string name)
            {
                if (name.ToLowerInvariant() != "hold")
                    return;

                holds++;
                action.SetOwnedActionTimeScale(waiter, 0f);
            }

            model.AnimationEventTriggered += Freeze;
            action.PerformAction("c04", overwrite: true, loopCount: 1, waiter: waiter);
            action.SetOwnedActionTimeScale(waiter, 1000f);
            yield return Wait(() => holds > 0 || !waiter.ShouldWait(), "jump crosses the hold");
            yield return null;
            Assert.That(waiter.ShouldWait(), Is.True);
            Assert.That(Field(model, "_lastGeometryTick"), Is.EqualTo(6720u), "Jing Tian's c04 hold tick");
            action.SetOwnedActionTimeScale(waiter, 2f);
            yield return Wait(() => !waiter.ShouldWait(), "landing plays the remaining frames");
            model.AnimationEventTriggered -= Freeze;
            Assert.That(holds, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpGuTengLogConnectsBothBanksAndReturnsAfterReload()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var scene = LoadMazeWithoutCombatNpcs("m10", "2");
            var map = scene.GetTilemap();
            var log = new Vector2Int(90, 38);
            var bank = new Vector2Int(93, 38);
            Assert.That(scene.IsPositionInsideJumpableArea(1, bank, log), Is.True);
            Assert.That(scene.IsPositionInsideJumpableArea(0, bank), Is.False);
            Assert.That(scene.IsPositionInsideJumpableArea(1, new Vector2Int(76, 38)), Is.False);
            Assert.That(scene.IsPositionInsideJumpableArea(1, new Vector2Int(91, 40)), Is.False);
            Assert.That(scene.IsPositionInsideJumpableArea(1, new Vector2Int(64, 38), new Vector2Int(60, 38)), Is.True);
            Assert.That(scene.IsPositionInsideJumpableArea(1, bank, new Vector2Int(64, 38)), Is.False);
            Assert.That(map.HasDirectWalkingRoute(1, map.GetWorldPosition(log, 1), map.GetWorldPosition(bank, 1)), Is.False);

            for (int y = 37; y <= 39; y++)
            {
                var edge = map.GetWorldPosition(new Vector2Int(90, y), 1);
                var shore = map.GetWorldPosition(new Vector2Int(93, y), 1);
                Assert.That(PlayerGamePlayManager.FindJumpLanding(scene, 1, edge, Vector3.left, shore).position, Is.EqualTo(shore));
                Assert.That(PlayerGamePlayManager.FindJumpLanding(scene, 1, shore, Vector3.right, edge).position, Is.EqualTo(edge));
            }

            FaceFieldObject(scene, 23, log.x, log.y, 1);
            yield return Cross(Vector3.left, 93, 96);
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(99), Is.True);
            yield return ObjectMovementRestore99();
            scene = Get<SceneManager>().GetCurrentScene();
            yield return Cross(Vector3.right, 87, 90);

            bool CanJump() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea");
            Assert.That(CanJump(), Is.True);
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            FaceFieldObject(scene, 23, 76, 38, 1);
            yield return null;
            Assert.That(CanJump(), Is.False, "A scripted move off the log clears the prompt.");
            FaceFieldObject(scene, 23, log.x, log.y, 1);
            yield return null;
            Assert.That(CanJump(), Is.False, "Scripted movement cannot start a jump.");
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            yield return null;
            Assert.That(CanJump(), Is.True, "Returning control restores the prompt without taking a step.");

            scene.DeactivateSceneObject(37);
            Assert.That(CanJump(), Is.False, "Disabling the area releases its prompt.");
            Assert.That(scene.IsPositionInsideJumpableArea(1, bank, log), Is.False);
            scene.ActivateSceneObject(37);
            yield return null;
            Assert.That(CanJump(), Is.True, "Reactivating the area under a stationary player restores the prompt.");

            scene.DeactivateSceneObject(37);
            scene.ActivateSceneObject(37);
            // Input callbacks can run before the first field update after activation.
            scene.GetActorGameEntity(0).Transform.Forward = Vector3.left;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene),
                "The first interaction after reactivation must start a jump.");
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land after reactivation");
            Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetTilePosition().x,
                Is.InRange(93, 96));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay),
                "A stale prompt must not allow jumping from another layer.");
            yield return null;
            Assert.That(CanJump(), Is.False, "Leaving the layer clears the prompt.");
            FaceFieldObject(scene, 23, log.x, log.y, 1);
            yield return Wait(CanJump, "return to log layer");
            FaceFieldObject(scene, 23, 76, 38, 1);
            yield return Wait(() => !CanJump(), "leave log end");

            IEnumerator Cross(Vector3 forward, int minX, int maxX)
            {
                var player = scene.GetActorGameEntity(0);
                player.Transform.Forward = forward;
                yield return Wait(CanJump, "log jump prompt");
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land on opposite bank");
                var movement = player.GetComponent<ActorMovementController>();
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Assert.That(movement.GetTilePosition().x, Is.InRange(minX, maxX));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator JumpAvoidsFalseFloorOnTheUpperRim()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m10", "2");
            var map = scene.GetTilemap();
            Vector3 At(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 1);

            // At row 75 the outer columns (14 and 18) are wall margins.
            // Keep all five targets, but take off from the walkable interior.
            for (int x = 14; x <= 18; x++)
            {
                var tap = At(x, 79);
                Assert.That(tap.y, Is.Zero);
                tap.y = At(x, 78).y;
                var result = PlayerGamePlayManager.FindJumpLanding(scene, 1, At(Mathf.Clamp(x, 15, 17), 75), Vector3.forward, tap);
                Assert.That(result.layer, Is.EqualTo(1));
                Assert.That(result.position.y, Is.GreaterThan(2f));
                Assert.That(map.GetTilePosition(result.position, 1).y, Is.InRange(77, 78));
            }

            // Counting the false floor as a bridge used to favor the near bank.
            var diagonal = Quaternion.Euler(0f, 325f, 0f) * Vector3.forward;
            var across = PlayerGamePlayManager.FindJumpLanding(scene, 1, At(15, 75), diagonal);
            Assert.That(across.layer, Is.EqualTo(1));
            Assert.That(map.GetTilePosition(across.position, 1), Is.EqualTo(new Vector2Int(18, 80)));

            // The adjacent notch on the lower bank must not shorten a valid tap.
            foreach (var (fromY, toY) in new[] { (76, 84), (77, 83), (77, 84), (78, 82), (78, 83) })
            {
                var target = At(17, toY);
                // Older saves can also start on the wall margin at x=18.
                // That diagonal crosses a second notch on the lower bank.
                foreach (int x in new[] { 17, 18 })
                {
                    var aimed = PlayerGamePlayManager.FindJumpLanding(scene, 1, At(x, fromY), Vector3.forward, target);
                    Assert.That(aimed.layer, Is.EqualTo(1));
                    Assert.That(aimed.position, Is.EqualTo(target), $"({x}, {fromY}) to (17, {toY})");
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgeJumpLeavesThePickupBehind()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m20", "3");
            FaceFieldObject(scene, 15, 137, 73);
            var player = scene.GetActorGameEntity(0);
            player.Transform.Forward = -player.Transform.Forward;
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "lava ledge");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(player.GetComponent<ActorActionController>().GetCurrentAction(), Is.EqualTo("c04"));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land");
            Assert.That(scene.GetSceneObject(15).IsActivated, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgeJumpAcrossTheGapLeavesThePickupToTheSide()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m20", "3");
            FaceFieldObject(scene, 15, 137, 73);
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "lava ledge");
            Assert.That(scene.GetSceneObject(15).IsActivated, Is.True);
            yield return JumpAcrossLavaGap(scene, () => NaturalOpeningKey(Key.Space));
            Assert.That(scene.GetSceneObject(15).IsActivated, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgeHiddenAntiqueDoesNotInterceptJump()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m20", "3");
            var antique = (CollectableObject)scene.GetSceneObject(18);
            Assert.That(antique.IsAvailableHiddenTreasure, Is.True);
            FaceFieldObject(scene, 18, 130, 86);
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "lower ledge");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorActionController>().GetCurrentAction(), Is.EqualTo("c04"));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land");
            Assert.That(antique.IsAvailableHiddenTreasure, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgeAllowsPickupThenJump()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m20", "3");
            FaceFieldObject(scene, 15, 137, 73);
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "lava ledge");

            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            int before = inventory.GetTotalMoney();
            Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = true });
            yield return Wait(() => !scene.GetSceneObject(15).IsActivated, "money collected");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before + 3650));
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorActionController>().GetCurrentAction(), Is.EqualTo("c04"));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before + 3650));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleyTouchOrbitUsesDisplacementAcrossFrameRates()
        {
            yield return BootAndEnter();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var touch = CreateTestDevice<Touchscreen>();
            float oldDelta = Time.captureDeltaTime;
            try
            {
                foreach (string room in new[] { "3", "4" })
                {
                    SceneStorageLoad("m22", room);
                    Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(0));
                    Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(touch));
                    var point = new Vector2(Screen.width * .6f, Screen.height * .5f);
                    foreach (int rate in new[] { 30, 60, 120 })
                    {
                        Time.captureDeltaTime = 1f / rate;
                        yield return null;
                        Vector3 before = GetCameraOffset(camera);
                        yield return DragTouchDuringClimb(touch, 1, point, 20f, 3);
                        float angle = SignedHorizontalAngleDelta(before, GetCameraOffset(camera));
                        Assert.That(angle, Is.EqualTo(10f * Get<Settings.GameSettings>().CameraRotationSpeed)
                            .Within(.1f), $"M22/{room} at {rate} Hz");
                    }
                }
            }
            finally
            {
                Time.captureDeltaTime = oldDelta;
                InputSystem.RemoveDevice(touch);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleySlideRejectsStepsFromBothBanks()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m22", "4");
            var map = scene.GetTilemap();
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            foreach (var (x, y, tx) in new[] { (203, 82, 200), (190, 87, 194) })
            {
                Vector3 start = map.GetWorldPosition(new Vector2Int(x, y), 0);
                Vector3 target = map.GetWorldPosition(new Vector2Int(tx, y), 0);
                Assert.That(map.TryGetTile(start, 0, out var bank) && bank.IsWalkable(), Is.True);
                Assert.That(map.TryGetTile(target, 1, out var slide) && slide.IsWalkable(), Is.True);
                actor.Transform.Position = start;
                movement.MoveTowards(target, Core.Contract.Enums.MovementMode.Run, false, .6f, 1f);
                Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                Assert.That(actor.Transform.Position, Is.EqualTo(start));

                movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [1] = (target, false) }, true);
                yield return null;
                yield return Wait(() => !movement.IsMovementInProgress(), "pointer route blocked at bank");
                Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                Assert.That(map.GetTilePosition(actor.Transform.Position, 0), Is.EqualTo(new Vector2Int(x, y)));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleyCannotCrossHigherUpTheWesternSlide()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m22", "4");
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();
            foreach (var (x, direction) in new[] { (211, Vector3.right), (199, Vector3.left) })
            {
                foreach (int rate in new[] { 15, 30, 60 })
                {
                    var start = map.GetWorldPosition(new Vector2Int(x, 97), 0);
                    actor.Transform.Position = start;
                    for (int step = 0; step < rate; step++)
                    {
                        movement.MoveTowards(actor.Transform.Position + direction, Core.Contract.Enums.MovementMode.Run,
                            false, 10f / rate, 1f);
                        Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                    }
                    Assert.That(Vector3.Distance(start, actor.Transform.Position), Is.LessThan(1.3f));
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleyWesternSlideExitCannotBeUsedToCrossToTheOtherBank()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m22", "4");
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();

            void WalkTo(int layer, int x, int y)
            {
                Vector3 target = map.GetWorldPosition(new Vector2Int(x, y), layer);
                for (int i = 0; i < 100; i++)
                {
                    Vector3 previous = actor.Transform.Position;
                    movement.MoveTowards(target, Core.Contract.Enums.MovementMode.Run, false, .1f, 1f);
                    if (actor.Transform.Position == previous)
                        break;
                }
            }

            // The exit portal allows walking back onto slide 3. Its bend
            // approaches the opposite bank before the automatic return trigger.
            actor.Transform.Position = map.GetWorldPosition(new Vector2Int(172, 75), 0);
            WalkTo(1, 137, 4);
            WalkTo(1, 144, 4);
            WalkTo(1, 144, 6);
            WalkTo(1, 148, 6);
            WalkTo(1, 151, 8);
            WalkTo(1, 154, 8);
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
            Assert.That(map.GetTilePosition(actor.Transform.Position, 1), Is.EqualTo(new Vector2Int(154, 8)));
            WalkTo(0, 191, 76);
            Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1), "Walked off the side of slide 3");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleyLongRunningStepMustPassThroughTheGroundExit()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m22", "4");
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var map = scene.GetTilemap();

            // A long step from the former expanded border cannot change layers.
            // From the actual exit it must arrive at the matching tile, never beyond it.
            foreach (var (x, y, tx, ty, allowed) in new[]
            {
                (139, 2, 180, 71, false),
                (139, 4, 170, 75, false),
                (138, 4, 170, 75, true),
                (104, 120, 140, 196, false),
                (104, 121, 140, 196, true)
            })
            {
                movement.SetNavLayer(1);
                actor.Transform.Position = map.GetWorldPosition(new Vector2Int(x, y), 1);
                Vector3 target = map.GetWorldPosition(new Vector2Int(tx, ty), 0);
                Assert.That(map.IsPositionInsidePortalArea(actor.Transform.Position, 1), Is.EqualTo(allowed));
                movement.MoveTowards(target, Core.Contract.Enums.MovementMode.Run, false, 10f / 3f, 1f);
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(allowed ? 0 : 1), $"({x},{y}) to ({tx},{ty})");
                if (allowed)
                    Assert.That(map.IsPositionInsidePortalArea(actor.Transform.Position, 0), Is.True);
            }

            movement.SetNavLayer(0);
            actor.Transform.Position = map.GetWorldPosition(new Vector2Int(180, 71), 0);
            var portal = map.GetWorldPosition(new Vector2Int(139, 2), 1);
            movement.MoveTowards(portal, Core.Contract.Enums.MovementMode.Run, false, 10f / 3f, 1f);
            Assert.That(movement.GetCurrentLayerIndex(), Is.Zero, "Entered slide 3 from the wrong bank");
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(180, 71)));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleyWesternSlideCompletesItsAuthoredRoute()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m22", "4");
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            foreach (var (x, y, endX, endY, bankX, bankY) in new[] { (32, 86, 139, 4, 172, 75), (257, 100, 104, 120, 140, 195) })
            {
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
                yield return Wait(() => movement.IsMovementInProgress(), "slide started");
                yield return Wait(() => !movement.IsMovementInProgress() &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "slide finished");
                var exit = scene.GetTilemap().GetTilePosition(actor.Transform.Position, 1);
                Assert.That(Vector2Int.Distance(exit, new Vector2Int(endX, endY)), Is.LessThanOrEqualTo(1f));

                var bank = new Vector2Int(bankX, bankY);
                Vector3 ground = scene.GetTilemap().GetWorldPosition(bank, 0);
                for (int i = 0; i < 40 && movement.GetTilePosition() != bank; i++)
                {
                    movement.MoveTowards(ground, Core.Contract.Enums.MovementMode.Run, false, .1f, 1f);
                }
                Assert.That(movement.GetCurrentLayerIndex(), Is.Zero);
                Assert.That(movement.GetTilePosition(), Is.EqualTo(bank));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleySnowballMovesAt15Hz() => CheckMovingSnowball(15);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleySnowballMovesAt30Hz() => CheckMovingSnowball(30);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleySnowballMovesAt60Hz() => CheckMovingSnowball(60);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleySnowballCanBeDodged() => CheckMovingSnowball(15, dodge: true);

        // Fresh scene state per rate because these are persistent one-shot traps.
        private IEnumerator CheckMovingSnowball(int rate, bool dodge = false)
        {
            yield return BootAndEnter();
            float savedDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / rate;
                var scene = SceneStorageLoad("m22", "3");
                var trap = scene.GetSceneObject(30);
                Assert.That(trap.IsActivated, Is.True);
                var body = trap.GetGameEntity();
                var player = scene.GetActorGameEntity(0);
                var map = scene.GetTilemap();
                var movement = player.GetComponent<ActorMovementController>();
                var approach = new Vector2Int(250, 24);
                Assert.That(map.TryGetTile(approach, 0, out var floor) && floor.IsWalkable(), Is.True);
                Assert.That(trap.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(approach.x, approach.y), Is.False);
                player.Transform.Position = map.GetWorldPosition(approach, 0);
                var target = map.GetWorldPosition(new Vector2Int(254, 24), 0);
                movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (target, false) }, true);
                var box = body.GetComponent<BoxCollider>();
                yield return Wait(() => box.enabled, "natural trigger");
                var progress = Get<GameSystems.Team.PlayerProgressManager>();
                int before = progress.GetCurrentAttributes(0)[0];
                var clock = Engine.Services.GameTimeProvider.Instance;
                double started = clock.TimeSinceStartup;
                yield return Wait(() => clock.TimeSinceStartup - started >= (dodge ? .55 : 1.05), "approaching impact");
                Vector3 atRest = player.Transform.Position;
                var exit = map.GetWorldPosition(new Vector2Int(254, 29), 0);
                movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (exit, false) }, dodge);
                if (!dodge)
                {
                    yield return Wait(() => progress.GetCurrentAttributes(0)[0] < before || !trap.IsActivated, "moving hit");
                    Assert.That(trap.IsActivated, Is.True);
                    Assert.That(Vector3.Distance(player.Transform.Position, atRest), Is.GreaterThan(.1f));
                }
                yield return Wait(() => !trap.IsActivated, "impact completed");
                Assert.That(Vector3.Distance(player.Transform.Position, atRest), Is.GreaterThan(dodge ? 2f : .1f));
                Assert.That(clock.TimeSinceStartup - started, Is.InRange(1.25, 1.75), $"fall at {rate} Hz");
                int expected = dodge ? before : SceneDamageTrapController.RemainingHp(before, progress.GetMaximumAttributes(0)[0], 10);
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(expected));
            }
            finally
            {
                Time.captureDeltaTime = savedDelta;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IceValleySnowballSurvivesTheHitFrameAndDamagesOnlyOnce()
        {
            yield return BootAndEnter();
            var progress = Get<GameSystems.Team.PlayerProgressManager>();
            foreach (var (room, id) in new[] { ("3", 30), ("3", 32), ("4", 25) })
            {
                var scene = SceneStorageLoad("m22", room);
                var trap = scene.GetSceneObject(id);
                var body = trap.GetGameEntity();
                var map = scene.GetTilemap();
                var tile = map.GetTilePosition(body.Transform.Position, 0);
                scene.GetActorGameEntity(0).Transform.Position = map.GetWorldPosition(tile, 0);
                Physics.SyncTransforms();
                int before = progress.GetCurrentAttributes(0)[0];
                body.GetComponent<SceneDamageTrapController>().TryStart();
                yield return Wait(() => progress.GetCurrentAttributes(0)[0] < before, "snowball hit " + id);
                Assert.That(trap.IsActivated, Is.True);
                Assert.That(body.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
                Assert.That(body.GetComponent<BoxCollider>().enabled, Is.False);
                yield return Wait(() => !trap.IsActivated, "snowball retired " + id);
                Assert.That(progress.GetCurrentAttributes(0)[0], Is.EqualTo(
                    SceneDamageTrapController.RemainingHp(before, progress.GetMaximumAttributes(0)[0], 10)));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgePickupRequiresFacingInsideTheForwardHalfPlane()
        {
            foreach (int tile in new[] { 137, 143 })
            {
                foreach (int degrees in new[] { 89, 90, 91 })
                {
                    yield return BootAndEnter();
                    using var input = FieldInputScope.Begin();
                    var scene = SceneStorageLoad("m20", "3");
                    FaceFieldObject(scene, 15, tile, 73);
                    var player = scene.GetActorGameEntity(0);
                    var target = scene.GetSceneObject(15);
                    var toward = target.GetGameEntity().Transform.Position - player.Transform.Position;
                    toward.y = 0f;
                    float radians = degrees * Mathf.Deg2Rad;
                    player.Transform.Forward = degrees == 90 ? Vector3.back :
                        toward.normalized * Mathf.Cos(radians) + Vector3.back * Mathf.Sin(radians);
                    yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "jump area");
                    var inventory = Get<GameSystems.Inventory.InventoryManager>();
                    int before = inventory.GetTotalMoney();
                    Assert.That(target.IsActivated, Is.True);
                    float actual = Vector3.Angle(toward, player.Transform.Forward);
                    Assert.That(actual, Is.EqualTo(degrees).Within(.01f));
                    yield return NaturalOpeningKey(Key.Space);
                    bool jumped = player.GetComponent<ActorActionController>().GetCurrentAction() == "c04";
                    Assert.That(jumped, Is.EqualTo(degrees >= 90));
                    Assert.That(target.IsActivated, Is.EqualTo(degrees >= 90));
                    Assert.That(inventory.GetTotalMoney() - before, Is.EqualTo(degrees < 90 ? 3650 : 0));
                    yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land");
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgeAllowsPickupThenJumpWithKeyboard()
        {
            yield return BootAndEnter();
            yield return LavaLedgePickupThenJump(() => NaturalOpeningKey(Key.Space));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgeAllowsPickupThenJumpWithGamepad()
        {
            yield return BootAndEnter();
            _activeFieldInput.AddDevice<Gamepad>();
            yield return LavaLedgePickupThenJump(NpcPointerGamepadConfirm);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LavaLedgeAllowsPickupThenJumpWithTouch()
        {
            yield return BootAndEnter();
            _activeFieldInput.AddDevice<Touchscreen>();
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            yield return LavaLedgePickupThenJump(() => ActivatePointer((RectTransform)view.InteractionArea.transform, "touch"));
        }

        private static IEnumerator LavaLedgePickupThenJump(System.Func<IEnumerator> interact)
        {
            var scene = SceneStorageLoad("m20", "3");
            FaceFieldObject(scene, 15, 137, 73);
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "lava ledge");

            var inventory = Get<GameSystems.Inventory.InventoryManager>();
            int before = inventory.GetTotalMoney();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Assert.That(scene.GetSceneObject(15).IsActivated, Is.True);
            yield return interact();
            Assert.That(scene.GetSceneObject(15).IsActivated, Is.False, "First interaction should collect the money instead of jumping.");
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before + 3650));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(137, 73)));

            yield return JumpAcrossLavaGap(scene, interact);
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before + 3650));
        }

        private static IEnumerator JumpAcrossLavaGap(GameScene scene, System.Func<IEnumerator> interact)
        {
            // Aim over the gap at the lower bank. An in-place jump also plays c04.
            var player = scene.GetActorGameEntity(0);
            player.Transform.Forward = Vector3.back;
            yield return interact();
            Assert.That(player.GetComponent<ActorActionController>().GetCurrentAction(), Is.EqualTo("c04"));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "land");
            Assert.That(player.GetComponent<ActorMovementController>().GetTilePosition(), Is.EqualTo(new Vector2Int(137, 67)));
        }

        private static void FaceFieldObject(GameScene scene, int id, int x, int y, int layer = 0)
        {
            var player = scene.GetActorGameEntity(0);
            var target = scene.GetSceneObject(id).GetGameEntity().Transform.Position;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
            player.Transform.LookAt(new Vector3(target.x, player.Transform.Position.y, target.z));
            player.GetComponent<ActorActionController>().PerformAction("c01");
            Physics.SyncTransforms();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BishanSluiceRequiresTheUpperBank()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m01", "1");
            var sluice = (SwitchObject)scene.GetSceneObject(9);
            var water = scene.GetSceneObject(30);
            foreach (var lower in new[] { new Vector2Int(182, 158), new Vector2Int(183, 159) })
            {
                FaceFieldObject(scene, 9, lower.x, lower.y);
                yield return null;
                Assert.That(scene.GetActorGameEntity(0).Transform.Position.y,
                    Is.LessThan(sluice.GetGameEntity().Transform.Position.y - 4f));
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return null;
                Assert.That(sluice.ObjectInfo.Times, Is.EqualTo(1));
                Assert.That(water.IsActivated, Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            FaceFieldObject(scene, 9, 190, 159);
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => !water.IsActivated, "upper-bank sluice runs water release script 500");
            Assert.That(sluice.ObjectInfo.Times, Is.Zero);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TangKitchenExitIncludesTheInnerThresholdOnly()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q05", "n07");
            var exit = scene.GetSceneObject(1);
            Assert.That(exit.ObjectInfo.ScriptId, Is.EqualTo(514));
            var trigger = exit.GetGameEntity().GetComponent<TilemapTriggerController>();
            int entered = 0;
            trigger.OnPlayerActorEntered += (_, _) => entered++;
            // Approach from inside so only the transfer delay can block entry.
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(19, 13, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 0, false));
            Assert.That(entered, Is.Zero, "scene transfer grace period");
            yield return new WaitForSecondsRealtime(1.1f);
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(19, 13, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 10, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 0, true));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 1, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 14, 0, false));
            Assert.That(entered, Is.Zero, "spawn, jamb, scripted movement and other floors");
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(19, 13, 0, false));
            trigger.Execute(new PlayerActorTilePositionUpdatedNotification(20, 13, 0, false));
            Assert.That(entered, Is.EqualTo(1));
            yield return Wait(() => Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().SceneName == "q05",
                "return to Tang Manor via script 514");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ShushanBedDoesNotStealLongKuiDialogue()
        {
            yield return CheckShushanBedInteraction(faceLongKui: true);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ShushanBedRemainsUsableWithLongKuiToTheSide()
        {
            yield return CheckShushanBedInteraction(faceLongKui: false);
        }

        private static IEnumerator CheckShushanBedInteraction(bool faceLongKui)
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q08", "qn08");
            var bed = scene.GetSceneObject(4);
            Assert.That(bed.ObjectInfo.ScriptId, Is.EqualTo(1416));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 8, 11));
            Pal3.Instance.Execute(new ActorActivateCommand(2, 1));
            Pal3.Instance.Execute(new ActorSetScriptCommand(2, 1005));
            FaceFieldObject(scene, 4, 11, 15);
            var player = scene.GetActorGameEntity(0);
            var speaker = scene.GetActorGameEntity(2);
            var direction = speaker.Transform.Position - player.Transform.Position;
            if (!faceLongKui)
                direction = Quaternion.AngleAxis(60f, Vector3.up) * direction;
            player.Transform.LookAt(player.Transform.Position + direction);
            yield return null;
            var running = (List<PalScriptRunner>)Field(Get<ScriptManager>(), "_runningScripts");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => running.Any(r => r.ScriptId is 1005 or 1416), "interaction near Shushan bed");
            Assert.That(running.Any(r => r.ScriptId == 1005), Is.EqualTo(faceLongKui));
            Assert.That(running.Any(r => r.ScriptId == 1416), Is.EqualTo(!faceLongKui));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator BinhuaFullMedicineStackLeavesPickupAvailableUntilThereIsRoom()
        {
            yield return BootAndEnter();
            var bag = Get<GameSystems.Inventory.InventoryManager>();
            var player = Get<PlayerGamePlayManager>();
            var pickup = SceneStorageLoad("q02", "n06a").GetSceneObject(3);
            int id = pickup.ObjectInfo.Parameters[0];
            Assert.That(bag.TryAdd(id, 99), Is.True);
            yield return (IEnumerator)Call(player, "InteractWithSceneObjectAsync", pickup, true);
            yield return null;

            Assert.That(bag.GetQuantity(id), Is.EqualTo(99));
            Assert.That(pickup.IsActivated, Is.True);
            var native = Field(Get<UI.InformationManager>(), "_nativeInformation");
            var root = (RectTransform)Field(native, "_root");
            Assert.That(root.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Any(text =>
                text.name == "Head message" && text.text.Contains("冰蟾子已达持有上限")), Is.True);

            SceneStorageLoad("q02", "q02");
            pickup = SceneStorageLoad("q02", "n06a").GetSceneObject(3);
            Assert.That(pickup.IsActivated, Is.True);
            Assert.That(bag.TryTake(id, 1), Is.True);
            yield return (IEnumerator)Call(player, "InteractWithSceneObjectAsync", pickup, true);
            yield return null;
            Assert.That(bag.GetQuantity(id), Is.EqualTo(99));
            Assert.That(pickup.IsActivated, Is.False);
            Assert.That(root.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Any(text =>
                text.name == "Head message" && text.text.Contains("得到冰蟾子")), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FullMedicineChestCanBeRetriedOnFootAndReportsBoatContactOnce()
        {
            yield return BootAndEnter();
            var bag = Get<GameSystems.Inventory.InventoryManager>();
            var player = Get<PlayerGamePlayManager>();
            var chest = (ChestObject)SceneStorageLoad("m02", "1").GetSceneObject(42);
            int item = chest.ObjectInfo.Parameters[0];
            Assert.That(bag.TryAdd(item, 99), Is.True);
            yield return (IEnumerator)Call(player, "InteractWithSceneObjectAsync", chest, true);
            yield return null;
            var native = Field(Get<UI.InformationManager>(), "_nativeInformation");
            var root = (RectTransform)Field(native, "_root");
            Assert.That(bag.TryGetItemInfo(item, out var medicine), Is.True);
            Assert.That(root.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Any(text =>
                text.name == "Head message" && text.text.Contains(medicine.Name + "已达持有上限")), Is.True);
            Assert.That(chest.CanCollectReward, Is.True);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));

            Assert.That(bag.TryTake(item, 1), Is.True);
            yield return (IEnumerator)Call(player, "InteractWithSceneObjectAsync", chest, true);
            Assert.That(chest.RewardCollected, Is.True);
            Assert.That(bag.GetQuantity(item), Is.EqualTo(99));

            var riverChest = (ChestObject)SceneStorageLoad("m04", "2").GetSceneObject(1);
            int herb = riverChest.ObjectInfo.Parameters[0];
            Assert.That(bag.TryAdd(herb, 99), Is.True);
            riverChest.CollectSmallChest();
            riverChest.CollectSmallChest();
            yield return null;
            Assert.That(riverChest.RewardCollected, Is.True);
            Assert.That(bag.GetQuantity(herb), Is.EqualTo(99));
            root = (RectTransform)Field(native, "_root");
            Assert.That(root.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Count(text =>
                text.name == "Head message" && text.text.Contains("止血草已达持有上限")), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PickupUsesTheActualFloorWhenTheSceneLayerIsWrong()
        {
            yield return BootAndEnter();
            var failures = new List<string>();
            foreach (var sample in new[]
            {
                // The line to (125, 54) passes exactly between a wall and open floor.
                (city: "m08", room: "1a", id: 37, layer: 1, x: 124, y: 52),
                (city: "m15", room: "c1", id: 8, layer: 1, x: 12, y: 105),
                (city: "m22", room: "4", id: 15, layer: 1, x: 228, y: 113),
                (city: "q08", room: "q08", id: 19, layer: 1, x: 156, y: 105),
                (city: "q08", room: "q08", id: 20, layer: 1, x: 326, y: 282),
                (city: "q08", room: "qn09", id: 1, layer: 0, x: 3, y: 16),
                (city: "q09", room: "fn05", id: 1, layer: 0, x: 5, y: 17),
            })
            {
                var scene = SceneStorageLoad(sample.city, sample.room);
                var item = (CollectableObject)scene.GetSceneObject(sample.id);
                var player = scene.GetActorGameEntity(0);
                string label = $"{sample.city}/{sample.room} #{sample.id}";
                Assert.That(item.ObjectInfo.LayerIndex, Is.Not.EqualTo(sample.layer), label);
                FaceFieldObject(scene, sample.id, sample.x, sample.y, sample.layer);
                yield return null;
                Assert.That(player.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(sample.layer), label);
                var center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
                Assert.That(item.IsDirectlyInteractable(Vector3.Distance(center, item.GetRendererBounds().ClosestPoint(center))),
                    Is.True, label);
                int id = item.ObjectInfo.Parameters[0];
                var inventory = Get<GameSystems.Inventory.InventoryManager>();
                int before = inventory.GetQuantity(id);
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return null;
                if (item.IsActivated || inventory.GetQuantity(id) != before + 1)
                    failures.Add(label);
            }
            Assert.That(failures, Is.Empty, "A nearby item on the player's floor must reach the inventory.");
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PickupBesideStairsCannotBeTakenFromTheFloorAbove()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q16", "n06");
            var item = (CollectableObject)scene.GetSceneObject(3);
            Assert.That(item.ObjectInfo.LayerIndex, Is.Zero);
            FaceFieldObject(scene, 3, 2, 17, 1);
            yield return null;
            var player = scene.GetActorGameEntity(0);
            Assert.That(player.GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.EqualTo(1));
            var center = player.GetComponent<ActorActionController>().GetRendererBounds().center;
            Assert.That(item.IsDirectlyInteractable(Vector3.Distance(center, item.GetRendererBounds().ClosestPoint(center))),
                Is.True, "Distance alone would let the player reach through the floor.");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return null;
            Assert.That(item.IsActivated, Is.True);

            FaceFieldObject(scene, 3, 36, 17);
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return null;
            Assert.That(item.IsActivated, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TowerSixPickupsStayOnTheirOwnAisle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m17", "5");
            foreach (var sample in new[]
            {
                (id: 14, across: new Vector2Int(43, 199), near: new Vector2Int(36, 194)),
                (id: 9, across: new Vector2Int(190, 33), near: new Vector2Int(196, 40)),
            })
            {
                var item = (CollectableObject)scene.GetSceneObject(sample.id);
                FaceFieldObject(scene, sample.id, sample.across.x, sample.across.y);
                yield return null;
                var center = scene.GetActorGameEntity(0).GetComponent<ActorActionController>().GetRendererBounds().center;
                Assert.That(item.IsDirectlyInteractable(Vector3.Distance(center, item.GetRendererBounds().ClosestPoint(center))),
                    Is.True, "The old bounds-only rule must accept the opposite aisle.");
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return null;
                Assert.That(item.IsActivated, Is.True);
                FaceFieldObject(scene, sample.id, sample.near.x, sample.near.y);
                yield return null;
                Pal3.Instance.Execute(new PlayerInteractionRequest());
                yield return Wait(() => !item.IsActivated, "same aisle pickup " + sample.id);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator JiudingSavingPointOpensAlongTheWalkableEdge()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m08", "1b");
            var manager = Get<PlayerGamePlayManager>();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            // The line to (70, 30) falls between floor (69, 29) and wall (70, 29).
            foreach (bool touch in new[] { false, true })
            {
                FaceFieldObject(scene, 24, 69, 28);
                yield return null;
                Assert.That(scene.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetTilePosition(),
                    Is.EqualTo(new Vector2Int(69, 28)));
                Pal3.Instance.Execute(new PlayerInteractionRequest { PreferNearbySavingPoint = touch });
                yield return null;
                yield return Wait(() => !manager.IsApproachingSavingPoint, "Jiuding saving point approach");
                Assert.That(menu.IsOpen, Is.True, touch ? "touch" : "ordinary interaction");
                Assert.That(saves.NativeSystemSaveEnabled, Is.True);
                menu.CloseServiceMenu();
                Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator DistantSavingPointCannotStartAnApproachThroughACorner()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m10", "2");
            FaceFieldObject(scene, 23, 70, 37, 1);
            yield return null;
            var player = scene.GetActorGameEntity(0);
            var point = (SavingPointObject)scene.GetSceneObject(23);
            var movement = player.GetComponent<ActorMovementController>();
            var target = point.GetGameEntity().Transform.Position;
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(70, 37)));
            Assert.That(SavingPointInteractionRules.CanSelect(player.Transform.Position, target,
                movement.GetCurrentLayerIndex(), point.ObjectInfo.LayerIndex, point.ObjectInfo.Times), Is.True);
            Assert.That(SavingPointInteractionRules.IsWithinFinalDistance(player.Transform.Position, target), Is.False);

            // From this side only the reverse trace clears the corner at (62, 41).
            StartSavingPointFixture(scene, point, player);
            Assert.That(Get<PlayerGamePlayManager>().IsApproachingSavingPoint, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TowerSixSavingPointRequiresAnOpenAisle()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m17", "5");
            FaceFieldObject(scene, 27, 23, 227);
            yield return null;
            var manager = Get<PlayerGamePlayManager>();
            var point = (SavingPointObject)scene.GetSceneObject(27);
            StartSavingPointFixture(scene, point, scene.GetActorGameEntity(0));
            Assert.That(manager.IsApproachingSavingPoint, Is.False);
            Assert.That(Get<MainMenu>().IsOpen, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            FaceFieldObject(scene, 27, 29, 221);
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => Get<MainMenu>().IsOpen, "same aisle saving point");
            Get<MainMenu>().CloseServiceMenu();
        }
#endif
    }
}
