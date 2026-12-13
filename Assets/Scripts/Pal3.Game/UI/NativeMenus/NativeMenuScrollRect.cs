// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using UnityEngine;
    using UnityEngine.UI;

    // The native jewel is a fixed-size thumb, rather than a stretched page indicator.
    internal sealed class NativeMenuScrollRect : ScrollRect
    {
        internal float RowStep
        {
            get; set;
        }

        internal Action<bool> ArrowStepped
        {
            get; set;
        }

        protected override void LateUpdate()
        {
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
