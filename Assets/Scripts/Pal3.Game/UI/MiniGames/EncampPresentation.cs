// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.IO;
    using Input;
    using UnityEngine;
    using UnityEngine.UIElements;
    using UI.Toolkit;
    using UnityEngine.InputSystem;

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
        private readonly MiniGameScreen _screen;
        private readonly EncampDisplay _display;
        private readonly EncampActions _actions;
        private readonly VisualElement _instructions, _wheel, _pointer, _promptPanel, _report, _statistics, _wheelAction;
        private readonly Label _explanation, _outcome, _wheelCaption;
        private readonly Image[] _portraits = new Image[4];
        private readonly Sprite[] _wheelHeads = new Sprite[5];
        private readonly MemberView[] _members = new MemberView[5];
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
            var root = screen.Root;
            screen.HideReadout();
            screen.Board.style.display = DisplayStyle.None;
            var title = MiniGameHud.Caption(root, Localized("◇   宿营    ·    四方象枢", "◇   宿營    ·    四方象樞"), new Rect(20, 10, 260, 48), 22);
            title.AddToClassList("gold");
            title.AddToClassList("plaque");
            _wheel = MenuPage.Box(root, new Rect(194, 76, 412, 412));
            _wheel.pickingMode = PickingMode.Position;
            _wheel.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0 && CanInvokeWheel())
                    InvokeWheel();
            });
            for (int i = 0; i < 5; i++)
                _wheelHeads[i] = Require(Camp + "head" + i + ".tga");
            for (int i = 0; i < 4; i++)
            {
                Vector2 position = new Vector2(166, 166) + new Vector2(-Mathf.Sin(i * Mathf.PI / 2), -Mathf.Cos(i * Mathf.PI / 2)) * 166;
                _portraits[i] = MenuPage.Add(_wheel, new Image(), new Rect(position, Vector2.one * 80));
            }
            MenuPage.Add(_wheel, new Image { sprite = Require(Camp + "TurnTable.tga") }, new Rect(0, 0, 412, 412));
            _pointer = MenuPage.Add(_wheel, new Image { sprite = Require(Camp + "Pointer.tga") }, new Rect(183, 110, 46, 192));
            // Stop on the same edge as the wheel itself. Release must not advance the result.
            _wheelAction = screen.Hud.ActionButton("停止转盘", new Rect(299, 520, 202, 44), CanInvokeWheel, null,
                down =>
                {
                    if (down)
                        InvokeWheel();
                }, parent: root);
            _wheelCaption = _wheelAction.Q<Label>();
            _statistics = MenuPage.Box(root, new Rect(0, 0, 800, 600));
            _instructions = screen.Hud.Dialog(Localized("四方象枢", "四方象樞"), new Rect(74, 98, 652, 404), out Label intro,
                Localized("开始宿营", "開始宿營"), () => CanInvoke(EncampPhase.Instructions), actions.Instructions, anywhere: true);
            intro.text = remarks;
            _promptPanel = screen.Hud.Dialog(Localized("宿营转盘", "宿營轉盤"), new Rect(150, 176, 500, 248),
                        out _explanation, Localized("启动转盘", "啟動轉盤"),
                        () => CanInvoke(EncampPhase.Prompt), () => _actions.Prompt?.Invoke(), anywhere: true);
            _report = screen.Hud.Dialog(Localized("宿营结果", "宿營結果"), new Rect(180, 152, 440, 248),
                out _outcome, Localized("查看恢复", "查看恢復"),
                () => CanInvoke(EncampPhase.Result), () => _actions.Result?.Invoke());
            Render();
        }

        private Sprite Require(string path) => _screen.Art.Get(path, 0) ?? throw new FileNotFoundException("Missing encampment artwork.", path);

        private string Localized(string simplified, string traditional) =>
            _screen.Resources.Codepage == 950 ? traditional : simplified;

        private bool CanInvoke(EncampPhase phase) => !_disposed && _screen.CanAcceptInput &&
            _display.Phase == phase &&
            _screen.IgnorePointerPress?.Invoke() != true &&
            (phase is not (EncampPhase.Prompt or EncampPhase.Result) || _display.DialogAdmitted) &&
            (phase != EncampPhase.Wheel || !_display.IsStopping) &&
            (phase != EncampPhase.Statistics || _display.CanExitStatistics);

        private bool CanInvokeWheel() => CanInvoke(EncampPhase.Wheel) || CanInvoke(EncampPhase.Statistics);

        private void InvokeWheel()
        {
            if (!CanInvokeWheel())
                return;
            if (_display.Phase == EncampPhase.Wheel)
                _actions.Stop();
            else
                _actions.Continue();
        }

        internal void Render()
        {
            var phase = _display.Phase;
            bool stats = phase == EncampPhase.Statistics;
            static void Show(VisualElement e, bool visible) => e.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            Show(_instructions, phase == EncampPhase.Instructions);
            Show(_wheel, phase is EncampPhase.Wheel or EncampPhase.Result);
            Show(_wheelAction, phase == EncampPhase.Wheel || stats);
            Show(_promptPanel, phase == EncampPhase.Prompt);
            Show(_report, phase == EncampPhase.Result);
            Show(_statistics, stats);
            if (phase == EncampPhase.Prompt)
                RenderPrompt();
            if (phase == EncampPhase.Result)
                _outcome.text = string.IsNullOrEmpty(_display.BonusText) ? _display.ResultText : _display.ResultText + "\n" + _display.BonusText;
            _wheelCaption.text = stats ? _display.CanExitStatistics ? Localized("结束宿营", "結束宿營") : Localized("恢复中…", "恢復中…")
                : _display.IsStopping ? Localized("减速中…", "減速中…") : Localized("停止转盘", "停止轉盤");
            bool available = CanInvokeWheel();
            _wheelAction.EnableInClassList("selected", available);
            _wheelAction.EnableInClassList("disabled", !available);
            _pointer.style.rotate = new Rotate(Angle.Degrees(-_display.PointerAngle));
            for (int i = 0; i < 4; i++)
            {
                int id = _display.Portraits[i];
                _portraits[i].sprite = id < 0 ? null : _wheelHeads[id];
            }
            if (stats)
                RenderStatistics(_screen.Hud.Width);
        }

        private void RenderPrompt()
        {
            if (!float.IsFinite(_display.MessageExpansion))
                throw new InvalidDataException("Invalid encampment message expansion.");
            float progress = Mathf.Clamp01(_display.MessageExpansion);
            float eased = (1 - Mathf.Cos(progress * Mathf.PI)) * .5f;
            _promptPanel.style.scale = new UnityEngine.UIElements.Scale(Vector3.one * Mathf.Lerp(.88f, 1, eased));
            _promptPanel.style.opacity = .35f + eased * .65f;
            InputDevice device = _screen.Context.ActiveInputDevice?.Invoke();
            if (device is Gamepad)
                _explanation.text = Localized("按手柄下方键让指针减速。\n指针停下的位置决定全队恢复多少精。", "按手把下方鍵讓指針減速。\n指針停下的位置決定全隊恢復多少精。");
            else if (InputManager.IsTouchDevice(device) || device == null && Application.isMobilePlatform)
                _explanation.text = Localized("轻触转盘或「停止转盘」让指针减速。\n指针停下的位置决定全队恢复多少精。", "輕觸轉盤或「停止轉盤」讓指針減速。\n指針停下的位置決定全隊恢復多少精。");
            else
                _explanation.text = Localized("点击转盘或按空格键让指针减速。\n指针停下的位置决定全队恢复多少精。", "點擊轉盤或按空格鍵讓指針減速。\n指針停下的位置決定全隊恢復多少精。");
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
                if (i < members.Length)
                {
                    _members[i] ??= new MemberView(_statistics, Require(Heads + members[i].ActorId + ".tga"), members[i].Name);
                    _members[i].Render(members[i], center);
                }
            }
        }

        private sealed class MemberView
        {
            private readonly VisualElement _card, _jing, _shen;
            private readonly Label _hp, _mp;
            private int _lastJing = -1, _lastShen = -1;

            internal MemberView(VisualElement parent, Sprite head, string name)
            {
                _card = MenuPage.Box(parent, default, "plaque");
                MenuPage.Add(_card, new Image { sprite = head }, new Rect(28, 14, 80, 80));
                MiniGameHud.Caption(_card, name, new Rect(0, 94, 136, 32)).AddToClassList("gold");
                _hp = MiniGameHud.Caption(_card, "", new Rect(0, 130, 136, 30), 16);
                _mp = MiniGameHud.Caption(_card, "", new Rect(0, 178, 136, 30), 16);
                _jing = MenuPage.Box(_card, new Rect(13, 162, 110, 4));
                _shen = MenuPage.Box(_card, new Rect(13, 210, 110, 4));
                _jing.style.backgroundColor = (Color)new Color32(255, 140, 116, 255);
                _shen.style.backgroundColor = (Color)new Color32(132, 216, 248, 255);
            }

            internal void Render(EncampMemberDisplay member, float center)
            {
                MenuScreen.Place(_card, 332 + center, 208, 136, 238);
                if (_lastJing != member.DisplayedJing)
                    _hp.text = $"精  {_lastJing = member.DisplayedJing}/{member.MaxJing}";
                if (_lastShen != member.DisplayedShen)
                    _mp.text = $"神  {_lastShen = member.DisplayedShen}/{member.MaxShen}";
                _jing.style.width = 110 * Mathf.Clamp01(member.JingPixels / EncampBarState.Length);
                _shen.style.width = 110 * Mathf.Clamp01(member.ShenPixels / EncampBarState.Length);
            }
        }

        public void Dispose() => _disposed = true;
    }
}
#endif
