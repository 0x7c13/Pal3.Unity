// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.ScreenEffects
{
    using Engine.Services;
    using Engine.UI;
    using Settings;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.RenderGraphModule;
    using UnityEngine.Rendering.RenderGraphModule.Util;
    using UnityEngine.Rendering.Universal;

    public sealed class Pal3ScreenEffectsFeature : ScriptableRendererFeature
    {
        [SerializeField] private Shader distortionShader;

        [SerializeField] private Shader depthOfFieldShader;

        private DepthOfFieldPass _depthOfFieldPass;
        private Material _depthOfFieldMaterial;
        private Material _distortion;
        private ScreenEffectsPass _pass;
        private NativeSnowPass _nativeSnowPass;
        private BattleHitFlashPass _battleHitFlashPass;
#if PAL3
        private NativeUnderwaterPass _nativeUnderwaterPass;
#endif

        public override void Create()
        {
            CoreUtils.Destroy(_distortion);
            CoreUtils.Destroy(_depthOfFieldMaterial);
            _depthOfFieldPass = null;
            _distortion = CoreUtils.CreateEngineMaterial(distortionShader);
            _nativeSnowPass = new NativeSnowPass
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingTransparents,
            };
            _battleHitFlashPass = new BattleHitFlashPass
            {
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents,
            };
#if PAL3
            _nativeUnderwaterPass = new NativeUnderwaterPass
            {
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing,
                requiresIntermediateTexture = true,
            };
#endif
            _pass = new ScreenEffectsPass(_distortion)
            {
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing,
                requiresIntermediateTexture = true,
            };
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var cameraData = renderingData.cameraData;
            if (!WorldSnapshotRenderer.SceneCamera(cameraData.camera).TryGetComponent(out Pal3ScreenEffects effects) || !effects.isActiveAndEnabled)
                return;
            if (effects.DepthOfField != null && depthOfFieldShader != null && !cameraData.camera.orthographic)
            {
                var (mode, focus) = effects.DepthOfField();
                if (mode != DepthOfFieldQuality.Off && depthOfFieldShader.isSupported)
                {
                    if (_depthOfFieldPass == null)
                    {
                        _depthOfFieldMaterial = CoreUtils.CreateEngineMaterial(depthOfFieldShader);
                        _depthOfFieldPass = new DepthOfFieldPass(_depthOfFieldMaterial);
                    }
                    _depthOfFieldPass.Setup(mode, focus);
                    renderer.EnqueuePass(_depthOfFieldPass);
                }
            }
            if (effects.Snow && effects.ParticleSnow != null)
                renderer.EnqueuePass(_nativeSnowPass);
            if (effects.BattleHitFlash.Mesh != null)
                renderer.EnqueuePass(_battleHitFlashPass);
#if PAL3
            if (effects.Distortion && effects.NativeUnderwater != null)
                renderer.EnqueuePass(_nativeUnderwaterPass);
#endif
            if (effects.Distortion
#if PAL3
                && effects.NativeUnderwater == null
#endif
                ||
                (cameraData.rendersOverlayUI && RoundedFrostedGlassImage.HasVisibleOverlay(cameraData.camera.targetDisplay)))
                renderer.EnqueuePass(_pass);
        }

        protected override void Dispose(bool disposing)
        {
            CoreUtils.Destroy(_distortion);
            CoreUtils.Destroy(_depthOfFieldMaterial);
        }

        private sealed class BattleHitFlashPass : ScriptableRenderPass
        {
            private sealed class PassData
            {
                public Mesh Mesh;
                public Material Material;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                Camera camera = WorldSnapshotRenderer.SceneCamera(frameData.Get<UniversalCameraData>().camera);
                var (mesh, material) = camera.GetComponent<Pal3ScreenEffects>().BattleHitFlash;
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                TextureHandle color = resources.activeColorTexture;
                TextureHandle depth = resources.activeDepthTexture;
                if (!color.IsValid() || !depth.IsValid())
                    return;

                // Blend against the live scene before the camera resolves MSAA.
                using var builder = graph.AddRasterRenderPass<PassData>("Pal3 Battle Hit Flash", out var data);
                data.Mesh = mesh;
                data.Material = material;
                builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                builder.SetRenderFunc(static (PassData pass, RasterGraphContext context) =>
                    context.cmd.DrawMesh(pass.Mesh, Matrix4x4.identity, pass.Material, 0, 0));
            }
        }

        private sealed class NativeSnowPass : ScriptableRenderPass
        {
            private sealed class PassData
            {
                public Camera Camera;
                public SnowRenderer Renderer;
                public Mesh Mesh;
                public Material Material;
                public Matrix4x4 Matrix;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                Camera camera = WorldSnapshotRenderer.SceneCamera(frameData.Get<UniversalCameraData>().camera);
                if (!camera.TryGetComponent(out Pal3ScreenEffects effects) || !effects.isActiveAndEnabled)
                    return;
                SnowRenderer snow = effects.ParticleSnow;
                if (snow == null || !snow.TryGetDrawData(camera, out Mesh mesh, out Material material, out Matrix4x4 matrix))
                    return;
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                TextureHandle color = resources.activeColorTexture;
                TextureHandle depth = resources.activeDepthTexture;
                if (!color.IsValid() || !depth.IsValid())
                    return;

                using var builder = graph.AddRasterRenderPass<PassData>("Pal3 Native Snow", out var data);
                data.Camera = camera;
                data.Renderer = snow;
                data.Mesh = mesh;
                data.Material = material;
                data.Matrix = matrix;
                // These are the same active attachments used by URP's next
                // transparent pass, including their original MSAA sample count.
                // Alpha blending needs the loaded scene; snow tests depth only.
                builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (PassData pass, RasterGraphContext context) =>
                {
                    if (pass.Renderer == null || !pass.Renderer.IsDrawDataCurrent(pass.Camera, pass.Mesh, pass.Material))
                        return;
                    context.cmd.DrawMesh(pass.Mesh, pass.Matrix, pass.Material, 0, 0);
                    // This records an actual raster command, not preparation
                    // or a claim that the GPU has already finished its work.
                    pass.Renderer.RecordDrawSubmission(pass.Camera, pass.Mesh, pass.Material);
                });
            }
        }

