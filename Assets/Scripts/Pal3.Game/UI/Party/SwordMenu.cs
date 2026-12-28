// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.UI.Party
{
    using System;
    using System.Collections.Generic;
    using Core.Contract.Enums;

    internal sealed class SwordMenu
    {
        internal int AttackBonus;
        internal uint ChargeCoefficient;
        internal int ElementIndex;
        internal string SkillName;
        internal int LongjingshiCount;
        internal bool HasSword;
        internal bool FacesKnown;
        internal int PurifiedFaces;
        internal bool SwordSkillEnabled;
        internal bool CanOpenFlight;
        internal bool FlightRestrictedByScene;
        internal Func<Dictionary<int, int>, SwordOffering[]> Offerings;
        internal Func<int, IReadOnlyDictionary<int, int>, (int Attack, uint Charge, string Skill)> Preview;
        internal Func<int, IReadOnlyDictionary<int, int>, bool> Purify;
        internal Action OpenFlight;
        internal Action OpenCrafting;
    }

    internal sealed class SwordOffering
    {
        internal int ItemId;
        internal string Name;
        internal ItemType Type;
        internal int Price;
        internal int AncientValue;
        internal int Owned;
        internal int Selected;
    }
}
#endif
