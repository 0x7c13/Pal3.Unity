// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering
{
    using System;
    using UnityEngine;
    using UnityEngine.Rendering.Universal;

    public sealed class UpscalingMetricsFeature : ScriptableRendererFeature
    {
        internal static event Action<Camera, int, int, int, int, bool> FrameObserved;

        public override void Create()
        {
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            // Camera allocation is finalized before renderer features are collected.
            // Observe it directly; this feature adds no graph pass or GPU commands.
            var camera = renderingData.cameraData;
            FrameObserved?.Invoke(camera.camera, camera.cameraTargetDescriptor.width, camera.cameraTargetDescriptor.height,
                camera.camera.pixelWidth, camera.camera.pixelHeight, camera.postProcessEnabled);
        }
    }
}
