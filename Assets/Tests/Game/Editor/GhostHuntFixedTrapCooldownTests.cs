// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;

    public sealed class GhostHuntFixedTrapCooldownTests
    {
        [Test]
        public void InitialAndRetriedFixedTrapIsReadyAtZeroClock()
        {
            Assert.That(GhostHuntRound.IsFixedTrapReady(0d, GhostHuntRound.FixedTrapReadyTimestamp), Is.True);
            Assert.That(GhostHuntRound.IsFixedTrapReady(0.05d, GhostHuntRound.FixedTrapReadyTimestamp), Is.True);
            Assert.That(GhostHuntRound.IsFixedTrapReady(9.99d, GhostHuntRound.FixedTrapReadyTimestamp), Is.True);
            Assert.That(GhostHuntRound.IsFixedTrapReady(25d, GhostHuntRound.FixedTrapReadyTimestamp), Is.True);
        }

        [Test]
        public void CompletedFixedTrapRetainsTenSecondCooldownIncludingZeroClockCompletion()
        {
            Assert.That(GhostHuntRound.IsFixedTrapReady(0d, 0f), Is.False);
            Assert.That(GhostHuntRound.IsFixedTrapReady(9.999d, 0f), Is.False);
            Assert.That(GhostHuntRound.IsFixedTrapReady(10d, 0f), Is.True);

            Assert.That(GhostHuntRound.IsFixedTrapReady(4.2d, 4.2f), Is.False);
            Assert.That(GhostHuntRound.IsFixedTrapReady(14.1d, 4.2f), Is.False);
            Assert.That(GhostHuntRound.IsFixedTrapReady(14.25d, 4.2f), Is.True);
        }
    }
}
#endif
