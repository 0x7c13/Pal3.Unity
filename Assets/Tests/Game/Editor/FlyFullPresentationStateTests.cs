// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class FlyFullPresentationStateTests
    {
        [Test]
        public void FlyFullNativeLiteralCoordinatesAndHeadingsUseTheOriginalFullField()
        {
            Assert.That(FlyPresentationState.ToBoard(new Vector2(400, 300)), Is.EqualTo(Vector2.zero));
            Assert.That(FlyPresentationState.ToBoard(Vector2.zero), Is.EqualTo(new Vector2(-400, 300)));
            Assert.That(FlyPresentationState.ToBoard(new Vector2(800, 600)), Is.EqualTo(new Vector2(400, -300)));
            Rect result = FlyPresentationState.ToBoardRect(new Rect(300, 158, 132, 132));
            Assert.That(result.center, Is.EqualTo(new Vector2(-34, 76)));
            Assert.That(result.size, Is.EqualTo(new Vector2(132, 132)));
            // Original28/56 compare CENTRES, not centre minus sprite16.
            Assert.That(FlyPresentationState.EdgeX, Is.EqualTo(372));
            Assert.That(FlyPresentationState.EdgeY, Is.EqualTo(272));
            Assert.That(FlyPresentationState.DeadY, Is.EqualTo(-244));
            Assert.That(FlyPresentationState.ToBoard(new Vector2(772, 28)), Is.EqualTo(new Vector2(372, 272)));
            Assert.That(FlyPresentationState.ToBoard(new Vector2(28, 572)), Is.EqualTo(new Vector2(-372, -272)));
            Assert.That(FlyPresentationState.ToBoard(new Vector2(400, 544)).y, Is.EqualTo(-244));
            // The actual atlas points UP. This is deliberate modern feedback,
            // not the original nonstandard acos or duplicate-child update.
            Assert.That(FlyPresentationState.Heading(Vector2.up), Is.EqualTo(0).Within(.0001));
            Assert.That(FlyPresentationState.Heading(Vector2.right), Is.EqualTo(-90).Within(.0001));
            Assert.That(FlyPresentationState.Heading(Vector2.down), Is.EqualTo(180).Within(.0001));
            Assert.That(FlyPresentationState.Heading(Vector2.left), Is.EqualTo(90).Within(.0001));
        }

        [Test]
        public void FlyFullNativeNoteUsesLiteralCosineRectsAndANewCompletionInputFrame()
        {
            var state = new FlyPresentationState(2);
            Assert.That(state.ResultVisible, Is.False);
            Assert.That(state.CanConfirm(999), Is.False);
            state.BeginResult(20);
            Assert.That(state.ResultVisible, Is.True);
            Assert.That(state.NoteRect, Is.EqualTo(new Rect(350, 208, 32, 32)));
            state.Advance(1, 20); // Interval preceding this birth may not open it.
            Assert.That(state.ResultElapsed, Is.Zero);
            Assert.That(state.CanConfirm(20), Is.False);
            state.Advance(.25f, 21);
            Rect quarter = state.NoteRect;
            Assert.That(quarter.xMin, Is.EqualTo(325).Within(1));
            Assert.That(quarter.yMin, Is.EqualTo(183).Within(1));
            Assert.That(quarter.xMax, Is.EqualTo(407).Within(1));
            Assert.That(quarter.yMax, Is.EqualTo(265).Within(1));
            Assert.That(state.CanConfirm(999), Is.False);
            state.BeginResult(999); // Duplicate begin cannot restart the owner.
            Assert.That(state.ResultElapsed, Is.EqualTo(.25f));
            state.Advance(.25f, 22);
            Assert.That(state.NoteRect, Is.EqualTo(new Rect(300, 158, 132, 132)));
            Assert.That(state.CanConfirm(22), Is.False);
            Assert.That(state.CanConfirm(23), Is.True);
            state.Advance(10, 23);
            Assert.That(state.ResultElapsed, Is.EqualTo(.5f));
            Assert.That(state.CanConfirm(24), Is.True);
        }

        [Test]
        public void FlyFullNativeCostUsesOwnedElapsedAndZeroCostNeverAppears()
        {
            var zero = new FlyPresentationState(0);
            Assert.That(zero.CostVisible, Is.False);
            zero.Advance(1, 1);
            Assert.That(zero.CostVisible, Is.False);
            var positive = new FlyPresentationState(2);
            Assert.That(positive.CostVisible, Is.True);
            Assert.That(positive.CostAlpha, Is.EqualTo(1).Within(.0001));
            positive.Advance(0, 1);
            Assert.That(positive.Elapsed, Is.Zero);
            positive.Advance(.3f, 2);
            Assert.That(positive.CostVisible, Is.True);
            Assert.That(positive.CostAlpha, Is.LessThan(.75f).And.GreaterThan(0));
            positive.Advance(2, 3);
            Assert.That(positive.Elapsed, Is.EqualTo(2.3f).Within(.0001));
            Assert.That(positive.CostVisible, Is.False);
            var result = new FlyPresentationState(1);
            result.BeginResult(4);
            Assert.That(result.CostVisible, Is.False);
            Assert.Throws<ArgumentOutOfRangeException>(() => result.Advance(float.NaN, 5));
            Assert.That(result.Elapsed, Is.Zero);
        }
    }
}
#endif
