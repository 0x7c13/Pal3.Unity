// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Services
{
    using System;
    using static GameSystems.Special.PawnshopState;
    using UnityEngine;
    using UnityEngine.UIElements;

    internal sealed partial class ServiceScreen
    {
        private const string Grades = "EDCBA";
        private SliderInt _slider;
        private Action _refreshGrade;
        private Action _refreshAmount;

        private int NextGrade => GradeCost - _data.Investment % GradeCost;

        private void DrawGrade()
        {
            float w = _rightWidth;
            float u = _u;
            var home = _data.Pawnshop;
            Ring(156 * u, 273 * u);
            var grade = Text(_sheet, "", new Rect(0, 63 * u, w, 180 * u), 5.1f, "gold", TextAnchor.MiddleCenter);
            var amount = Text(_sheet, "", new Rect(0, 299 * u, w, 61 * u), 1.43f, "gold", TextAnchor.MiddleCenter);
            var progress = Box(_sheet, new Rect(66 * u, 384 * u, w - 132 * u, 5 * u), "track");
            var fill = Box(progress, new Rect(0, 0, 0, 5 * u), "underline");
            var ticks = Box(_sheet, new Rect(0, 360 * u, w, 82 * u));
            var summary = Text(_sheet, "", new Rect(26 * u, 444 * u, w - 52 * u, 99 * u), 1.12f, "muted", TextAnchor.MiddleCenter);
            int previous = -1;
            _refreshGrade = () =>
            {
                int total = _data.Investment + _data.Price;
                int level = LevelFor(total);
                amount.text = _data.Message ?? (_data.Invest == null ? T("累计投资", "累計投資") : T("投资后", "投資後")) + $"　{total:N0} 文";
                fill.style.width = (w - 132 * u) * total / MaximumInvestment;
                summary.text = _data.Summary ?? (level == 4
                    ? T("已达最高等级", "已達最高等級")
                    : $"升至 {Grades[level + 1]} {T("级还需", "級還需")} {(level + 1) * GradeCost - total:N0} 文");
                if (!string.IsNullOrEmpty(home?.NextServices))
                    summary.text += T("\n下一级开放　", "\n下一級開放　") + home.NextServices;
                if (previous == level)
                    return;
                previous = level;
                grade.text = Grades[level].ToString();
                ticks.Clear();
                for (int i = 0; i < Grades.Length; i++)
                {
                    float x = 66 * u + i * (w - 132 * u) / 4;
                    Diamond(ticks, x, 26 * u, 11 * u, i <= level ? Gold : Accent);
                    Text(ticks, Grades[i].ToString(), new Rect(x - 26 * u, 38 * u, 52 * u, 44 * u), 1.15f, i <= level ? "gold" : "muted", TextAnchor.MiddleCenter);
                }
            };
            _refreshGrade();
            if (home != null)
            {
                Box(_sheet, new Rect(25 * u, 551 * u, w - 50 * u, 1), "line");
                string policy = $"{home.ModeName}　·　{T("当期", "當期")} {home.PeriodLabel}" +
                    $"　利息 {home.AccrualLabel}　{T("赎当", "贖當")} {home.UnhockLabel}";
                Text(_sheet, policy, new Rect(25 * u, 554 * u, w - 50 * u, 68 * u), 1.03f, "gold", TextAnchor.MiddleCenter);
            }
        }

        private void DrawInvestment()
        {
            float u = _u;
            float w = _width;
            if (_data.Maximum <= 0)
            {
                string reason = _data.Investment >= MaximumInvestment ? T("已达最高等级", "已達最高等級") : T("没有可用的资金", "沒有可用的資金");
                Text(_list, reason, new Rect(0, 132 * u, w, 83 * u), 1.38f, "gold", TextAnchor.MiddleCenter);
                Button(_list, new Rect(0, 293 * u, w, 75 * u), T("返回当铺", "返回當鋪"), Act.No, true);
                return;
            }

            var amount = Text(_list, "", new Rect(0, 0, w, 80 * u), 1.9f, "gold", TextAnchor.MiddleCenter);
            var balance = Text(_list, "", new Rect(0, 80 * u, w, 52 * u), 1.14f, "muted", TextAnchor.MiddleCenter);
            var fill = SliderFill(_list, new Rect(26 * u, 165 * u, w - 52 * u, 8 * u), 17 * u);
            _slider = Add(_list, new SliderInt(1, _data.Maximum) { focusable = false }, new Rect(26 * u, 131 * u, w - 52 * u, 76 * u));
            _slider.style.opacity = 0;
            _slider.pickingMode = PickingMode.Position;
            _slider.RegisterValueChangedCallback(e =>
            {
                if (Ready && !BlockTabs)
                    SetAmount(e.newValue);
            });
            _refreshAmount = () =>
            {
                _slider.SetValueWithoutNotify(_data.Price);
                amount.text = $"{_data.Price:N0} 文";
                balance.text = $"{T("余钱", "餘錢")} {_menu.Money - _data.Price:N0} 文";
                float progress = _data.Maximum == 1 ? 1 : Mathf.InverseLerp(1, _data.Maximum, _data.Price);
                fill.style.width = Length.Percent(100 * progress);
            };
            _refreshAmount();
            string[] labels = { "−1,000", "−1", "+1", "+1,000" };
            Act[] steps = { Act.Down, Act.Less, Act.More, Act.Up };
            float stride = w / 4;
            for (int i = 0; i < steps.Length; i++)
                Button(_list, new Rect(i * stride + 4 * u, 219 * u, stride - 8 * u, 68 * u), labels[i], steps[i]);
            Button(_list, new Rect(4 * u, 318 * u, w / 2 - 8 * u, 70 * u), T("升至下一级", "升至下一級"), Act.Grade, false, NextGrade <= _data.Maximum);
            Button(_list, new Rect(w / 2 + 4 * u, 318 * u, w / 2 - 8 * u, 70 * u), T("最大金额", "最大金額"), Act.Maximum);
            Text(_list, T("← →  调整 1 文　　 ↑ ↓  调整 1,000 文", "← →  調整 1 文　　 ↑ ↓  調整 1,000 文"),
                new Rect(0, 396 * u, w, 67 * u), 1.03f, "muted", TextAnchor.MiddleCenter);
            Button(_list, new Rect(0, 474 * u, w, 80 * u), T("确认投资", "確認投資"), Act.Use, true);
        }

        private void SetAmount(int amount)
        {
            amount = Math.Clamp(amount, 1, _data.Maximum);
            if (amount == _data.Price)
                return;
            _data.Price = amount;
            _refreshAmount();
            _refreshGrade();
        }

        private void InvestmentInput(bool confirm, bool horizontal, int step, object hit)
        {
            if (_data.Maximum <= 0)
            {
                if (confirm)
                    Back();
                return;
            }

            int value = _data.Price;
            if (!confirm)
                SetAmount(value + (horizontal ? step : -1000 * step));
            else if (hit is null or Act.Use)
                Ask(T("确认投资", "確認投資"), $"投入 {value:N0} 文，{T("余钱", "餘錢")} {_menu.Money - value:N0} 文。\n" +
                    T("已投入的资金无法取回。", "已投入的資金無法取回。"), () => _data.Invest(value));
            else
                SetAmount(hit switch
                {
                    Act.Less => value - 1,
                    Act.More => value + 1,
                    Act.Down => value - 1000,
                    Act.Up => value + 1000,
                    Act.Grade => NextGrade,
                    Act.Maximum => _data.Maximum,
                    _ => value,
                });
        }
    }
}
#endif
