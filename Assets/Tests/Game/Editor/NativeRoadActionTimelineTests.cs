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

    public sealed class NativeRoadActionTimelineTests
    {
        [Test]
        public void PositiveDelayStartsLinkedBeforeTheMotionEnds()
        {
            var timeline = new NativeRoadActionTimeline();
            var events = new List<string>();
            bool motionDone = false;
            timeline.Begin(() =>
            {
                events.Add("sound");
                return true;
            },
                () =>
                {
                    events.Add("motion");
                    return motionDone;
                }, .2f,
                () =>
                {
                    events.Add("linked");
                    return true;
                });
            timeline.Tick(.1f);
            timeline.Tick(.1f);
            Assert.That(events, Is.EqualTo(new[] { "sound", "motion", "motion" }));
            timeline.Tick(.1f);
            Assert.That(events[^1], Is.EqualTo("linked"));
            Assert.That(timeline.HasPendingActions, Is.True, "The linked callback does not wait for the running motion.");
            motionDone = true;
            timeline.Tick(0);
            Assert.That(timeline.HasPendingActions, Is.False);
        }

        [Test]
        public void ZeroDeltaStillPollsRunningSlotsAndCanStartZeroDelayLinks()
        {
            var timeline = new NativeRoadActionTimeline();
            int motionPolls = 0, links = 0;
            timeline.Begin(() => true, () =>
            {
                motionPolls++;
                return false;
            }, 0,
                () =>
                {
                    links++;
                    return true;
                });
            timeline.Tick(0);
            timeline.Tick(0);
            Assert.That(motionPolls, Is.EqualTo(2));
            Assert.That(links, Is.EqualTo(1));
            Assert.That(timeline.Clock, Is.Zero);
        }

        [Test]
        public void AppendedAnimationCanRunWhileAnEarlierStartedLinkIsDoneAndMotionEnds()
        {
            var timeline = new NativeRoadActionTimeline();
            bool endMotion = false;
            int animationPolls = 0;
            timeline.Begin(() => true, () =>
            {
                if (!endMotion)
                    return false;
                timeline.AppendRunning(() =>
                {
                    animationPolls++;
                    return false;
                });
                return true;
            }, 0, () => true);
            timeline.Tick(.1f);
            endMotion = true;
            timeline.Tick(.1f);
            Assert.That(animationPolls, Is.EqualTo(1), "Native scans newly added later slots in the same object Update.");
            Assert.That(timeline.HasPendingActions, Is.True);
        }

        [Test]
        public void WaitingPreviousSlotDefersEvenADirectlyActivatedAnimationSlot()
        {
            var timeline = new NativeRoadActionTimeline();
            int animations = 0;
            timeline.Begin(() => true, () =>
            {
                timeline.AppendRunning(() =>
                {
                    animations++;
                    return true;
                });
                return true;
            }, .3f, () => true);
            timeline.Tick(0);
            Assert.That(animations, Is.Zero);
            timeline.Tick(.3f);
            Assert.That(animations, Is.EqualTo(1));
            Assert.That(timeline.HasPendingActions, Is.False);
        }

        [Test]
        public void ClearingFromACallbackCannotRunTheRemovedGenerationOrResetTheClock()
        {
            var timeline = new NativeRoadActionTimeline();
            int oldMotion = 0, newMotion = 0;
            timeline.Begin(() =>
            {
                timeline.Begin(() => true, () =>
                {
                    newMotion++;
                    return true;
                }, 0, null);
                return true;
            }, () =>
            {
                oldMotion++;
                return true;
            }, 0, null);
            timeline.Tick(.25f);
            Assert.That(oldMotion, Is.Zero);
            Assert.That(newMotion, Is.Zero);
            Assert.That(timeline.Clock, Is.EqualTo(.25f));
            timeline.Tick(0);
            Assert.That(newMotion, Is.EqualTo(1));
            Assert.That(timeline.Clock, Is.EqualTo(.25f));
        }
    }
}
#endif
