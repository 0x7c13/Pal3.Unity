// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;

    // Cross-encounter memory has no instance IDs or previous encounter's targets.
    [Serializable]
    public sealed class BattleRepeatCommand
    {
        public int ActorIdentity;
        public int Kind;
        public int AbilityId;

        public bool IsValid() => ActorIdentity is >= 0 and < 5 &&
            (Kind is 0x103 or 0x109 or 0x10b ? AbilityId == 0 :
                Kind is 0x104 or 0x105 or 0x106 or 0x10f && AbilityId > 0);

        public BattleRepeatCommand Copy() => (BattleRepeatCommand)MemberwiseClone();
    }
}
