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
    using System.Reflection;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Dev;
    using Engine.Extensions;
    using GamePlay;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    // WORKSPACE author candidate. Public manager polls isolate synchronous
    // expected exceptions; all parsing/Host/scene/cleanup owners remain real.
    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostFrameNoncombatFrameSwitchRestoresTheRetainedWorldScriptSource()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var cleanup = new GhostAiFrameWorldScope();
            globals.Store.Set(32782, 0);
            var scripts = Get<ScriptManager>();
            foreach (int frame in new[] { 0, 4 })
            {
                GameScene world = SceneStorageLoad("q09", "b");
                NativeSceneScriptSource original = scripts.CaptureNativeFrameSceneSource();
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                Assert.That(scripts.CaptureNativeFrameSceneSource().Path, Is.EqualTo("y01.sce"));
                Pal3.Instance.Execute(new GameSwitchRenderingStateCommand(frame));
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
                NativeSceneScriptSource restored = scripts.CaptureNativeFrameSceneSource();
                Assert.That(restored.File, Is.SameAs(original.File));
                Assert.That(restored.Path, Is.EqualTo(original.Path));
                GhostFrameAssertNoPublishedLease();
                Get<MainMenu>().HideMenu();
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostFrameInterruptedCleanupPreservesReplacementSourceAndDoesNotResurrectSourceOnReset()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var cleanup = new GhostAiFrameWorldScope();
            globals.Store.Set(32782, 0);
            var scripts = Get<ScriptManager>();
            GameScene world = SceneStorageLoad("q09", "b");
            NativeSceneScriptSource original = scripts.CaptureNativeFrameSceneSource();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            // Same path with another file still belongs to its new writer.
            scripts.LoadNativeFrameSceneSource(original.File, "y01.sce");
            GhostScreen(round).Dispose();
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That(scripts.CaptureNativeFrameSceneSource().File, Is.SameAs(original.File));
            Assert.That(scripts.CaptureNativeFrameSceneSource().Path, Is.EqualTo("y01.sce"));
            GhostFrameAssertNoPublishedLease();
            SceneStorageLoad("q09", "b");
            round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null);
            Assert.That(scripts.CaptureNativeFrameSceneSource().File, Is.Null);
            GhostFrameAssertNoPublishedLease();
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostFrameAdmittedOpenedSubscriberFailureCancelsOnlyItsRealCallRootAndDoesNotPublishTheFrame()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var saveMode = new GhostFrameFailureSaveMode();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var cleanup = new GhostAiFrameWorldScope();
            globals.Store.Set(32782, 0);
            GameScene world = SceneStorageLoad("q09", "b");
            Assert.That(world.GetActorGameEntity(0).GetComponent<ActorMovementController>().GetCurrentLayerIndex(), Is.Zero);
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            var scripts = Get<ScriptManager>();
            var host = Get<MiniGameHost>();
            var states = Get<GameStateManager>();
            Assert.That(Get<SaveManager>().IsRestoring, Is.False);
            Assert.That(Field(Get<SaveManager>(), "_sceneInitializationFailed"), Is.Null);
            NativeSceneScriptSource oldSource = scripts.CaptureNativeFrameSceneSource();
            var registry = scripts.NativeInteractions;
            registry.Update(); // explicit original-world setup, never a failure getter/CG D shortcut
            Assert.That(registry.ObjectCount, Is.Zero);
            Assert.That(registry.ScriptCount, Is.Zero);
            var sentinel = world.GetSceneObject(51);
            Assert.That(sentinel.IsActivated, Is.True);
            int sceneGeneration = registry.SceneGeneration;
            // Controlled existing-object registration verifies the rejected
            // Begin did not run SceneChanged. It is not a claim type0 naturally
            // adds an object entry rather than its own script entry.
            Assert.That(registry.RegisterObject(sentinel, sceneGeneration, owner => !owner.IsActivated), Is.True);
            Guid[] lockers = ((IEnumerable<Guid>)Field(states, "_gamePlayStateLockers")).ToArray();
            using var blocks = new GhostAiFrameBlocks(scripts);
            const uint parentId = 64260u, childId = 64261u, otherId = 64262u;
            const ushort parentTail = 0x8e10, childTail = 0x8e11, otherTail = 0x8e12;
            foreach (ushort variable in new[] { parentTail, childTail, otherTail })
                globals.Store.Set(variable, 0);
            blocks.Add(parentId, writer =>
            {
                GhostAiFrameOp(writer, 16);
                writer.Write((int)childId);
                GhostAiFrameSet(writer, parentTail, 99);
            });
            blocks.Add(childId, writer =>
            {
                GhostAiFrameOp(writer, 27);
                writer.Write(0);
                GhostAiFrameOp(writer, 160);
                GhostAiFrameSet(writer, childTail, 99);
            });
            blocks.Add(otherId, writer =>
            {
                GhostAiFrameOp(writer, 1);
                writer.Write(30f);
                GhostAiFrameSet(writer, otherTail, 99);
            });
            using var observer = new GhostFrameFailureObserver(host);
            using var fault = new GhostFrameOpenedFailure(host);
            Assert.That(scripts.TryAddScript(otherId, false, out var other), Is.True);
            Assert.That(scripts.TryAddRegisteredScript(parentId, out var parent), Is.True);
            // Controlled real manager poll: parent parses CALL16, the child is
            // pending, and the unrelated real waiter starts before the fault.
            scripts.Update(0f);
            PalScriptRunner child = GhostAiFrameRunners(scripts).Single(runner => runner.ScriptId == childId);
            Assert.That(child.CallRoot, Is.SameAs(parent));
            Assert.That(registry.ScriptCount, Is.EqualTo(2));
            Assert.That(registry.ContainsScript(parent) && registry.ContainsScript(child), Is.True);
            var otherWaiter = ((IList)Field(other, "_waiters")).Cast<IScriptRunnerWaiter>().Single();
            Assert.That(otherWaiter, Is.TypeOf<WaitUntilTime>());
            Assert.That(otherWaiter.ShouldWait(0f), Is.True);
            // Poll synchronously so the expected formal160 failure is observed
            // rather than leaking an unhandled exception from Pal3.Update.
            GhostFrameCaptureOnlyExpectedFailure(() => scripts.Update(0f), leaf => ReferenceEquals(leaf, fault.Failure));
            Assert.That(fault.Count, Is.EqualTo(1));
            Assert.That(fault.HadOriginalHostSetup, Is.True, "The appended subscriber fails only after actual Host waiter/locker/UI admission.");
            Assert.That(host.Runtime.Opened.GetInvocationList(), Is.EqualTo(fault.PriorHandlers), "The original Host listener stays installed; only the fault listener removes itself.");
            Assert.That(observer.Opened, Is.Not.Null, "The real Host admitted a screen before the appended initializer subscriber failed.");
            Assert.That(observer.Opened.IsOpen, Is.False);
            Assert.That(observer.OpenedWaiter, Is.Not.Null);
            Assert.That(observer.OpenedWaiter.ShouldWait(), Is.False);
            Assert.That(host.Current, Is.Null);
            Assert.That(Field(host, "_waiter"), Is.Null);
            Assert.That(Field(host, "_nativeGhostScreen"), Is.Null);
            Assert.That(Field(host, "_nativeGhostRound"), Is.Null);
            Assert.That((bool)Field(host, "_waitForOwner"), Is.True);
            Assert.That(((IEnumerable<Guid>)Field(states, "_gamePlayStateLockers")), Is.EquivalentTo(lockers));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), "An unrelated real waiter keeps Cutscene; UI must not remain stranded.");
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True, "Cancel only the rejected source's input ownership and recover its previous1 baseline.");
            Assert.That(scripts.IsRunnerActive(parent) || scripts.IsRunnerActive(child), Is.False);
            Assert.That(observer.Canceled.Count(runner => ReferenceEquals(runner, parent)), Is.EqualTo(1));
            Assert.That(observer.Canceled.Count(runner => ReferenceEquals(runner, child)), Is.EqualTo(1));
            Assert.That(observer.Canceled.Any(runner => ReferenceEquals(runner, other)), Is.False);
            Assert.That(observer.Finished.Any(runner => ReferenceEquals(runner, parent) || ReferenceEquals(runner, child)), Is.False);
            Assert.That(scripts.IsRunnerActive(other), Is.True);
            Assert.That(((IList)Field(other, "_waiters")).Cast<object>().Single(), Is.SameAs(otherWaiter));
            Assert.That(otherWaiter.ShouldWait(0f), Is.True);
            Assert.That(scripts.CaptureNativeFrameSceneSource().File, Is.SameAs(oldSource.File));
            Assert.That(scripts.CaptureNativeFrameSceneSource().Path, Is.EqualTo(oldSource.Path));
            Assert.That(registry.SceneGeneration, Is.EqualTo(sceneGeneration));
            Assert.That(registry.ObjectCount, Is.EqualTo(1));
            Assert.That(registry.ScriptCount, Is.EqualTo(2), "Retired registered instances remain stored until an actual cleanup phase.");
            GhostFrameAssertNoPublishedLease();
            scripts.Update(0f); // real remaining pool can poll; canceled old tails must never resume
            Assert.That(globals.Store.Get(parentTail), Is.Zero);
            Assert.That(globals.Store.Get(childTail), Is.Zero);
            Assert.That(globals.Store.Get(otherTail), Is.Zero);
            Assert.That(scripts.IsRunnerActive(other), Is.True);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostFrameActualIncomingLayerOneEntersNativeLayerZeroWithoutWritingFrozenWorldLayerOrLogicalY()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var saveMode = new GhostFrameFailureSaveMode();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var cleanup = new GhostAiFrameWorldScope();
            foreach (bool knownY in new[] { true, false })
            {
                globals.Store.Set(32782, 0);
                GameScene world = SceneStorageLoad("q09", "b");
                var map = world.GetTilemap();
                Assert.That(map.GetLayerCount(), Is.EqualTo(2));
                var nav = map.GetLayer(1);
                int chosen = Array.FindIndex(nav.Tiles, tile => tile.IsWalkable() && tile.DistanceToNearestObstacle > 1);
                Assert.That(chosen, Is.GreaterThanOrEqualTo(0), "Installed NAV1 has632 actual qualified tiles; never fabricate a layer.");
                Pal3.Instance.Execute(new ActorSetYPositionCommand(0, -11.125f));
                Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 3));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(2, 1));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, chosen % nav.Width, chosen / nav.Width));
                Pal3.Instance.Execute(new ActorSetYPositionCommand(2, 37.25f));
                if (!knownY)
                    NativeMainActorPoseState.Process.InvalidateLogicalY(2); // controlled modern qualification, not a claim original raw float is nullable
                Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(2, 1));
                Assert.That(NativeMainActorPoseState.Process.Read(2).LogicalYGB, Is.EqualTo(knownY ? 37.25f : (float?)null), "Verify the actual owner setup before any frame adapter can change it.");
                Assert.That(NativeMainActorPoseState.Process.Read(2).NativeYawDegrees, Is.EqualTo(45f));
                Assert.That(NativeMainActorPoseState.Process.Read(2).CompatibleHeading, Is.False);
                var entity = world.GetActorGameEntity(2);
                var movement = entity.GetComponent<ActorMovementController>();
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(chosen % nav.Width, chosen / nav.Width)));
                Assert.That(map.TryGetTile(movement.GetTilePosition(), 1, out var placed), Is.True);
                Assert.That(placed.IsWalkable() && placed.DistanceToNearestObstacle > 1, Is.True);
                Vector3 oldPosition = entity.Transform.Position;
                Quaternion oldRotation = entity.Transform.Rotation;
                var scripts = Get<ScriptManager>();
                using var blocks = new GhostAiFrameBlocks(scripts);
                const uint sourceId = 64263u;
                const ushort tail = 0x8e13;
                globals.Store.Set(tail, 0);
                blocks.Add(sourceId, writer =>
                {
                    GhostAiFrameOp(writer, 27);
                    writer.Write(0);
                    GhostAiFrameOp(writer, 160);
                    // Actual reverse Core schema: Ytile/Xtile/ActorId.
                    GhostAiFrameOp(writer, 21);
                    writer.Write(88);
                    writer.Write(195);
                    writer.Write(-1);
                    GhostAiFrameOp(writer, 23);
                    writer.Write(4);
                    writer.Write(-1);
                    GhostAiFrameOp(writer, 28);
                    writer.Write(1);
                    writer.Write(-1);
                    GhostAiFrameOp(writer, 27);
                    writer.Write(1);
                    GhostAiFrameSet(writer, tail, 99);
                });
                using var probe = new GhostAiFrameProbe(sourceId);
                Assert.That(scripts.TryAddRegisteredScript(sourceId, out var source), Is.True);
                // Real parser/Host160 must accept the actual incoming layer1.
                // Main's old unsupported guard is NOT the native contract.
                scripts.Update(0f);
                Assert.That(probe.EntryRunner, Is.SameAs(source));
                Assert.That(probe.NormalFinished, Is.EqualTo(1));
                Assert.That(scripts.IsRunnerActive(source), Is.False);
                Assert.That(globals.Store.Get(tail), Is.EqualTo(99));
                MiniGameScreen screen = Get<MiniGameHost>().Current;
                Assert.That(screen, Is.Not.Null);
                ((GameObject)Field(screen, "_owner")).GetComponent<MiniGameDriver>().enabled = false;
                GhostHuntRound round = GhostAiFrameRound(screen);
                yield return ReadyTitleGhost(round);
                Assert.That((int)Field(Pal3.Instance, "_ghostNativeFrameRoleId"), Is.EqualTo(2));
                Assert.That((int)Field(Pal3.Instance, "_ghostNativeFrameLayer"), Is.Zero,
                    "A422657→40C60B→410807 explicitly resets native scene-domain layer0 BEFORE editing.");
                Assert.That((bool)Field(round, "_editing"), Is.True);
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2));
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1), "Virtual layer reset must not mutate frozen world controllers.");
                Assert.That(entity.Transform.Position, Is.EqualTo(oldPosition));
                Assert.That(entity.Transform.Rotation, Is.EqualTo(oldRotation));
                Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.False);
                var stageMap = (Tilemap)Field(round, "_map");
                Assert.That(stageMap.GetLayerCount(), Is.EqualTo(1));
                Assert.That(stageMap.GetTilePosition(GhostPosePlayer(round).Logical.ToUnityPosition(), 0), Is.EqualTo(new Vector2Int(195, 88)),
                    "The real post16021 tail uses the current y01 layer0, not incoming q09 NAV1.");
                NativePlayerEntryPose before = round.CaptureNativeFramePlayerPose();
                Assert.That(before.LogicalYGB, Is.EqualTo(knownY ? 37.25f : (float?)null));
                Assert.That(before.NativeYawDegrees, Is.EqualTo(180f));
                Assert.That(before.CompatibleHeading, Is.False, "The real native23 writer keeps discrete heading provenance independently of rawY qualification.");
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(-11.125f), "Editing does not prematurely copy current2 into0.");
                Assert.That(GhostPosePlayer(round).Ground.Y, Is.Not.EqualTo(placed.GameBoxYPosition), "Old q09 layer1 ground529.1131 cannot become y01 ground or rawY.");
                yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
                Assert.That((bool)Field(round, "_editing"), Is.False);
                Assert.That((int)Field(Pal3.Instance, "_ghostNativeFrameRoleId"), Is.Zero);
                Assert.That((int)Field(Pal3.Instance, "_ghostNativeFrameLayer"), Is.Zero);
                NativePlayerEntryPose started = round.CaptureNativeFramePlayerPose();
                Assert.That(started.LogicalYGB, Is.EqualTo(knownY ? 37.25f : (float?)null));
                Assert.That(started.NativeYawDegrees, Is.EqualTo(180f));
                Assert.That(started.CompatibleHeading, Is.False);
                Assert.That(Quaternion.Angle(GhostRecoveryPlayer(round).Root.transform.rotation, Quaternion.Euler(0f, -180f, 0f)), Is.LessThan(.001f));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(knownY ? 37.25f : (float?)null));
                Assert.That(NativeMainActorPoseState.Process.Read(0).NativeYawDegrees, Is.EqualTo(180f));
                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2));
                Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                Assert.That(entity.Transform.Position, Is.EqualTo(oldPosition));
                Assert.That(entity.Transform.Rotation, Is.EqualTo(oldRotation));
                Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.True);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
                Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
                yield return ArmTitleGhostChoice(round);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true }); // actual No/normal Close, not Dispose
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
                GameScene returned = Get<SceneManager>().GetCurrentScene();
                Assert.That(returned, Is.Not.SameAs(world));
                Assert.That(returned.GetSceneInfo().Is("q09", "b"), Is.True);
                Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.Zero);
                var returnedEntity = returned.GetActorGameEntity(0);
                var returnedMovement = returnedEntity.GetComponent<ActorMovementController>();
                Assert.That(returnedMovement.GetCurrentLayerIndex(), Is.Zero, "Native normal scene Load also resets navigation0 before the close tile21.");
                Assert.That(returnedMovement.GetTilePosition(), Is.EqualTo(new Vector2Int(195, 88)));
                Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(knownY ? 37.25f : (float?)null));
                Assert.That(NativeMainActorPoseState.Process.Read(0).NativeYawDegrees, Is.EqualTo(180f));
                Assert.That(NativeMainActorPoseState.Process.Read(0).CompatibleHeading, Is.False);
                Assert.That(Quaternion.Angle(returnedEntity.Transform.Rotation, Quaternion.Euler(0f, -180f, 0f)), Is.LessThan(.001f));
                Assert.That(GhostAiFrameRunners(scripts).Any(runner => runner.ScriptId == 6002u && runner.ScriptDescription == "_q09_b"), Is.True);
                yield return Wait(() => !GhostAiFrameRunners(scripts).Any(runner => runner.ScriptId == 6002u), "normal layer1-source return genuinely runs its original6002 initializer");
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostFrameActualNormalCloseInitializationSubscriberFailureFallsBackToTitleAndFinallyCannotResumeWorld()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var saveMode = new GhostFrameFailureSaveMode();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var cleanup = new GhostAiFrameWorldScope();
            globals.Store.Set(32782, 0);
            GameScene world = SceneStorageLoad("q09", "b");
            var saves = Get<SaveManager>();
            Assert.That(saves.IsRestoring, Is.False);
            Assert.That(Field(saves, "_sceneInitializationFailed"), Is.Null, "This exercises the existing no-active-restore title fallback, not a fake recovery delegate.");
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            yield return ArmTitleGhostChoice(round);
            var host = Get<MiniGameHost>();
            MiniGameScreen screen = GhostScreen(round);
            var waiter = (WaitUntilCanceled)Field(host, "_waiter");
            Assert.That(waiter.ShouldWait(), Is.True);
            Guid locker = (Guid)Field(host, "_locker");
            var states = Get<GameStateManager>();
            Assert.That(((IEnumerable<Guid>)Field(states, "_gamePlayStateLockers")).Contains(locker), Is.True);
            using var observer = new GhostFrameFailureObserver(host);
            using var fault = new GhostFramePostLoadFailure("q09", "b");
            var scenes = Get<SceneManager>();
            var loadOutcomes = new List<bool>();
            Action<bool> trackLoad = success => loadOutcomes.Add(success);
            scenes.SceneLoadFinished += trackLoad;
            try
            {
                yield return null; // a fresh result-choice input frame after the >600ms modal gate
                GhostFrameCaptureOnlyExpectedFailure(() => screen.Advance(0f, new MiniGameInput { Cancel = true }),
                    leaf => ReferenceEquals(leaf, fault.Failure));
                Assert.That(fault.Count, Is.EqualTo(1));
                Assert.That(fault.HadActualScene, Is.True);
                Assert.That(fault.SceneAtFailure, Is.Not.SameAs(world), "Normal Close genuinely reached a new LoadScene allocation before failing.");
                Assert.That(fault.HadClosedHost, Is.True);
                Assert.That(fault.HadInvalidatedLease, Is.True, "The old frame must relinquish command routing before starting real reload/recovery.");
                Assert.That(fault.SceneScriptId, Is.EqualTo(6002u));
                Assert.That(fault.SceneScript, Is.Not.Null);
                Assert.That(loadOutcomes, Is.EqualTo(new[] { false }), "Actual SceneManager.LoadScene reports failure, not a fake End/Close call.");
                Assert.That(observer.TitleRequests, Is.EqualTo(1));
                Assert.That(host.Current, Is.Null);
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(waiter.ShouldWait(), Is.False, "Original Host waiter must be released even when the End delegate throws.");
                Assert.That(Field(host, "_waiter"), Is.Null);
                Assert.That(Field(host, "_nativeGhostScreen"), Is.Null);
                Assert.That(Field(host, "_nativeGhostRound"), Is.Null);
                Assert.That(((IEnumerable<Guid>)Field(states, "_gamePlayStateLockers")).Contains(locker), Is.False);
                Assert.That(Get<MainMenu>().IsInInitView, Is.True);
                Assert.That(Get<MainMenu>().IsOpen, Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(scenes.GetCurrentScene(), Is.Null);
                Assert.That(Get<ScriptManager>().IsRunnerActive(fault.SceneScript), Is.False);
                Assert.That(observer.States.Contains(GameState.Gameplay), Is.False,
                    "Host finally must not overwrite the new title state with a stale normal-close Gameplay return.");
                GhostFrameAssertNoPublishedLease();
                yield return null;
                Assert.That(Get<MainMenu>().IsInInitView, Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(scenes.GetCurrentScene(), Is.Null);
                Assert.That(host.Current, Is.Null);
                Assert.That(observer.TitleRequests, Is.EqualTo(1));
                AssertQaAudioMuted();
            }
            finally
            {
                scenes.SceneLoadFinished -= trackLoad;
            }
        }

        private static void GhostFrameAssertNoPublishedLease()
        {
            Assert.That(Field(Pal3.Instance, "_ghostNativeFrameScreen"), Is.Null);
            Assert.That(Field(Pal3.Instance, "_ghostNativeFrameRound"), Is.Null);
            Assert.That(Field(Pal3.Instance, "_ghostNativeFrameScene"), Is.Null);
            Assert.That((int)Field(Pal3.Instance, "_ghostNativeFrameRoleId"), Is.EqualTo(-1));
            Assert.That((int)Field(Pal3.Instance, "_ghostNativeFrameLayer"), Is.EqualTo(-1));
            Assert.That((bool)Field(Pal3.Instance, "_ghostNativeFrameStarted"), Is.False);
            var source = (NativeSceneScriptSource)Field(Pal3.Instance, "_ghostNativeWorldScriptSource");
            Assert.That(source.File, Is.Null);
            Assert.That(source.Path, Is.Null);
            var frameSource = (NativeSceneScriptSource)Field(Pal3.Instance, "_ghostNativeFrameScriptSource");
            Assert.That(frameSource.File, Is.Null);
            Assert.That(frameSource.Path, Is.Null);
        }

        private static void GhostFrameCaptureOnlyExpectedFailure(Action run, Func<Exception, bool> expected)
        {
            try
            {
                run();
            }
            catch (Exception error)
            {
                Exception[] leaves = GhostFrameFailureLeaves(error).ToArray();
                if (leaves.Length == 1 && expected(leaves[0]))
                    return;
                throw; // never swallow an assertion, second cleanup failure or unrelated product error
            }
            Assert.Fail("Expected the actual formal Host fault to propagate synchronously.");
        }

        private static IEnumerable<Exception> GhostFrameFailureLeaves(Exception error)
        {
            if (error is AggregateException aggregate)
            {
                foreach (Exception child in aggregate.InnerExceptions)
                    foreach (Exception leaf in GhostFrameFailureLeaves(child))
                        yield return leaf;
            }
            else if (error is TargetInvocationException { InnerException: { } inner })
            {
                foreach (Exception leaf in GhostFrameFailureLeaves(inner))
                    yield return leaf;
            }
            else
                yield return error;
        }

        private sealed class GhostFrameFailureObserver : IDisposable,
            ICommandExecutor<GameStateChangedNotification>, ICommandExecutor<ScriptFinishedRunningNotification>,
            ICommandExecutor<GameSwitchToMainMenuCommand>
        {
            private readonly MiniGameHost _host;
            internal MiniGameScreen Opened;
            internal WaitUntilCanceled OpenedWaiter;
            internal readonly List<PalScriptRunner> Canceled = new();
            internal readonly List<PalScriptRunner> Finished = new();
            internal readonly List<GameState> States = new();
            internal int TitleRequests;

            internal GhostFrameFailureObserver(MiniGameHost host)
            {
                _host = host;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(GameStateChangedNotification command)
            {
                States.Add(command.NewState);
                if (command.NewState == GameState.UI && _host.Current is { } opened)
                {
                    Opened = opened;
                    OpenedWaiter = (WaitUntilCanceled)Field(_host, "_waiter");
                }
            }

            public void Execute(ScriptFinishedRunningNotification command)
            {
                if (command.Runner == null)
                    return;
                (command.IsCanceled ? Canceled : Finished).Add(command.Runner);
            }

            public void Execute(GameSwitchToMainMenuCommand command) => TitleRequests++;

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class GhostFrameOpenedFailure : IDisposable
        {
            private readonly MiniGameHost _host;
            private bool _armed = true;
            internal readonly Exception Failure = new InvalidOperationException("Controlled one-shot Ghost Opened subscriber failure");
            internal readonly Delegate[] PriorHandlers;
            internal int Count;
            internal bool HadOriginalHostSetup;

            internal GhostFrameOpenedFailure(MiniGameHost host)
            {
                _host = host;
                PriorHandlers = host.Runtime.Opened.GetInvocationList();
                host.Runtime.Opened += OnOpened;
            }

            private void OnOpened(MiniGameScreen screen)
            {
                if (!_armed)
                    return;
                _armed = false;
                _host.Runtime.Opened -= OnOpened; // allow another admission/recovery before throwing
                Count++;
                var waiter = (WaitUntilCanceled)Field(_host, "_waiter");
                Guid locker = (Guid)Field(_host, "_locker");
                HadOriginalHostSetup = ReferenceEquals(_host.Current, screen) && screen.IsOpen &&
                    Get<GameStateManager>().GetCurrentState() == GameState.UI && waiter != null && waiter.ShouldWait() &&
                    ((IEnumerable<Guid>)Field(Get<GameStateManager>(), "_gamePlayStateLockers")).Contains(locker);
                throw Failure;
            }

            public void Dispose() => _host.Runtime.Opened -= OnOpened;
        }

        private sealed class GhostFramePostLoadFailure : IDisposable, ICommandExecutor<ScenePostLoadingNotification>
        {
            private readonly string _city, _room;
            private bool _armed = true;
            internal readonly Exception Failure = new IOException("Controlled one-shot Ghost normal-close initialization subscriber failure");
            internal int Count;
            internal GameScene SceneAtFailure;
            internal PalScriptRunner SceneScript;
            internal uint SceneScriptId;
            internal bool HadClosedHost, HadInvalidatedLease, HadActualScene;

            internal GhostFramePostLoadFailure(string city, string room)
            {
                _city = city;
                _room = room;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScenePostLoadingNotification command)
            {
                if (!_armed || !command.NewSceneInfo.Is(_city, _room))
                    return;
                _armed = false; // recovery/reload is allowed; this owner throws at most once
                Count++;
                SceneAtFailure = Get<SceneManager>().GetCurrentScene();
                HadActualScene = SceneAtFailure != null && SceneAtFailure.GetSceneInfo().Is(_city, _room);
                SceneScript = command.SceneScript;
                SceneScriptId = command.SceneScriptId;
                HadClosedHost = Get<MiniGameHost>().Current == null;
                HadInvalidatedLease = Field(Pal3.Instance, "_ghostNativeFrameScreen") == null &&
                    Field(Pal3.Instance, "_ghostNativeFrameScene") == null;
                throw Failure; // real public subscriber fault; not an IO-file-read or natural story claim
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class GhostFrameFailureSaveMode : IDisposable
        {
            private readonly SaveManager _manager = Get<SaveManager>();
            private readonly bool _before;

            internal GhostFrameFailureSaveMode()
            {
                _before = _manager.IsAutoSaveEnabled;
                _manager.IsAutoSaveEnabled = false;
            }

            public void Dispose() => _manager.IsAutoSaveEnabled = _before;
        }
    }
}
#endif
