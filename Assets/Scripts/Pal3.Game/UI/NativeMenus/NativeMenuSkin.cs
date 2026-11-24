// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    internal static class NativeMenuSkin
    {
#if PAL3
        internal static readonly Color PanelColor = new Color32(16, 47, 48, 238);
        private const string ButtonArt = @"SubGame\HockShop\Control\rawbtn0.tga";
#elif PAL3A
        internal static readonly Color PanelColor = new Color32(28, 39, 61, 238);
        private const string ButtonArt = @"ui\subgame\hockshop\control\rawbtn0.tga";
#endif

        internal static void ApplyButton(Button button, NativeMenuArt art)
        {
            var image = button.GetComponent<Image>();
            Sprite frame = art.Get(ButtonArt, 8);
            image.sprite = frame;
            image.type = Image.Type.Sliced;
            image.color = Color.white;
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(1, 1, .78f),
                selectedColor = new Color(1, 1, .78f),
                pressedColor = new Color(.75f, .9f, .88f),
                disabledColor = new Color(.65f, .65f, .65f),
                colorMultiplier = 1,
                fadeDuration = .08f,
            };
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null)
            {
                label.color = NativeMenuView.DarkTextColor;
                label.margin = new Vector4(8, 3, 8, 3);
                label.alignment = TextAlignmentOptions.Midline;
                label.overflowMode = TextOverflowModes.Truncate;
            }
        }

        internal static void Frame(RectTransform root, NativeMenuArt art, float edge = 18, string frame = @"ui\flex\Note")
        {
            var fill = root.GetComponent<Image>() ?? root.gameObject.AddComponent<Image>();
            fill.color = Color.clear;
            var body = new GameObject("Panel fill", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            body.gameObject.layer = root.gameObject.layer;
            body.SetParent(root, false);
            body.anchorMin = Vector2.zero;
            body.anchorMax = Vector2.one;
            body.offsetMin = Vector2.one * 2;
            body.offsetMax = -body.offsetMin;
            body.GetComponent<Image>().color = PanelColor;
            body.GetComponent<Image>().raycastTarget = false;

            void Part(int index, Vector2 minimum, Vector2 maximum, Vector2 low, Vector2 high)
            {
                var rect = new GameObject("Frame " + index, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
                rect.gameObject.layer = root.gameObject.layer;
                rect.SetParent(root, false);
                rect.anchorMin = minimum;
                rect.anchorMax = maximum;
                rect.offsetMin = low;
                rect.offsetMax = high;
                var image = rect.GetComponent<Image>();
                image.sprite = art.Frame(frame + index + ".tga");
                image.raycastTarget = false;
            }

            Part(0, Vector2.up, Vector2.up, new Vector2(0, -edge), new Vector2(edge, 0));
            Part(1, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(edge, edge));
            Part(2, Vector2.right, Vector2.right, new Vector2(-edge, 0), new Vector2(0, edge));
            Part(3, Vector2.one, Vector2.one, new Vector2(-edge, -edge), Vector2.zero);
            Part(4, Vector2.zero, Vector2.up, new Vector2(0, edge), new Vector2(edge, -edge));
            Part(5, Vector2.zero, Vector2.right, new Vector2(edge, 0), new Vector2(-edge, edge));
            Part(6, Vector2.right, Vector2.one, new Vector2(-edge, edge), new Vector2(0, -edge));
            Part(7, Vector2.up, Vector2.one, new Vector2(edge, -edge), new Vector2(-edge, 0));
        }
    }
}
