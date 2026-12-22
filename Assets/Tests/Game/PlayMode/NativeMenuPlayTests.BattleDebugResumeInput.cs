// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using System.Reflection;
    using BattleEditor;
    using Core.Command.SceCommands;
    using Dev;
    using GameSystems.Battle;
    using Input;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using BattlePresentation = global::Pal3.Battle.Presentation;
    using Model = global::Pal3.Battle;

    public sealed partial class NativeMenuPlayTests
    {
        private static (IDictionary Stages, long Key, object FadeSubtask, FieldInfo SkipRequestedField)
            AttachSkippableCoAttackPresentation(Model.BattleSession session)
        {
            Type stageType = typeof(Model.BattleSession).GetNestedType("CoAttackStageRun", BindingFlags.NonPublic);
            Assert.That(stageType, Is.Not.Null, "BattleSession.CoAttackStageRun nested type must exist.");
            ConstructorInfo constructor = stageType.GetConstructors(Members).Single();
            object stage = constructor.Invoke(new object[]
            {
                session,
                null,
                null,
                null,
                null,
                null,
                Array.Empty<string>(),
                0f,
            });
            var subtasks = (Array)stageType.GetField("Subtasks", Members).GetValue(stage);
            object fadeSubtask = subtasks.GetValue((int)Model.BattleCoAttackStep.FadeOutToCombo);
            Type subtaskType = fadeSubtask.GetType();
            subtaskType.GetField("Status", Members).SetValue(fadeSubtask, Model.BattleCoAttackStepStatus.Running);
            FieldInfo skipRequestedField = subtaskType.GetField("SkipRequested", Members);

            var stages = (IDictionary)Field(session, "_coAttackStages");
            const long key = 999999L;
            stages[key] = stage;
            Assert.That(session.IsCoAttackPresentationBlockingInput, Is.True);
            Assert.That((bool)skipRequestedField.GetValue(fadeSubtask), Is.False);
            return (stages, key, fadeSubtask, skipRequestedField);
        }

        private static IEnumerator OpenDebugConsoleWithBackQuote(
            Keyboard keyboard,
            MonoBehaviour debugConsole,
            GameStateManager states)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Backquote));
            yield return null;
            Assert.That(IsDebugLogWindowVisible(debugConsole), Is.True,
                "BackQuote InputSystem toggle must open IngameDebugConsole.");
            Assert.That(states.IsDebugging, Is.True);

            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(IsDebugLogWindowVisible(debugConsole), Is.True);
            Assert.That(states.IsDebugging, Is.True);
        }

