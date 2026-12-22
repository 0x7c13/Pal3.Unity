// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

    internal partial class NativeMenuView
    {
        private readonly struct NavNode
        {
            internal readonly Selectable Selectable;
            internal readonly ScrollRect Scroll;
            internal readonly Vector2 ContentCenter;
            internal readonly Vector2 ViewportCenter;
            internal readonly Rect ViewportRect;

            internal NavNode(
                Selectable selectable,
                ScrollRect scroll,
                Vector2 contentCenter,
                Vector2 viewportCenter,
                Rect viewportRect)
            {
                Selectable = selectable;
                Scroll = scroll;
                ContentCenter = contentCenter;
                ViewportCenter = viewportCenter;
                ViewportRect = viewportRect;
            }
        }

        private readonly List<(Selectable Left, Selectable Right)> _horizontalPairs = new();
        private bool _suppressControlReveal;

        internal void LinkHorizontal(Selectable left, Selectable right)
        {
            _horizontalPairs.Add((left, right));
        }

        internal void Complete(Button preferred = null, bool selectInitial = true, bool revealInitial = true)
        {
            if (_disposed || Content == null)
            {
                return;
            }

            RectTransform contentRect = (RectTransform)Content;
            List<NavNode> active = new(_selectables.Count);

            for (int i = 0; i < _selectables.Count; i++)
            {
                Selectable selectable = _selectables[i];
                if (selectable == null)
                {
                    continue;
                }

                if (!IsSelectableEligible(selectable))
                {
                    selectable.navigation = new Navigation
                    {
                        mode = Navigation.Mode.None,
                    };
                    continue;
                }

                ScrollRect ownerScroll = FindOwningScrollRect(selectable.transform);
                Rect itemContentRect = GetTopDownRectInAncestor(contentRect, (RectTransform)selectable.transform);
                Vector2 contentCenter = itemContentRect.center;
                Vector2 viewportCenter = contentCenter;
                Rect scrollViewportRect = itemContentRect;

                if (ownerScroll != null && ownerScroll.viewport != null)
                {
                    scrollViewportRect = GetTopDownRectInAncestor(contentRect, ownerScroll.viewport);
                    viewportCenter = new Vector2(
                        Mathf.Clamp(contentCenter.x, scrollViewportRect.xMin, scrollViewportRect.xMax),
                        Mathf.Clamp(contentCenter.y, scrollViewportRect.yMin, scrollViewportRect.yMax));
                }

                active.Add(new NavNode(selectable, ownerScroll, contentCenter, viewportCenter, scrollViewportRect));
            }

            for (int i = 0; i < active.Count; i++)
            {
                NavNode node = active[i];
                bool horizontalValueControl = node.Selectable is Slider hSlider &&
                    hSlider.direction is UnityEngine.UI.Slider.Direction.LeftToRight or UnityEngine.UI.Slider.Direction.RightToLeft ||
                    node.Selectable is Scrollbar hScrollbar &&
                    hScrollbar.direction is Scrollbar.Direction.LeftToRight or Scrollbar.Direction.RightToLeft;
                bool verticalValueControl = node.Selectable is Slider vSlider &&
                    vSlider.direction is UnityEngine.UI.Slider.Direction.BottomToTop or UnityEngine.UI.Slider.Direction.TopToBottom ||
                    node.Selectable is Scrollbar vScrollbar &&
                    vScrollbar.direction is Scrollbar.Direction.BottomToTop or Scrollbar.Direction.TopToBottom;

                Navigation navigation = new()
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = horizontalValueControl ? null : FindNeighbor(active, i, Vector2.left),
                    selectOnRight = horizontalValueControl ? null : FindNeighbor(active, i, Vector2.right),
                    selectOnUp = verticalValueControl ? null : FindNeighbor(active, i, Vector2.down),
                    selectOnDown = verticalValueControl ? null : FindNeighbor(active, i, Vector2.up),
                };

                node.Selectable.navigation = navigation;
            }

            // Reapply row pairs after each rebuild, including changes to action availability.
            foreach (var (left, right) in _horizontalPairs)
            {
                if (!IsSelectableEligible(left) || !IsSelectableEligible(right))
                    continue;

                Navigation leftNav = left.navigation;
                leftNav.selectOnRight = right;
                left.navigation = leftNav;
                Navigation rightNav = right.navigation;
                rightNav.selectOnLeft = left;
                right.navigation = rightNav;
            }

            if (!selectInitial)
            {
                GameObject current = _events?.currentSelectedGameObject;
                if (_events != null && IsParentInteractive() &&
                    (current == null || current.transform.IsChildOf(Content) && !IsValidOwnedSelection(current)))
                {
                    Selectable replacement = ShouldSelectInitial() ? FindRestoreSelection() : null;
                    _events.SetSelectedGameObject(replacement != null ? replacement.gameObject : null);
                }
                return;
            }

            if (DeferInitialSelection)
            {
                if (_events != null)
                {
                    _events.firstSelectedGameObject = null;
                    _events.SetSelectedGameObject(null);
                }
                return;
            }

            Selectable initial = preferred != null && IsSelectableEligible(preferred)
                ? preferred
                : active.Count > 0 ? active[0].Selectable : null;

            _preferred = initial;
            if (revealInitial && initial != null)
            {
                ScrollRect scroll = FindOwningScrollRect(initial.transform);
                if (scroll != null)
                {
                    RevealInScroll(scroll, (RectTransform)initial.transform);
                }
            }

            if (_events == null)
            {
                return;
            }

            _events.firstSelectedGameObject = initial != null ? initial.gameObject : null;

            if (ShouldSelectInitial())
            {
                bool alreadySelected = initial != null && _events.currentSelectedGameObject == initial.gameObject;
                bool suppressReveal = !revealInitial && IsPartiallyVisibleInOwningScroll(initial);
                if (suppressReveal)
                {
                    _suppressControlReveal = true;
                }

                try
                {
                    _events.SetSelectedGameObject(initial != null ? initial.gameObject : null);
                }
                finally
                {
                    _suppressControlReveal = false;
                }

                if (!revealInitial && alreadySelected && !suppressReveal && initial != null)
                {
                    ScrollRect scroll = FindOwningScrollRect(initial.transform);
                    if (scroll != null)
                    {
                        RevealInScroll(scroll, (RectTransform)initial.transform);
                    }
                }
            }
            else if (_events.currentSelectedGameObject != null &&
                !IsValidOwnedSelection(_events.currentSelectedGameObject))
            {
                _events.SetSelectedGameObject(null);
            }
        }

        internal void RefreshNavigation() => Complete(selectInitial: false);

        internal void HandleMouseHover(NativeMenuControl control, PointerEventData eventData)
        {
            bool mouse = eventData is UnityEngine.InputSystem.UI.ExtendedPointerEventData extended
                ? extended.device is Mouse : eventData.pointerId < 0;
            // The input module can deliver a queued pointer move after a newer
            // keyboard/gamepad action has already restored and moved selection.
            if (!AcceptsMouseHover)
                return;
            if (!mouse || eventData.delta.sqrMagnitude <= 0f || !IsParentInteractive() || _events == null || control?.Selectable == null ||
                !IsSelectableEligible(control.Selectable))
                return;
            Highlights.Presses.TakeMouseHover(control.Selectable);
            _lastValidSelection = control.Selectable;
            if (control.FocusVisual != null)
                control.FocusVisual.SetActive(false);
            // Staying on the same control must not retire its preview through OnDeselect.
            if (_events.currentSelectedGameObject != control.Selectable.gameObject &&
                IsValidOwnedSelection(_events.currentSelectedGameObject))
                _events.SetSelectedGameObject(null, eventData);
        }

        internal void HandleControlSelected(NativeMenuControl control, BaseEventData eventData)
        {
            if (_disposed || control == null || control.Selectable == null)
            {
                return;
            }
            if (eventData is AxisEventData)
                Highlights.Presses.CancelDispatchedPresses();

            if (IsSelectableEligible(control.Selectable))
            {
                _lastValidSelection = control.Selectable;
            }

            // Never shift a scroll container during a pointer press; pointer down selects before click release.
            if (eventData is PointerEventData || _suppressControlReveal)
            {
                return;
            }

            if (control.ScrollContainer != null)
            {
                if (control.Selectable is NativeMenuButton button)
                    button.RevealForNavigation(control.ScrollContainer);
                else
                    RevealInScroll(control.ScrollContainer, (RectTransform)control.transform);
            }
        }

        private bool IsPartiallyVisibleInOwningScroll(Selectable selectable)
        {
            if (selectable == null)
            {
                return true;
            }

            ScrollRect scroll = FindOwningScrollRect(selectable.transform);
            if (scroll == null)
            {
                return true;
            }

            return IsPartiallyVisibleInScroll(scroll, (RectTransform)selectable.transform);
        }

        internal static bool IsPartiallyVisibleInScroll(ScrollRect scrollRect, RectTransform target)
        {
            if (scrollRect == null || scrollRect.viewport == null || scrollRect.content == null || target == null)
            {
                return true;
            }

            float viewportHeight = GetRectSize(scrollRect.viewport).y;
            float contentHeight = GetRectSize(scrollRect.content).y;
            float maxScroll = Mathf.Max(0f, contentHeight - viewportHeight);
            if (viewportHeight <= 0f || maxScroll <= 0.5f)
            {
                return true;
            }

            Rect itemRect = GetTopDownRectInAncestor(scrollRect.content, target);
            float visibleTop = scrollRect.content.anchoredPosition.y;
            float visibleBottom = visibleTop + viewportHeight;
            float overlap = Mathf.Min(itemRect.yMax, visibleBottom) - Mathf.Max(itemRect.yMin, visibleTop);
            return overlap > 0.5f;
        }

        internal static void RevealInScroll(ScrollRect scrollRect, RectTransform target)
        {
            if (scrollRect == null || scrollRect.viewport == null || scrollRect.content == null || target == null)
            {
                return;
            }

            float viewportHeight = GetRectSize(scrollRect.viewport).y;
            float contentHeight = GetRectSize(scrollRect.content).y;
            float maxScroll = Mathf.Max(0f, contentHeight - viewportHeight);
            if (maxScroll <= 0.5f)
            {
                return;
            }

            Rect itemRect = GetTopDownRectInAncestor(scrollRect.content, target);
            // Save cards exactly tile the viewport. A margin would clip the opposite row.
            float margin = scrollRect is NativeMenuScrollRect { RowStep: > 0 } ? 0f : 4f;
            float scrollY = scrollRect.content.anchoredPosition.y;

            // A flick can carry an already visible row out of view after navigation takes over.
            scrollRect.StopMovement();
            if (itemRect.yMin - margin < scrollY)
            {
                scrollY = itemRect.yMin - margin;
            }
            else if (itemRect.yMax + margin > scrollY + viewportHeight)
            {
                scrollY = itemRect.yMax + margin - viewportHeight;
            }
            else
            {
                return;
            }

            scrollY = Mathf.Clamp(scrollY, 0f, maxScroll);
            scrollRect.content.anchoredPosition = new Vector2(scrollRect.content.anchoredPosition.x, scrollY);
            scrollRect.verticalNormalizedPosition = 1f - scrollY / maxScroll;
        }

        private static Selectable FindNeighbor(List<NavNode> nodes, int fromIndex, Vector2 direction)
        {
            NavNode from = nodes[fromIndex];

            if (from.Scroll != null)
            {
                Selectable inner = FindBestCandidate(nodes, fromIndex, direction, sameScrollOnly: true);
                if (inner != null)
                {
                    return inner;
                }
            }

            return FindBestCandidate(nodes, fromIndex, direction, sameScrollOnly: false);
        }

        private static Selectable FindBestCandidate(
            List<NavNode> nodes,
            int fromIndex,
            Vector2 direction,
            bool sameScrollOnly)
        {
            NavNode from = nodes[fromIndex];
            float bestScore = float.PositiveInfinity;
            Selectable best = null;

            for (int i = 0; i < nodes.Count; i++)
            {
                if (i == fromIndex)
                {
                    continue;
                }

                NavNode candidate = nodes[i];
                bool sameScroll = from.Scroll != null && from.Scroll == candidate.Scroll;

                if (sameScrollOnly && !sameScroll)
                {
                    continue;
                }

                if (!sameScrollOnly && from.Scroll != null && sameScroll)
                {
                    continue;
                }

                Vector2 origin = sameScroll ? from.ContentCenter : from.ViewportCenter;
                Vector2 target = sameScroll ? candidate.ContentCenter : candidate.ViewportCenter;

                Vector2 delta = target - origin;
                float forward = Vector2.Dot(delta, direction);
                if (forward <= 0.5f)
                {
                    continue;
                }

                float score = delta.sqrMagnitude / forward;

                if (!sameScroll && candidate.Scroll != null)
                {
                    // Prefer items nearest the visible entry edge of a scroll viewport instead of deep off-screen rows.
                    float anchorY = direction.y < 0f
                        ? candidate.ViewportRect.yMax
                        : direction.y > 0f
                            ? candidate.ViewportRect.yMin
                            : from.ViewportCenter.y;
                    score += Mathf.Abs(candidate.ContentCenter.y - anchorY) * 0.1f;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    best = candidate.Selectable;
                }
            }

            return best;
        }

        internal bool ShouldSelectInitial()
        {
            InputDevice device = _lastInputDevice ?? TryGetInputManager()?.GetLastActiveInputDevice();
            return device is not Pointer;
        }

        private bool IsValidOwnedSelection(GameObject selected)
        {
            if (selected == null || Content == null || !selected.transform.IsChildOf(Content))
            {
                return false;
            }

            return selected.TryGetComponent(out Selectable selectable) && IsSelectableEligible(selectable);
        }

        private Selectable FindRestoreSelection()
        {
            if (_lastValidSelection != null && IsSelectableEligible(_lastValidSelection))
            {
                return _lastValidSelection;
            }

            if (_preferred != null && IsSelectableEligible(_preferred))
            {
                return _preferred;
            }

            if (DeferInitialSelection)
                return null;

            for (int i = 0; i < _selectables.Count; i++)
            {
                if (IsSelectableEligible(_selectables[i]))
                {
                    return _selectables[i];
                }
            }

            return null;
        }

        private bool IsSelectableEligible(Selectable selectable)
        {
            return selectable != null &&
                Content != null &&
                selectable.transform.IsChildOf(Content) &&
                selectable.gameObject.activeInHierarchy &&
                selectable.enabled &&
                selectable.interactable;
        }

        private ScrollRect FindOwningScrollRect(Transform target)
        {
            if (target == null || Content == null)
            {
                return null;
            }

            Transform cursor = target.parent;
            while (cursor != null && cursor != Content)
            {
                if (cursor.TryGetComponent(out ScrollRect scroll) &&
                    scroll.content != null &&
                    target.IsChildOf(scroll.content))
                {
                    return scroll;
                }

                cursor = cursor.parent;
            }

            return null;
        }

        private static Rect GetTopDownRectInAncestor(RectTransform ancestor, RectTransform target)
        {
            if (ancestor == null || target == null)
            {
                return default;
            }

            if (ancestor == target)
            {
                Vector2 rootSize = GetRectSize(ancestor);
                return new Rect(0f, 0f, rootSize.x, rootSize.y);
            }

            List<RectTransform> chain = new();
            Transform cursor = target;
            while (cursor != null && cursor != ancestor)
            {
                if (cursor is RectTransform rt)
                {
                    chain.Add(rt);
                }

                cursor = cursor.parent;
            }

            Vector2 currentSize = GetRectSize(ancestor);
            Rect current = new(0f, 0f, currentSize.x, currentSize.y);

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                Rect child = GetLocalTopDownRect(chain[i], current.size);
                current = new Rect(
                    current.x + child.x,
                    current.y + child.y,
                    child.width,
                    child.height);
            }

            return current;
        }

        private static Rect GetLocalTopDownRect(RectTransform rect, Vector2 parentSize)
        {
            float anchorMinX = rect.anchorMin.x * parentSize.x;
            float anchorMaxX = rect.anchorMax.x * parentSize.x;
            float anchorMinY = rect.anchorMin.y * parentSize.y;
            float anchorMaxY = rect.anchorMax.y * parentSize.y;

            Vector2 offsetMin = rect.offsetMin;
            Vector2 offsetMax = rect.offsetMax;

            float xMin = anchorMinX + offsetMin.x;
            float xMax = anchorMaxX + offsetMax.x;
            float yMin = anchorMinY + offsetMin.y;
            float yMax = anchorMaxY + offsetMax.y;

            float top = parentSize.y - yMax;
            float bottom = parentSize.y - yMin;

            return new Rect(xMin, top, Mathf.Max(0f, xMax - xMin), Mathf.Max(0f, bottom - top));
        }

        private static Vector2 GetRectSize(RectTransform rect)
        {
            if (rect == null)
            {
                return Vector2.zero;
            }

            Vector2 size = rect.rect.size;
            if (size.x > 0f && size.y > 0f)
            {
                return size;
            }

            return new Vector2(
                size.x > 0f ? size.x : Mathf.Abs(rect.sizeDelta.x),
                size.y > 0f ? size.y : Mathf.Abs(rect.sizeDelta.y));
        }
    }
}
