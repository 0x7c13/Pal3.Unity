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
        internal readonly bool AppraisalRewardsAllowed;
        internal readonly bool SkiRewardsAllowed;
        internal Action<int> AppraisalResult;
        internal Action AppraisalStarted;
        internal Action<string> TaskCompleted;
#if PAL3
        // Returned image ownership transfers to the individual fly screen.
        internal Func<UnityEngine.Texture2D> CaptureFlyBackground;
        internal Action<uint> EncampSeed;
        internal Func<int> EncampNext;
        internal Func<uint> EncampUiMilliseconds;
        internal Func<uint> EncampSeedMilliseconds;
        internal Func<float> EncampActorEmissiveFactor;
#endif
        internal Action<string> PlaySound;
        internal Func<string, IDisposable> LoopSound;
        internal Func<string, IDisposable> Music;

        internal MiniGameContext(IMiniGameEconomy economy, IMiniGameParty party, MiniGameOptions options, bool appraisalRewardsAllowed = true, bool skiRewardsAllowed = true)
        {
            Economy = economy;
            Party = party;
            Options = options.Copy();
            AppraisalRewardsAllowed = appraisalRewardsAllowed;
            SkiRewardsAllowed = skiRewardsAllowed;
            Options.Validate();
        }
    }
}
