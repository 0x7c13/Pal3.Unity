// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

    // Owned by the title logo, never registered as a keyboard or gamepad navigation target.
    internal sealed class NativeTitleSaveEditor : MonoBehaviour, IMenuPressSurface, IPointerDownHandler, IPointerUpHandler,
        IPointerClickHandler, IPointerMoveHandler
    {
        private const int RequiredTaps = 13;
        private const double TapTimeout = 3;
        private const double HoldDuration = 7;

        private NativeMenuView _view;
        private Action _open;
        private SwordGlint _glint;
        private int _taps;
        private double _lastTap;
        private Gamepad _holding;
        private double _started;
        private int _pulses;
        private bool _focused = true;
        private bool _paused;

        internal void Bind(NativeMenuView view, Image logo, Action open)
        {
            _view = view;
            _open = open;
            logo.raycastTarget = true;
            Rect size = logo.rectTransform.rect;
            var overlay = view.Rect("Sword glint", new Rect(0, 0, size.width, size.height), logo.transform);
            _glint = overlay.gameObject.AddComponent<SwordGlint>();
            _glint.raycastTarget = false;
            _glint.enabled = false;
        }

        private bool CanUnlock => _focused && !_paused && _open != null && _view.IsParentInteractive();

        bool IMenuPressSurface.CanTakePress(MenuHighlightGroup group) =>
            isActiveAndEnabled && CanUnlock && _view.Highlights == group;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && CanUnlock && eventData.StartedOn(gameObject))
                _view.Highlights.Presses.BeginPress(this, eventData, null);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && !_view.Highlights.Presses.EndPress(this, eventData))
                eventData.pointerClick = null;
        }

        public void OnPointerMove(PointerEventData eventData) => eventData.CancelDraggedTap(gameObject);

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && CanUnlock && !eventData.IsCanceledPress(_view.Highlights) &&
                !_view.Highlights.Presses.DeferClick(this, eventData))
                ApplyTap(_view.Highlights);
        }

        internal void ApplyTap(MenuHighlightGroup group)
        {
            if (!CanUnlock || _view.Highlights != group)
                return;
            double now = Time.unscaledTimeAsDouble;
            if (now - _lastTap > TapTimeout)
                _taps = 0;
            _lastTap = now;
            _taps++;
            if (_taps == RequiredTaps)
                Unlock();
            else if (_taps >= RequiredTaps - 2)
                _glint.Flash(_taps == RequiredTaps - 1);
        }

        private void Update()
        {
            if (!CanUnlock)
            {
                ResetGesture();
                return;
            }

            double now = Time.unscaledTimeAsDouble;
            if (_holding != null && (!_holding.added || !_holding.enabled ||
                !_holding.leftShoulder.isPressed || !_holding.rightShoulder.isPressed ||
                _holding.leftShoulder.wasReleasedThisFrame || _holding.rightShoulder.wasReleasedThisFrame))
                _holding = null;

            if (_holding == null)
            {
                // Require a new press on this page. Returning with both shoulders still down is inert.
                foreach (var pad in Gamepad.all)
                {
                    if (!pad.enabled || !pad.leftShoulder.isPressed || !pad.rightShoulder.isPressed ||
                        !(pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))
                        continue;
                    _holding = pad;
                    _started = now;
                    _pulses = 0;
                    break;
                }
                return;
            }

            double elapsed = now - _started;
            if (elapsed >= HoldDuration)
                Unlock();
            else if (elapsed >= HoldDuration - 2 + _pulses)
                _glint.Flash(++_pulses == 2);
        }

        private void Unlock()
        {
            Action open = _open;
            _open = null;
            open();
        }

        private void ResetGesture()
        {
            _view?.Highlights?.Presses.CancelPress(this);
            _taps = 0;
            _holding = null;
            if (_glint != null)
                _glint.enabled = false;
        }

        private void OnApplicationFocus(bool focused)
        {
            _focused = focused;
            if (!focused)
                ResetGesture();
        }

        private void OnApplicationPause(bool paused)
        {
            _paused = paused;
            if (paused)
                ResetGesture();
        }

        private void OnDisable() => ResetGesture();

        // A short tapered streak with a four-point glint, drawn in the logo's local coordinates.
        [RequireComponent(typeof(CanvasRenderer))]
        private sealed class SwordGlint : MaskableGraphic
        {
            private double _start;
            private bool _bright;

            internal void Flash(bool bright)
            {
                _start = Time.unscaledTimeAsDouble;
                _bright = bright;
                enabled = true;
                SetVerticesDirty();
            }

            private float Progress => (float)((Time.unscaledTimeAsDouble - _start) / 0.4);

            private void Update()
            {
                if (Progress >= 1)
                    enabled = false;
                else
                    SetVerticesDirty();
            }

            protected override void OnPopulateMesh(VertexHelper mesh)
            {
                mesh.Clear();
                float t = Mathf.Clamp01(Progress);
                float light = Mathf.Sin(t * Mathf.PI) * (_bright ? 1f : .75f);
                Rect bounds = rectTransform.rect;
                Vector2 center = bounds.center + new Vector2((t - .5f) * bounds.width * .76f, (t - .5f) * 44f);
                Vector2 axis = new Vector2(1, .15f).normalized;
                Vector2 normal = new(-axis.y, axis.x);
                Color tint = new Color(.62f, .95f, 1f, light);
                void Ray(Vector2 length, Vector2 width, Color color)
                {
                    int i = mesh.currentVertCount;
                    mesh.AddVert(center - width, color, Vector2.zero);
                    mesh.AddVert(center + width, color, Vector2.zero);
                    mesh.AddVert(center + length, Color.clear, Vector2.zero);
                    mesh.AddTriangle(i, i + 1, i + 2);
                }
                Ray(-axis * 125, normal * 4, tint);
                Ray(axis * 70, normal * 2, tint);
                Color core = new Color(1, 1, .9f, light);
                Ray(normal * 24, axis * 3, core);
                Ray(-normal * 24, axis * 3, core);
                Ray(axis * 38, normal * 2, core);
                Ray(-axis * 38, normal * 2, core);
            }
        }
    }
}
