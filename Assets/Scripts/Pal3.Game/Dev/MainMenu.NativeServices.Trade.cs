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
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.UI;

    public sealed partial class MainMenu
    {
        internal sealed class NativeTradeOffer
        {
            internal int ItemId;
            internal string Name;
            internal ItemType Type;
            internal int UnitPrice;
            internal int Owned;
            internal int MaxQuantity;
            internal int CartQuantity;
            internal bool UsesCart;
        }

        internal sealed class NativeTradeBrowseModel
        {
            internal NativeMenuPage Page = NativeMenuPage.Trade;
            internal string ShopName;
            internal bool Purchase;
            internal int Money;
            internal int CategoryIndex;
            internal string[] Categories;
            internal IReadOnlyList<NativeTradeOffer> Offers;
            internal int SelectedItemId;
            internal int Quantity;
            internal bool AllowsBargaining;
            internal int CartItemCount;
            internal long CartSubtotal;
            internal string Feedback;
            internal Action<int> SelectCategory;
            internal Action<int> SelectItem;
            internal Action<int> SetQuantity;
            internal Action<int, int> CommitSingle;
            internal Action ConfirmSale;
            internal Action<int, int> UpdateCart;
            internal Action<int> RemoveFromCart;
            internal Action OpenCheckout;
            internal Action Back;
        }

#if PAL3
        internal sealed class NativeTradeCartLine
        {
            internal int ItemId;
            internal string Name;
            internal int UnitPrice;
            internal int Quantity;
            internal int Capacity;
        }

        internal sealed class NativeTradeBargainModel
        {
            internal string ShopName;
            internal IReadOnlyList<NativeTradeCartLine> Lines;
            internal long Subtotal;
            internal int Money;
            internal bool CanSettle;
            internal bool CanPayFullPrice;
            internal int FirstDiscount;
            internal int LastDiscount;
            internal int MinimumFold;
            internal int Refusals;
            internal int Patience;
            internal string Feedback;
            internal Action BuyFullPrice;
            internal Action<int> MakeOffer;
            internal Action ClearCart;
            internal Action Back;
        }
#endif

        internal void NativeRenderTradeHome(string shopName, string greeting, int money, bool refusedBuying,
            Action buyAction, Action sellAction, Action talkAction, Action leaveAction)
        {
            _nativeServicePage = NativeMenuPage.Trade;
            NativeBegin(NativeMenuPage.Trade, shopName, leaveAction, navigation: false);

            var flagItems = new List<(string Label, Action Action, bool Enabled)>
            {
                ("购买", buyAction, buyAction != null),
                ("出售", sellAction, sellAction != null),
            };
            if (talkAction != null)
                flagItems.Add(("交谈", talkAction, true));
            flagItems.Add(("离开", leaveAction, true));

            Button preferred = RenderScrollFlagColumn(new Vector2(82, 114), flagItems);

            Rect card = new(260, 114, 460, 312);
            NativePanel(card);
            _nativeView.Text("Shop name", string.IsNullOrWhiteSpace(shopName) ? "商铺" : shopName,
                new Rect(card.x + 28, card.y + 22, card.width - 56, 36), 24, NativeAccentGold);

            string talk = string.IsNullOrWhiteSpace(greeting) ? "客官请随便看看！" : CleanServiceText(greeting);
            const float talkH = 132f;
            float talkW = card.width - 84f;
            float talkContentH = Mathf.Max(talkH, EstimateWrappedHeight(talk, talkW, 18) + 10f);
            ScrollRect talkScroll = _nativeView.Scroll("Shop greeting scroll",
                new Rect(card.x + 28, card.y + 70, card.width - 56, talkH), talkContentH);
            _nativeView.Text("Shop greeting", talk,
                new Rect(2, 2, talkW, talkContentH), 18, NativeLight, talkScroll.content);

            if (refusedBuying)
            {
                _nativeView.Text("Shop refusal", "店家仍在气头上，暂不出售商品（可先出售物品缓和气氛）。",
                    new Rect(card.x + 28, card.y + 208, card.width - 56, 46), 16, new Color(1f, 0.56f, 0.48f));
            }

            _nativeView.Text("Shop money", $"当前持有：{money:N0} 文",
                new Rect(card.x + 28, card.y + 260, card.width - 56, 26), 17, NativeAccentCyan);

            NativeServiceExitButton(leaveAction);
            NativeComplete(preferred);
        }

        internal void NativeRenderTradeBrowser(NativeTradeBrowseModel model)
        {
            _nativeServicePage = model.Page;
            NativeBegin(model.Page, model.ShopName, model.Back, navigation: false);

            NativeTradeOffer selected = model.Offers.FirstOrDefault(offer => offer.ItemId == model.SelectedItemId)
                ?? model.Offers.FirstOrDefault();
            int selectedId = selected?.ItemId ?? 0;

            // Left role portrait & equipment comparison frame (0, 0, 206, 600).
            NativeRoleEquipStrip(selectedId, new Rect(0, 0, 206, 600));

            // Center-top Buy / Sale flag + shop header.
            string flagPath = model.Purchase ? @"ui\assistant\Communal\BuyFlag.tga" : @"ui\assistant\Communal\SaleFlag.tga";
            _nativeView.Picture(flagPath, new Rect(224, 10, 208, 112));
            if (!string.IsNullOrWhiteSpace(model.ShopName))
            {
                var shopLabel = _nativeView.Text("Browse shop name", model.ShopName,
                    new Rect(220, 116, 224, 24), 17, NativeAccentGold);
                shopLabel.alignment = TextAlignmentOptions.Center;
                shopLabel.overflowMode = TextOverflowModes.Ellipsis;
            }

            // Center-left item info & preview frame (216, 142, 232, 412).
            NativeItemDetailCard(selectedId, new Rect(216, 142, 232, 412),
                footerNote: model.Feedback,
                unitPrice: selected?.UnitPrice,
                purchaseMode: model.Purchase,
                cartQuantity: selected?.UsesCart == true ? selected.CartQuantity : null);

            // Optional category filter strip above right list (used for Sell / large inventories).
            float listTop = 44f;
            Button activeCategoryBtn = null;
            if (model.Categories != null && model.Categories.Length > 1 && model.SelectCategory != null)
            {
                float tabW = 336f / model.Categories.Length;
                for (int i = 0; i < model.Categories.Length; i++)
                {
                    int idx = i;
                    bool active = i == model.CategoryIndex;
                    Button catBtn = NativeArtLabelButton(model.Categories[i],
                        new Rect(454 + i * tabW, 42, tabW - 2f, 26),
                        () => model.SelectCategory(idx),
                        active ? NativeSelRowPath : NativeRawBtnPrefix,
                        active ? NativeLight : NativeInk, 14);
                    if (active)
                        activeCategoryBtn = catBtn;
                }

                listTop = 72f;
            }

            // Right item list frame.
            float listHeight = 420f - listTop;
            Rect listFrame = new(454, listTop, 336, listHeight);
            if (_nativeView.Picture(NativeListFramePath, listFrame) == null)
                NativePanel(listFrame);

            // Column headers.
#if PAL3
            float headerY = listFrame.y + 11f;
            float scrollTop = listFrame.y + 38f;
            float scrollBottomInset = Mathf.Ceil(listFrame.height * 30f / 394f) + 3f;
#elif PAL3A
            float headerY = listFrame.y + Mathf.Round(listFrame.height * 0.08f);
            float scrollTop = headerY + 24f;
            float scrollBottomInset = Mathf.Ceil(listFrame.height * 32f / 418f) + 3f;
#endif
            _nativeView.Text("Col name", "名称", new Rect(listFrame.x + 24, headerY, 146, 24), 15, NativeInk);
            _nativeView.Text("Col price", model.Purchase ? "价格" : "售价",
                new Rect(listFrame.x + 172, headerY, 58, 24), 15, NativeInk).alignment = TextAlignmentOptions.Right;
            _nativeView.Text("Col owned", model.AllowsBargaining && model.Purchase ? "持有/待购" : "持有",
                new Rect(listFrame.x + 234, headerY, 74, 24), 15, NativeInk).alignment = TextAlignmentOptions.Right;

            Rect scrollBounds = new(listFrame.x + 16, scrollTop, listFrame.width - 32, listFrame.yMax - scrollBottomInset - scrollTop);
            const float rowH = 28f;
            const float rowStep = 30f;
            float contentH = Mathf.Max(scrollBounds.height, model.Offers.Count * rowStep + 6f);
            ScrollRect scroll = _nativeView.Scroll("Trade offers", scrollBounds, contentH);

            Button preferred = null;
            string rowGrid = model.Purchase ? NativeBuyGridPath : NativeSaleGridPath;
            for (int i = 0; i < model.Offers.Count; i++)
            {
                NativeTradeOffer offer = model.Offers[i];
                bool isSelected = offer.ItemId == selectedId;
                Rect rowRect = new(0, 2 + i * rowStep, scrollBounds.width - 30, rowH);
                Button rowBtn = NativeButton(offer.Name, rowRect, () => model.SelectItem(offer.ItemId),
                    isSelected ? NativeSelRowPath : rowGrid, parent: scroll.content);
                SuppressButtonDefaultText(rowBtn);

                NativeItemIcon(offer.ItemId, new Rect(4, 3, 22, 22), rowBtn.transform);
                var itemName = _nativeView.Text("Name", offer.Name,
                    new Rect(30, 3, 122, 22), 15, isSelected ? NativeLight : NativeInk, rowBtn.transform);
                itemName.overflowMode = TextOverflowModes.Ellipsis;

                var itemPrice = _nativeView.Text("Price", offer.UnitPrice.ToString(),
                    new Rect(154, 3, 56, 22), 14, isSelected ? NativeLight : NativeInk, rowBtn.transform);
                itemPrice.alignment = TextAlignmentOptions.Right;

                string rightCol = offer.UsesCart && offer.CartQuantity > 0
                    ? $"{offer.Owned}/{offer.CartQuantity}"
                    : offer.Owned.ToString();
                var itemCount = _nativeView.Text("Count", rightCol,
                    new Rect(212, 3, 58, 22), 14,
                    isSelected ? NativeLight : offer.UsesCart && offer.CartQuantity > 0 ? NativeInkGood : NativeInkMuted, rowBtn.transform);
                itemCount.alignment = TextAlignmentOptions.Right;

                if (isSelected)
                    preferred = rowBtn;
            }

            if (model.Offers.Count == 0)
            {
                _nativeView.Text("Empty offers", model.Purchase ? "暂无商品" : "没有可出售的物品",
                    new Rect(10, 24, scrollBounds.width - 44, 34), 16, NativeInkMuted, scroll.content)
                    .alignment = TextAlignmentOptions.Center;
            }

            // Bottom-right transaction / quantity / cart action box (454, 424, 336, 128).
            Rect actionPanel = new(454, 424, 336, 128);
            NativePanel(actionPanel);
            Button actionFocus = RenderTradeActionPanel(model, selected, actionPanel);

            // Bottom bar with return button.
            if (!model.Purchase && model.ConfirmSale != null)
                NativeArtLabelButton("确定", new Rect(NativeExitBtnRect.xMin - 124, 560, 108, 30), model.ConfirmSale, NativeRawBtnPrefix, NativeInk, 16);
            Button backBtn = NativeArtLabelButton("返回", new Rect(220, 560, 108, 30), model.Back, NativeRawBtnPrefix, NativeInk, 16);
            _nativeView.Text("Bottom cash", $"持有金钱：{model.Money:N0} 文",
                new Rect(342, 563, 240, 26), 17, NativeAccentCyan);
            NativeServiceExitButton(model.Back);
            NativeComplete(preferred ?? actionFocus ?? activeCategoryBtn ?? backBtn);
        }

        private void ShowNativeQuantityPicker(string itemName, int quantity, int maximum, int unitPrice,
            Action<int> confirm, Action back)
        {
            maximum = Math.Max(1, maximum);
            int selected = Math.Clamp(quantity, 1, maximum);
            NativeBegin(NativeMenuPage.Dialog, "选择数量", back, navigation: false);
            NativePanel(new Rect(120, 100, 560, 400));
            _nativeView.Text("Quantity title", "选择数量", new Rect(156, 122, 488, 36), 24, NativeLight);
            var name = _nativeView.Text("Quantity item", itemName, new Rect(156, 166, 488, 28), 19, NativeLight);
            name.overflowMode = TextOverflowModes.Ellipsis;
            var number = _nativeView.Text("Quantity value", string.Empty, new Rect(270, 216, 260, 52), 32, NativeLight);
            number.alignment = TextAlignmentOptions.Center;
            var total = _nativeView.Text("Quantity total", string.Empty, new Rect(282, 354, 236, 44), 18, NativeLight);
            total.alignment = TextAlignmentOptions.Center;
            Slider slider = null;
            Button subtract = null, add = null, least = null, most = null;
            void SetQuantity(int value)
            {
                selected = Math.Clamp(value, 1, maximum);
                number.text = selected.ToString();
                total.text = $"共 {(long)selected * unitPrice:N0} 文";
                slider?.SetValueWithoutNotify(selected);
                if (subtract != null)
                    subtract.interactable = selected > 1;
                if (least != null)
                    least.interactable = selected > 1;
                if (add != null)
                    add.interactable = selected < maximum;
                if (most != null)
                    most.interactable = selected < maximum;
                _nativeView.RefreshNavigation();
            }
            subtract = NativeButton("−1", new Rect(156, 216, 96, 52), () => SetQuantity(selected - 1));
            add = NativeButton("+1", new Rect(548, 216, 96, 52), () => SetQuantity(selected + 1));
            slider = _nativeView.Slider("数量", new Rect(156, 290, 488, 48), selected,
                value => SetQuantity(Mathf.RoundToInt(value)), minimum: 1, maximum: maximum, wholeNumbers: true);
            slider.interactable = maximum > 1;
            least = NativeButton("最少", new Rect(156, 354, 112, 44), () => SetQuantity(1));
            most = NativeButton("最多", new Rect(532, 354, 112, 44), () => SetQuantity(maximum));
            SetQuantity(selected);
            NativeButton("确定", new Rect(236, 430, 148, 44), () => confirm?.Invoke(selected));
            Button cancel = NativeButton("取消", new Rect(416, 430, 148, 44), back);
            NativeComplete(cancel);
        }

        private Button RenderTradeActionPanel(NativeTradeBrowseModel model, NativeTradeOffer selected, Rect panel)
        {
            Button fallbackFocus = null;
            if (selected == null)
            {
                _nativeView.Text("No selection", "请先选择列表中的物品",
                    new Rect(panel.x + 16, panel.y + 44, panel.width - 32, 28), 16, NativeLight)
                    .alignment = TextAlignmentOptions.Center;
                return null;
            }

            int maximum = selected.MaxQuantity;
            int qty = Math.Clamp(model.Quantity, 1, Math.Max(1, maximum));
            long lineTotal = (long)qty * selected.UnitPrice;

#if PAL3
            bool showCartHint = model.CartItemCount > 0;
#elif PAL3A
            bool showCartHint = false;
#endif
            var summaryText = _nativeView.Text("Selected summary",
                $"{selected.Name}  单价 {selected.UnitPrice} 文",
                new Rect(panel.x + 12, panel.y + 8, showCartHint ? 222f : panel.width - 24f, 24), 15, NativeAccentGold);
            summaryText.overflowMode = TextOverflowModes.Ellipsis;

#if PAL3
            if (showCartHint)
            {
                _nativeView.Text("Cart hint", $"待购 {model.CartItemCount} 件",
                    new Rect(panel.x + 236, panel.y + 8, 88, 24), 14, NativeAccentGold)
                    .alignment = TextAlignmentOptions.Right;
            }
#endif

            if (maximum > 0)
            {
                // Quantity stepper using original Sub / Add artwork.
                bool canDec = qty > 1;
                bool canInc = qty < maximum;
                NativeButton("减少 1", new Rect(panel.x + 12, panel.y + 38, 24, 34),
                    () => model.SetQuantity(qty - 1),
                    canDec ? NativeSubBtnPrefix : NativeSubBtnDisabled, enabled: canDec);
                NativeArtLabelButton($"数量 {qty}/{maximum}",
                    new Rect(panel.x + 38, panel.y + 38, 94, 34),
                    () => ShowNativeQuantityPicker(selected.Name, qty, maximum, selected.UnitPrice,
                        model.SetQuantity, () => NativeRenderTradeBrowser(model)),
                    NativeRawBtnPrefix, NativeInk, 14);
                NativeButton("增加 1", new Rect(panel.x + 134, panel.y + 38, 24, 34),
                    () => model.SetQuantity(qty + 1),
                    canInc ? NativeAddBtnPrefix : NativeAddBtnDisabled, enabled: canInc);

                NativeArtLabelButton($"最大 {maximum}", new Rect(panel.x + 162, panel.y + 41, 78, 28),
                    () => model.SetQuantity(maximum), NativeRawBtnPrefix, NativeInk, 14,
                    enabled: qty != maximum);

                _nativeView.Text("Line total", $"{lineTotal:N0} 文",
                    new Rect(panel.x + 242, panel.y + 43, 82, 24), 15, NativeAccentCyan)
                    .alignment = TextAlignmentOptions.Right;

                if (selected.UsesCart)
                {
                    string cartBtnLabel = selected.CartQuantity > 0 ? "更新待购" : "加入待购";
                    fallbackFocus = NativeArtLabelButton(cartBtnLabel,
                        new Rect(panel.x + 12, panel.y + 84, 102, 32),
                        () => model.UpdateCart(selected.ItemId, qty), NativeRawBtnPrefix, NativeInk, 15);

                    if (selected.CartQuantity > 0)
                    {
                        NativeArtLabelButton("移除", new Rect(panel.x + 120, panel.y + 84, 62, 32),
                            () => model.RemoveFromCart(selected.ItemId), NativeRawBtnPrefix, NativeInk, 15);
                    }

#if PAL3
                    bool hasCart = model.CartItemCount > 0;
                    string dickerArt = hasCart ? @"ui\assistant\Communal\bDicker" : @"ui\assistant\Communal\UnDicker.tga";
                    NativeButton($"结算待购（{model.CartItemCount}件 · {model.CartSubtotal}文）",
                        new Rect(panel.x + 230, panel.y + 86, 94, 28),
                        model.OpenCheckout, dickerArt, enabled: hasCart);
#endif
                }
                else
                {
                    string confirmLabel = model.Purchase ? "确认购买" : "确认出售";
                    fallbackFocus = NativeArtLabelButton(confirmLabel,
                        new Rect(panel.x + 12, panel.y + 84, 146, 32),
                        () => model.CommitSingle(selected.ItemId, qty), NativeRawBtnPrefix, NativeInk, 16);

#if PAL3
                    if (model.Purchase && model.CartItemCount > 0 && model.OpenCheckout != null)
                    {
                        NativeButton($"结算待购（{model.CartItemCount}件）",
                            new Rect(panel.x + 230, panel.y + 86, 94, 28),
                            model.OpenCheckout, @"ui\assistant\Communal\bDicker", enabled: true);
                    }
#endif
                }
            }
            else
            {
                string blocked = selected.UsesCart
                    ? "已达到持有上限"
                    : model.Purchase ? "钱款不足或背包已满" : "无法出售";
                _nativeView.Text("Blocked msg", blocked,
                    new Rect(panel.x + 12, panel.y + 44, panel.width - 24, 28), 16, new Color(1f, 0.56f, 0.48f));

                if (selected.UsesCart && selected.CartQuantity > 0)
                {
                    fallbackFocus = NativeArtLabelButton("移除待购",
                        new Rect(panel.x + 12, panel.y + 84, 108, 32),
                        () => model.RemoveFromCart(selected.ItemId), NativeRawBtnPrefix, NativeInk, 15);
                }

#if PAL3
                if (model.Purchase && model.CartItemCount > 0 && model.OpenCheckout != null)
                {
                    NativeButton($"结算待购（{model.CartItemCount}件）",
                        new Rect(panel.x + 230, panel.y + 86, 94, 28),
                        model.OpenCheckout, @"ui\assistant\Communal\bDicker", enabled: true);
                }
#endif
            }

            return fallbackFocus;
        }

#if PAL3
        internal void NativeRenderTradeBargain(NativeTradeBargainModel model)
        {
            _nativeServicePage = NativeMenuPage.Trade;
            NativeBegin(NativeMenuPage.Trade, $"{model.ShopName} · 装备结算与议价", model.Back, navigation: false);

            // Left: Cart lines & totals.
            Rect cartFrame = new(34, 48, 356, 366);
            if (_nativeView.Picture(NativeListFramePath, cartFrame) == null)
                NativePanel(cartFrame);

            _nativeView.Text("Cart heading", $"待购清单（共 {model.Lines.Sum(line => line.Quantity)} 件）",
                new Rect(cartFrame.x + 22, cartFrame.y + 14, cartFrame.width - 44, 26), 17, NativeInk);

            Rect scrollRect = new(cartFrame.x + 18, cartFrame.y + 46, cartFrame.width - 36, 256);
            const float rowStep = 30f;
            float contentH = Mathf.Max(scrollRect.height, model.Lines.Count * rowStep + 6f);
            ScrollRect scroll = _nativeView.Scroll("Cart lines", scrollRect, contentH);

            for (int i = 0; i < model.Lines.Count; i++)
            {
                NativeTradeCartLine line = model.Lines[i];
                Rect row = new(0, 2 + i * rowStep, scrollRect.width - 30, 26);
                _nativeView.Picture(NativeBuyGridPath, row, scroll.content);
                NativeItemIcon(line.ItemId, new Rect(row.x + 4, row.y + 2, 22, 22), scroll.content);
                var lineName = _nativeView.Text("Line name " + i, $"{line.Name} × {line.Quantity}",
                    new Rect(row.x + 30, row.y + 2, row.width - 116, 22), 15, NativeInk, scroll.content);
                lineName.overflowMode = TextOverflowModes.Ellipsis;
                _nativeView.Text("Line total " + i, $"{(long)line.UnitPrice * line.Quantity:N0} 文",
                    new Rect(row.x + row.width - 84, row.y + 2, 78, 22), 14, NativeInkMuted, scroll.content)
                    .alignment = TextAlignmentOptions.Right;
            }

            _nativeView.Text("Cart subtotal", $"原价合计：{model.Subtotal:N0} 文",
                new Rect(cartFrame.x + 22, cartFrame.yMax - 54, cartFrame.width - 44, 22), 16, NativeInk);
            _nativeView.Text("Cart cash", $"当前持有：{model.Money:N0} 文",
                new Rect(cartFrame.x + 22, cartFrame.yMax - 30, cartFrame.width - 44, 22), 15, NativeInkMuted);

            // Right: Original PAL3 Bargain discount badges (bDK5..bDK9) & checkout actions.
            Rect bargainPanel = new(408, 48, 358, 366);
            NativePanel(bargainPanel);
            _nativeView.Text("Bargain title", "讨价还价",
                new Rect(bargainPanel.x + 22, bargainPanel.y + 18, bargainPanel.width - 44, 30), 21, NativeAccentGold);
            _nativeView.Text("Bargain patience",
                model.Patience > 0
                    ? $"已议价 {model.Refusals} 次 · 店家耐心 {model.Patience} 次（超限将按原价成交）"
                    : "选择折扣向店家还价，或直接按原价购买",
                new Rect(bargainPanel.x + 22, bargainPanel.y + 50, bargainPanel.width - 44, 38), 14, NativeLight);

            Button preferred = null;
            int count = model.LastDiscount - model.FirstDiscount + 1;
            for (int i = 0; i < count; i++)
            {
                int fold = model.FirstDiscount + i;
                long amount = model.Subtotal * fold / 10;
                bool canOffer = model.CanSettle && fold >= model.MinimumFold;
                int col = i % 3;
                int row = i / 3;
                float bx = bargainPanel.x + 26 + col * 108f;
                float by = bargainPanel.y + 94 + row * 82f;
                string art = canOffer
                    ? $@"ui\assistant\Equip\bDK{fold}"
                    : $@"ui\assistant\Equip\UnDK{fold}.tga";
                Button dkBtn = NativeButton($"{fold} 折 · {amount} 文",
                    new Rect(bx, by, 84, 50), () => model.MakeOffer(fold), art, enabled: canOffer);
                if (canOffer)
                    preferred ??= dkBtn;

                _nativeView.Text($"DK price {fold}", $"{amount:N0} 文",
                    new Rect(bx - 6, by + 51, 96, 22), 14,
                    canOffer ? NativeAccentCyan : NativeDisabledLight).alignment = TextAlignmentOptions.Center;
            }

            Button fullPriceBtn = NativeArtLabelButton($"按原价购买 · {model.Subtotal:N0} 文",
                new Rect(bargainPanel.x + 24, bargainPanel.y + 272, 310, 34),
                model.BuyFullPrice, model.CanPayFullPrice ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                model.CanPayFullPrice ? NativeInk : NativeInkMuted, 16, enabled: model.CanPayFullPrice);
            preferred ??= fullPriceBtn;

            NativeArtLabelButton("清空待购", new Rect(bargainPanel.x + 24, bargainPanel.y + 316, 148, 32),
                model.ClearCart, NativeRawBtnPrefix, NativeInk, 15);
            NativeArtLabelButton("返回选购", new Rect(bargainPanel.x + 186, bargainPanel.y + 316, 148, 32),
                model.Back, NativeRawBtnPrefix, NativeInk, 15);

            // Bottom dialogue / feedback box.
            Rect talkPanel = new(34, 428, 706, 114);
            NativePanel(talkPanel);
            string feedback = !model.CanSettle
                ? (model.Feedback ?? "待购数量超出持有上限，请返回调整数量。")
                : string.IsNullOrWhiteSpace(model.Feedback)
                    ? "请选择折扣发起议价，或直接按原价成交。"
                    : CleanServiceText(model.Feedback);
            float fbH = talkPanel.height - 28f;
            float fbW = talkPanel.width - 74f;
            float fbContentH = Mathf.Max(fbH, EstimateWrappedHeight(feedback, fbW, 17) + 10f);
            ScrollRect fbScroll = _nativeView.Scroll("Bargain feedback scroll",
                new Rect(talkPanel.x + 22, talkPanel.y + 14, talkPanel.width - 44, fbH), fbContentH);
            _nativeView.Text("Bargain feedback", feedback,
                new Rect(2, 2, fbW, fbContentH), 17, NativeLight, fbScroll.content);

            NativeServiceExitButton(model.Back);
            NativeComplete(preferred);
        }

        internal void NativeRenderTradeResult(string shopName, string heading, string response, Action leave)
        {
            _nativeServicePage = NativeMenuPage.Trade;
            NativeBegin(NativeMenuPage.Trade, heading, leave, navigation: false);

            Rect panel = new(142, 134, 516, 302);
            NativePanel(panel);

            var titleText = _nativeView.Text("Trade result title",
                string.IsNullOrWhiteSpace(shopName) ? heading : $"{shopName} · {heading}",
                new Rect(panel.x + 28, panel.y + 22, panel.width - 56, 34), 22, NativeAccentGold);
            titleText.alignment = TextAlignmentOptions.Center;

            string body = string.IsNullOrWhiteSpace(response) ? heading : CleanServiceText(response);
            float bodyH = 160f;
            float contentH = Mathf.Max(bodyH, EstimateWrappedHeight(body, panel.width - 84f, 18) + 12f);
            ScrollRect scroll = _nativeView.Scroll("Trade result scroll",
                new Rect(panel.x + 28, panel.y + 68, panel.width - 56, bodyH), contentH);
            _nativeView.Text("Trade result body", body,
                new Rect(4, 4, panel.width - 86f, contentH), 18, NativeLight, scroll.content);

            Button ok = NativeArtLabelButton("离开",
                new Rect(panel.x + (panel.width - 136) * 0.5f, panel.yMax - 52, 136, 34),
                leave, NativeRawBtnPrefix, NativeInk, 17);

            NativeServiceExitButton(leave);
            NativeComplete(ok);
        }
#endif
    }
}
