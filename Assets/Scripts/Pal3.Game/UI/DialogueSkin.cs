// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using Data;
    using Engine.Core.Abstraction;
    using NativeMenus;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    internal sealed class DialogueSkin : IDisposable
    {
        internal static readonly Color TextColor = new Color32(245, 245, 239, 255);
        private readonly Texture2D _gradientTexture;
        private readonly Texture2D _panelTexture;
        private readonly Sprite _gradient;
        private readonly Sprite _panel;
        private readonly Texture2D _outlineTexture;
        private readonly Sprite _outline;
        private readonly NativeMenuArt _art;
        internal readonly MenuHighlightGroup Choices = new(followMouseOnLayout: true);
        private Sprite _nativeButton;
        private readonly Dictionary<ISprite, (Sprite Sprite, Color Average)> _portraits = new();
        private readonly List<Image> _backgrounds = new();
        private readonly List<Image> _panels = new();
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

        internal DialogueSkin(GameResourceProvider resources)
        {
            _art = new NativeMenuArt(resources);
            var gradient = new Color[128 * 2];
            for (int y = 0; y < 128; y++)
            {
                float t = y / 127f;
                float alpha = t < .36f ? Mathf.Lerp(.96f, .76f, t / .36f) :
                    t < .72f ? Mathf.Lerp(.76f, .43f, (t - .36f) / .36f) :
                    Mathf.Lerp(.43f, 0, (t - .72f) / .28f);
                gradient[y * 2] = gradient[y * 2 + 1] = new Color(1, 1, 1, alpha);
            }
            _gradientTexture = Texture(2, 128, gradient, "Dialogue soft gradient");
            _gradient = Sprite.Create(_gradientTexture, new Rect(0, 0, 2, 128), Vector2.zero,
                100, 0, SpriteMeshType.FullRect);

            var pixels = new Color[32 * 32];
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    Vector2 q = new Vector2(Mathf.Abs(x + .5f - 16), Mathf.Abs(y + .5f - 16)) - Vector2.one * 10;
                    float distance = Vector2.Max(q, Vector2.zero).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0) - 6;
                    pixels[y * 32 + x] = new Color(1, 1, 1, Mathf.Clamp01(.5f - distance));
                }
            }
            _panelTexture = Texture(32, 32, pixels, "Dialogue choice surface");
            _panel = Sprite.Create(_panelTexture, new Rect(0, 0, 32, 32), Vector2.one * .5f,
                100, 0, SpriteMeshType.FullRect, Vector4.one * 8);
            var outline = new Color[pixels.Length];
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    Vector2 q = new Vector2(Mathf.Abs(x + .5f - 16), Mathf.Abs(y + .5f - 16)) - Vector2.one * 10;
                    float distance = Vector2.Max(q, Vector2.zero).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0) - 6;
                    outline[y * 32 + x] = new Color(1, 1, 1, pixels[y * 32 + x].a * Mathf.Clamp01(distance + 2));
                }
            }
            _outlineTexture = Texture(32, 32, outline, "Dialogue choice rim");
            _outline = Sprite.Create(_outlineTexture, new Rect(0, 0, 32, 32), Vector2.one * .5f,
                100, 0, SpriteMeshType.FullRect, Vector4.one * 8);
            RefreshPalette();
        }

        internal Sprite GetTimedDialogueFrame() => _art.Get(@"ui\scene\timebk.tga", crop: new Rect(0, 0, 134, 32));

        // UIRoleDialog's 134x32 frame has a 122x11 fill rect after UIProgressBar's
        // default radius (2), left/right radius (4), and top/bottom radius (9).
        // UIRenderQuad samples only that rect, excluding the power-of-two padding.
        internal Sprite GetTimedDialogueProgress() => _art.Get(@"ui\scene\timep.tga", crop: new Rect(0, 0, 122, 11));

#if PAL3
        // ui\flex\dlg0-8.tga are the corners, edges and center of the original window.
        internal void ApplyOriginalFrame(RectTransform root)
        {
            NativeMenuSkin.Frame(root, _art, 64, @"ui\flex\dlg");
            root.GetComponent<Image>().raycastTarget = false;
        }

        // Replaces the time bar on the lower rim while there is no time limit.
        internal Sprite GetClosedTimeBar() => _art.Get(@"ui\scene\timeclose.tga", crop: new Rect(0, 0, 134, 32));
#elif PAL3A
        internal void ApplyOriginalFrame(RectTransform root)
        {
            var window = root.gameObject.AddComponent<DialogueWindowGraphic>();
            window.raycastTarget = false;
            window.SetArt(_art.Get(@"ui\flex\dlg.tga"), _art.Get(@"ui\flex\dlg1024.tga"));
        }
