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
        private WishPoolObject _wishPool;
        private IGameEntity _wishPlayer;
        private WishPoolPresentation _wishPresentation;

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
            if (_state.WishPoolMoney >= WishRewardThreshold)
            {
                if (_wishPresentation == null && _wishPool != null && _wishPlayer != null)
                    _wishPresentation = new WishPoolPresentation(_resources, _wishPool.GetGameEntity(), _wishPlayer);
                _menu().RenderWishPoolChoices(null,
                    new[] { ("速增加 2", (Action)(() => ClaimWishReward(ActorAttributeType.Speed))),
                        (_menu().T("运增加 2", "運增加 2"), (Action)(() => ClaimWishReward(ActorAttributeType.Luck))) });
                return;
            }
            _menu().RenderWishPoolChoices(() => _menu().CloseServiceMenu(), new[] { 1, 10, 100 }.Select(amount =>
                ($"投入 {amount} 文", (Action)(() => DonateToWishPool(amount)))).Append(
                    ("不投", (Action)(() => _menu().CloseServiceMenu()))));
        }

        private void DonateToWishPool(int amount)
        {
            if (_state.WishPoolMoney >= WishRewardThreshold || _state.WishPoolRewardClaimed)
                return;
            var menu = _menu();
            if (!TryDonateWishPool(_state, _inventory, amount, UnityEngine.Random.Range(0, 100), out int item))
            {
                string message = _inventory.GetTotalMoney() < amount
                    ? menu.T("金钱不足。", "金錢不足。")
                    : menu.T("奖励物品持有已达上限，本次未扣钱，许愿池金额不变。", "獎勵物品持有已達上限，本次未扣錢，許願池金額不變。");
                menu.CloseServiceMenu();
                Pal3.Instance.Execute(new UIDisplayNoteCommand(message));
                return;
            }
            Pal3.Instance.Execute(new PlaySfxCommand("wb021", 1));
            if (_state.WishPoolMoney >= WishRewardThreshold)
            {
                ShowWishPool();
                return;
            }
            // The native investigation ends after one ordinary donation.
            // Only the threshold donation keeps its choice dialog for the permanent reward.
            menu.CloseServiceMenu();
            if (item == 0)
                Pal3.Instance.Execute(new UIDisplayNoteCommand(menu.T("什么也没有得到。", "什麼也沒有得到。")));
            else
                _inventory.NotifyItemGranted(item, 1);
        }
    }
}
#endif
