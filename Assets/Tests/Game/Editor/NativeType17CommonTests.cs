// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Scene.SceneObjects;
    using UnityEngine;

    public sealed class NativeType17CommonTests
    {
        [Test]
        public void CommonAnimationAppendAndExplicitReentryUseTheSameRealModelWithoutAnEnterOnceGuard()
        {
            var model = new NativeCvdPlaybackState(2f);
            model.Update(.75d);
            int enters = 0;
            var queue = new NativeObjectMovementQueue(() => Vector3.zero, _ => { }, _ => { }, () =>
            {
                enters++;
                model.Reset(0);
                model.SetTimeScale(2);
            }, model.ConsumeIsOver);
            queue.EnqueueAnimation(true);
            Assert.That(model.RootTime, Is.EqualTo(.75d));
            Assert.That(enters, Is.Zero);
            queue.OnSwitchCurrentHead();
            Assert.That(model.RootTime, Is.Zero);
            Assert.That(model.TimeScale, Is.EqualTo(2f));
            model.Update(.25d);
            queue.EnqueueAnimation(true);
            Assert.That(model.RootTime, Is.EqualTo(.5d), "Appending the next7 has no model side effects.");
            queue.OnSwitchCurrentHead();
            Assert.That(model.RootTime, Is.Zero, "The explicit caller re-enters the old7 head.");
            Assert.That(enters, Is.EqualTo(2));
        }

        [Test]
        public void AnimationCompletionEntersTheQueuedNinetyWithoutSpendingItsSurplusDelta()
        {
            var model = new NativeCvdPlaybackState(2f);
            Vector3 position = new(3, 0, 0);
            var writes = new List<bool>();
            var queue = new NativeObjectMovementQueue(() => position, value => position = value, writes.Add,
                () =>
                {
                    model.Reset(0);
                    model.SetTimeScale(2);
                }, model.ConsumeIsOver,
                () =>
                {
                    model.SetTimeScale(0);
                    model.Reset(-1);
                    model.Update(0);
                });
            queue.EnqueueAnimation(true);
            queue.OnSwitchCurrentHead();
            model.Update(.25d);
            queue.Enqueue(new Vector3(10, 0, 0), 1f);
            Assert.That(model.RootTime, Is.Zero, "90's explicit switch re-enters current7.");
            model.Update(3d);
            queue.Tick(10f);
            Assert.That(position.x, Is.EqualTo(3f));
            Assert.That(writes, Is.EqualTo(new[] { true }));
            Assert.That(model.TimeScale, Is.Zero);
            Assert.That(model.RootTime, Is.EqualTo((double)(2f * .99f)));
            queue.Tick(.5f);
            Assert.That(position.x, Is.EqualTo(8f).Within(.0001f));
            queue.Tick(.5f);
            Assert.That(position.x, Is.EqualTo(13f));
            Assert.That(writes, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void PositionHeadReentryKeepsItsElapsedAndOnlyEntersAnimationAfterTheFinalFill()
        {
            var model = new NativeCvdPlaybackState(2f);
            model.Update(.75d);
            Vector3 position = Vector3.zero;
            var order = new List<string>();
            var queue = new NativeObjectMovementQueue(() => position, value => position = value,
                clear => order.Add(clear ? "clear" : "fill"),
                () =>
                {
                    order.Add("animation");
                    model.Reset(0);
                    model.SetTimeScale(2);
                }, model.ConsumeIsOver);
            queue.Enqueue(new Vector3(10, 0, 0), 1f);
            queue.Tick(.25f);
            queue.EnqueueAnimation(false);
            queue.OnSwitchCurrentHead();
            Assert.That(model.RootTime, Is.EqualTo(.75d));
            queue.Tick(.25f);
            Assert.That(position.x, Is.EqualTo(5f).Within(.0001f));
            queue.Tick(.5f);
            Assert.That(order, Is.EqualTo(new[] { "clear", "fill", "animation" }));
            Assert.That(model.RootTime, Is.Zero);
            Assert.That(queue.HasPendingMovement, Is.True, "The new7 is not polled in the old position's completion callback.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HoldLastControlsOnlyItsModelTailAndResetDoesNotErasePendingMessages(bool hold)
        {
            var model = new NativeCvdPlaybackState(2f);
            var queue = new NativeObjectMovementQueue(() => Vector3.zero, _ => { }, _ => { },
                () =>
                {
                    model.Reset(0);
                    model.SetTimeScale(2);
                }, model.ConsumeIsOver,
                () =>
                {
                    model.SetTimeScale(0);
                    model.Reset(-1);
                    model.Update(0);
                });
            queue.EnqueueAnimation(hold);
            queue.OnSwitchCurrentHead();
            model.PushRootMessage(false);
            model.PushRootMessage(true);
            model.PushRootMessage(true);
            queue.Tick(0);
            Assert.That(queue.HasPendingMovement, Is.False);
            Assert.That(model.TimeScale, Is.EqualTo(hold ? 0f : 2f));
            Assert.That(model.RootTime, Is.EqualTo(hold ? (double)(2f * .99f) : 0d));
            Assert.That(model.ConsumeIsOver(), Is.True, "The second queued over survives Reset and is shared with the special body.");
        }
    }
}
