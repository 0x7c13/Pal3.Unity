// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using Core.Command;
    using Script.Waiter;

    public sealed class ScriptRunnerAddWaiterRequest : ICommand
    {
        public ScriptRunnerAddWaiterRequest(IScriptRunnerWaiter waiter, bool interruptsGroup = false)
        {
            Waiter = waiter;
            InterruptsGroup = interruptsGroup;
        }

        public IScriptRunnerWaiter Waiter { get; }

        public bool InterruptsGroup
        {
            get;
        }
    }
}