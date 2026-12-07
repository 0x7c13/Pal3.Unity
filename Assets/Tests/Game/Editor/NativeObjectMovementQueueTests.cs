// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using UnityEngine;

    public sealed class NativeObjectMovementQueueTests
    {
        [Test]
        public void PositiveMovementClearsImmediatelyThenSavesTheCosinePositionBeforeFilling()
        {
            Vector3 position = Vector3.zero;
            var fills = new List<bool>();
            var saved = new List<Vector3>();
            var queue = new NativeObjectMovementQueue(() => position, value =>
            {
                position = value;
                saved.Add(value);
            }, fills.Add);
            queue.Enqueue(new Vector3(100, 20, -40), 4);
            Assert.That(fills, Is.EqualTo(new[] { true }));
            Assert.That(saved, Is.Empty);
            queue.Tick(1);
            float ratio = (1f - Mathf.Cos(Mathf.PI / 4f)) * .5f;
            Assert.That(Vector3.Distance(position, new Vector3(100, 20, -40) * ratio), Is.LessThan(.0001f));
            Assert.That(saved.Count, Is.EqualTo(1));
            Assert.That(fills.Count, Is.EqualTo(1));
            queue.Tick(3);
            Assert.That(position, Is.EqualTo(new Vector3(100, 20, -40)));
            Assert.That(fills, Is.EqualTo(new[] { true, false }));
            Assert.That(queue.HasPendingMovement, Is.False);
        }

        [Test]
        public void ReenteredQueueCapturesBothStartsAtIssueTimeAndDoesNotSpendSurplusDeltaOnTheNextMove()
        {
            Vector3 position = Vector3.zero;
            var fills = new List<bool>();
            var queue = new NativeObjectMovementQueue(() => position, value => position = value, fills.Add);
            queue.Enqueue(new Vector3(10, 0, 0), 1);
            queue.Enqueue(new Vector3(0, 20, 0), 1);
            Assert.That(fills, Is.EqualTo(new[] { true }));
            queue.Tick(2);
            Assert.That(position, Is.EqualTo(new Vector3(10, 0, 0)));
            Assert.That(fills, Is.EqualTo(new[] { true, false, true }));
            Assert.That(queue.HasPendingMovement, Is.True);
            queue.Tick(.5f);
            Assert.That(Vector3.Distance(position, new Vector3(0, 10, 0)), Is.LessThan(.0001f),
                "The second native start is captured before the first movement, not at the first endpoint.");
            queue.Tick(.5f);
            Assert.That(position, Is.EqualTo(new Vector3(0, 20, 0)));
            Assert.That(fills, Is.EqualTo(new[] { true, false, true, false }));
        }

        [Test]
        public void ACommandIssuedDuringMotionCapturesTheCurrentIntermediatePose()
        {
            Vector3 position = Vector3.zero;
            var queue = new NativeObjectMovementQueue(() => position, value => position = value, _ => { });
            queue.Enqueue(new Vector3(10, 0, 0), 2);
            queue.Tick(1);
            Assert.That(position.x, Is.EqualTo(5).Within(.0001));
            queue.Enqueue(new Vector3(0, 20, 0), 2);
            queue.Tick(1);
            queue.Tick(1);
            Assert.That(Vector3.Distance(position, new Vector3(5, 10, 0)), Is.LessThan(.0001f));
        }

        [Test]
        public void PlatformDelaySharesTheFifoWithoutAdvancingAFollowingMotionInTheSameTick()
        {
            Vector3 position = Vector3.zero;
            var events = new List<string>();
            var queue = new NativeObjectMovementQueue(() => position, value => position = value,
                clear => events.Add(clear ? "clear" : "fill"));
            queue.Enqueue(Vector3.right * 10, 1);
            queue.EnqueueDelay(2, () => events.Add("camera"));
            queue.Enqueue(Vector3.up * 20, 1);
            queue.Tick(1);
            Assert.That(events, Is.EqualTo(new[] { "clear", "fill" }));
            queue.Tick(3);
            Assert.That(events, Is.EqualTo(new[] { "clear", "fill", "camera", "clear" }));
            Assert.That(position, Is.EqualTo(Vector3.right * 10));
            queue.Tick(1);
            Assert.That(position, Is.EqualTo(Vector3.up * 20));
        }

        [Test]
        public void CompatibilityZeroDurationWaitsForTheFirstTickAndDisposalDoesNotInventAFill()
        {
            Vector3 position = Vector3.zero;
            var fills = new List<bool>();
            var queue = new NativeObjectMovementQueue(() => position, value => position = value, fills.Add);
            queue.Enqueue(Vector3.one, 0);
            Assert.That(position, Is.EqualTo(Vector3.zero));
            Assert.That(fills, Is.EqualTo(new[] { true }));
            queue.Tick(0);
            Assert.That(position, Is.EqualTo(Vector3.one));
            Assert.That(fills, Is.EqualTo(new[] { true, false }));
            queue.Enqueue(Vector3.one, 1);
            queue.Clear();
            queue.Tick(5);
            Assert.That(position, Is.EqualTo(Vector3.one));
            Assert.That(fills, Is.EqualTo(new[] { true, false, true }));
            Assert.That(queue.HasPendingMovement, Is.False);
        }
    }
}
