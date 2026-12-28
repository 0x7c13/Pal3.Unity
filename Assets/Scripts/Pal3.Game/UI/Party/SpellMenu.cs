// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;

    internal enum SpellGroup
    {
        All, Water, Fire, Thunder, Wind, Earth, Dual, Technique
    }

    internal sealed class SpellMenu
    {
        internal Func<List<Spell>> Read;
        internal Func<Spell, int?, (bool Success, string Notice, bool Growth)> Cast;
        internal Action<int?, SpellGroup, bool> Craft;
    }

    internal sealed class Spell
    {
        internal int Id;
        internal string Name;
        internal SpellGroup Group;
        internal string Elements;
        internal string Range;
        internal string Cost;
        internal string ExtraCost;
        internal string Description;
        internal string Effect;
        internal string Training;
        internal int Rank;
        internal int Uses;
        internal int Remaining;
        internal float Progress;
        internal bool Single;
        internal bool Affordable;
        internal string Status;
        internal (string Gain, int Hp, int Mp, bool Eligible)[] Targets;

        internal bool Field => Targets != null;
        internal bool Usable => Field && Affordable && Array.Exists(Targets, t => t.Eligible);
    }
}
