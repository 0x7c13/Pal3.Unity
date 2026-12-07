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

    public sealed class FlySwatterStateTests
    {
        // Vectors are FLY CENTER relative to AIM, not the reverse. Independent
        // literal face [-32,13]x[-16,29], fly [-16,16]x[-16,16], up-Y.
        [TestCase(35f, 0f, false)]
        [TestCase(-45f, 0f, true)]
        [TestCase(0f, -35f, false)]
        [TestCase(0f, 40f, true)]
        [TestCase(-10f, 7f, true)] // Deliberate modern full-containment correction.
        [TestCase(29f, 0f, false)]
        [TestCase(-48f, 0f, false)]
        [TestCase(0f, 45f, false)]
        [TestCase(0f, -32f, false)]
        [TestCase(28.75f, 0f, true)]
        [TestCase(-47.75f, 0f, true)]
        [TestCase(0f, 44.75f, true)]
        [TestCase(0f, -31.75f, true)]
        public void LiteralOffsetFacesUseUpYPositiveAreaAndDoNotScaleWithTheBoard(float x, float y, bool expected)
        {
            Vector2 relative = new(x, y);
            Assert.That(FlySwatterState.Hits(Vector2.zero, relative), Is.EqualTo(expected));
            Vector2 origin = new(137, -83);
            Assert.That(FlySwatterState.Hits(origin, origin + relative), Is.EqualTo(expected),
                "Common translation cannot change logical hit geometry.");
        }

        [Test]
        public void VisualFeedbackAcceptsASecondPressBeforeBothOneHundredAndOneHundredEightyMilliseconds()
        {
            var state = new FlySwatterState();
            Assert.That(state.Press(new Vector2(90, 30)), Is.True);
            Assert.That(state.IsPressed, Is.True);
            state.Advance(1f / 16);
            Assert.That(state.IsPressed, Is.True);
            Assert.That(state.Press(new Vector2(-30, 20)), Is.True, "62.5ms is feedback, never a second-input veto.");
            Assert.That(state.Aim, Is.EqualTo(new Vector2(-30, 20)));
            Assert.That(state.FeedbackRemaining, Is.EqualTo(.1f).Within(.000001f));
            state.Advance(3f / 32);
            Assert.That(state.IsPressed, Is.True);
            state.Advance(1f / 64);
            Assert.That(state.IsPressed, Is.False);
            Assert.That(state.IsVisible, Is.True);
            Assert.That(state.Press(Vector2.zero), Is.True);
        }

        [Test]
        public void LeavingHidesButDoesNotRetireVirtualAimAndFinishRejectsEveryLateInput()
        {
            var state = new FlySwatterState();
            state.MoveTo(new Vector2(71, -19));
            state.Hide();
            Assert.That(state.IsVisible, Is.False);
            Assert.That(state.IsFinished, Is.False);
            Assert.That(state.Press(new Vector2(12, 8)), Is.True);
            Assert.That(state.IsVisible, Is.True);
            state.Finish();
            state.MoveTo(new Vector2(99, 99));
            Assert.That(state.Press(Vector2.one), Is.False);
            state.Advance(10);
            state.Hide();
            state.Finish();
            Assert.That(state.Aim, Is.EqualTo(new Vector2(12, 8)));
            Assert.That(state.IsFinished, Is.True);
            Assert.That(state.IsVisible || state.IsPressed, Is.False);
            Assert.That(state.FeedbackRemaining, Is.Zero);
        }
    }
}
#endif
