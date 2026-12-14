// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering
{
    using System;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.RenderGraphModule;
    using UnityEngine.Rendering.Universal;

    public sealed class UpscalingMetricsFeature : ScriptableRendererFeature
    {
        internal static event Action<Camera, int, int, int, int, bool> FrameObserved;

        internal static event Action<Camera, IUpscalerContext> ContextObserved;

        private ContextPass _contextPass;

        public override void Create()
        {
            _contextPass = new ContextPass { renderPassEvent = RenderPassEvent.AfterRendering };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            // Camera allocation is finalized before renderer features are collected.
            var camera = renderingData.cameraData;
            FrameObserved?.Invoke(camera.camera, camera.cameraTargetDescriptor.width, camera.cameraTargetDescriptor.height,
                camera.camera.pixelWidth, camera.camera.pixelHeight, camera.postProcessEnabled);
            if (ContextObserved != null && camera.postProcessEnabled && camera.cameraType == CameraType.Game)
                renderer.EnqueuePass(_contextPass);
        }

        // The upscaler publishes its context during final post-processing. Observe it
        // while recording the graph, without adding a GPU pass or retaining frame data.
        private sealed class ContextPass : ScriptableRenderPass
        {
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                if (frameData.Contains<UpscalingIO>() && frameData.Get<UpscalingIO>().context is { } context)
                    ContextObserved?.Invoke(frameData.Get<UniversalCameraData>().camera, context);
            }
        }
    }
}
