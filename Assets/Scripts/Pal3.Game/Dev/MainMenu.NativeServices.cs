// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Team;
#if PAL3
    using GameSystems.Trading;
#endif
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        private static readonly Color NativeInkMuted = new(0.24f, 0.22f, 0.16f);
        private static readonly Color NativeInkDanger = new(0.62f, 0.12f, 0.10f);
        private static readonly Color NativeInkGood = new(0.08f, 0.36f, 0.14f);
        private static readonly Color NativeAccentGold = new(0.98f, 0.84f, 0.38f);
        private static readonly Color NativeAccentCyan = new(143 / 255f, 244 / 255f, 1f);
        private static readonly Color NativeDisabledLight = new(0.66f, 0.62f, 0.52f);

#if PAL3
        private const string NativeRawBtnPrefix = @"SubGame\HockShop\Control\rawbtn";
        private const string NativeRawBtnDisabled = @"SubGame\HockShop\Control\unrawbtn.tga";
        private const string NativeListFramePath = @"ui\GameMainUI\Equip\ListFrame.tga";
#elif PAL3A
        private const string NativeRawBtnPrefix = @"ui\subgame\hockshop\control\rawbtn";
        private const string NativeRawBtnDisabled = @"ui\subgame\hockshop\control\unrawbtn.tga";
        private const string NativeListFramePath = @"ui\gamemainui\communal\listframe.tga";
#endif

        // StpCtl's exit is an end cap for the toolbar. Service pages need the standalone icon.
        private const string NativeExitBtnPrefix = @"ui\Menu\Sub_Exit";
        private static readonly Rect NativeExitBtnRect = new(748, 544, 44, 50);

#if PAL3
        private static readonly Rect NativeTradeWindowCrop = new(24, 196, 182, 208);
