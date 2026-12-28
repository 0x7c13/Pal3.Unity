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
        // Keep the exact native float only when the practice count cannot reproduce it.
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public Dictionary<int, Dictionary<int, float>> MedicineRateOverrides;

        internal float MedicineRate(int actor, int product)
        {
            if (MedicineRateOverrides != null && MedicineRateOverrides.TryGetValue(actor, out var rates) &&
                rates.TryGetValue(product, out float rate))
                return rate;

            return RateFromPractice(actor, product);
        }

        private float RateFromPractice(int actor, int product)
        {
            int practice = Compose.GetValueOrDefault(actor)?.GetValueOrDefault(product) ?? 0;
            int basis = CraftingRules.SuccessChance(actor, product, 0);
            // Legacy saves have integer practice only. Keep their 100% ceiling.
            if (practice + basis >= 100)
                return 1f;

            float rate = basis / 100f;
            for (int i = 0; i < practice; i++)
                rate += 0.01f;
            return rate;
        }

        internal void SetMedicineRate(int actor, int product, float rate)
        {
            if (rate == RateFromPractice(actor, product))
            {
                ClearMedicineRate(actor, product);
                return;
            }

            MedicineRateOverrides ??= new();
            if (!MedicineRateOverrides.TryGetValue(actor, out var rates))
                MedicineRateOverrides[actor] = rates = new Dictionary<int, float>();
            rates[product] = rate;
        }

        internal void ClearMedicineRate(int actor, int product)
        {
            if (MedicineRateOverrides == null || !MedicineRateOverrides.TryGetValue(actor, out var rates))
                return;

            rates.Remove(product);
            if (rates.Count == 0)
                MedicineRateOverrides.Remove(actor);
            if (MedicineRateOverrides.Count == 0)
                MedicineRateOverrides = null;
        }

        public StarForestState StarForest = new();

        public int WishPoolMoney;
        public bool WishPoolRewardClaimed;
        public bool SwordSkillEnabled;
#endif
        public bool SwordPurifyingEnabled;
#if PAL3
        public int PurifiedFaces;

        // For completed elements only, retain the original three flags (yin, yang, complete).
        // Zero means the order is unknown, as in earlier saves. PurifiedFaces drives gameplay.
        [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
        public int SwordCompletionHistory;

        internal void RestoreSwordElement(int element, int sides, bool complete)
        {
            int effective = complete ? 3 : sides;
            int history = effective == 3 ? sides | (complete ? 4 : 0) : 0;
            int shift = element * 2;
            PurifiedFaces = (PurifiedFaces & ~(3 << shift)) | (effective << shift);
            shift = element * 3;
            SwordCompletionHistory = (SwordCompletionHistory & ~(7 << shift)) | (history << shift);
        }

        internal void SetSwordFace(int face, bool purified)
        {
            int element = face / 2;
            int sides = (PurifiedFaces >> (element * 2)) & 3;
            int mask = 1 << (face % 2);
            if (((sides & mask) != 0) == purified)
                return;

            // A second purification sets the complete flag without replacing the first side.
            if (purified && sides != 0)
                RestoreSwordElement(element, sides, true);
            else
                RestoreSwordElement(element, purified ? mask : sides & ~mask, false);
        }

        private bool HasValidSwordHistory()
        {
            if (SwordCompletionHistory is < 0 or > 0x7FFF)
                return false;

            for (int element = 0; element < 5; element++)
            {
                int history = (SwordCompletionHistory >> (element * 3)) & 7;
                if (history != 0 && (history < 3 || ((PurifiedFaces >> (element * 2)) & 3) != 3))
                    return false;
            }
            return true;
        }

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
            MedicineRateOverrides = MedicineRateOverrides?.ToDictionary(pair => pair.Key,
                pair => new Dictionary<int, float>(pair.Value)),
            StarForest = StarForest.Copy(),
            WishPoolMoney = WishPoolMoney,
            WishPoolRewardClaimed = WishPoolRewardClaimed,
            SwordSkillEnabled = SwordSkillEnabled,
            PurifiedFaces = PurifiedFaces,
            SwordCompletionHistory = SwordCompletionHistory,
            SwordFacesKnown = SwordFacesKnown,
#endif
        };

        internal bool IsValid() => Compose != null && Compose.All(actor =>
            actor.Key is >= 0 and < 5 && actor.Value != null &&
#if PAL3
            // Six is the learning limit. Edited archives can contain all eight native recipes.
            actor.Value.Count <= CraftingRules.MedicineIds.Length &&
#elif PAL3A
            actor.Value.Count <= 6 &&
#endif
            actor.Value.All(recipe => CraftingRules.MedicineIds.Contains(recipe.Key) && recipe.Value is >= 0 and <= 100))
#if PAL3
            && (MedicineRateOverrides == null || MedicineRateOverrides.All(actor =>
                actor.Key is >= 0 and < 5 && actor.Value != null &&
                actor.Value.All(rate => CraftingRules.MedicineIds.Contains(rate.Key) && rate.Value is >= 0f and <= 1f)))
            && StarForest != null && StarForest.IsValid()
            && PurifiedFaces is >= 0 and <= 1023 && HasValidSwordHistory()
            && WishPoolMoney is >= 0 and <= 5099
            && (!WishPoolRewardClaimed || WishPoolMoney >= 5000)
#elif PAL3A
            && KnownBlueprints != null && KnownBlueprints.All(id => id is >= 6301 and <= 6340) &&
            CraftedBlueprints != null && CraftedBlueprints.IsSubsetOf(KnownBlueprints)
#endif
            ;
    }
}
