// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using GamePlay;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class NativeActorInteractionGeometryTests
    {
        [Test]
        public void NativeRadiusUsesTheRawHorizontalDiagonalAndGameBoxUnits()
        {
            var bounds = new NativeActorInteractionGeometry.RawBounds(new Vector3(-10, 0, -20), new Vector3(30, 80, 40));
            Assert.That(bounds.Radius, Is.EqualTo(.4f * Mathf.Sqrt(40 * 40 + 60 * 60) / 20f).Within(.00001f));
        }

        [Test]
        public void NativeActorRayTranslatesTheRawActionBoxWithoutRendererOrCapsuleBounds()
        {
            var bounds = new NativeActorInteractionGeometry.RawBounds(new Vector3(-10, 0, -20), new Vector3(30, 80, 40));
            Vector3 render = new(2, 0, 3);
            Assert.That(NativeActorInteractionGeometry.RayHits(bounds, render, new Ray(new Vector3(6, 1, 3), Vector3.left)), Is.True);
            Assert.That(NativeActorInteractionGeometry.RayHits(bounds, render, new Ray(new Vector3(6, 6, 3), Vector3.left)), Is.False,
                "A ray above the raw header box must not hit a taller renderer or physical collider proxy.");
        }
    }
}
