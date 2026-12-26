// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.NativeMenus
{
    using System;
    using System.Collections.Generic;
    using Input;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;

    internal partial class NativeMenuView
    {
        private const string ScrollbarPrefix = "ui/GameMainUI/Communal/Scroll/scrollbar";
        private const float ScrollbarWidth = 22f;
        private const float FocusBorderThickness = 2f;

        private static readonly string[] TextButtonArtPaths =
        {
            "SubGame/HockShop/Control/rawbtn0.tga",
            "ui/subgame/hockshop/control/rawbtn0.tga",
        };

        private static readonly string[] GenericButtonArtPaths =
        {
            "ui/flex/Bar.tga",
            "ui/Flex/Bar.tga",
            "ui/GameMainUI/Communal/Bar.tga",
            "ui/assistant/Communal/ListBoxSelPic.tga",
        };

        private static readonly string[] SliderTrackArtPaths =
        {
            "ui/GameMainUI/Communal/Bar.tga",
            "ui/flex/Bar.tga",
            "ui/Flex/Bar.tga",
        };

        private static readonly string[] SliderFillArtPaths =
        {
            "ui/GameMainUI/Communal/Q_BarProgress.tga",
            "ui/GameMainUI/Communal/J_BarProgress.tga",
            "ui/GameMainUI/Communal/S_BarProgress.tga",
            "ui/flex/Bar.tga",
            "ui/Flex/Bar.tga",
        };

        private static readonly Color FocusFrameColor = new Color32(255, 224, 128, 235);
        private static readonly Color DisabledSpriteTint = new(0.55f, 0.55f, 0.55f, 0.85f);
        private static readonly Color DisabledPaperTextColor = new Color32(20, 35, 27, 255);
        private static readonly Color DisabledTextColor = new Color32(158, 148, 126, 220);
        private static readonly Color FallbackControlColor = new(0.18f, 0.14f, 0.09f, 0.88f);
        private static readonly Color FallbackTrackColor = new(0.10f, 0.08f, 0.06f, 0.90f);
        private static readonly Color FallbackFillColor = new Color32(226, 186, 98, 255);

        private readonly HashSet<ScrollRect> _alwaysShowScrollbarTracks = new();

        internal RectTransform Rect(string name, Rect bounds, Transform parent = null)
        {
            Transform container = parent ?? Content ?? Viewport;
            GameObject go = new(string.IsNullOrEmpty(name) ? "Rect" : name, typeof(RectTransform));
            if (container != null)
            {
                go.layer = container.gameObject.layer;
            }

            RectTransform rect = (RectTransform)go.transform;
            rect.SetParent(container, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(bounds.width, bounds.height);
            rect.anchoredPosition = new Vector2(bounds.x, -bounds.y);
            return rect;
        }

        internal RawImage Screenshot(byte[] bytes, Rect bounds, Transform parent)
        {
            if (bytes == null)
                return null;
            if (!_pageImages.TryGetValue(bytes, out Texture2D texture))
            {
                if (!_previousImages.Remove(bytes, out texture))
                    texture = SaveScreenshot.Decode(bytes);
                if (texture == null)
                    return null;
                _pageImages.Add(bytes, texture);
            }
            RawImage image = Rect("SaveScreenshot", bounds, parent).gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.uvRect = SaveScreenshot.CenterCrop(texture, bounds.width, bounds.height);
            image.raycastTarget = false;
            return image;
        }

        internal Image Picture(string path, Rect bounds, Transform parent = null, bool sliced = false, Rect? crop = null, bool trim = false)
        {
            Sprite sprite = Art?.Get(path, sliced ? 12 : trim ? 1 : 0, crop);
            if (sprite == null)
            {
                return null;
            }

            float width = bounds.width > 0f ? bounds.width : sprite.rect.width;
            float height = bounds.height > 0f ? bounds.height : sprite.rect.height;
            RectTransform rect = Rect(GetAssetName(path, "Picture"), new Rect(bounds.x, bounds.y, width, height), parent);

            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = sliced && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return image;
        }

        internal TextMeshProUGUI Text(
            string name,
            string text,
            Rect bounds,
            int size = 18,
            Color? color = null,
            Transform parent = null)
        {
            RectTransform rect = Rect(string.IsNullOrEmpty(name) ? "Text" : name, bounds, parent);
            TextMeshProUGUI label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (_font != null)
            {
                label.font = _font;
            }

            label.text = text ?? string.Empty;
            label.fontSize = size;
            label.enableAutoSizing = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.color = color ?? DefaultTextColor;
            label.overflowMode = TextOverflowModes.Truncate;
            label.raycastTarget = false;
            return label;
        }

        internal NativeMenuLoadingIndicator LoadingIndicator(
            string name,
            Rect bounds,
            string initialMessage = null,
            Transform parent = null)
        {
            RectTransform root = Rect(string.IsNullOrEmpty(name) ? "LoadingIndicator" : name, bounds, parent);

            float spinnerSize = Mathf.Clamp(bounds.height - 10f, 18f, 26f);
            float spinnerCenterX = 6f + spinnerSize * 0.5f;
            float spinnerCenterY = bounds.height * 0.5f;

            GameObject pivotGo = new("SpinnerPivot", typeof(RectTransform));
            pivotGo.layer = root.gameObject.layer;
            RectTransform pivot = (RectTransform)pivotGo.transform;
            pivot.SetParent(root, false);
            pivot.anchorMin = new Vector2(0f, 1f);
            pivot.anchorMax = new Vector2(0f, 1f);
            pivot.pivot = new Vector2(0.5f, 0.5f);
            pivot.sizeDelta = new Vector2(spinnerSize, spinnerSize);
            pivot.anchoredPosition = new Vector2(spinnerCenterX, -spinnerCenterY);

            const int spokeCount = 8;
            float radius = spinnerSize * 0.35f;
            Vector2 spokeSize = new(Mathf.Max(2.5f, spinnerSize * 0.14f), Mathf.Max(5f, spinnerSize * 0.27f));
            for (int i = 0; i < spokeCount; i++)
            {
                GameObject spokeGo = new("Spoke" + i, typeof(RectTransform));
                spokeGo.layer = root.gameObject.layer;
                RectTransform spokeRect = (RectTransform)spokeGo.transform;
                spokeRect.SetParent(pivot, false);
                spokeRect.anchorMin = new Vector2(0.5f, 0.5f);
                spokeRect.anchorMax = new Vector2(0.5f, 0.5f);
                spokeRect.pivot = new Vector2(0.5f, 0.5f);
                spokeRect.sizeDelta = spokeSize;

                float degrees = i * (360f / spokeCount);
                float radians = degrees * Mathf.Deg2Rad;
                spokeRect.anchoredPosition = new Vector2(-Mathf.Sin(radians) * radius, Mathf.Cos(radians) * radius);
                spokeRect.localEulerAngles = new Vector3(0f, 0f, degrees);

                Image spokeImage = spokeGo.AddComponent<Image>();
                float alpha = Mathf.Lerp(1f, 0.18f, i / (float)(spokeCount - 1));
                spokeImage.color = new Color(DefaultTextColor.r, DefaultTextColor.g, DefaultTextColor.b, alpha);
                spokeImage.raycastTarget = false;
            }

            float textLeft = spinnerCenterX + spinnerSize * 0.5f + 10f;
            float textWidth = Mathf.Max(0f, bounds.width - textLeft - 4f);
            TextMeshProUGUI statusLabel = Text(
                "Status",
                initialMessage ?? string.Empty,
                new Rect(textLeft, 0f, textWidth, bounds.height),
                19,
                DefaultTextColor,
                root);
            statusLabel.alignment = TextAlignmentOptions.MidlineLeft;
            statusLabel.textWrappingMode = TextWrappingModes.NoWrap;
            statusLabel.overflowMode = TextOverflowModes.Truncate;

            NativeMenuLoadingIndicator indicator = root.gameObject.AddComponent<NativeMenuLoadingIndicator>();
            indicator.Initialize(pivot, statusLabel);
            if (string.IsNullOrEmpty(initialMessage))
            {
                indicator.Hide();
            }
            else
            {
                indicator.Show(initialMessage);
            }

            return indicator;
        }

        internal Button Button(
            string label,
            Rect bounds,
            Action clicked,
            string artPrefix = null,
            bool enabled = true,
            Transform parent = null)
        {
            bool explicitArt = !string.IsNullOrEmpty(artPrefix);
            bool singleAsset = explicitArt && IsSingleTexturePath(artPrefix);
            bool genericFrame = !explicitArt || IsGenericFrameArt(artPrefix);

            Sprite normal = null;
            Sprite hover = null;
            Sprite pressed = null;
            Sprite disabled = null;
            bool sliced = false;

            if (singleAsset)
            {
                int border = genericFrame ? 10 : 0;
                normal = Art?.Get(artPrefix, border);
                sliced = border > 0 && normal != null && normal.border != Vector4.zero;
            }
            else if (explicitArt)
            {
                normal = Art?.Get(artPrefix + "0.tga");
                hover = Art?.Get(artPrefix + "1.tga");
                pressed = Art?.Get(artPrefix + "2.tga");
                disabled = TryGetDisabledArt(artPrefix);
            }

            bool fellBackToGeneric = false;
            if (normal == null)
            {
                normal = TryGetArt(8, TextButtonArtPaths) ?? TryGetArt(10, GenericButtonArtPaths);
                sliced = normal != null && normal.border != Vector4.zero;
                fellBackToGeneric = true;
            }

            float width = bounds.width > 0f ? bounds.width : normal != null ? normal.rect.width : 120f;
            float height = bounds.height > 0f ? bounds.height : normal != null ? normal.rect.height : 32f;
            Rect resolved = new(bounds.x, bounds.y, width, height);

            RectTransform rect = Rect(string.IsNullOrEmpty(label) ? "Button" : label, resolved, parent);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = normal;
            image.type = sliced ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = true;

            if (explicitArt && RequiresAlphaHitTest(artPrefix) && !fellBackToGeneric && normal != null && Art != null)
            {
                var hit = rect.gameObject.AddComponent<NativeMenuHitTest>();
                hit.Art = Art;
                hit.Sprite = normal;
            }

            Button button = rect.gameObject.AddComponent<NativeMenuButton>();
            button.targetGraphic = image;
            button.interactable = enabled;

            if (!singleAsset && explicitArt && (hover != null || pressed != null || disabled != null))
            {
                ConfigureSpriteSwap(button, normal, hover, pressed, disabled);
                image.color = !enabled && disabled == null ? DisabledSpriteTint : Color.white;
            }
            else
            {
                ConfigureTintTransition(button, normal != null);
                image.color = normal != null ? Color.white : FallbackControlColor;
            }

            bool drawVisibleText = (genericFrame || fellBackToGeneric) && !string.IsNullOrEmpty(label);
            if (drawVisibleText)
            {
                int fontSize = Mathf.Clamp(Mathf.RoundToInt(resolved.height * 0.5f), 14, 20);
                float padX = Mathf.Min(10f, resolved.width * 0.1f);
                Rect textBounds = new(padX, 0f, Mathf.Max(0f, resolved.width - padX * 2f), resolved.height);
                bool paperFrame = normal != null && (normal.name.EndsWith("\\rawbtn0.tga", StringComparison.OrdinalIgnoreCase) ||
                    artPrefix?.Replace('\\', '/').EndsWith("/BBTY/btn", StringComparison.OrdinalIgnoreCase) == true);
                Color textColor = paperFrame ? enabled ? DarkTextColor : DisabledPaperTextColor :
                    enabled ? DefaultTextColor : DisabledTextColor;
                if (paperFrame)
                {
                    ColorBlock colors = button.colors;
                    colors.disabledColor = new Color(.72f, .72f, .72f, 1f);
                    button.colors = colors;
                }
                TextMeshProUGUI text = Text("Label", label, textBounds, fontSize, textColor, rect);
                text.alignment = TextAlignmentOptions.Midline;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
                text.enableAutoSizing = true;
                text.fontSizeMin = Mathf.Min(fontSize, 14f);
                text.fontSizeMax = fontSize;
            }

            if (clicked != null)
            {
                button.onClick.AddListener(() =>
                {
                    if (CanActivateControl(button))
                    {
                        clicked();
                    }
                });
            }

            AttachControl(button, label);
            return button;
        }

        internal Button IconButton(
            string label,
            Rect bounds,
            Action clicked,
            Sprite icon,
            bool enabled = true,
            Transform parent = null)
        {
            Sprite frame = TryGetArt(10, GenericButtonArtPaths);
            float width = bounds.width > 0f ? bounds.width : 64f;
            float height = bounds.height > 0f ? bounds.height : 64f;
            Rect resolved = new(bounds.x, bounds.y, width, height);

            RectTransform rect = Rect(string.IsNullOrEmpty(label) ? "IconButton" : label, resolved, parent);
            Image background = rect.gameObject.AddComponent<Image>();
            background.sprite = frame;
            background.type = frame != null && frame.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            background.color = frame != null ? Color.white : FallbackControlColor;
            background.raycastTarget = true;

            Button button = rect.gameObject.AddComponent<NativeMenuButton>();
            button.targetGraphic = background;
            button.interactable = enabled;
            ConfigureTintTransition(button, frame != null);

            bool wideCard = resolved.width >= resolved.height * 1.6f;
            if (icon != null)
            {
                Rect iconBounds;
                if (wideCard)
                {
                    float side = Mathf.Max(12f, resolved.height - 8f);
                    iconBounds = new Rect(6f, (resolved.height - side) * 0.5f, side, side);
                }
                else if (!string.IsNullOrEmpty(label) && resolved.height >= 44f)
                {
                    float iconHeight = Mathf.Max(12f, resolved.height - 22f);
                    iconBounds = new Rect(4f, 4f, Mathf.Max(12f, resolved.width - 8f), iconHeight);
                }
                else
                {
                    iconBounds = new Rect(4f, 4f, Mathf.Max(12f, resolved.width - 8f), Mathf.Max(12f, resolved.height - 8f));
                }

                RectTransform iconRect = Rect("Icon", iconBounds, rect);
                Image iconImage = iconRect.gameObject.AddComponent<Image>();
                iconImage.sprite = icon;
                iconImage.preserveAspect = true;
                iconImage.color = enabled ? Color.white : DisabledSpriteTint;
                iconImage.raycastTarget = false;
            }

            if (!string.IsNullOrEmpty(label) && (icon == null || wideCard || resolved.height >= 44f))
            {
                Color textColor = enabled ? DefaultTextColor : DisabledTextColor;
                if (icon != null && wideCard)
                {
                    float iconRight = Mathf.Max(12f, resolved.height - 8f) + 12f;
                    int fontSize = Mathf.Clamp(Mathf.RoundToInt(resolved.height * 0.45f), 13, 18);
                    Rect textBounds = new(iconRight, 0f, Mathf.Max(0f, resolved.width - iconRight - 6f), resolved.height);
                    TextMeshProUGUI text = Text("Label", label, textBounds, fontSize, textColor, rect);
                    text.alignment = TextAlignmentOptions.MidlineLeft;
                    text.overflowMode = TextOverflowModes.Truncate;
                }
                else if (icon != null)
                {
                    Rect textBounds = new(2f, resolved.height - 18f, Mathf.Max(0f, resolved.width - 4f), 16f);
                    TextMeshProUGUI text = Text("Label", label, textBounds, 12, textColor, rect);
                    text.alignment = TextAlignmentOptions.Center;
                    text.overflowMode = TextOverflowModes.Truncate;
                }
                else
                {
                    int fontSize = Mathf.Clamp(Mathf.RoundToInt(Mathf.Min(resolved.height * 0.42f, 16f)), 12, 16);
                    Rect textBounds = new(4f, 2f, Mathf.Max(0f, resolved.width - 8f), Mathf.Max(0f, resolved.height - 4f));
                    TextMeshProUGUI text = Text("Label", label, textBounds, fontSize, textColor, rect);
                    text.alignment = TextAlignmentOptions.Center;
                    text.overflowMode = TextOverflowModes.Truncate;
                }
            }

            if (clicked != null)
            {
                button.onClick.AddListener(() =>
                {
                    if (CanActivateControl(button))
                    {
                        clicked();
                    }
                });
            }

            AttachControl(button, label);
            return button;
        }

        internal ScrollRect Scroll(
            string name,
            Rect bounds,
            float contentHeight,
            Transform parent = null,
            bool focusScrollbar = false,
            bool alwaysShowScrollbarTrack = false)
        {
            RectTransform rootRect = Rect(string.IsNullOrEmpty(name) ? "Scroll" : name, bounds, parent);
            bool reserveBar = bounds.width > ScrollbarWidth * 2f;
            float viewportWidth = reserveBar ? bounds.width - ScrollbarWidth : bounds.width;
            float resolvedContentHeight = Mathf.Max(bounds.height, contentHeight);
            bool scrollable = resolvedContentHeight > bounds.height + 0.5f;

            RectTransform viewportRect = Rect("Viewport", new Rect(0f, 0f, viewportWidth, bounds.height), rootRect);
            Image viewportHit = viewportRect.gameObject.AddComponent<Image>();
            viewportHit.color = Color.clear;
            viewportHit.raycastTarget = true;
            viewportRect.gameObject.AddComponent<RectMask2D>();

            RectTransform contentRect = Rect("Content", new Rect(0f, 0f, viewportWidth, resolvedContentHeight), viewportRect);

            var scrollRect = rootRect.gameObject.AddComponent<NativeMenuScrollRect>();
            scrollRect.Highlights = Highlights;
            scrollRect.CanAcceptInput = () => scrollRect.Highlights == Highlights && IsParentInteractive();
            scrollRect.viewport = viewportRect;
            scrollRect.content = contentRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.inertia = true;
            scrollRect.decelerationRate = 0.135f;
            scrollRect.scrollSensitivity = 36f;

            if (reserveBar)
            {
                BuildScrollbar(
                    rootRect,
                    scrollRect,
                    bounds.width - ScrollbarWidth,
                    bounds.height,
                    scrollable,
                    alwaysShowScrollbarTrack);
                if (focusScrollbar)
                    AttachControl(scrollRect.verticalScrollbar, name);
            }

            scrollRect.verticalNormalizedPosition = 1f;
            _alwaysShowScrollbarTracks.RemoveWhere(existing => existing == null);
            if (alwaysShowScrollbarTrack)
            {
                _alwaysShowScrollbarTracks.Add(scrollRect);
            }

            scrollRect.onValueChanged.AddListener(_ => _nextThumbnailUpdate = 0);
            _scrolls.Add(scrollRect);
            return scrollRect;
        }

        internal void SetScrollContentHeight(ScrollRect scroll, float height)
        {
            if (scroll == null || scroll.content == null || scroll.viewport == null)
            {
                return;
            }

            scroll.content.sizeDelta = new Vector2(scroll.content.sizeDelta.x, Mathf.Max(scroll.viewport.rect.height, height));
            if (scroll.verticalScrollbar == null)
            {
                return;
            }

            GameObject bar = scroll.verticalScrollbar.transform.parent.gameObject;
            bool scrollable = height > scroll.viewport.rect.height + 0.5f;
            bool alwaysShowTrack = _alwaysShowScrollbarTracks.Contains(scroll);
            bool showBar = scrollable || alwaysShowTrack;
            bool changed = bar.activeSelf != showBar || scroll.verticalScrollbar.interactable != scrollable;
            bar.SetActive(showBar);
            scroll.verticalScrollbar.interactable = scrollable;
            if (scroll.verticalScrollbar.handleRect != null)
            {
                scroll.verticalScrollbar.handleRect.gameObject.SetActive(scrollable);
            }

            foreach (Button button in bar.GetComponentsInChildren<Button>(true))
            {
                button.interactable = scrollable;
            }

            if (changed)
            {
                RefreshNavigation();
            }
        }

        internal Slider Slider(
            string label,
            Rect bounds,
            float value,
            Action<float> changed,
            Transform parent = null,
            float minimum = 0f,
            float maximum = 1f,
            bool wholeNumbers = false,
            Action<float> preview = null,
            Func<float, float> snap = null)
        {
            float width = bounds.width > 0f ? bounds.width : 180f;
            float height = bounds.height > 0f ? bounds.height : 28f;
            Rect resolved = new(bounds.x, bounds.y, width, height);

            RectTransform rootRect = Rect(string.IsNullOrEmpty(label) ? "Slider" : label, resolved, parent);
            Image hitTarget = rootRect.gameObject.AddComponent<Image>();
            hitTarget.color = Color.clear;
            hitTarget.raycastTarget = true;

            float trackHeight = Mathf.Clamp(resolved.height * 0.45f, 8f, 16f);
            float trackTop = (resolved.height - trackHeight) * 0.5f;

            Sprite trackSprite = TryGetArt(4, SliderTrackArtPaths);
            RectTransform trackRect = Rect("Track", new Rect(0f, trackTop, resolved.width, trackHeight), rootRect);
            Image trackImage = trackRect.gameObject.AddComponent<Image>();
            trackImage.sprite = trackSprite;
            trackImage.type = trackSprite != null && trackSprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            trackImage.color = trackSprite != null ? Color.white : FallbackTrackColor;
            trackImage.raycastTarget = false;

            float thumbWidth = Mathf.Clamp(resolved.height * 0.85f, 16f, 26f);
            float halfThumb = thumbWidth * 0.5f;
            float fillInset = Mathf.Min(3f, trackHeight * 0.25f);

            RectTransform fillArea = Rect(
                "FillArea",
                new Rect(fillInset, trackTop + fillInset, Mathf.Max(0f, resolved.width - fillInset * 2f), Mathf.Max(2f, trackHeight - fillInset * 2f)),
                rootRect);

            GameObject fillGo = new("Fill", typeof(RectTransform));
            fillGo.layer = rootRect.gameObject.layer;
            RectTransform fillRect = (RectTransform)fillGo.transform;
            fillRect.SetParent(fillArea, false);
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;

            Sprite fillSprite = TryGetArt(2, SliderFillArtPaths);
            Image fillImage = fillGo.AddComponent<Image>();
            fillImage.sprite = fillSprite;
            fillImage.type = fillSprite != null && fillSprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            fillImage.color = fillSprite != null ? Color.white : FallbackFillColor;
            fillImage.raycastTarget = false;

            RectTransform handleArea = Rect(
                "HandleSlideArea",
                new Rect(halfThumb, 0f, Mathf.Max(0f, resolved.width - thumbWidth), resolved.height),
                rootRect);

            GameObject handleGo = new("Handle", typeof(RectTransform));
            handleGo.layer = rootRect.gameObject.layer;
            RectTransform handleRect = (RectTransform)handleGo.transform;
            handleRect.SetParent(handleArea, false);
            handleRect.anchorMin = new Vector2(0f, 0.5f);
            handleRect.anchorMax = new Vector2(0f, 0.5f);
            handleRect.pivot = new Vector2(0.5f, 0.5f);
            handleRect.sizeDelta = new Vector2(thumbWidth, 0f);
            handleRect.anchoredPosition = Vector2.zero;

            Sprite thumbNormal = Art?.Get(ScrollbarPrefix + "0.tga");
            Sprite thumbHover = Art?.Get(ScrollbarPrefix + "1.tga");
            Sprite thumbPressed = Art?.Get(ScrollbarPrefix + "2.tga");

            Image handleImage = handleGo.AddComponent<Image>();
            handleImage.sprite = thumbNormal;
            handleImage.preserveAspect = thumbNormal != null;
            handleImage.color = thumbNormal != null ? Color.white : FallbackFillColor;
            handleImage.raycastTarget = true;

            NativeMenuSlider slider = rootRect.gameObject.AddComponent<NativeMenuSlider>();
            slider.minValue = minimum;
            slider.maxValue = maximum;
            slider.wholeNumbers = wholeNumbers;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.fillRect = fillRect;
            slider.handleRect = handleRect;
            slider.targetGraphic = handleImage;
            slider.Highlights = Highlights;
            Highlights.Presses.RegisterSlider();
            slider.CanAcceptInput = () => CanActivateControl(slider);
            slider.Preview = preview;

            if (thumbNormal != null && (thumbHover != null || thumbPressed != null))
            {
                ConfigureSpriteSwap(slider, thumbNormal, thumbHover, thumbPressed, null);
            }
            else
            {
                ConfigureTintTransition(slider, thumbNormal != null);
            }

            slider.SetValueWithoutNotify(Mathf.Clamp(value, minimum, maximum));
            slider.onValueChanged.AddListener(next =>
            {
                if (!CanActivateControl(slider))
                {
                    if (slider != null)
                    {
                        slider.RollbackToAcceptedValue();
                        preview?.Invoke(slider.AcceptedValue);
                    }

                    return;
                }

                // A drag can return to a saved value between steps. Preserve it
                // exactly, including when the press is subsequently canceled.
                if (snap != null && next != slider.AcceptedValue)
                    next = Mathf.Clamp(snap(next), minimum, maximum);
                if (slider.IsPreviewing)
                {
                    preview(next);
                    return;
                }

                slider.SetValueWithoutNotify(next);
                changed?.Invoke(slider.AcceptedValue);
            });

            AttachControl(slider, label);
            return slider;
        }

        private void BuildScrollbar(
            RectTransform parent,
            NativeMenuScrollRect scrollRect,
            float x,
            float height,
            bool scrollable,
            bool alwaysShowTrack = false)
        {
            RectTransform barContainer = Rect("Scrollbar", new Rect(x, 0f, ScrollbarWidth, height), parent);
            float arrowHeight = Mathf.Min(24f, height * 0.25f);
            float trackHeight = Mathf.Max(16f, height - arrowHeight * 2f);

            Button upButton = CreateScrollArrow(
                "ScrollUp",
                new Rect(0f, 0f, ScrollbarWidth, arrowHeight),
                barContainer,
                Art?.Get(ScrollbarPrefix + "4.tga"),
                Art?.Get(ScrollbarPrefix + "5.tga"),
                Art?.Get(ScrollbarPrefix + "6.tga"),
                () => StepScroll(scrollRect, -1f));

            Button downButton = CreateScrollArrow(
                "ScrollDown",
                new Rect(0f, height - arrowHeight, ScrollbarWidth, arrowHeight),
                barContainer,
                Art?.Get(ScrollbarPrefix + "7.tga"),
                Art?.Get(ScrollbarPrefix + "8.tga"),
                Art?.Get(ScrollbarPrefix + "9.tga"),
                () => StepScroll(scrollRect, 1f));

            RectTransform trackRect = Rect("Track", new Rect(0f, arrowHeight, ScrollbarWidth, trackHeight), barContainer);
            RectTransform trackArt = Rect("Track art", new Rect(5f, 0f, 12f, trackHeight), trackRect);
            Image trackImage = trackArt.gameObject.AddComponent<Image>();
            trackArt.sizeDelta = new Vector2(3, trackHeight);
            trackArt.anchoredPosition = new Vector2((ScrollbarWidth - 3) * .5f, 0);
            trackImage.color = new Color(.04f, .45f, .44f, .3f);
            trackImage.raycastTarget = false;
            var trackHit = trackRect.gameObject.AddComponent<Image>();
            trackHit.color = Color.clear;

            GameObject slidingAreaGo = new("SlidingArea", typeof(RectTransform));
            slidingAreaGo.layer = trackRect.gameObject.layer;
            RectTransform slidingArea = (RectTransform)slidingAreaGo.transform;
            slidingArea.SetParent(trackRect, false);
            slidingArea.anchorMin = Vector2.zero;
            slidingArea.anchorMax = Vector2.one;
            slidingArea.offsetMin = Vector2.zero;
            slidingArea.offsetMax = Vector2.zero;

            GameObject handleGo = new("Handle", typeof(RectTransform));
            handleGo.layer = trackRect.gameObject.layer;
            RectTransform handleRect = (RectTransform)handleGo.transform;
            handleRect.SetParent(slidingArea, false);
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.offsetMin = Vector2.zero;
            handleRect.offsetMax = Vector2.zero;

            Sprite handleNormal = Art?.Get(ScrollbarPrefix + "0.tga", 1);
            Sprite handleHover = Art?.Get(ScrollbarPrefix + "1.tga", 1);
            Sprite handlePressed = Art?.Get(ScrollbarPrefix + "2.tga", 1);

            Image handleImage = handleGo.AddComponent<Image>();
            handleImage.sprite = handleNormal;
            handleImage.preserveAspect = true;
            handleImage.color = handleNormal != null ? Color.white : FallbackFillColor;
            handleImage.raycastTarget = true;

            var scrollbar = trackRect.gameObject.AddComponent<NativeMenuScrollbar>();
            scrollbar.Highlights = Highlights;
            scrollbar.CanAcceptInput = () => CanActivateControl(scrollbar);
            scrollbar.handleRect = handleRect;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.navigation = new Navigation
            {
                mode = Navigation.Mode.None,
            };
            scrollbar.interactable = scrollable;

            if (handleNormal != null && (handleHover != null || handlePressed != null))
            {
                ConfigureSpriteSwap(scrollbar, handleNormal, handleHover, handlePressed, null);
            }
            else
            {
                ConfigureTintTransition(scrollbar, handleNormal != null);
            }

            upButton.interactable = scrollable;
            downButton.interactable = scrollable;
            handleGo.SetActive(scrollable);
            barContainer.gameObject.SetActive(scrollable || alwaysShowTrack);

            scrollRect.verticalScrollbar = scrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        }

        private Button CreateScrollArrow(
            string name,
            Rect bounds,
            Transform parent,
            Sprite normal,
            Sprite hover,
            Sprite pressed,
            Action clicked)
        {
            RectTransform rect = Rect(name, bounds, parent);
            Image image = rect.gameObject.AddComponent<Image>();
            image.sprite = normal;
            image.preserveAspect = normal != null;
            image.color = normal != null ? Color.white : FallbackControlColor;
            image.raycastTarget = true;

            var button = rect.gameObject.AddComponent<MenuTapButton>();
            button.Highlights = Highlights;
            button.targetGraphic = image;
            button.navigation = new Navigation
            {
                mode = Navigation.Mode.None,
            };

            if (normal != null && (hover != null || pressed != null))
            {
                ConfigureSpriteSwap(button, normal, hover, pressed, null);
            }
            else
            {
                ConfigureTintTransition(button, normal != null);
            }

            button.onClick.AddListener(() =>
            {
                if (CanActivateControl(button))
                {
                    clicked();
                }
            });
            return button;
        }

        private static void StepScroll(NativeMenuScrollRect scrollRect, float direction)
        {
            if (scrollRect == null || scrollRect.viewport == null || scrollRect.content == null)
            {
                return;
            }

            float viewportHeight = GetRectSize(scrollRect.viewport).y;
            float contentHeight = GetRectSize(scrollRect.content).y;
            float maxScroll = Mathf.Max(0f, contentHeight - viewportHeight);
            if (maxScroll <= 0.5f)
            {
                return;
            }

            float step = scrollRect.RowStep > 0 ? scrollRect.RowStep : Mathf.Max(36f, viewportHeight * 0.25f);
            float previousY = scrollRect.content.anchoredPosition.y;
            float nextY = Mathf.Clamp(previousY + direction * step, 0f, maxScroll);
            scrollRect.StopMovement();
            scrollRect.content.anchoredPosition = new Vector2(scrollRect.content.anchoredPosition.x, nextY);
            scrollRect.verticalNormalizedPosition = 1f - nextY / maxScroll;
            if (scrollRect.TryGetComponent(out NativeMenuAutoScroll autoScroll))
            {
                autoScroll.NotifyManualInteraction();
            }

            scrollRect.ArrowStepped?.Invoke(Mathf.Abs(nextY - previousY) > 0.5f);
        }

        private void AttachControl(Selectable selectable, string label)
        {
            NativeMenuControl control = selectable.gameObject.AddComponent<NativeMenuControl>();
            control.Label = label ?? string.Empty;
            control.View = this;
            control.Selectable = selectable;
            control.ScrollContainer = FindOwningScrollRect(selectable.transform);
            if (selectable is NativeMenuButton button)
                MenuHighlight.Attach(button, Highlights);
            // Irregular native buttons already supply their own selected glow.
            if (selectable.transition != Selectable.Transition.SpriteSwap ||
                !selectable.TryGetComponent<NativeMenuHitTest>(out _))
                control.FocusVisual = CreateFocusVisual((RectTransform)selectable.transform);
            _selectables.Add(selectable);
        }

        internal static void SetFocusVisualInsets(
            Selectable selectable,
            float left,
            float right,
            float top = 0f,
            float bottom = 0f)
        {
            if (selectable == null || !selectable.TryGetComponent(out NativeMenuControl control) ||
                control.FocusVisual == null)
            {
                return;
            }

            RectTransform frameRect = (RectTransform)control.FocusVisual.transform;
            frameRect.offsetMin = new Vector2(left, bottom);
            frameRect.offsetMax = new Vector2(-right, -top);
            frameRect.SetAsLastSibling();
        }

        private GameObject CreateFocusVisual(RectTransform parent)
        {
            GameObject frameGo = new("FocusFrame", typeof(RectTransform));
            frameGo.layer = parent.gameObject.layer;

            RectTransform frameRect = (RectTransform)frameGo.transform;
            frameRect.SetParent(parent, false);
            frameRect.anchorMin = Vector2.zero;
            frameRect.anchorMax = Vector2.one;
            frameRect.offsetMin = Vector2.zero;
            frameRect.offsetMax = Vector2.zero;

            AddBorderEdge(frameRect, "Top", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -FocusBorderThickness), Vector2.zero);
            AddBorderEdge(frameRect, "Bottom", Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, FocusBorderThickness));
            AddBorderEdge(frameRect, "Left", Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(FocusBorderThickness, 0f));
            AddBorderEdge(frameRect, "Right", new Vector2(1f, 0f), Vector2.one, new Vector2(-FocusBorderThickness, 0f), Vector2.zero);

            frameGo.SetActive(false);
            return frameGo;
        }

        private static void AddBorderEdge(
            RectTransform parent,
            string name,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax)
        {
            GameObject edgeGo = new(name, typeof(RectTransform));
            edgeGo.layer = parent.gameObject.layer;

            RectTransform edgeRect = (RectTransform)edgeGo.transform;
            edgeRect.SetParent(parent, false);
            edgeRect.anchorMin = anchorMin;
            edgeRect.anchorMax = anchorMax;
            edgeRect.offsetMin = offsetMin;
            edgeRect.offsetMax = offsetMax;

            Image edgeImage = edgeGo.AddComponent<Image>();
            edgeImage.color = FocusFrameColor;
            edgeImage.raycastTarget = false;
        }

        private Sprite TryGetArt(int border, params string[] paths)
        {
            if (Art == null)
            {
                return null;
            }

            for (int i = 0; i < paths.Length; i++)
            {
                Sprite sprite = Art.Get(paths[i], border);
                if (sprite != null)
                {
                    return sprite;
                }
            }

            return null;
        }

        private Sprite TryGetDisabledArt(string artPrefix)
        {
            if (Art == null || string.IsNullOrEmpty(artPrefix))
            {
                return null;
            }

            Sprite numbered = Art.Get(artPrefix + "3.tga");
            if (numbered != null)
            {
                return numbered;
            }

            int slash = Math.Max(artPrefix.LastIndexOf('/'), artPrefix.LastIndexOf('\\'));
            string directory = slash >= 0 ? artPrefix[..(slash + 1)] : string.Empty;
            string stem = slash >= 0 ? artPrefix[(slash + 1)..] : artPrefix;
            if (string.IsNullOrEmpty(stem))
            {
                return null;
            }

            return Art.Get(directory + "Un" + stem + ".tga");
        }

        private static void ConfigureSpriteSwap(
            Selectable selectable,
            Sprite normal,
            Sprite hover,
            Sprite pressed,
            Sprite disabled)
        {
            selectable.transition = Selectable.Transition.SpriteSwap;
            // Adding a selectable under a hidden canvas can start the default disabled tint tween.
            // Sprite swaps must start from an untinted renderer and cancel that pending tween.
            selectable.targetGraphic?.CrossFadeColor(Color.white, 0, true, true);
            selectable.spriteState = new SpriteState
            {
                highlightedSprite = hover ?? normal,
                selectedSprite = hover ?? normal,
                pressedSprite = pressed ?? hover ?? normal,
                disabledSprite = disabled ?? normal,
            };
        }

        private static void ConfigureTintTransition(Selectable selectable, bool hasSprite)
        {
            selectable.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = ColorBlock.defaultColorBlock;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.05f;

            if (hasSprite)
            {
                colors.normalColor = new Color(0.92f, 0.90f, 0.86f, 1f);
                colors.highlightedColor = new Color(1f, 0.97f, 0.86f, 1f);
                colors.selectedColor = new Color(1f, 0.94f, 0.72f, 1f);
                colors.pressedColor = new Color(0.76f, 0.70f, 0.56f, 1f);
                colors.disabledColor = DisabledSpriteTint;
            }
            else
            {
                colors.normalColor = FallbackControlColor;
                colors.highlightedColor = new Color(0.32f, 0.25f, 0.14f, 0.94f);
                colors.selectedColor = new Color(0.40f, 0.31f, 0.16f, 0.96f);
                colors.pressedColor = new Color(0.24f, 0.18f, 0.10f, 0.96f);
                colors.disabledColor = new Color(0.14f, 0.12f, 0.10f, 0.60f);
            }

            selectable.colors = colors;
        }

        private static bool RequiresAlphaHitTest(string path)
        {
            string key = path.Replace('\\', '/').ToLowerInvariant();
            return key.StartsWith("ui/menu/btn_", StringComparison.Ordinal) ||
                key.Contains("/stpctl/", StringComparison.Ordinal) || key.Contains("/wulingbtn/", StringComparison.Ordinal);
        }

        private static bool IsSingleTexturePath(string path)
        {
            return path.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGenericFrameArt(string path)
        {
            string normalized = path.Replace('\\', '/');
            return normalized.IndexOf("/flex/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized.StartsWith("ui/flex/", StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith("/Bar.tga", StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith("/BBTY/btn", StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith("/ListBoxSelPic.tga", StringComparison.OrdinalIgnoreCase) ||
                normalized.EndsWith("/ListBoxSelPic2.tga", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetAssetName(string path, string fallback)
        {
            if (string.IsNullOrEmpty(path))
            {
                return fallback;
            }

            int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
            string file = slash >= 0 ? path[(slash + 1)..] : path;
            int dot = file.LastIndexOf('.');
            string stem = dot > 0 ? file[..dot] : file;
            return string.IsNullOrEmpty(stem) ? fallback : stem;
        }
    }

    internal sealed class NativeMenuScrollbar : Scrollbar
    {
        internal MenuHighlightGroup Highlights;
        internal Func<bool> CanAcceptInput;

        private void LateUpdate()
        {
            // A track press repeats at the end of the frame until pointer up.
            if (Highlights.Presses.IsPressed(this) && !CanAcceptInput())
                Highlights.Presses.CancelPress(this);
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            // Scrollbar starts a repeat coroutine on Down. A second finger
            // must not start another one or replace the active drag offset.
            if (eventData.button != PointerEventData.InputButton.Left || !CanAcceptInput())
                return;
            if (Highlights.Presses.BeginPress(this, eventData, CancelPress))
                base.OnPointerDown(eventData);
        }

        public override void OnBeginDrag(PointerEventData eventData)
        {
            if (Highlights.Presses.CanDrag(this, eventData) && CanAcceptInput())
                base.OnBeginDrag(eventData);
        }

        public override void OnMove(AxisEventData eventData)
        {
            if (!CanAcceptInput())
                return;
            Highlights.Presses.CancelDispatchedPresses();
            base.OnMove(eventData);
            GetComponentInParent<NativeMenuAutoScroll>()?.NotifyManualInteraction();
        }

        public override void OnDrag(PointerEventData eventData)
        {
            if (Highlights.Presses.CanDrag(this, eventData) && CanAcceptInput())
                base.OnDrag(eventData);
        }

        public override void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && Highlights.Presses.EndPress(this, eventData))
                StopTrackPress(eventData);
        }

        protected override void OnDisable()
        {
            Highlights?.Presses.CancelPress(this);
            base.OnDisable();
        }

        private void CancelPress() => StopTrackPress(new PointerEventData(EventSystem.current));

        private void StopTrackPress(PointerEventData data)
        {
            base.OnPointerUp(data);
            // Scrollbar's only coroutine, ClickRepeat, reads a shared flag at
            // frame end. A new Down in this frame would revive the old repeat.
            StopAllCoroutines();
            GetComponentInParent<NativeMenuAutoScroll>()?.NotifyManualInteraction();
        }
    }

    internal sealed class NativeMenuButton : MenuHighlightButton
    {
        private int _revealedFrame = -1;
        internal Action DisabledClick;
        internal Func<bool> ConfirmTouch;
        internal Func<PointerEventData, Action> RowAction;

        public override void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            // Resolve the gesture now. The module reuses eventData, and a
            // double click must follow the same ordering as row selection.
            Action afterClick = RowAction?.Invoke(eventData);
            Func<bool> confirm = ConfirmTouch != null && eventData.IsTouch() ? ConfirmTouch : null;
            if (TryGetComponent(out MenuHighlight item))
                item.Group.Presses.DispatchNativeClick(this, eventData, afterClick, confirm);
            else
                ApplyClick(afterClick, confirm);
        }

        internal void ApplyClick(Action afterClick, Func<bool> confirm)
        {
            // An earlier click can enable this arrow. Decide once at commit,
            // before the step itself has a chance to disable it again.
            if (!isActiveAndEnabled)
                return;
            if (IsInteractable())
            {
                if (confirm != null && !confirm())
                    return;
                onClick.Invoke();
            }
            else if (!interactable)
                DisabledClick?.Invoke();
            afterClick?.Invoke();
        }

        internal void RevealForNavigation(ScrollRect scroll)
        {
            var target = (RectTransform)transform;
            if (!NativeMenuView.IsPartiallyVisibleInScroll(scroll, target))
                _revealedFrame = Time.frameCount;
            NativeMenuView.RevealInScroll(scroll, target);
        }

        public override void OnSubmit(BaseEventData eventData)
        {
            // A drag can leave focus offscreen. A scroll arrow can instead
            // clear focus, so restoring it reveals the row just before Submit.
            if (IsActive() && IsInteractable() && TryGetComponent(out NativeMenuControl control) &&
                control.ScrollContainer != null && (_revealedFrame == Time.frameCount ||
                    !NativeMenuView.IsPartiallyVisibleInScroll(control.ScrollContainer, (RectTransform)transform)))
            {
                RevealForNavigation(control.ScrollContainer);
                eventData.Use();
                return;
            }
            base.OnSubmit(eventData);
        }
    }

    internal sealed class NativeMenuControl : MonoBehaviour, ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerMoveHandler
    {
        internal string Label
        {
            get; set;
        }

        internal NativeMenuView View
        {
            get; set;
        }

        internal Selectable Selectable
        {
            get; set;
        }

        internal GameObject FocusVisual
        {
            get; set;
        }

        internal Action PreviewTouchRow
        {
            get; set;
        }

        internal Action EndMousePreview
        {
            get; set;
        }

        // PointerDown can select a row before a drag cancels its click.
        internal Func<Selectable> CommittedSelection
        {
            get; set;
        }

        internal ScrollRect ScrollContainer
        {
            get; set;
        }

        public void OnSelect(BaseEventData eventData)
        {
            if (FocusVisual != null)
            {
                FocusVisual.SetActive(eventData is not PointerEventData);
            }

            View?.HandleControlSelected(this, eventData);
        }

        public void OnPointerEnter(PointerEventData eventData) => View?.HandleMouseHover(this, eventData);

        public void OnPointerMove(PointerEventData eventData)
        {
            if (eventData.MovedOver(transform))
                View?.HandleMouseHover(this, eventData);
        }

        public void OnDeselect(BaseEventData eventData)
        {
            if (eventData is PointerEventData pointer)
                View?.Highlights.Presses.PreserveNavigation(Selectable, pointer);
            if (FocusVisual != null)
            {
                FocusVisual.SetActive(false);
            }
        }
    }

    internal sealed class NativeMenuViewDriver : MonoBehaviour, IPointerDownHandler, IPointerUpHandler,
        IPointerClickHandler, IPointerMoveHandler
    {
        internal NativeMenuView View
        {
            get; set;
        }

        private bool _backdropArmed;

        internal bool AcceptsBackdrop(MenuHighlightGroup group) =>
            _backdropArmed && View is { DismissOnBackdrop: true } && View.Highlights == group && View.IsParentInteractive();

        private void OnDisable()
        {
            _backdropArmed = false;
            View?.Highlights?.Presses.CancelPress();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused)
                View?.ResumeThumbnailRetries();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused)
                View?.ResumeThumbnailRetries();
        }

        private void LateUpdate()
        {
            View?.CheckThumbnailTargets();
            View?.Highlights?.Presses.FlushInputs();
            View?.CancelBlockedPress();
            View?.Highlights?.Presses.CheckForMissedPress();
            // Switching action maps can replay a held touch as a press on the newly opened menu.
            // Wait until the UI module has processed the release before accepting a backdrop tap.
            if (View is not { DismissOnBackdrop: true })
                _backdropArmed = false;
            else if (!_backdropArmed && !AnyPointerPressed())
                _backdropArmed = true;
        }

        private static bool AnyPointerPressed()
        {
            // The pointer that opened the page may no longer be current.
            foreach (var device in InputSystem.devices)
            {
                if (device is Pointer pointer && pointer.enabled && pointer.press.isPressed)
                    return true;
            }
            return false;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_backdropArmed && eventData.button == PointerEventData.InputButton.Left &&
                eventData.pointerPressRaycast.gameObject == gameObject && eventData.StartedOn(gameObject) &&
                View is { DismissOnBackdrop: true } && View.IsParentInteractive())
                View.Highlights.Presses.BeginPress(this, eventData, null);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && eventData.pointerPressRaycast.gameObject == gameObject &&
                View?.Highlights?.Presses.EndPress(this, eventData) != true)
                eventData.pointerClick = null;
        }

        public void OnPointerMove(PointerEventData eventData) => eventData.CancelDraggedTap(gameObject);

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_backdropArmed && eventData.button == PointerEventData.InputButton.Left && !eventData.IsCanceledPress(View?.Highlights) &&
                eventData.pointerPressRaycast.gameObject == gameObject && eventData.pointerCurrentRaycast.gameObject == gameObject &&
                View is { DismissOnBackdrop: true } && View.IsParentInteractive() && !View.Highlights.Presses.DeferClick(this, eventData))
                View.Back?.Invoke();
        }

        private void Update()
        {
            View?.Tick();
        }

        private void OnDestroy()
        {
            View?.Dispose();
        }
    }

    internal sealed class NativeMenuSlider : Slider
    {
        internal MenuHighlightGroup Highlights;
        private bool _previewing;

        internal bool AcceptsInput => isActiveAndEnabled && IsInteractable() && CanAcceptInput?.Invoke() != false;

        internal Action<float> Preview
        {
            get; set;
        }

        internal bool IsPreviewing => _previewing;

        internal Func<bool> CanAcceptInput
        {
            get;
            set;
        }

        internal float AcceptedValue
        {
            get;
            private set;
        }

        public override void SetValueWithoutNotify(float input)
        {
            base.SetValueWithoutNotify(input);
            AcceptedValue = value;
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && AcceptsInput)
                Highlights.Presses.BeginSlider(this, eventData);
        }

        internal void StartSlider(PointerEventData data, bool preserveSelection = false)
        {
            _previewing = Preview != null;
            if (!preserveSelection)
            {
                base.OnPointerDown(data);
                return;
            }

            // Replaying a value must not select this slider over a later
            // pointer press or mouse hover that uGUI already dispatched.
            var previousNavigation = navigation;
            try
            {
                navigation = new Navigation { mode = Navigation.Mode.None };
                base.OnPointerDown(data);
            }
            finally
            {
                if (this != null && navigation.mode == Navigation.Mode.None)
                    navigation = previousNavigation;
            }
        }

        internal void Replay(PointerFrame frame, PointerDrag drag)
        {
            if (this == null || !AcceptsInput || drag.Canceled || !drag.Released && Preview != null)
                return;
            var press = SliderPress(frame, -1);
            StartSlider(press, preserveSelection: true);
            ApplyMove(drag.Position);
            FinishSlider(press, canceled: !drag.Released);
        }

        internal void ApplyMove(Vector2? position)
        {
            if (position is Vector2 point)
                base.OnDrag(new PointerEventData(EventSystem.current) { position = point });
        }

        // Snapshot both positions. Slider uses the raycast position to decide
        // whether to grab the handle or jump to the track position.
        internal static PointerEventData SliderPress(PointerFrame frame, int pointerId)
        {
            Vector2 origin = frame.Changes[frame.Down].Position;
            return new PointerEventData(EventSystem.current)
            {
                pointerId = pointerId,
                position = origin,
                pointerPressRaycast = new RaycastResult { screenPosition = origin },
            };
        }

        public override void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                Highlights.Presses.EndSlider(this, eventData);
        }

        internal void FinishSlider(PointerEventData data, bool canceled)
        {
            base.OnPointerUp(data);
            if (canceled)
                CancelPreview();
            else
                CommitPreview();
        }

        private void CommitPreview()
        {
            if (_previewing)
            {
                _previewing = false;
                if (value != AcceptedValue)
                    onValueChanged.Invoke(value);
            }
        }

        internal void CancelPress()
        {
            base.OnPointerUp(new PointerEventData(EventSystem.current));
            CancelPreview();
        }

        private void CancelPreview()
        {
            if (!_previewing)
                return;
            _previewing = false;
            RollbackToAcceptedValue();
            Preview?.Invoke(AcceptedValue);
        }

        protected override void OnDisable()
        {
            Highlights?.Presses.CancelPress(this);
            if (_previewing)
            {
                _previewing = false;
                RollbackToAcceptedValue();
            }

            base.OnDisable();
        }

        public override void OnDrag(PointerEventData eventData)
        {
            if (AcceptsInput && Highlights.Presses.CanDrag(this, eventData))
                base.OnDrag(eventData);
        }

        public override void OnMove(AxisEventData eventData)
        {
            if (!AcceptsInput)
                return;
            Highlights.Presses.CancelDispatchedPresses();
            base.OnMove(eventData);
        }

        internal void RollbackToAcceptedValue()
        {
            base.SetValueWithoutNotify(AcceptedValue);
        }
    }

    internal sealed class NativeMenuLoadingIndicator : MonoBehaviour
    {
        private const float DegreesPerSecond = 240f;

        private RectTransform _spinnerPivot;
        private TextMeshProUGUI _statusLabel;
        private float _angle;

        internal RectTransform SpinnerPivot => _spinnerPivot;

        internal TextMeshProUGUI StatusLabel => _statusLabel;

        internal float Angle => _angle;

        internal bool IsShowing => gameObject.activeSelf;

        internal void Initialize(RectTransform spinnerPivot, TextMeshProUGUI statusLabel)
        {
            _spinnerPivot = spinnerPivot;
            _statusLabel = statusLabel;
            ApplyRotation();
        }

        internal void Show(string message)
        {
            if (_statusLabel != null)
            {
                _statusLabel.text = message ?? string.Empty;
            }

            if (!gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }
        }

        internal void Hide()
        {
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (_spinnerPivot == null)
            {
                return;
            }

            float delta = Time.unscaledDeltaTime;
            if (delta <= 0f)
            {
                return;
            }

            _angle = (_angle + DegreesPerSecond * delta) % 360f;
            ApplyRotation();
        }

        private void ApplyRotation()
        {
            if (_spinnerPivot != null)
            {
                _spinnerPivot.localEulerAngles = new Vector3(0f, 0f, -_angle);
            }
        }
    }
}
