// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.MiniGames
{
    using System;
    using global::Pal3.MiniGames;

    internal sealed class MiniGameContext
    {
        internal readonly IMiniGameEconomy Economy;
        internal readonly IMiniGameParty Party;
        internal readonly MiniGameOptions Options;
        internal Action<int> AppraisalResult;
        internal Action AppraisalStarted;
        internal Action<string> TaskCompleted;

        internal MiniGameContext(IMiniGameEconomy economy, IMiniGameParty party, MiniGameOptions options)
        {
            Economy = economy;
            Party = party;
            Options = options.Copy();
            Options.Validate();
        }
    }
}
