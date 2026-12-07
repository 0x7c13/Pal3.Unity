// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(151, "开关雨效果")]
    public sealed class SceneEnableRainCommand : ICommand
    {
        public SceneEnableRainCommand(int enable)
        {
            Enable = enable;
        }

        public int Enable
        {
            get;
        }
    }
}