#endif
        private const string NativeInfoFramePath = @"ui\GameMainUI\Communal\Info.tga";
        private const string NativeYesBtnPrefix = @"ui\GameMainUI\MUIDialog\Normal\Yes";
        private const string NativeNoBtnPrefix = @"ui\GameMainUI\MUIDialog\Normal\No";
        private const string NativeBuyGridPath = @"ui\assistant\Communal\Buy_Grid.tga";
        private const string NativeSaleGridPath = @"ui\assistant\Communal\Sale_Grid.tga";
        private const string NativeSelRowPath = @"ui\assistant\Communal\ListBoxSelPic.tga";
        private const string NativeAddBtnPrefix = @"ui\assistant\Communal\Add";
        private const string NativeAddBtnDisabled = @"ui\assistant\Communal\UnAdd.tga";
        private const string NativeSubBtnPrefix = @"ui\assistant\Communal\Sub";
        private const string NativeSubBtnDisabled = @"ui\assistant\Communal\UnSub.tga";

        private bool ShouldShowServiceToolbar(Action back) => HasNativeToolbarSession && back != null;

        private void NativeRenderServicePage(string title, string description, Action back,
            IEnumerable<(string Text, Action Select)> rows)
        {
            var list = rows?.ToList() ?? new List<(string Text, Action Select)>();
            NativeMenuPage page = _nativeServicePage;
            bool showToolbar = ShouldShowServiceToolbar(back);
            NativeBegin(page, title, back, navigation: showToolbar, toolbarSubpage: true);

            bool hasDescription = !string.IsNullOrWhiteSpace(description);
            float bottomLimit = showToolbar ? 536f : 566f;

            if (_serviceWaiter != null && page is NativeMenuPage.Trade or NativeMenuPage.Hotel or NativeMenuPage.Pawnshop)
            {
                RenderFlagServiceFallback(title, description, back, list, bottomLimit);
                return;
            }

            Rect panel = new(118, 56, 564, bottomLimit - 72f);
            NativePanel(panel);

            if (!string.IsNullOrWhiteSpace(title))
            {
                var heading = _nativeView.Text("Service title", title,
                    new Rect(panel.x + 26, panel.y + 18, panel.width - 52, 32), 22, NativeAccentGold);
                heading.alignment = TextAlignmentOptions.Center;
            }

            float contentTop = panel.y + 58f;
            if (hasDescription)
            {
                string clean = CleanServiceText(description);
                float descHeight = Mathf.Clamp(EstimateWrappedHeight(clean, panel.width - 68f, 17) + 12f, 44f, 120f);
                ScrollRect descScroll = _nativeView.Scroll("Service desc scroll",
                    new Rect(panel.x + 26, contentTop, panel.width - 52, descHeight),
                    Mathf.Max(descHeight, EstimateWrappedHeight(clean, panel.width - 84f, 17) + 8f));
                _nativeView.Text("Service desc", clean,
                    new Rect(4, 2, panel.width - 86, Mathf.Max(descHeight, EstimateWrappedHeight(clean, panel.width - 84f, 17) + 8f)),
                    17, NativeLight, descScroll.content);
                contentTop += descHeight + 10f;
            }

            float footerHeight = back != null ? 54f : 18f;
            float listHeight = Mathf.Max(80f, panel.yMax - contentTop - footerHeight);
            const float rowHeight = 40f;
            const float rowStep = 46f;
            float innerHeight = Mathf.Max(listHeight, list.Count * rowStep + 8f);
            ScrollRect scroll = _nativeView.Scroll("Service rows",
                new Rect(panel.x + 26, contentTop, panel.width - 52, listHeight), innerHeight);

            Button preferred = null;
            for (int i = 0; i < list.Count; i++)
            {
                (string text, Action select) = list[i];
                Rect rowRect = new(6, 4 + i * rowStep, panel.width - 90, rowHeight);
                if (select != null)
                {
                    Button button = NativeArtLabelButton(text, rowRect, select,
                        NativeRawBtnPrefix, NativeInk, 17, TextAlignmentOptions.Center,
                        enabled: true, parent: scroll.content);
                    preferred ??= button;
                }
                else
                {
                    _nativeView.Picture(NativeRawBtnDisabled, rowRect, scroll.content, sliced: true);
                    var label = _nativeView.Text("Info row " + i, text,
                        new Rect(rowRect.x + 12, rowRect.y + 4, rowRect.width - 24, rowRect.height - 8),
                        16, NativeInkMuted, scroll.content);
                    label.alignment = TextAlignmentOptions.Center;
                }
            }

            if (back != null)
            {
                Button backButton = NativeArtLabelButton("返回",
                    new Rect(panel.x + (panel.width - 132) * 0.5f, panel.yMax - 46, 132, 32),
                    NativeClick(back), NativeRawBtnPrefix, NativeInk, 17);
                preferred ??= backButton;
            }

            NativeComplete(preferred);
        }

        private void NativeRenderServiceText(string title, string text, Action back, int page = 0)
        {
            NativeMenuPage kind = _nativeServicePage;
            bool showToolbar = ShouldShowServiceToolbar(back);
            NativeBegin(kind, title, back, navigation: showToolbar, toolbarSubpage: true);

            float bottomLimit = showToolbar ? 536f : 568f;
            Rect panel = new(92, 54, 616, bottomLimit - 68f);
            NativePanel(panel);

            var heading = _nativeView.Text("Text title", title ?? string.Empty,
                new Rect(panel.x + 28, panel.y + 18, panel.width - 56, 34), 22, NativeAccentGold);
            heading.alignment = TextAlignmentOptions.Center;

            string body = CleanServiceText(text);
            float bodyTop = panel.y + 62f;
            float bodyHeight = panel.yMax - bodyTop - (back != null ? 58f : 24f);
            float textWidth = panel.width - 96f;
            float contentHeight = Mathf.Max(bodyHeight, EstimateWrappedHeight(body, textWidth, 18) + 24f);
            ScrollRect scroll = _nativeView.Scroll("Service text scroll",
                new Rect(panel.x + 30, bodyTop, panel.width - 60, bodyHeight), contentHeight);
            _nativeView.Text("Service text body", body,
                new Rect(6, 6, textWidth, contentHeight - 8f), 18, NativeLight, scroll.content);

            Button preferred = null;
            if (back != null)
            {
                preferred = NativeArtLabelButton("返回",
                    new Rect(panel.x + (panel.width - 136) * 0.5f, panel.yMax - 48, 136, 34),
                    NativeClick(back), NativeRawBtnPrefix, NativeInk, 17);
            }

            NativeComplete(preferred);
        }

        private void RenderFlagServiceFallback(string title, string description, Action back,
            List<(string Text, Action Select)> list, float bottomLimit)
        {
            var entries = new List<(string Label, Action Action, bool Enabled)>();
            foreach ((string text, Action select) in list)
                entries.Add((text, select, select != null));
            if (back != null)
                entries.Add(("离开", back, true));

            Button preferred = RenderScrollFlagColumn(new Vector2(68, 76), entries,
                bindDefaultSound: _nativeServicePage is NativeMenuPage.Trade or NativeMenuPage.Pawnshop);

            Rect infoRect = new(246, 76, 486, Mathf.Min(420f, bottomLimit - 96f));
            NativePanel(infoRect);
            if (!string.IsNullOrWhiteSpace(title))
            {
                _nativeView.Text("Service heading", title,
                    new Rect(infoRect.x + 24, infoRect.y + 20, infoRect.width - 48, 32), 21, NativeAccentGold);
            }

            if (!string.IsNullOrWhiteSpace(description))
            {
                string body = CleanServiceText(description);
                float bodyH = infoRect.height - 84f;
                float contentH = Mathf.Max(bodyH, EstimateWrappedHeight(body, infoRect.width - 78f, 18) + 16f);
                ScrollRect scroll = _nativeView.Scroll("Flag body scroll",
                    new Rect(infoRect.x + 24, infoRect.y + 62, infoRect.width - 48, bodyH), contentH);
                _nativeView.Text("Flag body", body,
                    new Rect(4, 4, infoRect.width - 80f, contentH), 18, NativeLight, scroll.content);
            }

            NativeComplete(preferred);
        }

        internal void NativeRenderHotelHome(string hotelName, int price, int money, string greeting,
            Action stayAction, Action talkAction, Action leaveAction)
        {
            _nativeServicePage = NativeMenuPage.Hotel;
            NativeBegin(NativeMenuPage.Hotel, hotelName, leaveAction, navigation: false);

            var flagItems = new List<(string Label, Action Action, bool Enabled)>
            {
                ("住宿", stayAction, stayAction != null),
            };
            if (talkAction != null)
                flagItems.Add(("交谈", NativeClick(talkAction), true));
            flagItems.Add(("离开", leaveAction, true));

            Button preferred = RenderScrollFlagColumn(new Vector2(88, 120), flagItems, bindDefaultSound: false);

            Rect card = new(268, 120, 446, 300);
            NativePanel(card);
            _nativeView.Text("Hotel title", string.IsNullOrWhiteSpace(hotelName) ? "客栈" : hotelName,
                new Rect(card.x + 26, card.y + 22, card.width - 52, 34), 24, NativeAccentGold);

            string summary = string.IsNullOrWhiteSpace(greeting)
                ? "住宿可恢复全队的精与神。"
                : CleanServiceText(greeting);
            _nativeView.Text("Hotel greeting", summary,
                new Rect(card.x + 26, card.y + 68, card.width - 52, 118), 18, NativeLight);

            _nativeView.Text("Hotel price", $"住宿费用：{price} 文",
                new Rect(card.x + 26, card.y + 198, card.width - 52, 28), 19,
                money >= price ? NativeAccentCyan : new Color(1f, 0.55f, 0.48f));
            _nativeView.Text("Hotel money", $"当前持有：{money} 文",
                new Rect(card.x + 26, card.y + 232, card.width - 52, 26), 17, NativeLight);

            NativeComplete(preferred);
        }

        internal void NativeRenderHotelConfirm(string hotelName, int price, int money, string prompt,
            Action confirmAction, Action backAction)
        {
            _nativeServicePage = NativeMenuPage.Hotel;
            NativeBegin(NativeMenuPage.Hotel, "确认住宿", backAction, navigation: false);

            Rect card = new(166, 138, 468, 296);
            NativePanel(card);

            var titleText = _nativeView.Text("Confirm title",
                string.IsNullOrWhiteSpace(hotelName) ? "确认住宿" : $"{hotelName} · 确认住宿",
                new Rect(card.x + 26, card.y + 20, card.width - 52, 34), 22, NativeAccentGold);
            titleText.alignment = TextAlignmentOptions.Center;

            string body = string.IsNullOrWhiteSpace(prompt)
                ? $"是否花费 {price} 文住宿休息？"
                : CleanServiceText(prompt);
            _nativeView.Text("Confirm body", body,
                new Rect(card.x + 28, card.y + 66, card.width - 56, 116), 18, NativeLight);

            _nativeView.Text("Confirm cost", $"需支付 {price} 文（持有 {money} 文）",
                new Rect(card.x + 28, card.y + 192, card.width - 56, 28), 17,
                money >= price ? NativeAccentCyan : new Color(1f, 0.55f, 0.48f)).alignment = TextAlignmentOptions.Center;

            Button confirm = NativeButton($"确认支付 {price} 文",
                new Rect(card.x + 96, card.y + 236, 112, 34), NativeClick(confirmAction), NativeYesBtnPrefix);
            NativeButton("取消",
                new Rect(card.x + 260, card.y + 236, 112, 34), NativeClick(backAction), NativeNoBtnPrefix);

            NativeComplete(confirm);
        }

