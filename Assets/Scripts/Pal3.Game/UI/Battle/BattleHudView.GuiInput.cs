// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private int _guiPointerControl;
        private int _guiCapturedControl;
        private int _nativeScrollbarControl;
        private int _pendingGuiReleaseControl;
        private int _pendingNativeScrollbarReleaseControl;
        private bool _nativeScrollbarDrawnInPass;

        internal bool AcceptGuiPointer { get; set; } = true;

        private bool OwnsGuiPointer => _guiCapturedControl != 0 && GUIUtility.hotControl == _guiCapturedControl;

        private bool OwnsNativeScrollbar => _nativeScrollbarControl != 0 && GUIUtility.hotControl == _nativeScrollbarControl;

        internal bool OwnsAnyGuiHotControl => OwnsGuiPointer || OwnsNativeScrollbar;

        private bool ForeignGuiPointer => GUIUtility.hotControl != 0 && !OwnsGuiPointer;

        internal bool CanReceiveTouch => !ForeignGuiPointer;

        private bool HasMouseGesture => OwnsGuiPointer || OwnsNativeScrollbar || _presenter.CapturedPointerId == 0 ||
            _touchCandidatePointer == 0 || _touchWorldPointer == 0 || _outsidePointer == 0;

        internal bool CanChangeInteractionProfile => GUIUtility.hotControl == 0 && !HasMouseGesture;

        internal void CancelGuiPointerForTouch()
        {
            if (HasMouseGesture)
                CancelInput();
        }

        internal void CancelUnreleasedTouch()
        {
            if (_presenter.CapturedPointerId > 0 || _touchCandidatePointer > 0 ||
                _touchWorldPointer > 0 || _outsidePointer > 0)
                CancelInput();

            // The overlay discarded its touch IDs. No later Up can retire
            // them here. Pointer zero belongs to the independent GUI mouse.
            if (_retiredPointers.Count > 0)
                _retiredPointers.RemoveWhere(static id => id > 0);
        }

        private void PrepareGuiInput()
        {
            FlushPendingHotControl(ref _pendingGuiReleaseControl);
            FlushPendingHotControl(ref _pendingNativeScrollbarReleaseControl);
            // Request this at the same place on every GUI pass, independently
            // of the command page or the controls drawn by that page.
            _guiPointerControl = GUIUtility.GetControlID(0x42617448, FocusType.Passive);
            if (_guiCapturedControl != 0 && !OwnsGuiPointer)
                CancelInput();
            if (_nativeScrollbarControl != 0 && !OwnsNativeScrollbar)
                _nativeScrollbarControl = 0;
            // A native scrollbar can claim the mouse after the HUD processed
            // the press. Its drag and release bypass the HUD input handler.
            if (ForeignGuiPointer && _touchCandidatePointer == 0 && !_presenter.CapturedPointerId.HasValue)
                ResetTouchGesture();
        }

        private void CaptureGuiPointer()
        {
            if (_guiPointerControl != 0 && GUIUtility.hotControl == 0)
            {
                _guiCapturedControl = _guiPointerControl;
                _pendingGuiReleaseControl = 0;
                GUIUtility.hotControl = _guiCapturedControl;
            }
        }

        private void ReleaseGuiPointer()
        {
            ReleaseOwnedHotControl(ref _guiCapturedControl, ref _pendingGuiReleaseControl);
        }

        private void ReleaseNativeScrollbarControl()
        {
            ReleaseOwnedHotControl(ref _nativeScrollbarControl, ref _pendingNativeScrollbarReleaseControl);
        }

        internal void ReleaseOwnedGuiHotControls()
        {
            ReleaseGuiPointer();
            ReleaseNativeScrollbarControl();
        }

        private void DrawNativeScrollbar(Rect rect, float maximumScroll)
        {
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && _inputEnabled;
            try
            {
                _nativeScrollbarDrawnInPass = GUI.enabled;
                int previousHotControl = GUIUtility.hotControl;
                _listScroll.y = GUI.VerticalSlider(rect, _listScroll.y, 0, maximumScroll, _scrollbarTrack, _scrollbarThumb);
                if (previousHotControl == 0 && GUIUtility.hotControl != 0)
                {
                    _nativeScrollbarControl = GUIUtility.hotControl;
                    _pendingNativeScrollbarReleaseControl = 0;
                }
                else if (_nativeScrollbarControl != 0 && GUIUtility.hotControl != _nativeScrollbarControl)
                {
                    _nativeScrollbarControl = 0;
                }
            }
            finally
            {
                GUI.enabled = wasEnabled;
            }
        }

        private static void ReleaseOwnedHotControl(ref int ownedControl, ref int pendingReleaseControl)
        {
            if (pendingReleaseControl != 0 && GUIUtility.hotControl == pendingReleaseControl)
            {
                GUIUtility.hotControl = 0;
                pendingReleaseControl = 0;
            }

            if (ownedControl == 0)
                return;

            if (GUIUtility.hotControl == ownedControl)
            {
                GUIUtility.hotControl = 0;
                pendingReleaseControl = 0;
            }
            else
            {
                pendingReleaseControl = ownedControl;
            }

            ownedControl = 0;
        }

        private static void FlushPendingHotControl(ref int pendingReleaseControl)
        {
            if (pendingReleaseControl == 0)
                return;

            if (GUIUtility.hotControl == pendingReleaseControl)
                GUIUtility.hotControl = 0;

            pendingReleaseControl = 0;
        }

        internal static bool CanReadBattleKey(Event input)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying && UnityEditor.EditorGUIUtility.editingTextField)
                return false;
