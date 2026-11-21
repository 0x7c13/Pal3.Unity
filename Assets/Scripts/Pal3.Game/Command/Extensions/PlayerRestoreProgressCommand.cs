// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using Core.Command;

    [AvailableInConsole]
    public sealed class PlayerRestoreProgressCommand : ICommand
    {
        public PlayerRestoreProgressCommand(int actorId, string state)
        {
            ActorId = actorId;
            State = state;
        }

        public int ActorId
        {
            get;
        }

        public string State
        {
            get;
        }
    }
}
