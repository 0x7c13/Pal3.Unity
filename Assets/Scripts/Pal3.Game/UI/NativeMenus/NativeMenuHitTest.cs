// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using UnityEngine;

    // Native ring buttons and slanted tabs overlap in their transparent corners.
    internal sealed class NativeMenuHitTest : MonoBehaviour, ICanvasRaycastFilter
    {
        internal NativeMenuArt Art;
        internal Sprite Sprite;

        public bool IsRaycastLocationValid(Vector2 screenPoint, Camera eventCamera)
        {
            var transform = (RectTransform)this.transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(transform, screenPoint, eventCamera, out Vector2 point))
                return false;
            Rect rect = transform.rect;
            return Art.Hit(Sprite, new Vector2((point.x - rect.xMin) / rect.width, (point.y - rect.yMin) / rect.height));
        }
    }
}