#endif

        internal Sprite GetPageArrow(int frame) => _art.Get(frame == 0 ? @"ui\scene\page0.tga" : @"ui\scene\page1.tga");

        private static Texture2D Texture(int width, int height, Color[] pixels, string name)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        internal Sprite UsePortrait(ISprite source)
        {
            PrunePortraits();
            if (!_portraits.TryGetValue(source, out var portrait))
            {
                var original = (Sprite)source.NativeObject;
                Rect region = original.rect;
                int left = (int)region.xMax, right = -1, bottom = (int)region.yMax, top = -1;
                Vector3 linear = Vector3.zero;
                float weight = 0;
                const int sampleStep = 2;
                for (int y = (int)region.yMin; y < region.yMax; y += sampleStep)
                {
                    for (int x = (int)region.xMin; x < region.xMax; x += sampleStep)
                    {
                        var pixel = source.Texture.GetPixel(x, y);
                        if (pixel.a <= 0)
                            continue;
                        Color color = new Color(pixel.r, pixel.g, pixel.b).linear;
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
            _backgrounds.RemoveAll(image => image == null);
            _panels.RemoveAll(image => image == null);
            foreach (Image image in _backgrounds)
                image.color = shade;
            foreach (Image image in _panels)
                image.color = new Color(shade.r, shade.g, shade.b, .86f);
        }

        internal void ApplyDialogue(Image image)
        {
            image.material = null;
            image.sprite = _gradient;
            image.type = Image.Type.Simple;
            image.color = ShadeColor;
            image.raycastTarget = false;
            _backgrounds.Add(image);
        }

        internal void ApplyPanel(Image image)
        {
            image.material = null;
            image.sprite = _panel;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = .6f;
            image.color = new Color(ShadeColor.r, ShadeColor.g, ShadeColor.b, .86f);
            _panels.Add(image);
        }

        // Leaves an invisible image that later palette changes do not tint.
        internal void Clear(Image image)
        {
            _backgrounds.Remove(image);
            _panels.Remove(image);
            image.material = null;
            image.sprite = null;
            image.color = Color.clear;
        }

        internal void Apply(Button button, bool original)
        {
            if (original)
                ApplyOriginalChoice(button);
            else
                ApplyChoice(button);
        }

        private void ApplyOriginalChoice(Button button)
        {
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            Image image = button.GetComponent<Image>();
            image.material = null;
            image.sprite = null;
            image.color = Color.clear;
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            Image focus = CreateChoiceImage("Selected rim", button.transform);
            focus.sprite = _art.Get(@"ui\scene\SelPic.tga");
            focus.type = Image.Type.Simple;
            focus.color = focus.sprite != null ? Color.white : new Color32(255, 224, 128, 96);
            label.color = TextColor;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.margin = Vector4.zero;
            label.transform.SetAsLastSibling();
            MenuHighlight.Attach(button, Choices, lit => focus.enabled = lit);
        }

        private void ApplyChoice(Button button)
        {
            LoadNativeChoice();
            bool native = _nativeButton != null;
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            Image image = button.GetComponent<Image>();
            image.material = null;
            image.sprite = native ? _nativeButton : _panel;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = .65f;
            image.color = Color.white;
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            Color surface = native ? Color.white : new Color32(30, 38, 39, 255);
            Color hover = native ? new Color(1, .95f, .80f) : new Color32(66, 77, 77, 255);
            button.colors = new ColorBlock
            {
                normalColor = surface,
                highlightedColor = hover,
                selectedColor = hover,
                pressedColor = native ? new Color(.75f, .82f, .72f) : surface,
                disabledColor = new Color(.35f, .35f, .35f, .8f),
                colorMultiplier = 1,
                fadeDuration = .08f,
            };
            var shadow = image.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0, 0, 0, .55f);
            shadow.effectDistance = new Vector2(0, -3);
            Image focus = CreateChoiceImage("Selected rim", button.transform);
            focus.sprite = _outline;
            focus.pixelsPerUnitMultiplier = 1.2f;
            focus.color = new Color32(255, 224, 128, 255);
            label.color = native ? NativeMenuView.DarkTextColor : TextColor;
            label.alignment = TextAlignmentOptions.Midline;
            label.margin = Vector4.zero;
            label.transform.SetAsLastSibling();
            MenuHighlight.Attach(button, Choices, lit => focus.enabled = lit);
        }

        private static Image CreateChoiceImage(string name, Transform parent)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent, false);
            image.gameObject.layer = parent.gameObject.layer;
            image.rectTransform.anchorMin = Vector2.zero;
            image.rectTransform.anchorMax = Vector2.one;
            image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
            image.type = Image.Type.Sliced;
            image.raycastTarget = false;
            return image;
        }

        private void LoadNativeChoice()
        {
            if (_nativeButton != null)
                return;
#if PAL3
            _nativeButton = _art.Get("SubGame/HockShop/Control/rawbtn0.tga", 8);
#elif PAL3A
            _nativeButton = _art.Get("ui/subgame/hockshop/control/rawbtn0.tga", 8);
#endif
        }

        public void Dispose()
        {
            foreach (var portrait in _portraits.Values)
                Object.Destroy(portrait.Sprite);
            _portraits.Clear();
            Object.Destroy(_gradient);
            Object.Destroy(_panel);
            Object.Destroy(_gradientTexture);
            Object.Destroy(_panelTexture);
            Object.Destroy(_outline);
            Object.Destroy(_outlineTexture);
            _art.Dispose();
        }
    }
}
