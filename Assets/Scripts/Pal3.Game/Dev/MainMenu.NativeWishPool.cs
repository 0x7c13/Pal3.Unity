// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal void RenderWishPoolChoices(Action back, IEnumerable<(string Text, Action Select)> choices)
        {
            var rows = choices.ToArray();
            NativeBegin(NativeMenuPage.Dialog, "许愿池", back, navigation: false, darkBackdrop: false);
            const float buttonWidth = 176f;
            const float rowHeight = 48f;
            float height = rows.Length * rowHeight + 32f;
            var panel = new Rect((800f - buttonWidth) * .5f - 20f, (600f - height) * .5f, buttonWidth + 40f, height);
            NativePanel(panel);
            Button first = null;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var bounds = new Rect(panel.x + 20f, panel.y + 20f + i * rowHeight, buttonWidth, 40f);
                Button button = NativeButton(row.Text, bounds, row.Select);
                first ??= button;
            }
            NativeComplete(first);
        }
    }
}
#endif
