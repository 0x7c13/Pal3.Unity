// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using Engine.Services;
    using Input;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    internal sealed class FieldPortraitButton : Button, IPointerMoveHandler
    {
        private readonly PointerCapture _capture = new();
        private readonly ExclusivePressOrder _order = new();
        private Coroutine _hold;

        internal Action Held
        {
            get; set;
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !IsInteractable() ||
                !eventData.StartedOn(gameObject))
                return;
            var frame = eventData.Gesture();
            if (!_order.TryCapture(frame, new PointerTarget(gameObject), _capture.Owner.HasValue, eventData.pointerId))
                return;

            if (_capture.Owner is { } previous)
            {
                _order.RememberTap(Time.frameCount, previous);
                CancelHold();
            }

            base.OnPointerDown(eventData);
            _capture.Begin(eventData, frame, CancelHold);
            _hold = StartCoroutine(WaitForHold(frame.Key));
        }

        private IEnumerator WaitForHold((int Device, int Touch) contact)
        {
            yield return new WaitForSecondsRealtime(0.5f);
            _hold = null;
            // uGUI can deliver the first Move before Down, or omit it when
            // the finger returned to the portrait during the same update.
            if (contact.Touch != 0 && ServiceLocator.GetExisting<InputManager>()?.HasDraggedTouch(contact) == true)
            {
                CancelHold();
                yield break;
            }
            if (IsInteractable() && IsPressed())
                Held?.Invoke();
        }

        public void OnPointerMove(PointerEventData eventData)
        {
            if (_capture.Owns(eventData) && eventData.CancelDraggedTap(gameObject))
                CancelHold();
        }

        public override void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            bool pending = _order.TakeTap(Time.frameCount, eventData.PressId(), out _);
            bool owns = _capture.Owns(eventData);
            if ((!pending && !owns) || eventData.IsCanceledPress())
                eventData.pointerClick = null;
            if (!pending && owns)
            {
                _order.Released(eventData.Gesture());
                ReleaseHold(eventData);
            }
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            if (_capture.Owns(eventData))
                CancelHold();
        }

        internal void CancelHold()
        {
            if (_capture.Owner.HasValue)
                ReleaseHold(new PointerEventData(EventSystem.current));
        }

        private void ReleaseHold(PointerEventData eventData)
        {
            base.OnPointerUp(eventData);
            if (_hold != null)
                StopCoroutine(_hold);
            _hold = null;
            _capture.End();
        }

        protected override void OnDisable()
        {
            _order.CancelTaps();
            CancelHold();
            base.OnDisable();
        }
    }
}
