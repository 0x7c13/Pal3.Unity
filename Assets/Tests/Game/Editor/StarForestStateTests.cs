// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using NUnit.Framework;

    public sealed class StarForestStateTests
    {
        [Test]
        public void EveryNativeStarRequiresAnAdditionalFinalCaptureAndCannotRewardTwice()
        {
            var state = new StarForestState();
            for (int star = 0; star < 10; star++)
            {
                int threshold = star < 2 ? 30 : star < 4 ? 20 : 10;
                for (int capture = 1; capture <= threshold; capture++)
                {
                    var regular = state.Reward(star);
                    Assert.That(regular.Final, Is.False);
                    Assert.That(regular.Item, Is.Zero);
                    Assert.That(regular.Money, Is.EqualTo(star < 4 ? capture : 0));
                    Assert.That(regular.Experience, Is.EqualTo(star >= 4 ? capture : 0));
                    state.CommitCapture(star);
                }
                Assert.That(state.Completed[star], Is.False);
                var final = state.Reward(star);
                Assert.That(final.Final, Is.True);
                Assert.That(final.Money, Is.EqualTo(star is 2 or 3 ? 9999 : 0));
                Assert.That(final.Experience, Is.EqualTo(star < 2 ? 9999 : 0));
                Assert.That(final.Item, Is.EqualTo(star < 4 ? 0 : star == 9 ? 84018 : 6701 + star - 4));
                state.CommitCapture(star);
                Assert.Throws<InvalidOperationException>(() => state.CommitCapture(star));
            }
            Assert.That(state.IsValid(), Is.True);
        }

        [Test]
        public void NativeBytesAndModernCopiesPreserveCompletedRewardsAndOldSavesStartFresh()
        {
            byte[] native = new byte[20];
            Array.Fill(native, (byte)1, 0, 10);
            native[4] = 0;
            native[14] = 10;
            var state = StarForestState.FromOriginal(native);
            var copy = state.Copy();
            copy.Completed[4] = false;
            Assert.That(state.Completed[4], Is.True);
            Assert.Throws<InvalidOperationException>(() => state.Reward(4));
            var modern = JsonConvert.DeserializeObject<StarForestState>(JsonConvert.SerializeObject(state));
            Assert.That(modern.Completed[4], Is.True);
            Assert.That(modern.Captures[4], Is.EqualTo(10));
            Assert.That(JsonConvert.DeserializeObject<SpecialGameplayState>("{}").StarForest.IsValid(), Is.True);
            native[0] = 2;
            Assert.Throws<System.IO.InvalidDataException>(() => StarForestState.FromOriginal(native));
            Assert.Throws<System.IO.InvalidDataException>(() => StarForestState.FromOriginal(new byte[19]));
        }
    }
}
#endif