#endif
            return GUIUtility.keyboardControl == 0 && IsBattleKey(input);
        }

        internal static void TakeGuiKeyboardFocus()
        {
            GUIUtility.keyboardControl = 0;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.EditorGUIUtility.editingTextField = false;
#endif
        }

        private void HandleGuiInput(Event input, Rect content)
        {
            if (_inputEnabled && !ForeignGuiPointer && CanReadBattleKey(input) && KeyboardIntent(input.keyCode) is { } keyIntent)
            {
                keyIntent = _presenter.CaptureCategoryOrigin(keyIntent);
                TakeNavigationInput();
                Dispatch(keyIntent);
                input.Use();
            }
            if (AcceptGuiPointer && !ForeignGuiPointer && input.button == 0 && input.type is EventType.MouseDown or EventType.MouseMove or EventType.MouseDrag or EventType.MouseUp)
            {
                EventType type = input.type;
                bool captured = OwnsGuiPointer;
                try
                {
                    BattleHudIntentKind phase = type == EventType.MouseDown ? BattleHudIntentKind.PointerDown :
                        type == EventType.MouseUp ? BattleHudIntentKind.PointerUp : BattleHudIntentKind.PointerMove;
                    bool simulateTouch = _simulateTouchWithMouse && _interaction.Touch;
                    bool handled = type == EventType.MouseMove && !captured
                        ? SendMouseHover(input.mousePosition, simulateTouch)
                        : SendPointer(phase, 0, input.mousePosition, simulateTouch);
                    if (handled)
                    {
                        if (type == EventType.MouseDown)
                        {
                            if (content.Contains(input.mousePosition))
                                TakeGuiKeyboardFocus();
                            CaptureGuiPointer();
                        }
                        input.Use();
                    }
                    else if (captured && type != EventType.MouseMove)
                        input.Use();
                }
                finally
                {
                    if (type == EventType.MouseUp)
                        ReleaseGuiPointer();
                }
            }
            if (AcceptGuiPointer && _inputEnabled && !ForeignGuiPointer && _presenter.Controller != null &&
                (_presenter.Page != BattleHudPage.Commands || FanExpanded) &&
                input.type == EventType.MouseDown && input.button == 1 && _viewport.SafeRect.Contains(input.mousePosition) &&
                Dispatch(new BattleHudIntent(BattleHudIntentKind.Back)))
            {
                TakePointerInput(input.mousePosition, isTouch: false);
                // A right click closes the fan even when pointer takeover copied the last painted selection.
                _fanSelection = null;
                TakeGuiKeyboardFocus();
                input.Use();
            }
        }

        internal void CompleteGuiInput(Event input, Rect content)
        {
            if (!AcceptGuiPointer && !OwnsGuiPointer || ForeignGuiPointer || !OwnsGuiPointer && !content.Contains(input.mousePosition))
                return;
            switch (input.type)
            {
                case EventType.MouseDown when input.button == 0:
                    TakeGuiKeyboardFocus();
                    CaptureGuiPointer();
                    input.Use();
                    break;
                case EventType.MouseUp when input.button == 0:
                    ReleaseGuiPointer();
                    input.Use();
                    break;
                case EventType.MouseDrag when input.button == 0:
                case EventType.ScrollWheel:
                    input.Use();
                    break;
            }
        }
    }
}
