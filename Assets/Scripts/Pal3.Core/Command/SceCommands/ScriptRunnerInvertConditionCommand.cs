// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.Command.SceCommands
{
    [SceCommand(18, "取反当前脚本条件寄存器")]
    public sealed class ScriptRunnerInvertConditionCommand : ICommand
    {
        public ScriptRunnerInvertConditionCommand()
        {
        }
    }
}