#if PAL3
        private sealed class NativeUnderwaterPass : ScriptableRenderPass
        {
            private static readonly int PhaseId = Shader.PropertyToID("_UnderwaterPhase");
            private static readonly int HasUpdatedId = Shader.PropertyToID("_UnderwaterHasUpdated");

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                Camera camera = WorldSnapshotRenderer.SceneCamera(frameData.Get<UniversalCameraData>().camera);
                if (!camera.TryGetComponent(out Pal3ScreenEffects effects) || !effects.isActiveAndEnabled)
                    return;
                UnderwaterEffect underwater = effects.NativeUnderwater;
                if (underwater == null || !underwater.TryGetDrawData(camera, out Material material,
                    out float phase, out bool hasUpdated))
                    return;
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer)
                    return;
                TextureHandle source = resources.activeColorTexture;
                if (!source.IsValid())
                    return;
                TextureDesc descriptor = source.GetDescriptor(graph);
                descriptor.name = "Pal3 Native Underwater";
                descriptor.msaaSamples = MSAASamples.None;
                descriptor.bindTextureMS = false;
                descriptor.clearBuffer = false;
                TextureHandle destination = graph.CreateTexture(descriptor);
                // A fresh block snapshots scalars for this camera render.
                // AddBlitPass tracks and binds the source itself; no caller
                // property-block textures bypass render-graph tracking.
                var properties = new MaterialPropertyBlock();
                properties.SetFloat(PhaseId, phase);
                properties.SetFloat(HasUpdatedId, hasUpdated ? 1f : 0f);
                var parameters = new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0,
                    properties, geometry: RenderGraphUtils.FullScreenGeometryType.ProceduralTriangle);
                graph.AddBlitPass(parameters, "Pal3 Native Underwater");
                resources.cameraColor = destination;
            }
        }
#endif

        private sealed class ScreenEffectsPass : ScriptableRenderPass
        {
            private static readonly int SceneColorId = Shader.PropertyToID("_Pal3SceneColor");
            private static readonly int GameTimeId = Shader.PropertyToID("_Pal3GameTime");
            private readonly Material _distortion;

            public ScreenEffectsPass(Material distortion)
            {
                _distortion = distortion;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer)
                    return;

                var cameraData = frameData.Get<UniversalCameraData>();
                Pal3ScreenEffects effects = WorldSnapshotRenderer.SceneCamera(cameraData.camera).GetComponent<Pal3ScreenEffects>();
                GameTimeProvider clock = GameTimeProvider.Instance;
                float time = clock.PauseRequested == null ? Time.time : (float)clock.TimeSinceStartup;
                if (effects.Distortion
#if PAL3
                    && effects.NativeUnderwater == null
#endif
                    )
                {
                    _distortion.SetFloat(GameTimeId, time);
                    resources.cameraColor = Apply(graph, resources.cameraColor, _distortion, "Pal3 Distortion");
                }

                if (cameraData.rendersOverlayUI && RoundedFrostedGlassImage.HasVisibleOverlay(cameraData.camera.targetDisplay))
                {
                    // The overlay canvas samples the finished scene, including transparent objects.
                    TextureHandle source = resources.cameraColor;
                    TextureDesc descriptor = source.GetDescriptor(graph);
                    descriptor.name = "Pal3 Frosted Glass Backdrop";
                    descriptor.sizeMode = TextureSizeMode.Explicit;
                    descriptor.width = Mathf.Max(1, cameraData.cameraTargetDescriptor.width / 2);
                    descriptor.height = Mathf.Max(1, cameraData.cameraTargetDescriptor.height / 2);
                    descriptor.msaaSamples = MSAASamples.None;
                    descriptor.bindTextureMS = false;
                    descriptor.clearBuffer = false;
                    TextureHandle copy = graph.CreateTexture(descriptor);
                    using var builder = graph.AddBlitPass(source, copy, Vector2.one, Vector2.zero,
                        filterMode: RenderGraphUtils.BlitFilterMode.ClampBilinear,
                        passName: descriptor.name, returnBuilder: true);
                    builder.SetGlobalTextureAfterPass(copy, SceneColorId);
                }
            }

            private static TextureHandle Apply(RenderGraph graph, TextureHandle source, Material material, string name)
            {
                TextureDesc descriptor = source.GetDescriptor(graph);
                descriptor.name = name;
                descriptor.msaaSamples = MSAASamples.None;
                descriptor.clearBuffer = false;
                TextureHandle destination = graph.CreateTexture(descriptor);
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0), name);
                return destination;
            }
        }
    }
}
