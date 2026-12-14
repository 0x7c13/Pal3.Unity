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
        private static readonly Color NativeText = new Color32(31, 251, 255, 255);
        private readonly MiniGameScreen _screen;
        private readonly SkiRoundState _state;
        private readonly string[] _instructions;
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
        private readonly TextMeshProUGUI _instructionHints;
        private readonly Button _jump;
        private readonly Button _accelerate;
        private readonly Button _cancel;
        private readonly Button _abandon;
        private bool _overflow;
        private bool _disposed;

        internal SkiPresentation(MiniGameScreen screen, SkiRoundState state, string[] instructions,
            string[] resultLabels, string pickupPrefix, Func<int, string> itemName, SkiActions actions)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _instructions = CopyText(instructions, 4, nameof(instructions));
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
                // The session's full-viewport model image precedes this root.
                // Native PAL3 draws the fade after3D but before the Ski UI.
                _fade = Artwork("World fade", _root, new Rect(0, 0, 800, 600), null);
                _fade.color = Color.black;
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

                _jump = ActionButton("Ski jump", "跳跃 · 空格 / A", new Rect(16, 540, 216, 48),
                    () => _actions.Jump?.Invoke(), SkiRoundMode.Running);
                _accelerate = ActionButton("Ski accelerate", "加速 · E / X", new Rect(292, 540, 216, 48),
                    () => _actions.Accelerate?.Invoke(), SkiRoundMode.Running);
                _cancel = ActionButton("Ski end", "结束", new Rect(656, 540, 128, 48),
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
                _note = MiniGameScreen.Rect("Native note", modalRoot, new Vector2(428, 128), Position(new Rect(186, 260, 428, 128)));
                NativeMenuSkin.Frame(_note, screen.Art);
                _instructionHints = screen.Label(
                    "空格 / 手柄 A：跳跃；E / 手柄 X：加速。\n点击或确认继续；进入比赛后也可使用下方触屏按钮。",
                    modalRoot, new Vector2(600, 54), Position(new Rect(100, 410, 600, 54)), 16);
                _instructionHints.name = "Modern input hints";
                _instructionHints.textWrappingMode = TextWrappingModes.Normal;
                _instructionHints.color = NativeText;
                _abandon = ActionButton("Ski abandon rewards", "放弃奖励并继续", new Rect(280, 418, 240, 44),
                    () =>
                    {
                        if (_overflow && CanAcceptModal())
                            _actions.AbandonRewards?.Invoke();
                    }, SkiRoundMode.Result, modalRoot);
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

        private Button ActionButton(string name, string caption, Rect rect, Action action,
            SkiRoundMode mode, Transform parent = null)
        {
            Button button = _screen.Button(caption, Position(rect), () => { }, rect.width);
            button.name = name;
            button.transform.SetParent(parent ?? _root, false);
            Place((RectTransform)button.transform, rect);
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() =>
            {
                if (CanInvoke(button) && _state.Mode == mode)
                    action();
            });
            return button;
        }

        internal void Refresh(bool overflow = false)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            _overflow = overflow;
            RefreshPickups();
            bool instructions = _state.Mode == SkiRoundMode.Instructions;
            bool running = _state.Mode == SkiRoundMode.Running;
            bool result = _state.Mode == SkiRoundMode.Result;
            float fade = _state.Mode is SkiRoundMode.Finishing or SkiRoundMode.Result
                ? _state.ExitFadeAlpha : _state.EntryFadeAlpha;
            _fade.color = new Color(0, 0, 0, fade);
            _fade.gameObject.SetActive(fade > 0);
            _timeBackground.gameObject.SetActive(!result);
            for (int index = 0; index < _digits.Length; index++)
                _digits[index].gameObject.SetActive(!instructions && !result);
            _digits[0].sprite = _numberSprites[_state.Seconds / 10];
            _digits[1].sprite = _numberSprites[_state.Seconds % 10];
            _warning.sprite = _warningSprites[_state.WarningFrame];
            _warning.gameObject.SetActive(running && _state.WarningVisible);
            _jump.gameObject.SetActive(running);
            _accelerate.gameObject.SetActive(running);
            _cancel.gameObject.SetActive(running);
            _modal.gameObject.SetActive(instructions || result);
            _modal.interactable = CanAcceptModal();
            _instructionHints.gameObject.SetActive(instructions);
            _abandon.gameObject.SetActive(result && overflow);
            _abandon.interactable = result && overflow && CanAcceptModal();
            TextMeshProUGUI status = _screen.Status;
            status.raycastTarget = false;
            status.fontSize = 16;
            status.color = NativeText;
            status.alignment = TextAlignmentOptions.TopLeft;
            status.textWrappingMode = TextWrappingModes.Normal;
            status.overflowMode = TextOverflowModes.Overflow;
            status.margin = Vector4.zero;
            status.gameObject.SetActive(instructions || result);
            if (instructions)
            {
                Place(_note, new Rect(186, 260, 428, 128));
                Place(status.rectTransform, new Rect(192, 266, 416, 116));
                status.text = string.Join("\n", _instructions);
            }
            else if (result)
            {
                Rect note = overflow ? new Rect(250, 160, 300, 352) : new Rect(320, 221, 160, 190);
                Place(_note, note);
                Place(status.rectTransform, new Rect(note.x + 6, note.y + 6, note.width - 12,
                    overflow ? note.height - 76 : note.height - 12));
                Place((RectTransform)_abandon.transform, new Rect(280, note.yMax - 58, 240, 44));
                var text = new StringBuilder();
                text.Append(_resultLabels[0]).Append(_state.Success ? _resultLabels[1] : _resultLabels[2]);
                text.Append("\n\n").Append(_resultLabels[3]).Append('\n');
                if (_state.Success && _state.Collected.Count > 0)
                {
                    // Title keeps the same native list; only the owner suppresses grants.
                    for (int index = 0; index < _state.Collected.Count; index++)
                    {
                        string name = _itemName(_state.Collected[index]) ??
                            throw new InvalidDataException("Missing collected Ski item name.");
                        if (index > 0)
                            text.Append('\n');
                        text.Append(name);
                    }
                }
                else
                    text.Append(_resultLabels[5]);
                text.Append("\n\n").Append(_resultLabels[4]).Append(' ').Append(_state.Score);
                if (overflow)
                    text.Append("\n\n物品持有数量已达上限。可放弃奖励继续。");
                status.text = text.ToString();
            }
            // This is the actual common label, not an invisible test-only status.
            // It stays under screen.Root; the layout lease restores its borrowed state.
            status.transform.SetAsLastSibling();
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
                bool show = alpha > 0;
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
