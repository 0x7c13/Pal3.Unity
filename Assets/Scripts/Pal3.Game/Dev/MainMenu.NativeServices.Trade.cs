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
    using GameSystems.Team;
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
            internal bool LimitedByMoney;
            internal int CartQuantity;
            internal bool UsesCart;
        }

        internal sealed class NativeTradeBrowseModel
        {
            internal NativeMenuPage Page = NativeMenuPage.Trade;
            internal string ShopId;
            internal string ShopName;
            internal bool Purchase;
            internal int Money;
            internal int CategoryIndex;
            internal string[] Categories;
            internal IReadOnlyList<NativeTradeOffer> Offers;
            internal int SelectedItemId;
            internal bool RevealSelection;
            internal int Quantity;
            internal bool AllowsBargaining;
            internal int CartItemCount;
            internal long CartSubtotal;
            internal string Feedback;
            internal Action<int> SelectCategory;
            internal Action<int> SelectItem;
            internal Action<int> SetQuantity;
            internal Action<int> QuantityStepped;
            internal Action<int, int> CommitSingle;
            internal Action ConfirmSale;
#if PAL3
            internal GameSystems.Trading.ShopEquipmentFitting Fitting;
            internal Action<int, int> UpdateBasket;
            internal Action ReviewBasket;
            internal long BasketCount;
            internal string SaleSortLabel;
            internal Action CycleSaleSort;
#endif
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
            internal int Fitted;
        }

        internal sealed class NativeTradeBargainModel
        {
            internal string ShopName;
            internal IReadOnlyList<NativeTradeCartLine> Lines;
            internal long Subtotal;
            internal int Money;
            internal bool CanSettle;
            internal bool FixedPrice;
            internal bool Sale;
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

            Button preferred = RenderScrollFlagColumn(new Vector2(82, 114), flagItems, bindDefaultSound: true);

            Rect card = new(260, 114, 460, 312);
            NativePanel(card);
            _nativeView.Text("Shop name", string.IsNullOrWhiteSpace(shopName) ? "商铺" : shopName,
                new Rect(card.x + 28, card.y + 22, card.width - 56, 36), 24, NativeAccentGold);

            string talk = string.IsNullOrWhiteSpace(greeting) ? "客官请随便看看！" : CleanServiceText(greeting);
            const float talkH = 132f;
            float talkW = card.width - 84f;
            ScrollRect talkScroll = _nativeView.Scroll("Shop greeting scroll",
                new Rect(card.x + 28, card.y + 70, card.width - 56, talkH), talkH, focusScrollbar: true);
            var message = _nativeView.Text("Shop greeting", talk,
                new Rect(2, 2, talkW, talkH), 18, NativeLight, talkScroll.content);
            ResizeNativeDescription(message, talkScroll);

            if (refusedBuying)
            {
                _nativeView.Text("Shop refusal", "店家仍在气头上，暂不出售商品（可先出售物品缓和气氛）。",
                    new Rect(card.x + 28, card.y + 208, card.width - 56, 46), 16, new Color(1f, 0.56f, 0.48f));
            }

            _nativeView.Text("Shop money", $"当前持有：{money:N0} 文",
                new Rect(card.x + 28, card.y + 260, card.width - 56, 26), 17, NativeAccentCyan);

            NativeComplete(preferred);
        }

        private const string NativeTradeOffersScrollName = "Trade offers";

        internal readonly struct NativeTradeTableLayout
        {
#if PAL3
            // ui\assistant\Communal\Buy_Grid.tga (ui\UILib\3.dds): 256x24, 1px vertical rules at x=168 and x=219.
            internal const float NativeGridWidth = 256f;
            internal const float NativePriceDividerX = 168f;
            internal const float NativeCountDividerX = 219f;
#elif PAL3A
            // ui\assistant\Communal\Buy_Grid.tga (ui\UILib\3.tga): 289x24, 1px vertical rules at x=169 and x=220.
            internal const float NativeGridWidth = 289f;
            internal const float NativePriceDividerX = 169f;
            internal const float NativeCountDividerX = 220f;
#endif
            private const float DividerPadding = 2.5f;
            private const float OuterLeftPadding = 4f;
            private const float OuterRightPadding = 3f;
            private const float IconSize = 22f;
            private const float IconGap = 4f;
            private const float VerticalInset = 3f;
            private const float CompactOwnedHeaderThreshold = 52f;

            internal readonly float RowWidth;
            internal readonly float RowHeight;
            internal readonly float PriceDividerLeft;
            internal readonly float PriceDividerRight;
            internal readonly float CountDividerLeft;
            internal readonly float CountDividerRight;
            internal readonly Rect HeaderNameRect;
            internal readonly Rect HeaderPriceRect;
            internal readonly Rect HeaderCountRect;
            internal readonly Rect RowIconRect;
            internal readonly Rect RowNameRect;
            internal readonly Rect RowPriceRect;
            internal readonly Rect RowCountRect;
            internal readonly bool UseCompactOwnedCartHeader;

            internal NativeTradeTableLayout(
                float rowOriginX,
                float rowWidth,
                float rowHeight,
                float headerY,
                float headerHeight)
            {
                RowWidth = rowWidth;
                RowHeight = rowHeight;

                float scale = rowWidth / NativeGridWidth;
                PriceDividerLeft = NativePriceDividerX * scale;
                PriceDividerRight = (NativePriceDividerX + 1f) * scale;
                CountDividerLeft = NativeCountDividerX * scale;
                CountDividerRight = (NativeCountDividerX + 1f) * scale;

                float iconX = OuterLeftPadding;
                float nameLeft = iconX + IconSize + IconGap;
                float nameRight = Mathf.Floor(PriceDividerLeft - DividerPadding);
                float priceLeft = Mathf.Ceil(PriceDividerRight + DividerPadding);
                float priceRight = Mathf.Floor(CountDividerLeft - DividerPadding);
                float countLeft = Mathf.Ceil(CountDividerRight + DividerPadding);
                float countRight = Mathf.Floor(rowWidth - OuterRightPadding);

                float rowTextY = VerticalInset;
                float rowTextHeight = Mathf.Max(1f, rowHeight - VerticalInset * 2f);
                float iconY = Mathf.Floor((rowHeight - IconSize) * 0.5f);

                HeaderNameRect = new Rect(
                    rowOriginX + iconX,
                    headerY,
                    Mathf.Max(1f, nameRight - iconX),
                    headerHeight);
                HeaderPriceRect = new Rect(
                    rowOriginX + priceLeft,
                    headerY,
                    Mathf.Max(1f, priceRight - priceLeft),
                    headerHeight);
                HeaderCountRect = new Rect(
                    rowOriginX + countLeft,
                    headerY,
                    Mathf.Max(1f, countRight - countLeft),
                    headerHeight);

                RowIconRect = new Rect(iconX, iconY, IconSize, IconSize);
                RowNameRect = new Rect(nameLeft, rowTextY, Mathf.Max(1f, nameRight - nameLeft), rowTextHeight);
                RowPriceRect = new Rect(priceLeft, rowTextY, Mathf.Max(1f, priceRight - priceLeft), rowTextHeight);
                RowCountRect = new Rect(countLeft, rowTextY, Mathf.Max(1f, countRight - countLeft), rowTextHeight);

                UseCompactOwnedCartHeader = HeaderCountRect.width < CompactOwnedHeaderThreshold;
            }
        }

        private static void ConfigureTradeCellLabel(
            TextMeshProUGUI label,
            TextAlignmentOptions alignment,
            float maxFontSize,
            float minFontSize,
            TextOverflowModes overflowMode)
        {
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = overflowMode;
            if (minFontSize > 0f && minFontSize < maxFontSize)
            {
                label.enableAutoSizing = true;
                label.fontSizeMin = minFontSize;
                label.fontSizeMax = maxFontSize;
            }
            else
            {
                label.enableAutoSizing = false;
                label.fontSize = maxFontSize;
            }
        }

        private readonly struct NativeTradeScrollContext : IEquatable<NativeTradeScrollContext>
        {
            internal readonly NativeMenuPage Page;
            internal readonly string ShopId;
            internal readonly string ShopName;
            internal readonly bool Purchase;
            internal readonly int CategoryIndex;

            internal NativeTradeScrollContext(NativeTradeBrowseModel model)
            {
                Page = model.Page;
                ShopId = model.ShopId?.Trim() ?? string.Empty;
                ShopName = model.ShopName?.Trim() ?? string.Empty;
                Purchase = model.Purchase;
                CategoryIndex = model.CategoryIndex;
            }

            public bool Equals(NativeTradeScrollContext other)
            {
                return Page == other.Page &&
                    string.Equals(ShopId, other.ShopId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(ShopName, other.ShopName, StringComparison.OrdinalIgnoreCase) &&
                    Purchase == other.Purchase &&
                    CategoryIndex == other.CategoryIndex;
            }

            public override bool Equals(object obj)
            {
                return obj is NativeTradeScrollContext other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(
                    Page,
                    StringComparer.OrdinalIgnoreCase.GetHashCode(ShopId ?? string.Empty),
                    StringComparer.OrdinalIgnoreCase.GetHashCode(ShopName ?? string.Empty),
                    Purchase,
                    CategoryIndex);
            }
        }

        private NativeTradeScrollContext? _nativeTradeScrollContext;
        private float _nativeTradeScrollY;

        private void ResetNativeTradeScrollState()
        {
            _nativeTradeScrollContext = null;
            _nativeTradeScrollY = 0f;
        }

        private void CaptureCurrentTradeScrollOffset()
        {
            if (!_nativeTradeScrollContext.HasValue || _nativeView == null || !_nativeView.IsVisible)
            {
                return;
            }

            IReadOnlyList<ScrollRect> scrolls = _nativeView.Scrolls;
            for (int i = 0; i < scrolls.Count; i++)
            {
                ScrollRect scroll = scrolls[i];
                if (scroll != null &&
                    scroll.content != null &&
                    string.Equals(scroll.name, NativeTradeOffersScrollName, StringComparison.Ordinal))
                {
                    _nativeTradeScrollY = Mathf.Max(0f, scroll.content.anchoredPosition.y);
                    return;
                }
            }
        }

        private void RestoreTradeScrollOffset(ScrollRect scroll, float fallbackViewportHeight, float fallbackContentHeight)
        {
            if (scroll == null || scroll.content == null)
            {
                _nativeTradeScrollY = 0f;
                return;
            }

            float viewportHeight = scroll.viewport != null && scroll.viewport.rect.height > 0f
                ? scroll.viewport.rect.height
                : fallbackViewportHeight;
            float contentHeight = scroll.content.rect.height > 0f
                ? scroll.content.rect.height
                : fallbackContentHeight;
            float maxScroll = Mathf.Max(0f, contentHeight - viewportHeight);
            if (maxScroll <= 0.5f)
            {
                scroll.StopMovement();
                scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, 0f);
                scroll.verticalNormalizedPosition = 1f;
                if (scroll.verticalScrollbar != null)
                {
                    scroll.verticalScrollbar.SetValueWithoutNotify(1f);
                }

                _nativeTradeScrollY = 0f;
                return;
            }

            float restoredY = Mathf.Clamp(_nativeTradeScrollY, 0f, maxScroll);
            float normalized = 1f - restoredY / maxScroll;
            scroll.StopMovement();
            scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, restoredY);
            scroll.verticalNormalizedPosition = normalized;
            if (scroll.verticalScrollbar != null)
            {
                scroll.verticalScrollbar.SetValueWithoutNotify(normalized);
            }

            _nativeTradeScrollY = restoredY;
        }

        internal void NativeRenderTradeBrowser(NativeTradeBrowseModel model,
            (int Actor, EquipmentSlot Slot)? trialFocus = null)
        {
            NativeTradeScrollContext context = new(model);
            bool preserveScroll = _nativeView != null &&
                _nativeView.IsVisible &&
                _nativeTradeScrollContext.HasValue &&
                _nativeTradeScrollContext.Value.Equals(context);
            if (preserveScroll)
            {
                CaptureCurrentTradeScrollOffset();
            }
            else
            {
                _nativeTradeScrollContext = context;
                _nativeTradeScrollY = 0f;
            }

            _nativeServicePage = model.Page;
            NativeBegin(model.Page, model.ShopName, model.Back, navigation: false, preserveTradeScroll: true);

            NativeTradeOffer selected = model.Offers.FirstOrDefault(offer => offer.ItemId == model.SelectedItemId)
                ?? model.Offers.FirstOrDefault();
            int selectedId = selected?.ItemId ?? 0;

            // Left role portrait & equipment comparison frame (0, 0, 206, 600).
            Button preferred = NativeRoleEquipStrip(selectedId, new Rect(0, 0, 206, 600), model, trialFocus);
#if PAL3
            if (model.CycleSaleSort != null)
                NativeArtLabelButton("排序：" + model.SaleSortLabel, new Rect(454, 8, 126, 28),
                    NativeClick(model.CycleSaleSort), NativeRawBtnPrefix, NativeInk, 15);
#endif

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
                        NativeClick(() => model.SelectCategory(idx)),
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

            // Column headers and row grid share the same column metrics derived from the native 3-column grid art.
#if PAL3
            float headerY = listFrame.y + 11f;
            float scrollTop = listFrame.y + 38f;
            float scrollBottomInset = Mathf.Ceil(listFrame.height * 30f / 394f) + 3f;
#elif PAL3A
            float headerY = listFrame.y + Mathf.Round(listFrame.height * 0.08f);
            float scrollTop = headerY + 24f;
            float scrollBottomInset = Mathf.Ceil(listFrame.height * 32f / 418f) + 3f;
#endif
            Rect scrollBounds = new(listFrame.x + 16, scrollTop, listFrame.width - 32, listFrame.yMax - scrollBottomInset - scrollTop);
            const float rowH = 28f;
            const float rowStep = 30f;
            scrollBounds.height = Mathf.Floor(scrollBounds.height / rowStep) * rowStep;
            const float headerH = 24f;
            NativeTradeTableLayout tableLayout = new(
                rowOriginX: scrollBounds.x,
                rowWidth: scrollBounds.width - 30f,
                rowHeight: rowH,
                headerY: headerY,
                headerHeight: headerH);

            TextMeshProUGUI colName = _nativeView.Text("Col name", "名称", tableLayout.HeaderNameRect, 15, NativeInk);
            ConfigureTradeCellLabel(colName, TextAlignmentOptions.MidlineLeft, 15f, 11f, TextOverflowModes.Truncate);

            TextMeshProUGUI colPrice = _nativeView.Text("Col price", model.Purchase ? "价格" : "售价",
                tableLayout.HeaderPriceRect, 15, NativeInk);
            ConfigureTradeCellLabel(colPrice, TextAlignmentOptions.MidlineRight, 15f, 10f, TextOverflowModes.Truncate);

            string ownedHeader = model.AllowsBargaining && model.Purchase
                ? (tableLayout.UseCompactOwnedCartHeader ? "持/购" : "持有/待购")
                : "持有";
#if PAL3
            if (model.BasketCount > 0)
                ownedHeader = model.Purchase ? "持/购" : "持/售";
#endif
            TextMeshProUGUI colOwned = _nativeView.Text("Col owned", ownedHeader,
                tableLayout.HeaderCountRect, 15, NativeInk);
            ConfigureTradeCellLabel(colOwned, TextAlignmentOptions.MidlineRight, 15f, 9f, TextOverflowModes.Truncate);

            float contentH = Mathf.Max(scrollBounds.height, model.Offers.Count * rowStep);
            ScrollRect scroll = _nativeView.Scroll(NativeTradeOffersScrollName, scrollBounds, contentH);

            // Both purchase and sale render a 3-column table (Name / Price / Owned); Sale_Grid.tga is a 4-column
            // grid (3 vertical dividers), so reuse the original 3-column Buy_Grid.tga artwork for both modes.
            const string rowGrid = NativeBuyGridPath;
            for (int i = 0; i < model.Offers.Count; i++)
            {
                NativeTradeOffer offer = model.Offers[i];
                bool isSelected = offer.ItemId == selectedId;
                Rect rowRect = new(0, 1 + i * rowStep, tableLayout.RowWidth, tableLayout.RowHeight);
                Button rowBtn = NativeButton(offer.Name, rowRect, () => model.SelectItem(offer.ItemId),
                    isSelected ? NativeSelRowPath : rowGrid, parent: scroll.content);
                SuppressButtonDefaultText(rowBtn);

                NativeItemIcon(offer.ItemId, tableLayout.RowIconRect, rowBtn.transform);
                TextMeshProUGUI itemName = _nativeView.Text("Name", offer.Name,
                    tableLayout.RowNameRect, 15, isSelected ? NativeLight : NativeInk, rowBtn.transform);
                ConfigureTradeCellLabel(itemName, TextAlignmentOptions.MidlineLeft, 15f, 0f, TextOverflowModes.Ellipsis);

                TextMeshProUGUI itemPrice = _nativeView.Text("Price", offer.UnitPrice.ToString(),
                    tableLayout.RowPriceRect, 14, isSelected ? NativeLight : NativeInk, rowBtn.transform);
                ConfigureTradeCellLabel(itemPrice, TextAlignmentOptions.MidlineRight, 14f, 6f, TextOverflowModes.Truncate);

                string rightCol = offer.CartQuantity > 0
                    ? $"{offer.Owned}/{offer.CartQuantity}"
                    : offer.Owned.ToString();
                TextMeshProUGUI itemCount = _nativeView.Text("Count", rightCol,
                    tableLayout.RowCountRect, 14,
                    isSelected ? NativeLight : offer.CartQuantity > 0 ? NativeInkGood : NativeInkMuted, rowBtn.transform);
                ConfigureTradeCellLabel(itemCount, TextAlignmentOptions.MidlineRight, 14f, 7f, TextOverflowModes.Truncate);

                if (isSelected)
                    preferred ??= rowBtn;
            }

            if (model.Offers.Count == 0)
            {
                _nativeView.Text("Empty offers", model.Purchase ? "暂无商品" : "没有可出售的物品",
                    new Rect(10, 24, scrollBounds.width - 44, 34), 16, NativeInkMuted, scroll.content)
                    .alignment = TextAlignmentOptions.Center;
            }

            if (preserveScroll)
            {
                RestoreTradeScrollOffset(scroll, scrollBounds.height, contentH);
            }

            // Bottom-right transaction / quantity / cart action box (454, 424, 336, 128).
            Rect actionPanel = new(454, 424, 336, 128);
            NativePanel(actionPanel);
            Button actionFocus = RenderTradeActionPanel(model, selected, actionPanel);

            // Bottom bar with return button.
#if PAL3
            if (model.BasketCount > 0)
            {
                NativeArtLabelButton($"核对清单（{model.BasketCount}件）", new Rect(588, 560, 154, 30),
                    NativeClick(model.ReviewBasket), NativeRawBtnPrefix, NativeInk, 14);
            }
            else
#endif
            if (!model.Purchase && model.ConfirmSale != null)
                NativeArtLabelButton("确定", new Rect(634, 560, 108, 30), NativeClick(model.ConfirmSale), NativeRawBtnPrefix, NativeInk, 16);
            Button backBtn = NativeArtLabelButton("返回", new Rect(220, 560, 108, 30), NativeClick(model.Back), NativeRawBtnPrefix, NativeInk, 16);
            _nativeView.Text("Bottom cash", $"持有金钱：{model.Money:N0} 文",
                new Rect(342, 563, 240, 26), 17, NativeAccentCyan);
            NativeComplete(preferred ?? actionFocus ?? activeCategoryBtn ?? backBtn, revealInitial: !preserveScroll || model.RevealSelection);
        }

        private void ShowNativeQuantityPicker(string itemName, int quantity, int maximum, int unitPrice,
            Action<int> confirm, Action back)
        {
            maximum = Math.Max(1, maximum);
            int selected = Math.Clamp(quantity, 1, maximum);
            CaptureCurrentTradeScrollOffset();
            NativeBegin(NativeMenuPage.Dialog, "选择数量", back, navigation: false, preserveTradeScroll: true);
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
                int next = Math.Clamp(value, 1, maximum);
                if (next != selected)
                {
                    PlayNativeUiFeedbackSfx(NativeSfxQuantity);
                }

                selected = next;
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
            NativeButton("确定", new Rect(236, 430, 148, 44), NativeClick(() => confirm?.Invoke(selected)));
            Button cancel = NativeButton("取消", new Rect(416, 430, 148, 44), NativeClick(back));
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
            if (model.Page == NativeMenuPage.Pawnshop && model.Purchase && maximum == 1)
            {
                _nativeView.Text("Pawnshop stock limit", "此物仅有一件",
                    new Rect(panel.x + 12, panel.y + 40, 108, 28), 16, NativeLight).alignment = TextAlignmentOptions.MidlineLeft;
                var balance = _nativeView.Text("Pawnshop balance", $"购后余钱 {model.Money - selected.UnitPrice:N0} 文",
                    new Rect(panel.x + 120, panel.y + 40, panel.width - 132, 28), 15, NativeAccentCyan);
                ConfigureTradeCellLabel(balance, TextAlignmentOptions.MidlineRight, 15, 12, TextOverflowModes.Truncate);
                return NativeArtLabelButton("确认购买", new Rect(panel.x + 12, panel.y + 84, 146, 32),
                    () => model.CommitSingle(selected.ItemId, 1), NativeRawBtnPrefix, NativeInk, 16);
            }

            if (showCartHint)
            {
                _nativeView.Text("Cart hint", $"待购 {model.CartItemCount} 件",
                    new Rect(panel.x + 236, panel.y + 8, 88, 24), 14, NativeAccentGold)
                    .alignment = TextAlignmentOptions.Right;
            }
#endif

            if (maximum > 0)
            {
                // The original Add arrow points left, while Sub points right in both games.
                Button decrease = null;
                Button increase = null;
                Button quantity = null;
                Button most = null;
                TextMeshProUGUI total = null;
                decrease = NativeButton("减少 1", new Rect(panel.x + 12, panel.y + 38, 24, 34),
                    () => StepQuantity(-1), NativeAddBtnPrefix);
                quantity = NativeArtLabelButton($"数量 {qty}/{maximum}",
                    new Rect(panel.x + 38, panel.y + 38, 94, 34),
                    NativeClick(() => ShowNativeQuantityPicker(selected.Name, qty, maximum, selected.UnitPrice,
                        model.SetQuantity, () => NativeRenderTradeBrowser(model)), NativeSfxPopup),
                    NativeRawBtnPrefix, NativeInk, 14);
                increase = NativeButton("增加 1", new Rect(panel.x + 134, panel.y + 38, 24, 34),
                    () => StepQuantity(1), NativeSubBtnPrefix);
                BindNativeDisabledSound(decrease);
                BindNativeDisabledSound(increase);

                most = NativeArtLabelButton($"最大 {maximum}", new Rect(panel.x + 162, panel.y + 41, 64, 28),
                    NativeClick(() => model.SetQuantity(maximum), NativeSfxQuantity), NativeRawBtnPrefix, NativeInk, 14,
                    enabled: qty != maximum);

                total = _nativeView.Text("Line total", $"{lineTotal:N0} 文",
                    new Rect(panel.x + 230, panel.y + 43, 94, 24), 15, NativeAccentCyan);
                ConfigureTradeCellLabel(total, TextAlignmentOptions.MidlineRight, 15f, 11f, TextOverflowModes.Truncate);

                void SetArrow(Button arrow, bool enabled, string prefix, string disabled)
                {
                    var state = arrow.spriteState;
                    state.disabledSprite = _nativeView.Art.Get(disabled);
                    arrow.spriteState = state;
                    arrow.image.sprite = enabled ? _nativeView.Art.Get(prefix + "0.tga") : state.disabledSprite;
                    arrow.interactable = enabled;
                }

                void UpdateLimits()
                {
                    SetArrow(decrease, qty > 1, NativeAddBtnPrefix, NativeAddBtnDisabled);
                    SetArrow(increase, qty < maximum, NativeSubBtnPrefix, NativeSubBtnDisabled);
                    most.interactable = qty < maximum;
                }

                // Stepping edits the pending quantity only. Transactions still recheck
                // current inventory, funds and capacity when the player commits.
                void StepQuantity(int step)
                {
                    int next = Math.Clamp(qty + step, 1, maximum);
                    // Original shops signal the inventory limit. Funds were checked at checkout.
                    bool atInventoryLimit = next == maximum && !selected.LimitedByMoney;
                    PlayNativeUiFeedbackSfx(atInventoryLimit ? NativeSfxError : NativeSfxQuantity);
                    bool limitsChanged = qty == 1 || qty == maximum || next == 1 || next == maximum;
                    model.Quantity = qty = next;
                    model.QuantityStepped?.Invoke(qty);
                    UpdateNativeButtonLabel(quantity, $"数量 {qty}/{maximum}");
                    total.text = $"{(long)qty * selected.UnitPrice:N0} 文";
                    if (limitsChanged)
                    {
                        UpdateLimits();
                        Button arrow = step < 0 ? decrease : increase;
                        _nativeView.Complete(arrow.interactable ? arrow : quantity, revealInitial: false);
                    }
                }

                UpdateLimits();

                if (selected.UsesCart)
                {
                    string cartBtnLabel = selected.CartQuantity > 0 ? "更新待购" : "加入待购";
                    fallbackFocus = NativeArtLabelButton(cartBtnLabel,
                        new Rect(panel.x + 12, panel.y + 84, 102, 32),
                        NativeClick(() => model.UpdateCart(selected.ItemId, qty)), NativeRawBtnPrefix, NativeInk, 15);

                    if (selected.CartQuantity > 0)
                    {
                        NativeArtLabelButton("移除", new Rect(panel.x + 120, panel.y + 84, 62, 32),
                            NativeClick(() => model.RemoveFromCart(selected.ItemId)), NativeRawBtnPrefix, NativeInk, 15);
                    }

#if PAL3
                    bool hasCart = model.CartItemCount > 0;
                    string dickerArt = hasCart ? @"ui\assistant\Communal\bDicker" : @"ui\assistant\Communal\UnDicker.tga";
                    Button checkout = NativeButton($"结算待购（{model.CartItemCount}件 · {model.CartSubtotal}文）",
                        new Rect(panel.x + 230, panel.y + 86, 94, 28),
                        NativeClick(model.OpenCheckout), dickerArt, enabled: hasCart);
                    if (!hasCart)
                    {
                        BindNativeDisabledSound(checkout);
                    }
#endif
                }
                else
                {
#if PAL3
                    if (model.UpdateBasket != null)
                    {
                        fallbackFocus = NativeArtLabelButton(selected.CartQuantity > 0 ? "更新清单" : "加入清单",
                            new Rect(panel.x + 122, panel.y + 84, 100, 32),
                            NativeClick(() => model.UpdateBasket(selected.ItemId, qty)), NativeRawBtnPrefix, NativeInk, 15);
                        if (selected.CartQuantity > 0)
                            NativeArtLabelButton("移出清单", new Rect(panel.x + 12, panel.y + 84, 104, 32),
                                NativeClick(() => model.UpdateBasket(selected.ItemId, 0)), NativeRawBtnPrefix, NativeInk, 15);
                    }
                    if (model.BasketCount == 0)
#endif
                    {
                        string confirmLabel = model.Purchase ? "确认购买" : "确认出售";
                        float width = 146;
#if PAL3
                        if (model.UpdateBasket != null)
                            width = 104;
#endif
                        fallbackFocus = NativeArtLabelButton(confirmLabel,
                            new Rect(panel.x + 12, panel.y + 84, width, 32),
                            () => model.CommitSingle(selected.ItemId, qty), NativeRawBtnPrefix, NativeInk, 16);
                    }

#if PAL3
                    if (model.Purchase && model.CartItemCount > 0 && model.OpenCheckout != null)
                    {
                        NativeButton($"结算待购（{model.CartItemCount}件）",
                            new Rect(panel.x + 230, panel.y + 86, 94, 28),
                            NativeClick(model.OpenCheckout), @"ui\assistant\Communal\bDicker", enabled: true);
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
                        NativeClick(() => model.RemoveFromCart(selected.ItemId)), NativeRawBtnPrefix, NativeInk, 15);
                }

#if PAL3
                if (!selected.UsesCart && selected.CartQuantity > 0 && model.UpdateBasket != null)
                    fallbackFocus = NativeArtLabelButton("移出清单", new Rect(panel.x + 12, panel.y + 84, 104, 32),
                        NativeClick(() => model.UpdateBasket(selected.ItemId, 0)), NativeRawBtnPrefix, NativeInk, 15);
                if (model.Purchase && model.CartItemCount > 0 && model.OpenCheckout != null)
                {
                    NativeButton($"结算待购（{model.CartItemCount}件）",
                        new Rect(panel.x + 230, panel.y + 86, 94, 28),
                        NativeClick(model.OpenCheckout), @"ui\assistant\Communal\bDicker", enabled: true);
                }
#endif
            }

            return fallbackFocus;
        }

