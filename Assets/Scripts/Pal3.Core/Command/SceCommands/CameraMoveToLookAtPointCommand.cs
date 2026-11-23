// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    #if PAL3A
    [SceCommand(188, "相机注视固定坐标，并设置玩家输入")]
    public sealed class CameraMoveToLookAtPointCommand : ICommand
    {
        public CameraMoveToLookAtPointCommand(
            float gameBoxXPosition,
            float gameBoxYPosition,
            float gameBoxZPosition,
            int enableInput)
        {
            GameBoxXPosition = gameBoxXPosition;
            GameBoxYPosition = gameBoxYPosition;
            GameBoxZPosition = gameBoxZPosition;
            EnableInput = enableInput;
        }

        public float GameBoxXPosition { get; }
        public float GameBoxYPosition { get; }
        public float GameBoxZPosition { get; }

        public int EnableInput
        {
            get;
        }
    }
    #endif
}