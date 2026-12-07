// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Reflection;
    using NUnit.Framework;
    using UnityEngine;
    using global::Pal3.ResourceBrowser;

    public sealed class NativeUiProjectionTests
    {
        [Test]
        public void FixedOrthographicProjectionRetainsTheAuthoredOriginAndIgnoresRenderTargetAspect()
        {
            using var preview = new ResourceModelPreview(null, false);
            var center = new Vector3(-3.67f, -2.6266667f, 0);
            preview.SetFixedOrthographicCamera(center + Vector3.forward * 80, center, Vector3.up, 3, 4f / 3, 2.5f, 300);
            Assert.That(preview.ProjectReference(Vector3.zero, 800, 600).x, Is.EqualTo(33).Within(.001f));
            Assert.That(preview.ProjectReference(Vector3.zero, 800, 600).y, Is.EqualTo(37.333333).Within(.001f));
            // GameBox (1,0,0) becomes Unity(-.05,0,0); it moves right by five pixels.
            Assert.That(preview.ProjectReference(new Vector3(-.05f, 0, 0), 800, 600).x, Is.EqualTo(38).Within(.001f));
            Assert.That(preview.ProjectReference(new Vector3(0, .05f, 0), 800, 600).y, Is.EqualTo(32.333333).Within(.001f));
            var camera = (Camera)typeof(ResourceModelPreview).GetField("_camera", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(preview);
            preview.ProjectReference(Vector3.zero, 512, 287);
            Assert.That(camera.aspect, Is.EqualTo(4f / 3).Within(.0001f));
            Assert.That(camera.orthographicSize, Is.EqualTo(3));
            Assert.That(camera.nearClipPlane, Is.EqualTo(2.5f));
            preview.Frame();
            preview.ProjectReference(Vector3.zero, 800, 600);
            Assert.That(camera.orthographic, Is.False);
            Assert.That(camera.nearClipPlane, Is.EqualTo(.01f).Within(.0001f));
            Assert.That(camera.farClipPlane, Is.EqualTo(10000));
        }
    }
}
