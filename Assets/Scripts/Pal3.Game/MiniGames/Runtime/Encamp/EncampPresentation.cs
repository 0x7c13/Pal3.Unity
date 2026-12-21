// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Engine.Services;
    using Input;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.UI;
    using Style = MiniGamePanel.Style;

    internal enum EncampPhase
    {
        Instructions,
        Prompt,
        Wheel,
        Result,
        Statistics,
        Closed,
    }

    // Mutable projection only. The round owns timing, RNG, rewards and phase changes.
    internal sealed class EncampDisplay
    {
        internal EncampPhase Phase;
        internal float PointerAngle;
        internal int[] Portraits = new int[4];
        internal bool DialogAdmitted;
        internal bool CanExitStatistics;
        internal bool IsStopping;
        internal string BonusText = string.Empty;
        internal float MessageExpansion;
        internal string ResultText = string.Empty;
        internal EncampMemberDisplay[] Members = Array.Empty<EncampMemberDisplay>();
    }

    internal sealed class EncampMemberDisplay
    {
        internal int ActorId;
        internal string Name = string.Empty;
        internal int MaxJing;
        internal int MaxShen;
        internal int DisplayedJing;
        internal int DisplayedShen;
        internal float JingPixels;
        internal float ShenPixels;
    }

    internal sealed class EncampActions
    {
        internal Action Instructions;
        internal Action Prompt;
        internal Action Stop;
        internal Action Result;
        internal Action Continue;
    }

    internal sealed class EncampPresentation : IDisposable
    {
        private const string Camp = @"SubGame\Encampment\";
        private const string Heads = @"UI\GameMainUI\Communal\AttFrameHead";
        private static readonly Color Ivory = new Color32(255, 247, 219, 255);
        private static readonly Color Gold = new Color32(255, 220, 143, 255);
        private static readonly Color Jade = new Color32(159, 240, 219, 255);
        private readonly MiniGameScreen _screen;
        private readonly EncampDisplay _display;
        private readonly EncampActions _actions;
        private readonly Dictionary<string, Sprite> _sprites = new(StringComparer.OrdinalIgnoreCase);
        private readonly IDisposable _layout;
        private readonly RectTransform _root;
        private readonly RectTransform _instructions;
        private readonly RectTransform _wheel;
        private readonly RectTransform _prompt;
        private readonly RectTransform _result;
        private readonly RectTransform _statistics;
        private readonly RectTransform _pointer;
        private readonly MiniGameButton _wheelTarget;
        private readonly MiniGameButton _resultTarget;
        private readonly Image[] _portraits = new Image[4];
        private readonly RectTransform _promptPanel;
        private readonly RectTransform _promptHit;
        private readonly MiniGameButton _wheelAction;
        private readonly TextMeshProUGUI _wheelCaption;
        private readonly CanvasGroup _promptFace;
        private readonly TextMeshProUGUI _bonusText;
        private readonly TextMeshProUGUI _promptText;
        private readonly TextMeshProUGUI _resultText;
        private readonly MemberView[] _members = new MemberView[5];
        private EncampPhase _renderedPhase;
        private bool _disposed;

        internal EncampPresentation(MiniGameScreen screen, EncampDisplay display,
            EncampActions actions, string remarks)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            _display = display ?? throw new ArgumentNullException(nameof(display));
            _actions = actions ?? throw new ArgumentNullException(nameof(actions));
            if (string.IsNullOrWhiteSpace(remarks))
                throw new ArgumentException("Missing native encampment instructions.", nameof(remarks));

            // All mandatory resources are checked before borrowing the common layout.
            foreach (string name in new[]
            {
                "Remark", "TurnTable", "Pointer", "BlanceBk", "JingText", "ShenText",
                "BarBk", "JingProgress", "ShenProgress",
            })
                Require(Camp + name + ".tga");
            for (int index = 0; index < 5; index++)
            {
                Require(Camp + "head" + index + ".tga");
                Require(Heads + index + ".tga");
            }

            _layout = screen.UseEncampLayout();
            try
            {
                _root = Panel("Native encampment", screen.Root);
                Blocker(_root);

                _instructions = Panel("Encampment instructions", _root);
                Rect remark = new(104, 138, 592, 324);
                Artwork("Native instructions", _instructions, remark, Art(Camp + "Remark.tga"));
                Text("Encampment title", _instructions, new Rect(220, 138, 360, 34),
                    Localized("四方象枢", "四方象樞"), 22, Gold);
                Text("Encampment remarks", _instructions, new Rect(171, 185, 458, 170), remarks, 18, Ivory)
                    .alignment = TextAlignmentOptions.MidlineLeft;
                MiniGameButton start = Target("Read encampment instructions", _instructions, remark,
                    EncampPhase.Instructions, () => _actions.Instructions?.Invoke());
                Face(start, Localized("开始宿营", "開始宿營"), new Vector2(0, -96));

                _wheel = Panel("Encampment wheel", _root);
                Rect table = new(200, 160, 418, 418);
                Vector2[] portraitPositions =
                {
                    // Center the 71x72 atlas heads in the artwork's four
                    // transparent openings, rather than the 78x78 hit boxes.
                    new(371, 160), new(201, 329), new(368, 497), new(543, 329),
                };
                for (int index = 0; index < _portraits.Length; index++)
                    _portraits[index] = NativeStatic("Wheel portrait " + index, _wheel,
                        portraitPositions[index], Art(Camp + "head0.tga"));
                // Native UI draws the turntable after the portraits: its
                // transparent openings reveal the faces while its rims mask them.
                NativeStatic("Native turntable", _wheel, table.position, Art(Camp + "TurnTable.tga"));
                _pointer = Artwork("Native pointer", _wheel, new Rect(382, 271, 46, 192),
                    Art(Camp + "Pointer.tga")).rectTransform;
                _wheelTarget = Target("Stop or continue encampment", _wheel, table,
                    null, InvokeWheel);

                _wheelAction = Target("Encampment action", _root, new Rect(305, 510, 190, 58), null, InvokeWheel);
                _wheelCaption = Face(_wheelAction, string.Empty, Vector2.zero);

                _statistics = Panel("Encampment statistics", _root);
                for (int index = 0; index < _members.Length; index++)
                    _members[index] = new MemberView(this, _statistics, index);

                // Keep the full prompt surface and the native timing gate, including presses
                // that start before the gate opens and finish after it.
                _prompt = Panel("Encampment prompt", _root);
                MiniGameButton prompt = Target("Acknowledge encampment prompt", _prompt, new Rect(0, 0, 800, 600),
                    EncampPhase.Prompt, () => _actions.Prompt?.Invoke());
                _promptHit = (RectTransform)prompt.transform;
                _promptPanel = Panel("Wheel instructions", _prompt);
                MiniGamePanel.Add(MiniGameScreen.Rect("Prompt frame", _promptPanel, new Vector2(470, 238), Vector2.zero), Style.Dialog);
                Text("Prompt title", _promptPanel, new Rect(220, 206, 360, 40), Localized("宿营转盘", "宿營轉盤"), 23, Gold);
                _promptText = Text("Encampment prompt text", _promptPanel, new Rect(180, 252, 440, 74), string.Empty, 18, Ivory);
                Caption(_promptPanel, new Vector2(0, -65), Localized("启动转盘", "啟動轉盤"), out var promptButton);
                _promptFace = promptButton.gameObject.AddComponent<CanvasGroup>();

                _result = Panel("Encampment result", _root);
                Blocker(_result);
                MiniGamePanel.Add(MiniGameScreen.Rect("Result frame", _result, new Vector2(420, 240), new Vector2(0, 28)), Style.Dialog);
                Text("Result title", _result, new Rect(220, 178, 360, 40), Localized("宿营结果", "宿營結果"), 23, Gold);
                _resultText = Text("Encampment result text", _result, new Rect(210, 224, 380, 42), string.Empty, 24, Ivory);
                _bonusText = Text("Encampment bonus", _result, new Rect(210, 266, 380, 32), string.Empty, 19, Jade);
                _resultTarget = Target("Confirm encampment result", _result,
                    new Rect(305, 308, 190, 58), EncampPhase.Result, () => _actions.Result?.Invoke());
                Face(_resultTarget, Localized("查看恢复", "查看恢復"), Vector2.zero);
                Render();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private Sprite Require(string path)
        {
            if (!_screen.Art.Contains(path))
                throw new FileNotFoundException("Missing native encampment artwork.", path);
            Sprite sprite = _screen.Art.Get(path, 0) ??
                throw new FileNotFoundException("Missing native encampment artwork.", path);
            _sprites.Add(path, sprite);
            return sprite;
        }

        private Sprite Art(string path) => _sprites[path];

        private static Vector2 Position(Rect rect) => new(rect.center.x - 400, 300 - rect.center.y);

        private static RectTransform Panel(string name, Transform parent) =>
            MiniGameScreen.Rect(name, parent, new Vector2(800, 600), Vector2.zero);

        private static void Blocker(RectTransform root)
        {
            var image = root.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
        }

        private static Image Artwork(string name, Transform parent, Rect rect, Sprite sprite)
        {
            var image = MiniGameScreen.Rect(name, parent, rect.size, Position(rect)).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.type = Image.Type.Simple;
            image.color = Color.white;
            image.raycastTarget = false;
            return image;
        }

        private static Image NativeStatic(string name, Transform parent, Vector2 topLeft, Sprite sprite)
        {
            // UIStatic's atlas draw dimensions differ from its logical hit rectangle.
            Rect draw = new(topLeft.x, topLeft.y - .5f, sprite.rect.width + .5f, sprite.rect.height + .5f);
            return Artwork(name, parent, draw, sprite);
        }

        private string Localized(string simplified, string traditional) =>
            _screen.Resources.Codepage == 950 ? traditional : simplified;

        private TextMeshProUGUI Text(string name, Transform parent, Rect rect, string value, int size, Color color)
        {
            TextMeshProUGUI label = _screen.Label(value, parent, rect.size, Position(rect), size);
            label.name = name;
            label.color = color;
            label.richText = false;
            label.margin = Vector4.zero;
            label.textWrappingMode = TextWrappingModes.Normal;
            return label;
        }

        private TextMeshProUGUI Caption(Transform parent, Vector2 offset, string value, out MiniGamePanel panel)
        {
            var rect = MiniGameScreen.Rect("Jade button", parent, new Vector2(180, 50), offset);
            panel = MiniGamePanel.Add(rect, Style.Primary);
            TextMeshProUGUI label = _screen.Label(value, rect, new Vector2(134, 44), Vector2.zero, 20);
            label.color = Ivory;
            return label;
        }

        private TextMeshProUGUI Face(MiniGameButton button, string value, Vector2 offset)
        {
            TextMeshProUGUI label = Caption(button.transform, offset, value, out var panel);
            button.targetGraphic = panel;
            button.transition = Selectable.Transition.ColorTint;
            var colors = ColorBlock.defaultColorBlock;
            colors.disabledColor = new Color(.55f, .65f, .7f, .8f);
            colors.pressedColor = new Color(.7f, .82f, .85f);
            button.colors = colors;
            return label;
        }

        private bool CanInvoke(EncampPhase phase) => !_disposed && _screen.CanAcceptInput &&
            _root != null && _root.gameObject.activeInHierarchy && _display.Phase == phase &&
            _renderedPhase == phase && _screen.IgnorePointerPress?.Invoke() != true &&
            (phase is not (EncampPhase.Prompt or EncampPhase.Result) || _display.DialogAdmitted) &&
            (phase != EncampPhase.Wheel || !_display.IsStopping) &&
            (phase != EncampPhase.Statistics || _display.CanExitStatistics);

        private MiniGameButton Target(string name, Transform parent, Rect hit, EncampPhase? phase, Action action)
        {
            var root = MiniGameScreen.Rect(name, parent, hit.size, Position(hit));
            var image = root.gameObject.AddComponent<Image>();
            image.color = Color.clear;
            image.raycastTarget = true;
            var button = root.gameObject.AddComponent<MiniGameButton>();
            button.IsInputBlocked = () => _screen.IsInputBlocked;
            button.targetGraphic = image;
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.PressOnPointerDown = () => true;
            button.IgnorePointerPress = () => phase is { } expected ? !CanInvoke(expected) : !CanInvokeWheel();
            button.onClick.AddListener(() =>
            {
                if (!_disposed && button != null && button.isActiveAndEnabled && button.IsInteractable() &&
                    (phase is { } expected ? CanInvoke(expected) : CanInvokeWheel()))
                {
                    action();
                    Render();
                }
            });
            return button;
        }

        private bool CanInvokeWheel() => CanInvoke(EncampPhase.Wheel) || CanInvoke(EncampPhase.Statistics);

        private void InvokeWheel()
        {
            if (_display.Phase == EncampPhase.Wheel)
                _actions.Stop?.Invoke();
            else if (_display.Phase == EncampPhase.Statistics)
                _actions.Continue?.Invoke();
        }

        internal void Render()
        {
            if (_disposed || !_screen.IsOpen)
                return;
            _renderedPhase = _display.Phase;
            if (_display.Phase == EncampPhase.Closed)
            {
                _root.gameObject.SetActive(false);
                return;
            }
            _root.gameObject.SetActive(true);
            bool wheel = _display.Phase is EncampPhase.Wheel or EncampPhase.Result or EncampPhase.Statistics;
            _instructions.gameObject.SetActive(_display.Phase == EncampPhase.Instructions);
            _wheel.gameObject.SetActive(wheel);
            _prompt.gameObject.SetActive(_display.Phase == EncampPhase.Prompt);
            _result.gameObject.SetActive(_display.Phase == EncampPhase.Result);
            _statistics.gameObject.SetActive(_display.Phase == EncampPhase.Statistics);
            bool statistics = _display.Phase == EncampPhase.Statistics;
            _wheelAction.gameObject.SetActive(_display.Phase == EncampPhase.Wheel || statistics);
            _wheelTarget.interactable = _wheelAction.interactable = statistics
                ? _display.CanExitStatistics : _display.Phase == EncampPhase.Wheel && !_display.IsStopping;
            _wheelCaption.text = statistics
                ? _display.CanExitStatistics ? Localized("结束宿营", "結束宿營") : Localized("恢复中…", "恢復中…")
                : _display.IsStopping ? Localized("减速中…", "減速中…") : Localized("停止转盘", "停止轉盤");
            _resultTarget.interactable = _display.DialogAdmitted;
            float scale = _screen.Canvas.scaleFactor * _screen.Root.localScale.x;
            float safeWidth = _screen.IsManual || scale <= 0 ? 800 : Mathf.Max(800, Screen.safeArea.width / scale);
            float x = -Mathf.Min(230, (safeWidth - 800) * .43f);
            // The original pointer pivots at (405, 367) in top-left coordinates.
            float zoom = statistics ? .60f : 1;
            _wheel.localScale = Vector3.one * zoom;
            _wheel.anchoredPosition = new Vector2(x - 5 * zoom, (statistics ? -67 : 30) + 67 * zoom);
            ((RectTransform)_wheelAction.transform).anchoredPosition = new Vector2(x, -239);
            _promptHit.sizeDelta = new Vector2(safeWidth, 600);
            if (!float.IsFinite(_display.PointerAngle))
                throw new InvalidDataException("Invalid encampment pointer angle.");
            _pointer.localRotation = Quaternion.Euler(0, 0, _display.PointerAngle);
            if (_display.Portraits == null || _display.Portraits.Length != _portraits.Length)
                throw new InvalidDataException("Encampment requires four portrait slots.");
            for (int index = 0; index < _portraits.Length; index++)
            {
                int actor = _display.Portraits[index];
                _portraits[index].gameObject.SetActive(wheel && actor >= 0);
                if (actor < -1 || actor > 4)
                    throw new InvalidDataException("Invalid encampment portrait actor.");
                if (actor >= 0)
                    _portraits[index].sprite = Art(Camp + "head" + actor + ".tga");
            }
            if (_display.Phase == EncampPhase.Result)
            {
                _resultText.text = _display.ResultText;
                _bonusText.text = _display.BonusText;
                _resultText.rectTransform.anchoredPosition = new Vector2(0, _display.BonusText.Length == 0 ? 39 : 55);
            }
            if (_display.Phase == EncampPhase.Prompt)
                RenderPrompt();
            if (statistics)
                RenderStatistics(safeWidth);
        }

        private void RenderPrompt()
        {
            if (!float.IsFinite(_display.MessageExpansion))
                throw new InvalidDataException("Invalid encampment message expansion.");
            float progress = Mathf.Clamp01(_display.MessageExpansion);
            float eased = (1 - Mathf.Cos(progress * Mathf.PI)) * .5f;
            _promptPanel.localScale = Vector3.one * Mathf.Lerp(.1f, 1, eased);
            _promptFace.alpha = _display.DialogAdmitted ? 1 : .5f;
            InputDevice device = _screen.IsManual ? null : ServiceLocator.GetExisting<InputManager>()?.GetLastActiveInputDevice();
            if (device is Gamepad)
                _promptText.text = Localized("按手柄下方键让指针减速。\n指针停下的位置决定全队恢复多少精。", "按手把下方鍵讓指針減速。\n指針停下的位置決定全隊恢復多少精。");
            else if (InputManager.IsTouchDevice(device) || device == null && Application.isMobilePlatform)
                _promptText.text = Localized("轻触转盘或「停止转盘」让指针减速。\n指针停下的位置决定全队恢复多少精。", "輕觸轉盤或「停止轉盤」讓指針減速。\n指針停下的位置決定全隊恢復多少精。");
            else
                _promptText.text = Localized("点击转盘或按空格键让指针减速。\n指针停下的位置决定全队恢复多少精。", "點擊轉盤或按空格鍵讓指針減速。\n指針停下的位置決定全隊恢復多少精。");
        }

        private void RenderStatistics(float safeWidth)
        {
            EncampMemberDisplay[] members = _display.Members;
            if (members.Length > _members.Length)
                throw new InvalidDataException("Too many encampment members.");
            float stride = Mathf.Min(196, (safeWidth - 24) / Mathf.Max(1, members.Length));
            for (int i = 0; i < _members.Length; i++)
            {
                float center = (i - (members.Length - 1) * .5f) * stride;
                _members[i].Render(i < members.Length ? members[i] : null, center, stride - 8);
            }
        }

        private sealed class MemberView
        {
            private readonly EncampPresentation _view;
            private readonly RectTransform _root;
            private readonly Image _head;
            private readonly Image _jing;
            private readonly Image _shen;
            private readonly TextMeshProUGUI _name;
            private readonly TextMeshProUGUI _jingText;
            private readonly TextMeshProUGUI _shenText;
            private int _lastJing = -1;
            private int _lastShen = -1;

            internal MemberView(EncampPresentation view, Transform parent, int ordinal)
            {
                _view = view;
                _root = MiniGameScreen.Rect("Encampment member " + ordinal, parent, new Vector2(180, 216), Vector2.zero);
                Image panel = _root.gameObject.AddComponent<Image>();
                panel.sprite = view.Art(Camp + "BlanceBk.tga");
                panel.raycastTarget = false;
                _name = view.Text("Member name", _root, new Rect(340, 192, 120, 26), string.Empty, 17, Gold);
                _head = Artwork("Native member portrait", _root, new Rect(366, 220, 68, 68), view.Art(Heads + "0.tga"));
                (_jingText, _jing) = Row("Jing", 296);
                (_shenText, _shen) = Row("Shen", 341);
            }

            private (TextMeshProUGUI, Image) Row(string key, float y)
            {
                Artwork("Native " + key + " label", _root, new Rect(343, y, 22, 22), _view.Art(Camp + key + "Text.tga"));
                var label = _view.Text(key + " current/max", _root, new Rect(368, y, 90, 22), string.Empty, 17, Ivory);
                label.alignment = TextAlignmentOptions.MidlineRight;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.enableAutoSizing = true;
                label.fontSizeMin = 12;
                label.fontSizeMax = 17;
                Artwork("Native " + key + " background", _root, new Rect(342, y + 24, 116, 12), _view.Art(Camp + "BarBk.tga"));
                Image fill = Artwork("Native " + key + " progress", _root, new Rect(345, y + 27, 0, 6), _view.Art(Camp + key + "Progress.tga"));
                fill.rectTransform.pivot = new Vector2(0, .5f);
                return (label, fill);
            }

            internal void Render(EncampMemberDisplay member, float center, float width)
            {
                _root.gameObject.SetActive(member != null);
                if (member == null)
                    return;
                if (member.ActorId < 0 || member.ActorId > 4 ||
                    !float.IsFinite(member.JingPixels) || !float.IsFinite(member.ShenPixels))
                    throw new InvalidDataException("Invalid encampment member projection.");
                _root.anchoredPosition = new Vector2(center, 178);
                _root.sizeDelta = new Vector2(width, 216);
                _name.text = member.Name;
                _head.sprite = _view.Art(Heads + member.ActorId + ".tga");
                UpdateRow(_jingText, _jing, member.DisplayedJing, member.MaxJing, member.JingPixels, ref _lastJing);
                UpdateRow(_shenText, _shen, member.DisplayedShen, member.MaxShen, member.ShenPixels, ref _lastShen);
            }

            private static void UpdateRow(TextMeshProUGUI label, Image bar, int value, int maximum, float pixels, ref int last)
            {
                if (last != value)
                {
                    label.text = value + "/" + maximum;
                    last = value;
                }
                bar.rectTransform.sizeDelta = new Vector2(110 * Mathf.Clamp01(pixels / EncampBarState.Length), 6);
                bar.enabled = pixels > 0;
            }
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
