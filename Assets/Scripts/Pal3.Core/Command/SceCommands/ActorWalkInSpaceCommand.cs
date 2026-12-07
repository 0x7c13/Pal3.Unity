// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(213, "角色忽略导航在空间中行走至指定坐标")]
    public sealed class ActorWalkInSpaceCommand : ICommand
    {
        public ActorWalkInSpaceCommand(int actorId, float gameBoxXPosition, float gameBoxYPosition, float gameBoxZPosition)
        {
            ActorId = actorId;
            GameBoxXPosition = gameBoxXPosition;
            GameBoxYPosition = gameBoxYPosition;
            GameBoxZPosition = gameBoxZPosition;
        }

        [SceActorId]
        public int ActorId
        {
            get; set;
        }

        public float GameBoxXPosition
        {
            get;
        }

        public float GameBoxYPosition
        {
            get;
        }

        public float GameBoxZPosition
        {
            get;
        }
    }
}
