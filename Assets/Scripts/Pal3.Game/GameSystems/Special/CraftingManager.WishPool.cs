// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Scene.SceneObjects;

    internal sealed partial class CraftingManager
    {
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

        private WishPoolObject _wishPool;
        private IGameEntity _wishPlayer;
        private WishPoolPresentation _wishPresentation;

        internal bool WishPoolRewardClaimed => _state.WishPoolRewardClaimed;

        internal static bool TryDonateWishPool(SpecialGameplayState state, Inventory.InventoryManager inventory,
            int amount, int roll, out int award)
        {
            award = WishPoolAward(amount, roll);
            if (state.WishPoolRewardClaimed || state.WishPoolMoney >= 5000)
                return false;
            int total = state.WishPoolMoney + amount;
            if (total >= 5000)
                award = 0;
            var changes = new System.Collections.Generic.Dictionary<int, long>();
            if (award != 0)
                changes.Add(award, 1);
            if (!inventory.TryApplyInventoryChanges(changes, -amount))
                return false;
            state.WishPoolMoney = total;
            return true;
        }

        internal void OpenWishPool(WishPoolObject pool = null, IGameEntity player = null)
        {
            if (_state.WishPoolRewardClaimed)
                return;
            _menu().TryOpenServiceMenu(() =>
            {
                _wishPool = pool;
                _wishPlayer = player;
                ShowWishPool();
            }, waitForScript: false, onClosed: ClearWishPresentation);
        }

        private void ClearWishPresentation()
        {
            _wishPresentation?.Dispose();
            _wishPresentation = null;
            _wishPool = null;
            _wishPlayer = null;
        }

        private void ShowWishPool()
        {
            if (_state.WishPoolMoney >= 5000)
            {
                if (_wishPresentation == null && _wishPool != null && _wishPlayer != null)
                    _wishPresentation = new WishPoolPresentation(_resources, _wishPool.GetGameEntity(), _wishPlayer);
                _menu().RenderWishPoolChoices(null,
                    new[] { ("速增加 2", (Action)(() => ClaimWishReward(ActorAttributeType.Speed))),
                        ("运增加 2", (Action)(() => ClaimWishReward(ActorAttributeType.Luck))) });
                return;
            }
            _menu().RenderWishPoolChoices(() => _menu().CloseServiceMenu(), new[] { 1, 10, 100 }.Select(amount =>
                ($"投入 {amount} 文", (Action)(() => DonateToWishPool(amount)))).Append(
                    ("不投", (Action)(() => _menu().CloseServiceMenu()))));
        }

        private void DonateToWishPool(int amount)
        {
            if (_state.WishPoolMoney >= 5000 || _state.WishPoolRewardClaimed)
                return;
            if (!TryDonateWishPool(_state, _inventory, amount, UnityEngine.Random.Range(0, 100), out int item))
            {
                string message = _inventory.GetTotalMoney() < amount ? "金钱不足。" : "奖励物品持有已达上限，本次未扣钱，许愿池金额不变。";
                _menu().CloseServiceMenu();
                Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
                return;
            }
            Pal3.Instance.Execute(new PlaySfxCommand("wb021", 1));
            if (_state.WishPoolMoney >= 5000)
            {
                ShowWishPool();
                return;
            }
            // The native investigation ends after one ordinary donation.
            // Only the threshold donation keeps its choice dialog for the permanent reward.
            _menu().CloseServiceMenu();
            if (item == 0)
                Pal3.Instance.Execute(new UIDisplayNoteCommand("什么也没有得到。"));
            else
                _inventory.NotifyItemGranted(item, 1);
        }

        private void ClaimWishReward(ActorAttributeType attribute)
        {
            if (_state.WishPoolMoney < 5000 || _state.WishPoolRewardClaimed)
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