#if PAL3
        private const string PawnshopGrades = "EDCBA";
        internal static readonly string[] PawnshopPeriods = { "长", "普通", "短" };

        internal sealed class NativePawnshopHomeModel
        {
            internal int Level;
            internal int Investment;
            internal string NextServices;
            internal bool Rested;
            internal string ModeName;
            internal int Money;
            internal string PeriodLabel;
            internal string AccrualLabel;
            internal string UnhockLabel;
            internal Action Invest;
            internal Action Exhibit;
            internal Action BuyStock;
            internal Action SellItems;
            internal Action Settings;
            internal Action Talk;
            internal Action Rest;
            internal Action Leave;
        }

        internal void NativeRenderPawnshopHome(NativePawnshopHomeModel model)
        {
            _nativeServicePage = NativeMenuPage.Pawnshop;
            NativeBegin(NativeMenuPage.Pawnshop, "新安当", model.Leave, navigation: false);

            var flagItems = new List<(string Label, Action Action, bool Enabled)>();
            void AddFlag(string label, Action action, string sound = NativeSfxOk)
            {
                if (action != null)
                {
                    flagItems.Add((label, NativeClick(action, sound), true));
                }
            }

            AddFlag("投资", model.Invest, model.Money <= 0 || model.Level >= 4 ? NativeSfxPopup : NativeSfxOk);
            AddFlag("古董陈列", model.Exhibit);
            AddFlag("收购死当物", model.BuyStock);
            AddFlag("出售物品", model.SellItems);
            AddFlag("经营方针", model.Settings);
            AddFlag("交谈", model.Talk);
            AddFlag("休息", model.Rest);
            AddFlag("离开", model.Leave);

            Button preferred = RenderScrollFlagColumn(new Vector2(68, 72), flagItems, bindDefaultSound: false);

            Rect card = new(244, 72, 490, 386);
            NativePanel(card);
            char grade = PawnshopGrades[Math.Clamp(model.Level, 0, 4)];
            float x = card.x + 30;
            float width = card.width - 60;
            _nativeView.Text("Pawnshop title", $"新安当 · {grade} 级当铺",
                new Rect(x, card.y + 22, 200, 36), 24, NativeAccentGold);
            _nativeView.Text("Pawnshop cash", $"持有 {model.Money:N0} 文",
                new Rect(x + 200, card.y + 24, width - 200, 32), 17, NativeLight)
                .alignment = TextAlignmentOptions.MidlineRight;

            _nativeView.Text("Pawnshop investment", $"累计投资　{model.Investment:N0} / 500,000 文",
                new Rect(x, card.y + 78, width, 30), 18, NativeLight);
            float step = (width - 24) / 4;
            for (int i = 0; i < PawnshopGrades.Length; i++)
            {
                float center = x + 12 + i * step;
                _nativeView.Text("Pawnshop grade", PawnshopGrades[i].ToString(),
                    new Rect(center - 12, card.y + 130, 24, 26), 16, i <= model.Level ? NativeAccentGold : NativeDisabledLight)
                    .alignment = TextAlignmentOptions.Center;
                if (i == 4)
                    break;

                var track = new Rect(center + 2, card.y + 116, step - 4, 9);
                DrawNativeSolidBox(_nativeView, "Investment track", track, new Color32(47, 79, 82, 255));
                float fill = Mathf.Clamp01(model.Investment / 125000f - i);
                if (fill > 0)
                {
                    track.width *= fill;
                    DrawNativeSolidBox(_nativeView, "Investment progress", track, fill >= 1 ? NativeAccentGold : NativeAccentCyan);
                }
            }

            string nextHint = model.Level >= 4
                ? "已达最高等级，所有经营权限均已开放。"
                : $"升至 {PawnshopGrades[model.Level + 1]} 级还需投资 {((model.Level + 1) * 125000 - model.Investment):N0} 文";
            _nativeView.Text("Pawnshop grade hint", nextHint,
                new Rect(x, card.y + 166, width, 30), 18, NativeAccentCyan);
            if (!string.IsNullOrEmpty(model.NextServices))
                _nativeView.Text("Pawnshop unlocks", $"下一级开放：{model.NextServices}",
                    new Rect(x, card.y + 199, width, 32), 17, NativeLight);

            DrawNativeSolidBox(_nativeView, "Policy divider", new Rect(x, card.y + 245, width, 1), NativeGoldBorder);
            _nativeView.Text("Pawnshop stats",
                $"经营重点：{model.ModeName}\n当期：{model.PeriodLabel}   ·   利息：{model.AccrualLabel}   ·   赎当：{model.UnhockLabel}",
                new Rect(x, card.y + 265, width, 58), 18, NativeLight);
            if (model.Rested)
                _nativeView.Text("Pawnshop rested", "休息完毕，全队精、气、神已恢复。",
                    new Rect(x, card.y + 334, width, 30), 17, NativeAccentCyan);

            NativeComplete(preferred);
        }

        internal void NativeRenderPawnshopUpgrade(int level, int investment, string services, Action back)
        {
            string title = $"当铺升至 {PawnshopGrades[level]} 级";
            NativeBegin(NativeMenuPage.Pawnshop, title, back, navigation: false);
            NativePanel(new Rect(155, 164, 490, 272));
            _nativeView.Text("Upgrade title", title, new Rect(180, 198, 440, 36), 25, NativeAccentGold)
                .alignment = TextAlignmentOptions.Center;
            _nativeView.Text("Upgrade total", $"累计投资 {investment:N0} 文",
                new Rect(180, 247, 440, 30), 18, NativeLight).alignment = TextAlignmentOptions.Center;
            string message = !string.IsNullOrEmpty(services) ? $"新开放：{services}" :
                level >= 4 ? "所有经营权限均已开放。" : $"距下一级还需投资 {(level + 1) * 125000 - investment:N0} 文。";
            _nativeView.Text("Upgrade services", message, new Rect(180, 284, 440, 58), 17, NativeAccentCyan)
                .alignment = TextAlignmentOptions.Center;
            Button home = NativeArtLabelButton("返回当铺", new Rect(328, 365, 144, 36),
                NativeClick(back), NativeRawBtnPrefix, NativeInk, 18);
            NativeComplete(home);
        }

        internal void NativeRenderPawnshopInvest(int level, int currentInvestment, int money, int amount, int maximum,
            Action<int> confirmInvest, Action back)
        {
            _nativeServicePage = NativeMenuPage.Pawnshop;
            NativeBegin(NativeMenuPage.Pawnshop, "当铺投资", back, navigation: false);

            const string investBg = @"SubGame\HockShop\Invest\Invest_Frame.tga";
            const string dragBg = @"SubGame\HockShop\Invest\DragBar_bk.tga";

            int selectedAmount = maximum > 0 ? Math.Clamp(amount, 1, maximum) : 0;

            Rect board = new(128, 84, 543, 234);
            bool nativeFrame = _nativeView.Picture(investBg, board) != null;
            if (!nativeFrame)
                NativePanel(board);

            // The native frame already contains the captions; fill its original value slots.
            char grade = PawnshopGrades[Math.Clamp(level, 0, 4)];
            _nativeView.Text("Invest grade", nativeFrame ? grade.ToString() : $"当铺等级：{grade} 级",
                new Rect(board.x + 290, board.y + 3, 128, 22), 17, NativeAccentGold);
            _nativeView.Text("Invest cap", nativeFrame ? "500,000" : "上限 500,000 文",
                new Rect(board.x + 181, board.y + 46, 128, 30), 17, NativeLight);
            _nativeView.Text("Invest existing", nativeFrame ? $"{currentInvestment:N0}" : $"已投资：{currentInvestment:N0}",
                new Rect(board.x + 416, board.y + 46, 120, 30), 17, NativeLight);
            var cash = _nativeView.Text("Invest cash", nativeFrame ? $"{money:N0}" : $"持有：{money:N0}",
                new Rect(board.x + 181, board.y + 87, 104, 30), 17, NativeLight);
            ConfigureTradeCellLabel(cash, TextAlignmentOptions.MidlineLeft, 17, 11, TextOverflowModes.Truncate);
            TextMeshProUGUI selectedText = _nativeView.Text("Invest selected", "0",
                new Rect(board.x + 416, board.y + 87, 120, 30), 18, NativeAccentCyan);

            _nativeView.Picture(dragBg, new Rect(board.x + 70, board.y + 130, 404, 37));
            TextMeshProUGUI preview = _nativeView.Text("Investment preview", string.Empty,
                new Rect(board.x + 18, board.y + 169, board.width - 36, 28), 16, NativeAccentCyan);
            preview.alignment = TextAlignmentOptions.Center;

            Slider amountSlider = null;
            Button decButton = null;
            TextMeshProUGUI decLabel = null;
            Button incButton = null;
            TextMeshProUGUI incLabel = null;
            Button nextGradeButton = null;
            TextMeshProUGUI nextGradeLabel = null;
            Button maxButton = null;
            TextMeshProUGUI maxLabel = null;
            Button confirmButton = null;
            Button backButton = null;
            int nextGradeTarget = (level + 1) * 125000 - currentInvestment;

            void RebuildInvestNavigation()
            {
                if (maximum <= 0 || confirmButton == null || backButton == null)
                    return;

                var stepRow = new List<Button>(4);
                void CollectStep(Button candidate)
                {
                    if (candidate == null)
                        return;

                    if (candidate.interactable)
                    {
                        stepRow.Add(candidate);
                    }
                    else
                    {
                        candidate.navigation = new Navigation
                        {
                            mode = Navigation.Mode.None,
                        };
                    }
                }

                CollectStep(decButton);
                CollectStep(incButton);
                CollectStep(nextGradeButton);
                CollectStep(maxButton);

                for (int i = 0; i < stepRow.Count; i++)
                {
                    stepRow[i].navigation = new Navigation
                    {
                        mode = Navigation.Mode.Explicit,
                        selectOnLeft = i > 0 ? stepRow[i - 1] : null,
                        selectOnRight = i + 1 < stepRow.Count ? stepRow[i + 1] : null,
                        selectOnUp = amountSlider,
                        selectOnDown = i < (stepRow.Count + 1) / 2 ? confirmButton : backButton,
                    };
                }

                if (amountSlider != null)
                {
                    amountSlider.navigation = new Navigation
                    {
                        mode = Navigation.Mode.Explicit,
                        selectOnLeft = null,
                        selectOnRight = null,
                        selectOnUp = null,
                        selectOnDown = stepRow.Count > 0 ? (Selectable)stepRow[0] : confirmButton,
                    };
                }

                confirmButton.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = null,
                    selectOnRight = backButton,
                    selectOnUp = stepRow.Count > 0 ? (Selectable)stepRow[0] : amountSlider,
                    selectOnDown = null,
                };

                backButton.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = confirmButton,
                    selectOnUp = stepRow.Count > 0 ? (Selectable)stepRow[^1] : amountSlider,
                };
            }

            static TextMeshProUGUI GetStepLabel(Button button) =>
                button == null ? null : button.GetComponentsInChildren<TextMeshProUGUI>(includeInactive: false).FirstOrDefault();

            void SetStepButtonState(Button button, TextMeshProUGUI label, bool enabled)
            {
                if (button == null)
                    return;

                button.interactable = enabled;
                if (label != null)
                    label.color = enabled ? NativeInk : NativeInkMuted;
            }

            void ApplyAmount(int nextAmount, bool syncSlider)
            {
                if (maximum <= 0)
                    return;

                int amount = Math.Clamp(nextAmount, 1, maximum);
                if (amount != selectedAmount)
                {
                    PlayNativeUiFeedbackSfx(NativeSfxQuantity);
                }

                selectedAmount = amount;
                selectedText.text = nativeFrame ? $"{selectedAmount:N0}" : $"投资：{selectedAmount:N0}";
                preview.text = $"投资后余钱 {money - selectedAmount:N0} 文　·　累计投资 {currentInvestment + selectedAmount:N0} 文";

                if (syncSlider && amountSlider != null && maximum > 1)
                    amountSlider.SetValueWithoutNotify((selectedAmount - 1f) / (maximum - 1f));

                UpdateNativeButtonLabel(confirmButton, $"确认投资 {selectedAmount:N0} 文");

                SetStepButtonState(decButton, decLabel, selectedAmount > 1);
                SetStepButtonState(incButton, incLabel, selectedAmount < maximum);
                SetStepButtonState(nextGradeButton, nextGradeLabel, nextGradeTarget <= maximum && selectedAmount != nextGradeTarget);
                SetStepButtonState(maxButton, maxLabel, selectedAmount != maximum);

                _nativeView.RefreshNavigation();
                RebuildInvestNavigation();
            }

            if (maximum > 1)
            {
                float normalized = (selectedAmount - 1f) / (maximum - 1f);
                amountSlider = _nativeView.Slider("投资金额滑条", new Rect(board.x + 92, board.y + 136, 360, 26), normalized, value =>
                {
                    int target = Mathf.Clamp(Mathf.RoundToInt(1f + value * (maximum - 1)), 1, maximum);
                    if (target != selectedAmount)
                        ApplyAmount(target, syncSlider: false);
                });
            }

            Rect controls = new(board.x, 336, board.width, 196);
            NativePanel(controls);

            string guide = level < 4 && maximum > 0 && maximum < nextGradeTarget
                ? $"升至 {PawnshopGrades[level + 1]} 级需再投资 {nextGradeTarget:N0} 文，当前还差 {nextGradeTarget - maximum:N0} 文。"
                : "总投资达到 125,000 / 250,000 / 375,000 / 500,000 文时，当铺将分别升至 D / C / B / A 级。";
            _nativeView.Text("Invest guide", guide,
                new Rect(controls.x + 24, controls.y + 16, controls.width - 48, 44), 16, NativeLight);

            Button preferred = null;
            if (maximum > 0)
            {
                int stepY = (int)(controls.y + 70);

                decButton = NativeArtLabelButton("-10,000", new Rect(controls.x + 24, stepY, 108, 32),
                    () => ApplyAmount(selectedAmount - 10000, syncSlider: true), NativeRawBtnPrefix, NativeInk, 15,
                    enabled: selectedAmount > 1);
                decLabel = GetStepLabel(decButton);

                incButton = NativeArtLabelButton("+10,000", new Rect(controls.x + 144, stepY, 108, 32),
                    () => ApplyAmount(selectedAmount + 10000, syncSlider: true), NativeRawBtnPrefix, NativeInk, 15,
                    enabled: selectedAmount < maximum);
                incLabel = GetStepLabel(incButton);

                if (level < 4 && nextGradeTarget > 0)
                {
                    nextGradeButton = NativeArtLabelButton($"升至 {PawnshopGrades[level + 1]} 级",
                        new Rect(controls.x + 264, stepY, 122, 32),
                        () => ApplyAmount(nextGradeTarget, syncSlider: true), NativeRawBtnPrefix, NativeInk, 15,
                        enabled: nextGradeTarget <= maximum && selectedAmount != nextGradeTarget);
                    nextGradeLabel = GetStepLabel(nextGradeButton);
                }

                maxButton = NativeArtLabelButton($"全部 ({maximum:N0})",
                    new Rect(controls.x + 398, stepY, 122, 32),
                    () => ApplyAmount(maximum, syncSlider: true), NativeRawBtnPrefix, NativeInk, 15,
                    enabled: selectedAmount != maximum);
                maxLabel = GetStepLabel(maxButton);

                confirmButton = NativeArtLabelButton($"确认投资 {selectedAmount:N0} 文",
                    new Rect(controls.x + 92, controls.y + 128, 208, 36),
                    NativeClick(() => confirmInvest?.Invoke(selectedAmount)), NativeRawBtnPrefix, NativeInk, 17);
                preferred = confirmButton;

                backButton = NativeArtLabelButton("返回",
                    new Rect(controls.x + 332, controls.y + 128, 118, 36), NativeClick(back), NativeRawBtnPrefix, NativeInk, 17);
            }
            else
            {
                _nativeView.Text("Invest blocked",
                    currentInvestment >= 500000 ? "已达到最高投资额，无需继续投资。" : "当前金钱不足，无法投资。",
                    new Rect(controls.x + 24, controls.y + 76, controls.width - 48, 32), 18,
                    new Color(1f, 0.72f, 0.52f)).alignment = TextAlignmentOptions.Center;
                preferred = NativeArtLabelButton("返回",
                    new Rect(controls.x + 210, controls.y + 128, 124, 34), NativeClick(back), NativeRawBtnPrefix, NativeInk, 17);
            }

            NativeComplete(preferred);
            if (maximum > 0)
                ApplyAmount(selectedAmount, syncSlider: false);
        }

        internal void NativeRenderPawnshopSettings(string[] modes, int currentMode,
            int period, int accrual, int unhock,
            Action<int> selectMode, Action<int> setPeriod, Action<int> setAccrual, Action<int> setUnhock, Action back)
        {
            _nativeServicePage = NativeMenuPage.Pawnshop;
            NativeBegin(NativeMenuPage.Pawnshop, "经营方针", back, navigation: false);

            string[] levels = { "高", "中", "低" };
            Rect left = new(64, 72, 274, 434);
            Rect right = new(356, 72, 384, 434);
            NativePanel(left);
            NativePanel(right);

            _nativeView.Text("Policy mode heading", "经营重点",
                new Rect(left.x + 22, left.y + 20, left.width - 44, 30), 21, NativeAccentGold);
            _nativeView.Text("Policy mode sub", "影响死当物进货品类比例",
                new Rect(left.x + 22, left.y + 52, left.width - 44, 24), 15, NativeLight);
            _nativeView.Text("Policy applied", "★ 当前方针，选择后立即生效",
                new Rect(left.x + 22, left.y + 374, left.width - 44, 32), 15, NativeAccentGold);

            Button preferred = null;
            for (int i = 0; i < modes.Length; i++)
            {
                int idx = i;
                bool active = i == currentMode;
                Button btn = PawnshopPolicyButton(modes[i], active,
                    new Rect(left.x + 24, left.y + 94 + i * 54, left.width - 48, 40), () => selectMode(idx), 18);
                if (active)
                    preferred = btn;
            }

            _nativeView.Text("Policy params heading", "分红与营业策略",
                new Rect(right.x + 24, right.y + 20, right.width - 48, 30), 21, NativeAccentGold);
            _nativeView.Text("Policy params sub", "当期长短、利息和赎当比例会影响分红",
                new Rect(right.x + 24, right.y + 52, right.width - 48, 24), 15, NativeLight);

            RenderPawnshopPolicyRow("当期", period, PawnshopPeriods, setPeriod, right.x + 24, right.y + 106, right.width - 48);
            RenderPawnshopPolicyRow("利息", accrual, levels, setAccrual, right.x + 24, right.y + 184, right.width - 48);
            RenderPawnshopPolicyRow("赎当", unhock, levels, setUnhock, right.x + 24, right.y + 262, right.width - 48);

            NativeArtLabelButton("返回当铺", new Rect(right.x + 122, right.yMax - 54, 140, 34),
                NativeClick(back), NativeRawBtnPrefix, NativeInk, 17);

            NativeComplete(preferred);
        }

        private Button PawnshopPolicyButton(string label, bool active, Rect bounds, Action select, int fontSize)
        {
            Button button = NativeArtLabelButton(active ? $"★ {label}" : label, bounds, NativeClick(select),
                NativeRawBtnPrefix, NativeInk, fontSize);
            if (active)
                button.image.color = new Color32(255, 210, 104, 255);
            return button;
        }

        private void RenderPawnshopPolicyRow(string label, int current, string[] levels,
            Action<int> select, float x, float y, float width)
        {
            _nativeView.Text("Policy " + label, $"{label}：{levels[Math.Clamp(current, 0, 2)]}",
                new Rect(x, y, width, 24), 18, NativeAccentCyan);
            float btnW = (width - 20f) / 3f;
            for (int i = 0; i < 3; i++)
            {
                int val = i;
                bool active = i == current;
                PawnshopPolicyButton(levels[i], active,
                    new Rect(x + i * (btnW + 10f), y + 28, btnW, 32), () => select(val), 16);
            }
        }

        internal void NativeRenderPawnshopAntiques(int[] antiqueIds, int? selectedId, Action<int> selectAntique, Action back)
        {
            _nativeServicePage = NativeMenuPage.Pawnshop;
            float? offset = NativeListOffset("Antique scroll");
            NativeBegin(NativeMenuPage.Pawnshop, "古董陈列室", back, navigation: false);

            int chosen = selectedId.HasValue && antiqueIds.Contains(selectedId.Value)
                ? selectedId.Value
                : antiqueIds.FirstOrDefault();

            Rect detailFrame = new(44, 62, 250, 444);
            if (chosen > 0)
            {
                NativeItemDetailCard(chosen, detailFrame, "持有古董将陈列于新安当古董陈列室。");
            }
            else
            {
                NativePanel(detailFrame);
                _nativeView.Text("Antique empty", "尚未持有古董。\n\n持有的古董会陈列于新安当的古董陈列室。",
                    new Rect(detailFrame.x + 20, detailFrame.y + 42, detailFrame.width - 40, 220), 17, NativeLight);
            }

            Rect listFrame = new(316, 62, 434, 444);
            if (_nativeView.Picture(NativeListFramePath, listFrame) == null)
                NativePanel(listFrame);

            _nativeView.Text("Antique header", $"古董藏品（{antiqueIds.Length} 件）",
                new Rect(listFrame.x + 24, listFrame.y + 18, listFrame.width - 48, 28), 19, NativeInk);

            const float rowStep = 34f;
            Rect scrollRect = new(listFrame.x + 20, listFrame.y + 58, listFrame.width - 40, listFrame.height - 84);
            float contentH = Mathf.Max(scrollRect.height, antiqueIds.Length * rowStep + 8f);
            ScrollRect scroll = _nativeView.Scroll("Antique scroll", scrollRect, contentH);

            Button preferred = null;
            for (int i = 0; i < antiqueIds.Length; i++)
            {
                int id = antiqueIds[i];
                _inventory.TryGetItemInfo(id, out GameItemInfo item);
                bool isSelected = id == chosen;
                Rect row = new(2, 2 + i * rowStep, scrollRect.width - 34, 30);
                Button btn = NativeButton(item.Name, row, () => selectAntique(id),
                    isSelected ? NativeSelRowPath : NativeBuyGridPath, parent: scroll.content);
                SuppressButtonDefaultText(btn);
                NativeItemIcon(id, new Rect(6, 3, 24, 24), btn.transform);
                _nativeView.Text("Name", item.Name, new Rect(36, 3, row.width - 130, 24), 16, isSelected ? NativeLight : NativeInk, btn.transform);
                var qty = _nativeView.Text("Qty", $"持有 {_inventory.GetQuantity(id)}",
                    new Rect(row.width - 90, 3, 82, 24), 15, isSelected ? NativeLight : NativeInkMuted, btn.transform);
                qty.alignment = TextAlignmentOptions.Right;
                if (isSelected)
                    preferred = btn;
            }

            Button backBtn = NativeArtLabelButton("返回当铺", new Rect(332, 520, 136, 34),
                NativeClick(back), NativeRawBtnPrefix, NativeInk, 17);
            CompleteNativeList(scroll, preferred ?? backBtn, offset);
        }
