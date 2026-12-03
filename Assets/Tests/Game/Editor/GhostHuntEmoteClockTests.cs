// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using MiniGames;
    using NUnit.Framework;

    public sealed class GhostHuntEmoteClockTests
    {
        [TestCase(1)]
        [TestCase(6)]
        [TestCase(17)]
        public void ResetClearsPartialFramesLoopsAndStoredPast(int callbacks)
        {
            var clock = new GhostHuntEmoteClock();
            for (int i = 0; i < callbacks; i++)
                clock.Advance(1f);
            clock.Advance(.1f);
            Assert.That(Bits(clock.Past), Is.EqualTo(0x3dcccccd));
            clock.Reset();
            State(clock, 0, 0, 0);
            clock.Advance(0f);
            State(clock, 0, 0, 0);
        }

        [Test]
        public void Binary32FifthAdvancesButItsPredecessorDoesNot()
        {
            var predecessor = new GhostHuntEmoteClock();
            predecessor.Advance(Single(0x3e4ccccc));
            State(predecessor, 0, 0, 0x3e4ccccc);

            var fifth = new GhostHuntEmoteClock();
            fifth.Advance(.2f);
            State(fifth, 1, 0, 0);
        }

        [Test]
        public void RoundedStoredPastCannotReplaceTheRetainedSumComparison()
        {
            var clock = new GhostHuntEmoteClock();
            clock.Advance(.19999998807907104f);
            State(clock, 0, 0, 0x3e4ccccc);
            // Exact binary32-input sum is below1/5, while its stored Single
            // rounds to3E4CCCCD. Comparing reloaded Past would advance too soon.
            clock.Advance(1e-8f);
            State(clock, 0, 0, 0x3e4ccccd);
            // This callback now really starts with that rounded Past>1/5.
            clock.Advance(0f);
            State(clock, 1, 0, 0);
        }

        [Test]
        public void ALongCallbackAdvancesOnlyOnceAndDiscardsItsOvershoot()
        {
            var clock = new GhostHuntEmoteClock();
            clock.Advance(4f);
            State(clock, 1, 0, 0);
            clock.Advance(0f);
            State(clock, 1, 0, 0);
            clock.Advance(Single(0x3e4ccccc));
            State(clock, 1, 0, 0x3e4ccccc);
        }

        [Test]
        public void EighteenCallbacksWrapSixFramesThreeTimesAndClampTheLastFrame()
        {
            // Original six-frame wrap, checked at every callback; a fixed3.6s
            // lifetime or catch-up animator cannot satisfy this sequence.
            int[] frames = { 1, 2, 3, 4, 5, 0, 1, 2, 3, 4, 5, 0, 1, 2, 3, 4, 5, 5 };
            int[] loops = { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 3 };
            var clock = new GhostHuntEmoteClock();
            for (int i = 0; i < frames.Length; i++)
            {
                clock.Advance(1f);
                State(clock, frames[i], loops[i], 0);
            }
            clock.Advance(0f);
            State(clock, 5, 3, 0);
            // Parent UI hides on its next poll. That visibility/owner behavior
            // is deliberately not invented as an extra pure-clock property.
        }

        [Test]
        public void FourSmallCallbacksAccumulateBeforeAdvancingOneFrame()
        {
            var clock = new GhostHuntEmoteClock();
            clock.Advance(.05f);
            State(clock, 0, 0, 0x3d4ccccd);
            clock.Advance(.05f);
            State(clock, 0, 0, 0x3dcccccd);
            clock.Advance(.05f);
            State(clock, 0, 0, 0x3e19999a);
            clock.Advance(.05f);
            State(clock, 1, 0, 0);
        }

        [Test]
        public void ResetAfterTheThirdLoopStartsANewFirstFrameInsteadOfKeepingCompletion()
        {
            var clock = new GhostHuntEmoteClock();
            for (int i = 0; i < 18; i++)
                clock.Advance(1f);
            State(clock, 5, 3, 0);
            clock.Reset();
            State(clock, 0, 0, 0);
            clock.Advance(.2f);
            State(clock, 1, 0, 0);
        }

        private static void State(GhostHuntEmoteClock clock, int frame, int loops, int pastBits)
        {
            Assert.That(clock.Frame, Is.EqualTo(frame));
            Assert.That(clock.LoopsPassed, Is.EqualTo(loops));
            Assert.That(Bits(clock.Past), Is.EqualTo(pastBits));
        }

        private static float Single(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);

        private static int Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
    }
}
#endif
