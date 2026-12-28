// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Services
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using NativeMenus;

    internal sealed class ServiceMenu
    {
        internal NativeMenuPage Page;
        internal string Title;
        internal string Message;
        internal string Summary;
        internal int Price;
        internal Party.PartyMember[] Members;

        internal string RestPrompt;
        internal bool Transparent;
        internal int Product;
        internal string ProductName;
        internal int Selection;
        internal Action Back;
        internal readonly List<ServiceChoice> Choices = new();
        internal CraftingViewModel Recipes;
#if PAL3A
        internal UnityEngine.Sprite Portrait;
#elif PAL3
        internal PawnshopHomeModel Pawnshop;
        internal int Investment;
        internal int Maximum;
        internal Action<int> Invest;
#endif

        internal bool ShowParty => Members != null;

        internal void Add(string label, string icon, Action run, string value = null, Action<int> adjust = null)
        {
            if (run != null || adjust != null)
                Choices.Add(new ServiceChoice { Label = label, Icon = icon, Run = run, Value = value, Adjust = adjust });
        }
    }

    internal sealed class ServiceChoice
    {
        internal string Label;
        internal string Icon;
        internal string Value;
        internal string Detail;
        internal int Item;
        internal bool Known;
        internal Action Run;
        internal Action<int> Adjust;
    }

    internal sealed class CraftingEntry
    {
        internal int ProductId;
        internal string ProductName;
        internal int ActorId;
        internal string ActorName;
        internal int BlueprintId;
#if PAL3A
        internal string BlueprintName;
        internal bool MissingBlueprint;
        internal string Portrait;
        internal string Speech;
        internal string Accept;
        internal string Decline;
        internal Func<string> Chat;
#endif
        internal bool IsMedicine;
        internal bool NeedsLearning;
        internal bool AlreadyCrafted;
        internal bool CanLearn;
        internal bool CanCraft;
        internal bool ProductFull;
        internal int SuccessChance;
        internal int RequiredFavor;
        internal int CurrentFavor;
        internal IReadOnlyList<(int ItemId, string Name, int Required, int Owned)> Materials;
        internal Action Learn;
        internal Action Craft;

        internal bool MissingMaterials => Materials.Any(m => m.Owned < m.Required);
    }

    internal sealed class CraftingViewModel
    {
        internal bool IsSmeltingEntry;
        internal int FilterIndex;
        internal string[] Filters;
        internal IReadOnlyList<CraftingEntry> Entries;
        internal int SelectedIndex;
        internal string Feedback;
        internal Action<int> SelectFilter;
        internal Action<int> SelectEntry;
        internal Action Talk;
        internal Action Back;
    }

    internal sealed class LearnComposeMember
    {
        internal PlayerActorId Actor;
        internal string Name;
        internal int LearnedCount;
        internal bool AlreadyKnows;
        internal bool CanLearn;
        internal Action Select;
    }

#if PAL3
    internal sealed class PawnshopHomeModel
    {
        internal int Selection;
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

#endif
}
