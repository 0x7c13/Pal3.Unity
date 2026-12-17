// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using Input;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.InputSystem.OnScreen;

    // uGUI chooses a drag target from the last position in the input update.
    // The field overlay, portrait and compass can all receive a drag that
    // started on the movement surface before the first raycast.
    internal sealed class FieldJoystickRelay : MonoBehaviour, IInitializePotentialDragHandler, IDragHandler, IPointerUpHandler
    {
        private FloatingJoystick _stick;

        public void OnInitializePotentialDrag(PointerEventData data)
        {
            Vector2 origin = data.PressOrigin();
            if (data.button != PointerEventData.InputButton.Left || origin == data.position || origin.x >= Screen.width * .5f)
                return;
            var hit = PointerEventExtensions.HitAt(origin);
            if (hit != null && hit.TryGetComponent(out FloatingJoystick stick) && stick.TryBeginDrag(data, origin, this))
            {
                _stick = stick;
                data.useDragThreshold = false;
                data.pointerClick = null;
            }
        }

        public void OnDrag(PointerEventData data)
        {
            if (_stick != null)
                _stick.OnDrag(data);
        }

        public void OnPointerUp(PointerEventData data)
        {
            if (_stick != null)
                _stick.OnPointerUp(data);
        }

        private void OnDisable()
        {
            if (_stick != null)
                _stick.ReleaseRelay(this);
            _stick = null;
        }
    }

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
        private readonly PointerCapture _capture = new();
        private readonly ExclusivePressOrder _order = new();
        private bool _inputEnabled;
        private FieldJoystickRelay _relay;
        private bool _canTap;
        private float _tapStarted;
        private Vector2 _tapOrigin;

        internal event System.Action<Vector2> Tapped;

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

        internal bool HasCapture => _capture.Owner.HasValue;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.StartedOn(gameObject))
                TryBeginDrag(eventData, eventData.PressOrigin(), null);
        }

        internal bool TryBeginDrag(PointerEventData eventData, Vector2 origin, FieldJoystickRelay relay)
        {
            if (!_inputEnabled || !isActiveAndEnabled || eventData.button != PointerEventData.InputButton.Left ||
                origin.x >= Screen.width * .5f)
                return false;
            var frame = eventData.Gesture();
            if (!eventData.CanStart(frame, requireTouchDown: false) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, origin, eventData.pressEventCamera, out var local) ||
                !_order.TryCapture(frame, new PointerTarget(gameObject), HasCapture))
                return false;
            _relay = relay;
            _canTap = relay == null && frame.Down >= 0 && eventData.IsTouch();
            _tapStarted = Time.unscaledTime;
            _tapOrigin = origin;
            _camera = eventData.pressEventCamera;
            _origin = local;
            _capture.Begin(eventData, frame, Release);
            _base.anchoredPosition = _origin;
            _base.gameObject.SetActive(true);
            OnDrag(eventData);
            return true;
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
            if (!_inputEnabled || !_capture.Owns(eventData) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(_area, eventData.position, _camera, out var point))
                return;
            if ((point - _origin).sqrMagnitude > 4f)
                _canTap = false;
            // Keep the original thumb travel for full input. The painted
            // ring is inset from the edge of its transparent sprite.
            Vector2 input = Vector2.ClampMagnitude(point - _origin, MovementRange) / MovementRange;
            UpdateVisual(input * (_base.rect.width * FloatingJoystickSkin.RadiusToWidth));
            SetStick(input);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && _capture.Owns(eventData))
            {
                bool tap = _canTap && Time.unscaledTime - _tapStarted <= .35f &&
                    eventData.eligibleForClick && !eventData.IsCanceledPress() &&
                    eventData.pointerCurrentRaycast.gameObject == gameObject;
                Vector2 origin = _tapOrigin;
                _order.Released(eventData.Gesture());
                Release();
                if (tap)
                    Tapped?.Invoke(origin);
            }
        }

        private void UpdateVisual(Vector2 displacement)
        {
            _handle.anchoredPosition = displacement;
            _glow.anchoredPosition = displacement;
            _trail.sizeDelta = new Vector2(2.5f, displacement.magnitude);
            _trail.localRotation = Quaternion.Euler(0, 0, -Mathf.Atan2(displacement.x, displacement.y) * Mathf.Rad2Deg);
        }

        internal void ReleaseRelay(FieldJoystickRelay relay)
        {
            if (_relay == relay)
                Release();
        }

        internal void Release()
        {
            _relay = null;
            _capture.End();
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
