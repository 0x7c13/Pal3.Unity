// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using NativeMenus;
    using UnityEngine;
    using Object = UnityEngine.Object;

    internal sealed class FloatingJoystickSkin : IDisposable
    {
        private const int RingSize = 256;
        private const float RingRadius = 118f;
        internal const float RadiusToWidth = RingRadius / RingSize;

        private readonly List<Sprite> _sprites = new();

        internal Sprite Ring
        {
            get;
        }

        internal Sprite Glow
        {
            get;
        }

        internal Sprite Trail
        {
            get;
        }

        internal Sprite Knob
        {
            get;
        }

#if PAL3
        internal Color Accent => new Color32(133, 218, 212, 255);
#elif PAL3A
        internal Color Accent => new Color32(237, 186, 216, 255);
#endif

        internal FloatingJoystickSkin(NativeMenuArt art)
        {
            Ring = Create("Floating jade ring", RingSize, RingSize, (x, y) =>
            {
                Vector2 p = new Vector2(x + .5f, y + .5f) - Vector2.one * (RingSize * .5f);
                float radius = p.magnitude;
                float outer = Mathf.Clamp01(1.6f - Mathf.Abs(radius - RingRadius)) * .72f;
                float inner = Mathf.Clamp01(1f - Mathf.Abs(radius - (RingRadius - 9))) * .18f;
                float glow = Mathf.Exp(-Mathf.Pow((radius - RingRadius) / 5f, 2)) * .08f;
                float tick = Mathf.Clamp01(1.2f - Mathf.Min(Mathf.Abs(p.x), Mathf.Abs(p.y))) *
                    Mathf.Clamp01(1f - Mathf.Abs(radius - (RingRadius - 2)) / 5f) * .9f;
                float origin = Mathf.Clamp01(3f - Mathf.Abs(p.x) - Mathf.Abs(p.y)) * .45f;
                float sheen = Mathf.Clamp01((p.y - p.x) / 230f + .25f);
                Color color = Color.Lerp(Accent, new Color32(243, 223, 171, 255),
                    tick > .1f || origin > .1f ? .8f : sheen * .35f);
                color.a = Mathf.Max(Mathf.Max(outer, inner), Mathf.Max(glow, Mathf.Max(tick, origin)));
                return color;
            });
            Glow = Create("Floating jade glow", 64, 64, (x, y) =>
            {
                float radius = Vector2.Distance(new Vector2(x + .5f, y + .5f), Vector2.one * 32) / 32;
                Color color = Accent;
                color.a = Mathf.Pow(Mathf.Clamp01(1f - radius), 2) * .65f;
                return color;
            });
            Trail = Create("Floating jade direction", 4, 64, (x, y) =>
            {
                Color color = Accent;
                color.a = Mathf.Clamp01(1f - Mathf.Abs(x + .5f - 2) / 2) *
                    Mathf.Sin((y + .5f) / 64 * Mathf.PI) * .42f;
                return color;
            });
            Knob = art.Get("ui/GameMainUI/Communal/Scroll/scrollbar0.tga", 1) ?? Glow;
        }

        private Sprite Create(string name, int width, int height, Func<int, int, Color> pixel)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = pixel(x, y);
            }
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, width, height), Vector2.one * .5f,
                100, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            _sprites.Add(sprite);
            return sprite;
        }

        public void Dispose()
        {
            foreach (Sprite sprite in _sprites)
            {
                Object.Destroy(sprite.texture);
                Object.Destroy(sprite);
            }
            _sprites.Clear();
        }
    }
}
