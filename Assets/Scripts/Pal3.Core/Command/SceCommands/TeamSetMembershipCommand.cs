// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(44, "设置主角队伍成员状态，等同202")]
    public sealed class TeamSetMembershipCommand : ICommand
    {
        public TeamSetMembershipCommand(int actorId, int isIn)
        {
            ActorId = actorId;
            IsIn = isIn;
        }

        [SceActorId]
        public int ActorId
        {
            get; set;
        }

        public int IsIn
        {
            get;
        }
    }
}
