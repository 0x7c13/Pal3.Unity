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
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Sce;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Renderer;
    using Engine.Services;
    using GamePlay;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    // WORKSPACE ONLY. Requires EntryPoseAdapterDraft-v4 success/epoch guards.
    // Three whole UnityTests; internal phase/direction legs are not extra cases.
    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShaoyangJumpPreservesDirectionAndAvoidsTheIsolatedCell()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var encounter = new GhostSpecialEncounterIsolation();
            var scene = SceneStorageLoad("m16", "1");
            var map = scene.GetTilemap();
            Vector3 At(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);

            // The old row 287 is the wall margin. Jump along the first
            // usable row and reject a tap into the reserved row.
            Assert.That(map.TryGetTile(At(283, 287), 0, out var rim) && rim.DistanceToNearestObstacle == 1, Is.True);
            var along = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(281, 288), Vector3.left);
            var alongTile = map.GetTilePosition(along.position, 0);
            Assert.That(alongTile.y, Is.EqualTo(288));
            Assert.That(alongTile.x, Is.EqualTo(283));
            var aimed = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(281, 288), Vector3.left, At(286, 288));
            Assert.That(aimed.position, Is.EqualTo(At(286, 288)));
            var near = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(283, 289), Vector3.back, At(283, 287));
            Assert.That(near.position, Is.EqualTo(At(283, 289)));
            var shortTap = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(283, 288), Vector3.back, At(283, 287));
            Assert.That(shortTap.position, Is.EqualTo(At(283, 288)));
            var edge = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(131, 270), Vector3.right);
            Assert.That(map.GetTilePosition(edge.position, 0), Is.EqualTo(new Vector2Int(129, 270)));
            var diagonal = Quaternion.Euler(0f, 157.5f, 0f) * Vector3.forward;
            var highBank = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(134, 280), diagonal);
            Assert.That(highBank.position.y, Is.GreaterThan(8f));
            Assert.That(map.GetTilePosition(highBank.position, 0).y, Is.GreaterThanOrEqualTo(277));
            // A ray through the exact corner of two blocked cells must
            // still stop at the upper bank between areas 62 and 63.
            var corner = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(134, 281), Vector3.back, At(131, 272));
            Assert.That(corner.position.y, Is.GreaterThan(8f));
            var opposite = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(129, 274), Vector3.forward, At(134, 280));
            Assert.That(opposite.position.y, Is.GreaterThan(8f));
            var descent = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(200, 256), Vector3.right);
            Assert.That(descent.position.y, Is.LessThan(9f));
            var reverse = PlayerGamePlayManager.FindJumpLanding(scene, 0, At(285, 281), Vector3.forward);
            Assert.That(reverse.position.y, Is.LessThan(6f));

            // An in-place jump still turns toward the tap, without overshooting it.
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 283, 288));
            player.Transform.Forward = Vector3.forward;
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "short tap");
            var gameplay = Get<PlayerGamePlayManager>();
            Call(gameplay, "StartInteraction", Call(gameplay, "JumpAsync", At(283, 287)));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "short jump");
            Assert.That(Vector3.Dot(player.Transform.Forward, Vector3.back), Is.GreaterThan(.99f));
            Assert.That(map.GetTilePosition(player.Transform.Position, 0), Is.EqualTo(new Vector2Int(283, 288)));

            var atFeet = player.Transform.Position + Vector3.right * .000008f;
            Call(gameplay, "StartInteraction", Call(gameplay, "JumpAsync", atFeet));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "tap at feet");
            Assert.That(Vector3.Dot(player.Transform.Forward, Vector3.back), Is.GreaterThan(.99f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShaoyangJumpCanWalkAlongTheNarrowBranchAndReturn()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var encounter = new GhostSpecialEncounterIsolation();
            var scene = SceneStorageLoad("m16", "1");
            var map = scene.GetTilemap();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Vector3 At(int x, int y) => map.GetWorldPosition(new Vector2Int(x, y), 0);
            var bank = At(197, 251);
            var branch = At(194, 258);
            var landing = PlayerGamePlayManager.FindJumpLanding(scene, 0, bank, branch - bank, branch);
            Assert.That(landing.position, Is.EqualTo(branch));
            foreach (float step in new[] { .075f, .33f, .9f })
            {
                player.Transform.Position = branch;
                foreach (var goal in new[] { At(187, 269), At(195, 258) })
                {
                    var path = new List<Vector3>();
                    Assert.That(map.AppendStairRoute(0, player.Transform.Position, goal, scene.MaxWalkingStep, path), Is.True);
                    foreach (var point in path)
                    {
                        for (int i = 0; i < 100; i++)
                        {
                            var result = movement.MoveTowardsOnCurrentLayer(point, MovementMode.Run, step, Mathf.PI);
                            var tile = movement.GetTilePosition();
                            Assert.That(map.TryGetTile(tile, 0, out var floor) && floor.IsWalkable(), Is.True, tile.ToString());
                            if (result == MovementResult.Completed)
                                break;
                            Assert.That(result, Is.EqualTo(MovementResult.InProgress), tile.ToString());
                        }
                        Assert.That(player.Transform.Position, Is.EqualTo(point));
                    }
                }
            }
            var start = player.Transform.Position;
            Assert.That(PlayerGamePlayManager.FindJumpLanding(scene, 0, start, bank - start, bank).position, Is.EqualTo(bank));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShaoyangThirdFloorJumpCrossesArea19()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var encounter = new GhostSpecialEncounterIsolation();
            var scene = SceneStorageLoad("m16", "3");
            var player = scene.GetActorGameEntity(0);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 48, 195));
            player.Transform.Forward = Vector3.forward;
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "area 19");
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "lower branch");
            var tile = scene.GetTilemap().GetTilePosition(player.Transform.Position, 0);
            Assert.That(tile.x, Is.EqualTo(48));
            Assert.That(tile.y, Is.InRange(199, 204));
            Assert.That(player.Transform.Position.y, Is.InRange(2.3f, 2.5f));

            // Area 22 has two low banks separated by a high central platform.
            var map = scene.GetTilemap();
            var from = map.GetWorldPosition(new Vector2Int(115, 197), 0);
            var beyond = map.GetWorldPosition(new Vector2Int(123, 188), 0);
            var middle = PlayerGamePlayManager.FindJumpLanding(scene, 0, from, Vector3.back, beyond);
            Assert.That(middle.position.y, Is.GreaterThan(5f));
            from = map.GetWorldPosition(new Vector2Int(116, 196), 0);
            beyond = map.GetWorldPosition(new Vector2Int(123, 186), 0);
            var blocked = PlayerGamePlayManager.FindJumpLanding(scene, 0, from, Vector3.back, beyond);
            Assert.That(map.GetTilePosition(blocked.position, 0).y, Is.GreaterThanOrEqualTo(195));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShaoyangJumpClearsTheUpperBankInBothDirections()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var encounter = new GhostSpecialEncounterIsolation();
            var first = SceneStorageLoad("m16", "1");
            Check(first, new Vector2Int(172, 222), new Vector2Int(165, 222), tap: true, uphill: false);
            Check(first, new Vector2Int(165, 222), new Vector2Int(172, 222), tap: true, uphill: true);
            Check(first, new Vector2Int(130, 270), new Vector2Int(136, 271), tap: false, uphill: true);
            Check(first, new Vector2Int(195, 258), new Vector2Int(197, 251), tap: true, uphill: true);
            Check(SceneStorageLoad("m16", "3"), new Vector2Int(45, 192), new Vector2Int(50, 199), tap: false, uphill: false);

            void Check(GameScene scene, Vector2Int from, Vector2Int to, bool tap, bool uphill)
            {
                var map = scene.GetTilemap();
                Vector3 start = map.GetWorldPosition(from, 0);
                Vector3 target = map.GetWorldPosition(to, 0);
                var (landing, layer) = PlayerGamePlayManager.FindJumpLanding(scene, 0, start, target - start, tap ? target : null);
                Assert.That(layer, Is.Zero);
                Assert.That(map.GetTilePosition(landing, layer), Is.EqualTo(to));
                float climb = landing.y - start.y;
                Assert.That(uphill ? climb : -climb, Is.GreaterThan(scene.MaxWalkingStep));
                Assert.That(PlayerGamePlayManager.BranchJumpPosition(start, landing, 0f), Is.EqualTo(start));
                for (int i = 0; i <= 100; i++)
                {
                    Vector3 point = PlayerGamePlayManager.BranchJumpPosition(start, landing, i / 100f);
                    var tile = map.GetTilePosition(point, layer);
                    if (map.TryGetTile(tile, layer, out var floor) && floor.IsWalkable())
                        Assert.That(point.y, Is.AtLeast(map.GetWorldPosition(tile, layer).y - .01f), $"{from} to {to} at {tile}, {i}%");
                }
                Assert.That(PlayerGamePlayManager.BranchJumpPosition(start, landing, 1f), Is.EqualTo(landing));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ShaoyangJumpDescendsToTheLowerBankOfTheSameTrigger()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var encounter = new GhostSpecialEncounterIsolation();
            GameScene scene = SceneStorageLoad("m16", "1");
            var player = scene.GetActorGameEntity(0);
            var map = scene.GetTilemap();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 283, 287));
            player.Transform.Forward = Vector3.back;
            yield return Wait(() => (bool)Call(Get<PlayerGamePlayManager>(), "IsPlayerActorInsideJumpableArea"), "area 71");
            Vector3 start = player.Transform.Position;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "Shaoyang landing");
            Vector3 end = player.Transform.Position;
            Vector2Int tile = map.GetTilePosition(end, 0);
            Assert.That(start.y - end.y, Is.GreaterThan(4f));
            Assert.That(scene.GetSceneObject(71).ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y), Is.True);
            Assert.That(map.TryGetTile(tile, 0, out var floor) && floor.IsWalkable(), Is.True);
            Assert.That(end.y, Is.EqualTo(map.GetWorldPosition(tile, 0).y).Within(.01f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryActualJumpCrouchFlightAndLandingPublishTheirDistinctRawYWritesBeforeGhostStart()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var encounter = new GhostSpecialEncounterIsolation();
            using var errors = new GhostSpecialExceptionIsolation();
            GameScene scene = SceneStorageLoad("m03", "1");
            var fixture = GhostSpecialFindJump(scene);
            var gameplay = Get<PlayerGamePlayManager>();
            var entity = scene.GetActorGameEntity(0);
            var action = entity.GetComponent<ActorActionController>();
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 31.625f));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, fixture.Tile.x, fixture.Tile.y));
            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, fixture.Degrees));
            yield return Wait(() => (bool)Call(gameplay, "IsPlayerActorInsideJumpableArea"), "actual44 tile notification admits Jump");
            Assert.That(scene.IsPositionInsideJumpableArea(0, fixture.Tile), Is.True);
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            try
            {
                clock.PauseRequested = () => true;
                Pal3.Instance.Execute(new PlayerInteractionRequest()); // real public gameplay entry, not private JumpAsync
                Assert.That(action.GetCurrentAction(), Is.EqualTo("c05"));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(31.625f));
                yield return null;
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(31.625f), "Paused crouch/setup has no flight WRITE.");
                Vector3 start = entity.Transform.Position;
                clock.PauseRequested = previousPause;
                yield return Wait(() => NativeMainActorPoseState.Process.Read(0).LogicalYGB == 0f, "actual Jump flight callback");
                yield return Wait(() => entity.Transform.Position.y > start.y + .1f, "real installed jump body moves in flight");
                Assert.That(action.GetCurrentAction(), Is.EqualTo("c05"));
                // Observe the actual animation reaching a stable touchdown;
                // three exact equal positions after real flight discriminate
                // the post-flight landing wait from the initial crouch.
                int stable = 0;
                Vector3 last = entity.Transform.Position;
                float deadline = Time.realtimeSinceStartup + 12f;
                while (stable < 3 && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    Vector3 current = entity.Transform.Position;
                    stable = clock.DeltaTime > 0f && current.Equals(last) ? stable + 1 : 0;
                    last = current;
                }
                Assert.That(stable, Is.EqualTo(3));
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene),
                    "The distinguishing landing writer must be probed before this Jump finishes, not after it.");
                Assert.That(Vector2.Distance(new Vector2(start.x, start.z), new Vector2(last.x, last.z)), Is.GreaterThan(1f));
                // Legal controlled178 during the real landing wait. Merely
                // clearing in the flight/last-value callback cannot pass this.
                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 77.375f));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(77.375f));
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "actual Jump landing completion");
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(0f));
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
                Assert.That((bool)Field(round, "_nativeEntryLogicalYKnown"), Is.True);
                Assert.That(GhostPosePlayer(round).Logical.Y, Is.Zero);
                Assert.That(GhostPosePlayer(round).Wanted.Y, Is.Zero);
            }
            finally
            {
                clock.PauseRequested = previousPause;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryActualClimbApproachAndNormalStandingClearRawYButVerticalAndScriptOnlyTailDoNot()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var encounter = new GhostSpecialEncounterIsolation();
            using var errors = new GhostSpecialExceptionIsolation();
            GameScene scene = SceneStorageLoad("m03", "1");
            GhostSpecialClimbGeometry data = GhostSpecialFindClimb(scene);
            var entity = scene.GetActorGameEntity(0);
            var action = entity.GetComponent<ActorActionController>();
            var movement = entity.GetComponent<ActorMovementController>();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            try
            {
                foreach (bool scriptOnly in new[] { false, true })
                    foreach (bool up in new[] { true, false })
                    {
                        GhostSpecialPlaceForClimb(data, up, 32.875f);
                        clock.PauseRequested = () => true;
                        GhostSpecialClimbScript script = null;
                        try
                        {
                            if (scriptOnly)
                            {
                                Get<GameStateManager>().TryGoToState(GameState.Cutscene); // explicit controlled caller state
                                script = new GhostSpecialClimbScript(data.Object.ObjectInfo.Id, up);
                                script.Poll(); // actual SCE74 parser/command/waiter, no private Climb call
                            }
                            else
                                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(data.Object.ObjectInfo.Id)); // actual124->object->PGP
                            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(32.875f));
                            yield return null;
                            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(32.875f));
                            clock.PauseRequested = previousPause;
                            string climbing = up ? "c04a" : "c04b";
                            yield return Wait(() => string.Equals(action.GetCurrentAction(), climbing, StringComparison.OrdinalIgnoreCase), "actual approach reaches installed climb action");
                            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(0f), "The real native-climb horizontal approach committed before the vertical body.");
                            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 83.125f)); // distinguishing phase probe, not a SetY0 oracle
                            float verticalY = entity.Transform.Position.y;
                            yield return null;
                            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(83.125f));
                            Assert.That(up ? entity.Transform.Position.y > verticalY : entity.Transform.Position.y < verticalY,
                                Is.True, "The real vertical coroutine changes render height while retaining independently known rawY.");
                            if (scriptOnly)
                            {
                                yield return Wait(() => script.Complete, "actual74 onFinished releases its real script waiter");
                                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(83.125f), "Special8 has no generic final standing clear.");
                                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                            }
                            else
                            {
                                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "actual normal124 climb standing/interaction completion");
                                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(0f), "Normal special7 final standing writes0 on both up and down paths.");
                                Vector3 end = up ? data.UpperStanding : data.LowerStanding;
                                Assert.That(entity.Transform.Position, Is.EqualTo(end));
                            }
                        }
                        finally
                        {
                            script?.Dispose();
                            movement.CancelMovement();
                            clock.PauseRequested = previousPause;
                        }
                    }
            }
            finally
            {
                clock.PauseRequested = previousPause;
                movement.CancelMovement();
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEntryResetOrNativeSelectionCancelsActualSpecialActionsBeforeTheyCanWriteTheReplacementRole()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var encounter = new GhostSpecialEncounterIsolation();
            using var errors = new GhostSpecialExceptionIsolation();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            try
            {
                foreach (string phase in new[] { "jump-crouch", "jump-flight", "climb-approach", "climb-vertical", "climb-native204", "jump-native204-same", "climb-native204-same" })
                {
                    GameScene scene = SceneStorageLoad("m03", "1");
                    GhostHuntRound oldRound = OpenTitleGhost(0);
                    yield return ReadyTitleGhost(oldRound);
                    MiniGameScreen oldScreen = GhostScreen(oldRound);
                    oldScreen.Dispose();
                    Assert.That(oldScreen.IsOpen, Is.False);
                    Assert.That(Get<MiniGameHost>().Current, Is.Null);
                    // Interrupted screen disposal releases its locker but does
                    // not promise to leave UI. This fixture next needs real world admission.
                    Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    GhostSpecialClimbScript script = null;
                    GhostSpecialPhysicsIsolation physics = null;
                    try
                    {
                        var gameplay = Get<PlayerGamePlayManager>();
                        var sourceActor = Field(gameplay, "_playerActor");
                        var sourceEntity = scene.GetActorGameEntity(0);
                        var sourceAction = sourceEntity.GetComponent<ActorActionController>();
                        var sourceMovement = sourceEntity.GetComponent<ActorMovementController>();
                        GameScene sourceScene = scene;
                        bool sameRoleStop = phase.EndsWith("-same", StringComparison.Ordinal);
                        bool jump = phase.StartsWith("jump", StringComparison.Ordinal);
                        if (jump)
                        {
                            var jumpData = GhostSpecialFindJump(scene);
                            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, 35.25f));
                            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, jumpData.Tile.x, jumpData.Tile.y));
                            Pal3.Instance.Execute(new ActorRotateFacingCommand(0, jumpData.Degrees));
                            yield return Wait(() => (bool)Call(gameplay, "IsPlayerActorInsideJumpableArea"), "real jumpable44 admits cancellation vector");
                            clock.PauseRequested = () => true;
                            Pal3.Instance.Execute(new PlayerInteractionRequest());
                            Assert.That(sourceAction.GetCurrentAction(), Is.EqualTo("c05"));
                            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(35.25f));
                            if (phase == "jump-flight" || phase == "jump-native204-same")
                            {
                                Vector3 flightStart = sourceEntity.Transform.Position;
                                clock.PauseRequested = previousPause;
                                yield return Wait(() => NativeMainActorPoseState.Process.Read(0).LogicalYGB == 0f &&
                                    sourceEntity.Transform.Position.y > flightStart.y + .1f, "real admitted flight movement before cancellation");
                                clock.PauseRequested = () => true;
                            }
                        }
                        else
                        {
                            var climb = GhostSpecialFindClimb(scene);
                            GhostSpecialPlaceForClimb(climb, true, 35.25f);
                            Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                            clock.PauseRequested = () => true;
                            script = new GhostSpecialClimbScript(climb.Object.ObjectInfo.Id, true);
                            script.Poll();
                            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(35.25f));
                            Assert.That(script.Complete, Is.False, "Paused actual74 admission must still own its pending waiter.");
                            if (phase != "climb-approach")
                            {
                                clock.PauseRequested = previousPause;
                                yield return Wait(() => sourceAction.GetCurrentAction() == "c04a", "real74 installed climb action before cancellation");
                                Assert.That(script.Complete, Is.False, "A retained c04a after completion is not a live cancellation vector.");
                                float verticalStartY = sourceEntity.Transform.Position.y;
                                yield return Wait(() => !script.Complete && sourceEntity.Transform.Position.y > verticalStartY + .001f,
                                    "actual74 advances vertical while its own waiter remains pending");
                                clock.PauseRequested = () => true;
                            }
                            Assert.That(script.Complete, Is.False, "Cancel actual pending74 before any cleanup, Reset or native204.");
                        }
                        physics = new GhostSpecialPhysicsIsolation(); // only after actual44/flight/74 admission and motion; no solver-only displacement
                        if (phase == "climb-native204" || sameRoleStop)
                            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(sameRoleStop ? 0 : 1)); // actual native true-stop, including same-role epoch
                        else
                        {
                            Pal3.Instance.Execute(new ResetGameStateCommand());
                            scene = SceneStorageLoad("q01", "n04"); // synchronous replacement before releasing old coroutine frames
                            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(1));
                        }
                        // Explicit sentinels on two process owners catch both a
                        // captured old id and the mutable rebound _playerActor.
                        NativeMainActorPoseState.Process.SetLogicalY(0, 91.25f);
                        NativeMainActorPoseState.Process.SetLogicalY(1, 63.5f);
                        IGameEntity replacement = scene.GetActorGameEntity(sameRoleStop ? 0 : 1);
                        if (sameRoleStop)
                        {
                            Assert.That(ReferenceEquals(Get<SceneManager>().GetCurrentScene(), sourceScene), Is.True);
                            Assert.That(ReferenceEquals(replacement, sourceEntity), Is.True);
                            Assert.That(ReferenceEquals(Field(gameplay, "_playerActor"), sourceActor), Is.True);
                            Assert.That(ReferenceEquals(Field(gameplay, "_playerActorGameEntity"), sourceEntity), Is.True);
                            Assert.That(ReferenceEquals(Field(gameplay, "_playerActorActionController"), sourceAction), Is.True);
                            Assert.That(ReferenceEquals(Field(gameplay, "_playerActorMovementController"), sourceMovement), Is.True);
                        }
                        Vector3 position = replacement.Transform.Position;
                        Get<GameStateManager>().TryGoToState(GameState.Cutscene); // bare controlled state; a normally finishing old74 still owns its ScriptFinished notification
                        oldScreen.Advance(1000f, new MiniGameInput { Alternate = true, Primary = true });
                        clock.PauseRequested = previousPause;
                        // A canceled crouch would otherwise reach flight and
                        // its final landing after0.7+1.1+0.7seconds. Observe
                        // past that whole tail, not merely its first0.2s.
                        yield return new WaitForSecondsRealtime(phase.StartsWith("jump", StringComparison.Ordinal) ? 3.1f : .3f);
                        bool normallyFinishingOldScript = phase.StartsWith("climb-native204", StringComparison.Ordinal);
                        if (normallyFinishingOldScript)
                        {
                            yield return Wait(() => script.Complete, "actual74 coroutine finally releases its own old waiter after native204, before test cleanup");
                            Assert.That(script.NormalFinishedCount, Is.EqualTo(1), "Observe actual non-canceled ScriptFinishedRunningNotification from this unique74 runner before cleanup.");
                        }
                        Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(91.25f), phase);
                        Assert.That(NativeMainActorPoseState.Process.Read(1).LogicalYGB, Is.EqualTo(63.5f), phase);
                        Assert.That(replacement.Transform.Position, Is.EqualTo(position), phase + ": expected " + GhostSpecialVectorBits(position) + "; actual " + GhostSpecialVectorBits(replacement.Transform.Position));
                        Assert.That(Get<GameStateManager>().GetCurrentState(),
                            Is.EqualTo(normallyFinishingOldScript ? GameState.Gameplay : GameState.Cutscene), phase + ": normal74 finish owns the legitimate Gameplay notification; Jump/cleared Reset scripts do not");
                        Assert.That(Get<MiniGameHost>().Current, Is.Null);
                    }
                    finally
                    {
                        physics?.Dispose();
                        script?.Dispose();
                        clock.PauseRequested = previousPause;
                        Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                    }
                }
            }
            finally
            {
                clock.PauseRequested = previousPause;
            }
            AssertQaAudioMuted();
        }

        private sealed class GhostSpecialPhysicsIsolation : IDisposable
        {
            private readonly SimulationMode _previous = Physics.simulationMode;

            internal GhostSpecialPhysicsIsolation() => Physics.simulationMode = SimulationMode.Script;

            public void Dispose() => Physics.simulationMode = _previous;
        }

        private static string GhostSpecialVectorBits(Vector3 value) =>
            $"({value.x:R}/0x{BitConverter.ToInt32(BitConverter.GetBytes(value.x), 0):X8}, {value.y:R}/0x{BitConverter.ToInt32(BitConverter.GetBytes(value.y), 0):X8}, {value.z:R}/0x{BitConverter.ToInt32(BitConverter.GetBytes(value.z), 0):X8})";

        private sealed class GhostSpecialExceptionIsolation : IDisposable
        {
            private readonly List<string> _errors = new List<string>();
            private readonly Application.LogCallback _callback;

            internal GhostSpecialExceptionIsolation()
            {
                _callback = (message, stack, type) =>
                {
                    if (type == LogType.Exception)
                        _errors.Add(message + "\n" + stack);
                };
                Application.logMessageReceived += _callback;
            }

            public void Dispose()
            {
                Application.logMessageReceived -= _callback;
                Assert.That(_errors, Is.Empty, "Global LogAssert.ignoreFailingMessages must not hide a late disposed-player callback exception.");
            }
        }

        private sealed class GhostSpecialEncounterIsolation : IDisposable
        {
            private readonly GameSettings _settings = Get<GameSettings>();
            private readonly bool _before;

            internal GhostSpecialEncounterIsolation()
            {
                _before = _settings.IsTurnBasedCombatEnabled;
                _settings.IsTurnBasedCombatEnabled = false; // isolate unrelated overworld encounter transitions only
            }

            public void Dispose() => _settings.IsTurnBasedCombatEnabled = _before;
        }

        private static (Vector2Int Tile, int Degrees) GhostSpecialFindJump(GameScene scene)
        {
            var map = scene.GetTilemap();
            var layer = map.GetLayer(0);
            Vector3[] directions = { Vector3.forward, Vector3.left, Vector3.back, Vector3.right };
            for (int index = 0; index < layer.Tiles.Length; index++)
            {
                Vector2Int tile = new Vector2Int(index % layer.Width, index / layer.Width);
                if (!layer.Tiles[index].IsWalkable() || !scene.IsPositionInsideJumpableArea(0, tile))
                    continue;
                Vector3 start = map.GetWorldPosition(tile, 0);
                for (int direction = 0; direction < directions.Length; direction++)
                    for (float distance = 2f; distance <= 7f; distance += .2f)
                    {
                        Vector3 end = start + directions[direction] * distance;
                        Vector2Int target = map.GetTilePosition(end, 0);
                        if (map.TryGetTile(target, 0, out var info) && info.IsWalkable() &&
                            Math.Abs(info.GameBoxYPosition / 20f - start.y) < 3f && scene.IsPositionInsideJumpableArea(0, target))
                            return (tile, direction * 90);
                    }
            }
            Assert.Fail("Actual m03/1 active44/NAV must supply a legal moving Jump vector; no forged jumpable region/fallback.");
            return default;
        }

        private sealed class GhostSpecialClimbGeometry
        {
            internal ClimbableObject Object;
            internal Vector3 LowerStanding, UpperStanding;
            internal Vector2Int LowerTile, UpperTile;
            internal int LowerLayer, UpperLayer;
        }

        private static GhostSpecialClimbGeometry GhostSpecialFindClimb(GameScene scene)
        {
            var map = scene.GetTilemap();
            foreach (ClimbableObject ladder in scene.GetAllSceneObjects().Values.OfType<ClimbableObject>())
            {
                if (!ladder.IsActivated || ladder.ObjectInfo.ScriptId != 0)
                    continue;
                int[] args = ladder.ObjectInfo.Parameters;
                int lowerLayer = 0, upperLayer = args[4] == 1 ? 1 : 0;
                if (upperLayer >= map.GetLayerCount())
                    continue;
                var from = new Vector2Int(args[0], args[1]);
                var to = new Vector2Int(args[2], args[3]);
                if (!map.TryGetTile(from, lowerLayer, out var first) || !first.IsWalkable() ||
                    !map.TryGetTile(to, upperLayer, out var second) || !second.IsWalkable())
                    continue;
                Vector3 a = map.GetWorldPosition(from, lowerLayer), b = map.GetWorldPosition(to, upperLayer);
                // The production object binds lowerLayer0/upperLayer1. Do not
                // silently reverse that contract for a reversed cross-layer fixture.
                if (lowerLayer != upperLayer && a.y > b.y)
                    continue;
                float height = Math.Abs(a.y - b.y);
                var mesh = ladder.GetGameEntity().GetComponentInChildren<StaticMeshRenderer>();
                if (height < 1f || height > 8f || mesh == null || mesh.GetRendererBounds().max.y / 2f < 1f || mesh.GetRendererBounds().max.y / 2f > 8f)
                    continue;
                return new GhostSpecialClimbGeometry
                {
                    Object = ladder,
                    LowerStanding = a.y <= b.y ? a : b,
                    UpperStanding = a.y <= b.y ? b : a,
                    LowerTile = a.y <= b.y ? from : to,
                    UpperTile = a.y <= b.y ? to : from,
                    LowerLayer = lowerLayer,
                    UpperLayer = upperLayer,
                };
            }
            Assert.Fail("Actual m03/1 active15/no-script/NAV/POL must supply a bounded real vertical fixture; do not invent ladder params or models.");
            return null;
        }

        private static void GhostSpecialPlaceForClimb(GhostSpecialClimbGeometry data, bool up, float rawY)
        {
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, up ? data.LowerLayer : data.UpperLayer));
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, rawY));
            Vector2Int tile = up ? data.LowerTile : data.UpperTile;
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(rawY));
        }

        private sealed class GhostSpecialClimbScript : IDisposable, ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private const uint Id = 60074;
            private readonly ScriptManager _scripts = Get<ScriptManager>();
            private readonly SceFile _file;
            private readonly PalScriptRunner _runner;

            internal GhostSpecialClimbScript(int objectId, bool up)
            {
                _file = (SceFile)Field(_scripts, "_currentSceFile");
                Assert.That(_scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(_file.ScriptBlocks.ContainsKey(Id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write((ushort)74);
                writer.Write((ushort)0);
                writer.Write(up ? 1 : 0);
                writer.Write(objectId); // constructor order reversed on wire
                _file.ScriptBlocks.Add(Id, new SceScriptBlock
                {
                    Id = Id,
                    Description = "Controlled actual74/waiter special-writer regression, not an authored scene block",
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>(),
                });
                Assert.That(_scripts.AddScript(Id), Is.True);
                _runner = ((IEnumerable<PalScriptRunner>)Field(_scripts, "_pendingScripts"))
                    .Single(runner => runner.ScriptId == Id);
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            internal int NormalFinishedCount
            {
                get; private set;
            }

            public void Execute(ScriptFinishedRunningNotification notification)
            {
                if (notification.ScriptId == Id && !notification.IsCanceled && ReferenceEquals(notification.Runner, _runner))
                    NormalFinishedCount++;
            }

            internal bool Complete => _scripts.GetNumberOfRunningScripts() == 0;

            internal void Poll()
            {
                Func<bool> suspended = _scripts.SuspendUpdates;
                try
                {
                    _scripts.SuspendUpdates = () => false;
                    _scripts.Update(0f);
                }
                finally
                {
                    _scripts.SuspendUpdates = suspended;
                }
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
                try
                {
                    Call(_scripts, "ClearScripts");
                }
                finally
                {
                    _file.ScriptBlocks.Remove(Id);
                }
            }
        }
    }
}
#endif
