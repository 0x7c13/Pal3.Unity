// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine.Scripting;

    [Preserve]
    internal sealed class SpecialGameplayState
    {
        public bool JusticeBookEnabled;
        public Dictionary<int, Dictionary<int, int>> Compose = new();
#if PAL3A
        public HashSet<int> KnownBlueprints = new();
        public HashSet<int> CraftedBlueprints = new();
#endif
#if PAL3
        public StarForestState StarForest = new();

        public int WishPoolMoney;
        public bool WishPoolRewardClaimed;
        public bool SwordSkillEnabled;
#endif
        public bool SwordPurifyingEnabled;
#if PAL3
        public int PurifiedFaces;
        public bool SwordFacesKnown = true;
#endif

        internal SpecialGameplayState Copy() => new()
        {
            JusticeBookEnabled = JusticeBookEnabled,
            Compose = Compose.ToDictionary(actor => actor.Key, actor => new Dictionary<int, int>(actor.Value)),
#if PAL3A
            KnownBlueprints = new HashSet<int>(KnownBlueprints),
            CraftedBlueprints = new HashSet<int>(CraftedBlueprints),
#endif
            SwordPurifyingEnabled = SwordPurifyingEnabled,
#if PAL3
            StarForest = StarForest.Copy(),
            WishPoolMoney = WishPoolMoney,
            WishPoolRewardClaimed = WishPoolRewardClaimed,
            SwordSkillEnabled = SwordSkillEnabled,
            PurifiedFaces = PurifiedFaces,
            SwordFacesKnown = SwordFacesKnown,
#endif
        };

        internal bool IsValid() => Compose != null && Compose.All(actor =>
            actor.Key is >= 0 and < 5 && actor.Value != null && actor.Value.Count <= 6 &&
            actor.Value.All(recipe => CraftingRules.MedicineIds.Contains(recipe.Key) && recipe.Value is >= 0 and <= 100))
#if PAL3
            && StarForest != null && StarForest.IsValid()
            && PurifiedFaces is >= 0 and <= 1023 && WishPoolMoney is >= 0 and <= 5099
            && (!WishPoolRewardClaimed || WishPoolMoney >= 5000)
#elif PAL3A
            && KnownBlueprints != null && KnownBlueprints.All(id => id is >= 6301 and <= 6340) &&
            CraftedBlueprints != null && CraftedBlueprints.IsSubsetOf(KnownBlueprints)
#endif
            ;
    }
}
