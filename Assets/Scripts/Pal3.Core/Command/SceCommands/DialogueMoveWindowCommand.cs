// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(60, "设置对话窗口位置，参数：原版界面X、Y")]
    public sealed class DialogueMoveWindowCommand : ICommand
    {
        public DialogueMoveWindowCommand(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X
        {
            get;
        }

        public int Y
        {
            get;
        }
    }
}
