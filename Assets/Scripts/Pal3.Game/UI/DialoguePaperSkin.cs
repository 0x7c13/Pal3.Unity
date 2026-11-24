// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using Engine.Extensions;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class DialoguePaperSkin : IDisposable
    {
        internal const int InnerBorderInset = 8;
        internal static readonly Color Ink = new Color32(67, 55, 40, 255);

#if PAL3
        private static readonly Color Accent = new Color32(81, 134, 160, 255);
#elif PAL3A
        private static readonly Color Accent = new Color32(181, 115, 148, 255);
#endif

        private readonly Texture2D _texture;
        private readonly Sprite _sprite;

        internal DialoguePaperSkin()
        {
            const int size = 128;
            const int edge = 12;
            var random = new System.Random(73);
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int cornerX = Math.Min(x, size - 1 - x);
                    int cornerY = Math.Min(y, size - 1 - y);
                    int distance = Math.Min(cornerX, cornerY);
                    // Fine grain and faint horizontal fibres, with a trace of the theme color at the edge.
                    float grain = (float)random.NextDouble() * 5 - 2.5f + Mathf.Sin(y * 1.7f) * .65f;
                    float edgeWeight = Mathf.Max(0, 1 - distance / (float)edge);
                    float shade = edgeWeight * 5;
                    Color paper = new Color((238 + grain - shade) / 255,
                        (225 + grain - shade) / 255, (191 + grain - shade * 1.25f) / 255, .97f);
                    paper = Color.Lerp(paper, Accent, edgeWeight * .16f);
                    if (distance == 0)
                        paper = Accent;
                    else if (distance == InnerBorderInset - 1)
                        paper = Color.Lerp(paper, Accent, .75f);
                    else if (Math.Abs(cornerX - 4) + Math.Abs(cornerY - 4) == 2)
                        paper = Accent;
                    pixels[y * size + x] = paper;
                }
            }
            _texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Dialogue paper grain",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _texture.SetPixels32(pixels);
            _texture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            _sprite = Sprite.Create(_texture, new Rect(0, 0, size, size), Vector2.one * .5f,
                100, 0, SpriteMeshType.FullRect, Vector4.one * edge);
            _sprite.name = "Dialogue paper frame";
        }

        internal void Apply(Image image)
        {
            image.material = null;
            image.sprite = _sprite;
            image.type = Image.Type.Tiled;
            image.color = Color.white;
        }

        internal void Apply(Button button)
        {
            var image = button.GetComponent<Image>();
            Apply(image);
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            button.targetGraphic.CrossFadeColor(Color.white, 0, true, true);
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = Color.Lerp(Color.white, Accent, .16f),
                selectedColor = Color.Lerp(Color.white, Accent, .25f),
                pressedColor = Color.Lerp(Color.white, Accent, .4f),
                disabledColor = new Color32(183, 176, 158, 255),
                colorMultiplier = 1,
                fadeDuration = .08f,
            };
            var text = button.GetComponentInChildren<TextMeshProUGUI>();
            text.color = Ink;
            text.margin = Vector4.zero;
            text.alignment = TextAlignmentOptions.Midline;
        }

        public void Dispose()
        {
            _sprite.Destroy();
            _texture.Destroy();
        }
    }
}
