// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using NUnit.Framework;
    using State;

    public sealed class NativeWater53StateTests
    {
        [Test]
        public void ProcessInitializationStartsAtZeroAndMotionCompletionAdvancesTheSharedValue()
        {
            var process = new NativeSceneCounterState();
            Assert.That(process.RequireValue(), Is.Zero);
            process.CompleteMotion();
            Assert.That(process.Capture(), Is.EqualTo(1));
            process.CompleteMotion();
            Assert.That(process.Capture(), Is.EqualTo(2));
        }

        [TestCase(int.MaxValue, int.MinValue)]
        [TestCase(-1, 0)]
        [TestCase(int.MinValue, -2147483647)]
        public void CompletionPreservesRawSignedDwordWrapping(int before, int after)
        {
            var process = new NativeSceneCounterState();
            process.Restore(before);
            process.CompleteMotion();
            Assert.That(process.RequireValue(), Is.EqualTo(after));
        }

        [Test]
        public void LegacyAbsenceCannotBeReconstructedByCompletingOneMotion()
        {
            var process = new NativeSceneCounterState();
            process.Restore(null);
            process.CompleteMotion();
            Assert.That(process.Value, Is.Null);
            Assert.That(process.Capture(), Is.Null);
            Assert.That(process.CaptureMemento(), Is.Null);
            var exception = Assert.Throws<NotSupportedException>(() => process.RequireValue());
            Assert.That(exception.Message, Does.Contain("unknown"));
            process.Restore(0);
            Assert.That(process.RequireValue(), Is.Zero, "Explicit native zero differs from absent metadata.");
        }

        [TestCase(null)]
        [TestCase(-73)]
        [TestCase(int.MinValue)]
        public void RecoveryMementoRestoresTheEarlierKnownnessAndValue(int? before)
        {
            var process = new NativeSceneCounterState();
            process.Restore(before);
            int? checkpoint = process.CaptureMemento();
            process.Restore(21);
            process.CompleteMotion();
            Assert.That(process.Value, Is.EqualTo(22));
            process.RestoreMemento(checkpoint);
            Assert.That(process.Capture(), Is.EqualTo(before));
            if (before.HasValue)
                Assert.That(process.RequireValue(), Is.EqualTo(before.Value));
            else
                Assert.Throws<NotSupportedException>(() => process.RequireValue());
        }

        [Test]
        public void CapturedSaveValueDoesNotTrackLaterCompletedMotions()
        {
            var process = new NativeSceneCounterState();
            process.Restore(5);
            int? saved = process.Capture();
            process.CompleteMotion();
            process.CompleteMotion();
            Assert.That(saved, Is.EqualTo(5));
            Assert.That(process.Value, Is.EqualTo(7));
        }
    }
}
#endif
