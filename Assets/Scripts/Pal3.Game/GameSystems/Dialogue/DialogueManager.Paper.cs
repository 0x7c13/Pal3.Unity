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
        private DialoguePaperSkin _paperSkin;
        private TextMeshProUGUI _paperText;
        private string _paperFullText;
        private Vector2 _paperLayoutSize;

        private void SetPaperDialoguePage(TextMeshProUGUI text, string fullText)
        {
            _paperText = text;
            _paperFullText = fullText;
            _paperLayoutSize = default;
            UpdatePaperDialogueLayout();
        }

        private void UpdatePaperDialogueLayout()
        {
            if (_paperText == null)
                return;
            var root = (RectTransform)_dialogueCanvasGroup.transform;
            Vector2 size = root.rect.size;
            if (size == _paperLayoutSize || size.x <= 0 || size.y <= 0)
                return;
            _paperLayoutSize = size;

            const float padding = 32;
            float frameInset = DialoguePaperSkin.InnerBorderInset /
                (_dialogueBackgroundImage.pixelsPerUnit * _dialogueBackgroundImage.pixelsPerUnitMultiplier);
            float avatarWidth = Mathf.Min(232, size.x * .24f);
            float avatarInset = avatarWidth + frameInset + 16;
            float left = _paperText == _dialogueTextLeft ? avatarInset : padding;
            float right = _paperText == _dialogueTextRight ? avatarInset : padding;
            float width = Mathf.Max(80, size.x - left - right);
            _paperText.fontSize = _paperText.fontSizeMax;
            float required = _paperText.GetPreferredValues(_paperFullText, width, 0).y + padding * 2;
            float height = Mathf.Min(Mathf.Max(220, required), Mathf.Max(220, size.y * .48f));
            _dialogueBackgroundImage.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);

            foreach (var label in new[] { _dialogueTextDefault, _dialogueTextLeft, _dialogueTextRight })
            {
                ((RectTransform)label.transform.parent).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                float start = label == _dialogueTextLeft ? avatarInset : padding;
                float end = label == _dialogueTextRight ? avatarInset : padding;
                RectTransform rect = label.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(start, padding);
                rect.offsetMax = new Vector2(-end, -padding);
            }

            RectTransform avatarLeft = _avatarImageLeft.rectTransform;
            avatarLeft.anchorMin = avatarLeft.anchorMax = Vector2.zero;
            // The prefab mirrors this image, so its right pivot becomes the visible left edge.
            avatarLeft.pivot = Vector2.right;
            avatarLeft.anchoredPosition = new Vector2(frameInset, frameInset);
            avatarLeft.sizeDelta = new Vector2(avatarWidth, avatarWidth * 2);

            RectTransform avatarRight = _avatarImageRight.rectTransform;
            avatarRight.anchorMin = avatarRight.anchorMax = Vector2.right;
            avatarRight.pivot = Vector2.right;
            avatarRight.anchoredPosition = new Vector2(-frameInset, frameInset);
            avatarRight.sizeDelta = avatarLeft.sizeDelta;
        }
    }
}