#if UNITY_EDITOR
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator RuntimeBattleSpeedKeepsMovieAndAudioOnRealTime()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var manager = Get<BattleManager>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                uint enemyId = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var view = (BattlePreview)Field(manager, "_view");
                var session = manager.Session;
                using var movie = view.Effects.PlayMovie(@"2DEFFECT\t102.bik");
                yield return Wait(() => !session.IsPreparingPresentation, "t102 is ready");
                Assert.That(session.IsModalPresentation, Is.True, string.Join("\n", view.Effects.MovieDiagnostics));
                double audio = (double)Field(view.Audio, "_time");
                double elapsed = (double)Field(movie, "Elapsed");
                long tick = session.Tick;
                manager.Update(.2f, .1f);
                Assert.That(session.Tick - tick, Is.EqualTo(5));
                Assert.That((double)Field(movie, "Elapsed") - elapsed, Is.EqualTo(.1d).Within(.00001d));
                Assert.That((double)Field(view.Audio, "_time") - audio, Is.EqualTo(.1d).Within(.00001d));
                Assert.That(view.Effects.SkipModalPresentation(), Is.True);
                tick = session.Tick;
                manager.Update(.2f, .1f);
                Assert.That(session.Tick - tick, Is.EqualTo(10));
                Assert.That((double)Field(view.Audio, "_time") - audio, Is.EqualTo(.2d).Within(.00001d));
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator RuntimeBattleTouchLayoutStaysStableAcrossDeviceAndPageChanges() =>
            CheckBattleTouchLayout(BattleTouchEntry.FieldJoystick);

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator RuntimeBattleTouchLayoutStaysStableWithGamepadOnEntry() =>
            CheckBattleTouchLayout(BattleTouchEntry.Gamepad);

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator RuntimeBattleTouchLayoutHandlesScreenConnectedDuringBattle() =>
            CheckBattleTouchLayout(BattleTouchEntry.LateScreen);

        private enum BattleTouchEntry
        {
            FieldJoystick,
            Gamepad,
            LateScreen,
        }

        private IEnumerator CheckBattleTouchLayout(BattleTouchEntry entry)
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var settings = Get<GameSettings>();
            var manager = Get<BattleManager>();
            var input = Get<InputManager>();
            var previousDevice = input.GetLastActiveInputDevice();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            var screen = entry == BattleTouchEntry.LateScreen ? null : CreateTestDevice<Touchscreen>();
            Touchscreen disabledScreen = null;
            var pad = CreateTestDevice<Gamepad>();
            var keyboard = CreateTestDevice<Keyboard>();
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                uint enemyId = PrepareRuntimeBattleField(states);
                if (entry == BattleTouchEntry.Gamepad)
                {
                    // The current touchscreen need not be the one that can accept touches.
                    disabledScreen = CreateTestDevice<Touchscreen>();
                    InputSystem.DisableDevice(disabledScreen);
                    disabledScreen.MakeCurrent();
                }

                if (entry != BattleTouchEntry.FieldJoystick)
                {
                    input.RecordActiveDevice(pad);
                }
                else
                {
                    input.RecordActiveDevice(screen);
                    var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
                    Canvas.ForceUpdateCanvases();
                    var pointer = new PointerEventData(EventSystem.current)
                    {
                        pointerId = 5,
                        position = new Vector2(Screen.width * .25f, Screen.height * .5f),
                    };
                    view.Joystick.OnPointerDown(pointer);
                    pointer.position += Vector2.right * 90;
                    view.Joystick.OnDrag(pointer);
                    InputSystem.Update();
                    Assert.That(input.GetLastActiveInputDevice(), Is.SameAs(view.Joystick.control.device));
                }

                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);
                for (int step = 0; step < 600 && session.WaitingActor == null; step++)
                    session.Step();
                Assert.That(session.WaitingActor, Is.Not.Null);

                var hud = (BattleHudView)Field(overlay, "_hud");
                Call(overlay, "LateUpdate");
                using var gui = new RuntimePersistentGuiHarness(() => Call(overlay, "OnGUI"));
                Vector2 size = new(Screen.width, Screen.height);

                Rect PaintAttack()
                {
                    gui.Paint(size);
                    var controls = (System.Collections.Generic.List<(string Id, Rect Rect)>)Field(hud, "_hitControls");
                    return controls.Single(control => control.Id == "attack").Rect;
                }

                if (entry == BattleTouchEntry.LateScreen)
                {
                    float initialScale = InputSystem.devices.Any(device => device is Touchscreen && device.enabled) ? 1.2f : 1f;
                    Assert.That(PaintAttack().width, Is.EqualTo(46 * initialScale).Within(.001f));
                    gui.RunOutsidePass(() => GUIUtility.hotControl = 137);
                    screen = CreateTestDevice<Touchscreen>();
                    Assert.That(PaintAttack().width, Is.EqualTo(46 * initialScale).Within(.001f),
                        "A new screen must wait for the pressed control to be released.");
                    gui.RunOutsidePass(() => GUIUtility.hotControl = 0);
                }

                Rect attack = PaintAttack();
                Assert.That(attack.width, Is.EqualTo(46 * 1.2f).Within(.001f));
                input.RecordActiveDevice(pad);
                Assert.That(PaintAttack(), Is.EqualTo(attack), "A gamepad must not resize or move the wheel.");
                Assert.That(input.GetLastActiveInputDevice(), Is.SameAs(pad));

                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.Paint(size);
                var panel = (Rect)Field(hud, "_touchPanel");
                Assert.That(panel.width, Is.GreaterThan(0));
                input.RecordActiveDevice(screen);
                gui.Paint(size);
                Assert.That(Field(hud, "_touchPanel"), Is.EqualTo(panel));
                Assert.That(input.GetLastActiveInputDevice(), Is.SameAs(screen));

                hud.Presenter.Open(BattlePresentation.BattleHudPage.Commands);
                Assert.That(PaintAttack(), Is.EqualTo(attack));
                input.RecordActiveDevice(keyboard);
                Assert.That(PaintAttack(), Is.EqualTo(attack));
                input.RecordActiveDevice(mouse);
                Assert.That(PaintAttack(), Is.EqualTo(attack));
                input.RecordActiveDevice(pad);
                InputSystem.RemoveDevice(screen);
                Assert.That(PaintAttack(), Is.EqualTo(attack), "Losing touch support must not move the wheel mid-battle.");
                InputSystem.ResetDevice(pad);
                Assert.That(PaintAttack(), Is.EqualTo(attack));
                input.RecordActiveDevice(pad);
                InputSystem.RemoveDevice(pad);
                Assert.That(input.GetLastActiveInputDevice(), Is.Null);
                Assert.That(PaintAttack(), Is.EqualTo(attack));
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                if (pad.added)
                    InputSystem.RemoveDevice(pad);
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
                if (disabledScreen != null)
                    InputSystem.RemoveDevice(disabledScreen);
                if (screen is { added: true })
                    InputSystem.RemoveDevice(screen);
                input.RecordActiveDevice(previousDevice);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.IsAutomaticCombatEnabled = previousAuto;
                states.TryGoToState(GameState.Gameplay);
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RuntimeBattleDebugConsoleCloseSuppressesSameFrameInputAndRecoversNextFrame()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            MonoBehaviour debugConsole = GetDebugLogManager();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            bool previousAuto = settings.IsAutomaticCombatEnabled;
            settings.MusicVolume = 0f;
            settings.SfxVolume = 0f;
            settings.IsTurnBasedCombatEnabled = true;
            settings.IsAutomaticCombatEnabled = false;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            using var devices = new MiniGameDebugDevicesScope();
            Mouse idleMouse = null;
            try
            {
                uint enemyId = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemyId, 0, 0, 0, 0, 0));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Combat));
                MuteRuntimeBattleAudio(manager);

                Model.BattleSession session = manager.Session;
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);
                for (int step = 0; step < 600 && session.WaitingActor == null; step++)
                    session.Step();
                Assert.That(session.WaitingActor, Is.Not.Null);

                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var hud = (BattleHudView)Field(overlay, "_hud");
                Assert.That(overlay, Is.Not.Null);
                Call(overlay, "LateUpdate");

                MethodInfo onGamepadMethod = typeof(BattleGameOverlay).GetMethod("OnGamepad", Members);
                Rect viewport = BattleGameOverlay.CurrentViewport();

