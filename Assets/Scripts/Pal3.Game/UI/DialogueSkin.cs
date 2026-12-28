// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using Engine.Core.Abstraction;
    using UnityEngine;
    using Object = UnityEngine.Object;

    internal sealed class DialogueSkin : IDisposable
    {
        internal static readonly Color TextColor = new Color32(245, 245, 239, 255);

        private readonly Dictionary<ISprite, (Sprite Sprite, Color Average)> _portraits = new();
        private Color? _average;

        internal int TintPreset { get; private set; } = 1;

        internal Color ShadeColor
        {
            get; private set;
        }

        internal Color NameColor
        {
            get; private set;
        }

        internal DialogueSkin() => RefreshPalette();

        internal Sprite UsePortrait(ISprite source)
        {
            PrunePortraits();
            if (!_portraits.TryGetValue(source, out var portrait))
            {
                var original = (Sprite)source.NativeObject;
                Rect region = original.rect;
                var texture = original.texture;
                int stride = texture.width;
                ReadOnlySpan<Color32> pixels = texture.isReadable && texture.format == TextureFormat.RGBA32
                    ? texture.GetPixelData<Color32>(0).AsSpan() : default;
                int left = (int)region.xMax, right = -1, bottom = (int)region.yMax, top = -1;
                Vector3 linear = Vector3.zero;
                float weight = 0;
                const int sampleStep = 2;
                for (int y = (int)region.yMin; y < region.yMax; y += sampleStep)
                {
                    for (int x = (int)region.xMin; x < region.xMax; x += sampleStep)
                    {
                        Color pixel;
                        if (!pixels.IsEmpty)
                            pixel = pixels[y * stride + x];
                        else
                        {
                            var sample = source.Texture.GetPixel(x, y);
                            pixel = new Color(sample.r, sample.g, sample.b, sample.a);
                        }
                        if (pixel.a <= 0)
                            continue;
                        Color color = pixel.linear;
                        linear += new Vector3(color.r, color.g, color.b) * pixel.a;
                        weight += pixel.a;
                        if (pixel.a <= .01f)
                            continue;
                        left = Mathf.Min(left, x);
                        right = Mathf.Max(right, x);
                        bottom = Mathf.Min(bottom, y);
                        top = Mathf.Max(top, y);
                    }
                }
                left = Mathf.Max((int)region.xMin, left - sampleStep);
                bottom = Mathf.Max((int)region.yMin, bottom - sampleStep);
                right = Mathf.Min((int)region.xMax - 1, right + sampleStep);
                top = Mathf.Min((int)region.yMax - 1, top + sampleStep);
                Rect crop = right < left ? region : new Rect(left, bottom, right - left + 1, top - bottom + 1);
                Sprite sprite = Sprite.Create(original.texture, crop, Vector2.one * .5f,
                    100, 0, SpriteMeshType.FullRect);
                Color average = weight > 0 ? new Color(linear.x / weight, linear.y / weight, linear.z / weight).gamma : Color.gray;
                portrait = (sprite, average);
                _portraits.Add(source, portrait);
            }
            _average = portrait.Average;
            RefreshPalette();
            return portrait.Sprite;
        }

        private void PrunePortraits()
        {
            List<ISprite> expired = null;
            foreach (var portrait in _portraits)
            {
                if (portrait.Key.IsNativeObjectDisposed || portrait.Key.Texture == null ||
                    portrait.Key.Texture.IsNativeObjectDisposed || portrait.Value.Sprite == null)
                    (expired ??= new List<ISprite>()).Add(portrait.Key);
            }

            if (expired == null)
                return;

            foreach (ISprite source in expired)
            {
                Object.Destroy(_portraits[source].Sprite);
                _portraits.Remove(source);
            }
        }

        internal void ClearPortrait()
        {
            _average = null;
            RefreshPalette();
        }

        internal void SetTintPreset(int preset)
        {
            TintPreset = preset;
            RefreshPalette();
        }

        private void RefreshPalette()
        {
#if PAL3
            Color shade = new Color32(10, 38, 45, 255);
            Color name = new Color32(176, 221, 224, 255);
            Color alternateShade = new Color32(24, 35, 63, 255);
            Color alternateName = new Color32(193, 211, 247, 255);
#elif PAL3A
            Color shade = new Color32(46, 24, 39, 255);
            Color name = new Color32(237, 195, 217, 255);
            Color alternateShade = new Color32(35, 25, 51, 255);
            Color alternateName = new Color32(220, 204, 239, 255);
#endif
            if ((TintPreset is 1 or 2) && _average is { } average)
            {
                Color.RGBToHSV(average, out float h, out float s, out _);
                Color portraitShade = Color.HSVToRGB(h, Mathf.Clamp(s, .18f, .48f), .19f);
                Color portraitName = Color.HSVToRGB(h, Mathf.Min(.26f, s * .65f), .93f);
                shade = TintPreset == 1 ? portraitShade : Color.Lerp(shade, portraitShade, .45f);
                name = TintPreset == 1 ? portraitName : Color.Lerp(name, portraitName, .65f);
            }
            else if (TintPreset == 3)
            {
                shade = alternateShade;
                name = alternateName;
            }
            ShadeColor = shade;
            NameColor = name;
        }

        public void Dispose()
        {
            foreach (var portrait in _portraits.Values)
                Object.Destroy(portrait.Sprite);
            _portraits.Clear();
        }
    }
}
