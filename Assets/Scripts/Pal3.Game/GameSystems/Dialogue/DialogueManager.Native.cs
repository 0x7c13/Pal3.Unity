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
    using Engine.UI;
    using Script;
    using Script.Waiter;
    using TMPro;
    using UI;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class DialogueManager
    {
        private sealed class HeadDialogue
        {
            internal RectTransform Rect;
            internal PalScriptRunner Owner;
            internal WaitUntilCanceled Waiter;
        }

        private readonly Dictionary<int, HeadDialogue> _heads = new();
        private GameObject _headCanvas;
        private Vector3 _defaultDialoguePosition;
        private ScrollRect _choiceScroll;
        private CanvasGroup _nativeDialogueBackground;

        private void StyleNativeDialogue()
        {
            _paperSkin = new DialoguePaperSkin();
            _backgroundFrostedGlassImage.enabled = false;
            _paperSkin.Apply(_dialogueBackgroundImage);
            _nativeDialogueBackground = _dialogueBackgroundImage.gameObject.AddComponent<CanvasGroup>();
            _nativeDialogueBackground.blocksRaycasts = false;
            foreach (var label in new[] { _dialogueTextDefault, _dialogueTextLeft, _dialogueTextRight })
            {
                label.color = DialoguePaperSkin.Ink;
                label.fontSize = 28;
                label.enableAutoSizing = true;
                label.fontSizeMin = 24;
                label.fontSizeMax = 28;
                label.alignment = TextAlignmentOptions.TopLeft;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.lineSpacing = 3;
                label.margin = Vector4.zero;
                label.overflowMode = TextOverflowModes.Truncate;
            }
        }

        private void LayoutNativeChoices()
        {
            var root = (RectTransform)_dialogueSelectionButtonsCanvas.transform;
            var parent = (RectTransform)root.parent;
            float scale = Mathf.Min(parent.rect.width / 800, parent.rect.height / 600);
            float width = Mathf.Min(440 * scale, parent.rect.width - 32 * scale);
            if (_choiceScroll == null)
            {
                root.GetComponent<VerticalLayoutGroup>().enabled = false;
                root.GetComponent<RoundedFrostedGlassImage>().enabled = false;
                root.GetComponent<Image>().material = null;
                _paperSkin.Apply(root.GetComponent<Image>());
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
                _choiceScroll = root.gameObject.AddComponent<ScrollRect>();
                _choiceScroll.viewport = viewport;
                _choiceScroll.content = content;
                _choiceScroll.horizontal = false;
                _choiceScroll.movementType = ScrollRect.MovementType.Clamped;
            }

            root.anchorMin = root.anchorMax = new Vector2(.5f, .62f);
            root.pivot = new Vector2(.5f, .5f);
            root.anchoredPosition = Vector2.zero;
            _choiceScroll.viewport.offsetMin = new Vector2(16, 16) * scale;
            _choiceScroll.viewport.offsetMax = new Vector2(-16, -16) * scale;
            var layout = _choiceScroll.content.GetComponent<VerticalLayoutGroup>();
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            layout.spacing = 10 * scale;
            float height = 0;
            foreach (GameObject item in _selectionButtons)
            {
                item.transform.SetParent(_choiceScroll.content, false);
                var button = item.GetComponentInChildren<Button>();
                var buttonRect = (RectTransform)button.transform;
                buttonRect.offsetMin = buttonRect.offsetMax = Vector2.zero;
                var label = button.GetComponentInChildren<TextMeshProUGUI>();
                label.rectTransform.offsetMin = new Vector2(14, 6) * scale;
                label.rectTransform.offsetMax = new Vector2(-14, -6) * scale;
                label.enableAutoSizing = false;
                label.fontSize = 20 * scale;
                label.textWrappingMode = TextWrappingModes.Normal;
                _paperSkin.Apply(button);
                float rowHeight = Mathf.Max(48 * scale,
                    label.GetPreferredValues(label.text, width - 76 * scale, float.PositiveInfinity).y + 24 * scale);
                var element = item.GetComponent<LayoutElement>() ?? item.AddComponent<LayoutElement>();
                element.minHeight = element.preferredHeight = rowHeight;
                element.flexibleHeight = 0;
                height += rowHeight;
                button.gameObject.AddComponent<DialogueChoiceFocus>().Selected = () => ScrollChoiceIntoView((RectTransform)item.transform);
            }
            height += Mathf.Max(0, _selectionButtons.Count - 1) * layout.spacing;
            root.sizeDelta = new Vector2(width, Mathf.Min(height + 32 * scale, parent.rect.height * .56f));
            _choiceScroll.content.sizeDelta = new Vector2(0, height);
            _choiceScroll.content.anchoredPosition = Vector2.zero;
            _choiceScroll.scrollSensitivity = 36 * scale;
            _choiceScroll.StopMovement();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_choiceScroll.content);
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
            var rect = new GameObject($"Head dialogue {command.Slot}", typeof(RectTransform), typeof(Image), typeof(Button))
                .GetComponent<RectTransform>();
            rect.SetParent(_headCanvas.transform, false);
            rect.sizeDelta = new Vector2(180, 50);
            _paperSkin.Apply(rect.GetComponent<Image>());
            var text = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            text.rectTransform.SetParent(rect, false);
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.sizeDelta = new Vector2(-12, -8);
            text.font = _dialogueTextDefault.font;
            text.color = DialoguePaperSkin.Ink;
            text.fontSize = 16;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            text.text = DialogueTextProcessor.GetDisplayText(command.Text, INFORMATION_TEXT_COLOR_HEX);
            var waiter = new WaitUntilCanceled();
            _heads[command.Slot] = new HeadDialogue { Rect = rect, Owner = _scriptManager.ExecutingScript, Waiter = waiter };
            rect.GetComponent<Button>().onClick.AddListener(() => CloseHeadDialogue(command.Slot));
            UpdateHeadDialogues();
            Pal3.Instance.Execute(new DialogueRenderingStartedNotification());
            Pal3.Instance.Execute(new ScriptRunnerAddWaiterRequest(waiter));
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
                return;
            head.Waiter.CancelWait();
            Object.Destroy(head.Rect.gameObject);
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

        public void OnSelect(BaseEventData eventData)
        {
            if (eventData is not PointerEventData)
                Selected?.Invoke();
        }
    }
}
