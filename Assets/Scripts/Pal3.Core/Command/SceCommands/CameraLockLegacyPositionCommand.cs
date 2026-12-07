// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(190, "开启外传原版位置锁定兼容状态")]
    public sealed class CameraLockLegacyPositionCommand : ICommand
    {
        public CameraLockLegacyPositionCommand(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public float X
        {
            get;
        }

        public float Y
        {
            get;
        }

        public float Z
        {
            get;
        }
    }
}
#endif
