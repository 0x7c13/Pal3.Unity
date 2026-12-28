// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using Input;
    using UnityEngine;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.InputSystem.OnScreen;

    internal sealed class FloatingJoystick : OnScreenControl
    {
        private const float MovementRange = 36f;
        private string _path = "<Joystick>/stick";
        private Field.FieldHud _hud;
        private bool _inputEnabled;
        private Vector2 _origin;
        private float _range;
        private float _started;
        private bool _tap;

        internal int Pointer { get; private set; } = -1;
        internal bool HasCapture => Pointer != -1;

        internal event System.Action<Vector2> Tapped;

        protected override string controlPathInternal
        {
            get => _path;
            set => _path = value;
        }

        internal void Initialize(Field.FieldHud hud)
        {
            _hud = hud;
        }

        internal void SetInputEnabled(bool enabled)
        {
            if (_inputEnabled == enabled)
                return;
            _inputEnabled = enabled;
            if (!enabled)
                Release();
        }

        internal void Begin(int pointer, Vector2 origin, bool touch)
        {
            if (!_inputEnabled || HasCapture)
                return;
            Pointer = pointer;
            _tap = touch;
            _origin = origin;
            _started = Time.unscaledTime;
            _range = MovementRange * Mathf.Min(Screen.width / 800f, Screen.height / 600f);
            Move(origin);
        }

        internal void Move(Vector2 position)
        {
            Vector2 delta = position - _origin;
            if (delta.sqrMagnitude > _range * _range / 324)
                _tap = false;
            Vector2 input = Vector2.ClampMagnitude(delta, _range) / _range;
            _hud.MoveStick(_origin, input);
            SetStick(input);
        }

        internal void End(bool tap)
        {
            bool saving = tap && _tap && Time.unscaledTime - _started <= .35f;
            Release();
            if (saving)
                Tapped?.Invoke(_origin);
        }

        // Pointer events run after the input update. Writing the virtual stick
        // now lets gameplay read this drag or release without a queued frame.
        private void SetStick(Vector2 value)
        {
            if (control?.device.added == true)
                InputState.Change(control, value);
        }

        internal void Release()
        {
            Pointer = -1;
            _hud?.HideStick();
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
