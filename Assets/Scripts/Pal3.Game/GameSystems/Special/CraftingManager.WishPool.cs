// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using Core.Contract.Enums;
    using Scene.SceneObjects;

    internal sealed partial class CraftingManager
    {
        private const int WishRewardThreshold = 5000;

        internal static int WishPoolAward(int donation, int roll)
        {
            int threshold = donation switch
            {
                1 => 90,
                10 => 75,
                100 => 25,
                _ => throw new ArgumentOutOfRangeException(nameof(donation))
            };
            if (roll is < 0 or >= 100)
                throw new ArgumentOutOfRangeException(nameof(roll));
            int[] awards = { 6205, 6201, 6207, 6101, 6102, 6203 };
            return roll > threshold ? awards[roll % awards.Length] : 0;
        }

        internal bool WishPoolRewardClaimed => _state.WishPoolRewardClaimed;

        internal static bool TryDonateWishPool(SpecialGameplayState state, Inventory.InventoryManager inventory,
            int amount, int roll, out int award)
        {
            award = WishPoolAward(amount, roll);
            if (state.WishPoolRewardClaimed || state.WishPoolMoney >= WishRewardThreshold)
                return false;
            int total = state.WishPoolMoney + amount;
            if (total >= WishRewardThreshold)
                award = 0;
            var changes = new System.Collections.Generic.Dictionary<int, long>();
            if (award != 0)
                changes.Add(award, 1);
            if (!inventory.TryApplyInventoryChanges(changes, -amount))
                return false;
            state.WishPoolMoney = total;
            return true;
        }

        private void ClaimWishReward(ActorAttributeType attribute)
        {
            if (_state.WishPoolMoney < WishRewardThreshold || _state.WishPoolRewardClaimed)
                return;
            _actors.AddPermanentAttribute(0, (int)attribute, 2);
            _state.WishPoolRewardClaimed = true;
            WishPoolObject pool = _wishPool;
            _menu().CloseServiceMenu();
            if (pool?.IsActivated == true)
                pool.ChangeAndSaveActivationState(false);
        }
    }
}
#endif
