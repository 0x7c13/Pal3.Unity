// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Minimap;
    using GameSystems.WorldMap;
    using NUnit.Framework;
    using Scene;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using BattlePresentation = global::Pal3.Battle.Presentation;
    using Model = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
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
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;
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
                settings.IsAutomaticCombatEnabled = previousAuto;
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
            var native = (NativeMinimapView)Field(map, "_view");
            var controls = (CanvasGroup)Field(map, "_toggleGroup");
            if (native.Expanded)
            {
                map.ToggleExpanded();
            }

            Assert.That(native.Expanded, Is.False);
            Assert.That(controls.alpha, Is.EqualTo(1f));

            Keyboard keyboard = CreateTestDevice<Keyboard>();
            Gamepad pad = CreateTestDevice<Gamepad>();
            try
            {
                yield return null;
                var touch = CreateTestDevice<Touchscreen>();
                yield return MoveTouchAndReturn(touch, MenuButtonCenter(native.Probe), -100);
                Assert.That(native.Expanded, Is.False);
                yield return CancelMenuTap(touch, MenuButtonCenter(native.Probe));
                Assert.That(native.Expanded, Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.N));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Normal N shortcut should expand the minimap.");

                // Advance partway through the opening animation, then open the debug console.
                map.LateUpdate(0.2f);
                float progressBeforeDebug = native.OpeningProgress;
                Assert.That(progressBeforeDebug, Is.GreaterThan(0f).And.LessThan(1f));

                states.EnterDebugState();
                Assert.That(states.IsDebugging, Is.True);
                Assert.That(controls.alpha, Is.EqualTo(1f), "Debug console must preserve minimap visibility.");

                map.LateUpdate(0.2f);
                Assert.That(native.OpeningProgress, Is.GreaterThan(progressBeforeDebug),
                    "Ongoing minimap opening animation must continue while debugging.");

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.N));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Typing N in debug console must not toggle the minimap.");

                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightStick));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Gamepad rightStickPress must not toggle the minimap while debugging.");

                native.Probe.onClick.Invoke();
                Assert.That(native.Expanded, Is.True, "Minimap probe click must not toggle while debugging.");

                states.LeaveDebugState();
                Assert.That(states.IsDebugging, Is.False);

                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.N));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.False, "N shortcut must recover after closing the debug console.");

                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightStick));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "Gamepad rightStickPress must recover after closing the debug console.");
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightStick));
                yield return null;
                yield return null;
                Assert.That(native.Expanded, Is.False, "Pressing R3 again collapses the map without retriggering on hold.");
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapPollingAndInteractionsIgnoreDebugConsoleWhilePreservingVisibilityAndRecovering()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var files = new SceneStorageSlotScope();
            using var fixture = new WorldMapNativeFixture();
            using var world = new LegacyCheckpointWorldScope();
            var states = Get<GameStateManager>();
            fixture.Open(2);
            WorldMapView view = fixture.View;
            int destination = fixture.OtherRegion();
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(destination, 2));
            yield return WorldMapNativeReady();
            Assert.That(fixture.Map.IsVisible(), Is.True);

            var buttons = (Dictionary<int, Button>)Field(view, "_buttons");
            Button targetButton = buttons[destination];
            try
            {
#if PAL3
                // Place the offset away from the max corner so positive WASD panning can move it.
                typeof(WorldMapView).GetField("_offset", Members).SetValue(view, Vector2.zero);
                Call(view, "ApplyPositions");
#elif PAL3A
                // PAL3A map size equals viewport size; offset stays clamped to zero.
#endif
                Vector2 offsetBefore = (Vector2)Field(view, "_offset");
                states.EnterDebugState();
                Assert.That(states.IsDebugging, Is.True);
                Assert.That(fixture.Map.IsVisible(), Is.True, "Debug console must preserve world map visibility.");

                InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.D, Key.S));
                yield return null;
                view.Tick(0.25f);
                view.Pan(new Vector2(60f, 60f));
                Assert.That((Vector2)Field(view, "_offset"), Is.EqualTo(offsetBefore),
                    "WASD polling and pan must not move the world map while debugging.");

                targetButton.onClick.Invoke();
                Assert.That(view.HasDialog, Is.False, "World map clicks must not open dialogs while debugging.");

                InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
                yield return null;
                states.LeaveDebugState();
                Assert.That(states.IsDebugging, Is.False);

#if PAL3
                InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState(Key.D, Key.S));
                yield return null;
                view.Tick(0.25f);
                InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
                yield return null;
                Vector2 offsetAfter = (Vector2)Field(view, "_offset");
                Assert.That(offsetAfter.x, Is.GreaterThan(offsetBefore.x), "WASD horizontal panning must recover after debug closes.");
                Assert.That(offsetAfter.y, Is.GreaterThan(offsetBefore.y), "WASD vertical panning must recover after debug closes.");

                // Panning can leave the selected region offscreen. The first activation
                // must reveal it without also accepting travel in the same frame.
                if (!new Rect(offsetAfter, WorldMapDefinition.ViewSize).Overlaps(WorldMapDefinition.Regions[destination].Bounds))
                {
                    targetButton.onClick.Invoke();
                    Assert.That(view.HasDialog, Is.False);
                    var revealed = (Vector2)Field(view, "_offset");
                    Assert.That(new Rect(revealed, WorldMapDefinition.ViewSize).Overlaps(WorldMapDefinition.Regions[destination].Bounds), Is.True);
                    yield return null;
                }
#elif PAL3A
                // On PAL3A MapSize == ViewSize; verify normal region interaction recovers after debug closes.
#endif
                targetButton.onClick.Invoke();
                Assert.That(view.HasDialog, Is.True, "World map region interaction must recover after closing the debug console.");
            }
            finally
            {
                InputSystem.QueueStateEvent(fixture.Keyboard, new KeyboardState());
                if (states.IsDebugging)
                {
                    states.LeaveDebugState();
                }
            }

            AssertQaAudioMuted();
        }
    }
}