#if UNITY_EDITOR
                PropertyInfo lastViewportProperty = typeof(BattleHudView).GetProperty("LastViewport", Members);
                Vector2 screenSize = new(Screen.width, Screen.height);
                Rect foreignButton = new(Mathf.Max(0f, Screen.width - 110f), 8f, 100f, 32f);
                bool drawForeignButton = false;
                using var gui = new RuntimePersistentGuiHarness(() =>
                {
                    if (drawForeignButton)
                        GUI.Button(foreignButton, "Foreign");
                    if (overlay != null && overlay.enabled)
                        Call(overlay, "OnGUI");
                });

                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);

                var inputManager = Get<InputManager>();
                // When a controller disconnects, UI/Point can replay the other mouse's last position.
                idleMouse = CreateTestDevice<Mouse>();
                InputSystem.QueueStateEvent(idleMouse, new MouseState { position = new Vector2(230, 140) });
                InputSystem.Update();
                inputManager.RecordActiveDevice(devices.Gamepad);
                var feedback = (GamepadFeedback)Field(Pal3.Instance, "_gamepadFeedback");
                var other = CreateTestDevice<Gamepad>();
                try
                {
                    // The UI module still receives Navigate and Point while the battle HUD ignores these movements.
                    InputSystem.QueueStateEvent(other, new GamepadState { rightStick = Vector2.right });
                    InputSystem.Update();
                    Assert.That(inputManager.GetLastActiveInputDevice(), Is.SameAs(devices.Gamepad));
                    Assert.That(Field(feedback, "_pad"), Is.SameAs(devices.Gamepad));

                    Assert.That(Cursor.visible, Is.False);
                    InputSystem.QueueStateEvent(other, new GamepadState());
                    InputSystem.QueueStateEvent(devices.Mouse, new MouseState { position = new Vector2(440, 350), delta = new Vector2(14, 7) });
                    InputSystem.Update();
                    Assert.That(inputManager.GetLastActiveInputDevice(), Is.SameAs(devices.Gamepad));
                    Assert.That(Field(feedback, "_pad"), Is.SameAs(devices.Gamepad));
                    Assert.That(Cursor.visible, Is.True);
                    inputManager.RecordActiveDevice(devices.Gamepad);
                    Assert.That(Cursor.visible, Is.False);
                }
                finally
                {
                    InputSystem.RemoveDevice(other);
                }

                // A wheel event has no mouse movement or button press. Only the battle viewport may take it.
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);
                typeof(BattleHudView).GetMethod("SetInitialGamepad", Members).Invoke(hud, new object[] { devices.Gamepad });
                void ScrollAt(Vector2 point)
                {
                    InputSystem.QueueDeltaStateEvent(devices.Mouse.scroll, new Vector2(0, 120));
                    InputSystem.Update();
                    gui.SendEvent(new Event { type = EventType.ScrollWheel, mousePosition = point, delta = new Vector2(0, 3) }, screenSize);
                }

                ScrollAt(new Vector2(viewport.xMin - 1, viewport.center.y));
                Assert.That(inputManager.GetLastActiveInputDevice(), Is.SameAs(devices.Gamepad));
                Assert.That(Cursor.visible, Is.False);
                ScrollAt(viewport.center);
                Assert.That(inputManager.GetLastActiveInputDevice(), Is.SameAs(devices.Mouse));
                Assert.That(Field(feedback, "_pad"), Is.Null);
                Assert.That(Cursor.visible, Is.True);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Items));
                inputManager.RecordActiveDevice(devices.Gamepad);
                Assert.That(Cursor.visible, Is.False);
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Commands);

                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.F11 }, screenSize);
                Assert.That(inputManager.GetLastActiveInputDevice(), Is.SameAs(devices.Gamepad));
                gui.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.DownArrow }, screenSize);
                Assert.That(inputManager.GetLastActiveInputDevice(), Is.SameAs(devices.Keyboard));
