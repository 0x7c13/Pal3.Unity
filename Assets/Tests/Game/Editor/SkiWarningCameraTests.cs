// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;

    public sealed class SkiWarningCameraTests
    {
        [Test]
        public void InitialCameraIsInactiveAndBeginDoesNotRotateUntilTheNextCallback()
        {
            using var camera = new SkiWarningCamera();
            Assert.That(camera.YawOffset, Is.Zero);
            Assert.That(camera.Active, Is.False);
            Assert.That(camera.Returning, Is.False);
            camera.Tick(5);
            Assert.That(camera.YawOffset, Is.Zero);
            Assert.That(camera.Begin(), Is.True);
            Assert.That(camera.Active, Is.True);
            Assert.That(camera.Returning, Is.False);
            Assert.That(camera.YawOffset, Is.Zero, "The warning trigger after a camera phase cannot retroactively rotate that phase.");
            Assert.That(camera.Begin(), Is.False);
            camera.Tick(0);
            Assert.That(camera.YawOffset, Is.EqualTo(1));
            Assert.That(camera.Begin(), Is.False);
            Assert.That(camera.YawOffset, Is.EqualTo(1), "Repeated Begin must not reset an already moving camera.");
        }

        [TestCase(0f)]
        [TestCase(.125f)]
        [TestCase(3f)]
        public void OutboundRotationUsesOneDegreePerCallbackRatherThanDeltaOrACourseRate(float delta)
        {
            using var camera = new SkiWarningCamera();
            Assert.That(camera.Begin(), Is.True);
            for (int callback = 0; callback < 79; callback++)
                camera.Tick(delta);
            Assert.That(camera.YawOffset, Is.EqualTo(79));
            Assert.That(camera.Active, Is.True);
            Assert.That(camera.Returning, Is.False);
            camera.Tick(delta);
            Assert.That(camera.YawOffset, Is.EqualTo(80));
            Assert.That(camera.Active, Is.True);
            Assert.That(camera.Returning, Is.False, "Arrival at80 first arms the hold, even if this one delta spans more than2600ms.");
        }

        [Test]
        public void PlateauWaitStartsAtEightyAndStrictExpiryReturnsOnlyOnTheFollowingCallback()
        {
            using var camera = new SkiWarningCamera();
            Assert.That(camera.Begin(), Is.True);
            camera.Tick(5);
            for (int callback = 0; callback < 79; callback++)
                camera.Tick(0);
            Assert.That(camera.YawOffset, Is.EqualTo(80));
            Assert.That(camera.Returning, Is.False, "Five seconds spent before the plateau is not hold-time debt.");
            camera.Tick(2.5f);
            camera.Tick(103f / 1024); // Elapsed2600.5859375ms: integer elapsed is2600, not strictly greater.
            Assert.That(camera.YawOffset, Is.EqualTo(80));
            Assert.That(camera.Returning, Is.False);
            camera.Tick(1f / 1024); // Elapsed2601.5625ms changes the target, but does not rotate in this callback.
            Assert.That(camera.YawOffset, Is.EqualTo(80));
            Assert.That(camera.Returning, Is.True);
            camera.Tick(0);
            Assert.That(camera.YawOffset, Is.EqualTo(79));
            for (int callback = 0; callback < 78; callback++)
                camera.Tick(0);
            Assert.That(camera.YawOffset, Is.EqualTo(1));
            Assert.That(camera.Active, Is.True);
            Assert.That(camera.Returning, Is.True);
            camera.Tick(0);
            Assert.That(camera.YawOffset, Is.Zero);
            Assert.That(camera.Active, Is.False);
            Assert.That(camera.Returning, Is.False);
            Assert.That(camera.Begin(), Is.False, "This round's half-course warning has already been used.");
            camera.Tick(5);
            Assert.That(camera.YawOffset, Is.Zero);
            Assert.That(camera.Active, Is.False);
        }

        [Test]
        public void TheSameOneSecondWithDifferentCallbackCountsPreservesTheNativeFpsDependency()
        {
            using var twenty = new SkiWarningCamera();
            using var forty = new SkiWarningCamera();
            Assert.That(twenty.Begin(), Is.True);
            Assert.That(forty.Begin(), Is.True);
            for (int frame = 0; frame < 20; frame++)
                twenty.Tick(.05f);
            for (int frame = 0; frame < 40; frame++)
                forty.Tick(.025f);
            Assert.That(twenty.YawOffset, Is.EqualTo(20));
            Assert.That(forty.YawOffset, Is.EqualTo(40));
            Assert.That(twenty.Returning || forty.Returning, Is.False);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void DisposalRetiresNeverBegunOutboundPlateauAndReturningInstances(int phase)
        {
            using var camera = new SkiWarningCamera();
            if (phase > 0)
            {
                Assert.That(camera.Begin(), Is.True);
                int callbacks = phase == 1 ? 13 : 80;
                for (int frame = 0; frame < callbacks; frame++)
                    camera.Tick(0);
            }
            if (phase == 3)
            {
                camera.Tick(3);
                Assert.That(camera.Returning, Is.True);
                camera.Tick(0);
                Assert.That(camera.YawOffset, Is.EqualTo(79));
            }
            camera.Dispose();
            Assert.That(camera.YawOffset, Is.Zero);
            Assert.That(camera.Active, Is.False);
            Assert.That(camera.Returning, Is.False);
            Assert.That(camera.Begin(), Is.False);
            camera.Tick(0);
            camera.Tick(5);
            camera.Dispose();
            Assert.That(camera.YawOffset, Is.Zero);
            Assert.That(camera.Active, Is.False);
            Assert.That(camera.Returning, Is.False);
        }

        [TestCase(59f)]
        [TestCase(1f)]
        [TestCase(118f)]
        public void AnIndependentRoundClockCannotRescaleTheCameraOrCancelItsPlateauWhenShowingResults(float duration)
        {
            var round = new SkiRoundState(duration);
            round.Tick(0);
            round.Tick(.625f);
            Assert.That(round.Start(), Is.True);
            using var camera = new SkiWarningCamera();
            Assert.That(camera.Begin(), Is.True);
            for (int frame = 0; frame < 79; frame++)
            {
                round.Tick(1f / 64);
                camera.Tick(1f / 64); // Explicit unscaled callback input, never multiply by the round's native timer rate.
            }
            Assert.That(camera.YawOffset, Is.EqualTo(79));
            Assert.That(round.Finish(false), Is.True);
            camera.Tick(0);
            Assert.That(camera.YawOffset, Is.EqualTo(80));
            round.Tick(3);
            Assert.That(round.ShowResult(true), Is.True);
            camera.Tick(2.5f);
            Assert.That(camera.Returning, Is.False);
            camera.Tick(.125f);
            Assert.That(camera.YawOffset, Is.EqualTo(80));
            Assert.That(camera.Returning, Is.True);
            camera.Tick(0);
            Assert.That(camera.YawOffset, Is.EqualTo(79));
            Assert.That(round.Mode, Is.EqualTo(SkiRoundMode.Result));
        }
    }
}
#endif
