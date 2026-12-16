// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    // The native jewel is a fixed-size thumb, rather than a stretched page indicator.
    internal sealed class NativeMenuScrollRect : ScrollRect, IMenuPressSurface
    {
        internal MenuHighlightGroup Highlights;
        internal Func<bool> CanAcceptInput;

        internal float RowStep
        {
            get; set;
        }

        internal Action<bool> ArrowStepped
        {
            get; set;
        }

        bool IMenuPressSurface.CanTakePress(MenuHighlightGroup group) =>
            isActiveAndEnabled && Highlights == group && CanAcceptInput();

        public override void OnInitializePotentialDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            if (!Highlights.Presses.PrepareDrag(this, eventData))
            {
                // An earlier tap can already be complete even though it
                // cannot start a new drag on the list.
                if (!CanAcceptInput())
                    eventData.eligibleForClick = false;
                eventData.pointerDrag = null;
                return;
            }
            base.OnInitializePotentialDrag(eventData);
        }

        public override void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !Highlights.Presses.CanBeginDrag(this, eventData) ||
                !IsActive() || !CanAcceptInput())
                return;
            if (Highlights.Presses.BeginPress(this, eventData, CancelDrag))
                base.OnBeginDrag(eventData);
        }

        public override void OnDrag(PointerEventData eventData)
        {
            if (Highlights.Presses.CanDrag(this, eventData) && CanAcceptInput())
                base.OnDrag(eventData);
        }

        public override void OnEndDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !Highlights.Presses.EndPress(this, eventData))
                return;
            FinishDrag(eventData);
            if (eventData.IsCanceledPress(tap: false) || !CanAcceptInput())
                StopMovement();
        }

        private void FinishDrag(PointerEventData data)
        {
            base.OnEndDrag(data);
            if (TryGetComponent(out NativeMenuAutoScroll autoScroll))
                autoScroll.NotifyManualInteraction();
        }

        private void CancelDrag()
        {
            FinishDrag(new PointerEventData(EventSystem.current));
            StopMovement();
        }

        public override void OnScroll(PointerEventData eventData)
        {
            if (!CanAcceptInput())
                return;
            Highlights.Presses.CancelPress(this);
            base.OnScroll(eventData);
        }

        protected override void OnDisable()
        {
            Highlights?.Presses.CancelPress(this);
            base.OnDisable();
        }

        protected override void LateUpdate()
        {
            if (Highlights.Presses.IsPressed(this) && !CanAcceptInput())
                Highlights.Presses.CancelPress(this);
            base.LateUpdate();
            FitThumb();
        }

        public override void Rebuild(CanvasUpdate executing)
        {
            base.Rebuild(executing);
            FitThumb();
        }

        private void FitThumb()
        {
            if (verticalScrollbar == null)
                return;
            float height = ((RectTransform)verticalScrollbar.transform).rect.height;
            if (height > 0)
                verticalScrollbar.size = Mathf.Min(1, 28 / height);
        }
    }
}
