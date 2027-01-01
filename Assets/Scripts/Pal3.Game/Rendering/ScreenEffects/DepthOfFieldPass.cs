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
        private const int Frost = 8;
        internal const int Hud = 9;

        private static readonly int NearId = Shader.PropertyToID("_PalLensNear");
        private static readonly int BlurId = Shader.PropertyToID("_PalLensBlur");
        private static readonly int FineId = Shader.PropertyToID("_PalLensFine");
        private static readonly int ParamsId = Shader.PropertyToID("_PalLens");
        private readonly Material _material;
        private DepthOfFieldQuality _mode;
        private Vector3 _focus;
        private float _storyBlur;

        internal DepthOfFieldPass(Material material)
        {
            _material = material;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        internal void Setup(DepthOfFieldQuality mode, Vector3 focus, float storyBlur)
        {
            _mode = mode;
            _focus = focus;
            _storyBlur = storyBlur;
            ConfigureInput(mode == DepthOfFieldQuality.Off ? ScriptableRenderPassInput.None : ScriptableRenderPassInput.Depth);
        }

        public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
        {
            var camera = frameData.Get<UniversalCameraData>();
            var resources = frameData.Get<UniversalResourceData>();
            TextureHandle source = resources.activeColorTexture;
            if (!source.IsValid() || resources.isActiveTargetBackBuffer)
                return;

            // Scripted world rotations override the view matrix without moving the camera transform.
            float distance = -camera.GetViewMatrix().MultiplyPoint3x4(_focus).z;
            float height = 2 * distance * Mathf.Tan(camera.camera.fieldOfView * Mathf.Deg2Rad * .5f);
            float range = Mathf.Max(1.1f, height * .118f);
            _material.SetVector(ParamsId, new Vector4(distance, 1f / range, camera.cameraTargetDescriptor.height / 635f, _storyBlur));

            // Both filters sample the original scene. Only the crossfade needs both composites.
            TextureHandle result = source;
            if (_mode != DepthOfFieldQuality.Off && float.IsFinite(distance) &&
                distance > camera.camera.nearClipPlane && resources.cameraDepthTexture.IsValid())
                result = Composite(graph, camera, source, source, resources.cameraDepthTexture);
            if (_storyBlur > 0)
                result = Composite(graph, camera, source, result, default);
            resources.cameraColor = result;
        }

        private TextureHandle Composite(RenderGraph graph, UniversalCameraData camera, TextureHandle source, TextureHandle background, TextureHandle depth)
        {
            bool story = !depth.IsValid();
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

            bool enhanced = !story && _mode == DepthOfFieldQuality.Enhanced;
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
                       new RenderGraphUtils.BlitMaterialParameters(background, output, _material, story ? Frost : enhanced ? Enhanced : Simple),
                       "Pal3 Depth of Field composite", true))
            {
                if (!story)
                    pass.UseTexture(depth);
                pass.UseTexture(blurred);
                if (enhanced)
                {
                    pass.UseTexture(first);
                    pass.UseTexture(foreground);
                }
            }
            return output;
        }
    }
}
