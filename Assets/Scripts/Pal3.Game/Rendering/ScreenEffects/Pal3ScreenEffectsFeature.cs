// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.ScreenEffects
{
    using Engine.Services;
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
            _pass = new ScreenEffectsPass()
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
            Material hudMaterial = null;
            if (depthOfFieldShader != null && depthOfFieldShader.isSupported)
            {
                float blur = effects.StoryBlur;
                var (mode, focus) = blur >= 1 || cameraData.camera.orthographic ? default : effects.DepthOfField?.Invoke() ?? default;
                // Save previews borrow world effects but must never replace the live HUD backdrop.
                bool live = cameraData.camera.gameObject == effects.gameObject && effects.Curtain.a < 1;
                bool capture = live && (effects.DialogueBackdrop.Target != null || effects.NoticeBackdrop != null);
                bool lens = blur > 0 || mode != DepthOfFieldQuality.Off;
                if ((lens || capture) && _depthOfFieldPass == null)
                {
                    _depthOfFieldMaterial = CoreUtils.CreateEngineMaterial(depthOfFieldShader);
                    _depthOfFieldPass = new DepthOfFieldPass(_depthOfFieldMaterial);
                }
                if (lens)
                {
                    _depthOfFieldPass.Setup(mode, focus, Mathf.SmoothStep(0, 1, blur));
                    renderer.EnqueuePass(_depthOfFieldPass);
                }
                if (capture)
                    hudMaterial = _depthOfFieldMaterial;
            }
            if (effects.Snow && effects.ParticleSnow != null)
                renderer.EnqueuePass(_nativeSnowPass);
            if (effects.BattleHitFlash.Mesh != null)
                renderer.EnqueuePass(_battleHitFlashPass);
            bool distort = effects.Distortion;
#if PAL3
            if (distort && effects.NativeUnderwater != null)
            {
                renderer.EnqueuePass(_nativeUnderwaterPass);
                distort = false;
            }
#endif
            if (distort || hudMaterial != null)
            {
                _pass.Setup(effects, distort ? _distortion : null, hudMaterial);
                renderer.EnqueuePass(_pass);
            }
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
            private static readonly int GameTimeId = Shader.PropertyToID("_Pal3GameTime");
            private static readonly int CurtainId = Shader.PropertyToID("_PalCurtain");
            private Pal3ScreenEffects _effects;
            private Material _distortion;
            private Material _hudMaterial;

            internal void Setup(Pal3ScreenEffects effects, Material distortion, Material hudMaterial)
            {
                _effects = effects;
                _distortion = distortion;
                _hudMaterial = hudMaterial;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                UniversalResourceData resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer)
                    return;

                if (_distortion != null)
                {
                    GameTimeProvider clock = GameTimeProvider.Instance;
                    float time = clock.PauseRequested == null ? Time.time : (float)clock.TimeSinceStartup;
                    _distortion.SetFloat(GameTimeId, time);
                    resources.cameraColor = Apply(graph, resources.cameraColor, _distortion, "Pal3 Distortion");
                }

                // Sample the displayed scene, including story grading and underwater effects.
                if (_hudMaterial == null)
                    return;
                _hudMaterial.SetColor(CurtainId, _effects.Curtain);
                var (target, region) = _effects.DialogueBackdrop;
                if (target != null)
                    CaptureBackdrop(graph, resources.cameraColor, target, region, 8);
                if (_effects.NoticeBackdrop != null)
                    CaptureBackdrop(graph, resources.cameraColor, _effects.NoticeBackdrop, new Rect(0, 0, 1, 1), 4);
            }

            private void CaptureBackdrop(RenderGraph graph, TextureHandle image, RTHandle target, Rect region, int scale)
            {
                // Downsample the requested scene region. The final four-tap filter also discards scene alpha.
                for (; scale >= 2; scale /= 2)
                {
                    var next = graph.CreateTexture(new TextureDesc(target.rt.width * scale, target.rt.height * scale)
                    {
                        name = "Pal3 HUD reduce",
                        format = target.rt.graphicsFormat,
                        filterMode = FilterMode.Bilinear,
                    });
                    graph.AddBlitPass(image, next, region.size, region.position, passName: "Pal3 HUD reduce");
                    image = next;
                    region = new Rect(0, 0, 1, 1);
                }
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(image, graph.ImportTexture(target), _hudMaterial, DepthOfFieldPass.Hud),
                    "Pal3 HUD backdrop");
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
