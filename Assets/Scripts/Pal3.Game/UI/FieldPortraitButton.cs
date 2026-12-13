// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    internal sealed class FieldPortraitButton : Button
    {
        private int? _pointer;
        private Coroutine _hold;

        internal Action Held
        {
            get; set;
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
            if (eventData.button != PointerEventData.InputButton.Left || !IsInteractable() || _pointer.HasValue)
                return;

            _pointer = eventData.pointerId;
            _hold = StartCoroutine(WaitForHold());
        }

        private IEnumerator WaitForHold()
        {
            yield return new WaitForSecondsRealtime(0.5f);
            _hold = null;
            if (IsInteractable() && IsPressed())
                Held?.Invoke();
        }

        public override void OnPointerUp(PointerEventData eventData)
        {
            base.OnPointerUp(eventData);
            if (_pointer == eventData.pointerId)
                CancelHold();
        }

        public override void OnPointerExit(PointerEventData eventData)
        {
            base.OnPointerExit(eventData);
            if (_pointer == eventData.pointerId)
                CancelHold();
        }

        internal void CancelHold()
        {
            if (_hold != null)
                StopCoroutine(_hold);
            _hold = null;
            _pointer = null;
        }

        protected override void OnDisable()
        {
            CancelHold();
            base.OnDisable();
        }
    }
}
