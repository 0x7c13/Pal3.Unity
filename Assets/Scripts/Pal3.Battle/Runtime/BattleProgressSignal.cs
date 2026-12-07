// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    public enum BattleProgressSignalKind
    {
        IncrementCounter,
        ResetCounter,
        CombinedAttack,
    }

    public readonly struct BattleProgressSignal
    {
        public BattleProgressSignalKind Kind
        {
            get;
        }

        public int Index
        {
            get;
        }

        public long Sequence
        {
            get;
        }

        internal BattleProgressSignal(BattleProgressSignalKind kind, int index, long sequence)
        {
            Kind = kind;
            Index = index;
            Sequence = sequence;
        }
    }

    public readonly struct BattleProgressAward
    {
        public long Sequence
        {
            get;
        }

        public int ItemId
        {
            get;
        }

        public int ActualCount
        {
            get;
        }

        public BattleProgressAward(long sequence, int itemId, int actualCount)
        {
            Sequence = sequence;
            ItemId = itemId;
            ActualCount = actualCount;
        }
    }
}
