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
        private const int DialogueSpeakerFontSize = 36;
        private const int NarrowDialogueSpeakerFontSize = 22;

        private DialogueSkin _dialogueSkin;
        private TextMeshProUGUI _layoutText;
        private string _pageText;
        private string _visibleDialogueText = string.Empty;
        private bool _visibleHasSpeaker;
        private Vector2 _layoutSize;
        private Rect _dialogueSafeArea;

        private static Rect GetDialogueContentRect(RectTransform root)
        {
            Rect safe = Screen.safeArea;
            Vector2 size = root.rect.size;
            float safeWidth = safe.width * size.x / Screen.width;
            float safeHeight = safe.height * size.y / Screen.height;
            float width = Mathf.Min(safeWidth, safeHeight * 16f / 9f);
            return new Rect(root.rect.xMin + safe.xMin * size.x / Screen.width + (safeWidth - width) / 2,
                root.rect.yMin + safe.yMin * size.y / Screen.height, width, safeHeight);
        }

        private void SetDialoguePage(TextMeshProUGUI text, string fullText)
        {
            _layoutText = text;
            _pageText = fullText;
            _layoutSize = default;
            UpdateDialogueLayout();
        }

        private void UpdateDialogueLayout()
        {
            if (_layoutText == null)
                return;
            var root = (RectTransform)_dialogueCanvasGroup.transform;
            Vector2 size = root.rect.size;
            Rect safeArea = Screen.safeArea;
            if (size == _layoutSize && safeArea == _dialogueSafeArea || size.x <= 0 || size.y <= 0)
                return;
            _layoutSize = size;
            _dialogueSafeArea = safeArea;

            Rect content = GetDialogueContentRect(root);
            float safeLeft = content.xMin - root.rect.xMin;
            float safeRight = root.rect.xMax - content.xMax;
            float safeBottom = content.yMin - root.rect.yMin;
            float safeTop = root.rect.yMax - content.yMax;
            float availableWidth = content.width;
            bool narrow = availableWidth < 700;
            bool stacked = availableWidth < 340;
            float side = narrow ? 0 : 88;
            float bottom = safeBottom + (narrow ? 32 : 40);
            float portraitInset = narrow ? 0 : 72;
            Image portrait = _layoutText == _dialogueTextLeft ? _avatarImageLeft : _avatarImageRight;
            float ratio = portrait.sprite != null ? portrait.sprite.rect.width / portrait.sprite.rect.height : .8f;
            float portraitHeight = 360;
            float portraitWidth = Mathf.Min(portraitHeight * ratio, availableWidth * (narrow ? .40f : .27f));
            portraitHeight = portraitWidth / ratio;
            if (stacked)
            {
                portraitHeight = Mathf.Min(portraitHeight, 160);
                portraitWidth = portraitHeight * ratio;
            }
            float portraitSpace = portraitInset + portraitWidth + (narrow ? 12 : 32);
            float left = safeLeft + (_layoutText == _dialogueTextLeft && !stacked ? portraitSpace : side);
            float right = safeRight + (_layoutText == _dialogueTextRight && !stacked ? portraitSpace : side);
            float fontSize = narrow ? NarrowDialogueBodyFontSize : DialogueBodyFontSize;
            _layoutText.fontSize = _layoutText.fontSizeMax = fontSize;
            _layoutText.fontSizeMin = fontSize - 2;
            float required = _layoutText.GetPreferredValues(
                FormatDialogueText(_layoutText, _pageText, _pageText.Contains('\n')),
                Mathf.Max(40, size.x - left - right), 0).y;
            float height = Mathf.Min(Mathf.Max(narrow ? 256 : 360, required + bottom + 56), size.y - safeTop - 24);
            _dialogueBackgroundImage.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);

            foreach (var label in new[] { _dialogueTextDefault, _dialogueTextLeft, _dialogueTextRight })
            {
                ((RectTransform)label.transform.parent).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                label.fontSize = label.fontSizeMax = fontSize;
                label.fontSizeMin = fontSize - 2;
                RectTransform rect = label.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(safeLeft + (label == _dialogueTextLeft && !stacked ? portraitSpace : side), bottom);
                rect.offsetMax = new Vector2(-safeRight - (label == _dialogueTextRight && !stacked ? portraitSpace : side), -32);
                label.alignment = TextAlignmentOptions.BottomLeft;
            }

            float portraitBottom = stacked ? bottom + required + 16 : safeBottom;
            RectTransform avatarLeft = _avatarImageLeft.rectTransform;
            avatarLeft.anchorMin = avatarLeft.anchorMax = Vector2.zero;
            // This image is mirrored by the prefab.
            avatarLeft.pivot = Vector2.right;
            avatarLeft.anchoredPosition = new Vector2(safeLeft + portraitInset, portraitBottom);
            // Shrink the portrait while preserving the text column and edge alignment.
            avatarLeft.sizeDelta = new Vector2(portraitWidth, portraitHeight) * .8f;

            RectTransform avatarRight = _avatarImageRight.rectTransform;
            avatarRight.anchorMin = avatarRight.anchorMax = Vector2.right;
            avatarRight.pivot = Vector2.right;
            avatarRight.anchoredPosition = new Vector2(-safeRight - portraitInset, portraitBottom);
            avatarRight.sizeDelta = avatarLeft.sizeDelta;
            SetDialogueText(_layoutText, _visibleDialogueText, _visibleHasSpeaker);
        }
    }
}
