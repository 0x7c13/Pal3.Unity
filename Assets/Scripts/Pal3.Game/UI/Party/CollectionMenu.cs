// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using Core.DataReader.Gdb;

    internal enum JusticeBookAccess
    {
        Locked, Unlocked, Direct
    }

    internal sealed class CollectionMenu
    {
        internal JusticeBookAccess BookAccess;
        internal CatalogueEntry[][] Races;
        internal CatalogueEntry[] Corpses;
        internal CatalogueEntry[] Thefts;
        internal CatalogueCombo[] Combos;
        internal Func<int, PartyMember> ComboMember;
        internal Action<int> MarkPresented;
        internal Action<int, int> MarkViewed;
        internal ItemThumbnailCache Models;
        internal Func<CatalogueEntry, (string Path, string Skin)> ModelPath;
    }

    internal sealed class CatalogueCombo
    {
        internal ComboSkillInfo Skill;
        internal string Trigger;
        internal bool Performed;
    }

    internal sealed class CatalogueEntry
    {
        internal CombatActorInfo Actor;
        internal int ItemId;
        internal string Name;
        internal string Description;
        internal bool Collected;
        internal int Race;
        internal int UnreadOrder = -1;
        internal bool Pending;

        internal int Id => ItemId != 0 ? ItemId : (int)Actor.Id;

        internal bool Fresh => UnreadOrder >= 0;

        internal string Skills;
        internal string Loot;
        internal string Corpse;
        internal bool HasCorpse;
        internal string Steal;
        internal bool HasStolen;
        internal (string Name, bool Acquired, bool Recorded)[] Sources;
    }
}
