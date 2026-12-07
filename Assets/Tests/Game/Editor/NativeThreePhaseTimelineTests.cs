// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using Kind = Scene.SceneObjects.NativeThreePhaseActionTimeline.Kind;

    public sealed class NativeThreePhaseTimelineTests
    {
        [Test]
        public void InstantEndDependenciesRunInSlotOrderDuringOnePoll()
        {
            var timeline = new NativeThreePhaseActionTimeline();
            var trace = new List<Kind>();
            foreach (Kind kind in new[] { Kind.Approach, Kind.Check, Kind.Disable, Kind.Rotation, Kind.Bridge, Kind.Enable })
            {
                Kind current = kind;
                timeline.Add(current, () =>
                {
                    trace.Add(current);
                    return true;
                });
            }
            timeline.Tick(0f);
            Assert.That(trace, Is.EqualTo(new[] { Kind.Approach, Kind.Check, Kind.Disable, Kind.Rotation, Kind.Bridge, Kind.Enable }));
            Assert.That(timeline.HasGroup, Is.False);
        }

        [Test]
        public void RunningCheckPreventsRotationAndInstantTailStartsOnItsCompletionPoll()
        {
            var timeline = new NativeThreePhaseActionTimeline();
            var trace = new List<Kind>();
            bool checkFinished = false;
            timeline.Add(Kind.Approach, () => true);
            timeline.Add(Kind.Check, () =>
            {
                trace.Add(Kind.Check);
                return checkFinished;
            });
            timeline.Add(Kind.Rotation, () =>
            {
                trace.Add(Kind.Rotation);
                return true;
            });
            timeline.Tick(.1f);
            Assert.That(trace, Is.EqualTo(new[] { Kind.Check }));
            checkFinished = true;
            timeline.Tick(.2f);
            Assert.That(trace, Is.EqualTo(new[] { Kind.Check, Kind.Check, Kind.Rotation }));
            Assert.That(timeline.HasGroup, Is.False);
            Assert.That(timeline.Clock, Is.EqualTo(.3f).Within(.00001f));
        }

        [Test]
        public void FailedApproachLeavesARealHoleAndPendingPhaseUntilExplicitClear()
        {
            var timeline = new NativeThreePhaseActionTimeline();
            int tailPolls = 0;
            timeline.Add(Kind.Approach, () =>
            {
                timeline.Remove(Kind.Check);
                timeline.Remove(Kind.Disable);
                timeline.Remove(Kind.Enable);
                return true;
            });
            foreach (Kind kind in new[] { Kind.Check, Kind.Disable, Kind.Rotation, Kind.Bridge, Kind.Enable })
                timeline.Add(kind, () =>
                {
                    tailPolls++;
                    return true;
                });
            timeline.Tick(.25f);
            timeline.Tick(.75f);
            Assert.That(tailPolls, Is.Zero, "A removed Check is a scan-stopping hole, not a slot to skip.");
            Assert.That(timeline.HasGroup, Is.True);
            Assert.That(timeline.HasPendingActions, Is.True);
            Assert.That(timeline.IsBlockedByHole, Is.True);
            Assert.That(timeline.Contains(Kind.Check), Is.False);
            Assert.That(timeline.Contains(Kind.Rotation), Is.True);
            Assert.That(timeline.Contains(Kind.Bridge), Is.True);
            timeline.Clear();
            Assert.That(timeline.HasGroup, Is.False);
            Assert.That(timeline.Clock, Is.EqualTo(1f), "ClearChain does not rewind the object's clock.");
            bool retry = false;
            timeline.Add(Kind.Approach, () => retry = true);
            timeline.Tick(0f);
            Assert.That(retry, Is.True);
            Assert.That(tailPolls, Is.Zero);
        }

        [Test]
        public void ReplacedGenerationCannotPollNewSlotsFromAnOldCallback()
        {
            var timeline = new NativeThreePhaseActionTimeline();
            int oldPolls = 0, newPolls = 0;
            timeline.Add(Kind.Approach, () =>
            {
                timeline.Clear();
                timeline.Add(Kind.Enable, () =>
                {
                    newPolls++;
                    return true;
                });
                return false;
            });
            timeline.Add(Kind.Check, () =>
            {
                oldPolls++;
                return true;
            });
            timeline.Tick(0f);
            Assert.That(oldPolls, Is.Zero);
            Assert.That(newPolls, Is.Zero);
            timeline.Tick(0f);
            Assert.That(newPolls, Is.EqualTo(1));
            Assert.That(oldPolls, Is.Zero);
        }
    }
}
#endif
