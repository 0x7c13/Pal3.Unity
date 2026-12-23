// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Dialogue
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Engine.Extensions;
    using Engine.Services;
    using Engine.UI;
    using Script;
    using Script.Waiter;
    using State;
    using TMPro;
    using UI;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class DialogueManager
    {
        private sealed class HeadDialogue
        {
            internal MenuTapButton Button;
            internal RectTransform Rect;
            internal PalScriptRunner Owner;
            internal WaitUntilCanceled Waiter;
        }

        private readonly Dictionary<int, HeadDialogue> _heads = new();
        private GameObject _headCanvas;
        private Vector3 _defaultDialoguePosition;
        private ScrollRect _choiceScroll;
        private Vector2 _choiceLayoutSize;
        private Rect _choiceSafeArea;
        private CanvasGroup _nativeDialogueBackground;
        private RectTransform _timedDialogueIndicator;
        private Image _timedDialogueProgress;
        private TextMeshProUGUI _timedDialogueLabel;

        private readonly Dictionary<TextMeshProUGUI, (Material Original, Material Body)> _dialogueShadowMaterials = new();

        private void StyleNativeDialogue()
        {
            _dialogueSkin = new DialogueSkin(_resourceProvider);
            var root = (RectTransform)_dialogueCanvasGroup.transform;
            if (root.TryGetComponent(out RectTransformMaxWidthLimiter limiter))
                limiter.enabled = false;
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            _defaultDialoguePosition = root.localPosition;
            _dialoguePosition = _defaultDialoguePosition;
            _backgroundFrostedGlassImage.enabled = false;
            _nativeDialogueBackground = _dialogueBackgroundImage.gameObject.AddComponent<CanvasGroup>();
            _nativeDialogueBackground.blocksRaycasts = false;
            foreach (var label in new[] { _dialogueTextDefault, _dialogueTextLeft, _dialogueTextRight })
            {
                StyleDialogueBodyShadow(label);
                label.color = DialogueSkin.TextColor;
                label.alignment = TextAlignmentOptions.TopLeft;
                label.useMaxVisibleDescender = false;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.margin = Vector4.zero;
                label.overflowMode = TextOverflowModes.Truncate;
            }
            _portraitFades = new[]
            {
                _avatarImageLeft.gameObject.AddComponent<DialoguePortraitFade>(),
                _avatarImageRight.gameObject.AddComponent<DialoguePortraitFade>(),
            };
            ApplyDialogueStyle(IsOriginalStyleEnabled());
        }

        public void SetTintPreset(int preset)
        {
            if (preset is < 0 or > 3)
                return;
            _dialogueSkin.SetTintPreset(preset);
            if (_layoutText != null && _pageText != null)
            {
                RefreshDialogueText(_layoutText);
            }
        }

        private void StyleDialogueBodyShadow(TextMeshProUGUI label)
        {
            Material original = label.fontSharedMaterial;
            if (original == null || !original.HasProperty(ShaderUtilities.ID_UnderlayColor))
                return;

            // Keep the softened underlay material owned by this manager and shared
            // uniformly across speaker name and body text.
            var body = new Material(original) { name = "Dialogue body shadow" };
            Color shadow = body.GetColor(ShaderUtilities.ID_UnderlayColor);
            shadow.a *= .5f;
            body.SetColor(ShaderUtilities.ID_UnderlayColor, shadow);
            body.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, original.GetFloat(ShaderUtilities.ID_UnderlayOffsetX) * .5f);
            body.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, original.GetFloat(ShaderUtilities.ID_UnderlayOffsetY) * .5f);
            _dialogueShadowMaterials.Add(label, (original, body));
            label.fontSharedMaterial = body;
        }

        private void ApplyDialogueText(TextMeshProUGUI label, string formattedText, int visibleCharacterCount)
        {
            label.text = formattedText;
            label.maxVisibleCharacters = visibleCharacterCount;
            label.ForceMeshUpdate(ignoreActiveState: true);
        }

        private void RefreshDialogueText(TextMeshProUGUI label)
        {
            ApplyDialogueText(label,
                FormatDialogueText(_pageText),
                _visibleCharacterCount);
        }

        private void RevealAllDialogueText(TextMeshProUGUI label, string fullText)
        {
            _visibleCharacterCount = int.MaxValue;
            _visibleDialogueText = fullText;
            if (string.IsNullOrEmpty(label.text) && !string.IsNullOrEmpty(fullText))
            {
                ApplyDialogueText(label, FormatDialogueText(fullText), int.MaxValue);
                return;
            }

            label.maxVisibleCharacters = int.MaxValue;
        }

        private string FormatDialogueText(string text)
        {
            // The original draws the speaker's name like the rest of the text.
            if (_usesOriginalStyle)
                return NativeDialogueLayout.LineHeightTag + text;

            int end = DialogueTextProcessor.SpeakerEnd(text);
            if (end < 0)
                return text;

            string speaker = text[..end];
            string color = ColorUtility.ToHtmlStringRGB(_dialogueSkin.NameColor);
            return $"<color=#{color}>{speaker}</color>" + text[end..];
        }

        private void ClearDialogueBodyShadows()
        {
            foreach (var entry in _dialogueShadowMaterials)
            {
                if (entry.Key != null)
                    entry.Key.fontSharedMaterial = entry.Value.Original;
                Object.Destroy(entry.Value.Body);
            }
            _dialogueShadowMaterials.Clear();
        }

        private void ShowTimedDialogueIndicator()
        {
            if (_timedDialogueIndicator == null)
            {
                _timedDialogueIndicator = new GameObject("Timed dialogue indicator", typeof(RectTransform)).GetComponent<RectTransform>();
                _timedDialogueIndicator.SetParent(_dialogueCanvasGroup.transform, false);
                _timedDialogueIndicator.gameObject.layer = _dialogueCanvasGroup.gameObject.layer;
                var background = new GameObject("Native time frame", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                background.rectTransform.SetParent(_timedDialogueIndicator, false);
                background.rectTransform.anchorMin = Vector2.zero;
                // The original only shows the bar. The other style puts the seconds beside it.
                float labelStart = _usesOriginalStyle ? 0f : 2f / 3f;
                background.rectTransform.anchorMax = new Vector2(_usesOriginalStyle ? 1f : labelStart, 1);
                background.rectTransform.offsetMin = background.rectTransform.offsetMax = Vector2.zero;
                background.sprite = _dialogueSkin.GetTimedDialogueFrame();
                background.raycastTarget = false;
                background.gameObject.layer = _timedDialogueIndicator.gameObject.layer;
                _timedDialogueProgress = new GameObject("Elapsed reaction time", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                _timedDialogueProgress.rectTransform.SetParent(background.transform, false);
                _timedDialogueProgress.rectTransform.anchorMin = new Vector2(6f / 134f, 11f / 32f);
                _timedDialogueProgress.rectTransform.anchorMax = new Vector2(128f / 134f, 22f / 32f);
                _timedDialogueProgress.rectTransform.offsetMin = _timedDialogueProgress.rectTransform.offsetMax = Vector2.zero;
                _timedDialogueProgress.sprite = _dialogueSkin.GetTimedDialogueProgress();
                _timedDialogueProgress.type = Image.Type.Filled;
                _timedDialogueProgress.fillMethod = Image.FillMethod.Horizontal;
                _timedDialogueProgress.fillOrigin = 0;
                _timedDialogueProgress.raycastTarget = false;
                _timedDialogueProgress.gameObject.layer = _timedDialogueIndicator.gameObject.layer;
                _timedDialogueLabel = new GameObject("Reaction time remaining", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
                _timedDialogueLabel.rectTransform.SetParent(_timedDialogueIndicator, false);
                _timedDialogueLabel.enabled = !_usesOriginalStyle;
                _timedDialogueLabel.rectTransform.anchorMin = new Vector2(labelStart, 0);
                _timedDialogueLabel.rectTransform.anchorMax = Vector2.one;
                _timedDialogueLabel.rectTransform.offsetMin = _timedDialogueLabel.rectTransform.offsetMax = Vector2.zero;
                _timedDialogueLabel.font = _dialogueTextDefault.font;
                _timedDialogueLabel.color = DialogueSkin.TextColor;
                _timedDialogueLabel.alignment = TextAlignmentOptions.MidlineRight;
                _timedDialogueLabel.textWrappingMode = TextWrappingModes.NoWrap;
                _timedDialogueLabel.raycastTarget = false;
                _timedDialogueLabel.gameObject.layer = _timedDialogueIndicator.gameObject.layer;
            }

            _timedDialogueIndicator.gameObject.SetActive(true);
            SetFrameOrnamentVisible(false);
            _layoutSize = default;
            UpdateDialogueLayout();
            UpdateTimedDialogueIndicator();
        }

        private void UpdateTimedDialogueIndicator()
        {
            if (_timedDialogueIndicator == null || !_timedDialogueIndicator.gameObject.activeSelf)
                return;

            double elapsed = _reactionElapsed;
            bool expired = ReactionExpired(elapsed);
            int seconds = Mathf.Max(1, Mathf.CeilToInt(LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS - (float)elapsed));
            _timedDialogueProgress.fillAmount = Mathf.Clamp01((float)elapsed / LIMIT_TIME_DIALOGUE_PLAYER_MAX_REACTION_TIME_IN_SECONDS);
            _timedDialogueLabel.text = expired ? "已超时" : $"限时 {seconds}秒";
            if (expired)
            {
                _flashingAnimationCts.Cancel();
                _nativeDialogueBackground.alpha = 1;
            }
        }

        private void HideTimedDialogueIndicator()
        {
            if (_timedDialogueIndicator != null)
                _timedDialogueIndicator.gameObject.SetActive(false);
            SetFrameOrnamentVisible(true);
        }

        private void LayoutNativeChoices()
        {
            var root = (RectTransform)_dialogueSelectionButtonsCanvas.transform;
            var parent = (RectTransform)root.parent;
            Rect safeContent = GetDialogueContentRect(parent);
            bool narrow = safeContent.width < 700;
            float outerPadding = narrow ? 24 : 32;
            float width = Mathf.Min(_selectionButtons.Count > 5 ? 560 : 320, safeContent.width - outerPadding * 2);
            float padding = 14;
            float spacing = 10;
            float rowMinimum = narrow ? 56 : 68;
            float rowPadding = 24;
            float choiceFontSize = narrow ? 24 : 26;
            Vector2 rowInset = new(20, 8);
            NativeDialogueLayout original = default;
            if (_usesOriginalStyle)
            {
                // Choices use the original frame. Rows are taller than the text for touch input.
                original = GetOriginalLayout(parent);
                float scale = original.Scale;
                width = parent.rect.width - original.SafeLeft - original.SafeRight;
                padding = 8 * scale;
                spacing = 4 * scale;
                rowMinimum = 40 * scale;
                rowPadding = 12 * scale;
                choiceFontSize = original.FontSize;
                rowInset = new Vector2(NativeDialogueLayout.ChoiceTextInset * scale - padding, 4 * scale);
            }
            if (_choiceScroll == null)
            {
                root.GetComponent<VerticalLayoutGroup>().enabled = false;
                root.GetComponent<RoundedFrostedGlassImage>().enabled = false;
                StyleChoicePanel();
                root.gameObject.AddComponent<GraphicRaycaster>();
                var viewport = new GameObject("Choice viewport", typeof(RectTransform), typeof(RectMask2D)).GetComponent<RectTransform>();
                viewport.SetParent(root, false);
                viewport.anchorMin = Vector2.zero;
                viewport.anchorMax = Vector2.one;
                var hit = viewport.gameObject.AddComponent<Image>();
                hit.color = Color.clear;
                viewport.gameObject.layer = root.gameObject.layer;
                var content = new GameObject("Choice content", typeof(RectTransform), typeof(VerticalLayoutGroup)).GetComponent<RectTransform>();
                content.SetParent(viewport, false);
                content.gameObject.layer = root.gameObject.layer;
                content.anchorMin = Vector2.up;
                content.anchorMax = Vector2.one;
                content.pivot = Vector2.up;
                var scroll = root.gameObject.AddComponent<NativeMenuScrollRect>();
                scroll.Highlights = _dialogueSkin.Choices;
                root.gameObject.AddComponent<MenuPressMonitor>().Group = scroll.Highlights;
                scroll.CanAcceptInput = CanAcceptChoiceInput;
                _choiceScroll = scroll;
                _choiceScroll.viewport = viewport;
                _choiceScroll.content = content;
                _choiceScroll.horizontal = false;
                _choiceScroll.movementType = ScrollRect.MovementType.Clamped;
            }

            root.anchorMin = root.anchorMax = new Vector2(.5f, .5f);
            root.pivot = new Vector2(.5f, .5f);
            root.anchoredPosition = Vector2.zero;
            _choiceScroll.viewport.offsetMin = new Vector2(padding, padding);
            _choiceScroll.viewport.offsetMax = new Vector2(-padding, -padding);
            var layout = _choiceScroll.content.GetComponent<VerticalLayoutGroup>();
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.spacing = spacing;
            float height = 0;
            RectTransform selectedItem = null;
            foreach (GameObject item in _selectionButtons)
            {
                item.transform.SetParent(_choiceScroll.content, false);
                var button = item.GetComponentInChildren<Button>();
                var buttonRect = (RectTransform)button.transform;
                buttonRect.offsetMin = buttonRect.offsetMax = Vector2.zero;
                var label = button.GetComponentInChildren<TextMeshProUGUI>();
                label.rectTransform.offsetMin = rowInset;
                label.rectTransform.offsetMax = -rowInset;
                label.enableAutoSizing = false;
                label.fontSize = choiceFontSize;
                label.textWrappingMode = TextWrappingModes.Normal;
                var focus = button.GetComponent<DialogueChoiceFocus>();
                if (focus == null)
                {
                    _dialogueSkin.Apply(button, _usesOriginalStyle);
                    focus = button.gameObject.AddComponent<DialogueChoiceFocus>();
                    var row = (RectTransform)item.transform;
                    focus.Selected = () =>
                    {
                        // Restoring navigation can reveal the first row before Submit in the same frame.
                        if (!NativeMenuView.IsPartiallyVisibleInScroll(_choiceScroll, row))
                            focus.RevealedFrame = Time.frameCount;
                        ScrollChoiceIntoView(row);
                    };
                }
                float rowHeight = Mathf.Max(rowMinimum, label.GetPreferredValues(label.text,
                    Mathf.Max(40, width - (padding + rowInset.x) * 2), float.PositiveInfinity).y + rowPadding);
                var element = item.GetComponent<LayoutElement>() ?? item.AddComponent<LayoutElement>();
                element.minHeight = element.preferredHeight = rowHeight;
                element.flexibleHeight = 1;
                height += rowHeight;
                if (_eventSystem.currentSelectedGameObject == button.gameObject)
                    selectedItem = (RectTransform)item.transform;
            }
            height += Mathf.Max(0, _selectionButtons.Count - 1) * layout.spacing;
            Rect safeArea = Screen.safeArea;
            float panelHeight;
            if (_usesOriginalStyle)
            {
                // Without text the choices take its place, otherwise they open above it.
                float scale = original.Scale;
                bool withDialogue = _layoutText != null && _dialogueBackgroundImage.enabled;
                float bottom = withDialogue ? _dialogueBackgroundImage.rectTransform.rect.height + spacing : original.FrameBottom;
                panelHeight = Mathf.Clamp(height + padding * 2,
                    NativeDialogueLayout.FrameHeight * scale, NativeDialogueLayout.ScreenHeight / 2 * scale);
                root.sizeDelta = new Vector2(width, panelHeight);
                root.anchoredPosition = new Vector2((original.SafeLeft - original.SafeRight) / 2,
                    bottom + panelHeight / 2 - parent.rect.height / 2);
                SetReferenceRect(_originalChoiceFrame, Vector2.zero, root.sizeDelta, scale);
            }
            else
            {
                Vector2 minimum = safeContent.min;
                Vector2 maximum = safeContent.max;
                float availableHeight = Mathf.Max(1, maximum.y - minimum.y - outerPadding * 2);
                bool expanded = _selectionButtons.Count > 5 || height + padding * 2 > availableHeight * .56f;
                panelHeight = expanded ? availableHeight : Mathf.Min(height + padding * 2, availableHeight);
                bool withDialogue = !expanded && _layoutText != null && _dialogueBackgroundImage.enabled;
                float preferredCenter = withDialogue ? minimum.y + _dialogueBackgroundImage.rectTransform.rect.height - 32 + panelHeight / 2 :
                    parent.rect.yMin + parent.rect.height * .62f;
                float center = expanded ? (minimum.y + maximum.y) / 2 :
                    Mathf.Clamp(preferredCenter, minimum.y + outerPadding + panelHeight / 2,
                        maximum.y - outerPadding - panelHeight / 2);
                float horizontal = withDialogue ? _layoutText == _dialogueTextRight ? minimum.x + 48 + width / 2 : maximum.x - 48 - width / 2 : parent.rect.center.x;
                horizontal = Mathf.Clamp(horizontal, minimum.x + outerPadding + width / 2, maximum.x - outerPadding - width / 2);
                root.sizeDelta = new Vector2(width, panelHeight);
                root.anchoredPosition = new Vector2(horizontal - parent.rect.center.x, center - parent.rect.center.y);
            }
            _choiceScroll.content.sizeDelta = new Vector2(0, Mathf.Max(height, panelHeight - padding * 2));
            _choiceScroll.content.anchoredPosition = Vector2.zero;
            _choiceScroll.scrollSensitivity = 48;
            _choiceScroll.StopMovement();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_choiceScroll.content);
            _choiceLayoutSize = parent.rect.size;
            _choiceSafeArea = safeArea;
            if (selectedItem != null)
                ScrollChoiceIntoView(selectedItem);
        }

        private void UpdateChoiceLayout()
        {
            if (_selectionButtons.Count > 0 &&
                (_choiceLayoutSize != ((RectTransform)_dialogueSelectionButtonsCanvas.transform.parent).rect.size ||
                 _choiceSafeArea != Screen.safeArea))
                LayoutNativeChoices();
        }

        private void ScrollChoiceIntoView(RectTransform item)
        {
            var viewport = _choiceScroll.viewport;
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, item);
            Vector2 position = _choiceScroll.content.anchoredPosition;
            if (bounds.min.y < viewport.rect.yMin)
                position.y += viewport.rect.yMin - bounds.min.y;
            else if (bounds.max.y > viewport.rect.yMax)
                position.y -= bounds.max.y - viewport.rect.yMax;
            position.y = Mathf.Clamp(position.y, 0, Mathf.Max(0, _choiceScroll.content.rect.height - viewport.rect.height));
            _choiceScroll.StopMovement();
            _choiceScroll.content.anchoredPosition = position;
        }

        public void Execute(DialogueMoveWindowCommand command)
        {
            var parent = (RectTransform)_dialogueCanvasGroup.transform.parent;
            _dialoguePosition = _defaultDialoguePosition + new Vector3(
                command.X * parent.rect.width / 800f, (450 - command.Y) * parent.rect.height / 600f);
            _dialogueCanvasGroup.transform.localPosition = _dialoguePosition;
        }

        public void Execute(DialogueSetFontCommand command)
        {
            // UIRoleDialog::SetFont is empty in both released games.
        }

        public void Execute(DialogueRenderHeadTextCommand command)
        {
            if (command.Slot is < 0 or >= 5)
                return;
            CloseHeadDialogue(command.Slot);
            if (_headCanvas == null)
            {
                _headCanvas = new GameObject("Head dialogues", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                var canvas = _headCanvas.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 60;
                var scaler = _headCanvas.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(800, 600);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            }
            var rect = new GameObject($"Head dialogue {command.Slot}", typeof(RectTransform), typeof(Image), typeof(MenuTapButton))
                .GetComponent<RectTransform>();
            rect.SetParent(_headCanvas.transform, false);
            rect.sizeDelta = new Vector2(180, 50);
            _dialogueSkin.ApplyPanel(rect.GetComponent<Image>());
            var text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            text.rectTransform.SetParent(rect, false);
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.sizeDelta = new Vector2(-12, -8);
            text.font = _dialogueTextDefault.font;
            text.color = DialogueSkin.TextColor;
            text.fontSize = 16;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            text.text = DialogueTextProcessor.GetDisplayText(command.Text, INFORMATION_TEXT_COLOR_HEX);
            var waiter = new WaitUntilCanceled();
            var button = rect.GetComponent<MenuTapButton>();
            var head = new HeadDialogue
            {
                Button = button,
                Rect = rect,
                Owner = _scriptManager.ExecutingScript,
                Waiter = waiter,
            };
            _heads[command.Slot] = head;
            // Continue already advances one bubble. A canceled touch must
            // not leave a second one selected for the same gamepad Submit.
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() =>
            {
                if (!CanCloseHeadDialogueFromUi(command.Slot, head, button))
                {
                    return;
                }

                CloseHeadDialogue(command.Slot);
                ResumeAfterDialogueIfReady();
            });
            UpdateHeadDialogues();
            HoldControlForText(head.Owner);
            if (_selectionWaiter == null)
                Pal3.Instance.Execute(new DialogueRenderingStartedNotification());
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));
        }

        private bool CanCloseHeadDialogueFromUi(int slot, HeadDialogue head, Button button)
        {
            return !_gameStateManager.IsDebugging && !GameTimeProvider.Instance.IsPaused &&
                _gameStateManager.GetCurrentState() == GameState.Cutscene &&
                !_dialogueSelectionButtonsCanvas.enabled &&
                button != null &&
                button.IsInteractable() &&
                button.gameObject.activeInHierarchy &&
                _heads.TryGetValue(slot, out HeadDialogue active) &&
                ReferenceEquals(active, head);
        }

        private void UpdateHeadDialogues()
        {
            var camera = Camera.main;
            if (camera == null || _headCanvas == null)
                return;
            var root = (RectTransform)_headCanvas.transform;
            foreach ((int slot, HeadDialogue head) in _heads)
            {
                var actor = _sceneManager.GetCurrentScene()?.GetActorGameEntity(slot);
                if (actor.IsNullOrDisposed())
                    continue;
                Vector3 screen = camera.WorldToScreenPoint(actor.Transform.Position + Vector3.up * 4);
                head.Rect.gameObject.SetActive(screen.z > 0);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, null, out Vector2 point);
                head.Rect.anchoredPosition = point;
            }
        }

        private void CloseHeadDialogue(int slot)
        {
            if (!_heads.Remove(slot, out HeadDialogue head))
            {
                return;
            }

            if (head.Rect != null)
            {
                if (head.Rect.TryGetComponent(out Button button))
                {
                    button.interactable = false;
                    button.onClick.RemoveAllListeners();
                }

                head.Rect.gameObject.SetActive(false);
                Object.Destroy(head.Rect.gameObject);
            }

            head.Waiter.CancelWait();
        }

        private void ClearHeadDialogues()
        {
            foreach (int slot in _heads.Keys.ToArray())
                CloseHeadDialogue(slot);
            if (_headCanvas != null)
                Object.Destroy(_headCanvas);
            _headCanvas = null;
        }
    }

    internal sealed class DialogueChoiceFocus : MonoBehaviour, ISelectHandler
    {
        internal Action Selected;
        internal int RevealedFrame = -1;

        public void OnSelect(BaseEventData eventData)
        {
            if (eventData is not PointerEventData)
                Selected?.Invoke();
        }
    }
}
