// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using UnityEngine;
    using UnityEngine.EventSystems;

    // This transparent region observes taps; camera rotation still reads the original touch actions.
    internal sealed class FieldTouchInteractionArea : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IBeginDragHandler, IDragHandler
    {
        private int? _pointer;
        private Vector2 _origin;
        private float _dragThresholdSquared;
        private bool _dragged;

        internal event Action Clicked;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!isActiveAndEnabled || _pointer.HasValue || eventData.button != PointerEventData.InputButton.Left ||
                eventData.position.x < Screen.width * .5f)
                return;
            _pointer = eventData.pointerId;
            _origin = eventData.position;
            float threshold = EventSystem.current != null ? EventSystem.current.pixelDragThreshold : 10;
            _dragThresholdSquared = threshold * threshold;
            _dragged = false;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && _pointer == eventData.pointerId)
                _dragged = true;
        }

        public void OnDrag(PointerEventData eventData)
        {
            // Required for uGUI to identify this object as the drag recipient and invoke OnBeginDrag.
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || _pointer != eventData.pointerId)
                return;
            bool clicked = isActiveAndEnabled && !_dragged && eventData.eligibleForClick &&
                eventData.position.x >= Screen.width * .5f &&
                (eventData.position - _origin).sqrMagnitude <= _dragThresholdSquared &&
                eventData.pointerCurrentRaycast.gameObject == gameObject;
            Cancel();
            if (clicked)
                Clicked?.Invoke();
        }

        internal void Cancel()
        {
            _pointer = null;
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
