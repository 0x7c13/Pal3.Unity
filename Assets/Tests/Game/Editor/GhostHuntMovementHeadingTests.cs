// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class GhostHuntMovementHeadingTests
    {
        [Test]
        public void ZeroHorizontalDisplacementPreservesExistingHeading()
        {
            Vector3 start = new(12.34f, 1.5f, -5.67f);
            Assert.That(GhostHuntRound.TryComputeMovementHeading(start, start, out _, out _), Is.False);
            Assert.That(GhostHuntRound.TryComputeMovementHeading(start, new Vector3(start.x, 9.25f, start.z), out _, out _), Is.False,
                "Vertical ground change without horizontal displacement must not overwrite player yaw.");
        }

        [TestCase(0f, 1f, 0f)]
        [TestCase(1f, 0f, -90f)]
        [TestCase(0f, -1f, 180f)]
        [TestCase(-1f, 0f, 90f)]
        [TestCase(1f, 1f, -45f)]
        [TestCase(-1f, -1f, 135f)]
        public void AcceptedHorizontalDisplacementMatchesUnityRenderRotationAndNativeMirrorForward(
            float dx, float dz, float expectedYaw)
        {
            Vector3 start = new(3.5f, 0f, -2.25f);
            Vector3 end = start + new Vector3(dx, 0f, dz) * .25f;

            Assert.That(GhostHuntRound.TryComputeMovementHeading(start, end, out float yaw, out Vector3 aim), Is.True);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(yaw, expectedYaw)), Is.LessThan(.001f));
            Assert.That(aim.y, Is.Zero);
            Vector3 expectedDirection = new Vector3(dx, 0f, dz).normalized;
            Assert.That(Vector3.Dot(aim, expectedDirection), Is.GreaterThan(.99999f));

            Vector3 renderForward = Quaternion.Euler(0f, -yaw, 0f) * Vector3.forward;
            Assert.That(Vector3.Dot(renderForward.normalized, expectedDirection), Is.GreaterThan(.99999f),
                "Render rotation Quaternion.Euler(0, -yaw, 0) must face the accepted movement direction.");

            float radians = yaw * (MathF.PI / 180f);
            Vector3 mirrorUnityForward = new(-MathF.Sin(radians), 0f, MathF.Cos(radians));
            Assert.That(Vector3.Dot(mirrorUnityForward.normalized, expectedDirection), Is.GreaterThan(.99999f),
                "Mirror quad native forward (sin, 0, cos) reflected to Unity (-sin, 0, cos) must match movement direction.");
        }
    }
}
#endif
