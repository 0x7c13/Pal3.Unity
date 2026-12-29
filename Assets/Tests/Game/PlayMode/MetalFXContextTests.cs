// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using NUnit.Framework;
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering;

    public sealed class MetalFXContextTests
    {
        private sealed class Context : IUpscalerContext
        {
            public Vector2Int createdForDisplayResolution => new(2339, 1080);

            public int lastUsedFrame
            {
                get; set;
            }

            public bool IsValidForOptions(UpscalerOptions options) => true;

            public void Cleanup(CommandBuffer cmd)
            {
                Assert.Fail("URP owns context destruction.");
            }
        }

        [Test]
        public void IosKeepsBothScalersAcrossLongSwitchesUntilTrimmed()
        {
            var camera = new UpscalingController.MetalFXContexts();
            var temporal = new Context();
            var spatial = new Context();
            var stp = new Context();
            camera.Observe(UpscalingMethod.MetalFXTemporal, temporal, RuntimePlatform.IPhonePlayer);
            camera.Observe(UpscalingMethod.MetalFXSpatial, spatial, RuntimePlatform.IPhonePlayer);
            camera.Observe(UpscalingMethod.STP, stp, RuntimePlatform.IPhonePlayer);
            for (int frame = 1; frame <= 500; frame++)
                camera.KeepAlive(frame);
            Assert.That(temporal.lastUsedFrame, Is.EqualTo(500));
            Assert.That(spatial.lastUsedFrame, Is.EqualTo(500));
            Assert.That(stp.lastUsedFrame, Is.Zero);

            camera = default;
            camera.KeepAlive(501);
            Assert.That(temporal.lastUsedFrame, Is.EqualTo(500));
            Assert.That(spatial.lastUsedFrame, Is.EqualTo(500));
        }

        [Test]
        public void ReplacementStopsKeepingTheOldScalerAndMacTemporalCanExpire()
        {
            var camera = new UpscalingController.MetalFXContexts();
            var old = new Context();
            var current = new Context();
            var temporal = new Context();
            camera.Observe(UpscalingMethod.MetalFXSpatial, old, RuntimePlatform.OSXPlayer);
            camera.KeepAlive(1);
            camera.Observe(UpscalingMethod.MetalFXSpatial, current, RuntimePlatform.OSXPlayer);
            camera.Observe(UpscalingMethod.MetalFXTemporal, temporal, RuntimePlatform.OSXPlayer);
            camera.KeepAlive(2);
            Assert.That(old.lastUsedFrame, Is.EqualTo(1));
            Assert.That(current.lastUsedFrame, Is.EqualTo(2));
            Assert.That(temporal.lastUsedFrame, Is.Zero);
        }
    }
}
