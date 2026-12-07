// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using global::Pal3.Battle;

    internal sealed partial class TitleAchievementManager
    {
        internal BattleTitleProgressBinding PrepareBattle(Action<int, int> preserveAward) => new(this, preserveAward);

        internal bool PublishPreparedBattle(long generation, long revision, TitleAchievementProgress progress)
        {
            if (_generation != generation || _revision != revision)
                return false;
            _progress = progress.Copy();
            _revision++;
            return true;
        }

        internal int ApplyBattleSignal(TitleAchievementProgress progress, BattleProgressSignal signal)
        {
            switch (signal.Kind)
            {
                case BattleProgressSignalKind.IncrementCounter:
                    return Rules.Increment(progress, signal.Index);
                case BattleProgressSignalKind.ResetCounter:
                    TitleAchievementRules.ResetCounter(progress, signal.Index);
                    return 0;
                case BattleProgressSignalKind.CombinedAttack:
                    return TitleAchievementRules.RecordCombinedAttack(progress, signal.Index);
                default:
                    throw new ArgumentOutOfRangeException(nameof(signal));
            }
        }

        internal int RecordBattleSignal(BattleProgressSignal signal)
        {
            int item = ApplyBattleSignal(_progress, signal);
            _revision++;
            return item;
        }
    }
}
#endif
