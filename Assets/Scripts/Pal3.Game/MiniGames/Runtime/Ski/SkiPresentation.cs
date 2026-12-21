// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.IO;
    using System.Text;
    using TMPro;
    using UI.NativeMenus;
    using Style = MiniGamePanel.Style;
    using UnityEngine;
    using UnityEngine.UI;

    internal sealed class SkiActions
    {
        internal Action Acknowledge, Jump, Accelerate, Cancel, AbandonRewards;
        internal Func<bool> CanAcknowledge;
    }

    // A view of the round only: the session owns simulation, state transitions,
    // clocks, inventory and sounds. All artwork remains screen-owned.
    internal sealed class SkiPresentation : IDisposable
    {
        private const float PickupLineHeight = 32f;
        private const float InstructionOffset = 62f;
        private static readonly Color Gold = new Color32(255, 222, 155, 255);
        private static readonly Color Ivory = new Color32(255, 249, 229, 255);
        private readonly MiniGameModelStage _stage;
        private readonly RectTransform _messageContent;
        private readonly RectTransform _confirmFace;
        private readonly TextMeshProUGUI _confirm;
        private readonly RectTransform _boostCaption;
        private readonly TextMeshProUGUI _boostHint;
        private Vector2 _safeSize;
        private SkiRoundMode? _displayedMode;
        private readonly MiniGameScreen _screen;
        private readonly SkiRoundState _state;
        private readonly string[] _resultLabels;
        private readonly Func<int, string> _itemName;
        private readonly string _pickupPrefix;
        private readonly TextMeshProUGUI[] _pickups = new TextMeshProUGUI[3];
        private readonly RectTransform _pickupFrame;
        private readonly CanvasGroup _pickupBackground;
        private readonly SkiActions _actions;
        private readonly IDisposable _layout;
        private readonly RectTransform _root;
        private readonly Image _fade;
        private readonly Image _timeBackground;
        private readonly Image[] _digits = new Image[2];
        private readonly Sprite[] _numberSprites = new Sprite[10];
        private readonly Sprite[] _warningSprites = new Sprite[2];
        private readonly Image _warning;
        private readonly MiniGameButton _modal;
        private readonly RectTransform _note;
        private readonly RectTransform _instructionHints;
        private readonly Button _jump;
        private readonly Button _accelerate;
        private readonly Button _cancel;
        private readonly Button _abandon;
        private bool _overflow;
        private bool _disposed;

        internal SkiPresentation(MiniGameScreen screen, MiniGameModelStage stage, SkiRoundState state,
            string[] resultLabels, string pickupPrefix, Func<int, string> itemName, SkiActions actions)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _stage = stage;
            _resultLabels = CopyText(resultLabels, 6, nameof(resultLabels));
            _itemName = itemName ?? throw new ArgumentNullException(nameof(itemName));
            _pickupPrefix = !string.IsNullOrWhiteSpace(pickupPrefix) ? pickupPrefix : throw new ArgumentException("Missing Ski pickup text.", nameof(pickupPrefix));
            _actions = actions ?? throw new ArgumentNullException(nameof(actions));
            Sprite time = RequiredArt(@"SubGame\Skee\SkeeTimeBk.tga");
            for (int index = 0; index < _warningSprites.Length; index++)
                _warningSprites[index] = RequiredArt(@"SubGame\Skee\sb" + index + ".tga");
            for (int index = 0; index < _numberSprites.Length; index++)
                _numberSprites[index] = RequiredArt(@"SubGame\Appraise\Number\" + index + ".tga");
            for (int piece = 0; piece < 8; piece++)
                RequiredArt(@"UI\Flex\Note" + piece + ".tga");

            _layout = screen.UseSkiLayout();
            try
            {
                _root = MiniGameScreen.Rect("Native ski", screen.Root, new Vector2(800, 600), Vector2.zero);
                // The scene, fade and pointer share one full-screen rectangle. The HUD
                // stays relative to the safe-area center even with asymmetric insets.
                _fade = Artwork("Ski world input", _root, new Rect(0, 0, 800, 600), null);
                _fade.raycastTarget = true;
                var pointer = _fade.gameObject.AddComponent<MiniGamePointer>();
                pointer.IsInputBlocked = () => screen.IsInputBlocked;
                pointer.Pressed = _ => _actions.Accelerate?.Invoke();
                _timeBackground = Artwork("Native timer", _root, new Rect(681, 0, 119, 92), time);
                _digits[0] = Artwork("Seconds tens", _root, new Rect(729, 16, 32, 24), _numberSprites[5]);
                _digits[1] = Artwork("Seconds units", _root, new Rect(729, 40, 32, 24), _numberSprites[9]);
                _warning = Artwork("Snowball warning", _root, new Rect(644, 200, 56, 64), _warningSprites[0]);

                _pickupFrame = MiniGameScreen.Rect("Ski pickup frame", _root, new Vector2(300, 49), Position(new Rect(250, 5, 300, 49)));
                NativeMenuSkin.Frame(_pickupFrame, screen.Art);
                _pickupBackground = _pickupFrame.gameObject.AddComponent<CanvasGroup>();
                _pickupBackground.blocksRaycasts = false;
                for (int index = 0; index < _pickups.Length; index++)
                {
                    var label = screen.Label(string.Empty, _root, new Vector2(736, PickupLineHeight), Vector2.zero, 20);
                    label.name = "Native ski pickup" + index;
                    // Fallback Chinese glyphs can exceed the nominal font size.
                    label.overflowMode = TextOverflowModes.Overflow;
                    label.raycastTarget = false;
                    label.alignment = TextAlignmentOptions.Center;
                    label.textWrappingMode = TextWrappingModes.NoWrap;
                    _pickups[index] = label;
                }

                _jump = ActionButton("Ski jump", Localized("跳跃", "跳躍"), new Vector2(142, 74), Style.Jump,
                    () => _actions.Jump?.Invoke(), SkiRoundMode.Running);
                _accelerate = ActionButton("Ski accelerate", "加速", new Vector2(142, 74), Style.Boost,
                    () => _actions.Accelerate?.Invoke(), SkiRoundMode.Running);
                _boostCaption = MiniGameScreen.Rect("Boost hint", _root, new Vector2(120, 32), Vector2.zero);
                _boostHint = Caption(_boostCaption, Style.Caption, Localized("后半程开启", "後半程開啟"), 16);
                _cancel = ActionButton("Ski end", Localized("结束", "結束"), new Vector2(94, 54), Style.Button,
                    () => _actions.Cancel?.Invoke(), SkiRoundMode.Running);

                RectTransform modalRoot = MiniGameScreen.Rect("Ski message", _root, new Vector2(800, 600), Vector2.zero);
                var surface = modalRoot.gameObject.AddComponent<Image>();
                surface.color = Color.clear;
                surface.raycastTarget = true;
                _modal = modalRoot.gameObject.AddComponent<MiniGameButton>();
                _modal.IsInputBlocked = () => _screen.IsInputBlocked;
                _modal.targetGraphic = surface;
                _modal.transition = Selectable.Transition.None;
                _modal.navigation = new Navigation { mode = Navigation.Mode.None };
                _modal.PressOnPointerDown = () => true;
                _modal.IgnorePointerPress = () => !CanAcceptModal();
                _modal.onClick.AddListener(() =>
                {
                    if (CanInvoke(_modal) && IsModalMode && CanAcceptModal())
                        _actions.Acknowledge?.Invoke();
                });
                _messageContent = MiniGameScreen.Rect("Ski card", modalRoot, Vector2.zero, Vector2.zero);
                _note = MiniGameScreen.Rect("Native note", _messageContent, Vector2.zero, Vector2.zero);
                MiniGamePanel.Add(_note, Style.Dialog);
                _instructionHints = MiniGameScreen.Rect("Modern input hints", _messageContent,
                    new Vector2(526, 42), new Vector2(0, InstructionOffset - 41));
                Caption(_instructionHints, Style.Caption, Application.isMobilePlatform
                    ? Localized("右下方轻点跳跃　·　后半程连点左下方加速", "右下方輕點跳躍　·　後半程連點左下方加速")
                    : Localized("跳跃   右键 / 空格 / 手柄 A　　 加速   左键 / E / 手柄 X", "跳躍   右鍵 / 空格 / 手把 A　　 加速   左鍵 / E / 手把 X"), 17);
                _confirmFace = MiniGameScreen.Rect("Confirm", _messageContent, new Vector2(176, 48), Vector2.zero);
                _confirm = Caption(_confirmFace, Style.Primary, string.Empty, 20);
                _abandon = ActionButton("Ski abandon rewards", Localized("放弃奖励并继续", "放棄獎勵並繼續"), new Vector2(192, 60), Style.Button,
                    () =>
                    {
                        if (_overflow && CanAcceptModal())
                            _actions.AbandonRewards?.Invoke();
                    }, SkiRoundMode.Result, _messageContent);
                // This optional result action obeys the same fresh modal edge gate.
                var abandonPointer = (MiniGameButton)_abandon;
                abandonPointer.PressOnPointerDown = () => true;
                abandonPointer.IgnorePointerPress = () => !CanAcceptModal();
                Refresh();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private string Localized(string simplified, string traditional) =>
            _screen.Resources.Codepage == 950 ? traditional : simplified;

        private static string[] CopyText(string[] values, int count, string parameter)
        {
            if (values == null || values.Length != count)
                throw new ArgumentException("Unexpected Ski text entry count.", parameter);
            var copy = (string[])values.Clone();
            foreach (string value in copy)
                if (string.IsNullOrWhiteSpace(value))
                    throw new ArgumentException("Ski text cannot be empty.", parameter);
            return copy;
        }

        private Sprite RequiredArt(string path) => _screen.Art.Get(path, 0) ??
            throw new FileNotFoundException("Missing native Ski artwork.", path);

        private static Vector2 Position(Rect rect) => new(rect.center.x - 400, 300 - rect.center.y);

        private static void Place(RectTransform transform, Rect rect)
        {
            transform.sizeDelta = rect.size;
            transform.anchoredPosition = Position(rect);
        }

        private static Image Artwork(string name, Transform parent, Rect rect, Sprite sprite)
        {
            var image = MiniGameScreen.Rect(name, parent, rect.size, Position(rect)).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = UnityEngine.UI.Image.Type.Simple;
            image.color = Color.white;
            image.raycastTarget = false;
            return image;
        }

        private bool IsModalMode => _state.Mode is SkiRoundMode.Instructions or SkiRoundMode.Result;

        private bool CanAcceptModal() => !_disposed && _screen.CanAcceptInput && IsModalMode &&
            _state.CanAcceptModal && _actions.CanAcknowledge?.Invoke() == true;

        private bool CanInvoke(Button button) => !_disposed && _screen.CanAcceptInput &&
            _root != null && _root.gameObject.activeInHierarchy && button != null &&
            button.isActiveAndEnabled && button.IsInteractable();

        private TextMeshProUGUI Caption(RectTransform container, Style style, string text, int fontSize)
        {
            MiniGamePanel.Add(container, style);
            var label = _screen.Label(text, container, container.sizeDelta, Vector2.zero, fontSize);
            label.color = Ivory;
            return label;
        }

        private Button ActionButton(string name, string caption, Vector2 size, Style style, Action action,
            SkiRoundMode mode, Transform parent = null)
        {
            Button button = _screen.Button(caption, Vector2.zero, () => { }, size.x);
            button.name = name;
            var rect = (RectTransform)button.transform;
            rect.SetParent(parent ?? _root, false);
            rect.sizeDelta = size;
            var image = button.GetComponent<Image>();
            image.sprite = null;
            image.color = Color.clear;
            var face = MiniGamePanel.Add(rect, style);
            face.rectTransform.sizeDelta = new Vector2(-12, -12);
            button.targetGraphic = face;
            var label = button.GetComponentInChildren<TextMeshProUGUI>();
            label.color = Ivory;
            if (style is Style.Jump or Style.Boost)
            {
                label.rectTransform.anchoredPosition = new Vector2(14, 0);
                label.fontSize = 23;
                ((MiniGameButton)button).PressOnPointerDown = () => true;
            }
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() =>
            {
                if (CanInvoke(button) && _state.Mode == mode)
                    action();
            });
            return button;
        }

        private void UpdateViewport()
        {
            RectTransform root = _screen.Root;
            float scale = root.localScale.x;
            if (scale <= 0)
                return;
            Canvas canvas = _screen.Canvas;
            Vector2 size = _screen.IsManual ? root.sizeDelta : ((RectTransform)canvas.transform).rect.size / scale;
            if (size.x <= 0 || size.y <= 0)
                return;
            Vector2 offset = -root.anchoredPosition / scale;
            if (_fade.rectTransform.sizeDelta != size || _fade.rectTransform.anchoredPosition != offset)
            {
                _stage.ResizeView(size, offset);
                _fade.rectTransform.sizeDelta = size;
                _fade.rectTransform.anchoredPosition = offset;
                var surface = (RectTransform)_modal.transform;
                surface.sizeDelta = size;
                surface.anchoredPosition = offset;
                _messageContent.anchoredPosition = -offset;
            }

            Vector2 safe = _screen.IsManual ? size : Screen.safeArea.size / (canvas.scaleFactor * scale);
            if (safe.x <= 0 || safe.y <= 0)
                safe = size;
            if (_safeSize == safe)
                return;
            _safeSize = safe;
            float right = safe.x * .5f;
            float top = safe.y * .5f;
            _timeBackground.rectTransform.anchoredPosition = new Vector2(right - 59.5f, top - 46);
            _digits[0].rectTransform.anchoredPosition = new Vector2(right - 55, top - 28);
            _digits[1].rectTransform.anchoredPosition = new Vector2(right - 55, top - 52);
            _warning.rectTransform.anchoredPosition = new Vector2(right - 128, 68);
            ((RectTransform)_cancel.transform).anchoredPosition = new Vector2(58 - right, top - 36);
            ((RectTransform)_jump.transform).anchoredPosition = new Vector2(right - 94, 58 - top);
            ((RectTransform)_accelerate.transform).anchoredPosition = new Vector2(94 - right, 58 - top);
            _boostCaption.anchoredPosition = new Vector2(94 - right, 112 - top);
        }

        internal void Refresh(bool overflow = false)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            UpdateViewport();
            RefreshPickups();
            bool instructions = _state.Mode == SkiRoundMode.Instructions;
            bool running = _state.Mode == SkiRoundMode.Running;
            bool result = _state.Mode == SkiRoundMode.Result;
            float fade = _state.Mode is SkiRoundMode.Finishing or SkiRoundMode.Result
                ? _state.ExitFadeAlpha : _state.EntryFadeAlpha;
            _fade.color = new Color(0, 0, 0, fade);
            _timeBackground.gameObject.SetActive(!instructions && !result);
            for (int index = 0; index < _digits.Length; index++)
                _digits[index].gameObject.SetActive(!instructions && !result);
            _digits[0].sprite = _numberSprites[_state.Seconds / 10];
            _digits[1].sprite = _numberSprites[_state.Seconds % 10];
            _warning.sprite = _warningSprites[_state.WarningFrame];
            _warning.gameObject.SetActive(running && _state.WarningVisible && !Application.isMobilePlatform);
            _jump.gameObject.SetActive(running);
            _accelerate.gameObject.SetActive(running);
            _accelerate.interactable = running && _state.WarningVisible;
            _boostCaption.gameObject.SetActive(running);
            _boostHint.text = _state.WarningVisible ? Localized("连点加速", "連點加速") : Localized("后半程开启", "後半程開啟");
            _cancel.gameObject.SetActive(running);
            _modal.gameObject.SetActive(IsModalMode);
            _modal.interactable = CanAcceptModal();
            _confirm.color = _modal.interactable ? Ivory : new Color32(179, 202, 213, 255);
            _abandon.interactable = result && overflow && _modal.interactable;
            if (_displayedMode == _state.Mode && _overflow == overflow)
                return;
            _displayedMode = _state.Mode;
            _overflow = overflow;
            _instructionHints.gameObject.SetActive(instructions);
            _abandon.gameObject.SetActive(result && overflow);
            _screen.Status.gameObject.SetActive(IsModalMode);
            if (IsModalMode)
                ShowMessage(instructions, overflow);
        }

        private void ShowMessage(bool instructions, bool overflow)
        {
            TextMeshProUGUI status = _screen.Status;
            status.fontSize = 27;
            status.color = Gold;
            status.alignment = TextAlignmentOptions.Center;
            status.textWrappingMode = TextWrappingModes.Normal;
            status.overflowMode = TextOverflowModes.Overflow;
            status.margin = Vector4.zero;
            status.transform.SetAsLastSibling();
            _note.anchoredPosition = instructions ? Vector2.up * InstructionOffset : Vector2.zero;
            _confirm.text = instructions ? Localized("开始滑雪", "開始滑雪") :
                overflow ? Localized("重新领取", "重新領取") : Localized("继续", "繼續");
            if (instructions)
            {
                _note.sizeDelta = new Vector2(580, 306);
                status.rectTransform.sizeDelta = new Vector2(536, 142);
                status.rectTransform.anchoredPosition = new Vector2(0, InstructionOffset + 69);
                string title = Localized("冰风谷 · 滑雪", "冰風谷 · 滑雪");
                string instructionsText = Localized(
                    "跳跃避开岩石，收集宝物。后半程连点加速甩开雪球。\n在倒计时结束前抵达终点。",
                    "跳躍避開岩石，收集寶物。後半程連點加速甩開雪球。\n在倒計時結束前抵達終點。");
                status.text = $"{title}\n<size=20><color=#FFF9E5>\n{instructionsText}</color></size>";
                _confirmFace.anchoredPosition = new Vector2(0, InstructionOffset - 104);
                return;
            }

            var text = new StringBuilder();
            text.Append(_resultLabels[0]).Append(_state.Success ? _resultLabels[1] : _resultLabels[2]);
            text.Append("\n<size=20><color=#FFF9E5>\n").Append(_resultLabels[3]).Append("　");
            if (_state.Success && _state.Collected.Count > 0)
            {
                for (int index = 0; index < _state.Collected.Count; index++)
                {
                    if (index > 0)
                        text.Append("、");
                    text.Append(_itemName(_state.Collected[index]) ??
                        throw new InvalidDataException("Missing collected Ski item name."));
                }
            }
            else
                text.Append(_resultLabels[5]);
            text.Append("\n").Append(_resultLabels[4]).Append("　").Append(_state.Score);
            if (overflow)
                text.Append("\n\n<color=#FFD098>").Append(Localized("物品已达持有上限，请重新领取或放弃奖励。",
                    "物品已達持有上限，請重新領取或放棄獎勵。")).Append("</color>");
            text.Append("</color></size>");
            status.text = text.ToString();
            float width = overflow || _state.Collected.Count > 1 ? 520 : 380;
            float body = Mathf.Ceil(status.GetPreferredValues(status.text, width - 48, Mathf.Infinity).y);
            float height = body + 136;
            _note.sizeDelta = new Vector2(width, height);
            status.rectTransform.sizeDelta = new Vector2(width - 48, body);
            status.rectTransform.anchoredPosition = new Vector2(0, 34);
            _confirmFace.anchoredPosition = new Vector2(overflow ? -103 : 0, 52 - height * .5f);
            ((RectTransform)_abandon.transform).anchoredPosition = new Vector2(103, 52 - height * .5f);
        }

        private void RefreshPickups()
        {
            int visible = 0;
            float maximumAlpha = 0;
            float width = 0;
            for (int index = 0; index < _pickups.Length; index++)
            {
                TextMeshProUGUI label = _pickups[index];
                float alpha = index < _state.Collected.Count ? _state.CollectionAlpha(index) : 0;
                bool show = alpha > 0 && _state.Mode != SkiRoundMode.Result;
                label.gameObject.SetActive(show);
                if (!show)
                    continue;
                label.text = _pickupPrefix + _itemName(_state.Collected[index]);
                label.color = new Color(1, 1, 1, alpha);
                Place(label.rectTransform, new Rect(32, 18 + visible * PickupLineHeight, 736, PickupLineHeight));
                width = Math.Max(width, label.GetPreferredValues(label.text).x + 64);
                maximumAlpha = Math.Max(maximumAlpha, alpha);
                visible++;
            }
            _pickupFrame.gameObject.SetActive(visible > 0);
            _pickupBackground.alpha = maximumAlpha;
            width = Math.Min(800, width);
            Place(_pickupFrame, new Rect((800 - width) / 2, 5, width, visible * PickupLineHeight + 26));
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_root != null)
            {
                _root.gameObject.SetActive(false);
                MiniGameScreen.DestroyOwned(_root.gameObject);
            }
            _layout?.Dispose();
        }
    }
}
#endif