#if PAL3
        internal void NativeRenderTradeBargain(NativeTradeBargainModel model)
        {
            CaptureCurrentTradeScrollOffset();
            _nativeServicePage = NativeMenuPage.Trade;
            string title = model.Sale ? "出售清单" : model.FixedPrice ? "购买清单" : "装备结算与议价";
            NativeBegin(NativeMenuPage.Trade, $"{model.ShopName} · {title}", model.Back, navigation: false, preserveTradeScroll: true);

            // Left: Cart lines & totals.
            Rect cartFrame = new(34, 48, 356, 366);
            if (_nativeView.Picture(NativeListFramePath, cartFrame) == null)
                NativePanel(cartFrame);

            _nativeView.Text("Cart heading", $"{(model.Sale ? "待售" : "待购")}清单（共 {model.Lines.Sum(line => (long)line.Quantity)} 件）",
                new Rect(cartFrame.x + 22, cartFrame.y + 14, cartFrame.width - 44, 26), 17, NativeInk);

            Rect scrollRect = new(cartFrame.x + 18, cartFrame.y + 46, cartFrame.width - 36, 240);
            const float rowStep = 30f;
            float contentH = Mathf.Max(scrollRect.height, model.Lines.Count * rowStep);
            ScrollRect scroll = _nativeView.Scroll("Cart lines", scrollRect, contentH, focusScrollbar: true);

            // Retain just one rule from Buy_Grid so no divider crosses the amount.
            const float cropLeft = 84f;
            Rect gridCrop = new(cropLeft, 0, NativeTradeTableLayout.NativeCountDividerX - cropLeft, 24);
            float rowWidth = scroll.content.sizeDelta.x - 2f;
            float divider = rowWidth * (NativeTradeTableLayout.NativePriceDividerX - cropLeft) / gridCrop.width;
            for (int i = 0; i < model.Lines.Count; i++)
            {
                NativeTradeCartLine line = model.Lines[i];
                Rect row = new(0, 2 + i * rowStep, rowWidth, 26);
                _nativeView.Picture(NativeBuyGridPath, row, scroll.content, crop: gridCrop);
                NativeItemIcon(line.ItemId, new Rect(row.x + 4, row.y + 2, 22, 22), scroll.content);
                string quantityLabel = line.Fitted > 0 ? $" × {line.Quantity}（试穿{line.Fitted}）" : $" × {line.Quantity}";
                var lineName = _nativeView.Text("Line name " + i, line.Name + quantityLabel,
                    new Rect(row.x + 30, row.y + 2, divider - 34, 22), 15, NativeInk, scroll.content);
                ConfigureTradeCellLabel(lineName, TextAlignmentOptions.MidlineLeft, 15f, 11f, TextOverflowModes.Ellipsis);
                TextMeshProUGUI lineTotal = _nativeView.Text("Line total " + i, $"{(long)line.UnitPrice * line.Quantity:N0} 文",
                    new Rect(divider + 4f, row.y + 2, rowWidth - divider - 8f, 22), 14, NativeInkMuted, scroll.content);
                ConfigureTradeCellLabel(lineTotal, TextAlignmentOptions.MidlineRight, 14f, 10f, TextOverflowModes.Truncate);
            }

            _nativeView.Text("Cart subtotal", $"{(model.Sale ? "卖价" : "原价")}合计：{model.Subtotal:N0} 文",
                new Rect(cartFrame.x + 22, cartFrame.yMax - 76, cartFrame.width - 44, 22), 16, NativeInk);
            _nativeView.Text("Cart cash", $"当前持有：{model.Money:N0} 文",
                new Rect(cartFrame.x + 22, cartFrame.yMax - 52, cartFrame.width - 44, 22), 15, NativeInkMuted);

            if (model.FixedPrice)
            {
                NativePanel(new Rect(408, 48, 358, 366));
                _nativeView.Text("Basket amount", $"{(model.Sale ? "可得" : "应付")} {model.Subtotal:N0} 文",
                    new Rect(432, 82, 310, 38), 21, NativeAccentGold);
                ScrollRect noticeScroll = _nativeView.Scroll("Basket notice scroll",
                    new Rect(432, 144, 310, 112), 112, focusScrollbar: true);
                var notice = _nativeView.Text("Basket notice", CleanServiceText(model.Feedback ?? "确认后将一次结算清单中的所有物品。"),
                    new Rect(2, 2, noticeScroll.content.sizeDelta.x - 4, 112), 17, NativeLight, noticeScroll.content);
                ResizeNativeDescription(notice, noticeScroll);
                Button confirm = NativeArtLabelButton("确认整单", new Rect(432, 280, 310, 42),
                    model.BuyFullPrice, NativeRawBtnPrefix, model.CanSettle ? NativeInk : NativeInkMuted, 17, enabled: model.CanSettle);
                if (!model.CanSettle)
                    BindNativeDisabledSound(confirm);
                NativeArtLabelButton("清空清单", new Rect(432, 356, 148, 32),
                    NativeClick(model.ClearCart), NativeRawBtnPrefix, NativeInk, 15);
                Button back = NativeArtLabelButton("返回修改", new Rect(594, 356, 148, 32),
                    NativeClick(model.Back), NativeRawBtnPrefix, NativeInk, 15);
                NativeComplete(model.CanSettle ? confirm : back);
                return;
            }

            // Right: Original PAL3 Bargain discount badges (bDK5..bDK9) & checkout actions.
            Rect bargainPanel = new(408, 48, 358, 366);
            NativePanel(bargainPanel);
            _nativeView.Text("Bargain title", "讨价还价",
                new Rect(bargainPanel.x + 22, bargainPanel.y + 18, bargainPanel.width - 44, 30), 21, NativeAccentGold);
            _nativeView.Text("Bargain patience",
                model.Patience > 0
                    ? $"已议价 {model.Refusals} 次 · 店家耐心 {model.Patience} 次\n超限将按原价成交"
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
                    new Rect(bx, by, 84, 50), NativeClick(() => model.MakeOffer(fold)), art, enabled: canOffer);
                if (canOffer)
                {
                    preferred ??= dkBtn;
                }
                else
                {
                    BindNativeDisabledSound(dkBtn);
                }

                _nativeView.Text($"DK price {fold}", $"{amount:N0} 文",
                    new Rect(bx - 6, by + 51, 96, 22), 14,
                    canOffer ? NativeAccentCyan : NativeDisabledLight).alignment = TextAlignmentOptions.Center;
            }

            Button fullPriceBtn = NativeArtLabelButton($"按原价购买 · {model.Subtotal:N0} 文",
                new Rect(bargainPanel.x + 24, bargainPanel.y + 272, 310, 34),
                model.BuyFullPrice, model.CanPayFullPrice ? NativeRawBtnPrefix : NativeRawBtnDisabled,
                model.CanPayFullPrice ? NativeInk : NativeInkMuted, 16, enabled: model.CanPayFullPrice);
            if (!model.CanPayFullPrice)
            {
                BindNativeDisabledSound(fullPriceBtn);
            }

            NativeArtLabelButton("清空待购", new Rect(bargainPanel.x + 24, bargainPanel.y + 316, 148, 32),
                NativeClick(model.ClearCart), NativeRawBtnPrefix, NativeInk, 15);
            Button returnToShop = NativeArtLabelButton("返回选购", new Rect(bargainPanel.x + 186, bargainPanel.y + 316, 148, 32),
                NativeClick(model.Back), NativeRawBtnPrefix, NativeInk, 15);

            preferred ??= model.CanPayFullPrice ? fullPriceBtn : returnToShop;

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
            ScrollRect fbScroll = _nativeView.Scroll("Bargain feedback scroll",
                new Rect(talkPanel.x + 22, talkPanel.y + 14, talkPanel.width - 44, fbH), fbH, focusScrollbar: true);
            var message = _nativeView.Text("Bargain feedback", feedback,
                new Rect(2, 2, fbW, fbH), 17, NativeLight, fbScroll.content);
            ResizeNativeDescription(message, fbScroll);

            NativeComplete(preferred);
        }

        internal void NativeRenderTradeResult(string shopName, string heading, string response, Action leave, Action reviewRemaining = null)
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
            ScrollRect scroll = _nativeView.Scroll("Trade result scroll",
                new Rect(panel.x + 28, panel.y + 68, panel.width - 56, bodyH), bodyH, focusScrollbar: true);
            var message = _nativeView.Text("Trade result body", body,
                new Rect(4, 4, panel.width - 86f, bodyH), 18, NativeLight, scroll.content);
            ResizeNativeDescription(message, scroll);

            float center = panel.center.x;
            Button review = reviewRemaining == null ? null : NativeArtLabelButton("核对剩余清单",
                new Rect(center - 148, panel.yMax - 52, 136, 34),
                NativeClick(reviewRemaining), NativeRawBtnPrefix, NativeInk, 17);
            Button ok = NativeArtLabelButton("离开",
                new Rect(center + (reviewRemaining == null ? -68 : 12), panel.yMax - 52, 136, 34),
                NativeClick(leave), NativeRawBtnPrefix, NativeInk, 17);

            NativeComplete(review ?? ok);
        }
#endif
    }
}
