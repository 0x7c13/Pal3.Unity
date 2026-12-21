// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Dev;
    using Engine.Extensions;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MiniGameHidesDebugHeaderUntilExitWithoutChangingSettings()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var info = Get<UI.InformationManager>();
            var debug = (TMPro.TextMeshProUGUI)Field(info, "_debugInfo");
            bool enabled = settings.IsDebugInfoEnabled;
            bool detailed = settings.IsDebugInfoDetailed;
#if PAL3
            var sailing = Get<SailingMiniGame>();
#elif PAL3A
            using var scope = new TitleGhostScope();
#endif
            try
            {
                settings.IsDebugInfoDetailed = false;
                settings.IsDebugInfoEnabled = true;
                info.Update(0f);
                Assert.That(debug.enabled, Is.True);
#if PAL3
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(Get<ScriptManager>(), "ClearScripts");
                sailing.Update(0f);
#elif PAL3A
                OpenTitleGhost(0);
#endif
                info.Update(0f);
                Assert.That(debug.enabled, Is.False);
                Assert.That(settings.IsDebugInfoEnabled, Is.True);
                Assert.That(info.TryGetCompactDebugInfoScreenRect(out _), Is.False);
                settings.IsDebugInfoEnabled = false;
                settings.IsDebugInfoEnabled = true;
                info.Update(0f);
                Assert.That(debug.enabled, Is.False);
#if PAL3
                Call(sailing, "Stop");
#elif PAL3A
                Get<MiniGameHost>().Current.Dispose();
#endif
                info.Update(0f);
                Assert.That(debug.enabled, Is.True);
            }
            finally
            {
#if PAL3
                Call(sailing, "Stop");
                Call(Get<ScriptManager>(), "ClearScripts");
#elif PAL3A
                Get<MiniGameHost>().Current?.Dispose();
#endif
                settings.IsDebugInfoDetailed = detailed;
                settings.IsDebugInfoEnabled = enabled;
                info.Update(0f);
            }
        }

        private sealed class MiniGameDebugDevicesScope : IDisposable
        {
            private readonly FieldInputScope _input = FieldInputScope.Begin();

            internal readonly Keyboard Keyboard = CreateTestDevice<Keyboard>();
            internal readonly Gamepad Gamepad = CreateTestDevice<Gamepad>();
            internal readonly Mouse Mouse = CreateTestDevice<Mouse>();

            public void Dispose() => _input.Dispose();
        }

        private static Vector2 MiniGameButtonScreenCenter(Button button, Canvas canvas)
        {
            Camera eventCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var rect = (RectTransform)button.transform;
            return RectTransformUtility.WorldToScreenPoint(eventCamera, rect.TransformPoint(rect.rect.center));
        }

        private static PointerEventData MiniGamePointerData(Vector2 position, int pointerId = -1)
        {
            return new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                pointerId = pointerId,
                position = position,
                pressPosition = position,
            };
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PawnshopHidesDebugHeaderButOrdinaryTradeKeepsIt()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var menu = Get<MainMenu>();
            var debug = (TMPro.TextMeshProUGUI)Field(Get<UI.InformationManager>(), "_debugInfo");
            bool enabled = settings.IsDebugInfoEnabled;
            bool detailed = settings.IsDebugInfoDetailed;
            try
            {
                settings.IsDebugInfoDetailed = false;
                settings.IsDebugInfoEnabled = true;
                Pal3.Instance.Execute(new MiniGameStartPawnshopCommand(0));
                yield return null;
                Assert.That(menu.IsServiceMenuOpen, Is.True);
                Assert.That(debug.enabled, Is.False);
                yield return Activate(ButtonFor("离开"), "touch");
                Assert.That(menu.IsServiceMenuOpen, Is.False);
                Assert.That(debug.enabled, Is.True);

                Pal3.Instance.Execute(new UIShowDealerMenuCommand(@"DealScript\dragShop\q01drag.txt"));
                yield return null;
                Assert.That(menu.IsServiceMenuOpen, Is.True);
                Assert.That(debug.enabled, Is.True);
            }
            finally
            {
                menu.CloseServiceMenu();
                settings.IsDebugInfoDetailed = detailed;
                settings.IsDebugInfoEnabled = enabled;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalSkiAndTitleReplayIsolateDebugConsoleDevicesCallbacksHeldInputsAndStaleConfirm()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            using var devices = new MiniGameDebugDevicesScope();

            using (var scope = new Pal3MiniGameSoundScope())
            {
                // 1. Live Appraisal: held UI direction & drag before debug, custom callbacks, devices, stale confirm, recovery.
                MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, 412);
                try
                {
                    yield return Pal3MiniGameSoundsReady(screen);
                    var driver = screen.Canvas.GetComponent<MiniGameDriver>();
                    driver.enabled = true;

                    AppraisalSession session = AppraisalNativeSession(screen);
                    AppraisalState state = session.State;
                    AppraisalPresentation view = AppraisalNativeView(screen);
                    object models = Field(session, "_models");
                    var dragSurface = (AppraisalDragSurface)Field(view, "_dragSurface");

                    view.StudyTargets[0].onClick.Invoke();
                    yield return null;
                    Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
                    Assert.That(state.StudyZoomed, Is.True);

                    // Hold a rotation direction button and capture drag BEFORE entering debug.
                    MiniGamePointer hold = screen.Root.GetComponentsInChildren<MiniGamePointer>(true)
                        .First(pointer => pointer.Released != null && pointer.gameObject.activeInHierarchy);
                    hold.Pressed?.Invoke(Vector2.zero);
                    Assert.That(screen.Direction.sqrMagnitude, Is.GreaterThan(0.1f));

                    Vector2 zoomCenter = MiniGameButtonScreenCenter(view.ZoomTarget, screen.Canvas);
                    PointerEventData heldDrag = MiniGamePointerData(zoomCenter, pointerId: 41);
                    dragSurface.OnPointerDown(heldDrag);
                    Assert.That((bool)Field(dragSurface, "_captured"), Is.True);

                    states.EnterDebugState();
                    yield return null;

                    Assert.That(screen.IsOpen, Is.True, "Debug console must preserve open minigame presentation.");
                    Assert.That(screen.Canvas.gameObject.activeSelf, Is.True, "Debug console must preserve minigame visibility.");
                    Assert.That(screen.Direction, Is.EqualTo(Vector2.zero), "Entering debug must clear held UI direction.");
                    Assert.That((bool)Field(dragSurface, "_captured"), Is.False, "Entering debug must cancel active model drag.");

                    Vector2 dropBefore = (Vector2)Field(models, "_drop");
                    float zoomBefore = (float)Field(models, "_zoom");

                    // Real keyboard, gamepad, mouse polling while debugging must be ignored.
                    InputSystem.QueueStateEvent(
                        devices.Keyboard,
                        new KeyboardState(Key.Enter, Key.Space, Key.Escape, Key.Tab, Key.W, Key.A, Key.S, Key.D, Key.Q, Key.E, Key.F));
                    InputSystem.QueueStateEvent(
                        devices.Gamepad,
                        new GamepadState { leftStick = new Vector2(1f, 0f) }
                            .WithButton(GamepadButton.South)
                            .WithButton(GamepadButton.East)
                            .WithButton(GamepadButton.West)
                            .WithButton(GamepadButton.North));
                    InputSystem.QueueStateEvent(
                        devices.Mouse,
                        new MouseState { position = zoomCenter + new Vector2(20f, 10f) }
                            .WithButton(MouseButton.Left)
                            .WithButton(MouseButton.Right));
                    yield return null;

                    MiniGameInput sampledDuringDebug = screen.SampleDevices();
                    Assert.That(sampledDuringDebug.DeviceSample, Is.False);
                    Assert.That(sampledDuringDebug.Primary, Is.False);
                    Assert.That(sampledDuringDebug.Cancel, Is.False);
                    Assert.That(sampledDuringDebug.Direction, Is.EqualTo(Vector2.zero));
                    Assert.That(sampledDuringDebug.PointerPosition, Is.Null);

                    // Appraisal custom callbacks (Auxiliary with RemoveAllListeners, NativeButton, Target, Direction, Drag).
                    Button beginButton = AppraisalNativeButton(screen, "Begin appraisal");
                    Button backButton = AppraisalNativeButton(screen, "返回");
                    Button zoomInButton = AppraisalNativeButton(screen, "放大");
                    Button zoomOutButton = AppraisalNativeButton(screen, "缩小");
                    beginButton.onClick.Invoke();
                    backButton.onClick.Invoke();
                    zoomInButton.onClick.Invoke();
                    zoomOutButton.onClick.Invoke();
                    view.StudyTargets[1].onClick.Invoke();
                    ExecuteEvents.Execute(beginButton.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                    ExecuteEvents.Execute(backButton.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                    hold.Pressed?.Invoke(Vector2.zero);

                    PointerEventData blockedDragStart = MiniGamePointerData(zoomCenter, pointerId: 42);
                    dragSurface.OnPointerDown(blockedDragStart);
                    PointerEventData blockedDragMove = MiniGamePointerData(zoomCenter + new Vector2(45f, -30f), pointerId: 42);
                    dragSurface.OnBeginDrag(blockedDragStart);
                    dragSurface.OnDrag(blockedDragMove);

                    Assert.That(screen.IsOpen, Is.True);
                    Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
                    Assert.That(state.StudyZoomed, Is.True);
                    Assert.That(state.StudyItem, Is.Zero);
                    Assert.That((Vector2)Field(models, "_drop"), Is.EqualTo(dropBefore));
                    Assert.That((float)Field(models, "_zoom"), Is.EqualTo(zoomBefore));
                    Assert.That(screen.Direction, Is.EqualTo(Vector2.zero));

                    // Stale pointer-down started during debug + queued Enter/Escape must NOT replay when debug closes.
                    var beginMiniButton = (MiniGameButton)beginButton;
                    PointerEventData stalePress = MiniGamePointerData(MiniGameButtonScreenCenter(beginButton, screen.Canvas), pointerId: 77);
                    beginMiniButton.OnPointerDown(stalePress);

                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                    InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState());
                    InputSystem.QueueStateEvent(devices.Mouse, new MouseState { position = zoomCenter });
                    yield return null;
                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Enter, Key.Escape));

                    states.LeaveDebugState();
                    beginMiniButton.OnPointerClick(stalePress);
                    Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study), "Pointer pressed during debug must not click after debug closes.");
                    yield return null;
                    Assert.That(screen.IsOpen, Is.True, "Queued Escape from debug close must not cancel appraisal.");
                    Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study), "Queued Enter from debug close must not start appraisal.");
                    Assert.That(state.StudyZoomed, Is.True);
                    Assert.That(screen.Direction, Is.EqualTo(Vector2.zero), "Held direction cleared on debug entry must stay cleared.");

                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                    yield return null;

                    // Fresh drag recovers after debug closes.
                    PointerEventData freshDragStart = MiniGamePointerData(zoomCenter, pointerId: 43);
                    dragSurface.OnPointerDown(freshDragStart);
                    PointerEventData freshDragMove = MiniGamePointerData(zoomCenter + new Vector2(36f, 0f), pointerId: 43);
                    dragSurface.OnBeginDrag(freshDragStart);
                    dragSurface.OnDrag(freshDragMove);
                    dragSurface.OnEndDrag(freshDragMove);
                    dragSurface.OnPointerUp(freshDragMove);
                    Assert.That((Vector2)Field(models, "_drop"), Is.Not.EqualTo(dropBefore), "Fresh model drag must recover after debug closes.");

                    // Fresh Enter starts comparison, and live timer pauses while debugging.
                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Enter));
                    yield return null;
                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                    yield return null;
                    Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing), "Fresh Enter must start appraisal after debug closes.");

                    states.EnterDebugState();
                    yield return null;
                    double clockBefore = (double)Field(state, "_clockMilliseconds");
                    for (int step = 0; step < 5; step++)
                    {
                        driver.Pump(0.1f, Time.maximumDeltaTime);
                    }

                    Assert.That((double)Field(state, "_clockMilliseconds"), Is.EqualTo(clockBefore),
                        "Live appraisal timer must pause while debugging.");
                    states.LeaveDebugState();
                    yield return null;
                    driver.Pump(0.05f, Time.maximumDeltaTime);
                    Assert.That((double)Field(state, "_clockMilliseconds"), Is.GreaterThan(clockBefore),
                        "Live appraisal timer must resume after leaving debug.");
                }
                finally
                {
                    if (states.IsDebugging)
                    {
                        states.LeaveDebugState();
                    }

                    screen.Dispose();
                }

                // 2. Live Ski: custom ActionButtons (RemoveAllListeners), world pointer, live timer/distance pause, recovery.
                MiniGameScreen skiScreen = Pal3MiniGameSoundsOpen(true, 412);
                try
                {
                    yield return Pal3MiniGameSoundsReady(skiScreen);
                    yield return SkiNativeBegin(skiScreen);
                    var skiDriver = skiScreen.Canvas.GetComponent<MiniGameDriver>();
                    skiDriver.enabled = true;
                    SkiSession ski = SkiNativeSession(skiScreen);
                    Assert.That(ski.State.Mode, Is.EqualTo(SkiRoundMode.Running));

                    states.EnterDebugState();
                    yield return null;

                    float distanceBefore = (float)Field(ski, "_distance");
                    int secondsBefore = ski.State.Seconds;

                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Space, Key.Enter, Key.Escape, Key.E, Key.Tab));
                    InputSystem.QueueStateEvent(
                        devices.Gamepad,
                        new GamepadState()
                            .WithButton(GamepadButton.South)
                            .WithButton(GamepadButton.East)
                            .WithButton(GamepadButton.West));
                    yield return null;

                    Button jumpButton = skiScreen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "Ski jump");
                    Button accelButton = skiScreen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "Ski accelerate");
                    Button endButton = skiScreen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "Ski end");
                    MiniGamePointer worldPointer = skiScreen.Root.GetComponentsInChildren<MiniGamePointer>(true)
                        .Single(p => p.gameObject.name == "Ski world input");

                    jumpButton.onClick.Invoke();
                    accelButton.onClick.Invoke();
                    endButton.onClick.Invoke();
                    worldPointer.OnPointerDown(MiniGamePointerData(new Vector2(400f, 300f), pointerId: 51));
                    worldPointer.Pressed?.Invoke(Vector2.zero);

                    for (int step = 0; step < 5; step++)
                    {
                        skiDriver.Pump(0.1f, Time.maximumDeltaTime);
                    }

                    Assert.That(ski.State.Mode, Is.EqualTo(SkiRoundMode.Running), "Ski must not cancel or finish during debug.");
                    Assert.That((float)Field(ski, "_distance"), Is.EqualTo(distanceBefore), "Live Ski motion must pause during debug.");
                    Assert.That(ski.State.Seconds, Is.EqualTo(secondsBefore));
                    Assert.That((bool)Field(ski, "_jumpRequested"), Is.False);
                    Assert.That((bool)Field(ski, "_accelerateRequested"), Is.False);

                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                    InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState());
                    yield return null;
                    states.LeaveDebugState();
                    yield return null;

                    jumpButton.onClick.Invoke();
                    Assert.That((bool)Field(ski, "_jumpRequested"), Is.True, "Ski jump button must recover after leaving debug.");
                    skiDriver.Pump(0.05f, Time.maximumDeltaTime);
                    Assert.That((float)Field(ski, "_distance"), Is.GreaterThan(distanceBefore), "Live Ski motion must resume after leaving debug.");
                }
                finally
                {
                    if (states.IsDebugging)
                    {
                        states.LeaveDebugState();
                    }

                    skiScreen.Dispose();
                }
            }

            // 3. Title Replay screen (TitleReplayManager): Escape/Back blocked during debug and recovers cleanly.
            using (var preferences = new ReplayPreferences())
            {
                var menu = Get<MainMenu>();
                Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Appraisal);
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                yield return null;
                Call(menu, "ShowNativeTitleReplays");
                yield return null;
                yield return Activate(ButtonFor("古董鉴定"), "mouse");
                yield return null;
                yield return Activate(ButtonFor("开始游戏"), "mouse");
                MiniGameScreen replayScreen = menu.TitleReplays.Runtime.Current;
                Assert.That(replayScreen, Is.Not.Null);
                try
                {
                    yield return Wait(() => replayScreen.IsReady, "title replay appraisal ready");

                    states.EnterDebugState();
                    yield return null;

                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Escape));
                    yield return null;
                    AppraisalNativeButton(replayScreen, "返回").onClick.Invoke();
                    Assert.That(replayScreen.IsOpen, Is.True, "Title Replay must not cancel while debug console owns input.");
                    Assert.That(menu.TitleReplays.Active, Is.EqualTo(TitleMiniGame.Appraisal));

                    states.LeaveDebugState();
                    yield return null;
                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                    yield return null;

                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Escape));
                    yield return null;
                    InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                    yield return Wait(() => menu.TitleReplays.Active == null && menu.IsOpen,
                        "fresh Escape exits Title Replay after closing debug console");
                }
                finally
                {
                    if (states.IsDebugging)
                    {
                        states.LeaveDebugState();
                    }

                    menu.TitleReplays?.Cancel(returnToMenu: false);
                    menu.HideMenu();
                    states.TryGoToState(GameState.Gameplay);
                }
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SailingDebugConsolePausesBoatClearsHeldTurnBlocksInputsAndHudThenRecovers()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            using var devices = new MiniGameDebugDevicesScope();

            try
            {
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(scripts, "ClearScripts");
                sailing.Update(0f);
                yield return Wait(() => sailing.CanOpenMenu, "sailing ready");

                var hud = (GameObject)Field(sailing, "_hud");
                Assert.That(hud, Is.Not.Null);
                Assert.That(hud.activeSelf, Is.True);
                Assert.That(Field(sailing, "_gear"), Is.Null, "Unshifted baseline starts at native 2.26 speed.");
                Assert.That((float)Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f).Within(1e-4f));

                Button leftButton = hud.GetComponentsInChildren<Button>(true).Single(b => b.name == "左舵");
                Button rightButton = hud.GetComponentsInChildren<Button>(true).Single(b => b.name == "右舵");
                Button lowGearButton = hud.GetComponentsInChildren<Button>(true).Single(b => b.name == "一挡");
                MiniGamePointer leftPointer = leftButton.GetComponent<MiniGamePointer>();
                MiniGamePointer rightPointer = rightButton.GetComponent<MiniGamePointer>();

                // Hold rudder BEFORE entering debug.
                leftPointer.Pressed?.Invoke(Vector2.zero);
                Assert.That((float)Field(sailing, "_heldTurn"), Is.EqualTo(-1f));

                states.EnterDebugState();
                Assert.That(sailing.CanOpenMenu, Is.False, "CanControl/CanOpenMenu must immediately reject debug state.");

                // Immediate HUD callbacks before Update must already be rejected.
                lowGearButton.onClick.Invoke();
                rightPointer.Pressed?.Invoke(Vector2.zero);
                Assert.That(Field(sailing, "_gear"), Is.Null);
                Assert.That((float)Field(sailing, "_heldTurn"), Is.Not.EqualTo(1f));

                // Let live Pal3.Update drive SailingMiniGame.Update while debugging.
                yield return null;
                Assert.That((float)Field(sailing, "_heldTurn"), Is.Zero, "Entering debug must clear held rudder turn.");
                Assert.That(hud.activeSelf, Is.False, "Sailing HUD must hide while debug console owns input.");

                Vector3 positionBefore = (Vector3)Field(sailing, "_position");
                float sideSpeedBefore = (float)Field(sailing, "_sideSpeed");
                int hpBefore = sailing.ShipHealth;

                // Keyboard, gamepad, HUD callbacks and Update ticks cannot turn, shift, or advance boat while debugging.
                InputSystem.QueueStateEvent(
                    devices.Keyboard,
                    new KeyboardState(Key.D, Key.RightArrow, Key.DownArrow, Key.UpArrow));
                InputSystem.QueueStateEvent(
                    devices.Gamepad,
                    new GamepadState { leftStick = new Vector2(1f, 0f) }
                        .WithButton(GamepadButton.LeftShoulder)
                        .WithButton(GamepadButton.RightShoulder));
                yield return null;
                sailing.Update(0.25f);
                lowGearButton.onClick.Invoke();
                rightPointer.OnPointerDown(MiniGamePointerData(Vector2.zero, pointerId: 61));

                Assert.That((Vector3)Field(sailing, "_position"), Is.EqualTo(positionBefore));
                Assert.That((float)Field(sailing, "_sideSpeed"), Is.EqualTo(sideSpeedBefore));
                Assert.That(Field(sailing, "_gear"), Is.Null);
                Assert.That((float)Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f).Within(1e-4f));
                Assert.That((float)Field(sailing, "_heldTurn"), Is.Zero);
                Assert.That(sailing.ShipHealth, Is.EqualTo(hpBefore));

                // Stale queued DownArrow/D on the debug close frame must NOT shift gear or steer.
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState());
                yield return null;
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.DownArrow, Key.D));
                states.LeaveDebugState();
                yield return null;

                Assert.That(hud.activeSelf, Is.True, "Closing debug must restore normal sailing HUD.");
                Assert.That(sailing.CanOpenMenu, Is.True);
                Assert.That(Field(sailing, "_gear"), Is.Null, "Stale close-frame DownArrow must not shift gear.");
                Assert.That((float)Field(sailing, "_targetSpeed"), Is.EqualTo(2.26f).Within(1e-4f));
                Assert.That((float)Field(sailing, "_heldTurn"), Is.Zero);
                Assert.That((Vector3)Field(sailing, "_position"), Is.EqualTo(positionBefore));

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;

                // Fresh keyboard gear shift, HUD gear button, and rudder steering all recover cleanly.
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.DownArrow));
                yield return null;
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(3), "Fresh DownArrow from unshifted 2.26 must select top manual gear 3.");
                Assert.That((float)Field(sailing, "_targetSpeed"), Is.EqualTo(SailingSimulation.GearSpeed(3)).Within(1e-4f));

                lowGearButton.onClick.Invoke();
                Assert.That(Field(sailing, "_gear"), Is.EqualTo(0), "Fresh HUD gear click must recover after debug closes.");

                Vector3 beforeSteer = (Vector3)Field(sailing, "_position");
                rightPointer.Pressed?.Invoke(Vector2.zero);
                Assert.That((float)Field(sailing, "_heldTurn"), Is.EqualTo(1f));
                sailing.Update(0.2f);
                rightPointer.Released?.Invoke();
                Assert.That((float)Field(sailing, "_heldTurn"), Is.Zero);
                Assert.That((Vector3)Field(sailing, "_position"), Is.Not.EqualTo(beforeSteer));
                Assert.That(Mathf.Abs((float)Field(sailing, "_sideSpeed")), Is.GreaterThan(0.01f),
                    "Fresh HUD rudder hold must steer after debug closes.");
            }
            finally
            {
                if (states.IsDebugging)
                {
                    states.LeaveDebugState();
                }

                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator GhostHuntDebugConsoleIsolatesLiveDevicesRawMousePollingHeldInputsAndStaleConfirm()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            using var devices = new MiniGameDebugDevicesScope();

            GhostHuntRound round = OpenTitleGhost(0);
            try
            {
                yield return ReadyTitleGhost(round);
                MiniGameScreen screen = GhostScreen(round);
                var driver = screen.Canvas.GetComponent<MiniGameDriver>();
                driver.enabled = true;

                Button upButton = screen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "↑");
                MiniGamePointer upHold = upButton.GetComponent<MiniGamePointer>();
                Button useButton = screen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "布置 · A");
                Button startButton = screen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "开始 · X");
                Button leaveButton = screen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "离开 · B");
                Button modeButton = screen.Root.GetComponentsInChildren<Button>(true).Single(b => b.name == "机关 / 道具");
                MiniGamePointer boardPointer = screen.Board.GetComponent<MiniGamePointer>();

                // Hold UI direction button BEFORE entering debug.
                upHold.Pressed?.Invoke(Vector2.zero);
                Assert.That(screen.Direction, Is.EqualTo(Vector2.up));

                states.EnterDebugState();
                yield return null;

                Assert.That(screen.IsOpen, Is.True, "Debug console must preserve open ghost hunt presentation.");
                Assert.That(screen.Canvas.gameObject.activeSelf, Is.True);
                Assert.That(screen.Direction, Is.EqualTo(Vector2.zero), "Entering debug must clear held UI direction.");

                Vector3 posBefore = (Vector3)Field(round, "_position");
                int selectedBefore = (int)Field(round, "_selected");
                int trapsBefore = GhostMechanicsList(round, "_traps").Count;

                // Keyboard, gamepad, mouse, UI clicks, board pointer and direction hold cannot mutate state during debug.
                InputSystem.QueueStateEvent(
                    devices.Keyboard,
                    new KeyboardState(Key.Enter, Key.Space, Key.Escape, Key.Tab, Key.W, Key.A, Key.S, Key.D, Key.Q, Key.E, Key.F, Key.R));
                InputSystem.QueueStateEvent(
                    devices.Gamepad,
                    new GamepadState { leftStick = new Vector2(1f, 0f), rightStick = new Vector2(0f, 1f) }
                        .WithButton(GamepadButton.South)
                        .WithButton(GamepadButton.East)
                        .WithButton(GamepadButton.West)
                        .WithButton(GamepadButton.North)
                        .WithButton(GamepadButton.Start));
                InputSystem.QueueStateEvent(
                    devices.Mouse,
                    new MouseState { position = new Vector2(400f, 300f) }
                        .WithButton(MouseButton.Left)
                        .WithButton(MouseButton.Right));
                yield return null;

                MiniGameInput sampledDuringDebug = screen.SampleDevices();
                Assert.That(sampledDuringDebug.DeviceSample, Is.False);
                Assert.That(sampledDuringDebug.Primary, Is.False);
                Assert.That(sampledDuringDebug.Cancel, Is.False);
                Assert.That(sampledDuringDebug.Direction, Is.EqualTo(Vector2.zero));
                Assert.That(sampledDuringDebug.PointerPosition, Is.Null);
                Assert.That(
                    typeof(GhostHuntRound).GetProperty("CurrentPropPointer", Members).GetValue(round),
                    Is.Null,
                    "Ghost raw prop pointer polling must return null while debugging.");

                useButton.onClick.Invoke();
                startButton.onClick.Invoke();
                leaveButton.onClick.Invoke();
                modeButton.onClick.Invoke();
                ExecuteEvents.Execute(leaveButton.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                boardPointer.OnPointerDown(MiniGamePointerData(new Vector2(400f, 300f), pointerId: 81));
                upHold.OnPointerDown(MiniGamePointerData(MiniGameButtonScreenCenter(upButton, screen.Canvas), pointerId: 82));

                Assert.That(screen.IsOpen, Is.True);
                Assert.That((bool)Field(round, "_editing"), Is.True);
                Assert.That((bool)Field(round, "_propsMode"), Is.False);
                Assert.That((bool)Field(round, "_confirmEditingExit"), Is.False);
                Assert.That((int)Field(round, "_selected"), Is.EqualTo(selectedBefore));
                Assert.That(GhostMechanicsList(round, "_traps").Count, Is.EqualTo(trapsBefore));
                Assert.That((Vector3)Field(round, "_position"), Is.EqualTo(posBefore));
                Assert.That(screen.Direction, Is.EqualTo(Vector2.zero));

                // Stale pointer-down started during debug + queued Escape/Tab must NOT replay when debug closes.
                var leaveMiniButton = (MiniGameButton)leaveButton;
                PointerEventData staleLeave = MiniGamePointerData(MiniGameButtonScreenCenter(leaveButton, screen.Canvas), pointerId: 88);
                leaveMiniButton.OnPointerDown(staleLeave);

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(devices.Gamepad, new GamepadState());
                InputSystem.QueueStateEvent(devices.Mouse, new MouseState { position = new Vector2(400f, 300f) });
                yield return null;
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Escape, Key.Tab));

                states.LeaveDebugState();
                leaveMiniButton.OnPointerClick(staleLeave);
                Assert.That((bool)Field(round, "_confirmEditingExit"), Is.False, "Pointer pressed during debug must not click after debug closes.");
                yield return null;
                Assert.That((bool)Field(round, "_confirmEditingExit"), Is.False, "Queued Escape from debug close must not trigger exit confirmation.");
                Assert.That((bool)Field(round, "_editing"), Is.True, "Queued Tab from debug close must not start the round.");
                Assert.That(screen.Direction, Is.EqualTo(Vector2.zero));

                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;

                // Fresh Tab starts the round, then verify raw mouse raycast gate & timer pause during active hunt.
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState(Key.Tab));
                yield return null;
                InputSystem.QueueStateEvent(devices.Keyboard, new KeyboardState());
                yield return null;
                Assert.That((bool)Field(round, "_editing"), Is.False, "Fresh Tab must start ghost hunting after leaving debug.");

                object boss = GhostMechanicsList(round, "_ghosts")[0];
                AiActor ai = GhostAiStateOf(boss);
                ai.Recovery.FixedStopped = true;
                var stage = GhostMechanicsStage(round);
                var model = GhostRecoveryModel(boss);
                GhostHuntGeometry.Box raw = GhostHuntGeometry.ReadActor(model.Model);
                Vector3 center = ai.Pose.Render.ToUnityPosition() + raw.Center;
                stage.Render(center + new Vector3(11f, 15f, -17f), center, 52f);
                Vector2 hit = GhostAiPointerAtWorld(round, center);
                InputSystem.QueueStateEvent(devices.Mouse, new MouseState { position = hit });
                yield return null;
                stage.Render(center + new Vector3(11f, 15f, -17f), center, 52f);

                Assert.That((bool)Call(round, "NativeGhostMouseRayHitsRole", ai), Is.True,
                    "Normal runtime mouse ray must hit the rendered boss ghost when not debugging.");

                states.EnterDebugState();
                yield return null;

                float timeBefore = (float)Field(round, "_time");
                stage.Render(center + new Vector3(11f, 15f, -17f), center, 52f);
                Assert.That((bool)Call(round, "NativeGhostMouseRayHitsRole", ai), Is.False,
                    "Ghost AI raw mouse raycast must ignore Mouse.current while debugging.");
                Assert.That(
                    typeof(GhostHuntRound).GetProperty("CurrentPropPointer", Members).GetValue(round),
                    Is.Null);

                for (int step = 0; step < 5; step++)
                {
                    driver.Pump(0.1f, Time.maximumDeltaTime);
                }

                Assert.That((float)Field(round, "_time"), Is.EqualTo(timeBefore),
                    "Live ghost hunt timer must pause while debugging.");

                states.LeaveDebugState();
                yield return null;
                driver.Pump(0.05f, Time.maximumDeltaTime);
                Assert.That((float)Field(round, "_time"), Is.LessThan(timeBefore),
                    "Live ghost hunt timer must resume after leaving debug.");
                stage.Render(center + new Vector3(11f, 15f, -17f), center, 52f);
                Assert.That((bool)Call(round, "NativeGhostMouseRayHitsRole", ai), Is.True,
                    "Ghost AI mouse raycast must recover after leaving debug.");
            }
            finally
            {
                if (states.IsDebugging)
                {
                    states.LeaveDebugState();
                }

                GhostScreen(round)?.Dispose();
            }

            AssertQaAudioMuted();
        }
#endif
    }
}
