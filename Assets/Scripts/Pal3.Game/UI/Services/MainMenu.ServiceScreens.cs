// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using GameSystems.Trading;
    using UI.Services;

    public sealed partial class MainMenu
    {
        private void ShowService(ServiceMenu data)
        {
            _serviceSection = data.Page;
            int money = _inventory.GetTotalMoney();
            if (_party is ServiceScreen current)
            {
                current.Present(data, money);
                return;
            }

            var backdrop = _party?.TakeBackdrop();
            BeginPage();
            var menu = ItemMenu();
            menu.Backdrop = backdrop;
            _party = ServiceScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, data, money);
        }

        internal void OpenHotel(ServiceScript hotel, int price, Action stay)
        {
            TryOpenServiceMenu(() =>
            {
                Action talk = hotel.TalkScript != 0 ? () => TalkToServiceNpc(hotel.TalkScript) : null;
                ShowHotel(hotel.Name, price, hotel.Get("BeginTalk"), hotel.Get("M_Rest"), stay, talk, () => CloseServiceMenu());
            }, waitForScript: true, page: MenuSection.Hotel);
        }

        internal void ShowHotel(string name, int price, string greeting, string prompt, Action stay, Action talk, Action leave)
        {
            string welcome = ItemDetails.CleanServiceText(string.IsNullOrWhiteSpace(greeting) ? prompt : greeting);
            int speaker = welcome.IndexOf('：');
            if (speaker >= 0 && speaker < 10)
                welcome = welcome[(speaker + 1)..].TrimStart();
            var data = new ServiceMenu
            {
                Page = MenuSection.Hotel,
                Title = string.IsNullOrWhiteSpace(name) ? T("客栈", "客棧") : name,
                RestPrompt = ItemDetails.CleanServiceText(prompt),
                Message = welcome,
                Price = price,
                Back = leave,
                Members = _teamManager.GetActorsInMenuOrder().Select(PartyCard).ToArray()
            };
            data.Add("休息", "Clock", stay, $"{price:N0} 文");
            data.Add(T("交谈", "交談"), "Tasks", talk);
            data.Add(T("离开", "離開"), "System", leave);
            ShowService(data);
        }

        internal void ShowSmeltingHome(Action smelt, Action talk, Action leave)
        {
            var data = new ServiceMenu
            {
                Page = MenuSection.Crafting,
                Title = T("冶炼", "冶煉"),
                Back = leave,
                Message = T("以尸块与矿石冶炼装备。", "以屍塊與礦石冶煉裝備。")
            };
            data.Add(data.Title, "Craft", smelt);
            data.Add(T("交谈", "交談"), "Tasks", talk);
            data.Add(T("离开", "離開"), "System", leave);
            ShowService(data);
        }

        internal void ShowCraftingView(CraftingViewModel model)
        {
            var data = new ServiceMenu
            {
                Page = MenuSection.Crafting,
                Title = Expansion ? T("合成与制作", "合成與製作") : model.IsSmeltingEntry ? T("冶炼", "冶煉") : T("药品合成", "藥品合成"),
                Recipes = model,
                Selection = model.SelectedIndex,
                Back = model.Back
            };
            if (model.Entries.Count > 0)
            {
                var product = model.Entries[Math.Clamp(model.SelectedIndex, 0, model.Entries.Count - 1)];
                if (_inventory.TryGetItemInfo(product.ProductId, out var info))
                {
                    var (stats, text) = ItemDetails.ForService(info, UseTraditionalChinese);
                    data.Summary = (stats + "　" + text).Trim().Replace("\n", "　");
                }
#if PAL3A
                if (!string.IsNullOrEmpty(product.Portrait))
                    data.Portrait = MenuAssets.Get(product.Portrait);
#endif
            }
            ShowService(data);
        }

