// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using Core.Primitives;
    using MiniGames;
    using NUnit.Framework;

    public sealed class GhostHuntFrameShadowStateTests
    {
        [Test]
        public void FreshStateUsesNativeConstructorClockDefaults()
        {
            var state = new GhostHuntFrameShadowState();
            Assert.That(state.Active, Is.False);
            Assert.That(state.FrameCount, Is.Zero);
            Assert.That(state.FrameIndex, Is.Zero);
            Assert.That(state.Rate, Is.EqualTo(26));
            Assert.That(state.Accumulator, Is.Zero);
        }

        [Test]
        public void RepeatedUseKeepsTheCurrentFramePartialIntervalAndQuad()
        {
            var state = new GhostHuntFrameShadowState();
            StoreQuad(state);
            state.Start(8, 10);
            state.Tick(.11f);
            state.Tick(.04f);
            state.Start(8, 10);
            Assert.That(state.Active, Is.True);
            Assert.That(state.FrameIndex, Is.EqualTo(1));
            Assert.That(state.Accumulator, Is.EqualTo(.04f));
            AssertQuad(state);
            state.Tick(.07f);
            Assert.That(state.FrameIndex, Is.EqualTo(2));
            Assert.That(state.Accumulator, Is.Zero);
        }

        [Test]
        public void ExactlyOneEighthWaitsUntilTheIntervalIsStrictlyExceeded()
        {
            var state = new GhostHuntFrameShadowState();
            state.Start(8, 8);
            // 1/8 is exact in binary, so this checks strictness without an
            // assertion about an unavailable A engine's last rounding bit.
            state.Tick(.125f);
            state.Tick(0f);
            Assert.That(state.FrameIndex, Is.Zero);
            Assert.That(state.Accumulator, Is.EqualTo(.125f));
            state.Tick(.001f);
            Assert.That(state.FrameIndex, Is.EqualTo(1));
            Assert.That(state.Accumulator, Is.Zero);
        }

        [Test]
        public void MirrorRateComparesAgainstOneTenthRatherThanARoundedSingleInterval()
        {
            var state = new GhostHuntFrameShadowState();
            state.Start(8, 10);
            // The normal mirror rate uses 1/10; binary32 .1f is greater than it.
            state.Tick(.1f);
            Assert.That(state.FrameIndex, Is.EqualTo(1));
            Assert.That(state.Accumulator, Is.Zero);
        }

        [Test]
        public void LongCallbacksAdvanceOnceDiscardTheRemainderAndWrapEightSlots()
        {
            var state = new GhostHuntFrameShadowState();
            state.Start(8, 10);
            int[] expectedFrames = { 1, 2, 3, 4, 5, 6, 7, 0 };
            foreach (int expected in expectedFrames)
            {
                state.Tick(4f);
                Assert.That(state.FrameIndex, Is.EqualTo(expected));
                Assert.That(state.Accumulator, Is.Zero);
                state.Tick(0f);
                Assert.That(state.FrameIndex, Is.EqualTo(expected));
            }
        }

        [Test]
        public void DisableOnlyClearsActiveAndIndexAndARepeatUseKeepsPendingTime()
        {
            var state = new GhostHuntFrameShadowState();
            StoreQuad(state);
            state.Start(8, 10);
            state.Tick(.11f);
            state.Tick(.04f);
            state.Disable();
            Assert.That(state.Active, Is.False);
            Assert.That(state.FrameIndex, Is.Zero);
            Assert.That(state.FrameCount, Is.EqualTo(8));
            Assert.That(state.Rate, Is.EqualTo(10));
            Assert.That(state.Accumulator, Is.EqualTo(.04f));
            AssertQuad(state);
            state.Start(8, 10);
            state.Tick(.07f);
            Assert.That(state.FrameIndex, Is.EqualTo(1));
        }

        [Test]
        public void ClearAlsoClearsCountButRetainsRatePendingTimeAndCachedQuad()
        {
            var state = new GhostHuntFrameShadowState();
            StoreQuad(state);
            state.Start(8, 10);
            state.Tick(.04f);
            state.Clear();
            Assert.That(state.Active, Is.False);
            Assert.That(state.FrameIndex, Is.Zero);
            Assert.That(state.FrameCount, Is.Zero);
            Assert.That(state.Rate, Is.EqualTo(10));
            Assert.That(state.Accumulator, Is.EqualTo(.04f));
            AssertQuad(state);
            state.Start(8, 10);
            state.Tick(.07f);
            Assert.That(state.FrameIndex, Is.EqualTo(1));
        }

        [Test]
        public void TickHasNoActiveGateAndStartDoesNotClampTheOldIndex()
        {
            var state = new GhostHuntFrameShadowState();
            state.Start(8, 10);
            state.Disable();
            state.Tick(.11f);
            Assert.That(state.Active, Is.False);
            Assert.That(state.FrameIndex, Is.EqualTo(1));
            state.Tick(.11f);
            state.Start(2, 8);
            Assert.That(state.FrameIndex, Is.EqualTo(2));
            Assert.That(state.Rate, Is.EqualTo(8));
            state.Tick(0f);
            Assert.That(state.FrameIndex, Is.Zero);
        }

        [Test]
        public void FailedQuadQueriesRetainAllFourPointsAndReadsCannotMutateTheCache()
        {
            var state = new GhostHuntFrameShadowState();
            StoreQuad(state);
            state.UpdateCachedQuad(false, default, default, default, default);
            AssertQuad(state);
            GameBoxVector3 copy = state.Point0;
            copy.X = 999f;
            AssertQuad(state);
            var replacement = new GameBoxVector3(-12f, 501f, 24f);
            state.UpdateCachedQuad(true, replacement, replacement, replacement, replacement);
            replacement.Y = -1f;
            Assert.That(state.Point0, Is.EqualTo(new GameBoxVector3(-12f, 501f, 24f)));
            Assert.That(state.Point1, Is.EqualTo(state.Point0));
            Assert.That(state.Point2, Is.EqualTo(state.Point0));
            Assert.That(state.Point3, Is.EqualTo(state.Point0));
        }

        private static void StoreQuad(GhostHuntFrameShadowState state)
        {
            state.UpdateCachedQuad(true, new GameBoxVector3(100f, 501f, -20f),
                new GameBoxVector3(140f, 501f, -20f), new GameBoxVector3(140f, 501f, 20f),
                new GameBoxVector3(100f, 501f, 20f));
        }

        private static void AssertQuad(GhostHuntFrameShadowState state)
        {
            Assert.That(state.Point0, Is.EqualTo(new GameBoxVector3(100f, 501f, -20f)));
            Assert.That(state.Point1, Is.EqualTo(new GameBoxVector3(140f, 501f, -20f)));
            Assert.That(state.Point2, Is.EqualTo(new GameBoxVector3(140f, 501f, 20f)));
            Assert.That(state.Point3, Is.EqualTo(new GameBoxVector3(100f, 501f, 20f)));
        }
    }
}
#endif