#endif

                // 0. Redundant LeaveDebugState/HideLogWindow when not debugging must not bump DebugExitGeneration or block input.
                Assert.That(states.IsDebugging, Is.False);
                long generationBeforeRedundantLeave = states.DebugExitGeneration;
                states.LeaveDebugState();
                HideDebugLogWindow(debugConsole);
                Assert.That(states.DebugExitGeneration, Is.EqualTo(generationBeforeRedundantLeave),
                    "Redundant LeaveDebugState when not debugging must not advance DebugExitGeneration.");

                hud.Presenter.Synchronize(session);
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Items));
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands),
                    "Redundant debug leave must not suppress normal same-frame battle input.");

                // 1a. Active combat: BackQuote EarlyUpdate close suppresses all battle inputs on the closing frame
                //     while preserving BattleManager.CanAcceptInput and normal HUD presentation, then recovers next frame.
                hud.Presenter.Synchronize(session);
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                yield return OpenDebugConsoleWithBackQuote(devices.Keyboard, debugConsole, states);

                long exitGenerationBeforeClose = states.DebugExitGeneration;
                int inputsBeforeActiveClose = session.RecordedInputCount;
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Backquote));
                yield return null;

                Assert.That(IsDebugLogWindowVisible(debugConsole), Is.False,
                    "BackQuote must close IngameDebugConsole during EarlyUpdate.");
                Assert.That(states.IsDebugging, Is.False);
                Assert.That(states.DebugExitGeneration, Is.EqualTo(exitGenerationBeforeClose + 1));
                Assert.That(manager.CanAcceptInput, Is.True,
                    "BattleManager.CanAcceptInput presentation contract must immediately resume on debug exit.");

                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });

#if UNITY_EDITOR
                lastViewportProperty.SetValue(hud, default(Rect));
                gui.Paint(screenSize);
                Assert.That(hud.LastViewport, Is.EqualTo(viewport),
                    "Closing debug console must preserve normal IMGUI battle HUD painting on the exit frame.");

                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.BackQuote,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Space,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = viewport.center,
                }, screenSize);
#endif

                // Repeated BattleManager.Update calls on the same closing frame must not lift exit-frame suppression.
                for (int repeat = 0; repeat < 3; repeat++)
                    manager.Update(1f / 30f);

                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
#endif
                Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeActiveClose),
                    "Closing debug console via BackQuote must record zero battle inputs on the closing frame.");
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Items),
                    "Closing debug console via BackQuote must not change HUD page on the closing frame.");

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;
                AssertDebugPresentationHidden(overlay);

#if UNITY_EDITOR
                gui.Paint(screenSize);
                if (!Application.isFocused)
                    hud.SetInputFocus(true);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
#else
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
#endif
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands),
                    "Fresh normal battle input must work on the frame after BackQuote closes the debug console.");

                // 1b. Explicit HideLogWindow without keyboard press, before Overlay.Update,
                //     preserving foreign IMGUI hotControl and releasing only self-owned hotControl.
                hud.Presenter.Synchronize(session);
                hud.Presenter.Open(BattlePresentation.BattleHudPage.Items);
                ShowDebugLogWindow(debugConsole);
                yield return null;
                Assert.That(states.IsDebugging, Is.True);

#if UNITY_EDITOR
                drawForeignButton = true;
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, screenSize);
                int foreignHotControl = gui.HotControl;
                Assert.That(foreignHotControl, Is.Not.Zero);
#endif

                int inputsBeforeExplicitHide = session.RecordedInputCount;
                HideDebugLogWindow(debugConsole);
                Assert.That(IsDebugLogWindowVisible(debugConsole), Is.False);
                Assert.That(states.IsDebugging, Is.False);
                Assert.That(manager.CanAcceptInput, Is.True);

                // Exercise input callbacks BEFORE BattleGameOverlay.Update runs on this closing frame.
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Escape,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.BackQuote,
                }, screenSize);
                Assert.That(gui.HotControl, Is.EqualTo(foreignHotControl),
                    "Debug exit-frame suppression must never release a foreign IMGUI hotControl.");
#endif
                for (int repeat = 0; repeat < 2; repeat++)
                    manager.Update(1f / 30f);

                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
                Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeExplicitHide));
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Items),
                    "Explicit HideLogWindow without keyboard must still suppress same-frame battle input before Overlay.Update.");

#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = foreignButton.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero);
                drawForeignButton = false;
