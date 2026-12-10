// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.UI;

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
        private const float MaxPortraitHeightEm = 9.5f;
        private const float MinSidePortraitHeightEm = 6f;
        private const float MaxStackedPortraitHeightEm = 6f;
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

            Image portrait = _layoutText == _dialogueTextLeft ? _avatarImageLeft : _avatarImageRight;
            float ratio = portrait.sprite != null && portrait.sprite.rect.height > 0f ?
                portrait.sprite.rect.width / portrait.sprite.rect.height : 0.8f;
            float maxPortraitHeight = Mathf.Min(fontSize * MaxPortraitHeightEm, content.height);
            float minSidePortraitHeight = fontSize * MinSidePortraitHeightEm;
            float maxSidePortraitWidth = groupWidth - inner - gutter - fontSize * MinTextColumnWidthEm;
            float sidePortraitHeight = maxSidePortraitWidth > 0f && ratio > 0f ?
                Mathf.Min(maxPortraitHeight, maxSidePortraitWidth / ratio) : 0f;
            bool stacked = maxSidePortraitWidth <= 0f || sidePortraitHeight < minSidePortraitHeight;

            float portraitHeight;
            if (stacked)
            {
                float maxStackedHeight = Mathf.Min(fontSize * MaxStackedPortraitHeightEm, content.height);
                portraitHeight = groupWidth > 0f && ratio > 0f ?
                    Mathf.Min(maxStackedHeight, groupWidth / ratio) : 0f;
            }
            else
            {
                portraitHeight = sidePortraitHeight;
            }

            float portraitWidth = portraitHeight * ratio;
            float textSide = outer + inner;
            float portraitSpace = outer + portraitWidth + gutter;
            float left = safeLeft + (_layoutText == _dialogueTextLeft && !stacked ? portraitSpace : textSide);
            float right = safeRight + (_layoutText == _dialogueTextRight && !stacked ? portraitSpace : textSide);

            _layoutText.fontSize = _layoutText.fontSizeMax = fontSize;
            _layoutText.fontSizeMin = fontSize - 2f;
            string formattedText = FormatDialogueText(_layoutText, _pageText, _pageText.Contains('\n'));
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
            if (stacked)
            {
                float availableStackedHeight = Mathf.Max(0f, size.y - safeTop - portraitBottom);
                portraitHeight = Mathf.Min(portraitHeight, availableStackedHeight);
                portraitWidth = portraitHeight * ratio;
            }

            RectTransform avatarLeft = _avatarImageLeft.rectTransform;
            avatarLeft.anchorMin = avatarLeft.anchorMax = Vector2.zero;
            // This image is mirrored by the prefab.
            avatarLeft.pivot = Vector2.right;
            avatarLeft.anchoredPosition = new Vector2(safeLeft + outer, portraitBottom);
            avatarLeft.sizeDelta = new Vector2(portraitWidth, portraitHeight);

            RectTransform avatarRight = _avatarImageRight.rectTransform;
            avatarRight.anchorMin = avatarRight.anchorMax = Vector2.right;
            avatarRight.pivot = Vector2.right;
            avatarRight.anchoredPosition = new Vector2(-safeRight - outer, portraitBottom);
            avatarRight.sizeDelta = avatarLeft.sizeDelta;
            ApplyDialogueText(_layoutText, formattedText, _visibleCharacterCount);
        }
    }
}
