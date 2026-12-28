// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Text;
    using UnityEngine;
    using UnityEngine.UIElements;
    using UI.Toolkit;

    internal sealed class AppraisalActions
    {
        internal Func<bool> CanAcknowledge;
        internal Action<Vector2> Drag;
        internal Action<int> SelectStudy, SelectQueue, SelectSide, ArmMagnifier, Magnify;
        internal Action<float> AdjustZoom;
        internal Action Start, StudyOverview, Confirm, Recover, Acknowledge, Claim, AbandonRewards, Cancel;
        internal Action<bool> ExitDecision;
    }

    // This view projects the session's state. Model loading, timing, judgments,
    // inventory and sounds remain with the session which owns these callbacks.
    internal sealed class AppraisalPresentation : IDisposable
    {
        internal static readonly Rect FocusedModelViewport = new(106, 198, 586, 346);

        private readonly MiniGameScreen _screen;
        private readonly AppraisalState _state;
        private readonly string[] _names, _studyDescriptions, _failureHints, _rewardNames;
        private readonly bool _rewardsAllowed;
        private readonly MiniGameHud.Decision _leaveDialog, _prizeDialog;
        private readonly VisualElement _study, _compare, _start, _surface, _confirm, _lens, _back, _help, _ack;
        private readonly VisualElement[] _sides = new VisualElement[2], _queue = new VisualElement[5];
        private readonly Label _title, _time, _lensText;
        private bool _showHelp;
        private bool? _resultOverflow;
        private int _drag = -1, _second = -1;
        private Vector2 _firstPoint, _secondPoint;
        private AppraisalMode _mode;
        private int _seconds = -1;
        private int _lenses = -1;
        internal readonly Image ModelsImage;

        internal Vector2Int ModelTargetSize => Vector2Int.RoundToInt(new Vector2(800, 600) *
            Mathf.Clamp(_screen.Hud.Scale, 1, SystemInfo.maxTextureSize / 800f));

        internal AppraisalPresentation(MiniGameScreen screen, AppraisalState state, string[] names,
            string[] studyDescriptions, string[] failureHints, string[] rewardNames, bool rewardsAllowed, AppraisalActions actions)
        {
            _screen = screen ?? throw new ArgumentNullException(nameof(screen));
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _names = names;
            _studyDescriptions = studyDescriptions;
            _failureHints = failureHints;
            _rewardNames = rewardNames;
            _rewardsAllowed = rewardsAllowed;
            var root = screen.Root;
            screen.Hud.Gallery();
            VisualElement Group() => MenuPage.Box(root, new Rect(0, 0, 800, 600));
            VisualElement Key(VisualElement parent, string text, Rect rect, Action click) =>
                screen.Hud.ActionButton(text, rect, () => screen.CanAcceptInput, click, parent: parent);

            _compare = Group();
            for (int i = 0; i < 2; i++)
            {
                int side = i;
                var disc = Key(_compare, "", new Rect(114 + 294 * i, 166, 278, 274), () =>
                {
                    if (_state.Mode == AppraisalMode.MagnifierArmed)
                        actions.Magnify(side);
                    else
                        actions.SelectSide(side);
                });
                disc.AddToClassList("relic");
                MenuPage.Add(disc, new Image { image = MenuScreen.Load<Texture2D>("UI/Party/CatalogueHalo") },
                    new Rect(6, 4, 266, 266));
                _sides[i] = Key(_compare, i == 0 ? Localized("甲   左为真", "甲   左為真") : Localized("乙   右为真", "乙   右為真"),
                    new Rect(176 + i * 294, 452, 154, 46), () => actions.SelectSide(side));
            }
            _study = Group();
            for (int i = 0; i < 5; i++)
            {
                int item = i;
                _queue[i] = Key(_compare, "壹贰叁肆伍"[i].ToString(), new Rect(452 + i * 56, 16, 48, 44), () => actions.SelectQueue(item));
                var cell = Key(_study, "", i < 2 ? new Rect(162 + 245 * i, 150, 230, 196) :
                    new Rect(85 + (i - 2) * 213, 360, 202, 211), () => actions.SelectStudy(item));
                cell.AddToClassList("relic");
                MiniGameHud.Caption(cell, names[i], new Rect(0, i < 2 ? 157 : 172, i < 2 ? 230 : 202, 34), 16);
            }
            _start = Key(root, Localized("开始鉴定", "開始鑑定"), new Rect(564, 16, 160, 44), actions.Start);
            _start.AddToClassList("selected");
            ModelsImage = MenuPage.Add(root, new Image { scaleMode = ScaleMode.StretchToFill }, new Rect(0, 0, 800, 600));
            ModelsImage.pickingMode = PickingMode.Ignore;
            _surface = MenuPage.Box(root, Rect.zero);
            _surface.pickingMode = PickingMode.Position;
            _surface.RegisterCallback<WheelEvent>(e => actions.AdjustZoom(Mathf.Exp(-.055f * e.delta.y)));
            _surface.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!screen.CanAcceptInput || e.button != 0)
                    return;
                if (_drag < 0)
                {
                    _drag = e.pointerId;
                    _firstPoint = e.position;
                }
                else if (_second < 0 && e.pointerType == UnityEngine.UIElements.PointerType.touch && _drag != PointerId.mousePointerId)
                {
                    _second = e.pointerId;
                    _secondPoint = e.position;
                }
                else
                    return;
                _surface.CapturePointer(e.pointerId);
            });
            _surface.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!screen.CanAcceptInput || e.pointerId != _drag && e.pointerId != _second)
                    return;
                float previous = Vector2.Distance(_firstPoint, _secondPoint);
                if (e.pointerId == _drag)
                    _firstPoint = e.position;
                else
                    _secondPoint = e.position;
                if (_second < 0)
                    actions.Drag(e.deltaPosition);
                else if (previous > 1)
                    actions.AdjustZoom(Vector2.Distance(_firstPoint, _secondPoint) / previous);
            });
            _surface.RegisterCallback<PointerUpEvent>(e => { if (e.button == 0) EndGesture(e.pointerId); });
            _surface.RegisterCallback<PointerCancelEvent>(e => EndGesture(e.pointerId));
            _surface.RegisterCallback<PointerCaptureOutEvent>(e => EndGesture(e.pointerId));
            screen.HeldInputCleared += CancelDrag;
            _lens = Key(_compare, "", new Rect(112, 524, 180, 48), () =>
            {
                if (_state.Mode == AppraisalMode.MagnifierArmed)
                {
                    actions.Recover();
                    return;
                }
                for (int i = 0; i < 3; i++)
                    if ((_state.UsedMagnifierMask & (1 << i)) == 0)
                    {
                        actions.ArmMagnifier(i);
                        break;
                    }
            });
            _lensText = MiniGameHud.Caption(_lens, "", new Rect(0, 0, 180, 48));
            _confirm = Key(_compare, Localized("确认鉴定", "確認鑑定"), new Rect(508, 524, 180, 48), actions.Confirm);
            _confirm.AddToClassList("selected");
            _title = MiniGameHud.Caption(root, "", new Rect(124, 14, 316, 48), 23);
            _title.AddToClassList("gold");
            _time = MiniGameHud.Caption(_compare, "", new Rect(332, 518, 136, 60), 25);
            _time.AddToClassList("gold");
            _back = Key(root, "返回", new Rect(18, 16, 94, 44), actions.Cancel);
            _help = Key(root, "？", new Rect(738, 16, 44, 44), () =>
            {
                _showHelp = !_showHelp;
                Refresh();
            });
            MenuPage.Box(root, new Rect(18, 74, 764, 1), "rule");
            screen.ShowReadout(new Rect(56, 80, 688, 66), 17);
            screen.Status.BringToFront();
            _ack = screen.Hud.ActionButton("", new Rect(0, 0, 800, 600),
                () => screen.CanAcceptInput && actions.CanAcknowledge(), actions.Acknowledge, parent: root);
            _ack.RemoveFromClassList("control");
            _leaveDialog = new MiniGameHud.Decision(screen.Hud, () => screen.CanAcceptInput,
                () => actions.ExitDecision(false), () => actions.ExitDecision(true));
            _prizeDialog = new MiniGameHud.Decision(screen.Hud, () => screen.CanAcceptInput,
                actions.Claim, actions.AbandonRewards, large: true);
            Refresh();
        }

        private void EndGesture(int pointer)
        {
            if (pointer == _drag)
            {
                _drag = _second;
                _firstPoint = _secondPoint;
            }
            else if (pointer != _second)
                return;

            _second = -1;
            if (_surface.HasPointerCapture(pointer))
                _surface.ReleasePointer(pointer);
        }

        private void CancelDrag()
        {
            int first = _drag, second = _second;
            _drag = _second = -1;
            if (first >= 0 && _surface.HasPointerCapture(first))
                _surface.ReleasePointer(first);
            if (second >= 0 && _surface.HasPointerCapture(second))
                _surface.ReleasePointer(second);
        }

        private string Localized(string simplified, string traditional) =>
            _screen.Resources.Codepage == 950 ? traditional : simplified;

        internal void SetModelViewport(bool focused)
        {
            Rect r = focused ? FocusedModelViewport : new Rect(0, 0, 800, 600);
            MenuScreen.Place(ModelsImage, r.x, r.y, r.width, r.height);
            ModelsImage.uv = new Rect(r.x / 800, 1 - r.yMax / 600, r.width / 800, r.height / 600);
        }

        internal void Refresh(bool overflow = false, bool confirmExit = false, bool exitSelected = false)
        {
            var mode = _state.Mode;
            bool study = mode == AppraisalMode.Study;
            bool studyingZoom = study && _state.StudyZoomed;
            bool acknowledged = mode is AppraisalMode.CorrectAcknowledgement or AppraisalMode.FailedAcknowledgement;
            bool result = mode == AppraisalMode.Result;
            bool zoom = studyingZoom || mode == AppraisalMode.Magnified;
            if (mode != _mode || confirmExit || !zoom)
            {
                CancelDrag();
                if (mode != _mode || confirmExit)
                    _showHelp = false;
                _mode = mode;
            }
            static void Show(VisualElement element, bool on) => element.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            Show(_study, study && !zoom);
            Show(_start, studyingZoom);
            Show(_surface, zoom);
            if (zoom)
            {
                // The model is cropped, but a pinch can start anywhere below the toolbar.
                var hud = _screen.Hud;
                MenuScreen.Place(_surface, (800 - hud.Width) / 2, 74, hud.Width, (600 + hud.Height) / 2 - 74);
            }
            Show(_compare, !study && !zoom && !result);
            Show(_confirm, mode == AppraisalMode.Comparing && _state.SelectedSide >= 0);
            Show(_help, !result && !acknowledged);
            Show(_back, !result && !acknowledged);
            Show(_ack, acknowledged);
            Show(_screen.Status, !result);
            _title.text = study ? Localized("◇   古董鉴定", "◇   古董鑑定") : _names[_state.CurrentItem];
            for (int i = 0; i < 2; i++)
                _sides[i].EnableInClassList("selected", _state.SelectedSide == i);
            for (int i = 0; i < 5; i++)
            {
                // Keep the original rejection sound, but do not light an unavailable choice.
                _queue[i].EnableInClassList("disabled", !_state.CanSelectQueue(i));
                _queue[i].style.opacity = _state.IsCompleted(i) ? .38f : 1;
                _queue[i].EnableInClassList("selected", i == _state.CurrentItem);
            }
            bool armed = mode == AppraisalMode.MagnifierArmed;
            _lens.EnableInClassList("selected", armed);
            int lenses = armed ? -2 : _state.MagnifiersRemaining;
            if (_lenses != lenses)
            {
                _lenses = lenses;
                _lens.EnableInClassList("disabled", lenses == 0);
                _lensText.text = armed ? Localized("收起放大镜", "收起放大鏡") : Localized("放大镜", "放大鏡") + "  × " + lenses;
            }
            if (_seconds != _state.RemainingSeconds)
            {
                _seconds = _state.RemainingSeconds;
                _time.text = $"{_seconds / 60:00}:{_seconds % 60:00}";
            }
            if (confirmExit)
            {
                _leaveDialog.Show(study ? Localized("退出鉴定？", "退出鑑定？") : Localized("结束鉴定？", "結束鑑定？"),
                    study ? Localized("退出后将继续剧情。", "退出後將繼續劇情。") :
                        Localized("将按当前成绩结算，无法继续本局。", "將按目前成績結算，無法繼續本局。"),
                    study ? Localized("继续观摩", "繼續觀摩") : Localized("继续鉴定", "繼續鑑定"),
                    study ? Localized("退出鉴定", "退出鑑定") : Localized("结束鉴定", "結束鑑定"), exitSelected);
            }
            else
            {
                _leaveDialog?.Hide();
                SetStatus(study, studyingZoom, acknowledged, result, overflow);
            }
        }

        private void SetStatus(bool study, bool studyingZoom, bool acknowledged, bool result, bool overflow)
        {
            var status = _screen.Status;
            if (result)
            {
                if (_resultOverflow != overflow)
                {
                    _resultOverflow = overflow;
                    ShowResult(status, overflow);
                }
                return;
            }
            if (acknowledged)
            {
                status.text = _state.Mode == AppraisalMode.FailedAcknowledgement
                    ? _failureHints[_state.CurrentItem]
                    : Localized("按确认或点击任意处继续。", "按確認或點擊任意處繼續。");
            }
            else if (_showHelp)
            {
                status.text = Application.isMobilePlatform
                    ? Localized("轻触古董选出真品，再按确定。\n先点放大镜，再点古董，可拖动旋转。\n未选边时点上方编号换件，选错一次即结束。",
                        "輕觸古董選出真品，再按確定。\n先點放大鏡，再點古董，可拖動旋轉。\n未選邊時點上方編號換件，選錯一次即結束。")
                    : Localized("Tab / 手柄 X 换件，方向键选边或旋转。\nF / 手柄 Y 取镜后，点击或用肩键＋确认放大。\n未取镜时，肩键＋确认会直接提交该侧。",
                        "Tab / 手柄 X 換件，方向鍵選邊或旋轉。\nF / 手把 Y 取鏡後，點擊或用肩鍵＋確認放大。\n未取鏡時，肩鍵＋確認會直接提交該側。");
            }
            else if (study)
            {
                status.text = studyingZoom
                    ? _studyDescriptions[_state.StudyItem]
                    : Localized("点选古董，先观摩五件真品。\n开始鉴定后限时六十秒，选错即结束。",
                        "點選古董，先觀摩五件真品。\n開始鑑定後限時六十秒，選錯即結束。");
            }
            else if (_state.Mode == AppraisalMode.Magnified)
            {
                status.text = Localized("拖动旋转，双指、滚轮或扳机键缩放。\n点击返回，继续鉴定。", "拖動旋轉，雙指、滾輪或扳機鍵縮放。\n點擊返回，繼續鑑定。");
            }
            else if (_state.Mode == AppraisalMode.MagnifierArmed)
            {
                status.text = Localized("点选一件古董放大查看。\n点击返回可收起放大镜。", "點選一件古董放大查看。\n點擊返回可收起放大鏡。");
            }
            else
            {
                status.text = _state.SelectedSide < 0
                    ? Localized("点选你认为的真品，再按确定。\n也可先用放大镜查看细节。", "點選你認為的真品，再按確定。\n也可先用放大鏡查看細節。")
                    : Localized("再次点选可取消，按确定提交鉴定。", "再次點選可取消，按確定提交鑑定。");
            }
        }

        private void ShowResult(Label status, bool overflow)
        {
            var rewards = new StringBuilder();
            int successes = 0;
            for (int index = 0; index < 5; index++)
            {
                if ((_state.SuccessfulMask & (1 << index)) == 0)
                    continue;
                successes++;
                if (_rewardsAllowed)
                    rewards.Append('\n').Append(_rewardNames[index]);
            }
            var text = new StringBuilder();
            text.Append(Localized("鉴定成功：", "鑑定成功：")).Append(successes).Append(" / 5\n")
                .Append(Localized("剩余时间：", "剩餘時間：")).Append(_state.RemainingSeconds)
                .Append(Localized(" 秒　剩余放大镜：", " 秒　剩餘放大鏡：")).Append(_state.MagnifiersRemaining)
                .Append("\n<size=22><color=#FFDC8F>").Append(Localized("总分数：", "總分數：")).Append(_state.Score).Append("</color></size>");
            if (_rewardsAllowed)
            {
                text.Append("\n\n<color=#A0E6D3>").Append(Localized("获得物品", "獲得物品")).Append("</color>")
                    .Append(successes == 0 ? Localized("\n无", "\n無") : rewards.ToString());
            }
            if (overflow)
                text.Append(Localized("\n\n<color=#FFC79A>物品数量已达上限，奖励尚未领取。</color>",
                    "\n\n<color=#FFC79A>物品數量已達上限，獎勵尚未領取。</color>"));
            status.text = text.ToString();
            string claim = overflow ? Localized("重试领取", "重試領取") : Localized("确定", "確定");
            _prizeDialog.Show(Localized("鉴定结果", "鑑定結果"), status.text, claim,
                    overflow ? Localized("放弃奖励并继续", "放棄獎勵並繼續") : null);

        }

        internal void Animate(float delta)
        {
            _time.style.opacity = _seconds <= 10 ? .75f + .25f * Mathf.Cos(Time.unscaledTime * 7) : 1;
        }

        public void Dispose()
        {
            _screen.HeldInputCleared -= CancelDrag;
            CancelDrag();
        }
    }
}
#endif
