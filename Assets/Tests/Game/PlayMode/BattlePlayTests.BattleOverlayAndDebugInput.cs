// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using UI.Field;
    using System.Collections;
    using System.Linq;
    using System.Reflection;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using UI;
    using GameSystems.Battle;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using BattlePresentation = global::Pal3.Battle.Presentation;
    using Model = global::Pal3.Battle;

    public sealed partial class BattlePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RuntimeBattleOverlayEnforcesAiPolicyAndUsesCurrentViewportForResizedGameOverTouch()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            try
            {
#if PAL3
                GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
                GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
#endif
                Call(Get<ScriptManager>(), "ClearScripts");
                Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                var nav = scene.GetTilemap().GetLayer(0);
                int tile = Array.FindIndex(nav.Tiles, item => item.IsWalkable());
                Assert.That(tile, Is.GreaterThanOrEqualTo(0));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile % nav.Width, tile / nav.Width));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                Get<MainMenu>().HideMenu();
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);

                uint enemyId = Get<GameResourceProvider>().GetCombatActorInfos().Values
                    .Where(info => info.Type != CombatActorType.MainActor && !string.IsNullOrEmpty(info.ModelId) && info.NormalAttackModeId != 0)
                    .OrderBy(info => info.Id)
                    .First().Id;
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));

                var preview = (BattlePreview)Field(manager, "_view");
                preview.Audio.PlaybackEnabled = false;
                preview.Effects.AudioPlaybackEnabled = false;
                AudioListener.pause = true;
                AudioListener.volume = 0f;

                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                Assert.That(overlay, Is.Not.Null);
                var hud = (BattleHudView)Field(overlay, "_hud");
                Assert.That(hud.Presenter.AllowToolAiEditing, Is.False,
                    "BattleGameOverlay.Bind must restrict live battle HUD AI panel to the acting controller.");

                // Advance until an ally is waiting and verify the bound runtime presenter rejects ai-actor:* selection.
                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, true);
                for (int step = 0; step < 600 && session.WaitingActor == null; step++)
                {
                    session.Step();
                }

                Assert.That(session.WaitingActor, Is.Not.Null);
                hud.Presenter.Synchronize(session);
                string controller = hud.Presenter.Controller;
                string enemyActor = session.Actors.First(actor => actor.Side == Model.BattleSide.Enemy).Id;
                Assert.That(hud.Presenter.Handle(new BattlePresentation.BattleHudIntent(BattlePresentation.BattleHudIntentKind.Confirm, "ai")), Is.True);
                Assert.That(hud.Presenter.FocusItems().Any(item => item.Id.StartsWith("ai-actor:", StringComparison.Ordinal)), Is.False);
                Assert.That(hud.Presenter.Handle(new BattlePresentation.BattleHudIntent(BattlePresentation.BattleHudIntentKind.Confirm, "ai-actor:" + enemyActor)), Is.False);
                Assert.That(hud.Presenter.Handle(new BattlePresentation.BattleHudIntent(BattlePresentation.BattleHudIntentKind.CycleNext)), Is.False);
                Assert.That(hud.Presenter.AiActor, Is.EqualTo(controller));

                // Drive a real defeat into ShowingGameOver so GameOver touch handling can be verified after viewport resize.
                var rawActors = (IEnumerable)Field(session, "_actors");
                foreach (object rawActor in rawActors)
                {
                    var initial = (Model.BattleParticipant)rawActor.GetType().GetField("Initial").GetValue(rawActor);
                    if (initial.Side == Model.BattleSide.Ally)
                    {
                        rawActor.GetType().GetField("Hp").SetValue(rawActor, 0);
                        rawActor.GetType().GetField("Alive").SetValue(rawActor, false);
                        rawActor.GetType().GetField("ModelAlive").SetValue(rawActor, false);
                    }
                }

                for (int step = 0; step < 300 && session.Status == Model.BattleSessionStatus.Running; step++)
                {
                    session.Step();
                }

                Assert.That(session.Status, Is.EqualTo(Model.BattleSessionStatus.Completed));
                Assert.That(session.Result.GameOver, Is.True);

                for (int frame = 0; frame < 600 && !manager.ShowingGameOver; frame++)
                {
                    manager.Update(1f / 30f);
                    if (manager.Results is { Completed: false })
                    {
                        manager.SkipResultStep();
                    }
                }

                Assert.That(manager.ShowingGameOver, Is.True);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False);

                // Freeze _hud.LastViewport at a stale small rect (simulating pre-resize state while DrawGameOver skips DrawHud).
                Rect staleViewport = new(0, 0, 120, 120);
                typeof(BattleHudView).GetProperty("LastViewport", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .SetValue(hud, staleViewport);
                Rect currentViewport = BattleGameOverlay.CurrentViewport();
                Assert.That(currentViewport.width, Is.GreaterThan(staleViewport.width));

                // A tap inside the stale viewport but outside a resized portrait letterbox must not confirm GameOver.
                Rect resizedPortraitViewport = BattleGameOverlay.FitViewport(new Rect(0, 0, 720, 1280));
                Vector2 letterboxPoint = new(60f, 60f);
                Assert.That(staleViewport.Contains(letterboxPoint), Is.True);
                Assert.That(resizedPortraitViewport.Contains(letterboxPoint), Is.False);
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, letterboxPoint, resizedPortraitViewport), Is.True);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False);

                // Non-PointerDown phases inside the active viewport must be consumed without confirming.
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerUp, currentViewport.center), Is.True);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False);

                // A tap outside stale _hud.LastViewport but inside the live CurrentViewport must confirm GameOver.
                Vector2 expandedPoint = new(currentViewport.xMax - 12f, currentViewport.yMax - 12f);
                Assert.That(staleViewport.Contains(expandedPoint), Is.False);
                Assert.That(currentViewport.Contains(expandedPoint), Is.True);
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, expandedPoint), Is.True);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.True);
            }
            finally
            {
                if (states.IsDebugging)
                {
                    states.LeaveDebugState();
                }

                Call(coordinator, "CancelActiveBattle", true, false);
                manager.ExitBattle();
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<MainMenu>().HideMenu();
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                states.TryGoToState(GameState.Gameplay);
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapShortcutAndProbeIgnoreDebugConsoleWhilePreservingVisibilityAndRecovering()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var map = Get<MinimapManager>();
            map.Execute(new ResetGameStateCommand());
#if PAL3
            Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            Get<SceneManager>().LoadScene("m12", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            var native = (MinimapView)Field(map, "_view");
            if (native.Expanded)
            {
                map.ToggleExpanded();
            }

            Assert.That(native.Expanded, Is.False);
            Assert.That(native.Probe.Enabled, Is.True);

            Keyboard keyboard = CreateTestDevice<Keyboard>();
            Gamepad pad = CreateTestDevice<Gamepad>();
            try
            {
                yield return null;
                var touch = CreateTestDevice<Touchscreen>();
                yield return MoveTouchAndReturn(touch, native.Probe.Bounds.center, -100);
                Assert.That(native.Expanded, Is.False);
                yield return CancelMenuTap(touch, native.Probe.Bounds.center);
                Assert.That(native.Expanded, Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.M));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Normal M shortcut should expand the minimap.");

                // Advance partway through the opening animation, then open the debug console.
                map.LateUpdate(0.2f);
                float progressBeforeDebug = native.OpeningProgress;
                Assert.That(progressBeforeDebug, Is.GreaterThan(0f).And.LessThan(1f));

                states.EnterDebugState();
                Assert.That(states.IsDebugging, Is.True);
                Assert.That(native.Probe.Enabled, Is.True, "Debug console must preserve minimap visibility.");

                map.LateUpdate(0.2f);
                Assert.That(native.OpeningProgress, Is.GreaterThan(progressBeforeDebug),
                    "Ongoing minimap opening animation must continue while debugging.");

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.M));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Typing M in debug console must not toggle the minimap.");

                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.Select));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Gamepad Select must not toggle the minimap while debugging.");

                native.Probe.Clicked?.Invoke();
                Assert.That(native.Expanded, Is.True, "Minimap probe click must not toggle while debugging.");

                states.LeaveDebugState();
                Assert.That(states.IsDebugging, Is.False);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.M));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.False, "M shortcut must recover after closing the debug console.");

                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.Select));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Gamepad Select must recover after closing the debug console.");
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.Select));
                yield return null;
                yield return null;
                Assert.That(native.Expanded, Is.True, "Select waits for release to distinguish a tap from the panorama hold.");
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(native.Expanded, Is.False);
            }
            finally
            {
                if (states.IsDebugging)
                {
                    states.LeaveDebugState();
                }
            }

            AssertQaAudioMuted();
        }
    }
}
