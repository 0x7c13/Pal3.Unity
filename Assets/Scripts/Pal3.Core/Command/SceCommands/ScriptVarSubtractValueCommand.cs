// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(15, "变量减去给定值")]
    public sealed class ScriptVarSubtractValueCommand : ICommand
    {
        public ScriptVarSubtractValueCommand(ushort variable, int value)
        {
            Variable = variable;
            Value = value;
        }

        [SceUserVariable]
        public ushort Variable
        {
            get;
        }

        public int Value
        {
            get;
        }
    }
}