#endif

        private Button RenderScrollFlagColumn(Vector2 origin, IReadOnlyList<(string Label, Action Action, bool Enabled)> items,
            bool bindDefaultSound)
        {
            const float btnW = 144f;
            const float headHeight = 44f;
            const float tailHeight = 18f;
            float available = 536f - origin.y - headHeight - tailHeight;
            float stepH = Mathf.Min(46f, Mathf.Floor(available / Mathf.Max(1, items.Count)));
            float btnH = Mathf.Min(40f, stepH - 2f);

            _nativeView.Picture(@"ui\assistant\Deal\FlagT.tga", new Rect(origin.x + 18, origin.y, 108, headHeight));
            Button preferred = null;
            for (int i = 0; i < items.Count; i++)
            {
                float y = origin.y + headHeight + i * stepH;
                _nativeView.Picture(@"ui\assistant\Deal\FlagM.tga", new Rect(origin.x + 5, y, 134, stepH));
                (string label, Action action, bool enabled) = items[i];
                Button btn = NativeArtLabelButton(label, new Rect(origin.x, y, btnW, btnH),
                    bindDefaultSound ? NativeClick(action) : action,
                    enabled ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                    enabled ? NativeInk : NativeInkMuted, 21, TextAlignmentOptions.Center, enabled);
                if (enabled)
                    preferred ??= btn;
            }

            float tailY = origin.y + headHeight + items.Count * stepH;
            _nativeView.Picture(@"ui\assistant\Deal\FlagB.tga", new Rect(origin.x + 18, tailY, 108, tailHeight));
            return preferred;
        }

        private Button NativeArtLabelButton(string label, Rect bounds, Action action, string artPrefix,
            Color textColor, int fontSize = 16, TextAlignmentOptions alignment = TextAlignmentOptions.Midline,
            bool enabled = true, Transform parent = null)
        {
            Button button = NativeButton(label, bounds, action, artPrefix, enabled, parent);
            SuppressButtonDefaultText(button);
            TextMeshProUGUI text = _nativeView.Text("Label", label,
                new Rect(8, 2, Mathf.Max(8f, bounds.width - 16f), Mathf.Max(8f, bounds.height - 4f)),
                fontSize, textColor, button.transform);
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.enableAutoSizing = true;
            text.fontSizeMin = Mathf.Min(fontSize, 13f);
            text.fontSizeMax = fontSize;
            return button;
        }

        private static void SuppressButtonDefaultText(Button button)
        {
            if (button == null)
                return;
            foreach (TextMeshProUGUI existing in button.GetComponentsInChildren<TextMeshProUGUI>(includeInactive: true))
                existing.gameObject.SetActive(false);
        }

        private void NativeServiceExitButton(Action back)
        {
            NativeButton("离开", NativeExitBtnRect, NativeClick(back), NativeExitBtnPrefix);
        }

        private static string TradeCategoryArt(GameItemInfo item, bool purchase)
        {
            // The sale screen groups all equipment together. Buying shows the individual slot.
            if (ResolveEquipmentSlot(item.Type) is { } slot)
            {
                if (purchase)
                    return GetNativeEquipWordArt(slot);
#if PAL3
                return @"ui\GameMainUI\Communal\Equip_word.tga";
#elif PAL3A
                // PAL3A uses the “身体” badge even for weapons on the sale screen.
                return @"ui\GameMainUI\Communal\wz_st.tga";
#endif
            }
#if PAL3A
            if (item.Type == ItemType.Plot)
                return @"ui\GameMainUI\Communal\wz_jq.tga";
#endif
            for (int i = 0; i < NativeInventoryTabs.Length; i++)
            {
                if (MatchesNativeInventoryCategory(item, i))
                    return NativeInventoryTabs[i].WordArtPath;
            }
            return null;
        }

        private void DrawTradeItemCategory(Rect frame, GameItemInfo item, bool purchase)
        {
            string path = TradeCategoryArt(item, purchase);
            if (path == null)
                return;

            // The inset belongs to Info.tga. Scale the native coordinates with the card.
#if PAL3
            Rect inset = new(161, 7, 16, 32);
            Vector2 size = NativeTradeWindowCrop.size;
#elif PAL3A
            Rect inset = new(222, 28, 18, 39);
            Vector2 size = new(248, 418);
#endif
            float sx = frame.width / size.x;
            float sy = frame.height / size.y;
            var badge = DrawNativePicture(_nativeView, path, new Rect(frame.x + inset.x * sx, frame.y + inset.y * sy,
                inset.width * sx, inset.height * sy), preserveAspect: true);
            if (badge != null)
                badge.name = "Trade category";
        }

        private void NativeItemDetailCard(int itemId, Rect frame, string footerNote = null, int? unitPrice = null,
            bool? purchaseMode = null, int? cartQuantity = null)
        {
            bool hasParchment = _nativeView.Picture(NativeInfoFramePath, frame) != null;
            if (!hasParchment)
                NativePanel(frame);

            Rect categoryFrame = frame;
#if PAL3
            float showcaseTop = frame.y + frame.height * 0.048f;
            float showcaseBottom = frame.y + frame.height * 0.515f;
            if (purchaseMode.HasValue && hasParchment)
            {
                // Enlarge the recessed window and its badge together, leaving the scroll rails and paper intact.
                categoryFrame = new Rect(frame.x + 16f, frame.y + 5f, frame.width - 32f, 222f);
                _nativeView.Picture(NativeInfoFramePath, categoryFrame, crop: NativeTradeWindowCrop);
                showcaseTop = categoryFrame.y + 10f;
                showcaseBottom = categoryFrame.yMax - 11f;
            }
            float paperTop = frame.y + frame.height * 0.605f;
            float paperBottom = frame.y + frame.height * 0.865f;
#elif PAL3A
            float showcaseTop = frame.y + frame.height * 0.055f;
            float showcaseBottom = frame.y + frame.height * 0.565f;
            float paperTop = frame.y + frame.height * 0.625f;
            float paperBottom = frame.y + frame.height * 0.850f;
#endif
            float showcaseHeight = Mathf.Max(120f, showcaseBottom - showcaseTop);

            // The upper showcase window of Info.tga is pitch-black/deep-navy on both games;
            // the lower paper region is light jade (PAL3) or light ice-blue (PAL3A).
            Color showcaseTitle = NativeAccentGold;
            Color showcaseMeta = NativeAccentCyan;
            Color paperPrimary = hasParchment ? NativeInk : NativeLight;
            Color paperStat = hasParchment ? NativeInkGood : NativeAccentCyan;

            if (itemId <= 0 || !_inventory.TryGetItemInfo(itemId, out GameItemInfo item))
            {
                string message = purchaseMode.HasValue && !string.IsNullOrWhiteSpace(footerNote)
                    ? footerNote : "请选择物品查看详情";
                var empty = _nativeView.Text("Empty item", message,
                    new Rect(frame.x + 22, showcaseTop + (showcaseHeight - 48f) * 0.5f, frame.width - 44, 48),
                    16, NativeLight);
                empty.alignment = TextAlignmentOptions.Center;
                return;
            }

            // Fill the dark top showcase with the 3D/2D item preview, keeping title + meta in warm light text below it.
            const float titleHeight = 24f;
            const float metaHeight = 36f;
            float nameY = showcaseBottom - titleHeight - metaHeight - 4f;
            Rect previewBox = new(frame.x + 28f, showcaseTop, frame.width - 56f, nameY - showcaseTop);
            if (!purchaseMode.HasValue)
            {
                // The antique gallery uses a square preview on a taller scroll.
                float size = Mathf.Clamp(Mathf.Min(frame.width - 52f, previewBox.height - 10f), 96f, 140f);
                previewBox = new Rect(frame.center.x - size * 0.5f, showcaseTop + 4f, size, size);
                nameY = Mathf.Min(previewBox.yMax + 4f, nameY);
            }
            NativeItemIcon(itemId, previewBox);
            if (purchaseMode.HasValue && hasParchment)
                DrawTradeItemCategory(categoryFrame, item, purchaseMode.Value);

            var nameText = _nativeView.Text("Item name", item.Name,
                new Rect(frame.x + 22, nameY, frame.width - 44, titleHeight), 18, showcaseTitle);
            nameText.alignment = TextAlignmentOptions.Center;
            nameText.overflowMode = TextOverflowModes.Ellipsis;

            string metaLine = $"持有：{_inventory.GetQuantity(itemId)}";
            if (cartQuantity is > 0)
                metaLine += $" · 待购：{cartQuantity.Value}";
            if (unitPrice.HasValue)
                metaLine = $"{(purchaseMode == false ? "售价" : "单价")}：{unitPrice.Value} 文\n{metaLine}";
            var metaText = _nativeView.Text("Item meta", metaLine,
                new Rect(frame.x + 20, nameY + titleHeight + 2f, frame.width - 40, metaHeight), 13, showcaseMeta);
            metaText.alignment = TextAlignmentOptions.Center;
            metaText.textWrappingMode = TextWrappingModes.NoWrap;
            metaText.enableAutoSizing = true;
            metaText.fontSizeMin = 11f;
            metaText.fontSizeMax = 13f;

            float descTop = paperTop;
            var (stats, desc) = NativeServiceItemDetails(item);
            if (!string.IsNullOrEmpty(stats))
            {
                float statsWidth = frame.width - 36f;
                float statsHeight = Mathf.Clamp(EstimateWrappedHeight(stats, statsWidth, 14) + 2f, 20f, 40f);
                _nativeView.Text("Item stats", stats,
                    new Rect(frame.x + 18, descTop, statsWidth, statsHeight), 14, paperStat);
                descTop += statsHeight + 4f;
            }

            if (!string.IsNullOrWhiteSpace(footerNote))
                desc = string.IsNullOrWhiteSpace(desc) ? footerNote : $"{desc}\n\n{footerNote}";

            float descHeight = Mathf.Max(56f, paperBottom - descTop);
            Rect scrollBounds = new(frame.x + 16, descTop, frame.width - 32, descHeight);
            ScrollRect descScroll = _nativeView.Scroll("Item desc scroll", scrollBounds, descHeight, focusScrollbar: true);
            TextMeshProUGUI description = _nativeView.Text("Item desc", desc,
                new Rect(2, 4, descScroll.content.sizeDelta.x - 4f, descHeight - 8f), 14, paperPrimary, descScroll.content);
            ResizeNativeDescription(description, descScroll);
        }

        private Button NativeRoleEquipStrip(int selectedItemId, Rect frame, NativeTradeBrowseModel model,
            (int Actor, EquipmentSlot Slot)? trialFocus)
        {
            Button focused = null;
#if PAL3
            ShopEquipmentFitting fitting = model.Fitting;
            bool showTrial = fitting != null && fitting.Contains(selectedItemId);
#endif
            bool hasFrame = _nativeView.Picture(@"ui\assistant\Communal\Frame.tga", frame) != null;
            if (!hasFrame)
                NativePanel(frame);

            // Original assistant Communal\Frame.tga is light jade (PAL3) / light ice-blue (PAL3A).
            Color primaryText = hasFrame ? NativeInk : NativeLight;
            Color equipableText = hasFrame ? NativeInkGood : NativeAccentCyan;
            Color disabledText = hasFrame ? NativeInkMuted : NativeDisabledLight;

            PlayerActorId[] team = _teamManager.GetActorsInMenuOrder().ToArray();
            GameItemInfo item = default;
            bool hasItem = selectedItemId > 0 && _inventory.TryGetItemInfo(selectedItemId, out item);
            EquipmentSlot? slot = hasItem ? ResolveEquipmentSlot(item.Type) : null;

            // Center the short vitals block beside the portrait. Reserve room for two rows of
            // equipment changes and, when fitting, the trial buttons at the bottom of the row.
            float infoTop = slot.HasValue ? 16f : 20f;
#if PAL3
            if (showTrial)
                infoTop = 10f;
#endif
            const float portraitLeftOffset = 20f;
            const float portraitWidth = 74f;
            const float infoLeftOffset = 100f;
            const float rightPadding = 12f;
            const float equipSlotIconWidth = 18f;
            const float equipTagGap = 4f;

            float portraitX = frame.x + portraitLeftOffset;
            float infoX = frame.x + infoLeftOffset;
            float infoRight = frame.xMax - rightPadding;
            float infoWidth = Mathf.Max(0f, infoRight - infoX);
            float equipTagX = infoX + equipSlotIconWidth + equipTagGap;
            float equipTagWidth = Mathf.Max(0f, infoRight - equipTagX);

            float rowHeight = team.Length > 0 ? Mathf.Min(112f, (frame.height - 28f) / team.Length) : 112f;
            for (int i = 0; i < team.Length; i++)
            {
                PlayerActorId actor = team[i];
                int actorId = (int)actor;
                float y = frame.y + 14f + i * rowHeight;
                float infoY = y + infoTop;

                int portrait = NativePortraitIndex(actor);
#if PAL3
                string headPath = $@"ui\GameMainUI\Communal\AttFrameHead{portrait}.tga";
#elif PAL3A
                string headPath = $@"ui\assistant\Communal\RoleHead{portrait}.tga";
#endif
                _nativeView.Picture(headPath, new Rect(portraitX, y + 2, portraitWidth, Math.Min(96, rowHeight - 6)));

                TextMeshProUGUI nameText = _nativeView.Text("Role name " + i, _progress.GetName(actorId),
                    new Rect(infoX, infoY, infoWidth, 22), 16, primaryText);
                nameText.textWrappingMode = TextWrappingModes.NoWrap;
                nameText.overflowMode = TextOverflowModes.Ellipsis;

                if (slot.HasValue && hasItem)
                {
                    bool canEquip = _progress.CanEquip(actorId, slot.Value, selectedItemId);
                    if (canEquip)
                    {
#if PAL3
                        if (showTrial)
                        {
                            EquipmentSlot comparison = slot.Value;
                            if (slot.Value == EquipmentSlot.Accessory1)
                            {
                                TrialButton(EquipmentSlot.Accessory1, "一", new Rect(portraitX, y + 78, portraitWidth, 30));
                                TrialButton(EquipmentSlot.Accessory2, "二", new Rect(infoX, y + 78, infoWidth, 30));
                                int first = fitting.FittedItem(actorId, EquipmentSlot.Accessory1);
                                int second = fitting.FittedItem(actorId, EquipmentSlot.Accessory2);
                                if (second == selectedItemId || first != 0 && first != selectedItemId && second == 0)
                                    comparison = EquipmentSlot.Accessory2;
                            }
                            else
                            {
                                TrialButton(slot.Value, "", new Rect(portraitX, y + 78, infoRight - portraitX, 30));
                            }
                            RenderComparison(comparison, infoY + 20);
                            continue;

                            void TrialButton(EquipmentSlot target, string suffix, Rect bounds)
                            {
                                int current = fitting.FittedItem(actorId, target);
                                bool undo = current == selectedItemId;
                                bool enabled = undo || fitting.HasSpare(selectedItemId);
                                string label = (undo ? "撤回" : current == 0 ? "试穿" : "换穿") + suffix;
                                Button button = NativeArtLabelButton(label, bounds, NativeClick(() =>
                                {
                                    if (fitting.TryToggle(_progress, actorId, target, selectedItemId))
                                        NativeRenderTradeBrowser(model, (actorId, target));
                                }), enabled ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                                    enabled ? NativeInk : NativeInkMuted, 15, TextAlignmentOptions.Center, enabled);
                                button.name = $"Trial {actorId} {target}";
                                if (trialFocus == (actorId, target))
                                    focused = button;
                            }
                        }
#endif
                        string slotIcon = ResolveEquipSlotArt(item.Type);
                        if (!string.IsNullOrEmpty(slotIcon))
                            _nativeView.Picture(slotIcon, new Rect(infoX, infoY + 22, equipSlotIconWidth, 22));
                        TextMeshProUGUI equipTag = _nativeView.Text("Equip tag " + i, "可装备",
                            new Rect(equipTagX, infoY + 24, equipTagWidth, 20), 13, equipableText);
                        equipTag.textWrappingMode = TextWrappingModes.NoWrap;
                        equipTag.overflowMode = TextOverflowModes.Ellipsis;
                        RenderComparison(slot.Value, infoY + 46);

                        void RenderComparison(EquipmentSlot target, float top)
                        {
                            int[] deltas = null;
#if PAL3
                            deltas = fitting?.PreviewDeltas(actorId, target, selectedItemId);
#endif
                            deltas ??= ComputeNativeEquipmentDeltas(actorId, target, selectedItemId);
                            RenderEquipDeltaArrows(actorId, deltas, new Rect(infoX, top, infoWidth, 48), primaryText);
                        }
                    }
                    else
                    {
                        TextMeshProUGUI equipNone = _nativeView.Text("Equip none " + i, "不可装备",
                            new Rect(infoX, infoY + 26, infoWidth, 20), 13, disabledText);
                        equipNone.textWrappingMode = TextWrappingModes.NoWrap;
                        equipNone.overflowMode = TextOverflowModes.Ellipsis;
                    }
                }
                else
                {
                    int[] current = _progress.GetCurrentAttributes(actorId);
                    int[] maximum = _progress.GetMaximumAttributes(actorId);
                    if (current != null && maximum != null && current.Length > 2 && maximum.Length > 2)
                    {
                        TextMeshProUGUI vitals = _nativeView.Text("Role vitals " + i,
                            $"精 {current[0]}/{maximum[0]}\n神 {current[2]}/{maximum[2]}",
                            new Rect(infoX, infoY + 26, infoWidth, 46), 13, primaryText);
                        vitals.textWrappingMode = TextWrappingModes.NoWrap;
                        vitals.enableAutoSizing = true;
                        vitals.fontSizeMin = 10f;
                        vitals.fontSizeMax = 13f;
                    }
                }
            }

            return focused;
        }

        private void RenderEquipDeltaArrows(int actorId, int[] deltas, Rect bounds, Color textColor)
        {
            var checks = new (ActorAttributeType Attr, string Key)[]
            {
                (ActorAttributeType.Attack, "W"),
                (ActorAttributeType.Defense, "F"),
                (ActorAttributeType.Speed, "S"),
                (ActorAttributeType.Luck, "Y"),
            };

            int index = 0;
            foreach ((ActorAttributeType attr, string key) in checks)
            {
                int delta = deltas[(int)attr];
                if (delta == 0)
                    continue;
                float cellWidth = bounds.width / 2;
                float x = bounds.x + index % 2 * cellWidth;
                float y = bounds.y + index / 2 * 24;
                string arrowPath = $@"ui\assistant\Equip\{key}_{(delta > 0 ? "up" : "down")}.tga";
                _nativeView.Picture(arrowPath, new Rect(x, y, 20, 21));
                TextMeshProUGUI value = _nativeView.Text($"Equip delta {actorId} {key}",
                    delta > 0 ? $"+{delta}" : delta.ToString(),
                    new Rect(x + 20, y, cellWidth - 20, 23), 13, textColor);
                value.textWrappingMode = TextWrappingModes.NoWrap;
                value.enableAutoSizing = true;
                value.fontSizeMin = 9f;
                value.fontSizeMax = 13f;
                value.alignment = TextAlignmentOptions.MidlineLeft;
                index++;
            }
            if (index == 0)
                _nativeView.Text($"Equip unchanged {actorId}", "武防速运不变",
                    new Rect(bounds.x, bounds.y, bounds.width, 23), 13, textColor);
        }

        private static EquipmentSlot? ResolveEquipmentSlot(ItemType type) => type switch
        {
            ItemType.Weapon => EquipmentSlot.Weapon,
            ItemType.Hat => EquipmentSlot.Hat,
            ItemType.Cloth => EquipmentSlot.Clothing,
            ItemType.Shoes => EquipmentSlot.Shoes,
            ItemType.Wearable => EquipmentSlot.Accessory1,
            _ => null,
        };

        private static string ResolveEquipSlotArt(ItemType type) => type switch
        {
            ItemType.Weapon => @"ui\assistant\Equip\Weapon_small.tga",
            ItemType.Hat => @"ui\assistant\Equip\Hat_small.tga",
            ItemType.Cloth => @"ui\assistant\Equip\Cloth_small.tga",
            ItemType.Shoes => @"ui\assistant\Equip\Shoes_small.tga",
            ItemType.Wearable => @"ui\assistant\Equip\Adorn_small.tga",
            _ => null,
        };

        internal static (string Stats, string Description) NativeServiceItemDetails(GameItemInfo item)
        {
            // Equipment already lists its bonuses in the description. Only the
            // ancient value belongs on a separate line in the shop and forge.
            string ancient = item.AncientValue > 0 ? $"古值{item.AncientValue}" : string.Empty;
            if (ResolveEquipmentSlot(item.Type).HasValue)
            {
                return (ancient, NativeEquipmentDescription(item));
            }

            var parts = new List<string>();
            if (item.AttributeImpacts != null)
            {
                void Append(ActorAttributeType attr, string label)
                {
                    if (item.AttributeImpacts.TryGetValue(attr, out AttributeImpact impact) &&
                        NativeAttributeImpact(label, impact) is { } effect)
                        parts.Add(effect);
                }

                Append(ActorAttributeType.Attack, "武");
                Append(ActorAttributeType.Defense, "防");
                Append(ActorAttributeType.Speed, "速");
                Append(ActorAttributeType.Luck, "运");
                Append(ActorAttributeType.Hp, "精");
                Append(ActorAttributeType.Sp, "气");
                Append(ActorAttributeType.Mp, "神");
            }

            if (ancient.Length > 0)
                parts.Add(ancient);

            return (string.Join(" ", parts), CleanServiceText(item.Description));
        }

        private static string CleanServiceText(string text) =>
            string.IsNullOrEmpty(text) ? string.Empty : text.Trim().Replace("$", "\n").Replace("\\n", "\n");

        private static float EstimateWrappedHeight(string text, float width, int fontSize)
        {
            if (string.IsNullOrEmpty(text))
                return fontSize * 1.4f;
            float charsPerLine = Mathf.Max(6f, width / (fontSize * 0.95f));
            int lines = 0;
            foreach (string paragraph in text.Replace("\r", string.Empty).Split('\n'))
                lines += Math.Max(1, Mathf.CeilToInt(paragraph.Length / charsPerLine));
            return lines * (fontSize * 1.38f);
        }
    }
}
