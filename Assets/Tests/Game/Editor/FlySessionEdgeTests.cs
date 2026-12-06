// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class FlySessionEdgeTests
    {
        [Test]
        public void RightEdgeOvershootThenShorterInwardFrameDoesNotDoubleCountOrEscapeEarly()
        {
            Vector2 position = new(371.9f, 0f);
            Vector2 target = new(390f, 0f);
            int edges = 0;
            bool gone = false;

            FlySession.StepLiveFly(ref position, ref target, .8f, .02f, ref edges, ref gone, () => new Vector2(390f, 0f));

            Assert.That(edges, Is.EqualTo(1));
            Assert.That(gone, Is.False);
            Assert.That(target, Is.EqualTo(Vector2.zero));
            Assert.That(position.x, Is.EqualTo(FlyPresentationState.EdgeX));

            FlySession.StepLiveFly(ref position, ref target, .8f, .016f, ref edges, ref gone, () => new Vector2(390f, 0f));

            Assert.That(edges, Is.EqualTo(1), "Returning inward after a larger overshoot frame must not count a second edge.");
            Assert.That(gone, Is.False);
            Assert.That(position.x, Is.LessThan(FlyPresentationState.EdgeX));
        }

        [TestCase(371.9f, 40f, 395f, 40f)]
        [TestCase(-371.9f, -40f, -395f, -40f)]
        [TestCase(40f, 271.9f, 40f, 295f)]
        [TestCase(-40f, -271.9f, -40f, -295f)]
        public void VariableDeltaOvershootOnEachBoundaryCountsOnlyOnceAndSecondRealEdgeEscapes(
            float startX, float startY, float targetX, float targetY)
        {
            Vector2 position = new(startX, startY);
            Vector2 target = new(targetX, targetY);
            int edges = 0;
            bool gone = false;

            FlySession.StepLiveFly(ref position, ref target, .8f, .025f, ref edges, ref gone, () => Vector2.zero);

            Assert.That(edges, Is.EqualTo(1));
            Assert.That(gone, Is.False);
            Assert.That(target, Is.EqualTo(Vector2.zero));
            Assert.That(position.x, Is.InRange(-FlyPresentationState.EdgeX, FlyPresentationState.EdgeX));
            Assert.That(position.y, Is.InRange(-FlyPresentationState.EdgeY, FlyPresentationState.EdgeY));

            FlySession.StepLiveFly(ref position, ref target, .8f, .012f, ref edges, ref gone, () => Vector2.zero);

            Assert.That(edges, Is.EqualTo(1));
            Assert.That(gone, Is.False);
            Assert.That(position.x, Is.GreaterThan(-FlyPresentationState.EdgeX).And.LessThan(FlyPresentationState.EdgeX));
            Assert.That(position.y, Is.GreaterThan(-FlyPresentationState.EdgeY).And.LessThan(FlyPresentationState.EdgeY));

            target = new Vector2(targetX, targetY);
            FlySession.StepLiveFly(ref position, ref target, .8f, .05f, ref edges, ref gone, () => Vector2.zero);

            Assert.That(edges, Is.EqualTo(2));
            Assert.That(gone, Is.True);
        }

        [Test]
        public void DirectionSpecificEdgePredicatePreservesNativeBoundaryInequalitiesAndIgnoresInwardMotion()
        {
            Assert.That(FlySession.HitEdge(new Vector2(372f, 0f), new Vector2(1f, 0f)), Is.False,
                "Native right edge is strictly greater than EdgeX.");
            Assert.That(FlySession.HitEdge(new Vector2(372.01f, 0f), new Vector2(1f, 0f)), Is.True);
            Assert.That(FlySession.HitEdge(new Vector2(372.092f, 0f), new Vector2(-.768f, 0f)), Is.False,
                "Inward left motion while still outside right edge must not trigger.");

            Assert.That(FlySession.HitEdge(new Vector2(-372f, 0f), new Vector2(-1f, 0f)), Is.True,
                "Native left edge is less than or equal to -EdgeX.");
            Assert.That(FlySession.HitEdge(new Vector2(-372.5f, 0f), new Vector2(.5f, 0f)), Is.False);

            Assert.That(FlySession.HitEdge(new Vector2(0f, 272f), new Vector2(0f, 1f)), Is.True,
                "Native top edge is greater than or equal to EdgeY.");
            Assert.That(FlySession.HitEdge(new Vector2(0f, 272.5f), new Vector2(0f, -.5f)), Is.False);

            Assert.That(FlySession.HitEdge(new Vector2(0f, -272f), new Vector2(0f, -1f)), Is.True,
                "Native bottom edge is less than or equal to -EdgeY.");
            Assert.That(FlySession.HitEdge(new Vector2(0f, -272.5f), new Vector2(0f, .5f)), Is.False);

            Assert.That(FlySession.HitEdge(new Vector2(-372f, 272f), Vector2.zero), Is.False,
                "Zero motion must not count an edge.");
        }
    }
}
#endif
