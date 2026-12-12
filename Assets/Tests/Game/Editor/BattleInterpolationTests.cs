// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Battle;
    using BattleEditor;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class BattleInterpolationTests
    {
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(90)]
        [TestCase(120)]
        [TestCase(144)]
        public void ContinuousMotionAdvancesEveryRenderAcrossZeroAndMultipleStepFrames(int fps)
        {
            var history = new BattlePoseHistory();
            long tick = 0;
            history.Push(0, Vector3.zero, Quaternion.identity, 0);
            for (int frame = 1; frame <= fps; frame++)
            {
                double time = (double)frame / fps;
                while ((tick + 1) * BattleSession.StepSeconds <= time + 1e-10)
                {
                    tick++;
                    history.Push(tick, Vector3.right * tick, Quaternion.Euler(0, tick, 0), tick);
                }
                float elapsed = (float)(time / BattleSession.StepSeconds);
                float expected = Mathf.Max(0, elapsed - 1);
                var sample = history.Sample(elapsed - tick);
                Assert.That(sample.Position.x, Is.EqualTo(expected).Within(.0001f));
                Assert.That(sample.Rotation.eulerAngles.y, Is.EqualTo(expected).Within(.001f));
                Assert.That(sample.Value, Is.EqualTo(expected).Within(.0001f));
            }
            Assert.That(tick, Is.EqualTo(50));
        }

        [Test]
        public void LoopWrapsForwardWhileRestartAndTeleportSnap()
        {
            var history = new BattlePoseHistory();
            history.Push(3, Vector3.zero, Quaternion.Euler(0, 359, 0), .99f, animationTick: 49);
            history.Push(4, Vector3.right, Quaternion.Euler(0, 1, 0), .01f, animationTick: 50);
            Assert.That(history.Sample(.25f, 1).Value, Is.EqualTo(.995f).Within(.0001f));
            Assert.That(history.Sample(.75f, 1).Value, Is.EqualTo(.005f).Within(.0001f));
            Assert.That(Quaternion.Angle(history.Sample(.5f, 1).Rotation, Quaternion.identity), Is.LessThan(.05f));
            history.Push(5, Vector3.up, Quaternion.identity, 0, animationTick: 0);
            Assert.That(history.Sample(.25f, 1).Value, Is.Zero);
            history.Push(6, Vector3.left, Quaternion.identity, .02f, animationTick: 1, teleport: true);
            Assert.That(history.Sample(.25f).Position, Is.EqualTo(Vector3.left));
            Assert.That(history.Sample(.25f).Value, Is.EqualTo(.005f).Within(.0001f));
            history.Push(7, Vector3.down, Quaternion.identity, .04f, animationTick: 2);
            Assert.That(history.Sample(.25f).Position, Is.EqualTo(Vector3.Lerp(Vector3.left, Vector3.down, .25f)));
            history.Push(8, Vector3.zero, Quaternion.identity, .06f, continuous: false);
            history.Push(9, Vector3.right, Quaternion.identity, .08f);
            Assert.That(history.Sample(.25f).Position, Is.EqualTo(Vector3.right));
            history.Push(12, Vector3.one, Quaternion.identity, .1f);
            Assert.That(history.Sample(.25f).Position, Is.EqualTo(Vector3.one));
        }
    }
}
