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
        private const float TouchDragThreshold = 8f;
        private int? _touchCandidatePointer;
        private bool _scrollingList;
        private double? _rowPressTime;
        private bool _browsingRows;
        private Vector2 _touchStart, _touchPrevious;
        private BattleHudPage _touchPressedPage;
        private string _pressedAbilityRow;
        private bool _pressedRowEnabled;
        private string _abilityPreview;

        private float _touchPanelScale = 1;

        private static bool IsTouchDrag(Vector2 start, Vector2 point) =>
            (point - start).sqrMagnitude > TouchDragThreshold * TouchDragThreshold;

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
                _touchCandidatePointer = pointerId;
                _touchStart = _touchPrevious = point;
                _touchPressedPage = _presenter.Page;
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
            if (_pressedAbilityRow != null && IsTouchDrag(_touchStart, point))
            {
                _pressedAbilityRow = null;
                _abilityPreview = null;
            }
            if (phase == BattleHudIntentKind.PointerMove)
            {
                float dy = point.y - _touchStart.y;
                if (!_scrollingList && !_browsingRows && Math.Abs(dy) > TouchDragThreshold)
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
                    string row = AbilityAt(point);
                    if (_abilityPreview != row)
                    {
                        _abilityPreview = row;
                        _repaint?.Invoke();
                    }
                    return true;
                }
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
            if (snap)
                offset = Mathf.Round(offset / AbilityRowHeight) * AbilityRowHeight;
            _listScroll.y = Mathf.Clamp(offset, 0, _touchScrollLimit);
            _repaint?.Invoke();
        }

        private void ResetTouchGesture(bool keepPressedPreview = false)
        {
            // Only a deliberate navigation takeover inherits a held row.
            // A lost release or cancellation must restore the previous focus.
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
