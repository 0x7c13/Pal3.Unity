// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle.Presentation;
    using Game.Settings;
    using Game.UI;
    using Game.UI.Toolkit;
    using UnityEngine;
    using UnityEngine.InputSystem;

    public sealed partial class BattleHudView
    {
        private readonly List<(string Id, Rect Rect)> _hitControls = new();
        private (int Pointer, string Row, Vector2 Start, int Revision) _deniedPress;

        private readonly HashSet<string> _interactiveControls = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Id, Rect Rect), SpriteHitRegion> _spriteHitRegions = new();
        private readonly Dictionary<Texture2D, SpritePixels> _spritePixels = new();
        private Action _repaint;
        private int? _paintedAbilityRevision;
        private float _paintedRowHeight;

        private sealed class SpritePixels
        {
            public readonly Color32[] Pixels;
            public readonly int Width;
            public readonly int Height;

            public SpritePixels(Texture2D texture)
            {
                Pixels = texture.GetPixels32();
                Width = texture.width;
                Height = texture.height;
            }

            // UIButtonEX/UIButtonEXA use an alpha threshold of six for their
            // visible surface; the older eighteen threshold is commented out.
            public bool Opaque(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height && Pixels[y * Width + x].a >= 6;
        }

        private readonly struct SpriteHitRegion
        {
            private readonly SpritePixels _pixels;
            private readonly Rect _rect;
            private readonly Vector2 _nativeSize;

            public SpriteHitRegion(SpritePixels pixels, Rect rect, Vector2 nativeSize)
            {
                _pixels = pixels;
                _rect = rect;
                _nativeSize = nativeSize;
            }

            public bool Contains(Vector2 point)
            {
                if (!_rect.Contains(point))
                    return false;
                Vector2 local = point - _rect.position;
                return _pixels.Opaque(Mathf.FloorToInt(local.x * _nativeSize.x / _rect.width),
                    Mathf.CeilToInt(_nativeSize.y) - 1 - Mathf.FloorToInt(local.y * _nativeSize.y / _rect.height));
            }

            public float DistanceSquared(Vector2 point, float padding)
            {
                Vector2 scale = new(_rect.width / _nativeSize.x, _rect.height / _nativeSize.y);
                Vector2 local = point - _rect.position;
                int left = Math.Max(0, Mathf.FloorToInt((local.x - padding) / scale.x));
                int right = Math.Min(Mathf.CeilToInt(_nativeSize.x) - 1, Mathf.FloorToInt((local.x + padding) / scale.x));
                int top = Math.Max(0, Mathf.FloorToInt((local.y - padding) / scale.y));
                int bottom = Math.Min(Mathf.CeilToInt(_nativeSize.y) - 1, Mathf.FloorToInt((local.y + padding) / scale.y));
                float distance = float.PositiveInfinity;
                for (int y = top; y <= bottom; y++)
                    for (int x = left; x <= right; x++)
                    {
                        // GUI's top edge samples the top of the cropped UV
                        // region, while GetPixels32 starts at texture row zero.
                        if (!_pixels.Opaque(x, Mathf.CeilToInt(_nativeSize.y) - 1 - y))
                            continue;
                        var pixel = new Rect(_rect.position + new Vector2(x * scale.x, y * scale.y), scale);
                        distance = Math.Min(distance, RectangleDistanceSquared(pixel, point));
                    }
                return distance;
            }
        }

        private void ClearHitControls()
        {
            _hitControls.Clear();
            _petalStart = -1;
            _hoveringDisabledPetal = false;
            _paintedAbilityRevision = null;
            _paintedProtectionFocus = default;
            _spriteHitRegions.Clear();
        }

        private static float RectangleDistanceSquared(Rect rect, Vector2 point)
        {
            float x = Math.Max(rect.xMin - point.x, Math.Max(0, point.x - rect.xMax));
            float y = Math.Max(rect.yMin - point.y, Math.Max(0, point.y - rect.yMax));
            return x * x + y * y;
        }

        private void RegisterControl(string id, Rect rect, Texture2D sprite = null)
        {
            if (id == null || !ToolkitActive && Event.current.type != EventType.Repaint)
                return;
            if (sprite != null)
                rect.size = new Vector2(Math.Min(rect.width, sprite.width), Math.Min(rect.height, sprite.height));
            Vector2 nativeSize = rect.size;
            // Scale shared edges identically. Scaling height separately can leave
            // the exact middle of an even-row list between two hit rectangles.
            Vector2 min = _pageOffset + rect.min * _pageScale;
            Vector2 max = _pageOffset + rect.max * _pageScale;
            rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            _hitControls.Add((id, rect));
            if (sprite != null)
            {
                if (!_spritePixels.TryGetValue(sprite, out SpritePixels pixels))
                    _spritePixels.Add(sprite, pixels = new SpritePixels(sprite));
                _spriteHitRegions[(id, rect)] = new SpriteHitRegion(pixels, rect, nativeSize);
            }
        }

        private string HitControl(Vector2 point, bool isTouch, bool slotsOnly = false, bool inspectAbilityRows = false)
        {
            _interactiveControls.Clear();
            var items = _presenter.FocusItems();
            for (int i = 0; i < items.Count; i++)
            {
                BattleHudFocus item = items[i];
                if (item.Enabled || inspectAbilityRows && item.Id.StartsWith("ability:", StringComparison.Ordinal))
                    _interactiveControls.Add(item.Id);
            }
            // Resolve the entire fan by angle before touch padding can select a neighbouring element.
            if (ToolkitActive && !slotsOnly && ElementWheelVisible(_battle, _presenter) &&
                _battle.HasSpiritWheel && FanHit(point) is { } sector)
                return FanExpanded && _interactiveControls.Contains(sector) ? sector : null;
            // Toolkit tabs and rows share edges. Never expand into a disabled neighbour.
            bool expanded = isTouch && !(AbilityMenuOpen && (ToolkitActive || _touchPanel.Contains(_viewport.ToViewport(point))));
            float padding = _interaction.HitPadding / _viewport.Scale;
            if (_petalStart >= 0 && !slotsOnly && PetalHit(point, expanded ? padding : 0) is { } petal)
                return _interactiveControls.Contains(petal) ? petal : null;
            // Inspector portraits are a fallback for authoring. Their padded
            // rectangles must never cover enabled battle buttons or consume
            // live-overlay input when no inspection callback exists.
            int passes = _selectActor != null && !slotsOnly ? 2 : 1;
            for (int pass = 0; pass < passes; pass++)
            {
                float nearest = padding * padding;
                string id = null;
                for (int i = _hitControls.Count - 1; i >= 0; i--)
                {
                    if (_petalStart >= 0 && i >= _petalStart && i < _petalStart + Petals.Length)
                        continue;
                    var control = _hitControls[i];
                    if (ToolkitActive && (control.Id == "transform" || control.Id.StartsWith("wheel:", StringComparison.Ordinal)))
                        continue;
                    bool inspection = control.Id.StartsWith("inspect:", StringComparison.Ordinal);
                    if (inspection != (pass == 1) || !inspection && !_interactiveControls.Contains(control.Id) ||
                        slotsOnly && !control.Id.StartsWith("slot:", StringComparison.Ordinal))
                        continue;
                    bool sprite = _spriteHitRegions.TryGetValue(control, out SpriteHitRegion region);
                    if (sprite ? region.Contains(point) : control.Rect.Contains(point))
                        return control.Id;
                    // The formation confirm button nearly touches the water slot. A tap on
                    // an empty slot must not commit a turn through the padded hit area.
                    if (!expanded || control.Id == "repeat" || control.Id.StartsWith("ability:", StringComparison.Ordinal) ||
                        control.Id == "end" && _presenter.Page == BattleHudPage.Formation)
                        continue;
                    float distance = sprite ? region.DistanceSquared(point, padding) : RectangleDistanceSquared(control.Rect, point);
                    if (distance <= nearest && (id == null || distance < nearest))
                    {
                        nearest = distance;
                        id = control.Id;
                    }
                }
                if (id != null)
                    return id;
            }
            return null;
        }

        private void TakePointerInput(Vector2 position, bool isTouch)
        {
            if (_navigationInput)
            {
                if (FanExpanded)
                    _fanSelection = _renderFocusedId;
                PointerTookControl?.Invoke();
            }
            _spiritShortcut = false;
            _navigationInput = false;
            _gamepadPointingDirection = null;
            _commandSelectedByButton = false;
            _lastPointer = position;
            _touchPointer = isTouch;
            if (!isTouch)
                _touchTargetArmed = null;
        }

        internal bool SendMouseHover(Vector2 viewportPoint, bool simulateTouch = false)
        {
            // A moving, released mouse no longer owns any canceled gesture.
            _retiredPointers.Remove(0);
            return SendPointer(BattleHudIntentKind.PointerMove, 0, viewportPoint, simulateTouch);
        }

        public bool SendPointer(BattleHudIntentKind phase, int pointerId, Vector2 viewportPoint) =>
            SendPointer(phase, pointerId, viewportPoint, _interaction.Touch);

        internal bool SendPointer(BattleHudIntentKind phase, int pointerId, Vector2 viewportPoint, bool isTouch)
        {
            if (_deniedPress.Row != null && (phase is BattleHudIntentKind.PointerDown or BattleHudIntentKind.PointerCancel ||
                !isTouch && (_deniedPress.Pointer != pointerId || IsDrag(_deniedPress.Start, viewportPoint, isTouch))))
                _deniedPress = default;
            // Mouse and touch edges can both precede the next repaint.
            if (_presenter.Page == BattleHudPage.Protection && phase is BattleHudIntentKind.PointerDown or BattleHudIntentKind.PointerUp)
                Synchronize(_battle);
            if (ConsumeRetiredPointer(phase, pointerId))
                return true;
            if (!_inputEnabled)
                return false;
            bool ownsGesture = _presenter.CapturedPointerId == pointerId || _touchCandidatePointer == pointerId ||
                _touchWorldPointer == pointerId || _outsidePointer == pointerId;
            // A press may have gone to a cutscene or a paused overlay. A real
            // finger cannot hover or take over navigation without a HUD press.
            if (isTouch && pointerId > 0 && phase != BattleHudIntentKind.PointerDown && !ownsGesture)
                return false;
            if (phase == BattleHudIntentKind.PointerDown && ownsGesture)
            {
                // A fresh press proves that the old release was lost. End that
                // gesture without consuming this new press/release pair.
                CancelInput();
                _retiredPointers.Remove(pointerId);
            }
            if (phase == BattleHudIntentKind.PointerDown &&
                (_outsidePointer.HasValue && _outsidePointer != pointerId ||
                    _touchCandidatePointer.HasValue && _touchCandidatePointer != pointerId ||
                    _presenter.CapturedPointerId.HasValue && _presenter.CapturedPointerId != pointerId))
            {
                _retiredPointers.Add(pointerId);
                return true;
            }
            if (phase == BattleHudIntentKind.PointerDown && !_viewport.Viewport.Contains(viewportPoint))
            {
                // Ignore a finger entering from the letterbox. Pointer 0 is
                // the editor mouse, whose release may go to another window.
                if (isTouch && pointerId > 0)
                    _retiredPointers.Add(pointerId);
                return false;
            }
            if (phase == BattleHudIntentKind.PointerDown && WaitingForProtectionPaint)
            {
                _retiredPointers.Add(pointerId);
                _repaint?.Invoke();
                return true;
            }
            if (phase == BattleHudIntentKind.PointerDown || phase == BattleHudIntentKind.PointerMove &&
                (!_lastPointer.HasValue || (_lastPointer.Value - viewportPoint).sqrMagnitude > .01f))
            {
                TakePointerInput(viewportPoint, isTouch);
                // A direction or confirm can arrive before the next paint.
                if (!isTouch && _petalStart >= 0 && _presenter.Page == BattleHudPage.Commands)
                    PreviewPetal(_viewport.ToCanvas(viewportPoint));
                else
                    _hoveringDisabledPetal = false;
                if (isTouch)
                {
                    if (phase == BattleHudIntentKind.PointerDown || !_touchCandidatePointer.HasValue)
                        _abilityPreview = null;
                    // A disabled row can be inspected without ever calling SetFocus.
                    if (phase == BattleHudIntentKind.PointerDown && AbilityMenuOpen)
                        _presenter.FocusPointerHover(null);
                }
            }
            Vector2 point = _viewport.ToCanvas(viewportPoint);
            if (ToolkitActive && phase == BattleHudIntentKind.PointerDown &&
                ElementWheelVisible(_battle, _presenter) && _battle.HasSpiritWheel)
            {
                // The first tap only unfolds the fan. Never spend nine charges on that release.
                bool expanded = FanExpanded;
                _fanSelection = FanHit(point);
                if (expanded && _fanSelection == null && _presenter.Page == BattleHudPage.Commands)
                    _presenter.Back();
                if (_fanSelection != null && (!expanded || !IsRenderFocusEnabled(_fanSelection)))
                {
                    _presenter.SetFocus(_fanSelection);
                    PlayMenuSound(expanded ? "wa004" : "wa003");
                    _retiredPointers.Add(pointerId);
                    return true;
                }
            }
            _trackingTargetMouse = false;
            bool slotsOnly = FormationDragActive && _presenter.CapturedPointerId == pointerId && phase != BattleHudIntentKind.PointerDown;
            if (slotsOnly)
            {
                _formationDragPosition = point - _formationGrabOffset;
                _formationDragged |= IsDrag(_buttonPressStart, viewportPoint, isTouch);
                if (ToolkitActive && !_formationDragged && phase == BattleHudIntentKind.PointerUp)
                {
                    // A tap selects the source for a second tap. Only a drag drops immediately.
                    string source = _presenter.PressedControlId;
                    _presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: pointerId));
                    return Dispatch(new BattleHudIntent(BattleHudIntentKind.Confirm, source));
                }
            }
            string id = slotsOnly ? FormationDropControl() : null;
            string actor = null;
            // A portrait and the matching world actor share a draft selection.
            // Even transparent panel padding must mask the scene behind it.
            bool protectionPanel = _presenter.Page == BattleHudPage.Protection && CommandPanelViewport(ProtectionPanelBounds).Contains(viewportPoint);
            if (protectionPanel)
                id = HitControl(point, isTouch);
            else if (WorldSelectionOpen)
            {
                var actors = WorldSelectionActors();
                actor = PickWorldActor(viewportPoint, actors, isTouch);
                _trackingTargetMouse = !isTouch && _presenter.Page == BattleHudPage.Targets &&
                    phase is BattleHudIntentKind.PointerMove or BattleHudIntentKind.PointerUp;
                if (actor != null && SelectingAll && _presenter.CapturedPointerId == pointerId)
                {
                    // Crossing a model edge does not change the group. Keep the original
                    // press only while its actor is still eligible. The presenter checks replacement.
                    actor = FindActor(actors, _presenter.PressedTargetId)?.Id;
                }
                id = WorldActorControl(actor);
                // The original AI flag panel still owns its native controls.
                if (_presenter.Page == BattleHudPage.Ai)
                    id = HitControl(point, isTouch) ?? (CommandPanelViewport(AiPanelBounds).Contains(viewportPoint) ? null : id);
            }
            else if (_presenter.Page == BattleHudPage.Ai)
            {
                id = HitControl(point, isTouch);
            }
            if (OutsideMenuGesture(phase, pointerId, viewportPoint, id, isTouch))
                return true;
            // Empty ground, a portrait and a model can resolve to the same target.
            // World touches and formation portraits have their own drag rules.
            if (_presenter.CapturedPointerId == pointerId && _touchWorldPointer != pointerId && !slotsOnly &&
                phase is BattleHudIntentKind.PointerMove or BattleHudIntentKind.PointerUp &&
                (isTouch || _presenter.Page == BattleHudPage.Targets) && IsDrag(_buttonPressStart, viewportPoint, isTouch))
            {
                // Cancel on the first excursion, even if the pointer later returns.
                _pointerTarget = null;
                _presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: pointerId));
                if (phase == BattleHudIntentKind.PointerMove)
                    _retiredPointers.Add(pointerId);
                _repaint?.Invoke();
                return true;
            }
            if (isTouch && TouchGesture(phase, pointerId, viewportPoint))
                return true;
            // A finger that started on list padding or a disabled row can scroll,
            // but drifting across another row must not run mouse hover inspection.
            if (isTouch && AbilityMenuOpen && phase == BattleHudIntentKind.PointerMove && !_presenter.CapturedPointerId.HasValue)
                return false;
            if (WorldSelectionOpen)
            {
                if (id == null && phase == BattleHudIntentKind.PointerDown)
                {
                    _pointerTarget = null;
                    _touchTargetArmed = null;
                    _touchWorldPreview = null;
                    _touchWorldPointer = null;
                    _presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: pointerId));
                    if (_presenter.Page == BattleHudPage.Targets)
                        Dispatch(new BattleHudIntent(BattleHudIntentKind.Back));
                    _retiredPointers.Add(pointerId);
                    return true;
                }
                if (!_navigationInput || phase == BattleHudIntentKind.PointerDown ||
                    phase == BattleHudIntentKind.PointerMove && (!_lastPointer.HasValue || (_lastPointer.Value - viewportPoint).sqrMagnitude > .01f))
                    _pointerTarget = id == null ? null : actor;
            }
            else if (!slotsOnly)
                id ??= HitControl(point, isTouch, inspectAbilityRows: !isTouch && AbilityMenuOpen &&
                    phase == BattleHudIntentKind.PointerMove && !_presenter.CapturedPointerId.HasValue);
            if (!isTouch && phase is BattleHudIntentKind.PointerDown or BattleHudIntentKind.PointerUp)
            {
                // Disabled abilities cannot capture or submit a command. A full
                // click on the same visible row still deserves error feedback.
                int revision = _presenter.MenuViewRevision;
                string row = id == null && AbilityMenuOpen && !_presenter.CapturedPointerId.HasValue &&
                    _paintedAbilityRevision == revision ? AbilityAt(viewportPoint) : null;
                if (phase == BattleHudIntentKind.PointerUp && row != null && row == _deniedPress.Row &&
                    revision == _deniedPress.Revision && IsDeniedAbility(row))
                    PlayMenuSound("wa004");
                _deniedPress = phase == BattleHudIntentKind.PointerDown ? (pointerId, row, viewportPoint, revision) : default;
            }
            if (_navigationInput && phase == BattleHudIntentKind.PointerMove)
                return false;
            if (isTouch && WorldSelectionOpen)
            {
                bool worldControl = !protectionPanel && id != null &&
                    (id.StartsWith("target:", StringComparison.Ordinal) || id.StartsWith("protect:", StringComparison.Ordinal) || id.StartsWith("ai-actor:", StringComparison.Ordinal));
                if (phase == BattleHudIntentKind.PointerDown)
                {
                    if (_touchWorldPointer == pointerId)
                    {
                        _presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: pointerId));
                        _touchTargetArmed = null;
                    }
                    _touchWorldPointer = null;
                    _touchWorldPreview = null;
                    if (worldControl)
                    {
                        _touchTargetConfirm = _presenter.Page == BattleHudPage.Targets || _touchTargetArmed == id;
                        _touchTargetArmed = null;
                        _touchWorldPreview = id;
                        _focusBeforeTouch = _presenter.FocusedId;
                        _touchWorldPointer = pointerId;
                        _touchWorldStart = viewportPoint;
                        _touchWorldPressedAt = BattleGui.TimeSeconds;
                        _touchWorldDragged = false;
                    }
                    else
                        _touchTargetArmed = null;
                }
                if (_touchWorldPointer == pointerId && phase is BattleHudIntentKind.PointerMove or BattleHudIntentKind.PointerUp &&
                    IsDrag(_touchWorldStart, viewportPoint, isTouch))
                    _touchWorldDragged = true;
                if (_touchWorldPointer == pointerId && phase is BattleHudIntentKind.PointerUp or BattleHudIntentKind.PointerCancel)
                {
                    bool valid = phase == BattleHudIntentKind.PointerUp && !_touchWorldDragged && id == _touchWorldPreview;
                    bool previewOnly = CanPreviewEnemyOnTouch && BattleGui.TimeSeconds - _touchWorldPressedAt >= .4;
                    bool confirm = valid && _touchTargetConfirm && !previewOnly;
                    _touchWorldPointer = null;
                    _touchWorldPreview = null;
                    _touchTargetConfirm = false;
                    if (!confirm)
                    {
                        _presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: pointerId));
                        _touchTargetArmed = valid ? id : null;
                        // Over valid empty ground the picker returns the last highlighted enemy.
                        bool selectEnemy = phase == BattleHudIntentKind.PointerUp && CanPreviewEnemyOnTouch && worldControl;
                        _presenter.SetFocus(valid || selectEnemy ? id : _focusBeforeTouch);
                        if (!valid)
                            _pointerTarget = null;
                        _repaint?.Invoke();
                        return true;
                    }
                }
            }
            if (phase == BattleHudIntentKind.PointerDown && !_presenter.CapturedPointerId.HasValue &&
                id?.StartsWith("inspect:", StringComparison.Ordinal) == true)
            {
                // Inspector selection is an editor tool operation, separate from
                // the presenter's recorded battle commands and focus navigation.
                if (isTouch && pointerId > 0)
                    _retiredPointers.Add(pointerId);
                _selectActor?.Invoke(id[8..]);
                _repaint?.Invoke();
                return true;
            }
            if (phase == BattleHudIntentKind.PointerMove && !_presenter.CapturedPointerId.HasValue)
            {
                if (AbilityMenuOpen)
                    _abilityPreview = id?.StartsWith("ability:", StringComparison.Ordinal) == true ? id : null;
                bool inspected = _presenter.InspectAbilityRow(id);
                // A portrait hover must not change the command that Confirm will submit.
                // Clicking the portrait and explicit navigation still own their normal focus paths.
                bool focused = _presenter.FocusPointerHover(id);
                if (_fanSelection != null)
                {
                    string hovered = FanHit(point);
                    if (focused || hovered != null)
                        _fanSelection = hovered;
                }
                if (inspected)
                    _changed?.Invoke();
                else if (focused)
                    _repaint?.Invoke();
                return inspected || focused;
            }
            bool captured = _presenter.CapturedPointerId == pointerId;
            bool accepted = Dispatch(new BattleHudIntent(phase, id, pointerId));
            if (phase == BattleHudIntentKind.PointerDown)
            {
                if (accepted)
                    _buttonPressStart = viewportPoint;
                else if (isTouch && pointerId > 0 && _touchCandidatePointer != pointerId && _touchWorldPointer != pointerId)
                    // An unclaimed finger must not hover a target on the next page.
                    _retiredPointers.Add(pointerId);
            }
            if (accepted && phase == BattleHudIntentKind.PointerDown &&
                _presenter.Page == BattleHudPage.Formation && _presenter.FormationActor != null &&
                _presenter.CapturedPointerId == pointerId && _presenter.PressedControlId == ActorControl("actor:", _presenter.FormationActor))
            {
                foreach (var source in _hitControls)
                {
                    if (source.Id != _presenter.PressedControlId)
                        continue;
                    _formationDragged = false;
                    _formationDragBattle = _battle;
                    _formationDragActor = _presenter.FormationActor;
                    _formationDragSize = source.Rect.size;
                    _formationGrabOffset = point - source.Rect.position;
                    _formationDragPosition = source.Rect.position;
                    break;
                }
            }
            return accepted || captured;
        }

        internal static bool IsBattleKey(Event input) => input.type == EventType.KeyDown &&
            (input.modifiers & (EventModifiers.Command | EventModifiers.Control | EventModifiers.Alt)) == 0 &&
            input.keyCode is not (KeyCode.None or KeyCode.LeftShift or KeyCode.RightShift or KeyCode.LeftControl or KeyCode.RightControl or
                KeyCode.LeftAlt or KeyCode.RightAlt or KeyCode.LeftCommand or KeyCode.RightCommand or KeyCode.CapsLock or KeyCode.AltGr);

        public event Action PointerTookControl;

        internal event Action MouseScrolled;

        public event Action KeyboardTookControl;

        internal event Action ManualCommandSelected;

        private bool _navigationInput;
        private Gamepad _hintGamepad;
        private bool _commandSelectedByButton;
        private bool _spiritShortcut;
        private bool _touchPointer;
        private BattleHudDirection? _gamepadPointingDirection;
        private Vector2? _lastPointer;
        private int? _pendingProtectionPaint;
        private (string Actor, long? DeathTick) _paintedProtectionFocus;
        private string _touchTargetArmed;
        private string _pointerTarget;
        private bool _touchTargetConfirm;
        private int? _touchWorldPointer;
        private Vector2 _touchWorldStart;
        private double _touchWorldPressedAt;
        private Vector2 _buttonPressStart;
        private string _touchWorldPreview;
        private string _focusBeforeTouch;
        private bool _touchWorldDragged;

        public void TakeNavigationInput(Battle.BattleSession combat = null)
        {
            _hintGamepad = null;
            _commandSelectedByButton = false;
            _spiritShortcut = false;
            KeyboardTookControl?.Invoke();
            TakeNavigationInputCore(combat);
        }

        public void TakeGamepadInput(Battle.BattleSession combat = null)
        {
            TakeNavigationInputCore(combat);
        }

        private void TakeNavigationInputCore(Battle.BattleSession combat)
        {
            CancelGestures(keepPressedPreview: true);
            PrepareNavigationInput(combat);
        }

        private void PrepareNavigationInput(Battle.BattleSession combat)
        {
            _gamepadPointingDirection = null;
            if (combat != null)
            {
                if (_battle != combat)
                    ClearHitControls();
                _battle = combat;
                Synchronize(combat);
            }
            _navigationInput = true;
            SetInputFocus(true);
        }

        private (Battle.BattleSession Battle, string Controller, BattleHudPage Page, int Category, string FormationActor, string AiActor)? _gamepadContext;

        private (Battle.BattleSession, string, BattleHudPage, int, string, string) GamepadContext(Battle.BattleSession battle) =>
            (battle, battle.WaitingActor, _presenter.Page, _presenter.Category, _presenter.FormationActor, _presenter.AiActor);

        internal void ResetGamepadNavigation(BattleEditorGamepadInput input)
        {
            _gamepadContext = null;
            input?.ResetNavigation();
        }

        internal void SetInitialGamepad(Gamepad gamepad)
        {
            if (gamepad is { added: true, enabled: true })
            {
                _hintGamepad = gamepad;
                _navigationInput = true;
            }
        }

        internal InputPromptStyle PromptStyle
        {
            get; set;
        }

        private Gamepad HintPad => _hintGamepad is { added: true, enabled: true } ? _hintGamepad : Gamepad.current;

        internal bool ShowGamepadHints => _inputEnabled && (PromptStyle == InputPromptStyle.Gamepad ||
            PromptStyle == InputPromptStyle.Automatic && _navigationInput && _hintGamepad is { added: true, enabled: true });

        internal string AttackButtonLabel => ShowGamepadHints ? MenuPrompts.Button(HintPad?.buttonWest.shortDisplayName, "X") : null;

        internal string LeftTriggerLabel => ShowGamepadHints ? HintPad?.leftTrigger.shortDisplayName ?? "LT" : null;

        internal string RepeatButtonLabel => ShowGamepadHints ? MenuPrompts.Button(HintPad?.buttonNorth.shortDisplayName, "Y") :
            PromptStyle == InputPromptStyle.Keyboard || PromptStyle == InputPromptStyle.Automatic && !_interaction.Touch ? "R" : null;

        internal bool CanUseLeftTrigger() => _presenter.Page == BattleHudPage.Commands &&
            (ElementWheelVisible(_battle, _presenter) || _presenter.FocusItems().Any(item => item.Id == "sword" && item.Enabled));

        internal bool DispatchGamepadNavigation(Battle.BattleSession battle, BattleEditorGamepadIntent intent, BattleEditorGamepadInput input)
        {
            var before = GamepadContext(battle);
            bool contextChanged = _gamepadContext.HasValue && _gamepadContext.Value != before;
            if (contextChanged)
                input?.ResetNavigation();
            _gamepadContext = before;
            if (contextChanged && intent.IsRepeat)
                return false;

            // Synchronize the wheel first, but keep the pointer gesture until the HUD accepts the action.
            bool wasNavigating = _navigationInput;
            PrepareNavigationInput(battle);
            before = GamepadContext(battle);
            int? captured = _presenter.CapturedPointerId;
            bool accepted = SendGamepadIntent(intent);
            if (accepted)
            {
                if (captured is int pointer)
                    _retiredPointers.Add(pointer);
                CancelGestures(keepPressedPreview: true);
            }

            if (accepted && input?.DispatchingDevice is { } device)
            {
                _hintGamepad = device as Gamepad;
            }
            else
            {
                _navigationInput = wasNavigating;
            }
            var after = GamepadContext(battle);
            if (after != before)
                input?.ResetNavigation();
            _gamepadContext = after;
            return accepted;
        }

        public bool SendIntent(BattleHudIntent intent) => Dispatch(intent);

        public bool SendGamepadIntent(BattleEditorGamepadIntent input)
        {
            // A centered stick has no new selection. Keep the visible command
            // even when the release and Confirm arrive in the same update.
            _gamepadPointingDirection = input.PointingDirection == BattleHudDirection.Neutral ? null : input.PointingDirection;
            // A diagonal hat can release one switch before the other. Only
            // ignore that transition, never a deliberate turn of the stick.
            if (_commandSelectedByButton && input.IsPartialDpadRelease)
                return false;
            BattleHudIntent? intent = input.Kind switch
            {
                BattleEditorGamepadIntentKind.ResetPointing when _presenter.Page == BattleHudPage.Commands =>
                    new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Neutral),
                BattleEditorGamepadIntentKind.Point when _presenter.Page == BattleHudPage.Commands && input.Direction != BattleHudDirection.Neutral =>
                    new BattleHudIntent(BattleHudIntentKind.Navigate, direction: input.Direction),
                BattleEditorGamepadIntentKind.Navigate => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: input.Direction),
                BattleEditorGamepadIntentKind.Confirm => new BattleHudIntent(BattleHudIntentKind.Confirm),
                BattleEditorGamepadIntentKind.Cancel => new BattleHudIntent(BattleHudIntentKind.Back),
                BattleEditorGamepadIntentKind.PreviousSection when _spiritShortcut => StepSpirit(-1),
                BattleEditorGamepadIntentKind.NextSection when _spiritShortcut => StepSpirit(1),
                BattleEditorGamepadIntentKind.PreviousSection => new BattleHudIntent(BattleHudIntentKind.CyclePrevious),
                BattleEditorGamepadIntentKind.NextSection => new BattleHudIntent(BattleHudIntentKind.CycleNext),
                BattleEditorGamepadIntentKind.LeftTrigger when ElementWheelVisible(_battle, _presenter) =>
                    new BattleHudIntent(BattleHudIntentKind.SelectSpirit, "transform"),
                BattleEditorGamepadIntentKind.LeftTrigger => new BattleHudIntent(BattleHudIntentKind.SelectSword),
                BattleEditorGamepadIntentKind.Primary => new BattleHudIntent(BattleHudIntentKind.Primary),
                BattleEditorGamepadIntentKind.Repeat => new BattleHudIntent(BattleHudIntentKind.Repeat),
                _ => null
            };
            BattleHudPage before = _presenter.Page;
            // A fresh direction is dispatched before Confirm, even in the same
            // event. Reapplying a held direction would undo a button selection.
            // Turning a stick after a button press sends Point until it recenters.
            bool freshInput = !input.IsRepeat && !input.IsPartialDpadRelease;
            bool accepted = intent.HasValue && Dispatch(intent.Value, freshInput);
            if (accepted)
                _spiritShortcut = intent?.Kind == BattleHudIntentKind.SelectSpirit;
            _commandSelectedByButton = accepted && before == BattleHudPage.Commands && _gamepadPointingDirection.HasValue &&
                intent?.Kind is BattleHudIntentKind.SelectSword or BattleHudIntentKind.SelectSpirit or BattleHudIntentKind.CyclePrevious or
                BattleHudIntentKind.CycleNext or BattleHudIntentKind.Primary;
            if (before != BattleHudPage.Commands && _presenter.Page == BattleHudPage.Commands)
                ApplyGamepadPointing();
            return accepted;
        }

        private void ApplyGamepadPointing()
        {
            if (_navigationInput && _hasInputFocus && _gamepadPointingDirection is BattleHudDirection direction &&
                _presenter.Page == BattleHudPage.Commands)
                _presenter.Handle(new BattleHudIntent(BattleHudIntentKind.Navigate, direction: direction));
        }

        private bool HasFullyVisibleAbilityRow(string id)
        {
            if (_paintedAbilityRevision != _presenter.MenuViewRevision)
                return false;

            foreach (var control in _hitControls)
            {
                if (control.Id == id && control.Rect.height >= _paintedRowHeight - .01f)
                    return true;
            }
            return false;
        }

        private bool WaitingForProtectionPaint => _presenter.Page == BattleHudPage.Protection &&
            _pendingProtectionPaint == _presenter.MenuViewRevision;

        private bool Dispatch(BattleHudIntent intent, bool freshInput = true)
        {
            if (!_inputEnabled)
                return false;
            // A disabled sector may be inspected. Never confirm the previous command instead.
            if (_presenter.Page == BattleHudPage.Commands && intent.Kind == BattleHudIntentKind.Confirm && intent.ControlId == null)
            {
                if (_hoveringDisabledPetal)
                {
                    _repaint?.Invoke();
                    return true;
                }
                if (_fanSelection != null)
                    intent = new BattleHudIntent(BattleHudIntentKind.Confirm, _fanSelection);
            }
            if (_fanSelection != null && intent.Kind == BattleHudIntentKind.Back)
            {
                _fanSelection = null;
                if (_presenter.Page == BattleHudPage.Commands)
                    _presenter.Back();
                PlayMenuSound(null, UiCue.Back);
                return true;
            }
            if (_presenter.Page == BattleHudPage.Protection && intent.Kind is BattleHudIntentKind.Confirm or BattleHudIntentKind.Primary)
            {
                // Refresh the draft before Handle can reset it without notifying the view.
                Synchronize(_battle);
                // FocusItems already omits a fallen companion. Do not transfer
                // an implicit confirmation to the next portrait before repaint.
                bool lostFocus = intent is { Kind: BattleHudIntentKind.Confirm, ControlId: null } &&
                    _paintedProtectionFocus.Actor != null &&
                    _battle.LastDeathTick(_paintedProtectionFocus.Actor) != _paintedProtectionFocus.DeathTick;
                if (_presenter.Page != BattleHudPage.Protection || WaitingForProtectionPaint || lostFocus)
                {
                    _repaint?.Invoke();
                    return true;
                }
            }
            if (intent.Kind == BattleHudIntentKind.Back)
                CancelInput();
            if (intent.Kind == BattleHudIntentKind.Navigate && _presenter.Page == BattleHudPage.Targets)
                PublishFocusLayout();
            int before = _battle.RecordedInputCount;
            string message = _presenter.Message;
            BattleHudPage page = _presenter.Page;
            string controller = _presenter.Controller;
            string focused = _presenter.FocusedId;
            int category = _presenter.Category;
            // Navigation may arrive before the takeover repaint. A rejected confirm
            // must keep the preview for any further presses in the same update.
            bool moveInList = AbilityMenuOpen && intent.Kind is BattleHudIntentKind.Navigate or
                BattleHudIntentKind.CyclePrevious or BattleHudIntentKind.CycleNext;
            bool confirmInList = AbilityMenuOpen && intent.Kind == BattleHudIntentKind.Confirm && intent.ControlId == null;
            if ((moveInList || confirmInList) && intent.ControlId == null &&
                _layoutMenuRevision == _presenter.MenuViewRevision && _abilityPreview != null)
                intent = new BattleHudIntent(intent.Kind, _abilityPreview, direction: intent.Direction);
            string target = intent.ControlId ?? focused;
            // A presenter driven without a GUI has no viewport to paint.
            if (confirmInList && LastViewport.width > 0 && target?.StartsWith("ability:", StringComparison.Ordinal) == true &&
                !HasFullyVisibleAbilityRow(target))
            {
                // Wait until the actual target, including a mouse preview, has
                // been drawn in full. A category change can precede this input
                // in the same frame, while the previous hit rectangles remain.
                if (IsDeniedAbility(target))
                    PlayMenuSound("wa004");
                if (target != focused && !_presenter.SetFocus(target))
                    return false;
                _scrollFocus = null;
                _repaint?.Invoke();
                return true;
            }
            bool accepted = _presenter.Handle(intent);
            // Direction and Confirm may arrive before the next render clears the pointer preview.
            if (accepted && page == BattleHudPage.Commands && intent.Kind is BattleHudIntentKind.Navigate or
                BattleHudIntentKind.CycleNext or BattleHudIntentKind.CyclePrevious or BattleHudIntentKind.Primary or BattleHudIntentKind.SelectSword or BattleHudIntentKind.SelectSpirit)
            {
                _fanSelection = null;
                _hoveringDisabledPetal = false;
            }
            // A hover or a complete first tap can arrive before the new page is drawn.
            if (page != _presenter.Page)
                ClearWorldSelection();
            if (page != _presenter.Page || accepted && intent.Kind is BattleHudIntentKind.Navigate or
                BattleHudIntentKind.CycleNext or BattleHudIntentKind.CyclePrevious)
                _paintedProtectionFocus = default;
            // Wheel scrolling can hide the remembered row. Wrapping back to its
            // unchanged ID still needs to reveal it before the next confirmation.
            if (accepted && moveInList)
                _scrollFocus = null;
            if (accepted || intent.Kind == BattleHudIntentKind.Back)
                _abilityPreview = null;
            // A fresh choice takes priority over a repeat delayed by a hit.
            // Hover and held-stick navigation must not clear it.
            if (accepted && freshInput && page == BattleHudPage.Commands &&
                (intent.Kind is BattleHudIntentKind.Confirm or BattleHudIntentKind.PointerDown or BattleHudIntentKind.Primary or
                    BattleHudIntentKind.SelectSword or BattleHudIntentKind.SelectSpirit or BattleHudIntentKind.Back or BattleHudIntentKind.CyclePrevious or
                    BattleHudIntentKind.CycleNext || intent.Kind == BattleHudIntentKind.Navigate && intent.Direction != BattleHudDirection.Neutral))
            {
                ManualCommandSelected?.Invoke();
            }
            PlayInputSounds(intent, page, controller, focused, category, accepted);
            if (_battle.RecordedInputCount != before)
                _changed?.Invoke();
            else if (accepted || message != _presenter.Message || page != _presenter.Page)
                _repaint?.Invoke();
            return accepted || _presenter.ActivatedControl != null || page != _presenter.Page || message != _presenter.Message;
        }

        public static BattleHudIntent? KeyboardIntent(KeyCode key) => key switch
        {
            KeyCode.UpArrow or KeyCode.W => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Up),
            KeyCode.DownArrow or KeyCode.S => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Down),
            KeyCode.LeftArrow or KeyCode.A => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Left),
            KeyCode.RightArrow or KeyCode.D => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.Right),
            KeyCode.Keypad7 or KeyCode.Q => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.UpLeft),
            KeyCode.Keypad9 or KeyCode.E => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.UpRight),
            KeyCode.Keypad1 or KeyCode.Z => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.DownLeft),
            KeyCode.Keypad3 or KeyCode.C => new BattleHudIntent(BattleHudIntentKind.Navigate, direction: BattleHudDirection.DownRight),
            KeyCode.Keypad5 or KeyCode.X => new BattleHudIntent(BattleHudIntentKind.Primary),
            KeyCode.Tab => new BattleHudIntent(BattleHudIntentKind.CycleNext),
            KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Space => new BattleHudIntent(BattleHudIntentKind.Confirm),
            KeyCode.Escape => new BattleHudIntent(BattleHudIntentKind.Back),
            KeyCode.F => new BattleHudIntent(BattleHudIntentKind.Normal),
            KeyCode.R => new BattleHudIntent(BattleHudIntentKind.Repeat),
            _ => null
        };

        public void SetInputFocus(bool active)
        {
            _hasInputFocus = active;
            if (!active)
            {
                _gamepadPointingDirection = null;
                _abilityPreview = null;
                _commandSelectedByButton = false;
            }
            _inputEnabled = active && _battle?.Status == Battle.BattleSessionStatus.Running && !_battle.IsModalPresentation && !_battle.IsCoAttackPresentationBlockingInput;
            if (!active)
                CancelInput();
        }

        public void CancelInput()
        {
            _glide = null;
            _spiritShortcut = false;
            _hoveringDisabledPetal = false;
            _fanSelection = null;
            CancelGestures(keepPressedPreview: false);
        }

        private void ClearWorldSelection()
        {
            _trackingTargetMouse = false;
            _pointerTarget = null;
            _touchTargetArmed = null;
            _touchTargetConfirm = false;
        }

        private void CancelGestures(bool keepPressedPreview)
        {
            ClearWorldSelection();
            // A press on panel padding can belong to IMGUI alone.
            if (_guiCapturedControl != 0 || _nativeScrollbarControl != 0)
                _retiredPointers.Add(0);
            ReleaseOwnedGuiHotControls();
            _deniedPress = default;
            if (_touchCandidatePointer is int touch)
                _retiredPointers.Add(touch);
            if (_presenter.CapturedPointerId is int captured)
                _retiredPointers.Add(captured);
            ResetTouchGesture(keepPressedPreview);
            ResetOutsideGesture();
            if (_presenter.CapturedPointerId is int pointer)
                _presenter.Handle(new BattleHudIntent(BattleHudIntentKind.PointerCancel, pointerId: pointer));
            // Synchronization can already have released capture during a hit.
            // Navigation, unlike cancellation, continues from the visible target.
            if (!keepPressedPreview && _touchWorldPointer.HasValue)
                _presenter.SetFocus(_focusBeforeTouch);
            _focusBeforeTouch = null;
            _touchWorldPointer = null;
            _touchWorldPreview = null;
        }

        private static string ControlId(string resource) => resource switch
        {
            "control/attack" => "attack",
            "control/skill" => "skills",
            "control/magic" => "magic",
            "control/item" => "items",
            "control/defence" => "defend",
            "control/flee" => "flee",
            "control/lineup" => "formation",
            "control/protect" => "protection",
            "control/ai" => "ai",
            "control/mj" => "sword",
            "control/bs" => "transform",
            "control/AI/attack" => "flag:0",
            "control/AI/magic" => "flag:1",
            "control/AI/skill" => "flag:2",
            "control/AI/item" => "flag:3",
            "control/ItemList/recover" => "category:0",
            "control/ItemList/attack" => "category:1",
            "control/ItemList/treasure" => "category:2",
            "control/MagicList/water" => "category:0",
            "control/MagicList/fire" => "category:1",
            "control/MagicList/thunder" => "category:2",
            "control/MagicList/wind" => "category:3",
            "control/MagicList/earth" => "category:4",
            "control/MagicList/double" => "category:5",
            "control/AI/affirmative" => "flag:4",
            "control/AI/ai" => "flag:5",
            "control/AI/ok" => "end",
            "control/Protect/ok" => "end",
            _ => null
        };

    }
}
