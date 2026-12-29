// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Input;
    using NUnit.Framework;
    using UnityEngine;

    // Coordinates stand for controls. Tests require no scene, device or clock.
    public sealed class PointerTimelineTests
    {
        private static readonly Vector2 Slider = Vector2.zero;
        private static readonly Vector2 Confirm = Vector2.up;
        private static readonly Vector2 Blank = Vector2.down;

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
            Assert.That(first.Changes[1].Serial, Is.GreaterThan(first.Serial));
            var second = input.Read(2, (1, 2));
            Assert.That(second.Serial, Is.GreaterThan(serial));
            Assert.That(second.Up, Is.EqualTo(-1));
            input.Record(2, (1, 2), PointerPhase.Ended, Confirm);
            Assert.That(input.Read(2, (1, 2)).Serial, Is.EqualTo(second.Serial));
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
            Assert.That(cancel.Canceled, Is.True);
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
        public void CoalescingMovesPreservesDragDistanceAndCompetingTouch()
        {
            var input = new PointerTimeline();
            input.Record(0, (1, 1), PointerPhase.Began, Slider);
            input.Record(0, (1, 1), PointerPhase.Moved, Blank, distanceSquared: 400);
            input.Record(0, (1, 1), PointerPhase.Moved, Slider);
            input.Record(0, (1, 2), PointerPhase.Began, Confirm);
            input.Record(0, (1, 2), PointerPhase.Ended, Blank);
            input.Record(0, (1, 1), PointerPhase.Ended, Slider);
            var primary = input.Read(0, (1, 1));
            Assert.That(primary.MaxDistanceSquared, Is.EqualTo(400));
            Assert.That(primary.Down, Is.Zero);
            Assert.That(primary.Up, Is.EqualTo(4));
            Assert.That(primary.Changes[2].Phase, Is.EqualTo(PointerPhase.Began));
            Assert.That(primary.Changes[2].Position, Is.EqualTo(Confirm));
        }
    }
}
