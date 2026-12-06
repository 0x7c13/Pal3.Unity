// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Team
{
    using System;

    public sealed partial class PlayerProgressManager
    {
        internal void AwardPal3RareChestExperience(int actor, int experience)
        {
            ActorProgress progress = Get(actor);
            progress.Experience = (int)Math.Min(int.MaxValue, (long)progress.Experience + Math.Max(0, experience));
        }
    }
}
#endif
