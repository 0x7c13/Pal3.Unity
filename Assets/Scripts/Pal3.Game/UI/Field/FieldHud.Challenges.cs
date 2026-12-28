// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Field
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class FieldHud
    {
        private readonly List<Label> _counts = new();
        private int _shown;

        internal void BeginCounts() => _shown = 0;

        internal void Count(Vector2 screen, uint count)
        {
            if (_shown == _counts.Count)
            {
                var label = Caption(_root, "", new Rect(0, 0, 40, 40), 25);
                label.SendToBack();
                label.style.backgroundColor = Ink;
                label.style.color = (Color)new Color32(153, 235, 255, 255);
                _counts.Add(label);
            }
            var badge = _counts[_shown++];
            if (badge.userData is not uint value || value != count)
            {
                badge.text = count.ToString();
                badge.userData = count;
            }
            badge.style.display = DisplayStyle.Flex;
            badge.style.translate = new Translate(
                Mathf.Clamp(screen.x / Unit - 20, _safe.xMin / Unit, _safe.xMax / Unit - 40),
                Mathf.Max(Screen.height - _safe.yMax, Screen.height - screen.y - 40 * Unit) / Unit);
        }

        internal void EndCounts()
        {
            for (int i = _shown; i < _counts.Count; i++)
                _counts[i].style.display = DisplayStyle.None;
        }
    }
}
#endif
