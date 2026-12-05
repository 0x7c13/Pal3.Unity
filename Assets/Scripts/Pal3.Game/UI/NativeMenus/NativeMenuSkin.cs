// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    internal static class NativeMenuSkin
    {
        private sealed class FlexFrameLayout : UIBehaviour
        {
            private RectTransform _root;
            private float _edge;
            private Image _body;
            private Image[] _parts;
            private bool _hasBorders;

            internal void Configure(RectTransform root, float edge, Image body, Image[] parts, bool hasBorders)
            {
                _root = root;
                _edge = Mathf.Max(0f, edge);
                _body = body;
                _parts = parts;
                _hasBorders = hasBorders;
                Refresh();
            }

            protected override void OnEnable()
            {
                base.OnEnable();
                Refresh();
            }

            protected override void OnRectTransformDimensionsChange()
            {
                base.OnRectTransformDimensionsChange();
                Refresh();
            }

            internal void Refresh()
            {
                if (_root == null || _body == null || _parts == null || _parts.Length != 8)
                {
                    return;
                }

                Rect rect = _root.rect;
                float width = rect.width;
                float height = rect.height;

                if (!_hasBorders)
                {
                    SetStretch(_body.rectTransform, Vector2.zero, Vector2.zero);
                    _body.enabled = true;
                    for (int i = 0; i < _parts.Length; i++)
                    {
                        _parts[i].enabled = false;
                    }

                    return;
                }

                float w = width > 0f ? Mathf.Min(_edge, width * 0.5f) : _edge;
                float h = height > 0f ? Mathf.Min(_edge, height * 0.5f) : _edge;
                bool hasHorizontalMiddle = width <= 0f || width > w * 2f + 0.001f;
                bool hasVerticalMiddle = height <= 0f || height > h * 2f + 0.001f;

                SetPart(0, Vector2.up, Vector2.up, new Vector2(0f, -h), new Vector2(w, 0f), w > 0f && h > 0f);
                SetPart(1, Vector2.zero, Vector2.zero, Vector2.zero, new Vector2(w, h), w > 0f && h > 0f);
                SetPart(2, Vector2.right, Vector2.right, new Vector2(-w, 0f), new Vector2(0f, h), w > 0f && h > 0f);
                SetPart(3, Vector2.one, Vector2.one, new Vector2(-w, -h), Vector2.zero, w > 0f && h > 0f);
                SetPart(4, Vector2.zero, Vector2.up, new Vector2(0f, h), new Vector2(w, -h), w > 0f && hasVerticalMiddle);
                SetPart(5, Vector2.zero, Vector2.right, new Vector2(w, 0f), new Vector2(-w, h), h > 0f && hasHorizontalMiddle);
                SetPart(6, Vector2.right, Vector2.one, new Vector2(-w, h), new Vector2(0f, -h), w > 0f && hasVerticalMiddle);
                SetPart(7, Vector2.up, Vector2.one, new Vector2(w, -h), new Vector2(-w, 0f), h > 0f && hasHorizontalMiddle);

                SetStretch(_body.rectTransform, new Vector2(w, h), new Vector2(-w, -h));
                _body.enabled = hasHorizontalMiddle && hasVerticalMiddle;
            }

            private void SetPart(int index, Vector2 minimum, Vector2 maximum, Vector2 low, Vector2 high, bool visible)
            {
                Image image = _parts[index];
                RectTransform rect = image.rectTransform;
                rect.anchorMin = minimum;
                rect.anchorMax = maximum;
                rect.offsetMin = low;
                rect.offsetMax = high;
                image.enabled = visible && image.sprite != null;
            }

            private static void SetStretch(RectTransform rect, Vector2 low, Vector2 high)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = low;
                rect.offsetMax = high;
            }
        }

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
            Image bodyImage = body.GetComponent<Image>();
            Sprite centerSprite = art?.Get(frame + "8.tga");
            bodyImage.sprite = centerSprite;
            bodyImage.color = centerSprite != null ? Color.white : PanelColor;
            bodyImage.raycastTarget = false;

            var parts = new Image[8];
            bool hasBorders = false;
            for (int index = 0; index < parts.Length; index++)
            {
                var rect = new GameObject("Frame " + index, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
                rect.gameObject.layer = root.gameObject.layer;
                rect.SetParent(root, false);
                Image image = rect.GetComponent<Image>();
                Sprite sprite = art?.Get(frame + index + ".tga");
                image.sprite = sprite;
                image.color = sprite != null ? Color.white : Color.clear;
                image.raycastTarget = false;
                parts[index] = image;
                if (sprite != null)
                {
                    hasBorders = true;
                }
            }

            FlexFrameLayout layout = root.GetComponent<FlexFrameLayout>() ?? root.gameObject.AddComponent<FlexFrameLayout>();
            layout.Configure(root, edge, bodyImage, parts, hasBorders);
        }
    }
}