#endif

                yield return null;
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel),
                });
                Assert.That(hud.Presenter.Page, Is.EqualTo(BattlePresentation.BattleHudPage.Commands),
                    "Fresh input must recover on the frame after explicit HideLogWindow.");

                // 1c. Same-frame ShowLogWindow -> HideLogWindow without intervening Update must release
                //     self-owned auto-battle toggle hotControl and block same-frame click/cancel.
#if UNITY_EDITOR
                manager.SetAutomaticBattle(true);
                Rect toggleRect = GetAutomaticToggleRect();
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Not.Zero);
                gui.RunOutsidePass(() => Assert.That(overlay.OwnsAnyGuiHotControl, Is.True));

                ShowDebugLogWindow(debugConsole);
                HideDebugLogWindow(debugConsole);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(gui.HotControl, Is.Zero,
                    "Instantaneous debug show/hide on the closing frame must release self-owned battle hotControl.");
                Assert.That(manager.AutomaticBattleEnabled, Is.True,
                    "MouseUp on the debug closing frame must not trigger the automatic-battle toggle.");

                yield return null;
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseUp,
                    button = 0,
                    mousePosition = toggleRect.center,
                }, screenSize);
                Assert.That(manager.AutomaticBattleEnabled, Is.False,
                    "Fresh click on the next frame must toggle automatic battle normally.");
                session.SetAutomatic(Model.BattleSide.Ally, false);
                session.SetAutomatic(Model.BattleSide.Enemy, false);
#endif

                // 2. Co-attack blocking presentation: BackQuote EarlyUpdate close and explicit HideLogWindow
                //    must not skip co-attack on the closing frame; next-frame input skips cleanly.
                var coAttack = AttachSkippableCoAttackPresentation(session);
                try
                {
                    yield return OpenDebugConsoleWithBackQuote(devices.Keyboard, debugConsole, states);

                    int inputsBeforeCoAttackClose = session.RecordedInputCount;
                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Backquote));
                    yield return null;
                    Assert.That(IsDebugLogWindowVisible(debugConsole), Is.False);
                    Assert.That(states.IsDebugging, Is.False);
                    Assert.That(manager.CanAcceptInput, Is.True);

                    Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                        Is.False, "Touch on debug closing frame must not skip co-attack presentation.");
                    onGamepadMethod.Invoke(overlay, new object[]
                    {
                        new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                    });
#if UNITY_EDITOR
                    gui.SendEvent(new Event
                    {
                        type = EventType.KeyDown,
                        keyCode = KeyCode.BackQuote,
                    }, screenSize);
                    gui.SendEvent(new Event
                    {
                        type = EventType.KeyDown,
                        keyCode = KeyCode.Return,
                    }, screenSize);
                    gui.SendEvent(new Event
                    {
                        type = EventType.MouseDown,
                        button = 0,
                        mousePosition = viewport.center,
                    }, screenSize);
#endif
                    for (int repeat = 0; repeat < 2; repeat++)
                        manager.Update(1f / 30f);
#if UNITY_EDITOR
                    gui.SendEvent(new Event
                    {
                        type = EventType.KeyDown,
                        keyCode = KeyCode.BackQuote,
                    }, screenSize);
#endif
                    Assert.That((bool)coAttack.SkipRequestedField.GetValue(coAttack.FadeSubtask), Is.False,
                        "BackQuote closing debug console must not skip co-attack presentation on the closing frame.");
                    Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeCoAttackClose),
                        "Co-attack skip input must not be recorded on the debug closing frame.");

                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                    yield return null;

                    // Explicit HideLogWindow without keyboard before Overlay.Update on co-attack.
                    ShowDebugLogWindow(debugConsole);
                    yield return null;
                    HideDebugLogWindow(debugConsole);
                    Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                        Is.False);
                    onGamepadMethod.Invoke(overlay, new object[]
                    {
                        new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                    });
