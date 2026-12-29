// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Linq;
    using Battle.Presentation;
    using Game.Input;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        private BattleHudInteractionProfile _interaction;
        private Rect _touchPanel;
        private float _touchScrollLimit;
        private int? _touchCandidatePointer;
        private bool _scrollingList;
        private double? _rowPressTime;
        private double _panTime;
        private float _panSpeed;
        private (double Start, float From, float To)? _glide;
        private bool _browsingRows;
        private Vector2 _touchStart, _touchPrevious;
        private BattleHudPage _touchPressedPage;
        private string _pressedAbilityRow;
        private bool _pressedRowEnabled;
        private string _abilityPreview;

        private float _touchPanelScale = 1;

        // Pointer positions arrive in screen pixels, even on high-resolution touch displays.
        private float DragThreshold(bool isTouch) => isTouch && ToolkitActive ? Mathf.Max(8, 6 * _viewport.Scale) : 8;

        private bool IsDrag(Vector2 start, Vector2 point, bool isTouch)
        {
            float threshold = DragThreshold(isTouch);
            return (point - start).sqrMagnitude > threshold * threshold;
        }

        private void RegisterTouchList(Rect list, float contentHeight)
        {
            _touchPanel = new Rect(_viewport.ToViewport(_pageOffset + list.position * _pageScale), list.size * (_viewport.Scale * _pageScale));
            _touchPanelScale = _viewport.Scale * _pageScale;
            _touchScrollLimit = Math.Max(0, contentHeight - list.height);
        }

        private bool TouchGesture(BattleHudIntentKind phase, int pointerId, Vector2 point)
        {
            // A scrollbar may have accepted the unclaimed press after this
            // dispatcher. Keep its drag and release with the native owner.
            if (ForeignGuiPointer && !_presenter.CapturedPointerId.HasValue)
            {
                ResetTouchGesture();
                return false;
            }
            if (_touchCandidatePointer.HasValue && _touchCandidatePointer != pointerId)
                return true;
            // A second tap can reach the battlefield before the old list is repainted.
            if (phase == BattleHudIntentKind.PointerDown && AbilityMenuOpen && !_presenter.CapturedPointerId.HasValue &&
                !_touchCandidatePointer.HasValue && _touchPanel.Contains(point))
            {
                // Pressing a moving list stops it without activating the row under the finger.
                _scrollingList = _glide is { } glide && Mathf.Abs(glide.To - _listScroll.y) > 1f;
                _glide = null;
                _panTime = BattleGui.TimeSeconds;
                _panSpeed = 0;
                _touchCandidatePointer = pointerId;
                _touchStart = _touchPrevious = point;
                _touchPressedPage = _presenter.Page;
                if (_scrollingList)
                    return true;
                // Keep a press separate from navigation focus. A later pan
                // must not make its starting item the next submit target.
                string row = HitControl(_viewport.ToCanvas(point), true, inspectAbilityRows: true);
                if (row?.StartsWith("ability:", StringComparison.Ordinal) == true)
                {
                    _pressedAbilityRow = row;
                    _pressedRowEnabled = _presenter.Abilities().Any(item => item.ControlId == row && item.Denied == null);
                    _rowPressTime = BattleGui.TimeSeconds;
                    _abilityPreview = row;
                    return _pressedRowEnabled;
                }
            }
            if (_touchCandidatePointer != pointerId)
                return false;
            if (_touchPressedPage != _presenter.Page)
            {
                ResetTouchGesture();
                return false;
            }
            // Check Up as well. The OS may coalesce the last movement.
            if (_pressedAbilityRow != null && IsDrag(_touchStart, point, true))
            {
                _pressedAbilityRow = null;
                _abilityPreview = null;
            }
            if (phase is BattleHudIntentKind.PointerMove or BattleHudIntentKind.PointerUp)
            {
                float dy = point.y - _touchStart.y;
                if (!_scrollingList && !_browsingRows && Math.Abs(dy) > DragThreshold(true))
                {
                    if (_rowPressTime is double start && TouchListGesture.ShouldPreview(
                        BattleGui.TimeSeconds - start, dy < 0, _listScroll.y <= 0, _listScroll.y >= _touchScrollLimit))
                        _browsingRows = true;
                    else if (_touchScrollLimit > 0)
                    {
                        _scrollingList = true;
                        _scrollFocus = _presenter.FocusedId;
                    }
                }
                if (_browsingRows)
                {
                    // A finger browses without submitting. Keep the last row on lift, including
                    // a coalesced final move. A cancelled gesture still discards the preview.
                    string row = AbilityAt(point);
                    if (_abilityPreview != row)
                    {
                        _abilityPreview = row;
                        _repaint?.Invoke();
                    }
                    if (phase == BattleHudIntentKind.PointerUp)
                        ResetTouchGesture(keepPressedPreview: true);
                    return true;
                }
            }
            if (phase == BattleHudIntentKind.PointerMove)
            {
                if (_scrollingList)
                {
                    ScrollTouchList(point, snap: false);
                    _touchPrevious = point;
                }
                return _scrollingList || _pressedRowEnabled;
            }
            if (phase is not (BattleHudIntentKind.PointerUp or BattleHudIntentKind.PointerCancel))
                return false;

            bool consumed = _scrollingList || _pressedRowEnabled || _browsingRows;
            string pressed = _pressedAbilityRow;
            bool enabled = _pressedRowEnabled;
            _abilityPreview = null;
            if (_scrollingList && phase == BattleHudIntentKind.PointerUp)
                ScrollTouchList(point, snap: true);
            ResetTouchGesture();
            if (phase != BattleHudIntentKind.PointerUp || pressed == null ||
                pressed != HitControl(_viewport.ToCanvas(point), true, inspectAbilityRows: true))
                return consumed;

            if (enabled)
                Dispatch(new BattleHudIntent(BattleHudIntentKind.Confirm, pressed));
            else if (IsDeniedAbility(pressed))
            {
                // Inspect a denied row without running the mouse hover action,
                // which can change the magic formation.
                _abilityPreview = pressed;
                PlayMenuSound("wa004");
                _repaint?.Invoke();
            }
            return true;
        }

        private string AbilityAt(Vector2 point)
        {
            if (!_touchPanel.Contains(point))
                return null;
            Vector2 canvas = _viewport.ToCanvas(point);
            foreach (var control in _hitControls)
                if (control.Rect.Contains(canvas) && control.Id.StartsWith("ability:", StringComparison.Ordinal))
                    return control.Id;
            return null;
        }

        private void ScrollTouchList(Vector2 point, bool snap)
        {
            float offset = _listScroll.y - (point.y - _touchPrevious.y) / Math.Max(.001f, _touchPanelScale);
            float previous = _listScroll.y;
            _listScroll.y = Mathf.Clamp(offset, 0, _touchScrollLimit);
            double now = BattleGui.TimeSeconds;
            float elapsed = (float)(now - _panTime);
            if (elapsed > .08f)
                _panSpeed = 0;
            else if (elapsed > 0 && !snap)
                _panSpeed = Mathf.Lerp(_panSpeed, (_listScroll.y - previous) / elapsed, 1 - Mathf.Exp(-30 * elapsed));
            _panTime = now;
            if (snap)
            {
                float travel = ToolkitActive ? Mathf.Clamp(_panSpeed * .09f, -2 * _rowHeight, 2 * _rowHeight) : 0;
                float target = Mathf.Clamp(Mathf.Round((_listScroll.y + travel) / _rowHeight) * _rowHeight, 0, _touchScrollLimit);
                if (ToolkitActive && Mathf.Abs(target - _listScroll.y) > .5f)
                    _glide = (now, _listScroll.y, target);
                else
                    _listScroll.y = target;
            }
            _repaint?.Invoke();
        }

        private void AdvanceTouchScroll()
        {
            if (_glide is not { } glide)
                return;
            float remaining = Mathf.Clamp01(1 - (float)(BattleGui.TimeSeconds - glide.Start) / .18f);
            if (_touchPointer && !_navigationInput)
                _listScroll.y = Mathf.Lerp(glide.To, glide.From, remaining * remaining * remaining);
            if (remaining <= 0 || !_touchPointer || _navigationInput)
                _glide = null;
        }

        private void ResetTouchGesture(bool keepPressedPreview = false)
        {
            // Navigation takeover and a completed browse keep the inspected row.
            if (!keepPressedPreview && (_browsingRows || _pressedAbilityRow != null))
                _abilityPreview = null;
            _touchCandidatePointer = null;
            _scrollingList = false;
            _browsingRows = false;
            _rowPressTime = null;
            _pressedAbilityRow = null;
            _pressedRowEnabled = false;
        }
    }
}