#if PAL3
        internal void ShowLearnCompose(int productId, string productName, IReadOnlyList<LearnComposeMember> members, Action noneConfirm)
        {
            var data = new ServiceMenu
            {
                Page = MenuSection.Crafting,
                Title = T("研习药方", "研習藥方"),
                Product = productId,
                ProductName = productName,
                Message = noneConfirm == null
                    ? T("选择一位队员学习药方。每人最多可学六种。", "選擇一位隊員學習藥方。每人最多可學六種。")
                    : T("没有队员可以学习这张药方。", "沒有隊員可以學習這張藥方。")
            };
            if (_inventory.TryGetItemInfo(productId, out var medicine))
                data.Message += "\n" + ItemDetails.CleanServiceText(medicine.Description);
            foreach (var member in members)
                data.Choices.Add(new ServiceChoice
                {
                    Label = member.Name,
                    Icon = "Skills",
                    Run = member.Select,
                    Known = member.AlreadyKnows,
                    Value = member.AlreadyKnows ? T("已习得", "已習得") : $"{member.LearnedCount} / 6"
                });
            data.Add("知道了", "System", noneConfirm);
            data.Selection = data.Choices.FindIndex(row => row.Run != null && !row.Known);
            if (data.Selection < 0)
                data.Selection = data.Choices.FindIndex(row => row.Run != null);
            ShowService(data);
        }

        internal void ShowPawnshopHome(PawnshopHomeModel model)
        {
            var data = new ServiceMenu
            {
                Page = MenuSection.Pawnshop,
                Title = T("新安当", "新安當"),
                Pawnshop = model,
                Selection = model.Selection,
                Investment = model.Investment,
                Back = model.Leave
            };
            data.Add(T("追加投资", "追加投資"), "Coins", model.Invest);
            data.Add(T("收购死当物", "收購死當物"), "Inventory", model.BuyStock);
            data.Add("出售物品", "Equipment", model.SellItems);
            data.Add(T("古董陈列", "古董陳列"), "Catalogue", model.Exhibit);
            data.Add(T("经营方针", "經營方針"), "System", model.Settings);
            data.Add(T("交谈", "交談"), "Tasks", model.Talk);
            data.Add("休息", "Clock", model.Rest);
            data.Add(T("离开", "離開"), "Status", model.Leave);
            ShowService(data);
        }

        internal void ShowPawnshopUpgrade(int level, int investment, string services, Action back)
        {
            var data = new ServiceMenu
            {
                Page = MenuSection.Pawnshop,
                Title = T("新安当 · 晋级", "新安當 · 晉級"),
                Investment = investment,
                Back = back,
                Message = $"{T("当铺升至", "當鋪升至")} {PawnshopGrades[level]} {T("级", "級")}",
                Summary = string.IsNullOrEmpty(services) ? T("经营规模提升", "經營規模提升") : T("新开通　", "新開通　") + services
            };
            data.Add(T("返回当铺", "返回當鋪"), "Status", back);
            ShowService(data);
        }

        internal void ShowPawnshopInvest(int level, int currentInvestment, int money, int amount, int maximum,
            Action<int> confirmInvest, Action back)
        {
            var data = new ServiceMenu
            {
                Page = MenuSection.Pawnshop,
                Title = T("追加投资", "追加投資"),
                Investment = currentInvestment,
                Back = back,
                Maximum = maximum,
                Invest = confirmInvest,
                Price = Math.Min(maximum, amount)
            };
            ShowService(data);
        }

        internal void ShowPawnshopSettings(string[] modes, int currentMode, int period, int accrual, int unhock,
            Action<int> selectMode, Action<int> setPeriod, Action<int> setAccrual, Action<int> setUnhock, Action back)
        {
            var data = new ServiceMenu
            {
                Page = MenuSection.Pawnshop,
                Title = T("经营方针", "經營方針"),
                Back = back,
                Message = T("当期长短、利息和赎当比例会影响分红。调整后立即生效。", "當期長短、利息和贖當比例會影響分紅。調整後立即生效。")
            };
            string[] levels = { "高", "中", "低" };
            void Policy(string label, string[] values, int index, Action<int> set) =>
                data.Add(label, "System", null, values[index], step => set((index + step + values.Length) % values.Length));
            Policy(T("方针", "方針"), modes, currentMode, selectMode);
            Policy(T("当期", "當期"), PawnshopPeriods, period, setPeriod);
            Policy("利息", levels, accrual, setAccrual);
            Policy(T("赎当", "贖當"), levels, unhock, setUnhock);
            ShowService(data);
        }

        internal void ShowPawnshopAntiques(int[] ids, Action back)
        {
            var data = new ServiceMenu { Page = MenuSection.Pawnshop, Title = T("古董陈列", "古董陳列"), Back = back, Message = "尚未持有古董。" };
            foreach (int id in ids)
            {
                if (!_inventory.TryGetItemInfo(id, out var item))
                    continue;
                data.Choices.Add(new ServiceChoice { Label = item.Name, Item = id, Detail = ItemDetails.CleanServiceText(item.Description) });
            }
            ShowService(data);
        }
#endif

#if PAL3
        private const string PawnshopGrades = "EDCBA";

        internal string[] PawnshopPeriods => new[] { T("长", "長"), "普通", "短" };

#endif
    }
}