#if UNITY_EDITOR
                    gui.SendEvent(new Event
                    {
                        type = EventType.KeyDown,
                        keyCode = KeyCode.Space,
                    }, screenSize);
#endif
                    Assert.That((bool)coAttack.SkipRequestedField.GetValue(coAttack.FadeSubtask), Is.False);
                    Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeCoAttackClose));

                    yield return null;
#if UNITY_EDITOR
                    gui.SendEvent(new Event
                    {
                        type = EventType.KeyDown,
                        keyCode = KeyCode.Space,
                    }, screenSize);
#else
                    Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                        Is.True);
#endif
                    Assert.That((bool)coAttack.SkipRequestedField.GetValue(coAttack.FadeSubtask), Is.True,
                        "Fresh next-frame input must skip co-attack presentation after debug closes.");
                    Assert.That(session.RecordedInputCount, Is.EqualTo(inputsBeforeCoAttackClose + 1));
                    Assert.That(session.Inputs[session.Inputs.Count - 1].Kind,
                        Is.EqualTo(Model.BattleInputKind.CoAttackPresentationSkip));
                }
                finally
                {
                    coAttack.Stages.Remove(coAttack.Key);
                }

                // 3. Result presentation: BackQuote EarlyUpdate close and explicit HideLogWindow
                //    must not skip skippable result steps (LoseBanner) on the closing frame; next-frame input skips normally.
                DefeatAllBattleAllies(session);
                for (int frame = 0; frame < 60 && (manager.Results == null || !manager.Results.CanSkip); frame++)
                    manager.Update(1f / 30f);
                Assert.That(manager.Results, Is.Not.Null);
                Assert.That(manager.Results.Completed, Is.False);
                Assert.That(manager.Results.CanSkip, Is.True,
                    "Result presentation must reach a skippable step before verifying close-frame suppression.");

                yield return OpenDebugConsoleWithBackQuote(devices.Keyboard, debugConsole, states);

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Backquote));
                yield return null;
                Assert.That(IsDebugLogWindowVisible(debugConsole), Is.False);
                Assert.That(states.IsDebugging, Is.False);
                Assert.That(manager.CanAcceptInput, Is.True);
                Assert.That(manager.Results.Completed, Is.False);
                Assert.That(manager.Results.CanSkip, Is.True);

                int resultIndexBeforeCloseInput = manager.Results.Index;
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                    Is.False, "Touch on debug closing frame must not skip battle result presentation.");
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.BackQuote,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = viewport.center,
                }, screenSize);
#endif
                Assert.That(manager.Results.Index, Is.EqualTo(resultIndexBeforeCloseInput),
                    "BackQuote closing debug console must not skip result step on the closing frame.");
                Assert.That(manager.Results.Completed, Is.False);

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;

                // Explicit HideLogWindow without keyboard before Overlay.Update on skippable result step.
                Assert.That(manager.Results.CanSkip, Is.True);
                ShowDebugLogWindow(debugConsole);
                yield return null;
                HideDebugLogWindow(debugConsole);
                Assert.That(manager.CanAcceptInput, Is.True);
                int resultIndexBeforeExplicitHide = manager.Results.Index;
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                    Is.False);
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
#endif
                Assert.That(manager.Results.Index, Is.EqualTo(resultIndexBeforeExplicitHide),
                    "Explicit HideLogWindow without keyboard must not skip result step on the closing frame.");

                yield return null;
                Assert.That(manager.Results.CanSkip, Is.True);
                int resultIndexBeforeFreshSkip = manager.Results.Index;
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
#else
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                    Is.True);
#endif
                Assert.That(manager.Results.Index > resultIndexBeforeFreshSkip || manager.Results.Completed, Is.True,
                    "Fresh next-frame input must skip result step after debug closes.");

                // 4. GameOver screen: BackQuote EarlyUpdate close, synchronous BackQuote before Overlay.Update,
                //    and explicit HideLogWindow without keyboard must never confirm GameOver on the closing frame;
                //    fresh next-frame input confirms GameOver cleanly.
                for (int frame = 0; frame < 600 && !manager.ShowingGameOver; frame++)
                {
                    manager.Update(1f / 30f);
                    if (manager.Results is { Completed: false })
                        manager.SkipResultStep();
                }

                manager.Update(1f / 30f);
                Assert.That(manager.ShowingGameOver, Is.True);
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False);

                // 4a. Real BackQuote EarlyUpdate close on GameOver.
                yield return OpenDebugConsoleWithBackQuote(devices.Keyboard, debugConsole, states);

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Backquote));
                yield return null;
                Assert.That(IsDebugLogWindowVisible(debugConsole), Is.False);
                Assert.That(states.IsDebugging, Is.False);
                Assert.That(manager.CanAcceptInput, Is.True);
                Assert.That(manager.ShowingGameOver, Is.True);

                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                    Is.False, "Touch on debug closing frame must not confirm GameOver.");
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
#if UNITY_EDITOR
                gui.Paint(screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.BackQuote,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = viewport.center,
                }, screenSize);
