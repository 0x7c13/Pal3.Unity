// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(84, "主角强制换剑：0魔剑，1镇妖剑，原武器放回背包")]
    public sealed class ActorEquipStorySwordCommand : ICommand
    {
        public ActorEquipStorySwordCommand(int mode)
        {
            Mode = mode;
        }

        public int Mode
        {
            get;
        }
    }
}
