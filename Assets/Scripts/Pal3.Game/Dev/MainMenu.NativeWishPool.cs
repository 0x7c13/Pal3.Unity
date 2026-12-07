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
    using System.Text;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal void RenderWishPoolChoices(Action back, IEnumerable<(string Text, Action Select)> choices)
        {
            var rows = choices.ToArray();
            NativeBegin(NativeMenuPage.Dialog, "许愿池", back, navigation: false, darkBackdrop: false);
            // UIRoleSelect uses a centered Note frame, 20-pixel rows and SelPic selection.
            float width = rows.Max(row => Encoding.GetEncoding(_partyResources.Codepage).GetByteCount(row.Text)) * 10f + 60f;
            float height = rows.Length * 20f + 40f;
            var panel = new Rect((800f - width) * .5f, (600f - height) * .5f, width, height);
            NativePanel(panel);
            Button first = null;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var button = NativeButton(row.Text, new Rect(panel.x + 20, panel.y + 20 + i * 20, width - 40, 20), row.Select);
                var image = button.GetComponent<Image>();
                image.sprite = _nativeView.Art.Get(@"ui\scene\SelPic.tga");
                image.type = Image.Type.Simple;
                button.colors = new ColorBlock
                {
                    normalColor = Color.clear,
                    highlightedColor = Color.white,
                    selectedColor = Color.white,
                    pressedColor = new Color(.8f, .9f, 1f),
                    disabledColor = Color.clear,
                    colorMultiplier = 1f,
                    fadeDuration = .08f,
                };
                var text = button.GetComponentInChildren<TextMeshProUGUI>();
                text.fontSize = 20;
                // Native rows are as tall as the bitmap font. TMP's line metrics
                // are taller, so allow glyphs to render without truncating the row.
                text.overflowMode = TextOverflowModes.Overflow;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.color = new Color32(250, 250, 255, 255);
                text.alignment = TextAlignmentOptions.MidlineLeft;
                first ??= button;
            }
            NativeComplete(first);
        }
    }
}
#endif
