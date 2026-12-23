// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using TMPro;
    using UI;
    using UnityEngine;

    public sealed partial class DialogueManager
    {
        private const float DialogueBodyFontSize = 30;
        private const float NarrowDialogueBodyFontSize = 18;
        private const float BodyFontWidthDivisor = 24f;
        private const float MinOuterMarginAspect = 4f / 3f;
        private const float MaxOuterMarginAspect = 16f / 9f;
        private const float StandardOuterPadding = 60f;
        private const float InnerTextPaddingEm = 0.8f;
        private const float PortraitTextGutterEm = 1f;
        private const float MaxPortraitCanvasWidthEm = 8.7f;
        private const float MinSidePortraitCanvasWidthEm = 5.5f;
        private const float MaxStackedPortraitCanvasWidthEm = 5.5f;
        private const float MinTextColumnWidthEm = 16f;

        private DialogueSkin _dialogueSkin;
        private TextMeshProUGUI _layoutText;
        private string _pageText;
        private string _visibleDialogueText = string.Empty;
        private int _visibleCharacterCount;
        private Vector2 _layoutSize;
        private Rect _dialogueSafeArea;

        private static Rect GetDialogueContentRect(RectTransform root)
        {
            return GetDialogueContentRect(root, out _);
        }

        private static Rect GetDialogueContentRect(RectTransform root, out float safeAspect)
        {
            if (Screen.width <= 0 || Screen.height <= 0)
            {
                safeAspect = 0f;
                return root.rect;
            }

            Rect safe = Screen.safeArea;
            Vector2 size = root.rect.size;
            float safeWidth = safe.width * size.x / Screen.width;
            float safeHeight = safe.height * size.y / Screen.height;
            safeAspect = safeHeight > 0f ? safeWidth / safeHeight : 0f;
            float width = Mathf.Min(safeWidth, safeHeight * MaxOuterMarginAspect);
            return new Rect(root.rect.xMin + safe.xMin * size.x / Screen.width + (safeWidth - width) / 2,
                root.rect.yMin + safe.yMin * size.y / Screen.height, width, safeHeight);
        }

        private void SetDialoguePage(TextMeshProUGUI text, string fullText)
        {
            _layoutText = text;
            _pageText = fullText;
            _visibleCharacterCount = 0;
            _visibleDialogueText = string.Empty;
            _layoutSize = default;
            UpdateDialogueLayout();
        }

        private void UpdateDialogueLayout()
        {
            if (_layoutText == null)
            {
                return;
            }

            var root = (RectTransform)_dialogueCanvasGroup.transform;
            Vector2 size = root.rect.size;
            Rect safeArea = Screen.safeArea;
            if (size == _layoutSize && safeArea == _dialogueSafeArea ||
                size.x <= 0f || size.y <= 0f ||
                Screen.width <= 0 || Screen.height <= 0)
            {
                return;
            }

            _layoutSize = size;
            _dialogueSafeArea = safeArea;

            if (_usesOriginalStyle)
            {
                LayoutOriginalDialogue(root);
                return;
            }

            Rect content = GetDialogueContentRect(root, out float safeAspect);
            float safeLeft = content.xMin - root.rect.xMin;
            float safeRight = root.rect.xMax - content.xMax;
            float safeBottom = content.yMin - root.rect.yMin;
            float safeTop = root.rect.yMax - content.yMax;
            float availableWidth = content.width;

            float fontSize = Mathf.Clamp(availableWidth / BodyFontWidthDivisor,
                NarrowDialogueBodyFontSize,
                DialogueBodyFontSize);
            float fontScale = Mathf.InverseLerp(NarrowDialogueBodyFontSize, DialogueBodyFontSize, fontSize);
            float outer = StandardOuterPadding * Mathf.InverseLerp(MinOuterMarginAspect, MaxOuterMarginAspect, safeAspect);
            float inner = fontSize * InnerTextPaddingEm;
            float gutter = fontSize * PortraitTextGutterEm;
            bool timed = _timedDialogueIndicator != null && _timedDialogueIndicator.gameObject.activeSelf;
            float timerScale = fontSize / DialogueBodyFontSize;
            float timerHeight = 48f * timerScale;
            float bottom = safeBottom + Mathf.Lerp(32f, 40f, fontScale) + (timed ? timerHeight + 8f : 0f);
            float groupWidth = Mathf.Max(0f, availableWidth - outer * 2f);

            Sprite portrait = (_layoutText == _dialogueTextLeft ? _avatarImageLeft : _avatarImageRight).sprite;
            Texture2D sourceTexture = portrait != null ? portrait.texture : null;
            bool stacked = false;
            Vector2 portraitSize = Vector2.zero;
            if (sourceTexture != null)
            {
                float maxSideWidth = groupWidth - inner - gutter - fontSize * MinTextColumnWidthEm;
                float sideWidth = Mathf.Clamp(maxSideWidth, 0f, fontSize * MaxPortraitCanvasWidthEm);
                stacked = sideWidth < fontSize * MinSidePortraitCanvasWidthEm;
                float canvasWidth = stacked ?
                    Mathf.Min(groupWidth, fontSize * MaxStackedPortraitCanvasWidthEm) : sideWidth;

                // Portraits are trimmed to their visible bounds. Scale from the original
                // texture width so hair, headwear and transparent padding do not set the zoom.
                float scale = Mathf.Min(canvasWidth / sourceTexture.width, content.height / portrait.rect.height);
                portraitSize = portrait.rect.size * scale;
            }

            float textSide = outer + inner;
            float portraitSpace = outer + portraitSize.x + gutter;
            float left = safeLeft + (_layoutText == _dialogueTextLeft && !stacked ? portraitSpace : textSide);
            float right = safeRight + (_layoutText == _dialogueTextRight && !stacked ? portraitSpace : textSide);

            _layoutText.fontSize = _layoutText.fontSizeMax = fontSize;
            _layoutText.fontSizeMin = fontSize - 2f;
            string formattedText = FormatDialogueText(_pageText);
            float required = _layoutText.GetPreferredValues(
                formattedText,
                Mathf.Max(40f, size.x - left - right), 0f).y;
            float minBandHeight = Mathf.Lerp(256f, 360f, fontScale);
            float height = Mathf.Max(0f, Mathf.Min(Mathf.Max(minBandHeight, required + bottom + 56f), size.y - safeTop - 24f));
            _dialogueBackgroundImage.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);

            float textTop = Mathf.Max(safeBottom, Mathf.Min(height - 32f, bottom + Mathf.Ceil(required)));
            float textBottom = Mathf.Min(Mathf.Max(safeBottom, bottom - 8f), textTop);

            foreach (var label in new[] { _dialogueTextDefault, _dialogueTextLeft, _dialogueTextRight })
            {
                ((RectTransform)label.transform.parent).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                label.fontSize = label.fontSizeMax = fontSize;
                label.fontSizeMin = fontSize - 2f;
                RectTransform rect = label.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(safeLeft + (label == _dialogueTextLeft && !stacked ? portraitSpace : textSide), textBottom);
                rect.offsetMax = new Vector2(-safeRight - (label == _dialogueTextRight && !stacked ? portraitSpace : textSide), textTop - height);
                label.alignment = TextAlignmentOptions.TopLeft;
                label.useMaxVisibleDescender = false;
            }

            if (timed)
            {
                _timedDialogueIndicator.anchorMin = _timedDialogueIndicator.anchorMax = Vector2.zero;
                _timedDialogueIndicator.pivot = new Vector2(.5f, 0);
                _timedDialogueIndicator.sizeDelta = new Vector2(300f * timerScale, timerHeight);
                _timedDialogueIndicator.anchoredPosition = new Vector2((left + size.x - right) / 2f, safeBottom + 8f);
                _timedDialogueLabel.fontSize = 22f * timerScale;
            }

            float portraitBottom = stacked ? textTop + 16f : safeBottom;
            if (stacked && portraitSize.y > 0f)
            {
                float availableStackedHeight = Mathf.Max(0f, size.y - safeTop - portraitBottom);
                portraitSize *= Mathf.Min(1f, availableStackedHeight / portraitSize.y);
            }

            RectTransform avatarLeft = _avatarImageLeft.rectTransform;
            avatarLeft.anchorMin = avatarLeft.anchorMax = Vector2.zero;
            // This image is mirrored by the prefab.
            avatarLeft.pivot = Vector2.right;
            avatarLeft.anchoredPosition = new Vector2(safeLeft + outer, portraitBottom);
            avatarLeft.sizeDelta = portraitSize;

            RectTransform avatarRight = _avatarImageRight.rectTransform;
            avatarRight.anchorMin = avatarRight.anchorMax = Vector2.right;
            avatarRight.pivot = Vector2.right;
            avatarRight.anchoredPosition = new Vector2(-safeRight - outer, portraitBottom);
            avatarRight.sizeDelta = portraitSize;
            ApplyDialogueText(_layoutText, formattedText, _visibleCharacterCount);
        }
    }
}
