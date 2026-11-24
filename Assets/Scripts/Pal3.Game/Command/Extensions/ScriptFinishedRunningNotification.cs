// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Command.Extensions
{
    using Core.Command;
    using Script;

    public sealed class ScriptFinishedRunningNotification : ICommand
    {
        public ScriptFinishedRunningNotification(uint scriptId, PalScriptType scriptType, bool isCanceled = false, PalScriptRunner runner = null)
        {
            ScriptId = scriptId;
            ScriptType = scriptType;
            IsCanceled = isCanceled;
            Runner = runner;
        }

        public uint ScriptId { get; }
        public PalScriptType ScriptType { get; }

        internal PalScriptRunner Runner
        {
            get;
        }

        internal bool Matches(PalScriptRunner runner) => runner != null &&
            (Runner != null ? ReferenceEquals(Runner, runner) : runner.ScriptId == ScriptId && runner.ScriptType == ScriptType);

        public bool IsCanceled
        {
            get;
        }
    }
}
