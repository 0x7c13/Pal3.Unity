// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using Data;
    using NativeMenus;
    using TMPro;
    using UnityEngine;
    using Object = UnityEngine.Object;

    internal sealed class NativeInformationView : IDisposable
    {
        private const float MessageLifetimeSeconds = 4f;
        private const float HeadFadeStartSeconds = 1.5f;
        private const float HeadFadeDurationSeconds = 2.5f;
        private const float HeadStartY = 40f;
        private const float HeadLineMinHeight = 24f;
        private const float MaxMessageWidth = 640f;
        private const float MessageCenterX = -40f;
        private const float HeadMaxTextWidth = MaxMessageWidth - HeadBackdropHorizontalPadding;
        private const float HeadBackdropHorizontalPadding = 64f;
        private const float HeadBackdropVerticalPadding = 14f;

        private sealed class HeadMessage
        {
            internal TextMeshProUGUI Text;
            internal float Width;
            internal float Height;
            internal float Age;
        }

        private readonly NativeMenuArt _art;
        private readonly RectTransform _root;
        private readonly RectTransform _note;
        private readonly TextMeshProUGUI _noteText;
        private readonly RectTransform _headBackdrop;
        private readonly CanvasGroup _headBackdropGroup;
        private readonly TextMeshProUGUI _template;
        private readonly List<HeadMessage> _messages = new();
        private float _noteAge = MessageLifetimeSeconds;

        internal NativeInformationView(GameResourceProvider resources, CanvasGroup templateGroup, TextMeshProUGUI template)
        {
            _art = new NativeMenuArt(resources);
            _template = template;
            _root = MakeRect("Native information", (RectTransform)templateGroup.transform.parent);
            _root.anchorMin = _root.anchorMax = Vector2.one * .5f;
            _root.pivot = Vector2.one * .5f;
            _root.sizeDelta = new Vector2(800, 600);
            var group = _root.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            _headBackdrop = MakeRect("Head backdrop", _root);
            NativeMenuSkin.Frame(_headBackdrop, _art);
            _headBackdropGroup = _headBackdrop.gameObject.AddComponent<CanvasGroup>();
            _headBackdropGroup.blocksRaycasts = false;
            _headBackdropGroup.interactable = false;
            _headBackdropGroup.alpha = 0f;
            _headBackdrop.gameObject.SetActive(false);

            _note = MakeRect("Native note", _root);
            NativeMenuSkin.Frame(_note, _art, 24);
            _noteText = MakeText("Note text", _note);
            _noteText.color = new Color32(255, 255, 250, 255);
            _noteText.alignment = TextAlignmentOptions.Center;
            _noteText.margin = new Vector4(30, 8, 30, 8);
            _noteText.rectTransform.anchorMin = Vector2.zero;
            _noteText.rectTransform.anchorMax = Vector2.one;
            _noteText.rectTransform.offsetMin = _noteText.rectTransform.offsetMax = Vector2.zero;
            _note.gameObject.SetActive(false);
            Update(0);
        }

        private static RectTransform MakeRect(string name, RectTransform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.pivot = new Vector2(.5f, 1);
            return rect;
        }

        private TextMeshProUGUI MakeText(string name, RectTransform parent)
        {
            var text = Object.Instantiate(_template, parent, false);
            text.name = name;
            text.enabled = true;
            text.gameObject.SetActive(true);
            text.fontSize = 20;
            text.enableAutoSizing = false;
            text.richText = false;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            text.margin = Vector4.zero;
            text.raycastTarget = false;
            return text;
        }

        internal bool HasActiveMessages => _note.gameObject.activeSelf || _messages.Count != 0;

        internal void ClearNote() => HideNote();

        internal void Note(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            ClearHeadMessages();
            _noteText.text = message;
            // TMP preferred sizes already include the text's internal margins.
            float horizontalMargin = _noteText.margin.x + _noteText.margin.z;
            Vector2 preferred = _noteText.GetPreferredValues(message, MaxMessageWidth - horizontalMargin, 0);
            float width = Mathf.Clamp(preferred.x, 64, MaxMessageWidth);
            float height = Mathf.Max(48, _noteText.GetPreferredValues(message, width - horizontalMargin, 0).y);
            _note.sizeDelta = new Vector2(width, height);
            _note.anchoredPosition = new Vector2(MessageCenterX, -24);
            _noteAge = 0;
            _note.gameObject.SetActive(true);
        }

        internal void Head(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            HideNote();
            TextMeshProUGUI text = MakeText("Head message", _root);
            RectTransform rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.pivot = new Vector2(.5f, 1);
            text.text = message;
            Vector2 preferred = text.GetPreferredValues(message, HeadMaxTextWidth, 0);
            float width = Mathf.Min(HeadMaxTextWidth, preferred.x);
            float height = Mathf.Max(HeadLineMinHeight, preferred.y);
            rect.sizeDelta = new Vector2(HeadMaxTextWidth, height);
            text.color = Color.white;
            text.alignment = TextAlignmentOptions.Top;
            _messages.Add(new HeadMessage
            {
                Text = text,
                Width = width,
                Height = height,
            });
            LayoutHeadMessages(1f);
        }

        internal void Update(float deltaTime)
        {
            var parent = (RectTransform)_root.parent;
            Rect safe = Screen.safeArea;
            float screenWidth = Mathf.Max(1f, Screen.width);
            float screenHeight = Mathf.Max(1f, Screen.height);
            float width = parent.rect.width * safe.width / screenWidth;
            float height = parent.rect.height * safe.height / screenHeight;
            float scale = Mathf.Min(width / 800f, height / 600f);
            _root.localScale = Vector3.one * scale;
            _root.anchoredPosition = new Vector2(
                (safe.center.x / screenWidth - .5f) * parent.rect.width,
                (safe.center.y / screenHeight - .5f) * parent.rect.height);
            float step = Mathf.Max(0f, deltaTime);
            _noteAge += step;
            if (_noteAge >= MessageLifetimeSeconds)
            {
                HideNote();
            }

            bool removed = false;
            float maxAlpha = 0f;
            for (int i = _messages.Count - 1; i >= 0; i--)
            {
                HeadMessage message = _messages[i];
                message.Age += step;
                if (message.Age >= MessageLifetimeSeconds)
                {
                    message.Text.gameObject.SetActive(false);
                    Object.Destroy(message.Text.gameObject);
                    _messages.RemoveAt(i);
                    removed = true;
                }
                else
                {
                    float alpha = 1f - Mathf.Clamp01((message.Age - HeadFadeStartSeconds) / HeadFadeDurationSeconds);
                    message.Text.alpha = alpha;
                    maxAlpha = Mathf.Max(maxAlpha, alpha);
                }
            }

            if (_messages.Count == 0)
            {
                _headBackdrop.gameObject.SetActive(false);
                _headBackdropGroup.alpha = 0f;
            }
            else if (removed)
            {
                LayoutHeadMessages(maxAlpha);
            }
            else
            {
                _headBackdropGroup.alpha = maxAlpha;
            }
        }

        internal void Clear()
        {
            HideNote();
            ClearHeadMessages();
        }

        private void HideNote()
        {
            _noteAge = MessageLifetimeSeconds;
            _note.gameObject.SetActive(false);
        }

        private void ClearHeadMessages()
        {
            foreach (HeadMessage message in _messages)
            {
                message.Text.gameObject.SetActive(false);
                Object.Destroy(message.Text.gameObject);
            }

            _messages.Clear();
            _headBackdrop.gameObject.SetActive(false);
            _headBackdropGroup.alpha = 0f;
        }

        private void LayoutHeadMessages(float maxAlpha)
        {
            if (_messages.Count == 0)
            {
                _headBackdrop.gameObject.SetActive(false);
                _headBackdropGroup.alpha = 0f;
                return;
            }

            float y = HeadStartY;
            float maxWidth = 0f;
            for (int i = 0; i < _messages.Count; i++)
            {
                HeadMessage message = _messages[i];
                message.Text.rectTransform.anchoredPosition = new Vector2(MessageCenterX, -y);
                y += message.Height;
                maxWidth = Mathf.Max(maxWidth, message.Width);
            }

            float totalHeight = y - HeadStartY;
            float backdropWidth = Mathf.Clamp(maxWidth + HeadBackdropHorizontalPadding, 64f, MaxMessageWidth);
            float backdropHeight = totalHeight + HeadBackdropVerticalPadding * 2f;
            _headBackdrop.sizeDelta = new Vector2(backdropWidth, backdropHeight);
            _headBackdrop.anchoredPosition = new Vector2(MessageCenterX, -(HeadStartY - HeadBackdropVerticalPadding));
            _headBackdropGroup.alpha = maxAlpha;
            _headBackdrop.gameObject.SetActive(true);
        }

        public void Dispose()
        {
            Object.Destroy(_root.gameObject);
            _art.Dispose();
        }
    }
}
