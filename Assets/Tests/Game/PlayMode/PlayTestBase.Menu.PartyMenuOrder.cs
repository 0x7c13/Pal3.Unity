// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Linq;
    using Core.Contract.Enums;
    using GameSystems.Team;

    public abstract partial class PlayTestBase
    {
        private protected static void ClearTeamMembers(TeamManager teamManager)
        {
            foreach (PlayerActorId member in teamManager.GetActorsInTeam().ToList())
            {
                teamManager.RemoveActor(member);
            }
        }
    }
}
