// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle
{
    using System;
    using BattleEditor;
    using global::Pal3.Battle.Presentation;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.EnhancedTouch;
    using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

    internal sealed class BattleGameOverlay : MonoBehaviour
    {
        private readonly BattleHudView _hud = new(simulateTouchWithMouse: false);
        private BattleManager _manager;
        private BattleData _data;
        private BattlePreview _view;
        private UnityEngine.Camera _displayCamera;
        private BattleEditorGamepadInput _gamepad;
        private bool _touchEvents;
        private bool _touchInput;
        private bool _touchSeen;
        private bool _hadHudInput;
        private bool _blocksHud;
        private int _suppressGuiPointerThroughFrame = -1;

        internal void Bind(BattleManager manager, BattleData data, BattlePreview view)
        {
            _manager = manager;
            _data = data;
            _view = view;
            _view.View.ExpandReferenceFraming = true;
            // The battle is drawn from an offscreen render. Keep a display camera active for the Game view.
            _displayCamera = gameObject.AddComponent<UnityEngine.Camera>();
            _displayCamera.clearFlags = CameraClearFlags.SolidColor;
            _displayCamera.backgroundColor = Color.black;
            _displayCamera.cullingMask = 0;
            _touchInput = Application.isMobilePlatform || Touchscreen.current != null;
            _hud.AcceptGuiPointer = !Application.isMobilePlatform;
            EnhancedTouchSupport.Enable();
            _touchEvents = true;
            Touch.onFingerDown += OnFingerDown;
            Touch.onFingerMove += OnFingerMove;
            Touch.onFingerUp += OnFingerUp;
            _hud.PointerTookControl += SuspendGamepad;
            _hud.KeyboardTookControl += SuspendGamepad;
            _gamepad = new BattleEditorGamepadInput(() => isActiveAndEnabled && Application.isFocused && _manager.CanAcceptInput, OnGamepad);
        }

        private void OnGamepad(BattleEditorGamepadIntent input)
        {
            if (SyncGamepadBlock() && input.IsRepeat)
                return;
            if (_manager?.Session == null)
                return;
            if (_manager.ShowingGameOver)
            {
                if (input.Kind is BattleEditorGamepadIntentKind.Confirm or BattleEditorGamepadIntentKind.Cancel)
                    _manager.ConfirmGameOver();
                return;
            }
            if (_manager.Results is { } results)
            {
                if (input.Kind == BattleEditorGamepadIntentKind.Cancel && results.StatisticsVisible)
                    results.CloseStatistics();
                else if (input.Kind is BattleEditorGamepadIntentKind.Confirm or BattleEditorGamepadIntentKind.Cancel)
                    _manager.SkipResultStep();
                return;
            }
            if (_manager.Session.IsModalPresentation)
            {
                if (input.Kind == BattleEditorGamepadIntentKind.Cancel)
                    _manager.Session.SkipModalPresentation();
                return;
            }
            if (_manager.Session.IsCoAttackPresentationBlockingInput)
            {
                if (input.Kind is BattleEditorGamepadIntentKind.Confirm or BattleEditorGamepadIntentKind.Cancel)
                    _manager.Session.SkipCoAttackPresentation();
                return;
            }
            if (_manager.Session.Status != global::Pal3.Battle.BattleSessionStatus.Running)
                return;
            _hud.BindBattle(_manager.Session, _data, _view, null, null);
            _hud.DispatchGamepadNavigation(_manager.Session, input, _gamepad);
        }

        private void OnFingerDown(Finger finger) => SendTouch(finger, BattleHudIntentKind.PointerDown);

        private void OnFingerMove(Finger finger) => SendTouch(finger, BattleHudIntentKind.PointerMove);

        private void OnFingerUp(Finger finger) => SendTouch(finger,
            finger.lastTouch.phase == UnityEngine.InputSystem.TouchPhase.Canceled ? BattleHudIntentKind.PointerCancel : BattleHudIntentKind.PointerUp);

        private void SendTouch(Finger finger, BattleHudIntentKind phase)
        {
            if (_manager?.CanAcceptInput != true || !isActiveAndEnabled || !Application.isFocused)
                return;
            if (phase == BattleHudIntentKind.PointerDown)
                _hud.CancelGuiPointerForTouch();
            _suppressGuiPointerThroughFrame = Time.frameCount + 1;
            if (!_hud.CanReceiveTouch)
            {
                if (phase is not (BattleHudIntentKind.PointerUp or BattleHudIntentKind.PointerCancel))
                    return;
                phase = BattleHudIntentKind.PointerCancel;
            }

            if (phase == BattleHudIntentKind.PointerDown)
                _touchSeen = true;

            Vector2 screen = finger.lastTouch.screenPosition;
            Vector2 point = new(screen.x, Screen.height - screen.y);
            if (_manager.Results != null || _manager.Session.IsModalPresentation ||
                _manager.Session.IsCoAttackPresentationBlockingInput)
            {
                if (phase != BattleHudIntentKind.PointerDown || !_hud.LastViewport.Contains(point))
                    return;
                if (_manager.ShowingGameOver)
                    _manager.ConfirmGameOver();
                else if (_manager.Results != null)
                    _manager.SkipResultStep();
                else if (_manager.Session.IsModalPresentation)
                    _manager.Session.SkipModalPresentation();
                else
                    _manager.Session.SkipCoAttackPresentation();
                return;
            }
            _hud.SendPointer(phase, finger.index + 1, point, isTouch: true);
        }

        private void SuspendGamepad()
        {
            _gamepad?.Suspend();
            _hud.ResetGamepadNavigation(_gamepad);
        }

        private void Update()
        {
            SyncGamepadBlock();
            if (_touchEvents)
            {
                if (Touch.activeFingers.Count != 0)
                    return;
                _hud.CancelUnreleasedTouch();
            }

            // IMGUI MouseMove is only delivered to editor windows.
            if (_blocksHud || Application.isMobilePlatform || !Application.isFocused ||
                Time.frameCount <= _suppressGuiPointerThroughFrame || Mouse.current is not { } mouse ||
                mouse.leftButton.isPressed || mouse.leftButton.wasReleasedThisFrame || mouse.delta.ReadValue() == Vector2.zero)
                return;

            Vector2 screen = mouse.position.ReadValue();
            _hud.SendMouseHover(new Vector2(screen.x, Screen.height - screen.y));
        }

        private void LateUpdate()
        {
            if (_manager?.CanAcceptInput != true || _view == null)
                return;
            Rect viewport = FitViewport(new Rect(0, 0, Screen.width, Screen.height));
            _view.View.SetViewportContext(viewport);
            _hud.PreparePointers(_manager.Session, _data, _view);
            _view.View.PrepareFrame(Mathf.CeilToInt(viewport.width), Mathf.CeilToInt(viewport.height));
        }

        private bool SyncGamepadBlock()
        {
            var battle = _manager?.Session;
            bool blocked = _manager?.CanAcceptInput != true || _manager.Results != null ||
                battle.IsModalPresentation || battle.IsCoAttackPresentationBlockingInput;
            if (blocked == _blocksHud)
                return false;
            _blocksHud = blocked;
            _hud.ResetGamepadNavigation(_gamepad);
            return true;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                SuspendGamepad();
            _hud.SetInputFocus(focused && _manager?.CanAcceptInput == true);
        }

        internal void Release()
        {
            if (_displayCamera != null)
                _displayCamera.enabled = false;
            if (_touchEvents)
            {
                _touchEvents = false;
                Touch.onFingerDown -= OnFingerDown;
                Touch.onFingerMove -= OnFingerMove;
                Touch.onFingerUp -= OnFingerUp;
                EnhancedTouchSupport.Disable();
            }
            _hud.PointerTookControl -= SuspendGamepad;
            _hud.KeyboardTookControl -= SuspendGamepad;
            _gamepad?.Dispose();
            _gamepad = null;
            _hud.Release();
            _view = null;
            _manager = null;
            enabled = false;
        }

        private void OnDestroy() => Release();

        private void DrawGameOver(Rect rect, Event input, bool confirm)
        {
            const string gameOverImage = "basedata.cpk\\ui\\GameOver\\di.tga";
            if (_data.Resources.Find(gameOverImage) != null)
            {
                float width = rect.height * 256 / 600;
                GUI.DrawTexture(new Rect(rect.center.x - width / 2, rect.y, width, rect.height), _view.View.GetTexture(gameOverImage));
            }
            var style = new GUIStyle(BattleGui.Label) { alignment = TextAnchor.MiddleCenter, fontSize = 21 };
            GUI.Label(new Rect(rect.x, rect.yMax - 62, rect.width, 40), "游戏结束   ·   返回标题", style);
            if (confirm)
            {
                _manager.ConfirmGameOver();
                input.Use();
            }
        }

        private void OnGUI()
        {
            var battle = _manager?.Session;
            if (battle == null || !_manager.CanAcceptInput)
            {
                if (_hadHudInput)
                    _hud.SetInputFocus(false);
                _hadHudInput = false;
                return;
            }
            if (!_hadHudInput)
                _hud.SetInputFocus(Application.isFocused);
            _hadHudInput = true;

            int previousDepth = GUI.depth;
            GUI.depth = -1000;
            try
            {
                Rect screen = new(0, 0, Screen.width, Screen.height);
                Rect rect = FitViewport(screen);
                Rect safe = Screen.safeArea;
                Vector4 insets = new(Math.Max(0, safe.xMin - rect.xMin),
                    Math.Max(0, Screen.height - safe.yMax - rect.yMin),
                    Math.Max(0, rect.xMax - safe.xMax),
                    Math.Max(0, rect.yMax - (Screen.height - safe.yMin)));
                _view.View.SetViewportContext(rect);
                BattleGui.Fill(screen, Color.black);
                Event input = Event.current;
                // An existing HUD or native scrollbar drag still needs its mouse events
                // when an unrelated touch moves or lifts during the gesture.
                bool continuingMouseGesture = GUIUtility.hotControl != 0 && input.button == 0 &&
                    Mouse.current is { } mouse &&
                    (input.type == EventType.MouseDrag && mouse.leftButton.isPressed ||
                        input.type == EventType.MouseUp && !mouse.leftButton.isPressed);
                _hud.AcceptGuiPointer = !Application.isMobilePlatform && input.pointerType != PointerType.Touch &&
                    (Time.frameCount > _suppressGuiPointerThroughFrame || continuingMouseGesture);
                if (!_hud.AcceptGuiPointer && (input.isMouse || input.isScrollWheel))
                    input.Use();
                bool repaint = input.type == EventType.Repaint;
                if (repaint && !_touchInput && _touchSeen && _touchEvents && Touchscreen.current != null &&
                    Touch.activeFingers.Count == 0 && _hud.CanChangeInteractionProfile)
                    _touchInput = true;
                bool clicked = _hud.AcceptGuiPointer && input.type == EventType.MouseDown && rect.Contains(input.mousePosition);
                bool key = BattleHudView.CanReadBattleKey(input);
                if (_manager.ShowingGameOver)
                {
                    DrawGameOver(rect, input, clicked || key);
                    return;
                }
                if (_manager.Results is { Completed: false } results && (clicked || key))
                {
                    if (clicked && input.button == 1 && results.StatisticsVisible)
                        results.CloseStatistics();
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

                void DrawHud()
                {
                    bool wasEnabled = GUI.enabled;
                    GUI.enabled = wasEnabled && !battle.IsCoAttackPresentationBlockingInput;
                    try
                    {
                        _hud.Draw(battle, _data, _view, rect, null, null, insets,
                            interaction: new BattleHudInteractionProfile(_touchInput));
                    }
                    finally
                    {
                        GUI.enabled = wasEnabled;
                    }
                }

                if (!repaint)
                    DrawHud();
                _hud.PreparePointers(battle, _data, _view);
                _hud.CompleteGuiInput(input, rect);
                _view.View.DrawPrepared(rect);
                if (battle.IsPreparingPresentation)
                {
                    GUI.Label(rect, "正在准备战斗影片…", BattleGui.Label);
                    return;
                }

                _view.DrawBattleOverlay(battle, rect, insets, BattleHudView.ElementWheelVisible(battle, _hud.Presenter),
                    _hud.NavigationFocusedControl);
                _view.DrawBattleNumbers(battle, rect, insets);
                if (repaint)
                    DrawHud();
                _view.DrawBattleMessages(battle, rect, insets);
                _view.DrawSwordSparks(rect, insets);
                if (battle.CoAttackScreenOpacity > 0)
                {
                    uint color = battle.CoAttackScreenColor;
                    BattleGui.Fill(rect, new Color((color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f,
                        (color & 255) / 255f, battle.CoAttackScreenOpacity));
                }
                if (_manager.Results != null)
                    _view.DrawResultOverlay(_manager.Results, rect, insets);
            }
            finally
            {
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
