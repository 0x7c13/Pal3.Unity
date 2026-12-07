// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using Core.Command;

    public sealed class UIDisplayHeadMessageCommand : ICommand
    {
        public UIDisplayHeadMessageCommand(string text)
        {
            Text = text;
        }

        public string Text
        {
            get;
        }
    }
}
