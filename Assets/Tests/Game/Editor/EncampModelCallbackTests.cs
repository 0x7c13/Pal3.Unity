// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class EncampModelCallbackTests
    {
        [Test]
        public void EncampCameraUsesTheFinalEyeSetterTargetAndOriginalRotationWithoutFraming()
        {
            MiniGameModelStage.ComputeEncampCamera(out Vector3 eye, out Vector3 forward, out Vector3 up);

            // Independently derived from ObjectCamera's setter sequence and raw
            // yaw603/pitch-12, then x-reflected and divided by20 for positions.
            // These constants are not obtained from the production helper.
            Vector3 expectedEye = new(-30.503756286f, 8.276909179f, -15.542440133f);
            Vector3 expectedForward = new(.871535894f, -.207911691f, .444069718f);
            Vector3 expectedUp = new(.185250673f, .978147601f, .094389932f);
            Assert.That(Vector3.Distance(eye, expectedEye), Is.LessThan(5e-5f),
                "Float trigonometry allowance is below.001GB; using the earlier At(86,0,-200) must fail.");
            Assert.That(Vector3.Distance(forward, expectedForward), Is.LessThan(3e-6f));
            Assert.That(Vector3.Distance(up, expectedUp), Is.LessThan(3e-6f));
            Assert.That(Vector3.Distance(eye + forward * 35, new Vector3(0, 1, 0)), Is.LessThan(3e-5f),
                "SetEye's default action-to replaces the previous target; distance remains700GB.");
            Assert.That(forward.magnitude, Is.EqualTo(1).Within(3e-6f));
            Assert.That(up.magnitude, Is.EqualTo(1).Within(3e-6f));
            Assert.That(Mathf.Abs(Vector3.Dot(forward, up)), Is.LessThan(3e-6f));
        }

        [Test]
        public void EncampFireUsesStrictThresholdAndOneStepWhileRetainingLongCallbackDebt()
        {
            float time = 0;
            int frame = 0;
            MiniGameModelStage.AdvanceEncampFireClock(0, ref time, ref frame);
            Assert.That(frame, Is.Zero);
            Assert.That(time, Is.Zero);
            MiniGameModelStage.AdvanceEncampFireClock(.1f, ref time, ref frame);
            Assert.That(frame, Is.Zero, "MXFire uses>, not>= at its actual float delay constant.");
            Assert.That(time, Is.EqualTo(.1f));
            MiniGameModelStage.AdvanceEncampFireClock(1f / 1024, ref time, ref frame);
            Assert.That(frame, Is.EqualTo(1));
            Assert.That(time, Is.EqualTo(1f / 1024).Within(1e-7f));

            // A fresh owner receives an exactly representable quarter-second
            // callback: one step, not floor(totalTime*10) or a catch-up loop.
            time = 0;
            frame = 0;
            MiniGameModelStage.AdvanceEncampFireClock(.25f, ref time, ref frame);
            Assert.That(frame, Is.EqualTo(1));
            Assert.That(time, Is.EqualTo(.15f).Within(1e-7f));
            MiniGameModelStage.AdvanceEncampFireClock(0, ref time, ref frame);
            Assert.That(frame, Is.EqualTo(2), "A zero-delta callback may consume already retained debt.");
            Assert.That(time, Is.EqualTo(.05f).Within(1e-7f));
            MiniGameModelStage.AdvanceEncampFireClock(0, ref time, ref frame);
            Assert.That(frame, Is.EqualTo(2));
            Assert.That(time, Is.EqualTo(.05f).Within(1e-7f));
        }

        [Test]
        public void EncampFireWrapKeepsItsRemainderAndDoesNotShareAnotherOwnersClock()
        {
            // Controlled valid cycle-end state; no graphics or fabricated stage.
            float firstTime = 0;
            int firstFrame = 15;
            float secondTime = 0;
            int secondFrame = 0;
            MiniGameModelStage.AdvanceEncampFireClock(.125f, ref firstTime, ref firstFrame);
            Assert.That(firstFrame, Is.Zero, "The sixteenth frame wraps to original texture01.");
            Assert.That(firstTime, Is.EqualTo(.025f).Within(1e-7f));
            MiniGameModelStage.AdvanceEncampFireClock(.1f, ref secondTime, ref secondFrame);
            Assert.That(secondFrame, Is.Zero);
            Assert.That(secondTime, Is.EqualTo(.1f));
            MiniGameModelStage.AdvanceEncampFireClock(1f / 64, ref secondTime, ref secondFrame);
            Assert.That(secondFrame, Is.EqualTo(1));
            Assert.That(secondTime, Is.EqualTo(1f / 64).Within(1e-7f));
            Assert.That(firstFrame, Is.Zero);
            Assert.That(firstTime, Is.EqualTo(.025f).Within(1e-7f));
            MiniGameModelStage.AdvanceEncampFireClock(0, ref firstTime, ref firstFrame);
            Assert.That(firstFrame, Is.Zero, "A wrap does not erase the remainder or manufacture further debt.");
            Assert.That(firstTime, Is.EqualTo(.025f).Within(1e-7f));
        }
    }
}
#endif
