// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.ScreenEffects
{
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.RenderGraphModule;
    using UnityEngine.Rendering.RenderGraphModule.Util;
    using UnityEngine.Rendering.Universal;

    internal sealed class DepthOfFieldPass : ScriptableRenderPass
    {
        // Pass order in Pal3DepthOfField.shader.
        private const int Low = 0;
        private const int Reduce = 1;
        private const int Simple = 2;
        private const int Fine = 3;
        private const int Downsample = 4;
        private const int Aperture = 5;
        private const int Foreground = 6;
        private const int Enhanced = 7;

        private static readonly int NearId = Shader.PropertyToID("_PalLensNear");
        private static readonly int BlurId = Shader.PropertyToID("_PalLensBlur");
        private static readonly int FineId = Shader.PropertyToID("_PalLensFine");
        private static readonly int ParamsId = Shader.PropertyToID("_PalLens");
        private readonly Material _material;
        private DepthOfFieldQuality _mode;
        private Vector3 _focus;

        internal DepthOfFieldPass(Material material)
        {
            _material = material;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            requiresIntermediateTexture = true;
            ConfigureInput(ScriptableRenderPassInput.Depth);
        }

        internal void Setup(DepthOfFieldQuality mode, Vector3 focus)
        {
            _mode = mode;
            _focus = focus;
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var camera = frameData.Get<UniversalCameraData>();
            var resources = frameData.Get<UniversalResourceData>();
            TextureHandle source = resources.activeColorTexture;
            TextureHandle depth = resources.cameraDepthTexture;
            if (!source.IsValid() || !depth.IsValid() || resources.isActiveTargetBackBuffer)
                return;

            // Scripted world rotations override the view matrix without moving the camera transform.
            float distance = -camera.GetViewMatrix().MultiplyPoint3x4(_focus).z;
            if (!float.IsFinite(distance) || distance <= camera.camera.nearClipPlane)
                return;

            // Scale the focus range with the visible world height at the subject.
            // The filter offsets were tuned at an internal resolution of 635 lines.
            float height = 2 * distance * Mathf.Tan(camera.camera.fieldOfView * Mathf.Deg2Rad * .5f);
            float range = Mathf.Max(1.1f, height * .118f);
            _material.SetVector(ParamsId, new Vector4(distance, 1f / range, camera.cameraTargetDescriptor.height / 635f, 0f));
            TextureDesc color = source.GetDescriptor(graph);
            color.msaaSamples = MSAASamples.None;
            color.bindTextureMS = false;
            color.clearBuffer = false;
            color.name = "Pal3 Depth of Field composite";
            TextureHandle output = graph.CreateTexture(color);

            TextureHandle Small(int divisor, string name)
            {
                TextureDesc desc = color;
                desc.sizeMode = TextureSizeMode.Explicit;
                desc.width = Mathf.Max(1, (camera.cameraTargetDescriptor.width + divisor - 1) / divisor);
                desc.height = Mathf.Max(1, (camera.cameraTargetDescriptor.height + divisor - 1) / divisor);
                desc.format = UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm;
                desc.name = name;
                desc.filterMode = FilterMode.Bilinear;
                return graph.CreateTexture(desc);
            }

            bool enhanced = _mode == DepthOfFieldQuality.Enhanced;
            TextureHandle first = Small(enhanced ? 2 : 4, "Pal3 Depth of Field prefilter");
            using (var pass = graph.AddBlitPass(
                       new RenderGraphUtils.BlitMaterialParameters(source, first, _material, enhanced ? Fine : Low),
                       "Pal3 Depth of Field prefilter", true))
            {
                if (enhanced)
                {
                    pass.UseTexture(depth);
                    pass.SetGlobalTextureAfterPass(first, FineId);
                }
            }

            TextureHandle input = first;
            if (enhanced)
            {
                input = Small(4, "Pal3 Depth of Field reduce");
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(first, input, _material, Downsample),
                    "Pal3 Depth of Field reduce");
            }

            TextureHandle blurred = Small(4, "Pal3 Depth of Field blur");
            using (var pass = graph.AddBlitPass(
                       new RenderGraphUtils.BlitMaterialParameters(input, blurred, _material, enhanced ? Aperture : Reduce),
                       "Pal3 Depth of Field blur", true))
            {
                pass.SetGlobalTextureAfterPass(blurred, BlurId);
            }

            TextureHandle foreground = default;
            if (enhanced)
            {
                foreground = Small(4, "Pal3 Depth of Field foreground");
                using var pass = graph.AddBlitPass(
                    new RenderGraphUtils.BlitMaterialParameters(input, foreground, _material, Foreground),
                    "Pal3 Depth of Field foreground", true);
                pass.SetGlobalTextureAfterPass(foreground, NearId);
            }

            using (var pass = graph.AddBlitPass(
                       new RenderGraphUtils.BlitMaterialParameters(source, output, _material, enhanced ? Enhanced : Simple),
                       "Pal3 Depth of Field composite", true))
            {
                pass.UseTexture(depth);
                pass.UseTexture(blurred);
                if (enhanced)
                {
                    pass.UseTexture(first);
                    pass.UseTexture(foreground);
                }
            }
            resources.cameraColor = output;
        }
    }
}
