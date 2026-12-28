// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    internal sealed class PartyMenu
    {
        internal RenderTexture Backdrop;
        internal bool Rose;
        internal bool Traditional;
        internal int Money;
        internal string PlayTime;
        internal string FieldStatus;
        internal IReadOnlyList<(string Label, MenuSection Page, bool Enabled)> Tabs;
        internal PartyMember[] Members;
        internal int Selected;
        internal Action<int> Select;
        internal Action<MenuSection> Navigate;
        internal Action<MenuSection, int> StepTab;
        internal Action Back;
        internal Func<bool> TryFly;
        internal Func<List<Remedy>> Medicines;
        internal Func<int, global::Pal3.ResourceBrowser.ResourceModelPreview> Inspect;
        internal Action ClearThumbnails;
        internal Action ResumeThumbnails;
        internal Func<int, (Texture Image, double RetryAt)> Thumbnail;
        internal Func<int, int?, bool> Use;
    }

    internal sealed class PartyMember
    {
        internal string Name;
        internal Texture Portrait;
        internal int Artwork;
        internal int Spirit;
        internal int Level;
        internal int Remaining;
        internal float Experience;
        internal int[] Current;
        internal int[] Maximum;
        internal string Condition;
    }

    internal sealed class Remedy
    {
        internal int Id;
        internal string Name;
        internal int Quantity;
        internal string Effect;
        internal int[] After;
    }
}
