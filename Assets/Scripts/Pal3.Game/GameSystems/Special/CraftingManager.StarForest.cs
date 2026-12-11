// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using Command.Extensions;
    using Core.Command.SceCommands;

    internal sealed partial class CraftingManager
    {
        private Dictionary<string, string> _starLanguage;

        internal bool IsStarCompleted(int index) => _state.StarForest.Completed[index];

        internal string StarDialogue(int index, bool caught)
        {
            bool experienced = _state.StarForest.Captures[index] >= StarForestState.Threshold(index);
            string key = (415 + index) + "_" + (caught ? experienced ? 4 : 2 : experienced ? 1 : 3);
            if (_starLanguage == null)
            {
                _starLanguage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in _resources.ReadBaseDataText(@"datascript\lang.txt").Split('\n'))
                {
                    int separator = line.IndexOf('$');
                    int end = line.IndexOf('&', separator + 1);
                    if (separator > 0 && end > separator && !line.TrimStart().StartsWith(";", StringComparison.Ordinal))
                        _starLanguage[line[..separator].Trim()] = line[(separator + 1)..end].Trim();
                }
            }
            return _starLanguage.TryGetValue(key, out string text) ? text : key;
        }

        internal bool CatchStar(int index, int player)
        {
            StarForestState state = _state.StarForest;
            if (state.Completed[index])
                return false;
            var reward = state.Reward(index);
            if (reward.Item != 0)
            {
                int item = reward.Item;
                if (!_inventory.TryAdd(item, 1))
                    return false;
                Pal3.Instance.Execute(new UIDisplayHeadMessageCommand($"获得 {_items[item].Name} ×1"));
            }
            else if (reward.Experience > 0)
            {
                _actors.AwardPal3RareChestExperience(player, reward.Experience);
                Pal3.Instance.Execute(new UIDisplayHeadMessageCommand($"获得经验 {reward.Experience}"));
            }
            else
            {
                _inventory.Execute(new InventoryAddMoneyCommand(reward.Money));
            }
            state.CommitCapture(index);
            return true;
        }
    }
}
#endif
