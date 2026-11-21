// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.GameSystems.MiniGames
{
    using System;
    using Command;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using GameSystems.Inventory;
    using Script;

    public sealed class AppraisalsMiniGame : IDisposable,
        ICommandExecutor<MiniGameStartAppraisalsCommand>
    {
        private const int AppraisalFinished = 10300;
        // Reserved by the remake and persisted with the global script variables.
        private const ushort RewardsGranted = 0xFFFE;

        private static readonly (int ItemId, ushort Exchanged)[] Rewards =
        {
            (6301, 32797), (6302, 32790), (6303, 32785), (6304, 32805), (6305, 32786)
        };

        private readonly InventoryManager _inventory;
        private readonly IUserVariableStore<ushort, int> _variables;

        public AppraisalsMiniGame(InventoryManager inventory, IUserVariableStore<ushort, int> variables)
        {
            _inventory = inventory;
            _variables = variables;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public bool GetResult()
        {
            return true;
        }

        public void Execute(MiniGameStartAppraisalsCommand command)
        {
            GrantSkippedRewards(_inventory, _variables);
            Pal3.Instance.Execute(new UIDisplayNoteCommand("鉴宝小游戏暂未实现，现已跳过"));
        }

        internal static void RestoreSkippedRewards(InventoryManager inventory, IUserVariableStore<ushort, int> variables)
        {
            if (variables.Get(ScriptConstants.MainStoryVariableId) >= AppraisalFinished)
                GrantSkippedRewards(inventory, variables);
        }

        private static void GrantSkippedRewards(InventoryManager inventory, IUserVariableStore<ushort, int> variables)
        {
            if (variables.Get(RewardsGranted) != 0)
                return;

            foreach ((int itemId, ushort exchanged) in Rewards)
            {
                if (variables.Get(exchanged) == 0 && !inventory.HaveItem(itemId))
                    inventory.TryAdd(itemId, 1);
            }

            variables.Set(RewardsGranted, 1);
        }
    }
}

#endif
