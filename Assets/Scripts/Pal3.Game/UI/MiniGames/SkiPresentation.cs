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
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed class SkiActions
    {
        internal Action Acknowledge, Jump, Accelerate, Cancel, AbandonRewards;
        internal Func<bool> CanAcknowledge;
    }

    // A view of the round only: the session owns simulation, state transitions,
    // clocks, inventory and sounds. All artwork remains screen-owned.
    internal sealed partial class SkiPresentation : IDisposable
    {
        private readonly VisualElement _fade;
        private readonly MiniGameModelStage _stage;
        private SkiRoundMode? _displayedMode;
        private readonly MiniGameScreen _screen;
        private readonly SkiRoundState _state;
        private readonly string[] _resultLabels;
        private readonly Func<int, string> _itemName;
        private readonly string _pickupPrefix;
        private readonly SkiActions _actions;
        private readonly Sprite[] _numberSprites = new Sprite[10];
        private readonly Sprite[] _warningSprites = new Sprite[2];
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
            _fade = UI.Toolkit.MenuPage.Box(screen.Hud.Root, default);
            _fade.style.width = _fade.style.height = Length.Percent(100);
            _fade.pickingMode = PickingMode.Position;
            _fade.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button == 0 && screen.CanAcceptInput && _state.Mode == SkiRoundMode.Running)
                    _actions.Accelerate?.Invoke();
            });
            CreateHud(time);
            Refresh();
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

        private bool IsModalMode => _state.Mode is SkiRoundMode.Instructions or SkiRoundMode.Result;

        private bool CanAcceptModal() => !_disposed && _screen.CanAcceptInput && IsModalMode &&
            _state.CanAcceptModal && _actions.CanAcknowledge?.Invoke() == true;

        internal void Refresh(bool overflow = false)
        {
            if (_disposed || !_screen.IsOpen)
                return;
            _stage.ResizeView(new Vector2(_screen.Hud.Width, _screen.Hud.Height));
            bool instructions = _state.Mode == SkiRoundMode.Instructions;
            bool running = _state.Mode == SkiRoundMode.Running;
            bool result = _state.Mode == SkiRoundMode.Result;
            float fade = _state.Mode is SkiRoundMode.Finishing or SkiRoundMode.Result
                ? _state.ExitFadeAlpha : _state.EntryFadeAlpha;
            _fade.style.backgroundColor = new Color(0, 0, 0, fade);
            RefreshHud(instructions, running, result, overflow);
        }

        private string InputHint => Application.isMobilePlatform
                    ? Localized("右下方轻点跳跃　·　后半程连点左下方加速", "右下方輕點跳躍　·　後半程連點左下方加速")
                    : Localized("跳跃   右键 / 空格 / 手柄 A　　 加速   左键 / E / 手柄 X", "跳躍   右鍵 / 空格 / 手把 A　　 加速   左鍵 / E / 手把 X");

        private string InstructionsText()
        {
            string title = Localized("冰风谷 · 滑雪", "冰風谷 · 滑雪");
            string instructionsText = Localized(
                "跳跃避开岩石，收集宝物。后半程连点加速甩开雪球。\n在倒计时结束前抵达终点。",
                "跳躍避開岩石，收集寶物。後半程連點加速甩開雪球。\n在倒計時結束前抵達終點。");
            return $"{title}\n<size=20><color=#FFF9E5>\n{instructionsText}</color></size>";
        }

        private string ResultText(bool overflow)
        {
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
            return text.ToString();
        }

        public void Dispose()
        {
            _disposed = true;
            _fade.RemoveFromHierarchy();
            _skiPanel.RemoveFromHierarchy();
        }
    }
}
#endif
