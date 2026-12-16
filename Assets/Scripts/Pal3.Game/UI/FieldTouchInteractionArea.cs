// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Input;
    using UnityEngine;
    using UnityEngine.EventSystems;

    // This transparent region observes taps; camera rotation still reads the original touch actions.
    internal sealed class FieldTouchInteractionArea : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler
    {
        private readonly PointerCapture _capture = new();
        private readonly ExclusivePressOrder _order = new();
        private Vector2 _origin;
        private float _dragThresholdSquared;
        private bool _dragged;

        internal event Action Clicked;

        internal bool HasCapture => _capture.Owner.HasValue;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!isActiveAndEnabled || eventData.button != PointerEventData.InputButton.Left)
                return;
            Vector2 origin = eventData.PressOrigin();
            if (origin.x < Screen.width * .5f || !eventData.StartedOn(gameObject))
                return;
            var frame = eventData.Gesture();
            if (!_order.TryCapture(frame, new PointerTarget(gameObject), HasCapture, eventData.pointerId))
                return;
            if (_capture.Owner is { } previous && !_dragged)
                _order.RememberTap(Time.frameCount, previous, _origin);
            _capture.Begin(eventData, frame, Cancel);
            _origin = origin;
            float threshold = EventSystem.current != null ? EventSystem.current.pixelDragThreshold : 10;
            _dragThresholdSquared = threshold * threshold;
            _dragged = false;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && _capture.Owns(eventData))
                _dragged = true;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            if (!_order.TakeTap(Time.frameCount, eventData.PressId(), out var origin))
            {
                if (!_capture.Owns(eventData))
                    return;
                origin = _origin;
                bool dragged = _dragged;
                _order.Released(eventData.Gesture());
                Release();
                if (dragged)
                    return;
            }

            if (isActiveAndEnabled && eventData.eligibleForClick && !eventData.IsCanceledPress() &&
                eventData.position.x >= Screen.width * .5f &&
                (eventData.position - origin).sqrMagnitude <= _dragThresholdSquared &&
                eventData.pointerCurrentRaycast.gameObject == gameObject)
                Clicked?.Invoke();
        }

        internal void Cancel()
        {
            _order.CancelTaps();
            Release();
        }

        private void Release()
        {
            _capture.End();
            _dragged = false;
        }

        private void OnDisable() => Cancel();

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                Cancel();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                Cancel();
        }
    }
}
