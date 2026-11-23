// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    #if PAL3A
    [SceCommand(189, "相机恢复注视主角，并设置玩家输入")]
    public sealed class CameraMoveToDefaultLookAtPointCommand : ICommand
    {
        public CameraMoveToDefaultLookAtPointCommand(int enableInput)
        {
            EnableInput = enableInput;
        }

        public int EnableInput
        {
            get;
        }
    }
    #endif
}