// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using Engine.Services;
    using TMPro;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class DialogueManager
    {
        private const double PageArrowFrameDuration = .3;

        // Laid out in 800x600 reference pixels and scaled as a whole.
        private RectTransform _originalFrame;
#if PAL3
        private Image _originalFrameOrnament;
#endif
        private RectTransform _pageArrowLayer;
        private Image _pageArrow;
        private RectTransform _originalChoiceFrame;

        private void CreateOriginalFrame()
        {
            _originalFrame = CreateFrameRect("Original dialogue frame", _dialogueBackgroundImage.transform);
            _dialogueSkin.ApplyOriginalFrame(_originalFrame);

#if PAL3
            _originalFrameOrnament = CreateFrameImage("Lower rim ornament", _originalFrame, _dialogueSkin.GetClosedTimeBar());
            RectTransform ornament = _originalFrameOrnament.rectTransform;
            ornament.anchorMin = ornament.anchorMax = ornament.pivot = new Vector2(.5f, 0f);
            ornament.sizeDelta = new Vector2(NativeDialogueLayout.TimeBarWidth, NativeDialogueLayout.TimeBarHeight);
            ornament.anchoredPosition = new Vector2(0f, -NativeDialogueLayout.FrameBottomMargin);
#endif

            // The arrow beside a right portrait touches its shoulder and is drawn on top of it.
            _pageArrowLayer = CreateFrameRect("Page arrow layer", _dialogueCanvasGroup.transform);
            _pageArrow = CreateFrameImage("Page arrow", _pageArrowLayer, _dialogueSkin.GetPageArrow(0));
            RectTransform arrow = _pageArrow.rectTransform;
            arrow.anchorMin = arrow.anchorMax = Vector2.right;
            arrow.pivot = Vector2.zero;
            arrow.sizeDelta = Vector2.one * NativeDialogueLayout.PageArrowSize;
            _pageArrow.enabled = false;
        }

        private static RectTransform CreateFrameRect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            return rect;
        }

        private static Image CreateFrameImage(string name, Transform parent, Sprite sprite)
        {
            var image = CreateFrameRect(name, parent).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = sprite != null ? Color.white : Color.clear;
            image.raycastTarget = false;
            return image;
        }

        private static void SetReferenceRect(RectTransform rect, Vector2 position, Vector2 size, float scale)
        {
            rect.localScale = new Vector3(scale, scale, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size / scale;
        }

        private static NativeDialogueLayout GetOriginalLayout(RectTransform root,
            bool hasPortrait = false, bool portraitOnRight = false, bool timed = false)
        {
            Vector2 size = root.rect.size;
            Rect safe = Screen.safeArea;
            float horizontal = size.x / Screen.width;
            float vertical = size.y / Screen.height;
            return new NativeDialogueLayout(size.x, size.y,
                safe.xMin * horizontal, (Screen.width - safe.xMax) * horizontal,
                (Screen.height - safe.yMax) * vertical, safe.yMin * vertical,
                hasPortrait, portraitOnRight, timed);
        }

        private void LayoutOriginalDialogue(RectTransform root)
        {
            Vector2 size = root.rect.size;
            bool onRight = _layoutText == _dialogueTextRight;
            Image avatar = onRight ? _avatarImageRight : _avatarImageLeft;
            Sprite portrait = _layoutText == _dialogueTextDefault ? null : avatar.sprite;
            Texture2D portraitTexture = portrait != null ? portrait.texture : null;
            bool timed = _timedDialogueIndicator != null && _timedDialogueIndicator.gameObject.activeSelf;
            NativeDialogueLayout layout = GetOriginalLayout(root, portraitTexture != null, onRight, timed);

            string formattedText = FormatDialogueText(_pageText);
            _layoutText.fontSize = layout.FontSize;
            float required = _layoutText.GetPreferredValues(formattedText,
                Mathf.Max(40f, size.x - layout.TextLeft - layout.TextRight), 0f).y;
            float frameTop = layout.GetFrameTop(Mathf.Ceil(required));
            float textTop = layout.GetTextTop(frameTop);

            _dialogueBackgroundImage.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, frameTop);
            var framePosition = new Vector2(layout.SafeLeft, layout.FrameBottom);
            var frameSize = new Vector2(size.x - layout.SafeLeft - layout.SafeRight, frameTop - layout.FrameBottom);
            SetReferenceRect(_originalFrame, framePosition, frameSize, layout.Scale);
            SetReferenceRect(_pageArrowLayer, framePosition, frameSize, layout.Scale);
            _pageArrow.rectTransform.anchoredPosition =
                new Vector2(layout.PageArrowOffset, NativeDialogueLayout.PageArrowBottom);

            foreach (TextMeshProUGUI label in new[] { _dialogueTextDefault, _dialogueTextLeft, _dialogueTextRight })
            {
                ((RectTransform)label.transform.parent).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, frameTop);
                label.fontSize = layout.FontSize;
                RectTransform rect = label.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(layout.TextLeft, layout.TextBottom);
                rect.offsetMax = new Vector2(-layout.TextRight, textTop - frameTop);
            }

            if (timed)
            {
                _timedDialogueIndicator.anchorMin = _timedDialogueIndicator.anchorMax = Vector2.zero;
                _timedDialogueIndicator.pivot = new Vector2(.5f, 0f);
                _timedDialogueIndicator.sizeDelta = new Vector2(NativeDialogueLayout.TimeBarWidth,
                    NativeDialogueLayout.TimeBarHeight) * layout.Scale;
                _timedDialogueIndicator.anchoredPosition = new Vector2(
                    (layout.SafeLeft + size.x - layout.SafeRight) / 2f, layout.SafeBottom);
                _timedDialogueLabel.fontSize = 15f * layout.Scale;
            }

            LayoutOriginalPortrait(_avatarImageLeft, onRight ? null : portrait, 1f, layout, frameTop, size.y);
            LayoutOriginalPortrait(_avatarImageRight, onRight ? portrait : null, -1f, layout, frameTop, size.y);
            ApplyDialogueText(_layoutText, formattedText, _visibleCharacterCount);
        }

        /// <summary>
        /// Portraits are drawn at their native size with the outer lower corner of the texture
        /// in the screen corner. The sprite is trimmed, so put its padding back as an offset.
        /// </summary>
        private static void LayoutOriginalPortrait(Image image, Sprite portrait, float direction,
            in NativeDialogueLayout layout, float frameTop, float height)
        {
            RectTransform rect = image.rectTransform;
            // The prefab mirrors the left image, so both sides pivot on their outer edge.
            rect.anchorMin = rect.anchorMax = direction > 0f ? Vector2.zero : Vector2.right;
            rect.pivot = Vector2.right;
            Texture2D texture = portrait != null ? portrait.texture : null;
            if (texture == null)
            {
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = Vector2.zero;
                return;
            }

            float scale = NativeDialogueLayout.PortraitWidth * layout.Scale / texture.width;
            float bottom = layout.Stacked ? frameTop : portrait.rect.yMin * scale;
            scale = Mathf.Min(scale, Mathf.Max(0f, height - bottom) / portrait.rect.height);
            rect.anchoredPosition = new Vector2(direction * (texture.width - portrait.rect.xMax) * scale, bottom);
            rect.sizeDelta = portrait.rect.size * scale;
        }

        private void UpdatePageArrow()
        {
            if (!_usesOriginalStyle)
                return;

            // A timed prompt has no pages and never starts the typing routine.
            bool waiting = _originalFrame.gameObject.activeSelf && _typingRoutine != null &&
                _visibleCharacterCount == int.MaxValue;
            _pageArrow.enabled = waiting;
            if (waiting)
            {
                double time = GameTimeProvider.Instance.TimeSinceStartup;
                _pageArrow.sprite = _dialogueSkin.GetPageArrow((int)(time / PageArrowFrameDuration) % 2);
            }
        }
    }
}
