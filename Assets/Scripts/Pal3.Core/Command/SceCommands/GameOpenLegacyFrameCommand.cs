// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(171, "外传遗留窗口16入口（原版无窗口实现）")]
    public sealed class GameOpenLegacyFrameCommand : ICommand
    {
        public GameOpenLegacyFrameCommand(int argument)
        {
            Argument = argument;
        }

        public int Argument
        {
            get;
        }
    }
}
#endif
