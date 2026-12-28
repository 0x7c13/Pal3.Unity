// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Trade
{
    using System;
    using System.Collections.Generic;
    using Core.Contract.Enums;
    using NativeMenus;

    internal sealed class TradeOffer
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

    internal sealed class TradeBrowseModel
    {
        internal NativeMenuPage Page = NativeMenuPage.Trade;
        internal string ShopId;
        internal string ShopName;
        internal bool Purchase;
        internal int Money;
        internal int CategoryIndex;
        internal string[] Categories;
        internal IReadOnlyList<TradeOffer> Offers;
        internal int SelectedItemId;
        internal int Quantity;
        internal bool AllowsBargaining;
        internal int CartItemCount;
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
    internal sealed class TradeCartLine
    {
        internal int ItemId;
        internal string Name;
        internal int UnitPrice;
        internal int Quantity;
        internal int Capacity;
        internal int Fitted;
    }

    internal sealed class TradeBargainModel
    {
        internal string ShopName;
        internal IReadOnlyList<TradeCartLine> Lines;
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

    internal sealed class TradeDetail
    {
        internal string Description;
        internal string Effect;
        internal bool Equipment;
        internal TradeComparison[] Comparisons;
    }

    internal sealed class TradeComparison
    {
        internal int Member;
        internal int[] Changes;
        internal bool Fitted;
        internal bool Replacing;
        internal string Label;
        internal Func<bool> Toggle;
    }
}
