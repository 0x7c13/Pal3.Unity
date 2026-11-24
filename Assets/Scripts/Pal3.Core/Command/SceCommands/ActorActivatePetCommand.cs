// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(165, "设置桃子是否可见")]
    public sealed class ActorActivatePetCommand : ICommand
    {
        public ActorActivatePetCommand(int active)
        {
            Active = active;
        }

        public int Active
        {
            get;
        }
    }
}
#endif
