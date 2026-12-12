// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Actor;
    using NUnit.Framework;

    public sealed class ActorScaleAnimationTests
    {
        [Test]
        public void ScaleFollowsNativeCurveAndReplacementStartsAtCurrentValue()
        {
            var scale = new ActorScaleAnimation(1f);
            scale.ChangeTo(0.3f);
            Assert.That(scale.Target, Is.EqualTo(0.3f));
            scale.Advance(0.5f);
            Assert.That(scale.Current, Is.EqualTo(0.897487f).Within(0.000001f));
            scale.Advance(0.5f);
            Assert.That(scale.Current, Is.EqualTo(0.65f).Within(0.000001f));
            scale.Advance(0.5f);
            Assert.That(scale.Current, Is.EqualTo(0.402513f).Within(0.000001f));
            scale.Advance(0.5f);
            Assert.That(scale.Current, Is.EqualTo(0.3f));
            Assert.That(scale.IsRunning, Is.False);

            scale.ChangeTo(1f);
            scale.Advance(1f);
            float midpoint = scale.Current;
            scale.ChangeTo(0.5f);
            Assert.That(scale.Current, Is.EqualTo(midpoint));
            scale.Advance(1f);
            Assert.That(scale.Current, Is.EqualTo((midpoint + 0.5f) * 0.5f).Within(0.000001f));
            scale.Advance(4f);
            Assert.That(scale.Current, Is.EqualTo(0.5f));
            Assert.That(scale.IsRunning, Is.False);
        }
    }
}
