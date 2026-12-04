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
    using Camera;
    using BattleEditor;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using GamePlay;
    using Input;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Script.Waiter;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Model = global::Pal3.Battle;
    using V = Core.Primitives.GameBoxVector3;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiFrameActualQ09ChoiceRetiresItsInstantTailAndCopiesRoleTwoOnlyAtStartThenReallyReloads()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var worldCleanup = new GhostAiFrameWorldScope();
            using var mouse = new GhostAiFrameContinueMouse();
            globals.Store.Set(32782, 0); // only story gate setup is controlled; actual3012 bytes remain unchanged
            GameScene original = SceneStorageLoad("q09", "b");
            var entry = original.GetSceneObject(51);
            Assert.That((int)entry.ObjectInfo.Type, Is.Zero);
            Assert.That(entry.ObjectInfo.ScriptId, Is.EqualTo(3012u));
            Assert.That(entry.ObjectInfo.LinkedObjectId, Is.EqualTo(ushort.MaxValue));
            Assert.That(entry.ObjectInfo.Parameters.All(value => value == 0), Is.True);
            Assert.That(entry.ObjectInfo.Times, Is.EqualTo(255));
            Assert.That(entry.IsActivated, Is.True);
            Pal3.Instance.Execute(new ActorSetYPositionCommand(0, -11.125f));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 1)); // distinct native45 sentinel remains untouched until Start
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(2));
            // Put the real source actor at original3012's own pre-choice path
            // endpoint; do not bypass its actual20 parser/waiter/210/65.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 195, 96));
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "settle any real var0 trigger before accepting the original entry");
            globals.Store.Set(32782, 1);
            var scripts = Get<ScriptManager>();
            scripts.NativeInteractions.Update(); // explicit admitted-world D setup, never a getter side effect
            Assert.That(scripts.NativeInteractions.ObjectCount, Is.Zero);
            Assert.That(scripts.NativeInteractions.ScriptCount, Is.Zero, "Exclude unrelated stored owners before the one real3012 registration.");
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.True);
            using var probe = new GhostAiFrameProbe(3012u);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(51)); // real type0->registered own script
            var dialogue = Get<DialogueManager>();
            var choices = (Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas");
            yield return Wait(() => choices.enabled && choices.GetComponentsInChildren<Button>().Count(b => b.gameObject.activeInHierarchy) >= 2,
                "actual3012 reaches its original entering-Yongan choices");
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2));
            // Real178 AFTER the actual path20 has completed. The path may have
            // correctly invalidated a prior rawY; do not seed37 before that writer.
            Pal3.Instance.Execute(new ActorSetYPositionCommand(2, 37f));
            IGameEntity oldRole2 = original.GetActorGameEntity(2);
            Vector3 frozenPosition = oldRole2.Transform.Position;
            Quaternion frozenRotation = oldRole2.Transform.Rotation;
            var buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).ToArray();
            Assert.That(buttons.Length, Is.EqualTo(2));
            string enter = buttons[0].GetComponentInChildren<TextMeshProUGUI>().text;
            Assert.That(enter, Does.Contain("永安"));
            Assert.That(enter, Does.Not.Contain("不"));
            buttons[0].GetComponentInChildren<Button>().onClick.Invoke(); // real original choice0 listener
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.Zero);
            float timeout = Time.realtimeSinceStartup + 30f;
            while (Get<MiniGameHost>().Current == null && Time.realtimeSinceStartup < timeout)
                yield return mouse.ContinueDialogue(); // actual mapped Cutscene left-click, outside the future game Board
            Assert.That(Get<MiniGameHost>().Current, Is.Not.Null, "Actual3012 instructions138 continue into160; do not call OpenTitleGhost here.");
            MiniGameScreen screen = Get<MiniGameHost>().Current;
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            GhostHuntRound round = GhostAiFrameRound(screen);
            yield return ReadyTitleGhost(round);
            Assert.That(probe.EntryRunner, Is.Not.Null);
            Assert.That(probe.EntryRunner.ScriptId, Is.EqualTo(3012u));
            Assert.That(probe.NormalFinished, Is.EqualTo(1));
            Assert.That(scripts.IsRunnerActive(probe.EntryRunner), Is.False);
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(scripts.NativeInteractions.ObjectCount, Is.Zero);
            Assert.That(scripts.NativeInteractions.ScriptCount, Is.EqualTo(1));
            Assert.That(scripts.NativeInteractions.ContainsScript(probe.EntryRunner), Is.True);
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.False, "517F73 editing skips player D: the retired3012 is still in the STORED registry.");
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.False);
            Assert.That(scripts.NativeInteractions.ScriptCount, Is.EqualTo(1), "Contact getter must not secretly prune an inactive runner while editing.");
            Assert.That((string)Field(scripts, "_currentSceneScriptFile"), Does.EndWith("y01.sce").IgnoreCase);
            Assert.That((string)Field(probe.EntryRunner, "_scriptFile"), Does.EndWith("q09.sce").IgnoreCase,
                "Already-running q09 decoder keeps its source while new RunScript resolves y01.");
            SceFile y01 = (SceFile)Field(scripts, "_currentSceFile");
            Assert.That(y01.ScriptBlocks.Values.Any(block => block.Description == "_y01_1"), Is.False);
            Assert.That(y01.ScriptBlocks.ContainsKey(1601u), Is.True);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(original), "Open is a virtual frame; it does not fake an ordinary world SceneLoad.");
            Assert.That(oldRole2.Transform.Position, Is.EqualTo(frozenPosition));
            Assert.That(oldRole2.Transform.Rotation, Is.EqualTo(frozenRotation));
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2));
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(-11.125f));
            Assert.That(NativeMainActorPoseState.Process.Read(0).NativeYawDegrees, Is.EqualTo(45f));
            Assert.That(NativeMainActorPoseState.Process.Read(2).LogicalYGB, Is.EqualTo(37f));
            Assert.That(NativeMainActorPoseState.Process.Read(2).NativeYawDegrees, Is.EqualTo(180f));
            var framePose = round.CaptureNativeFramePlayerPose();
            Assert.That(framePose.LogicalYGB, Is.EqualTo(37f));
            Assert.That(framePose.NativeYawDegrees, Is.EqualTo(180f));
            var map = (Tilemap)Field(round, "_map");
            Vector2Int tile = map.GetTilePosition(GhostPosePlayer(round).Logical.ToUnityPosition(), 0);
            Assert.That(tile, Is.EqualTo(new Vector2Int(195, 88)), "Original post160 tile21 routes to the Stage player, not frozen q09.");
            Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.False, "Tail28active1 must not draw the editing player.");
            Vector3 cursor = (Vector3)Field(round, "_position");
            round.SetNativeFramePlayerTile(195, 88, 37f); // repeat same real endpoint to separate player/cursor ownership
            Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(cursor));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            Assert.That((bool)Field(round, "_editing"), Is.False);
            Assert.That(scripts.NativeInteractions.ObjectCount, Is.Zero);
            Assert.That(scripts.NativeInteractions.ScriptCount, Is.Zero, "Actual Start's first admitted player D retires the now-inactive exact3012 instance.");
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.True);
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.EqualTo(2), "Start selects0 in the native frame domain, never cycles frozen world204/entities.");
            Assert.That(oldRole2.Transform.Position, Is.EqualTo(frozenPosition));
            Assert.That(oldRole2.Transform.Rotation, Is.EqualTo(frozenRotation));
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(37f));
            Assert.That(NativeMainActorPoseState.Process.Read(0).NativeYawDegrees, Is.EqualTo(180f));
            Assert.That(GhostPosePlayer(round).Logical.Y, Is.EqualTo(37f));
            // The real -1 command preprocessor must resolve CURRENT FRAME0,
            // independently of the still-bound frozen world role2.
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(-1, 2));
            Assert.That(round.CaptureNativeFramePlayerPose().NativeYawDegrees, Is.EqualTo(90f));
            Assert.That(NativeMainActorPoseState.Process.Read(0).NativeYawDegrees, Is.EqualTo(90f));
            Assert.That(NativeMainActorPoseState.Process.Read(2).NativeYawDegrees, Is.EqualTo(180f));
            Assert.That(oldRole2.Transform.Rotation, Is.EqualTo(frozenRotation));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(-1, 99));
            Assert.That(round.CaptureNativeFramePlayerPose().NativeYawDegrees, Is.EqualTo(90f), "Native invalid23 is handled no-op, not a frozen-world fallback.");
            Assert.That(GhostRecoveryPlayer(round).Root.transform.forward.y, Is.EqualTo(0f).Within(.00001f));
            Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.True);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true }); // real failure/RetryChoice
            yield return TitleGhostFrame(round);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            yield return ArmTitleGhostChoice(round);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true }); // actual No/normal frame close
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            GameScene returned = Get<SceneManager>().GetCurrentScene();
            Assert.That(returned, Is.Not.SameAs(original), "Normal Close really reloads world OnLoad/entry, not just shows old allocations.");
            Assert.That(returned.GetSceneInfo().Is("q09", "b"), Is.True);
            Assert.That(Get<PlayerActorManager>().GetPlayerActorId(), Is.Zero);
            var returnedRole = returned.GetActorGameEntity(0);
            var movement = returnedRole.GetComponent<ActorMovementController>();
            Assert.That(movement.GetTilePosition(), Is.EqualTo(new Vector2Int(195, 88)));
            Assert.That(NativeMainActorPoseState.Process.Read(0).LogicalYGB, Is.EqualTo(37f));
            Assert.That(NativeMainActorPoseState.Process.Read(0).NativeYawDegrees, Is.EqualTo(90f));
            Assert.That((string)Field(scripts, "_currentSceneScriptFile"), Does.EndWith("q09.sce").IgnoreCase);
            Assert.That(GhostAiFrameRunners(scripts).Any(r => r.ScriptId == 6002u && r.ScriptDescription == "_q09_b"), Is.True,
                "Inspect the actually queued/started world entry before a later outer update legitimately consumes it.");
            var camera = Get<CameraManager>();
            Assert.That(Field(camera, "_lookAtGameEntity"), Is.Null, "Ordinary following is represented by no scripted-focus target, preserving user orbit.");
            Assert.That((Vector3)Field(camera, "_lastLookAtPoint"), Is.EqualTo(returnedRole.Transform.Position));
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
            // A controlled repeat of ONLY the binding sink separates its lack
            // of resets from camera initialization legitimately done by Load.
            Vector3 priorVelocity = (Vector3)Field(camera, "_cameraMoveVelocity");
            bool priorReset = (bool)Field(camera, "_shouldResetVelocity");
            object token = Field(camera, "_scriptCameraAnimationCts");
            try
            {
                GhostMechanicsSet(camera, "_cameraMoveVelocity", new Vector3(3.25f, 4.5f, 5.75f));
                GhostMechanicsSet(camera, "_shouldResetVelocity", false);
                camera.BindGhostNativePlayer();
                Assert.That((Vector3)Field(camera, "_cameraMoveVelocity"), Is.EqualTo(new Vector3(3.25f, 4.5f, 5.75f)));
                Assert.That((bool)Field(camera, "_shouldResetVelocity"), Is.False);
                Assert.That(Field(camera, "_scriptCameraAnimationCts"), Is.SameAs(token));
            }
            finally
            {
                GhostMechanicsSet(camera, "_cameraMoveVelocity", priorVelocity);
                GhostMechanicsSet(camera, "_shouldResetVelocity", priorReset);
            }
            yield return Wait(() => !GhostAiFrameRunners(scripts).Any(r => r.ScriptId == 6002u), "real returned-world entry completes normally");
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(returned));
            // User-facing regression: a nonnull scripted focus would return
            // before actual orbit input even when its binding sink looks right.
            // Current real bindings are A/D, not the earlier review's Q/E label.
            // Resolve the installed action's own key; do not rebind it or call Rotate.
            yield return GhostAiFrameAssertActualOrbitInput(camera);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiFrameRealPost160RegisteredWaitBlocksContactButAnUnregisteredLiveWaitDoesNot()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var worldCleanup = new GhostAiFrameWorldScope();
            SceneStorageLoad("q09", "b");
            var scripts = Get<ScriptManager>();
            scripts.NativeInteractions.Update();
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.True);
            using var blocks = new GhostAiFrameBlocks(scripts);
            const uint registeredId = 64016u, unregisteredId = 64017u;
            const ushort marker = 0x8ffe;
            globals.Store.Set(marker, 0);
            blocks.Add(registeredId, w =>
            {
                GhostAiFrameOp(w, 160);
                GhostAiFrameOp(w, 1);
                w.Write(30f);
                GhostAiFrameSet(w, marker, 99);
            });
            blocks.Add(unregisteredId, w =>
            {
                GhostAiFrameOp(w, 1);
                w.Write(30f);
            });
            Assert.That(scripts.TryAddRegisteredScript(registeredId, out var registered), Is.True);
            Assert.That(scripts.TryAddScript(unregisteredId, false, out var unregistered), Is.True);
            yield return Wait(() => Get<MiniGameHost>().Current != null, "real registered source reaches160 then its actual30-second waiter");
            MiniGameScreen screen = Get<MiniGameHost>().Current;
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            GhostHuntRound round = GhostAiFrameRound(screen);
            yield return ReadyTitleGhost(round);
            Assert.That(scripts.IsRunnerActive(registered), Is.True);
            Assert.That(scripts.IsRunnerActive(unregistered), Is.True);
            Assert.That(scripts.NativeInteractions.ContainsScript(registered), Is.True);
            Assert.That(scripts.NativeInteractions.ContainsScript(unregistered), Is.False);
            Assert.That(scripts.NativeInteractions.ScriptCount, Is.EqualTo(1));
            Assert.That(globals.Store.Get(marker), Is.Zero);
            Assert.That(screen.Context.GhostPlayerContactAllowed(screen), Is.False);
            var waiters = (IList)Field(registered, "_waiters");
            Assert.That(waiters.Count, Is.EqualTo(1));
            var actualWaiter = (IScriptRunnerWaiter)waiters[0];
            Assert.That(actualWaiter.ShouldWait(0f), Is.True);
            Assert.That((bool)Field(round, "_editing"), Is.True);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            Assert.That((bool)Field(round, "_editing"), Is.False, "This negative must reach an actual playing D phase; toggling input while editing cannot run D.");
            Assert.That(scripts.IsRunnerActive(registered), Is.True);
            Assert.That(scripts.NativeInteractions.ScriptCount, Is.EqualTo(1), "Real post160 waiter still blocks the FIRST playing D cleanup.");
            Assert.That(screen.Context.GhostPlayerContactAllowed(screen), Is.False);
            object contactActor = GhostRecoveryNormal(round);
            AiActor contactAi = GhostAiStateOf(contactActor);
            Assert.That(contactAi.Type, Is.InRange(1, 3));
            GhostAiFramePlaceEligibleContact(round, contactActor, relocateOtherActors: true);
            int beforeContact = (int)Field(round, "_hp");
            int contactDamage = contactAi.Type == 1 ? 3 : contactAi.Type == 2 ? 5 : 7;
            Assert.That(beforeContact, Is.GreaterThan(contactDamage));
            yield return TitleGhostFrame(round); // normal full H, no direct Contact/TryGhostPlayerContact call
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(beforeContact), "A genuinely registered alive waiter must suppress the actual H contact damage, not just its provider bool.");
            Assert.That(contactAi.Recovery.Busy, Is.False);
            Assert.That(contactAi.Recovery.FixedStopped, Is.False, "The negative contact leg must not be masked by a fixed-action freeze.");
            Assert.That(contactAi.Position, Is.EqualTo(GhostPosePlayer(round).Logical));
            Assert.That(contactAi.RenderY, Is.EqualTo(GhostPosePlayer(round).Render.Y));
            Assert.That(scripts.NativeInteractions.ScriptCount, Is.EqualTo(1));
            round.SetNativeFrameInput(false);
            scripts.CancelScriptsWaitingFor(actualWaiter); // scoped source cancellation, not Close/ClearScripts
            Assert.That(scripts.IsRunnerActive(unregistered), Is.True);
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.False, "Getter does not prune a retired registered instance.");
            yield return TitleGhostFrame(round, .125f);
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.False, "Native inputfalse skips D even though actor/world callbacks continue.");
            GhostAiFramePlaceEligibleContact(round, contactActor, relocateOtherActors: false);
            round.SetNativeFrameInput(true);
            yield return TitleGhostFrame(round); // actual player D prunes, then SAME normal H admits contact
            Assert.That(scripts.NativeInteractions.IsContactClear, Is.True);
            Assert.That(screen.Context.GhostPlayerContactAllowed(screen), Is.True,
                "A genuinely alive unregistered source is not an interaction registry owner.");
            Assert.That(scripts.IsRunnerActive(unregistered), Is.True);
            Assert.That(globals.Store.Get(marker), Is.Zero);
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(beforeContact - contactDamage), "Unregistered alive source must not block the actual H damage after the registered owner is retired.");
            Assert.That(contactAi.Recovery.Busy, Is.True);
            Assert.That(contactAi.Recovery.Phase, Is.EqualTo(1));
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("z05"));
            Assert.That(((GhostHuntRecovery)Field(round, "_recovery")).Player.HurtRemaining, Is.GreaterThan(0f));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiFrameFormalCombatWithoutScriptClosesOnlyGhostAndReturnsGameplayWithoutReloadingItsWorld()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var worldCleanup = new GhostAiFrameWorldScope();
            using var battle = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene(); // real installedm01 world/battle-map, before entering Ghost
            GameScene world = Get<SceneManager>().GetCurrentScene();
            var scripts = Get<ScriptManager>();
            string worldSource = (string)Field(scripts, "_currentSceneScriptFile");
            using var blocks = new GhostAiFrameBlocks(scripts);
            const uint worldProbeId = 64018u;
            const ushort worldMarker = 0x8ffc;
            globals.Store.Set(worldMarker, 0);
            blocks.Add(worldProbeId, w => GhostAiFrameSet(w, worldMarker, 23));
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            MiniGameScreen screen = GhostScreen(round);
            Assert.That(Get<ScriptManager>().GetNumberOfRunningScripts(), Is.Zero);
            Model.BattleSession session = EnterTitleBattle(enemy); // actual public80/coordinator/EnterBattle
            var coordinator = Get<BattleCoordinator>();
            var context = (BattleContext)Field(coordinator, "_activeBattle");
            Assert.That(coordinator.HasActiveBattle, Is.True);
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world), "Combat interruption must not run normal Ghost Close/reload.");
            Assert.That(context.ScriptWaiter.ShouldWait(), Is.True, "Host disposal must not cancel the newly installed battle waiter.");
            screen.Advance(1000f, new MiniGameInput { Alternate = true });
            Assert.That(coordinator.HasActiveBattle, Is.True);
            yield return GhostAiFrameCompleteBattle(session);
            Assert.That(coordinator.HasActiveBattle, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay), "Specific old Ghost UI is gone; do not return to an empty UI state.");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That((string)Field(Get<ScriptManager>(), "_currentSceneScriptFile"), Is.EqualTo(worldSource),
                "Combat interruption must restore the actual world source without a normal Ghost reload.");
            Assert.That(scripts.TryAddRegisteredScript(worldProbeId, out var newWorldRunner), Is.True,
                "A NEW registered interaction resolves the restored world source, not just a renamed private source path.");
            Assert.That((string)Field(newWorldRunner, "_scriptFile"), Is.EqualTo(worldSource));
            yield return Wait(() => globals.Store.Get(worldMarker) == 23 && !scripts.IsRunnerActive(newWorldRunner),
                "new actual world-source script executes after no-runner Combat return");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiFrameActual160Then80KeepsItsBattleWaiterAndResumesTheSameSourceAfterVictory()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var worldCleanup = new GhostAiFrameWorldScope();
            using var battle = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            GameScene world = Get<SceneManager>().GetCurrentScene();
            var scripts = Get<ScriptManager>();
            string worldSource = (string)Field(scripts, "_currentSceneScriptFile");
            using var blocks = new GhostAiFrameBlocks(scripts);
            const uint sourceId = 64080u, worldProbeId = 64081u;
            const ushort marker = 0x8ffd, worldMarker = 0x8ffb, beforeFrame = 0x8ffa, afterLoad = 0x8ff9;
            globals.Store.Set(marker, 0);
            globals.Store.Set(worldMarker, 0);
            globals.Store.Set(beforeFrame, 0);
            globals.Store.Set(afterLoad, 0);
            blocks.Add(worldProbeId, w => GhostAiFrameSet(w, worldMarker, 31));
            blocks.Add(sourceId, w =>
            {
                GhostAiFrameControl(w, false); // actual source27(0), before native CG Load/Init writes global1
                GhostAiFrameSet(w, beforeFrame, 11);
                GhostAiFrameOp(w, 160);
                GhostAiFrameSet(w, afterLoad, 12); // observe AFTER160 fully returned, before battle80
                GhostAiFrameOp(w, 80);
                for (int i = 0; i < 5; i++)
                    w.Write(0u); // reverse constructor order, monster6..2
                w.Write(enemy); // monster1
                GhostAiFrameSet(w, marker, 99);
            });
            using var probe = new GhostAiFrameProbe(sourceId);
            using var controls = new GhostAiFrameControlProbe(sourceId, beforeFrame, afterLoad);
            Assert.That(scripts.TryAddRegisteredScript(sourceId, out var source), Is.True);
            var coordinator = Get<BattleCoordinator>();
            yield return Wait(() => coordinator.HasActiveBattle, "same controlled source executes27(0)→160→actual80 before its real battle waiter");
            Assert.That(controls.InputAtCheckpoint.Count, Is.EqualTo(2));
            Assert.That(controls.InputAtCheckpoint[beforeFrame], Is.False, "Actual parsed27(0) must have disabled world data before the next source command.");
            Assert.That(controls.InputAtCheckpoint[afterLoad], Is.True, "Native CG Load/Init must overwrite the old script's0 with shared global1 BEFORE80, not at battle exit.");
            Assert.That(controls.RunnerAtCheckpoint[beforeFrame], Is.SameAs(source));
            Assert.That(controls.RunnerAtCheckpoint[afterLoad], Is.SameAs(source));
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
            Assert.That(probe.EntryRunner, Is.SameAs(source));
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That(scripts.IsRunnerActive(source), Is.True);
            Assert.That(probe.NormalFinished, Is.Zero);
            Assert.That(globals.Store.Get(marker), Is.Zero);
            var context = (BattleContext)Field(coordinator, "_activeBattle");
            Assert.That(context.EnemyIds[0], Is.EqualTo(enemy));
            Assert.That(context.ScriptWaiter.ShouldWait(), Is.True);
            Assert.That(((IList)Field(source, "_waiters")).Cast<object>().Any(w => ReferenceEquals(w, context.ScriptWaiter)), Is.True);
            var manager = Get<BattleManager>();
            Model.BattleSession session = manager.Session;
            Assert.That(session, Is.Not.Null);
            var preview = (BattlePreview)Field(manager, "_view");
            preview.Audio.PlaybackEnabled = false;
            preview.Effects.AudioPlaybackEnabled = false;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            session.SetAutomatic(Model.BattleSide.Enemy, false);
            session.SetAutomatic(Model.BattleSide.Ally, false);
            yield return GhostAiFrameCompleteBattle(session);
            Assert.That(context.ScriptWaiter.ShouldWait(), Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True, "The native global1 baseline survives Ghost disposal and actual victory.");
            Assert.That(scripts.IsRunnerActive(source), Is.True, "No outer script update was manually run during synchronous settlement.");
            Assert.That(globals.Store.Get(marker), Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene),
                "Real pending source keeps normal ResumeGame guard, then continues; it must not be canceled or forced into Gameplay.");
            yield return Wait(() => globals.Store.Get(marker) == 99 && probe.NormalFinished == 1,
                "real original source resumes AFTER the battle waiter and retires normally");
            Assert.That(scripts.IsRunnerActive(source), Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True, "Finishing the original source must not resurrect its pre160 disable and lock the returned world.");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That((string)Field(scripts, "_currentSceneScriptFile"), Is.EqualTo(worldSource));
            Assert.That(scripts.TryAddRegisteredScript(worldProbeId, out var newWorldRunner), Is.True);
            Assert.That((string)Field(newWorldRunner, "_scriptFile"), Is.EqualTo(worldSource));
            yield return Wait(() => globals.Store.Get(worldMarker) == 31 && !scripts.IsRunnerActive(newWorldRunner),
                "a new interaction uses the restored source after the ORIGINAL battle-waiting decoder completed");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiFramePost160DisableSurvivesActualVictoryUntilTheSameSourceReenablesInput()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var globals = new GhostAiFrameGlobals();
            using var worldCleanup = new GhostAiFrameWorldScope();
            using var battle = new TitleBattleScope();
            uint enemy = PrepareTitleBattleScene();
            GameScene world = Get<SceneManager>().GetCurrentScene();
            var scripts = Get<ScriptManager>();
            string worldSource = (string)Field(scripts, "_currentSceneScriptFile");
            using var blocks = new GhostAiFrameBlocks(scripts);
            const uint sourceId = 64082u, worldProbeId = 64083u;
            const ushort beforeFrame = 0x8ff8, afterLoad = 0x8ff7, disabledInFrame = 0x8ff6,
                resumedDisabled = 0x8ff5, final = 0x8ff4, worldMarker = 0x8ff3;
            foreach (ushort id in new[] { beforeFrame, afterLoad, disabledInFrame, resumedDisabled, final, worldMarker })
                globals.Store.Set(id, 0);
            blocks.Add(worldProbeId, w => GhostAiFrameSet(w, worldMarker, 41));
            blocks.Add(sourceId, w =>
            {
                GhostAiFrameControl(w, false);
                GhostAiFrameSet(w, beforeFrame, 1);
                GhostAiFrameOp(w, 160);
                GhostAiFrameSet(w, afterLoad, 2);
                GhostAiFrameControl(w, false); // legitimate decoded native-frame27 last writer, after native Load1
                GhostAiFrameSet(w, disabledInFrame, 3);
                GhostAiFrameOp(w, 80);
                for (int i = 0; i < 5; i++)
                    w.Write(0u);
                w.Write(enemy);
                GhostAiFrameSet(w, resumedDisabled, 4);
                GhostAiFrameOp(w, 1);
                w.Write(10f); // real, observable post-battle script waiter BEFORE its explicit27(1)
                GhostAiFrameControl(w, true);
                GhostAiFrameSet(w, final, 99);
            });
            using var probe = new GhostAiFrameProbe(sourceId);
            using var controls = new GhostAiFrameControlProbe(sourceId, beforeFrame, afterLoad, disabledInFrame, resumedDisabled, final);
            Assert.That(scripts.TryAddRegisteredScript(sourceId, out var source), Is.True);
            var coordinator = Get<BattleCoordinator>();
            yield return Wait(() => coordinator.HasActiveBattle, "controlled source27(0)→160→27(0)→80 enters actual Combat");
            Assert.That(probe.EntryRunner, Is.SameAs(source));
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That(controls.InputAtCheckpoint.Count, Is.EqualTo(3));
            Assert.That(controls.InputAtCheckpoint[beforeFrame], Is.False);
            Assert.That(controls.InputAtCheckpoint[afterLoad], Is.True);
            Assert.That(controls.InputAtCheckpoint[disabledInFrame], Is.False, "The later actual source27 must win over native CG initialization, without world PGP dispatch from the UI.");
            Assert.That(controls.RunnerAtCheckpoint[disabledInFrame], Is.SameAs(source));
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.False);
            Assert.That(scripts.IsRunnerActive(source), Is.True);
            Assert.That(probe.NormalFinished, Is.Zero);
            Assert.That(globals.Store.Get(resumedDisabled), Is.Zero);
            var context = (BattleContext)Field(coordinator, "_activeBattle");
            Assert.That(context.EnemyIds[0], Is.EqualTo(enemy));
            Assert.That(context.ScriptWaiter.ShouldWait(), Is.True);
            Assert.That(((IList)Field(source, "_waiters")).Cast<object>().Any(w => ReferenceEquals(w, context.ScriptWaiter)), Is.True);
            var manager = Get<BattleManager>();
            Model.BattleSession session = manager.Session;
            Assert.That(session, Is.Not.Null);
            var preview = (BattlePreview)Field(manager, "_view");
            preview.Audio.PlaybackEnabled = false;
            preview.Effects.AudioPlaybackEnabled = false;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            session.SetAutomatic(Model.BattleSide.Enemy, false);
            session.SetAutomatic(Model.BattleSide.Ally, false);
            yield return GhostAiFrameCompleteBattle(session);
            Assert.That(context.ScriptWaiter.ShouldWait(), Is.False);
            Assert.That(scripts.IsRunnerActive(source), Is.True);
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.False,
                "Actual battle return must not unconditionally enable1 and erase the legitimate post160 last writer.");
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            yield return Wait(() => globals.Store.Get(resumedDisabled) == 4, "same actual source resumes after its battle waiter and reaches a real10-second observation wait");
            Assert.That(controls.InputAtCheckpoint[resumedDisabled], Is.False);
            Assert.That(controls.RunnerAtCheckpoint[resumedDisabled], Is.SameAs(source));
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.False);
            Assert.That(scripts.IsRunnerActive(source), Is.True);
            Assert.That(probe.NormalFinished, Is.Zero);
            Assert.That(globals.Store.Get(final), Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            var waiters = (IList)Field(source, "_waiters");
            Assert.That(waiters.Count, Is.EqualTo(1));
            Assert.That(waiters[0], Is.InstanceOf<WaitUntilTime>());
            Assert.That(((IScriptRunnerWaiter)waiters[0]).ShouldWait(0f), Is.True,
                "The source's explicit27(1) has not run; observe its real pending waiter instead of racing ScriptFinished.");
            Assert.That((string)Field(scripts, "_currentSceneScriptFile"), Is.EqualTo(worldSource));
            // Let the actual world clock/ScriptManager expire the real timer.
            // No cancellation, direct waiter advancement or fake ResumeGame.
            yield return Wait(() => globals.Store.Get(final) == 99 && probe.NormalFinished == 1,
                "same source's real27(1) finally reenables control and then retires normally");
            Assert.That(controls.InputAtCheckpoint[final], Is.True);
            Assert.That(controls.RunnerAtCheckpoint[final], Is.SameAs(source));
            Assert.That(scripts.IsRunnerActive(source), Is.False);
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(world));
            Assert.That((string)Field(scripts, "_currentSceneScriptFile"), Is.EqualTo(worldSource));
            Assert.That(scripts.TryAddRegisteredScript(worldProbeId, out var newWorldRunner), Is.True);
            Assert.That((string)Field(newWorldRunner, "_scriptFile"), Is.EqualTo(worldSource));
            yield return Wait(() => globals.Store.Get(worldMarker) == 41 && !scripts.IsRunnerActive(newWorldRunner),
                "post-enable new interaction still executes from the restored actual world source");
            AssertQaAudioMuted();
        }

        private static GhostHuntRound GhostAiFrameRound(MiniGameScreen screen) =>
            ((IEnumerable)Field(screen, "_owned")).OfType<GhostHuntRound>().Single();

        private static IEnumerable<PalScriptRunner> GhostAiFrameRunners(ScriptManager manager) =>
            ((IEnumerable<PalScriptRunner>)Field(manager, "_pendingScripts"))
                .Concat((IEnumerable<PalScriptRunner>)Field(manager, "_runningScripts"));

        private sealed class GhostAiFrameWorldScope : IDisposable
        {
            public void Dispose()
            {
                try
                {
                    Get<MiniGameHost>().Current?.Dispose();
                }
                finally
                {
                    Call(Get<ScriptManager>(), "ClearScripts");
                    Get<DialogueManager>().Execute(new ResetGameStateCommand());
                    SceneStorageLoad("q09", "b"); // real source/scene cleanup, not a fake PostLoading notification
                }
            }
        }

        private sealed class GhostAiFrameGlobals : IDisposable
        {
            internal readonly IUserVariableStore<ushort, int> Store = Get<IUserVariableStore<ushort, int>>();
            private readonly Dictionary<ushort, int> _before;

            internal GhostAiFrameGlobals() => _before = Store.ToDictionary(pair => pair.Key, pair => pair.Value);

            public void Dispose() => ((UserVariableManager)Store).RestoreGlobals(_before); // includes previously absent keys
        }

        private sealed class GhostAiFrameContinueMouse : IDisposable
        {
            private readonly Mouse _previous = Mouse.current;
            private readonly Mouse _owned = InputSystem.AddDevice<Mouse>();

            internal IEnumerator ContinueDialogue()
            {
                // Cutscene.Continue is genuinely bound to Mouse leftButton.
                // Outside Board avoids leaking a Primary/placement into fresh UI.
                InputSystem.QueueStateEvent(_owned, new MouseState { position = new Vector2(-100, -100) }.WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(_owned, new MouseState { position = new Vector2(-100, -100) });
                yield return null;
            }

            public void Dispose()
            {
                InputSystem.RemoveDevice(_owned);
                _previous?.MakeCurrent();
            }
        }

        private static void GhostAiFramePlaceEligibleContact(GhostHuntRound round, object contactActor, bool relocateOtherActors)
        {
            // Controlled original contact qualifications on actual installed
            // actors. This is not natural AI walking into the player.
            var map = (Tilemap)Field(round, "_map");
            if (relocateOtherActors)
            {
                Vector3 safe = GhostMechanicsFreePoint(round); // real raw NAV/owner/wall-qualified point
                Vector2Int tile = map.GetTilePosition(safe, 0);
                V player = (V)Call(round, "NativeSpawnTileCenter", tile.x, tile.y);
                player.Y = GhostPosePlayer(round).Logical.Y;
                GhostAiPlacePlayer(round, player);
                Vector3 remote = GhostMechanicsFreePoint(round, player.ToUnityPosition());
                Vector2Int remoteTile = map.GetTilePosition(remote, 0);
                V away = (V)Call(round, "NativeSpawnTileCenter", remoteTile.x, remoteTile.y);
                away.Y = 0f;
                foreach (object other in GhostMechanicsList(round, "_ghosts"))
                {
                    if (ReferenceEquals(other, contactActor))
                        continue;
                    GhostAiPlaceGhost(round, other, away);
                    AiActor otherAi = GhostAiStateOf(other);
                    otherAi.Recovery.ActorEnabled = true;
                    otherAi.Recovery.FixedStopped = false; // leave the other H actors running, never all Park
                }
            }
            var recovery = (GhostHuntRecovery)Field(round, "_recovery");
            recovery.Player.Present = true;
            recovery.Player.Protected = false;
            recovery.Player.HurtRemaining = 0f;
            GhostMechanicsSet(round, "_mirror", 0f);
            GhostMechanicsSet(round, "_throwRemaining", 0f);
            round.SetNativeFramePlayerActive(true);
            round.SetNativeFrameInput(true);
            GhostRecoveryPlayer(round).SetAction("c01", restart: true);
            AiActor actor = GhostAiStateOf(contactActor);
            GhostAiPlaceGhost(round, contactActor, GhostPosePlayer(round).Logical);
            actor.HomeX = actor.Position.X;
            actor.HomeZ = actor.Position.Z;
            actor.State = 1;
            actor.Behavior = 0;
            actor.Bait = null;
            actor.Velocity = actor.Desired = actor.Steer = new V();
            actor.MirrorLatch = actor.HurtLatch = false;
            actor.TrapRemaining = 0f;
            actor.Recovery.ActorEnabled = true;
            actor.Recovery.InfoActive = true;
            actor.Recovery.Busy = false;
            actor.Recovery.FixedStopped = false;
            Assert.That(GhostMechanicsList(round, "_ghosts").Cast<object>()
                .Any(other => !ReferenceEquals(other, contactActor) && GhostAiStateOf(other).Recovery.ActorEnabled &&
                    !GhostAiStateOf(other).Recovery.FixedStopped && !GhostAiStateOf(other).Recovery.Busy), Is.True,
                "Contact setup must retain at least one OTHER admitted H actor, rather than pausing the entire bank.");
            Assert.That(actor.RenderY, Is.EqualTo(GhostPosePlayer(round).Render.Y));
        }

        private static IEnumerator GhostAiFrameAssertActualOrbitInput(CameraManager camera)
        {
            using var keyboard = new GhostAiFrameOrbitKeyboard();
            yield return null; // real InputSystem resolves this newly added device
            var actions = (PlayerInputActions)Field(camera, "_inputActions");
            Assert.That(actions.Gameplay.enabled, Is.True);
            Assert.That((bool)Field(camera, "_cameraFollowPlayer"), Is.True);
            Assert.That((bool)Field(camera, "_freeToRotate"), Is.True, "Actual returned city scene admits ordinary camera orbit.");
            var transform = (ITransform)Field(camera, "_cameraTransform");
            foreach (InputAction action in new[] { actions.Gameplay.RotateCameraClockwise, actions.Gameplay.RotateCameraCounterClockwise })
            {
                var control = action.controls.OfType<UnityEngine.InputSystem.Controls.KeyControl>()
                    .FirstOrDefault(key => ReferenceEquals(key.device, keyboard.Device));
                Assert.That(control, Is.Not.Null, "Actual orbit action must resolve a real keyboard effectivePath, no synthetic action callback.");
                Vector3 beforeOffset = (Vector3)Field(camera, "_cameraOffset");
                Quaternion beforeRotation = transform.Rotation;
                bool sawAction = false;
                int frames = 0;
                float until = Time.realtimeSinceStartup + .2f;
                while (frames < 4 || Time.realtimeSinceStartup < until)
                {
                    keyboard.Hold(control.keyCode);
                    yield return null; // normal world Update/LateUpdate, never a private camera motion call
                    sawAction |= action.inProgress;
                    Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    frames++;
                }
                keyboard.Release();
                yield return null;
                Vector3 afterOffset = (Vector3)Field(camera, "_cameraOffset");
                Assert.That(sawAction, Is.True, $"Real held {control.path} must enter {action.name}.inProgress.");
                Assert.That(Vector3.Angle(beforeOffset, afterOffset), Is.GreaterThan(.01f),
                    $"Actual held {control.path} must rotate the orbit offset after Ghost close; nonnull scripted focus would mask this user input.");
                Assert.That(Quaternion.Angle(beforeRotation, transform.Rotation), Is.GreaterThan(.01f),
                    "The installed world camera Transform must visibly change orientation too; reading only the binding fields is insufficient.");
                Debug.Log($"[GhostFrameReturnOrbit] action={action.name} effectiveControl={control.path} frames={frames} before={beforeOffset:R} after={afterOffset:R}");
            }
        }

        private sealed class GhostAiFrameOrbitKeyboard : IDisposable
        {
            private readonly Keyboard _previous = Keyboard.current;
            internal readonly Keyboard Device = InputSystem.AddDevice<Keyboard>();

            internal void Hold(Key key) => InputSystem.QueueStateEvent(Device, new KeyboardState(key));

            internal void Release() => InputSystem.QueueStateEvent(Device, new KeyboardState());

            public void Dispose()
            {
                InputSystem.RemoveDevice(Device);
                _previous?.MakeCurrent();
            }
        }

        private sealed class GhostAiFrameProbe : IDisposable,
            ICommandExecutor<MiniGameStartGhostHuntingCommand>, ICommandExecutor<ScriptFinishedRunningNotification>
        {
            private readonly uint _source;
            internal PalScriptRunner EntryRunner;
            internal int NormalFinished;

            internal GhostAiFrameProbe(uint source)
            {
                _source = source;
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(MiniGameStartGhostHuntingCommand command)
            {
                PalScriptRunner runner = Get<ScriptManager>().ExecutingScript;
                if (runner?.ScriptId == _source)
                    EntryRunner = runner;
            }

            public void Execute(ScriptFinishedRunningNotification notification)
            {
                if (!notification.IsCanceled && EntryRunner != null && ReferenceEquals(notification.Runner, EntryRunner))
                    NormalFinished++;
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        // Passive real-command observation, after the previous command has
        // fully returned. No interception/replacement of160/27/80 or dispatch.
        private sealed class GhostAiFrameControlProbe : IDisposable, ICommandExecutor<ScriptVarSetValueCommand>
        {
            private readonly uint _source;
            private readonly HashSet<ushort> _checkpoints;
            internal readonly Dictionary<ushort, bool> InputAtCheckpoint = new();
            internal readonly Dictionary<ushort, PalScriptRunner> RunnerAtCheckpoint = new();

            internal GhostAiFrameControlProbe(uint source, params ushort[] checkpoints)
            {
                _source = source;
                _checkpoints = new HashSet<ushort>(checkpoints);
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScriptVarSetValueCommand command)
            {
                PalScriptRunner runner = Get<ScriptManager>().ExecutingScript;
                if (runner?.ScriptId != _source || !_checkpoints.Contains(command.Variable))
                    return;
                InputAtCheckpoint.Add(command.Variable, Get<PlayerActorManager>().IsPlayerInputEnabled());
                RunnerAtCheckpoint.Add(command.Variable, runner);
            }

            public void Dispose() => CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        private sealed class GhostAiFrameBlocks : IDisposable
        {
            private readonly ScriptManager _manager;
            private readonly SceFile _source;
            private readonly List<uint> _ids = new();

            internal GhostAiFrameBlocks(ScriptManager manager)
            {
                _manager = manager;
                _source = (SceFile)Field(manager, "_currentSceFile");
                Assert.That(_manager.GetNumberOfRunningScripts(), Is.Zero);
            }

            internal void Add(uint id, Action<BinaryWriter> emit)
            {
                Assert.That(_source.ScriptBlocks.ContainsKey(id), Is.False);
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                emit(writer);
                _source.ScriptBlocks.Add(id, new SceScriptBlock
                {
                    Id = id,
                    Description = "Controlled real Ghost frame source " + id,
                    ScriptData = stream.ToArray(),
                    UserVariables = Array.Empty<SceUserVarInfo>()
                });
                _ids.Add(id);
            }

            public void Dispose()
            {
                try
                {
                    Get<MiniGameHost>().Current?.Dispose();
                    Call(_manager, "ClearScripts");
                }
                finally { foreach (uint id in _ids) _source.ScriptBlocks.Remove(id); }
            }
        }

        private static void GhostAiFrameOp(BinaryWriter writer, ushort opcode, ushort mask = 0)
        {
            writer.Write(opcode);
            writer.Write(mask);
        }

        private static void GhostAiFrameSet(BinaryWriter writer, ushort variable, int value)
        {
            GhostAiFrameOp(writer, 13, 1);
            writer.Write(value);
            writer.Write(variable);
        }

        private static void GhostAiFrameControl(BinaryWriter writer, bool enabled)
        {
            GhostAiFrameOp(writer, 27);
            writer.Write(enabled ? 1 : 0);
        }

        private static IEnumerator GhostAiFrameCompleteBattle(Model.BattleSession session)
        {
            WeakenTitleBattleEnemy(session); // actual installed enemy, controlled live HP/defence only
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            for (int frame = 0; frame < 1200 && coordinator.HasActiveBattle; frame++)
            {
                Assert.That(session.Status, Is.Not.EqualTo(Model.BattleSessionStatus.Faulted), session.Result?.Reason);
                SubmitTitleBattleAction(session);
                manager.Update(.25f);
                // Do not yield AFTER completion: the scripted test observes
                // ResumeGame/old waiter before the next real outer script poll.
                if (coordinator.HasActiveBattle && frame % 4 == 0)
                    yield return null;
            }
            Assert.That(coordinator.HasActiveBattle, Is.False);
            Assert.That(session.Result.Status, Is.EqualTo(Model.BattleSessionStatus.Completed));
        }
    }
}
#endif
