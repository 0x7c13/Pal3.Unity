// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.InputSystem.OnScreen;

    internal sealed class FloatingJoystick : OnScreenControl, IPointerDownHandler, IPointerUpHandler,
        IDragHandler, IInitializePotentialDragHandler
    {
        private const float MovementRange = 36f;
        private string _path = "<Joystick>/stick";
        private RectTransform _area;
        private RectTransform _base;
        private RectTransform _handle;
        private RectTransform _glow;
        private RectTransform _trail;
        private Camera _camera;
        private Vector2 _origin;
        private int? _pointer;
        private bool _inputEnabled;

        protected override string controlPathInternal
        {
            get => _path;
            set => _path = value;
        }

        internal void Initialize(RectTransform surface, RectTransform handle, RectTransform glow, RectTransform trail)
        {
            _area = (RectTransform)transform;
            _base = surface;
            _handle = handle;
            _glow = glow;
            _trail = trail;
            _base.gameObject.SetActive(false);
        }

        internal void SetInputEnabled(bool enabled)
        {
            if (_inputEnabled == enabled)
                return;
            _inputEnabled = enabled;
            if (!enabled)
                Release();
        }

        public void OnInitializePotentialDrag(PointerEventData eventData)
        {
            eventData.useDragThreshold = false;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!_inputEnabled || !isActiveAndEnabled || _pointer.HasValue || eventData.button != PointerEventData.InputButton.Left ||
                eventData.position.x >= Screen.width * .5f)
                return;
            _camera = eventData.pressEventCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, eventData.position, _camera, out _origin))
                return;
            _pointer = eventData.pointerId;
            _base.anchoredPosition = _origin;
            UpdateVisual(Vector2.zero);
            _base.gameObject.SetActive(true);
            SetStick(Vector2.zero);
        }

        // Pointer events run after the input update. Writing the virtual stick
        // now lets gameplay read this drag or release without a queued frame.
        private void SetStick(Vector2 value)
        {
            if (control?.device.added == true)
                InputState.Change(control, value);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_inputEnabled || _pointer != eventData.pointerId ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, eventData.position, _camera, out var point))
                return;
            // Keep the original thumb travel for full input. The painted
            // ring is inset from the edge of its transparent sprite.
            Vector2 input = Vector2.ClampMagnitude(point - _origin, MovementRange) / MovementRange;
            UpdateVisual(input * (_base.rect.width * FloatingJoystickSkin.RadiusToWidth));
            SetStick(input);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (_pointer == eventData.pointerId)
                Release();
        }

        private void UpdateVisual(Vector2 displacement)
        {
            _handle.anchoredPosition = displacement;
            _glow.anchoredPosition = displacement;
            _trail.sizeDelta = new Vector2(2.5f, displacement.magnitude);
            _trail.localRotation = Quaternion.Euler(0, 0, -Mathf.Atan2(displacement.x, displacement.y) * Mathf.Rad2Deg);
        }

        internal void Release()
        {
            _pointer = null;
            if (_base != null)
                _base.gameObject.SetActive(false);
            if (_handle != null)
                UpdateVisual(Vector2.zero);
            SetStick(Vector2.zero);
        }

        protected override void OnDisable()
        {
            Release();
            base.OnDisable();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
                Release();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused)
                Release();
        }
    }
}
