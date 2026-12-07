// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(139, "设置高度平面雾，参数：高度、红、绿、蓝")]
    public sealed class SceneEnablePlaneFogCommand : ICommand
    {
        public SceneEnablePlaneFogCommand(float height, int red, int green, int blue)
        {
            Height = height;
            Red = red;
            Green = green;
            Blue = blue;
        }

        public float Height
        {
            get;
        }

        public int Red
        {
            get;
        }

        public int Green
        {
            get;
        }

        public int Blue
        {
            get;
        }
    }
}
