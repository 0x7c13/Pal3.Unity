// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(191, "解除外传原版位置锁定兼容状态")]
    public sealed class CameraUnlockLegacyPositionCommand : ICommand
    {
        public CameraUnlockLegacyPositionCommand()
        {
        }
    }
}
#endif
