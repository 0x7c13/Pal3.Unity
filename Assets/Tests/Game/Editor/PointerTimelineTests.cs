// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using Input;
    using NUnit.Framework;
    using UnityEngine;

    // Coordinates stand for controls. Tests require no scene, device or clock.
    public sealed class PointerTimelineTests
    {
        private static readonly Vector2 Slider = Vector2.zero;
        private static readonly Vector2 Confirm = Vector2.up;
        private static readonly Vector2 Blank = Vector2.down;

        private readonly struct Target : IPointerTarget
        {
            public bool StartsHere(Vector2 point) => point == Slider;

            public bool TakesOver(Vector2 point, bool hover) => point == Confirm;
        }

        private static readonly int[][] DispatchOrders =
        {
            new[] { 1, 2, 3 }, new[] { 1, 3, 2 }, new[] { 2, 1, 3 },
            new[] { 2, 3, 1 }, new[] { 3, 1, 2 }, new[] { 3, 2, 1 }
        };

        [Test]
        public void SerialFollowsPressAcrossFramesAndSurvivesActionReplay()
        {
            var input = new PointerTimeline();
            input.Record(1, (5, 7), PointerPhase.Began, Slider);
            var first = input.Read(1, (5, 7));
            input.Record(1, (5, 7), PointerPhase.Moved, Confirm);
            input.Record(1, (5, 7), PointerPhase.Began, Slider);
            Assert.That(input.ChangesAt(1).Count, Is.EqualTo(2));
            Assert.That(input.Read(2, (5, 7)).Serial, Is.EqualTo(first.Serial));
            input.Record(2, (5, 7), PointerPhase.Ended, Confirm);
            var up = input.Read(2, (5, 7));
            Assert.That(up.Serial, Is.EqualTo(first.Serial));
            Assert.That(up.Down, Is.EqualTo(-1));
            Assert.That(up.Up, Is.Zero);
            input.Record(3, (5, 7), PointerPhase.Began, Slider);
            Assert.That(input.Read(3, (5, 7)).Serial, Is.Not.EqualTo(first.Serial));
        }

        [Test]
        public void ReusedTouchesAreOrderedAndIsolatedAcrossDevicesAndFrames()
        {
            var input = new PointerTimeline();
            var a = (1, 7);
            var b = (2, 7);
            input.Record(0, a, PointerPhase.Began, Blank);
            input.Record(0, b, PointerPhase.Began, Blank);
            input.Record(1, a, PointerPhase.Ended, Blank);
            input.Record(1, b, PointerPhase.Canceled, Blank);
            input.Record(1, b, PointerPhase.Began, Slider);
            input.Record(1, a, PointerPhase.Began, Slider);
            input.Record(1, b, PointerPhase.Moved, Vector2.left);
            input.Record(1, a, PointerPhase.Moved, Vector2.right);
            input.Interrupt(1, a.Item1);
            Assert.That(input.TryPressAt(1, 2, out var first, includeReusedPress: true), Is.True);
            Assert.That(input.TryPressAt(1, 3, out var second, includeReusedPress: true), Is.True);
            Assert.That(first.Key, Is.EqualTo(b));
            Assert.That(first.Move, Is.EqualTo(4));
            Assert.That(first.Up, Is.EqualTo(-1));
            Assert.That(second.Key, Is.EqualTo(a));
            Assert.That(second.Move, Is.EqualTo(5));
            Assert.That(second.Canceled, Is.True);
            Assert.That(input.Read(2, b).Serial, Is.EqualTo(first.Serial));
            Assert.That(input.TryPressAt(2, 2, out _, includeReusedPress: true), Is.False);
            input.Record(2, b, PointerPhase.Ended, Slider);
            Assert.That(input.TryPressAt(1, 2, out _, includeReusedPress: true), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SliderMovementSurvivesOnlyCancellationAfterTakeover(bool cancelFirst)
        {
            var input = new PointerTimeline();
            var key = (1, 7);
            input.Record(1, key, PointerPhase.Began, Slider);
            input.Record(1, key, PointerPhase.Moved, Vector2.right);
            if (cancelFirst)
                input.Record(1, key, PointerPhase.Canceled, Blank);
            input.Record(1, (1, 8), PointerPhase.Began, Confirm);
            if (!cancelFirst)
                input.Record(1, key, PointerPhase.Canceled, Blank);

            Assert.That(input.TryPressAt(1, 0, out var drag), Is.True);
            var result = drag.ResolveDrag(new Target(), drag.Changes.Count);
            Assert.That(result.End, Is.EqualTo(2));
            Assert.That(result.Canceled, Is.EqualTo(cancelFirst));
            Assert.That(result.Position, Is.EqualTo(cancelFirst ? (Vector2?)null : Vector2.right));
        }

        [TestCase(0, true)]
        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(1, false)]
        public void DragUsesReleasePositionOnlyWhenReleasedBeforeConfirmation(int touchId, bool releaseFirst)
        {
            var input = new PointerTimeline();
            var key = (1, touchId);
            input.Record(1, key, PointerPhase.Began, Slider);
            input.Record(1, key, PointerPhase.Moved, Vector2.left);
            if (releaseFirst)
                input.Record(1, key, PointerPhase.Ended, Vector2.right);
            input.Record(1, (2, 1), PointerPhase.Began, Confirm);
            if (!releaseFirst)
                input.Record(1, key, PointerPhase.Ended, Vector2.right);

            var result = input.Read(1, key).ResolveDrag(new Target(), input.ChangesAt(1).Count);
            Assert.That(result.Released, Is.EqualTo(releaseFirst));
            Assert.That(result.Position, Is.EqualTo(releaseFirst ? Vector2.right : Vector2.left));
        }

        [TestCase(2, true)]
        [TestCase(2, false)]
        [TestCase(0, true)]
        [TestCase(0, false)]
        public void ReplayedPressUsesOnlyItsOwnMovesAndRelease(int touchId, bool cancel)
        {
            var input = new PointerTimeline();
            var key = (1, touchId);
            input.Record(0, key, PointerPhase.Began, Blank);
            input.Record(1, key, PointerPhase.Ended, Blank);
            input.Record(1, key, PointerPhase.Began, Slider);
            input.Record(1, key, PointerPhase.Moved, Vector2.left);
            input.Record(1, (1, 3), PointerPhase.Began, Confirm);
            input.Record(1, key, PointerPhase.Moved, Vector2.right);
            input.Record(1, key, cancel ? PointerPhase.Canceled : PointerPhase.Ended, Slider);
            input.Record(1, key, PointerPhase.Began, Blank);
            input.Record(1, key, PointerPhase.Moved, Blank);

            var first = input.Read(1, key);
            Assert.That(first.TryEarlierPress(1, out _), Is.False);
            Assert.That(first.TryEarlierPress(1, out var replay, includeReusedPress: true), Is.True);
            Assert.That(replay.Up, Is.EqualTo(5));
            Assert.That(replay.Canceled, Is.EqualTo(cancel));
            Assert.That(replay.Move, Is.EqualTo(4));
            Assert.That(replay.LastMoveBefore(replay.DragEndBefore(new Target(), replay.Changes.Count)), Is.EqualTo(Vector2.left));
            Assert.That(input.Read(1, key).Up, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReusedIdCannotReplaceFirstCycleOrInheritItsRelease(bool cancel)
        {
            var input = new PointerTimeline();
            input.Record(0, (1, 2), PointerPhase.Began, Confirm);
            int serial = input.Read(0, (1, 2)).Serial;
            input.Record(1, (1, 2), cancel ? PointerPhase.Canceled : PointerPhase.Ended, Confirm);
            input.Record(1, (1, 2), PointerPhase.Began, Blank);
            input.Record(1, (1, 2), PointerPhase.Moved, Confirm);
            var first = input.Read(1, (1, 2));
            Assert.That(first.Serial, Is.EqualTo(serial));
            Assert.That(first.Up, Is.Zero);
            Assert.That(first.Move, Is.EqualTo(-1));
            Assert.That(first.TryEarlierPress(1, out _), Is.False);
            Assert.That(first.Changes[1].Serial, Is.GreaterThan(first.Serial));
            var second = input.Read(2, (1, 2));
            Assert.That(second.Serial, Is.GreaterThan(serial));
            Assert.That(second.Up, Is.EqualTo(-1));
            input.Record(2, (1, 2), PointerPhase.Ended, Confirm);
            Assert.That(input.Read(2, (1, 2)).Serial, Is.EqualTo(second.Serial));
        }

        [Test]
        public void LaterTouchMustFollowReleaseOnTheSameDeviceAndId()
        {
            var input = new PointerTimeline();
            foreach (var key in new[] { (1, 7), (1, 8), (2, 7) })
            {
                input.Record(1, key, PointerPhase.Began, Slider);
                input.Record(1, key, PointerPhase.Ended, Slider);
                if (key != (1, 7))
                    input.Record(1, key, PointerPhase.Began, Confirm);
            }

            Assert.That(input.Read(1, (1, 7)).HasLaterTouch, Is.False);
            input.Record(1, (1, 7), PointerPhase.Began, Slider);
            Assert.That(input.Read(1, (1, 7)).HasLaterTouch, Is.True);
            Assert.That(input.Read(2, (1, 7)).HasLaterTouch, Is.False);
        }

        [Test]
        public void DeviceInterruptionCancelsOnlyItsLivePress()
        {
            var input = new PointerTimeline();
            input.Record(4, (7, 1), PointerPhase.Began, Slider);
            input.Record(4, (8, 1), PointerPhase.Began, Slider);
            int original = input.Read(4, (7, 1)).Serial;
            int other = input.Read(4, (8, 1)).Serial;
            input.Interrupt(5, 7);
            input.Interrupt(5, 7);
            var cancel = input.Read(5, (7, 1));
            Assert.That(cancel.Serial, Is.EqualTo(original));
            Assert.That(cancel.Changes.Count, Is.EqualTo(1));
            Assert.That(cancel.Changes[cancel.Up].Phase, Is.EqualTo(PointerPhase.Canceled));
            Assert.That(cancel.CompletedBefore(new Target(), 1), Is.False);
            Assert.That(input.Read(5, (8, 1)).Serial, Is.EqualTo(other));
            Assert.That(input.Read(5, (8, 1)).Up, Is.EqualTo(-1));
            input.Record(6, (7, 1), PointerPhase.Began, Confirm);
            Assert.That(input.Read(6, (7, 1)).Serial, Is.GreaterThan(other));
        }

        [Test]
        public void ResetRejectsDelayedMouseReleaseUntilTheNextPress()
        {
            var input = new PointerTimeline();
            var mouse = (3, 0);
            input.Record(1, mouse, PointerPhase.Began, Confirm);
            input.Interrupt(1, mouse.Item1, resetWhilePressed: true);
            input.Record(2, mouse, PointerPhase.Ended, Confirm);
            Assert.That(input.Read(2, mouse).Canceled, Is.True);
            Assert.That(input.Read(2, mouse).Released, Is.False);
            Assert.That(input.Read(2, (4, 0)).Canceled, Is.False);
            input.Record(3, mouse, PointerPhase.Began, Confirm);
            input.Record(3, mouse, PointerPhase.Ended, Confirm);
            Assert.That(input.Read(3, mouse).Released, Is.True);
        }

        [Test]
        public void FirstSampleOfFrameZeroIsNotAlreadyOccupied()
        {
            var input = new PointerTimeline();
            input.Record(0, (1, 2), PointerPhase.Began, Slider);
            var field = new ExclusivePressOrder();
            Assert.That(field.TryCapture(input.Read(0, (1, 2)), new Target(), false), Is.True);
        }

        [Test]
        public void RepeatedActionEdgesDoNotCreateNewPhysicalReleases()
        {
            var input = new PointerTimeline();
            input.Record(1, (3, 1), PointerPhase.Began, Slider);
            input.Record(1, (3, 1), PointerPhase.Ended, Slider);
            input.Record(1, (3, 2), PointerPhase.Began, Confirm);
            input.Record(1, (3, 1), PointerPhase.Ended, Slider);
            Assert.That(input.ChangesAt(1).Count, Is.EqualTo(3));
            Assert.That(input.Read(1, (3, 1)).Up, Is.EqualTo(1));
        }

        [Test]
        public void ThreeFingerTapsMatchPhysicalOrderForEveryDispatchOrder()
        {
            // Positive = Down, negative = Up. Enumerate all 90 physical orders
            // preserving each finger's Down before Up, then all six slot orders.
            int checkedOrders = 0;
            var sequence = new int[6];
            var state = new int[4];
            void Visit(int index)
            {
                if (index == sequence.Length)
                {
                    CheckTapSequence(sequence);
                    checkedOrders++;
                    return;
                }
                for (int id = 1; id <= 3; id++)
                {
                    if (state[id] == 2)
                        continue;
                    sequence[index] = state[id] == 0 ? id : -id;
                    state[id]++;
                    Visit(index + 1);
                    state[id]--;
                }
            }
            Visit(0);
            Assert.That(checkedOrders, Is.EqualTo(90));
        }

        private static void CheckTapSequence(int[] sequence)
        {
            // Independent reference behavior: one owner until its physical Up.
            var expected = new List<int>();
            var input = new PointerTimeline();
            int owner = 0;
            foreach (int edge in sequence)
            {
                if (edge > 0 && owner == 0)
                    owner = edge;
                else if (edge == -owner)
                {
                    expected.Add(owner);
                    owner = 0;
                }
                var phase = edge > 0 ? PointerPhase.Began : PointerPhase.Ended;
                input.Record(1, (2, System.Math.Abs(edge)), phase, Slider);
            }
            foreach (int[] order in DispatchOrders)
            {
                var field = new ExclusivePressOrder();
                var queue = new PointerDispatchQueue();
                var taps = new List<int>();
                foreach (int id in order)
                {
                    var press = input.Read(1, (2, id));
                    if (field.TryCapture(press, new Target(), false, id))
                        field.Released(press);
                    else if (!field.TakeTap(1, (id, press.Serial), out _))
                        continue;
                    Assert.That(field.TakeTap(1, (id, press.Serial), out _), Is.False);
                    queue.Add(1, press.Up, () => taps.Add(id));
                }
                queue.Flush(1);
                queue.Flush(1);
                Assert.That(taps, Is.EqualTo(expected),
                    $"events {string.Join(",", sequence)}, dispatch {string.Join(",", order)}");
            }
        }

        [Test]
        public void RejectedContactNeverBlocksTheNextDrag()
        {
            var input = new PointerTimeline();
            input.Record(1, (1, 1), PointerPhase.Began, Slider);
            input.Record(1, (1, 2), PointerPhase.Began, Slider);
            input.Record(1, (1, 1), PointerPhase.Ended, Slider);
            input.Record(1, (1, 3), PointerPhase.Began, Slider);
            foreach (int[] order in DispatchOrders)
            {
                var field = new ExclusivePressOrder();
                int owner = 0;
                foreach (int id in order)
                {
                    if (field.TryCapture(input.Read(1, (1, id)), new Target(), owner != 0, id))
                        owner = id;
                }
                Assert.That(owner, Is.EqualTo(3));
                Assert.That(field.TakeTap(1, (2, input.Read(1, (1, 2)).Serial), out _), Is.False);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ConfirmationFreezesOnlySubsequentMovement(bool mouse)
        {
            var input = new PointerTimeline();
            input.Record(1, (1, 1), PointerPhase.Began, Slider);
            input.Record(2, (1, 1), PointerPhase.Moved, Vector2.right);
            input.Record(2, (2, mouse ? 0 : 2), mouse ? PointerPhase.Hover : PointerPhase.Began, Confirm);
            input.Record(2, (2, mouse ? 0 : 2), mouse ? PointerPhase.Hover : PointerPhase.Moved, Blank);
            input.Record(2, (1, 1), PointerPhase.Moved, Vector2.left);
            input.Record(2, (1, 1), PointerPhase.Ended, Slider);
            var drag = input.Read(2, (1, 1));
            Assert.That(drag.LastMoveBefore(drag.DragEndBefore(new Target(), drag.Up)), Is.EqualTo(Vector2.right));
            Assert.That(drag.CompletedBefore(new Target(), drag.Changes.Count), Is.False);
        }

        [Test]
        public void ClosingPageDuringFlushDiscardsRemainingInputAndAllowsANewPage()
        {
            var queue = new PointerDispatchQueue();
            queue.Add(1, 1, () => Assert.Fail("stale frame"));
            queue.Add(2, 2, () => Assert.Fail("previous page"));
            queue.Add(2, 1, queue.Cancel);
            queue.Flush(2);
            int count = 0;
            queue.Add(2, 3, () => count++);
            queue.Flush(2);
            Assert.That(count, Is.EqualTo(1));
        }
    }
}
