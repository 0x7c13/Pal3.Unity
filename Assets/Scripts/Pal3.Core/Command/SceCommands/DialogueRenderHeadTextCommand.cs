// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(64, "头部字幕并等待，参数：字幕位置、文本")]
    public sealed class DialogueRenderHeadTextCommand : ICommand
    {
        public DialogueRenderHeadTextCommand(int slot, string text)
        {
            Slot = slot;
            Text = text;
        }

        public int Slot
        {
            get;
        }

        public string Text
        {
            get;
        }
    }
}
