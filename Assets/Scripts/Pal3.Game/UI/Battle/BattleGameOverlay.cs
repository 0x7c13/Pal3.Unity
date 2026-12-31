// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using BattleEditor;
    using Engine.Services;
    using Game.Input;
    using global::Pal3.Battle.Presentation;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.EnhancedTouch;
    using UI;
    using UI.Toolkit;
    using Image = UnityEngine.UIElements.Image;
    using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

    internal sealed class BattleGameOverlay : MonoBehaviour
    {
        // Keep paused battle presentation on a Toolkit layer sorted
        // strictly below IngameDebugConsole (1001) so IMGUI never paints over it.
        private const int DebugPresentationCanvasSortingOrder = 100;
        private bool _gameOverArtChecked;
        private Texture _gameOverArt;

        private const string GameOverImagePath = "basedata.cpk\\ui\\GameOver\\di.tga";

        // Both games store the lettering in the bottom 600 rows of a padded 256 x 1024 texture.
        internal static readonly Rect GameOverUv = new(0, 0, 1, 600f / 1024);

        private static readonly float AutomaticToggleY = new BattleHudLayout(BattleData.Variant).AttackSequenceY - 4;

        private readonly BattleHudView _hud = new(simulateTouchWithMouse: false, allowToolAiEditing: false);
        private BattleManager _manager;
        private bool _applicationPaused;
        private bool _repeatKeyDown;
        private BattleData _data;
        private BattlePreview _view;
        private UnityEngine.Camera _displayCamera;
        private Settings.MotionVectorRequest _displayMotion;
        private VisualOverlay _debugPresentation;
        private Image _debugPresentationImage;
        private BattleEditorGamepadInput _gamepad;
        private GUIStyle _automaticToggleStyle;
        private GUIStyle _automaticToggleSource;
        private readonly PointerContacts _touchPointers = new();
        private int? _automaticToggleFinger;
        private bool _touchEvents;
        private bool _touchLayout;
        private bool _checkTouchLayout;
        private bool _hadHudInput;
        private bool _blocksHud;
        private int _suppressGuiPointerThroughFrame = -1;
        private long _observedDebugExitGeneration;
        private int _suppressInputThroughFrame = -1;
        private int _automaticToggleHotControl;
        private int _pendingAutomaticToggleReleaseControl;
        private double? _frozenPointerSeconds;

        internal bool ToolkitActive => _hud.ToolkitActive;

        private bool OwnsAutomaticToggleHotControl => _automaticToggleHotControl != 0 &&
            GUIUtility.hotControl == _automaticToggleHotControl;

        internal bool OwnsAnyGuiHotControl => _hud.OwnsAnyGuiHotControl || OwnsAutomaticToggleHotControl;

        private bool HasForeignGuiHotControl => GUIUtility.hotControl != 0 && !OwnsAnyGuiHotControl;

        internal void NoteDebugStateLeft()
        {
            if (_manager != null)
                _observedDebugExitGeneration = _manager.DebugExitGeneration;
            _suppressInputThroughFrame = Time.frameCount;
        }

        private bool IsSuppressingDebugExitInput()
        {
            if (_manager != null)
            {
                long debugExitGeneration = _manager.DebugExitGeneration;
                if (debugExitGeneration != _observedDebugExitGeneration)
                {
                    _observedDebugExitGeneration = debugExitGeneration;
                    _suppressInputThroughFrame = Time.frameCount;
                }
            }

            return Time.frameCount <= _suppressInputThroughFrame;
        }

        private bool CanAcceptBattleInput()
        {
            bool suppressingExit = IsSuppressingDebugExitInput();
            return _manager?.CanAcceptInput == true && !suppressingExit;
        }

        private void ReleaseAutomaticToggleHotControl()
        {
            if (_pendingAutomaticToggleReleaseControl != 0 &&
                GUIUtility.hotControl == _pendingAutomaticToggleReleaseControl)
            {
                GUIUtility.hotControl = 0;
                _pendingAutomaticToggleReleaseControl = 0;
            }

            if (_automaticToggleHotControl == 0)
                return;

            if (GUIUtility.hotControl == _automaticToggleHotControl)
            {
                GUIUtility.hotControl = 0;
                _pendingAutomaticToggleReleaseControl = 0;
            }
            else
            {
                _pendingAutomaticToggleReleaseControl = _automaticToggleHotControl;
            }

            _automaticToggleHotControl = 0;
        }

        private void FlushPendingAutomaticToggleHotControl()
        {
            if (_pendingAutomaticToggleReleaseControl != 0)
            {
                if (GUIUtility.hotControl == _pendingAutomaticToggleReleaseControl)
                    GUIUtility.hotControl = 0;
                _pendingAutomaticToggleReleaseControl = 0;
            }

            if (_automaticToggleHotControl != 0 && GUIUtility.hotControl != _automaticToggleHotControl)
                _automaticToggleHotControl = 0;
        }

        private void SyncHudInputFocus(bool canAcceptInput)
        {
            if (!canAcceptInput)
            {
                if (_hadHudInput)
                    _hud.SetInputFocus(false);
                else
                    _hud.ReleaseOwnedGuiHotControls();
                _hadHudInput = false;
            }
            else if (!_hadHudInput)
            {
                _hud.SetInputFocus(Application.isFocused);
                _hadHudInput = true;
            }
        }

        internal void Bind(BattleManager manager, BattleData data, BattlePreview view)
        {
            _gameOverArtChecked = false;
            _gameOverArt = null;
            _manager = manager;
            _observedDebugExitGeneration = manager.DebugExitGeneration;
            _suppressInputThroughFrame = -1;
            _hud.PromptStyle = ServiceLocator.GetExisting<Settings.GameSettings>()?.InputPrompts ?? Settings.InputPromptStyle.Automatic;
            _hud.UseVitalDisplay(manager.VitalDisplay);
            _hud.Attach(ServiceLocator.GetExisting<UI.TouchControlUIManager>()?.Hud);
            _hud.Presenter.AllowToolAiEditing = false;
            _hud.BindBattle(manager.Session, data, view, null, null);
            _hud.Presenter.RestoreMenuMemory(manager.MenuMemory);
            InputDevice activeDevice = ServiceLocator.GetExisting<InputManager>()?.GetLastActiveInputDevice();
            _hud.SetInitialGamepad(activeDevice as Gamepad);
            _data = data;
            _view = view;
            _view.View.ExpandReferenceFraming = true;
            // The battle is drawn from an offscreen render. Keep a display camera active for the Game view.
            _displayCamera = gameObject.AddComponent<UnityEngine.Camera>();
            _displayCamera.clearFlags = CameraClearFlags.SolidColor;
            _displayCamera.backgroundColor = Color.black;
            _displayCamera.cullingMask = 0;
            // This camera only clears the display behind the overlay. Keep it
            // LDR and omit URP camera data to avoid a second temporal history.
            _displayCamera.allowHDR = false;
            _displayCamera.allowMSAA = false;
            SyncMotionVectors();
            // Layout follows touch capability for the whole battle. Input ownership can still
            // move freely between touch, mouse, keyboard and gamepad.
            _touchLayout = Application.isMobilePlatform || InputManager.HasEnabledTouchscreen ||
                InputManager.IsTouchDevice(activeDevice) && activeDevice.enabled;
            _checkTouchLayout = false;
            _hud.AcceptGuiPointer = !Application.isMobilePlatform;
            EnhancedTouchSupport.Enable();
            _touchEvents = true;
            InputSystem.onDeviceChange += OnDeviceChange;
            Touch.onFingerDown += OnFingerDown;
            Touch.onFingerMove += OnFingerMove;
            Touch.onFingerUp += OnFingerUp;
            _hud.PointerTookControl += SuspendGamepad;
            _hud.MouseScrolled += OnMouseScrolled;
            _hud.KeyboardTookControl += OnKeyboardControl;
            _hud.ManualCommandSelected += manager.CancelQueuedRepeat;
            _gamepad = new BattleEditorGamepadInput(() => isActiveAndEnabled && Application.isFocused && CanAcceptBattleInput(), OnGamepad,
                canUseLeftTrigger: _hud.CanUseLeftTrigger);
        }

        private BattleManager.RepeatHandling RouteRepeat()
        {
            var page = _hud.Presenter.Page;
            var handling = _manager.RouteRepeat();
            if (handling != BattleManager.RepeatHandling.PassToHud)
                UiSound.Play(handling == BattleManager.RepeatHandling.Queued ? UiCue.Wheel : UiCue.Deny);
            // A queued R replaces the current draft, just like an immediate R.
            // Return to the wheel so a fresh manual choice can still cancel it.
            if (handling == BattleManager.RepeatHandling.Queued && page != BattleHudPage.Commands)
            {
                // Retire the held pointer before Open clears its capture.
                _hud.CancelInput();
                _hud.Presenter.Open(BattleHudPage.Commands);
            }
            return handling;
        }

        private void OnGamepad(BattleEditorGamepadIntent input)
        {
            if (SyncGamepadBlock() && input.IsRepeat)
                return;
            if (!CanAcceptBattleInput() || _manager.Session == null)
                return;
            bool confirmOrCancel = input.Kind is BattleEditorGamepadIntentKind.Confirm or BattleEditorGamepadIntentKind.Cancel;
            if (_manager.ShowingGameOver)
            {
                if (confirmOrCancel)
                {
                    RecordGamepad();
                    _manager.ConfirmGameOver();
                }
                return;
            }
            if (_manager.Results is { } results)
            {
                if (confirmOrCancel)
                {
                    RecordGamepad();
                    if (input.Kind == BattleEditorGamepadIntentKind.Cancel && results.StatisticsVisible)
                    {
                        UiSound.Play(UiCue.Back);
                        results.CloseStatistics();
                    }
                    else
                        _manager.SkipResultStep();
                }
                return;
            }
            if (_manager.Session.IsModalPresentation)
            {
                if (input.Kind == BattleEditorGamepadIntentKind.Cancel)
                {
                    RecordGamepad();
                    _manager.Session.SkipModalPresentation();
                }
                return;
            }
            if (_manager.Session.IsCoAttackPresentationBlockingInput)
            {
                if (confirmOrCancel)
                {
                    RecordGamepad();
                    _manager.Session.SkipCoAttackPresentation();
                }
                return;
            }
            if (_manager.Session.Status != global::Pal3.Battle.BattleSessionStatus.Running)
                return;
            // Start is the editor's transport button. In game it stops automatic allies
            // without taking Cancel away from the manual controller's menu.
            if (input.Kind == BattleEditorGamepadIntentKind.Transport && CanToggleAutomatic ||
                input.Kind == BattleEditorGamepadIntentKind.Cancel && _manager.AutomaticBattleEnabled && _manager.Session.PendingInputActor == null)
            {
                RecordGamepad();
                _manager.StopAutomaticBattle();
                ReleaseAutomaticToggleHotControl();
                return;
            }
            if (input.Kind == BattleEditorGamepadIntentKind.Transport)
                return;
            if (input.Kind == BattleEditorGamepadIntentKind.Cancel && _manager.HasQueuedRepeat)
            {
                RecordGamepad();
                _manager.CancelQueuedRepeat();
                return;
            }
            _hud.BindBattle(_manager.Session, _data, _view, null, null);
            if (input.Kind == BattleEditorGamepadIntentKind.Repeat)
            {
                var handling = RouteRepeat();
                if (handling == BattleManager.RepeatHandling.Unavailable)
                    return;
                if (handling == BattleManager.RepeatHandling.Queued)
                {
                    RecordGamepad();
                    _hud.SetInitialGamepad(_gamepad?.DispatchingDevice as Gamepad);
                    _hud.TakeGamepadInput(_manager.Session);
                    return;
                }
            }
            if (_hud.DispatchGamepadNavigation(_manager.Session, input, _gamepad))
                RecordGamepad();
        }

        // Device-reset replay has no dispatching device and must not take ownership.
        private void RecordGamepad()
        {
            if (_gamepad?.DispatchingDevice is { added: true, enabled: true } pad)
            {
                ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(pad);
            }
        }

        private void CancelHudTouches()
        {
            _touchPointers.Clear();
            _automaticToggleFinger = null;
            _hud.CancelUnreleasedTouch();
        }

        private void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (!_touchLayout && device is Touchscreen && change is InputDeviceChange.Added or InputDeviceChange.Enabled or InputDeviceChange.Reconnected)
                _checkTouchLayout = true;
            if (!InputManager.InterruptsPress(change))
                return;
            if (device is Keyboard)
                _repeatKeyDown = false;
            if (device is not Touchscreen)
                return;
            foreach (var key in _touchPointers.ForDevice(device.deviceId))
                CancelTouch(key);
        }

        private void CancelTouch((int Device, int Touch) key)
        {
            int id = _touchPointers.End(key);
            if (id == 0)
                return;
            if (_automaticToggleFinger == id)
                _automaticToggleFinger = null;
            else
                _hud.SendPointer(BattleHudIntentKind.PointerCancel, id, default, isTouch: true);
        }

        private void OnFingerDown(Finger finger) => SendTouch(finger, BattleHudIntentKind.PointerDown);

        private void OnFingerMove(Finger finger) => SendTouch(finger, BattleHudIntentKind.PointerMove);

        private void OnFingerUp(Finger finger) => SendTouch(finger,
            finger.lastTouch.phase == UnityEngine.InputSystem.TouchPhase.Canceled ? BattleHudIntentKind.PointerCancel : BattleHudIntentKind.PointerUp);

        private void SendTouch(Finger finger, BattleHudIntentKind phase)
        {
            if (_applicationPaused || !CanAcceptBattleInput() || !isActiveAndEnabled || !Application.isFocused)
                return;
            SyncHudInputFocus(canAcceptInput: true);
            RouteTouch(finger, phase);
        }

        internal void RouteTouch(Finger finger, BattleHudIntentKind phase)
        {
            var key = (finger.screen.deviceId, finger.index);
            if (phase == BattleHudIntentKind.PointerDown)
            {
                // Slot reuse proves a previous release was missed. Retire only
                // that contact before assigning a new gesture id.
                CancelTouch(key);
                ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(finger.screen);
                ReleaseAutomaticToggleHotControl();
                _hud.CancelGuiPointerForTouch();
            }
            _suppressGuiPointerThroughFrame = Time.frameCount + 1;
            if (!_hud.CanReceiveTouch)
            {
                if (phase is not (BattleHudIntentKind.PointerUp or BattleHudIntentKind.PointerCancel))
                    return;
                phase = BattleHudIntentKind.PointerCancel;
            }

            // EnhancedTouch delivers ordered edges. Only Down can establish
            // a capture. A stale Up after pause or removal must not create one.
            int pointerId = phase switch
            {
                BattleHudIntentKind.PointerDown => _touchPointers.Begin(key),
                BattleHudIntentKind.PointerUp or BattleHudIntentKind.PointerCancel => _touchPointers.End(key),
                _ => _touchPointers.Current(key)
            };
            if (pointerId == 0)
                return;
            Vector2 screen = finger.lastTouch.screenPosition;
            Vector2 point = new(screen.x, Screen.height - screen.y);
            if (_automaticToggleFinger == pointerId)
            {
                if (phase is BattleHudIntentKind.PointerUp or BattleHudIntentKind.PointerCancel)
                    _automaticToggleFinger = null;
                return;
            }
            if (phase == BattleHudIntentKind.PointerDown && CanToggleAutomatic && AutomaticToggleRect().Contains(point))
            {
                _automaticToggleFinger = pointerId;
                _manager.StopAutomaticBattle();
                ReleaseAutomaticToggleHotControl();
                return;
            }

            if (TryHandleBlockingTouch(phase, point))
            {
                return;
            }

            _hud.SendPointer(phase, pointerId, point, isTouch: true);
        }

        internal static Rect CurrentViewport() => FitViewport(new Rect(0, 0, Screen.width, Screen.height));

        internal bool TryHandleBlockingTouch(BattleHudIntentKind phase, Vector2 point, Rect? viewport = null)
        {
            if (!CanAcceptBattleInput() || _manager.Session == null ||
                (!_manager.ShowingGameOver && _manager.Results == null &&
                    !_manager.Session.IsModalPresentation &&
                    !_manager.Session.IsCoAttackPresentationBlockingInput))
            {
                return false;
            }

            // A result or modal can take over between Down and Up, before
            // the next HUD redraw. Do not wait for all other fingers to lift.
            CancelHudTouches();
            Rect activeViewport = viewport ?? CurrentViewport();
            if (phase != BattleHudIntentKind.PointerDown || !activeViewport.Contains(point))
            {
                return true;
            }

            if (_manager.ShowingGameOver)
            {
                _manager.ConfirmGameOver();
            }
            else if (_manager.Results != null)
            {
                _manager.SkipResultStep();
            }
            else if (_manager.Session.IsModalPresentation)
            {
                _manager.Session.SkipModalPresentation();
            }
            else
            {
                _manager.Session.SkipCoAttackPresentation();
            }

            return true;
        }

        private static void OnMouseScrolled()
        {
            ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(Mouse.current);
        }

        private void OnKeyboardControl()
        {
            ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(Keyboard.current);
            SuspendGamepad();
        }

        private void SuspendGamepad()
        {
            _gamepad?.Suspend();
            _hud.ResetGamepadNavigation(_gamepad);
        }

        private void Update()
        {
            if (!_hud.ToolkitActive)
                _hud.AdvanceVitalDisplay(_manager?.Session, Time.unscaledDeltaTime,
                    !_applicationPaused && _manager?.CanAcceptInput == true);
            SyncGamepadBlock();
            bool canAcceptBattleInput = CanAcceptBattleInput();
            if (_manager?.CanPresent != true || _manager.CanAcceptInput)
                HideDebugPresentation();

            if (_manager?.CanAcceptInput != true)
                _frozenPointerSeconds ??= BattleGui.TimeSeconds;
            else
                _frozenPointerSeconds = null;

            if (!canAcceptBattleInput)
            {
                ReleaseAutomaticToggleHotControl();
                SyncHudInputFocus(canAcceptInput: false);
                CancelHudTouches();
                return;
            }

            SyncHudInputFocus(canAcceptInput: true);
            if (!Application.isFocused || Touch.activeFingers.Count == 0)
                _automaticToggleFinger = null;
            if (!CanToggleAutomatic)
                ReleaseAutomaticToggleHotControl();
            if (_touchEvents && Touch.activeFingers.Count == 0)
                CancelHudTouches();
        }

        private (Vector2 Point, bool Moved, BattleHudViewport Viewport)? ReadMouseHover(Rect viewport)
        {
            // IMGUI MouseMove is only delivered to editor windows. In a player
            // the pose and camera can also move under a stationary mouse.
            if (_blocksHud || Application.isMobilePlatform || !Application.isFocused || !CanAcceptBattleInput() ||
                _touchEvents && Touch.activeFingers.Count != 0 || Time.frameCount <= _suppressGuiPointerThroughFrame ||
                Mouse.current is not { } mouse || mouse.leftButton.isPressed || mouse.leftButton.wasReleasedThisFrame)
                return null;

            Vector2 screen = mouse.position.ReadValue();
            Vector2 point = new(screen.x, Screen.height - screen.y);
            var layout = new BattleHudViewport(viewport, SafeInsets(viewport));
            // The button owns this point. Report a viewport exit to an active
            // hover without taking focus from keyboard or gamepad navigation.
            if (CanToggleAutomatic && ToggleBounds(layout).Contains(point))
                return (viewport.max, false, layout);
            return (point, mouse.delta.ReadValue() != Vector2.zero, layout);
        }

        private void SyncMotionVectors()
        {
            // Unity advances motion history only when an enabled camera requests it.
            // The battle camera is disabled between explicit URP render requests.
            _displayMotion.Apply(_displayCamera, _view.View.RequiresMotionVectors);
        }

        private void LateUpdate()
        {
            IsSuppressingDebugExitInput();
            if (_manager?.CanPresent != true || _view == null)
            {
                _hud.HideSheet();
                HideDebugPresentation();
                return;
            }

            SyncMotionVectors();
            Rect viewport = CurrentViewport();
            _view.View.SetViewportContext(viewport);
            if (_manager.CanAcceptInput)
            {
                // Use the camera and the interpolated bodies about to be drawn.
                _frozenPointerSeconds = null;
                _hud.PreparePointers(_manager.Session, _data, _view, mouse: ReadMouseHover(viewport));
            }
            else
            {
                _frozenPointerSeconds ??= BattleGui.TimeSeconds;
                _hud.PreparePointers(_manager.Session, _data, _view, _frozenPointerSeconds);
            }

            RenderTexture prepared = _view.View.PrepareFrame(Mathf.CeilToInt(viewport.width), Mathf.CeilToInt(viewport.height));
            if (_manager.CanAcceptInput)
            {
                HideDebugPresentation();
                if (_hud.ToolkitActive)
                {
                    var layout = new BattleHudViewport(viewport, SafeInsets(viewport));
                    Texture gameOver = _manager.Results != null && _manager.Session.Result.GameOver ? GameOverArt() : null;
                    _hud.Present(prepared, layout, _touchLayout, CanToggleAutomatic ? ToggleBounds(layout) : default, _manager.Results, gameOver, _manager.ResultFrameOffset);
                }
            }
            else
            {
                _hud.HideSheet();
                ShowDebugPresentation(viewport, prepared);
            }
        }

        internal static (Vector2 AnchorMin, Vector2 AnchorMax) ViewportAnchors(Rect viewport, float screenWidth, float screenHeight)
        {
            if (screenWidth <= 0f || screenHeight <= 0f)
                return (Vector2.zero, Vector2.one);

            float minX = Mathf.Clamp01(viewport.xMin / screenWidth);
            float maxX = Mathf.Clamp01(viewport.xMax / screenWidth);
            float minY = Mathf.Clamp01((screenHeight - viewport.yMax) / screenHeight);
            float maxY = Mathf.Clamp01((screenHeight - viewport.yMin) / screenHeight);
            return (new Vector2(minX, minY), new Vector2(maxX, maxY));
        }

        private void EnsureDebugPresentation()
        {
            if (_debugPresentation != null)
                return;
            _debugPresentation = VisualOverlay.Create(transform, "Paused battle", DebugPresentationCanvasSortingOrder);
            _debugPresentation.Root.style.backgroundColor = Color.black;
            _debugPresentationImage = MenuPage.Add(_debugPresentation.Root, new Image { scaleMode = ScaleMode.StretchToFill }, default);
        }

        private void ShowDebugPresentation(Rect viewport, RenderTexture prepared)
        {
            EnsureDebugPresentation();

            Texture texture = _manager.ShowingGameOver ? GameOverArt() : prepared;
            Rect targetRect = _manager.ShowingGameOver && texture != null ? GameOverRect(viewport) : viewport;

            MenuScreen.Place(_debugPresentationImage, targetRect.x, targetRect.y, targetRect.width, targetRect.height);
            _debugPresentationImage.uv = _manager.ShowingGameOver ? GameOverUv : new Rect(0, 0, 1, 1);
            _debugPresentationImage.image = texture;
            _debugPresentation.Root.visible = true;
        }

        private void HideDebugPresentation()
        {
            if (_debugPresentation == null)
                return;
            _debugPresentationImage.image = null;
            _debugPresentation.Root.visible = false;
        }

        private void DestroyDebugPresentation()
        {
            if (_debugPresentation == null)
                return;
            HideDebugPresentation();
            _debugPresentation.Close();
            _debugPresentation = null;
            _debugPresentationImage = null;
        }

        private bool SyncGamepadBlock()
        {
            var battle = _manager?.Session;
            bool blocked = !CanAcceptBattleInput() || battle == null || _manager.Results != null ||
                battle.IsModalPresentation || battle.IsCoAttackPresentationBlockingInput;
            if (blocked == _blocksHud)
                return false;
            _blocksHud = blocked;
            if (blocked)
            {
                CancelHudTouches();
                _gamepad?.Suspend();
            }
            _hud.ResetGamepadNavigation(_gamepad);
            return true;
        }

        private void OnApplicationPause(bool paused)
        {
            _applicationPaused = paused;
            if (paused)
            {
                _repeatKeyDown = false;
                CancelHudTouches();
            }
            _hud.SuspendVitalDisplay();
        }

        private void OnApplicationFocus(bool focused)
        {
            // Live run-in-background combat still publishes its HUD. Drop only
            // the event transition delta; do not freeze an otherwise running UI.
            _hud.SuspendVitalDisplay();
            if (!focused)
            {
                _repeatKeyDown = false;
                CancelHudTouches();
                ReleaseAutomaticToggleHotControl();
                SuspendGamepad();
            }
            bool canAcceptInput = CanAcceptBattleInput();
            _hud.SetInputFocus(focused && canAcceptInput);
            _hadHudInput = canAcceptInput;
        }

        internal System.Collections.Generic.Dictionary<string, int> CaptureMagicCategories() => _hud.Presenter.CaptureMagicCategories();

        internal BattleHudMenuMemory CaptureMenuMemory() => _hud.Presenter.CaptureMenuMemory();

        internal void Release()
        {
            _automaticToggleStyle = null;
            _automaticToggleSource = null;
            _automaticToggleFinger = null;
            _frozenPointerSeconds = null;
            _observedDebugExitGeneration = 0;
            _suppressInputThroughFrame = -1;
            _hadHudInput = false;
            ReleaseAutomaticToggleHotControl();
            DestroyDebugPresentation();
            if (_displayCamera != null)
            {
                _displayMotion.Apply(_displayCamera, false);
                _displayCamera.enabled = false;
            }
            if (_touchEvents)
            {
                _touchEvents = false;
                InputSystem.onDeviceChange -= OnDeviceChange;
                _touchPointers.Clear();
                Touch.onFingerDown -= OnFingerDown;
                Touch.onFingerMove -= OnFingerMove;
                Touch.onFingerUp -= OnFingerUp;
                EnhancedTouchSupport.Disable();
            }
            _hud.PointerTookControl -= SuspendGamepad;
            _hud.MouseScrolled -= OnMouseScrolled;
            _hud.KeyboardTookControl -= OnKeyboardControl;
            if (_manager != null)
                _hud.ManualCommandSelected -= _manager.CancelQueuedRepeat;
            _gamepad?.Dispose();
            _gamepad = null;
            _hud.Release();
            _gameOverArt = null;
            _view = null;
            _manager = null;
            enabled = false;
        }

        private void OnDisable()
        {
            _repeatKeyDown = false;
            _hud.SuspendVitalDisplay();
            _hud.HideSheet();
            HideDebugPresentation();
        }

        private void OnDestroy() => Release();

        internal static Rect GameOverRect(Rect viewport)
        {
            Vector2 size = new Vector2(256, 600) * (viewport.height * .8f / 600);
            return new Rect(viewport.center - size / 2, size);
        }

        // The preview owns the texture. A missing or unreadable image must not block the exit prompt.
        private Texture GameOverArt()
        {
            if (_gameOverArtChecked)
                return _gameOverArt;
            _gameOverArtChecked = true;
            try
            {
                if (_data?.Resources.Find(GameOverImagePath) != null)
                    _gameOverArt = _view.View.GetTexture(GameOverImagePath);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException or ArgumentException)
            {
                Debug.LogWarning($"Unable to display game over art: {error.Message}");
            }
            return _gameOverArt;
        }

        private void DrawGameOverArt(Rect rect, float opacity)
        {
            if (Event.current.type != EventType.Repaint)
                return;
            BattleGui.Fill(rect, new Color(0, 0, 0, .55f * opacity));
            Texture texture = GameOverArt();
            if (texture == null)
                return;
            Color previous = GUI.color;
            GUI.color = previous * new Color(1, 1, 1, opacity);
            GUI.DrawTextureWithTexCoords(GameOverRect(rect), texture, GameOverUv);
            GUI.color = previous;
        }

        private void DrawGameOver(Rect rect, Event input, bool confirm)
        {
            if (!_hud.ToolkitActive)
            {
                _view.View.DrawPrepared(rect);
                DrawGameOverArt(rect, 1);
                var style = new GUIStyle(BattleGui.Label) { alignment = TextAnchor.MiddleCenter, fontSize = 21 };
                GUI.Label(new Rect(rect.x, rect.yMax - 62, rect.width, 40), _data.Resources.Codepage == 950 ? "遊戲結束   ·   返回標題" : "游戏结束   ·   返回标题", style);
            }
            if (confirm)
            {
                _manager.ConfirmGameOver();
                input.Use();
            }
        }

        private bool CanToggleAutomatic => _manager?.Session is { Status: global::Pal3.Battle.BattleSessionStatus.Running } battle &&
            battle.HasAutomaticAlly && !battle.IsModalPresentation && !battle.IsCoAttackPresentationBlockingInput;

        private static Vector4 SafeInsets(Rect viewport)
        {
            Rect safe = GameViewport.Bounds;
            return new Vector4(Math.Max(0, safe.xMin - viewport.xMin),
                Math.Max(0, Screen.height - safe.yMax - viewport.yMin),
                Math.Max(0, viewport.xMax - safe.xMax),
                Math.Max(0, viewport.yMax - (Screen.height - safe.yMin)));
        }

        private static Rect AutomaticToggleRect()
        {
            Rect viewport = CurrentViewport();
            return ToggleBounds(new BattleHudViewport(viewport, SafeInsets(viewport)));
        }

        private static Rect ToggleBounds(BattleHudViewport layout)
        {
            return new Rect(layout.SafeRect.xMin + 8 * layout.Scale,
                layout.SafeRect.yMin + AutomaticToggleY * layout.Scale, 168 * layout.Scale, 40 * layout.Scale);
        }

        private void OnGUI()
        {
            FlushPendingAutomaticToggleHotControl();
            if (Event.current.rawType == EventType.KeyUp && Event.current.keyCode == KeyCode.R)
                _repeatKeyDown = false;

            var battle = _manager?.Session;
            if (battle == null || !_manager.CanPresent || _view == null)
            {
                ReleaseAutomaticToggleHotControl();
                SyncHudInputFocus(canAcceptInput: false);
                return;
            }

            if (!_manager.CanAcceptInput)
            {
                // Skip IMGUI painting while debug owns input: URP renders
                // Overlay IMGUI after ScreenSpaceOverlay UGUI, so any OnGUI
                // paint here would cover IngameDebugConsole. LateUpdate keeps
                // the paused battlefield visible on the paused overlay
                // below the console's sorting order instead.
                IsSuppressingDebugExitInput();
                ReleaseAutomaticToggleHotControl();
                SyncHudInputFocus(canAcceptInput: false);
                return;
            }

            bool allowUserInput = CanAcceptBattleInput();
            SyncHudInputFocus(canAcceptInput: allowUserInput);

            Event input = Event.current;

            if (!allowUserInput || !CanToggleAutomatic)
                ReleaseAutomaticToggleHotControl();

            if (!allowUserInput && input.type is not (EventType.Layout or EventType.Repaint))
                return;

            if (_manager.ShowingGameOver)
            {
                ReleaseAutomaticToggleHotControl();
                _hud.ReleaseOwnedGuiHotControls();
            }

            // The runtime overlay uses explicit Rects throughout. Layout carries no input
            // and paints nothing. Keep focus and hot-control cleanup above on every pass.
            if (input.type == EventType.Layout)
                return;

            int previousDepth = GUI.depth;
            GUI.depth = -1000;
            bool drewAutomaticToggle = false;
            try
            {
                Rect screen = new(0, 0, Screen.width, Screen.height);
                Rect rect = FitViewport(screen);
                Vector4 insets = SafeInsets(rect);
                _view.View.SetViewportContext(rect);
                if (!_hud.ToolkitActive)
                    BattleGui.Fill(screen, Color.black);
                // An existing HUD or native scrollbar drag still needs its mouse events
                // when an unrelated touch moves or lifts during the gesture.
                bool continuingMouseGesture = allowUserInput && OwnsAnyGuiHotControl && input.button == 0 &&
                    Mouse.current is { } mouse &&
                    (input.type == EventType.MouseDrag && mouse.leftButton.isPressed ||
                        input.type == EventType.MouseUp && !mouse.leftButton.isPressed);
                bool guiPointer = allowUserInput && !Application.isMobilePlatform && input.pointerType != PointerType.Touch &&
                    (Time.frameCount > _suppressGuiPointerThroughFrame || continuingMouseGesture);
                bool automaticPointer = guiPointer && !HasForeignGuiHotControl && input.button == 0 && !continuingMouseGesture &&
                    CanToggleAutomatic && AutomaticToggleRect().Contains(input.mousePosition);
                _hud.AcceptGuiPointer = guiPointer && !automaticPointer;
                if (allowUserInput && !_hud.AcceptGuiPointer && !automaticPointer && (input.isMouse || input.isScrollWheel))
                    input.Use();
                bool repaint = input.type == EventType.Repaint;
                // A touchscreen connected mid-battle can enlarge the layout once, between gestures.
                if (repaint && _checkTouchLayout && _touchEvents && Touch.activeFingers.Count == 0 && _hud.CanChangeInteractionProfile)
                {
                    _checkTouchLayout = false;
                    _touchLayout = InputManager.HasEnabledTouchscreen;
                }
                bool clicked = allowUserInput && !HasForeignGuiHotControl && _hud.AcceptGuiPointer &&
                    input.type == EventType.MouseDown && rect.Contains(input.mousePosition);
                bool key = allowUserInput && !HasForeignGuiHotControl && BattleHudView.CanReadBattleKey(input);
                // Normal command keys transfer control through KeyboardTookControl.
                // Game-over and result screens also accept arbitrary keys to advance.
                bool advanceKey = key && (_manager.ShowingGameOver || _manager.Results is { Completed: false } ||
                    battle.IsCoAttackPresentationBlockingInput || battle.IsModalPresentation && input.keyCode == KeyCode.Escape);
                if (advanceKey || clicked || automaticPointer && input.type == EventType.MouseDown)
                {
                    ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(advanceKey ? Keyboard.current : Mouse.current);
                }
                if (key && input.keyCode == KeyCode.R)
                {
                    // One key edge, even if the first event skips a presentation.
                    if (_repeatKeyDown)
                    {
                        input.Use();
                        key = false;
                    }
                    _repeatKeyDown = true;
                }
                // Ordinary cancellation belongs to the manual actor in a mixed party.
                bool cancel = key && input.keyCode == KeyCode.Escape ||
                    guiPointer && input.type == EventType.MouseDown && input.button == 1;
                if (allowUserInput && !HasForeignGuiHotControl && CanToggleAutomatic &&
                    (key && input.keyCode == KeyCode.F5 || cancel && battle.PendingInputActor == null && battle.AreActiveAlliesAutomatic))
                {
                    ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(key ? Keyboard.current : Mouse.current);
                    _manager.StopAutomaticBattle();
                    ReleaseAutomaticToggleHotControl();
                    input.Use();
                }
                if (_manager.ShowingGameOver)
                {
                    DrawGameOver(rect, input, clicked || key);
                    return;
                }
                if (_manager.Results is { Completed: false } results && (clicked || key))
                {
                    if (clicked && input.button == 1 && results.StatisticsVisible)
                    {
                        UiSound.Play(UiCue.Back);
                        results.CloseStatistics();
                    }
                    else
                        _manager.SkipResultStep();
                    input.Use();
                }
                else if (battle.IsModalPresentation && (clicked || key))
                {
                    if (clicked ? input.button == 0 : input.keyCode == KeyCode.Escape)
                        battle.SkipModalPresentation();
                    input.Use();
                }
                else if (battle.IsCoAttackPresentationBlockingInput && (clicked || key))
                {
                    battle.SkipCoAttackPresentation();
                    input.Use();
                }
                else if (cancel && !HasForeignGuiHotControl && _manager.HasQueuedRepeat)
                {
                    ServiceLocator.GetExisting<InputManager>()?.RecordActiveDevice(key ? Keyboard.current : Mouse.current);
                    _manager.CancelQueuedRepeat();
                    input.Use();
                }
                else if (key && input.keyCode == KeyCode.R)
                {
                    _hud.BindBattle(battle, _data, _view, null, null);
                    var handling = RouteRepeat();
                    if (handling == BattleManager.RepeatHandling.Queued)
                        _hud.TakeNavigationInput(battle);
                    if (handling != BattleManager.RepeatHandling.PassToHud)
                        input.Use();
                }
                else if (key && input.keyCode == KeyCode.F)
                {
                    _manager.CancelQueuedRepeat();
                }

                void DrawHud()
                {
                    bool wasEnabled = GUI.enabled;
                    GUI.enabled = wasEnabled && !battle.IsCoAttackPresentationBlockingInput;
                    try
                    {
                        _hud.Draw(battle, _data, _view, rect, null, null, insets,
                            interaction: new BattleHudInteractionProfile(_touchLayout));
                    }
                    finally
                    {
                        GUI.enabled = wasEnabled;
                    }
                }

                // Mobile touch goes through the Toolkit HUD prepared in LateUpdate.
                // Keep IMGUI keyboard input for attached keyboards.
                bool mobileHud = Application.isMobilePlatform && _hud.ToolkitActive;
                if (!repaint && (!mobileHud || input.isKey))
                    DrawHud();
                // LateUpdate already rendered the 3D pointers into this texture.
                _hud.CompleteGuiInput(input, rect);
                if (!_hud.ToolkitActive)
                    _view.View.DrawPrepared(rect);
                if (battle.IsPreparingPresentation)
                {
                    if (!_hud.ToolkitActive)
                        GUI.Label(rect, "正在准备战斗影片…", BattleGui.Label);
                    return;
                }

                bool wheelVisible = BattleHudView.ElementWheelVisible(battle, _hud.Presenter);
                if (!_hud.ToolkitActive)
                    _view.DrawBattleOverlay(battle, rect, insets, wheelVisible, wheelVisible ? _hud.NavigationFocusedControl : null);
                else if (battle.HasSpiritWheel && !battle.IsModalPresentation && battle.Status == global::Pal3.Battle.BattleSessionStatus.Running)
                    _view.DrawSpiritOrbs(battle, new BattleHudViewport(rect, insets), _hud);
                _view.DrawBattleNumbers(battle, rect, insets);
                if (repaint && !mobileHud)
                    DrawHud();
                if (!mobileHud && CanToggleAutomatic && (!input.isMouse || input.button == 0))
                {
                    Rect toggle = AutomaticToggleRect();
                    GUIStyle source = GUI.skin.button;
                    Font font = BattleGui.GameFont;
                    int size = Math.Max(1, Mathf.RoundToInt(16 * toggle.height / 40));
                    if (_automaticToggleSource != source || _automaticToggleStyle == null ||
                        _automaticToggleStyle.font != font || _automaticToggleStyle.fontSize != size)
                    {
                        _automaticToggleSource = source;
                        _automaticToggleStyle = new GUIStyle(source) { font = font, fontSize = size };
                    }
                    bool wasEnabled = GUI.enabled;
                    try
                    {
                        drewAutomaticToggle = allowUserInput && GUI.enabled;
                        int previousHotControl = GUIUtility.hotControl;
                        bool pressed = _hud.ToolkitActive ? GUI.Button(toggle, GUIContent.none, GUIStyle.none) :
                            GUI.Button(toggle, _hud.AutomaticToggleLabel, _automaticToggleStyle);
                        if (allowUserInput)
                        {
                            if (previousHotControl == 0 && GUIUtility.hotControl != 0)
                            {
                                _automaticToggleHotControl = GUIUtility.hotControl;
                                _pendingAutomaticToggleReleaseControl = 0;
                            }
                            else if (_automaticToggleHotControl != 0 && GUIUtility.hotControl != _automaticToggleHotControl)
                            {
                                _automaticToggleHotControl = 0;
                            }
                            if (pressed)
                            {
                                _manager.StopAutomaticBattle();
                                ReleaseAutomaticToggleHotControl();
                            }
                        }
                    }
                    finally
                    {
                        GUI.enabled = wasEnabled;
                    }
                }
                if (!_hud.ToolkitActive)
                {
                    _view.DrawBattleMessages(battle, rect, insets);
                    _view.DrawSwordSparks(rect, insets, _hud.SwordBar);
                }
                if (battle.CoAttackScreenOpacity > 0)
                {
                    uint color = battle.CoAttackScreenColor;
                    BattleGui.Fill(rect, new Color((color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f,
                        (color & 255) / 255f, battle.CoAttackScreenOpacity));
                }
                if (!_hud.ToolkitActive && _manager.Results is { ScreenOpacity: > 0 } fade && battle.Result.GameOver)
                    DrawGameOverArt(rect, fade.ScreenOpacity);
                else if (_manager.Results != null && !_hud.ToolkitActive)
                    _view.DrawResultOverlay(_manager.Results, rect, insets);
            }
            finally
            {
                if (!drewAutomaticToggle)
                    ReleaseAutomaticToggleHotControl();
                GUI.depth = previousDepth;
            }
        }

        internal static Rect FitViewport(Rect screen)
        {
            var size = new Vector2(screen.width, Mathf.Min(screen.height, screen.width));
            return new Rect(screen.center - size / 2, size);
        }
    }
}
