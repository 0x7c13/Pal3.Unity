// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class GhostHuntEditingCursorTests
    {
        [Test]
        public void EditingCursorMovesFreelyAtHighFrameRateAndClampsToMapBounds()
        {
            Vector3 start = new(0f, 1f, 0f);
            Vector3 moved = GhostHuntRound.MoveBoundedEditingCursor(
                start, Vector2.right, 15f, 1f / 60f, -10f, 10f, -8f, 8f,
                pos => pos.x * 0.5f);

            Assert.That(moved.x, Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(moved.z, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(moved.y, Is.EqualTo(0.125f).Within(1e-5f));

            // Pushing diagonally against a map border clamps the blocked axis while sliding along the free axis.
            Vector3 nearCorner = new(9.9f, 0f, 0f);
            Vector3 clamped = GhostHuntRound.MoveBoundedEditingCursor(
                nearCorner, new Vector2(1f, 1f).normalized, 15f, 0.05f, -10f, 10f, -8f, 8f,
                _ => 2.5f);

            Assert.That(clamped.x, Is.EqualTo(10f).Within(1e-5f));
            Assert.That(clamped.z, Is.GreaterThan(0.5f));
            Assert.That(clamped.y, Is.EqualTo(2.5f).Within(1e-5f));

            // Zero direction or zero delta leaves position untouched.
            Assert.That(GhostHuntRound.MoveBoundedEditingCursor(
                start, Vector2.zero, 15f, 0.05f, -10f, 10f, -8f, 8f, _ => 99f), Is.EqualTo(start));
            Assert.That(GhostHuntRound.MoveBoundedEditingCursor(
                start, Vector2.up, 15f, 0f, -10f, 10f, -8f, 8f, _ => 99f), Is.EqualTo(start));
        }
    }
}
#endif
