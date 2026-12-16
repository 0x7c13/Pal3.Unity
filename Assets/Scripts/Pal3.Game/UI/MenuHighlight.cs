// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using Engine.Services;
    using Input;
    using NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.UI;

    // One visual owner per list. A stationary mouse may still be inside another
    // button when touch or navigation changes the EventSystem selection.
    internal sealed class MenuHighlightGroup
    {
        private MenuHighlight _selected;
        private MenuHighlight _hovered;
        private MenuHighlight _dragPreview;
        private MenuHighlight _visible;
        internal readonly MenuPressArbiter Presses;
        private InputManager _input;
        private readonly bool _fixedLayout;
        private readonly bool _followMouseOnLayout;

        internal MenuHighlightGroup(bool fixedLayout = false, bool followMouseOnLayout = false)
        {
            Presses = new MenuPressArbiter(this);
            _fixedLayout = fixedLayout;
            _followMouseOnLayout = followMouseOnLayout;
        }

        internal InputManager Input => _input ??= ServiceLocator.GetExisting<InputManager>();

        internal bool CanHover(PointerEventData data)
        {
            if (data.IsTouch())
                return false;
            if (data is not ExtendedPointerEventData pointer)
                return true;

            // Re-raycasting after layout can produce a stationary Enter. A queued
            // mouse move can also arrive after newer keyboard or gamepad input.
            InputDevice active = Input?.GetLastActiveInputDevice();
            if (pointer.device is Mouse && active is not (null or Mouse))
                return false;
            if (pointer.delta.sqrMagnitude != 0 || pointer.selectedObject == null)
                return true;
            // A wheel may move a new row under the mouse while the old row
            // still owns keyboard focus. Never follow a parked mouse on touch.
            return _followMouseOnLayout && pointer.device is Mouse && active == pointer.device ||
                _fixedLayout && pointer.device is Mouse { wasUpdatedThisFrame: true };
        }

        internal void Select(MenuHighlight item)
        {
            _selected = item;
            Hover(null);
        }

        internal void Hover(MenuHighlight item)
        {
            if (item != null && item != _hovered)
                Presses.Hover(item);
            _hovered = item;
            Refresh();
        }

        // Unlike mouse hover, the preview must not retire the owning touch.
        internal bool PreviewingDrag => _dragPreview != null;

        internal void PreviewDrag(MenuHighlight item)
        {
            _dragPreview = item;
            Refresh();
        }

        internal void ResumeNavigation()
        {
            Presses.RetirePendingPresses();
            // Submit can arrive in the same update as the device change.
            if (_hovered != null)
                _hovered.SelectIfAvailable();
            Hover(null);
        }

        internal void Leave(MenuHighlight item)
        {
            if (_hovered == item)
                Hover(null);
        }

        internal void Remove(MenuHighlight item)
        {
            Presses.CancelPress(item);
            if (item == _dragPreview)
                PreviewDrag(null);
            Leave(item);
            Deselect(item);
        }

        internal bool IsSelected(MenuHighlight item) => _selected == item;

        // uGUI deselects the current row before dispatching the new Down.
        // A rejected gesture in this group must leave the old selection intact.
        internal void RestoreSelection(MonoBehaviour rejected, PointerEventData data)
        {
            if (data.selectedObject == null || data.selectedObject == rejected.gameObject)
                data.selectedObject = _selected != null ? _selected.gameObject : null;
        }

        internal void Deselect(MenuHighlight item)
        {
            if (_selected == item)
            {
                _selected = null;
                Refresh();
            }
        }

        private void Refresh()
        {
            MenuHighlight next = _dragPreview != null ? _dragPreview : _hovered != null ? _hovered : _selected;
            if (_visible == next)
                return;
            if (_visible != null)
                _visible.Show(false);
            _visible = next;
            if (_visible != null)
                _visible.Show(true);
        }
    }

    // Dialogue choices and the world map do not have a native menu driver.
    // They still need to see presses that moved off a control before dispatch.
    internal sealed class MenuPressMonitor : MonoBehaviour
    {
        internal MenuHighlightGroup Group;

        private void LateUpdate()
        {
            Group.Presses.FlushInputs();
            Group.Presses.CheckForMissedPress();
        }
    }

    // Keep the original sprite table intact for controls with native artwork.
    internal class MenuHighlightButton : Button
    {
        private bool _lit;

        public override void OnPointerDown(PointerEventData eventData)
        {
            // Selectable would focus the button before the sibling handler
            // can reject a slide-in or an older pointer dispatched out of order.
            if (TryGetComponent(out MenuHighlight item) && !item.CanFocus(eventData))
                return;
            base.OnPointerDown(eventData);
        }

        internal void Show(bool lit)
        {
            _lit = lit;
            DoStateTransition(currentSelectionState, true);
        }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (!_lit && state is SelectionState.Highlighted or SelectionState.Selected)
                state = SelectionState.Normal;
            else if (_lit && state == SelectionState.Normal)
                state = SelectionState.Highlighted;
            base.DoStateTransition(state, instant);
        }
    }

    internal sealed class MenuHighlight : MonoBehaviour, ISelectHandler, IDeselectHandler,
        IPointerEnterHandler, IPointerExitHandler, IPointerMoveHandler, IPointerDownHandler, IPointerUpHandler
    {
        private MenuHighlightGroup _group;
        private Button _button;
        private ColorBlock _colors;
        private Action<bool> _changed;
        private Action _selected;
        private bool _deferTouchSelection;
        private HashSet<(int Id, int Serial)> _disabledPresses;

        internal MenuHighlightGroup Group => _group;

        internal Action PressCanceled;

        internal static void Attach(Button button, MenuHighlightGroup group, Action<bool> changed = null,
            Action selected = null, bool deferTouchSelection = false)
        {
            // Native controls join their page at construction. Rows that load
            // details later can bind callbacks without a second event handler.
            if (!button.TryGetComponent(out MenuHighlight item))
            {
                item = button.gameObject.AddComponent<MenuHighlight>();
                item._button = button;
                item._colors = button.colors;
                item._group = group;
                item.Show(false);
            }
            item._changed = changed;
            item._selected = selected;
            item._deferTouchSelection = deferTouchSelection;
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == button.gameObject)
                group.Select(item);
            else
                changed?.Invoke(false);
        }

        internal void SelectIfAvailable()
        {
            if (_button.isActiveAndEnabled && _button.IsInteractable())
                _button.Select();
        }

        internal void Show(bool lit)
        {
            // Selectable tracks pointer-inside independently, even for touch drags.
            // Mask only its hover and selection states. Keep press and disabled feedback.
            if (_button is MenuHighlightButton native)
                native.Show(lit);
            else if (_button.transition == Selectable.Transition.ColorTint)
            {
                ColorBlock colors = _colors;
                if (!lit)
                    colors.highlightedColor = colors.selectedColor = colors.normalColor;
                _button.colors = colors;
            }
            _changed?.Invoke(lit);
        }

        internal bool CanFocus(PointerEventData data) =>
            !_group.Presses.IsEarlierPress(data.Gesture()) && data.StartedOn(gameObject, requireTouchDown: true);

        public void OnSelect(BaseEventData eventData)
        {
            // Dialogue prefabs use a plain Button, which selects before
            // OnPointerDown reaches this component.
            if (eventData is PointerEventData pointer &&
                (_group.IsSelected(this) || _button is not MenuHighlightButton && !CanFocus(pointer)))
                return;
            if (eventData is AxisEventData)
                _group.Presses.CancelDispatchedPresses();
            _group.Select(this);
            _selected?.Invoke();
        }

        public void OnDeselect(BaseEventData eventData)
        {
            // Hover can reuse the press raycast after a page was destroyed.
            // Only preserve focus for a live hit at the start of a new press.
            if (eventData is PointerEventData { button: PointerEventData.InputButton.Left, eligibleForClick: true } pointer)
            {
                GameObject hit = pointer.pointerPressRaycast.gameObject;
                if (hit != null && hit == pointer.pointerCurrentRaycast.gameObject)
                {
                    if (hit.GetComponentInParent<MenuHighlight>() is { } next && next != this &&
                        next.Group == _group && !next.CanFocus(pointer))
                        return;
                    if (_group.Presses.IsEarlierPress(pointer.Gesture()) &&
                        (hit.GetComponentInParent<NativeMenuSlider>()?.Highlights == _group ||
                            hit.GetComponentInParent<NativeMenuScrollbar>()?.Highlights == _group))
                        return;
                }
            }

            _group.Deselect(this);
        }

        // Release the pressed visual and preview. The input module still
        // owns the real Up event and any ScrollRect drag in progress.
        internal void ResetPressedVisual()
        {
            PressCanceled?.Invoke();
            // The UI module reuses its event data for right and middle clicks.
            _button.OnPointerUp(new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left });
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            bool started = eventData.StartedOn(gameObject, requireTouchDown: true);
            bool earlier = _group.Presses.IsEarlierPress(eventData.Gesture());
            bool accepted = started && _group.Presses.BeginButtonPress(this, eventData);
            if (!started || earlier)
                _group.RestoreSelection(this, eventData);
            if (!accepted)
            {
                if (!_group.Presses.IsPressed(this))
                    ResetPressedVisual();
                return;
            }
            if (earlier || eventData.selectedObject != gameObject)
                return;
            // A scrollable preview row commits on click. Drop Unity's automatic
            // press selection while keeping the press and drag handlers intact.
            if (_deferTouchSelection && eventData.IsTouch())
                eventData.selectedObject = null;
            else
                _group.Select(this);
        }

        internal void RecordButtonState((int Id, int Serial) pointer)
        {
            if (_button.isActiveAndEnabled && _button.IsInteractable())
                _disabledPresses?.Remove(pointer);
            else
                (_disabledPresses ??= new()).Add(pointer);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            // Keep disabled-click feedback, but never activate a button that
            // finished loading between press and release.
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            bool wasDisabled = _disabledPresses?.Remove(eventData.PressId()) == true;
            if (!_group.Presses.EndPress(this, eventData) || eventData.IsCanceledPress(_group) ||
                wasDisabled && _button.isActiveAndEnabled && _button.IsInteractable())
            {
                // InputSystemUIInputModule counts the click before Up. A
                // rejected slide-in cannot start a double click on this row.
                eventData.pointerClick = null;
                eventData.clickCount = 0;
                eventData.clickTime = 0;
                return;
            }
            if (_button is not NativeMenuButton && _group.Presses.DeferPlainButton(_button, eventData))
                eventData.pointerClick = null;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            // Touch and mouse can share a button. A touch exit clears Unity's
            // pointer-inside flag even when the mouse has not moved.
            if (eventData.IsTouch())
                _group.Hover(null);
            else if (_button.isActiveAndEnabled && _button.IsInteractable() && _group.CanHover(eventData))
                _group.Hover(this);
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            eventData.CancelDraggedTap(gameObject);
            if (eventData.MovedOver(transform))
                OnPointerEnter(eventData);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (!eventData.IsTouch())
                _group.Leave(this);
        }

        private void OnDisable()
        {
            _disabledPresses?.Clear();
            _group?.Remove(this);
        }
    }
}
