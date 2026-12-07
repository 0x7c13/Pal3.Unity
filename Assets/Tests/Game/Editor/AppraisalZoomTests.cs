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

    public sealed class AppraisalZoomTests
    {
        [TestCase(360, 0, 0, 0)]
        [TestCase(360, 37, 61, 29)]
        [TestCase(346, -67, 115, 23)]
        [TestCase(346, 85, 177, -41)]
        public void FocusedZoomFitsTranslatedRotatedGeometryInTheExhibitAperture(float originY, float pitch, float yaw, float roll)
        {
            Quaternion rotation = Quaternion.Euler(pitch, yaw, roll);
            Bounds original = new(new Vector3(4, 7, 3), new Vector3(13, 57, 22));
            Bounds bounds = new(rotation * original.min, Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
                bounds.Encapsulate(rotation * Corner(original, corner));
            float halfWidth = AppraisalModels.ConstrainFocusedHalfWidth(40, bounds, originY);
            var owner = new GameObject("Independent appraisal projection oracle");
            try
            {
                Camera camera = owner.AddComponent<Camera>();
                camera.orthographic = true;
                camera.aspect = 4f / 3;
                camera.orthographicSize = halfWidth * .75f / 20;
                camera.transform.SetPositionAndRotation(new Vector3(0, -(1 - 2 * originY / 600) * halfWidth / 20, 80),
                    Quaternion.LookRotation(Vector3.back, Vector3.up));
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 viewport = camera.WorldToViewportPoint(Corner(bounds, corner));
                    Vector2 pixel = new(viewport.x * 800, (1 - viewport.y) * 600);
                    Rect aperture = AppraisalPresentation.FocusedModelViewport;
                    Assert.That(pixel.x, Is.InRange(aperture.xMin + 3.99f, aperture.xMax - 3.99f));
                    Assert.That(pixel.y, Is.InRange(aperture.yMin + 3.99f, aperture.yMax - 3.99f));
                }
                Assert.That(halfWidth, Is.GreaterThan(40), "The limit must respond to this model's actual projected size.");
                Assert.That(AppraisalModels.ConstrainFocusedHalfWidth(halfWidth * 2, bounds, originY), Is.EqualTo(halfWidth * 2),
                    "Zooming back out must not be pulled toward the limit.");
            }
            finally
            {
                Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void SmallExhibitsRetainTheRequestedNativeCamera()
        {
            Assert.That(AppraisalModels.ConstrainFocusedHalfWidth(560, new Bounds(Vector3.zero, Vector3.one), 360), Is.EqualTo(560));
        }

        private static Vector3 Corner(Bounds bounds, int corner) => new(
            (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
            (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
            (corner & 4) == 0 ? bounds.min.z : bounds.max.z);
    }
}
#endif