#endif
                for (int repeat = 0; repeat < 3; repeat++)
                    manager.Update(1f / 30f);
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.BackQuote,
                }, screenSize);
#endif
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False,
                    "BackQuote closing debug console must not confirm GameOver on the closing frame.");
                Assert.That(manager.Session, Is.Not.Null);
                Assert.That(coordinator.HasActiveBattle, Is.True);

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;

                // 4b. Explicit HideLogWindow without keyboard press, before Overlay.Update, on GameOver.
                ShowDebugLogWindow(debugConsole);
                yield return null;
                HideDebugLogWindow(debugConsole);
                Assert.That(manager.CanAcceptInput, Is.True);
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                    Is.False);
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
                gui.SendEvent(new Event
                {
                    type = EventType.MouseDown,
                    button = 0,
                    mousePosition = viewport.center,
                }, screenSize);
#endif
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False,
                    "Explicit HideLogWindow without keyboard must suppress same-frame GameOver confirmation.");

                yield return null;

                // 4c. Synchronous BackQuote InputSystem.Update BEFORE Overlay.Update on GameOver, then next-frame confirm.
                ShowDebugLogWindow(debugConsole);
                yield return null;
                int synchronousCloseFrame = Time.frameCount;
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Backquote));
                InputSystem.Update();
                Assert.That(Time.frameCount, Is.EqualTo(synchronousCloseFrame));
                Assert.That(IsDebugLogWindowVisible(debugConsole), Is.False);
                Assert.That(states.IsDebugging, Is.False);
                Assert.That(manager.CanAcceptInput, Is.True);

                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                    Is.False);
                onGamepadMethod.Invoke(overlay, new object[]
                {
                    new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Confirm),
                });
#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.BackQuote,
                }, screenSize);
#endif
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.False,
                    "Synchronous BackQuote close before Overlay.Update must block same-frame GameOver confirmation.");

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;

#if UNITY_EDITOR
                gui.SendEvent(new Event
                {
                    type = EventType.KeyDown,
                    keyCode = KeyCode.Return,
                }, screenSize);
#else
                Assert.That(overlay.TryHandleBlockingTouch(BattlePresentation.BattleHudIntentKind.PointerDown, viewport.center),
                    Is.True);
#endif
                Assert.That((bool)Field(manager, "_gameOverConfirmed"), Is.True,
                    "Fresh next-frame input must confirm GameOver after debug closes.");
            }
            finally
            {
                if (idleMouse != null)
                    InputSystem.RemoveDevice(idleMouse);
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                if (debugConsole != null && IsDebugLogWindowVisible(debugConsole))
                    HideDebugLogWindow(debugConsole);
                else if (states.IsDebugging)
                    states.LeaveDebugState();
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
    }
}
