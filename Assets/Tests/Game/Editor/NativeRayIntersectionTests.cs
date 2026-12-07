// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using GamePlay;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class NativeRayIntersectionTests
    {
        [Test]
        public void NonparallelNativeSlabsRejectBehindAndMissedIntersections()
        {
            Assert.That(NativeRayIntersection.HitAabb(new Ray(Vector3.one * -10f, Vector3.one),
                -Vector3.one, Vector3.one), Is.True);
            Assert.That(NativeRayIntersection.HitAabb(new Ray(Vector3.one * -10f, -Vector3.one),
                -Vector3.one, Vector3.one), Is.False);
            Assert.That(NativeRayIntersection.HitAabb(new Ray(new Vector3(-10f, -20f, -30f), Vector3.one),
                -Vector3.one, Vector3.one), Is.False);
        }

        [Test]
        public void ParallelNativeBranchKeepsItsOriginalOriginAndBehindBehavior()
        {
            Assert.That(NativeRayIntersection.HitAabb(new Ray(new Vector3(2f, 0f, 0f), Vector3.right),
                -Vector3.one, Vector3.one), Is.True,
                "The native parallel branch does not reject a box behind the ray origin.");
            Assert.That(NativeRayIntersection.HitAabb(new Ray(new Vector3(2f, 2f, 0f), Vector3.right),
                -Vector3.one, Vector3.one), Is.False);
            Assert.That(NativeRayIntersection.HitAabb(new Ray(new Vector3(0f, 2f, 0f), Vector3.up),
                -Vector3.one, Vector3.one), Is.True);
            Assert.That(NativeRayIntersection.HitAabb(new Ray(new Vector3(0f, 0f, 2f), Vector3.forward),
                -Vector3.one, Vector3.one), Is.True);
        }

        [Test]
        public void ObbInverseKeepsTranslationRotationAndNonuniformScale()
        {
            Matrix4x4 transform = Matrix4x4.Translate(new Vector3(10f, 20f, 30f)) *
                Matrix4x4.Rotate(new Quaternion(0f, .38268343f, 0f, .92387953f)) * Matrix4x4.Scale(new Vector3(2f, 3f, 4f));
            var ray = new Ray(transform.MultiplyPoint3x4(Vector3.one * -10f),
                transform.MultiplyVector(Vector3.one));
            Assert.That(NativeRayIntersection.HitObb(ray, Vector3.one * 2f, transform), Is.True);
            ray = new Ray(transform.MultiplyPoint3x4(new Vector3(-10f, -20f, -30f)),
                transform.MultiplyVector(Vector3.one));
            Assert.That(NativeRayIntersection.HitObb(ray, Vector3.one * 2f, transform), Is.False);
            Assert.That(NativeRayIntersection.HitObb(ray, Vector3.one, Matrix4x4.Scale(Vector3.zero)), Is.False);
        }
    }
}
