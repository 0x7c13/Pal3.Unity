// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Special
{
    using UnityEngine.Scripting;

    [Preserve]
    internal sealed class TitleAchievementProgress
    {
        // Native storage includes the padding/reserved bits. Retain them on
        // import rather than reconstructing progress from the title items.
        public ulong MainFlags;
        public uint CombinedAttackFlags;
        public int[] Counters = new int[28];
        public int LatestTitleIndex;
        public byte GoldenStatue;

        internal bool IsValid() => Counters is { Length: 28 } && LatestTitleIndex is >= 0 and < 48;

        internal TitleAchievementProgress Copy() => new()
        {
            MainFlags = MainFlags,
            CombinedAttackFlags = CombinedAttackFlags,
            Counters = (int[])Counters?.Clone(),
            LatestTitleIndex = LatestTitleIndex,
            GoldenStatue = GoldenStatue,
        };
    }
}
#endif
