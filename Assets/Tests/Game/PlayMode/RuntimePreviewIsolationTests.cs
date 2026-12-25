// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Effect.Runtime;
    using NUnit.Framework;
    using Rendering.Toon;
    using UnityEngine;
    using UnityEngine.Rendering;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.SceneManagement;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed class RuntimePreviewIsolationTests
    {
        private const int PreviewSize = 96;
        private const int PreviewIsolationLayer = 31;

        [UnityTest]
        public IEnumerator OffscreenRenderPreservesCallerAndCameraTargets()
        {
            yield return null;
            using var renderer = new Rendering.OffscreenCameraRenderer();
            var host = new GameObject("Offscreen target owner");
            var camera = host.AddComponent<Camera>();
            camera.enabled = false;
            camera.cameraType = CameraType.Preview;
            camera.cullingMask = 0;
            camera.clearFlags = CameraClearFlags.SolidColor;
            var active = RenderTexture.active;
            var caller = RenderTexture.GetTemporary(32, 32);
            var original = RenderTexture.GetTemporary(48, 48, 24);
            var destination = RenderTexture.GetTemporary(64, 64, 24);
            try
            {
                foreach (bool isolate in new[] { false, true })
                {
                    camera.targetTexture = isolate ? null : original;
                    RenderTexture.active = caller;
                    renderer.Render(camera, destination, isolate);
                    Assert.That(camera.targetTexture, Is.SameAs(isolate ? null : original));
                    Assert.That(RenderTexture.active, Is.SameAs(caller));
                }
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(destination);
                RenderTexture.ReleaseTemporary(original);
                RenderTexture.ReleaseTemporary(caller);
                Object.DestroyImmediate(host);
            }
        }

        [UnityTest]
        public IEnumerator FailedPreviewAllocationUpdatesProjectionWithoutRendering()
        {
            yield return null;
            using var preview = global::Pal3.ResourceBrowser.ResourceModelPreview.CreateUnscaledPreview(null);
            preview.SetCamera(new Vector3(0, 0, -5), Vector3.zero, 40f);
            var create = preview.CreateTarget;
            int renders = 0;
            preview.Rendering += _ => renders++;
            Assert.That(preview.RenderIsolated(PreviewSize, PreviewSize), Is.Not.Null);
            preview.CreateTarget = _ => false;
            var center = Vector3.right * 20;
            preview.SetCamera(center + new Vector3(0, 0, -5), center, 40f);
            Assert.That(preview.RenderIsolated(PreviewSize * 2, PreviewSize), Is.Null);
            Assert.That(renders, Is.EqualTo(1));
            Assert.That(preview.Project(center, out _), Is.True);
            Assert.That(preview.Project(Vector3.zero, out _), Is.False);
#if PAL3A
            preview.CaptureNativeRenderFrustum();
            Assert.That(preview.BoxInsideLastNativeRender(center, Vector3.one, Matrix4x4.identity), Is.True);
            Assert.That(preview.BoxInsideLastNativeRender(Vector3.zero, Vector3.one, Matrix4x4.identity), Is.False);
#endif
            preview.CreateTarget = create;
            Assert.That(preview.RenderIsolated(PreviewSize * 2, PreviewSize).IsCreated(), Is.True);
            Assert.That(renders, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator RepeatedTargetFailuresBackOffButAllowResizingAndRecovery()
        {
            yield return null;
            using var preview = global::Pal3.ResourceBrowser.ResourceModelPreview.CreateUnscaledPreview(null);
            int attempts = 0;
            int renders = 0;
            preview.Rendering += _ => renders++;
            preview.CreateTarget = target =>
            {
                attempts++;
                return attempts > 2 && target.Create();
            };
            for (int i = 0; i < 20; i++)
                Assert.That(preview.RenderIsolated(PreviewSize, PreviewSize), Is.Null);
            Assert.That(attempts, Is.EqualTo(2));
            Assert.That(renders, Is.Zero);
            yield return new WaitForSecondsRealtime(.3f);
            Assert.That(preview.RenderIsolated(PreviewSize, PreviewSize).IsCreated(), Is.True);
            Assert.That(attempts, Is.EqualTo(3));
            Assert.That(renders, Is.EqualTo(1));

            attempts = 0;
            Assert.That(preview.RenderIsolated(PreviewSize * 2, PreviewSize), Is.Null);
            Assert.That(preview.RenderIsolated(PreviewSize * 2, PreviewSize), Is.Null);
            Assert.That(preview.RenderIsolated(PreviewSize, PreviewSize).IsCreated(), Is.True);
            Assert.That(renders, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator MenuModelsRenderAtTargetSizeWithWorldScaling()
        {
            yield return null;
            using var preview = global::Pal3.ResourceBrowser.ResourceModelPreview.CreateUnscaledPreview(null);
            var asset = UniversalRenderPipeline.asset;
            float originalScale = asset.renderScale;
            var green = CreateSolidTexture(Color.green);
            var material = new Material(Shader.Find("Pal3/Opaque")) { mainTexture = green };
            CreatePreviewCube(preview, "Item", material);
            preview.SetCamera(new Vector3(0, 0, -5), Vector3.zero, 40f);
            Vector2Int input = default;
            void Observe(Camera camera, int width, int height, int outputWidth, int outputHeight, bool post)
            {
                if (camera.gameObject.scene == preview.Root.scene)
                    input = new Vector2Int(width, height);
            }

            Rendering.UpscalingMetricsFeature.FrameObserved += Observe;
            try
            {
                asset.renderScale = .5f;
                var image = Read(preview.RenderIsolated(PreviewSize, PreviewSize, Color.clear));
                Assert.That(input, Is.EqualTo(new Vector2Int(PreviewSize, PreviewSize)));
                Assert.That(CenterPixel(image).g, Is.GreaterThan(128));
                Assert.That(image[0].a, Is.EqualTo(0));
            }
            finally
            {
                Rendering.UpscalingMetricsFeature.FrameObserved -= Observe;
                asset.renderScale = originalScale;
                Object.DestroyImmediate(green);
            }
        }

        [Test]
        public void SpellLightIsConfinedToThePreviewEvenIfRenderingFails()
        {
            using var preview = new global::Pal3.ResourceBrowser.ResourceModelPreview(null, false);
            using var canvas = new ModernCanvas(preview.Root, null, 1f, true, quality: Settings.EffectQuality.Ultra);
            Light point = null;
            bool emit = true;
            bool interrupt = true;
            preview.Rendering += camera =>
            {
                canvas.Begin(camera);
                if (emit)
                    canvas.Light(Vector3.zero, Color.white, 1f, 2f);
                canvas.End();
                point = preview.Root.GetComponentInChildren<Light>(true);
                Assert.That(point, Is.Not.Null);
                Assert.That(point.enabled, Is.EqualTo(emit));
                Assert.That(point.cullingMask, Is.EqualTo(1 << PreviewIsolationLayer));
                if (interrupt)
                    throw new InvalidOperationException("Interrupted after creating a spell light");
            };

            Assert.Throws<InvalidOperationException>(() => preview.RenderIsolated(PreviewSize, PreviewSize));
            Assert.That(point.enabled, Is.False);

            interrupt = false;
            Light first = point;
            preview.RenderIsolated(PreviewSize, PreviewSize);
            Assert.That(point, Is.SameAs(first));
            Assert.That(point.enabled, Is.False);

            emit = false;
            preview.RenderIsolated(PreviewSize, PreviewSize);
            Assert.That(point.enabled, Is.False);
        }

        [UnityTest]
        public IEnumerator RuntimeBattlePreviewHonorsShadowAndLightingControls()
        {
            using var settings = new Settings.GameSettings(new Core.Utilities.InMemoryKeyValueStore());
            using var preview = new global::Pal3.ResourceBrowser.ResourceModelPreview(null, true);
            Light key = preview.Root.GetComponentInChildren<Light>(true);
            Vector4 observed = Vector4.one;
            float character = -1f;
            void Observe(ScriptableRenderContext context, Camera camera)
            {
                if (camera.gameObject.scene != preview.Root.scene)
                    return;
                observed = Shader.GetGlobalVector("_Pal3ToonEffectStrengths");
                character = Shader.GetGlobalFloat("_Pal3ToonCharacterLighting");
            }
            RenderPipelineManager.beginCameraRendering += Observe;
            try
            {
                settings.ToonRealtimeShadows = false;
                settings.ToonContactShadows = false;
                settings.ToonBakedShadows = false;
                settings.ToonCharacterLightingStrength = 0f;
                settings.AntiAliasing = 0;
                preview.ApplyRuntimeSettings(settings);
                Assert.That(preview.Render(PreviewSize, PreviewSize).antiAliasing, Is.EqualTo(1));
                Assert.That(key.shadows, Is.EqualTo(LightShadows.None));
                Assert.That(observed.x, Is.Zero);
                Assert.That(observed.y, Is.Zero);
                Assert.That(character, Is.Zero);
                settings.ToonRealtimeShadows = true;
                settings.ToonContactShadows = true;
                settings.ToonBakedShadows = true;
                settings.ToonCharacterLightingStrength = .9f;
                settings.AntiAliasing = 4;
                preview.ApplyRuntimeSettings(settings);
                Assert.That(preview.Render(PreviewSize, PreviewSize).antiAliasing, Is.EqualTo(1), "Legacy MSAA preferences must not enable multisampling.");
                Assert.That(key.shadows, Is.EqualTo(LightShadows.Soft));
                Assert.That(observed.x, Is.GreaterThan(0f));
                Assert.That(observed.y, Is.GreaterThan(0f));
                Assert.That(character, Is.GreaterThan(0f));
            }
            finally
            {
                RenderPipelineManager.beginCameraRendering -= Observe;
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator PreparedClassicPreviewRejectsExternalWorldRenderers() => RejectExternalWorldRenderers(false);

        [UnityTest]
        public IEnumerator PreparedToonPreviewRejectsExternalWorldRenderers() => RejectExternalWorldRenderers(true);

        [UnityTest]
        public IEnumerator PreparedToonPreviewAppliesKeyLightingAndRealtimeShadows()
        {
            bool previousFog = RenderSettings.fog;
            FogMode previousFogMode = RenderSettings.fogMode;
            Color previousFogColor = RenderSettings.fogColor;
            float previousFogStart = RenderSettings.fogStartDistance;
            float previousFogEnd = RenderSettings.fogEndDistance;
            float previousFogReduction = Shader.GetGlobalFloat("_Pal3FogReduction");
            using var preview = new global::Pal3.ResourceBrowser.ResourceModelPreview(null, true);
            Light keyLight = preview.Root.GetComponentInChildren<Light>(true);
            Assert.That(keyLight, Is.Not.Null, "Toon preview must own a directional key light.");
            Assert.That(keyLight.enabled, Is.False, "PlayMode Toon key light must stay disabled off-render.");
            Assert.That(keyLight.cullingMask & LayerMask.GetMask("Default", "VFX"), Is.EqualTo(0),
                "PlayMode Toon key light must not target world layers off-render.");

            var grayTexture = CreateSolidTexture(new Color(0.75f, 0.75f, 0.75f, 1f));
            bool sawEnabledInCallback = false;
            int callbackLightMask = 0;

            try
            {
                var litMaterial = CreateToonMaterial(grayTexture);
                var darkMaterial = CreateToonMaterial(grayTexture);
                var receiverMaterial = CreateToonMaterial(grayTexture);
                var occluderMaterial = CreateToonMaterial(grayTexture);
                Shader.SetGlobalFloat("_Pal3FogReduction", 0f);
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = Color.red;
                RenderSettings.fogStartDistance = 0f;
                RenderSettings.fogEndDistance = 1f;
                RenderSettings.fog = true;

                Vector3 toLight = -(Quaternion.Euler(58f, -30f, 0f) * Vector3.forward).normalized;
                Vector3 darkNormal = new Vector3(-toLight.x, -toLight.y, toLight.z).normalized;

                GameObject litQuad = CreatePreviewQuad(preview, "ToonLitQuad", toLight, 2.5f, litMaterial);
                GameObject darkQuad = CreatePreviewQuad(preview, "ToonDarkQuad", darkNormal, 2.5f, darkMaterial);
                GameObject receiver = CreatePreviewQuad(preview, "ToonShadowReceiver", Vector3.up, 4f, receiverMaterial);
                receiver.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                GameObject occluder = CreatePreviewCube(preview, "ToonShadowOccluder", occluderMaterial);
                occluder.transform.position = toLight * 2f;
                occluder.transform.localScale = Vector3.one * 1.6f;

                preview.Rendering += _ =>
                {
                    sawEnabledInCallback = keyLight.enabled;
                    callbackLightMask = keyLight.cullingMask;
                };

                // Part 1: verify Toon directional shading separates lit and dark normals (not unlit albedo * baked).
                receiver.GetComponent<MeshRenderer>().enabled = false;
                occluder.GetComponent<MeshRenderer>().enabled = false;
                litQuad.GetComponent<MeshRenderer>().enabled = true;
                darkQuad.GetComponent<MeshRenderer>().enabled = false;
                preview.SetCamera(new Vector3(0f, 0f, -5f), Vector3.zero, 40f);
                yield return null;
                Color32 litPixel = CenterPixel(Read(preview.PrepareFrame(PreviewSize, PreviewSize)));
                Assert.That(sawEnabledInCallback, Is.True, "Toon key light must be enabled during isolated render.");
                Assert.That(callbackLightMask, Is.EqualTo(1 << PreviewIsolationLayer),
                    "Toon key light must illuminate the isolated preview layer during render.");
                Assert.That(RenderSettings.fog, Is.True, "Toon preview must restore overworld fog after PrepareFrame.");
                Assert.That(keyLight.enabled, Is.False, "Toon key light must be disabled after PrepareFrame.");

                litQuad.GetComponent<MeshRenderer>().enabled = false;
                darkQuad.GetComponent<MeshRenderer>().enabled = true;
                yield return null;
                Color32 darkPixel = CenterPixel(Read(preview.PrepareFrame(PreviewSize, PreviewSize)));

                float litLuma = Luminance(litPixel);
                float darkLuma = Luminance(darkPixel);
                TestContext.WriteLine($"Toon shading center pixels - lit: {litPixel} ({litLuma:F1}), dark: {darkPixel} ({darkLuma:F1})");
                Assert.That(litLuma - darkLuma, Is.GreaterThanOrEqualTo(30f),
                    "Toon directional lighting must separate lit and shadowed normals instead of short-circuiting unlit.");
                Assert.That(litPixel.r - litPixel.b, Is.LessThan(80),
                    "World red fog must not bleed into the isolated Toon preview.");

                // Part 2: verify real-time ShadowCaster shadows darken the receiver on Layer 31.
                litQuad.GetComponent<MeshRenderer>().enabled = false;
                darkQuad.GetComponent<MeshRenderer>().enabled = false;
                receiver.GetComponent<MeshRenderer>().enabled = true;
                occluder.GetComponent<MeshRenderer>().enabled = false;
                preview.SetCamera(new Vector3(0f, 3f, 5f), Vector3.zero, 40f);
                yield return null;
                Color32 unshadowedPixel = CenterPixel(Read(preview.PrepareFrame(PreviewSize, PreviewSize)));

                occluder.GetComponent<MeshRenderer>().enabled = true;
                yield return null;
                Color32 shadowedPixel = CenterPixel(Read(preview.PrepareFrame(PreviewSize, PreviewSize)));

                float unshadowedLuma = Luminance(unshadowedPixel);
                float shadowedLuma = Luminance(shadowedPixel);
                TestContext.WriteLine($"Toon shadow receiver center pixels - unshadowed: {unshadowedPixel} ({unshadowedLuma:F1}), shadowed: {shadowedPixel} ({shadowedLuma:F1})");
                Assert.That(unshadowedLuma - shadowedLuma, Is.GreaterThanOrEqualTo(25f),
                    "Toon key light must cast real-time shadows onto Layer 31 receivers.");
                Assert.That(keyLight.enabled, Is.False, "Toon key light must remain disabled after shadow render.");
                Assert.That(keyLight.cullingMask & LayerMask.GetMask("Default", "VFX"), Is.EqualTo(0),
                    "Toon key light must not restore world layer bits in PlayMode.");
            }
            finally
            {
                RenderSettings.fog = previousFog;
                RenderSettings.fogMode = previousFogMode;
                RenderSettings.fogColor = previousFogColor;
                RenderSettings.fogStartDistance = previousFogStart;
                RenderSettings.fogEndDistance = previousFogEnd;
                Shader.SetGlobalFloat("_Pal3FogReduction", previousFogReduction);
                Object.DestroyImmediate(grayTexture);
            }
        }

        [UnityTest]
        public IEnumerator PreparedToonPreviewDoesNotAffectExternalWorldCamera()
        {
            bool previousFog = RenderSettings.fog;
            var worldCameraObject = new GameObject("ExternalWorldCamera");
            var worldCamera = worldCameraObject.AddComponent<Camera>();
            worldCamera.enabled = false;
            worldCamera.cullingMask = -1;
            worldCamera.clearFlags = CameraClearFlags.SolidColor;
            worldCamera.backgroundColor = new Color(0.12f, 0.13f, 0.15f, 1f);
            worldCamera.fieldOfView = 40f;
            worldCamera.aspect = 1f;
            worldCamera.nearClipPlane = 0.01f;
            worldCamera.farClipPlane = 100f;
            worldCameraObject.transform.SetPositionAndRotation(new Vector3(0f, 0f, -5f), Quaternion.identity);

            var worldTarget = new RenderTexture(PreviewSize, PreviewSize, 24);
            worldTarget.Create();
            var grayTexture = CreateSolidTexture(new Color(0.75f, 0.75f, 0.75f, 1f));
            var greenTexture = CreateSolidTexture(Color.green);
            var worldMaterial = CreateToonMaterial(grayTexture);
            var worldMesh = CreateQuadMesh(Vector3.back, 3f);
            var worldQuad = new GameObject("ExternalWorldQuad");
            worldQuad.AddComponent<MeshFilter>().sharedMesh = worldMesh;
            worldQuad.AddComponent<MeshRenderer>().sharedMaterial = worldMaterial;

            try
            {
                RenderSettings.fog = false;
                yield return null;
                Color32[] baseline = RenderCamera(worldCamera, worldTarget);

                using var preview = new global::Pal3.ResourceBrowser.ResourceModelPreview(null, true);
                preview.ConfigureToonLighting(new ToonLightingProfile(
                    Quaternion.LookRotation(Vector3.forward, Vector3.up),
                    Color.red,
                    3.5f,
                    0.95f,
                    0.9f,
                    1f,
                    0.65f,
                    0f,
                    false,
                    false));
                var previewMaterial = CreateToonMaterial(grayTexture);
                CreatePreviewQuad(preview, "PreviewRedLitQuad", Vector3.back, 3f, previewMaterial);
                preview.SetCamera(new Vector3(0f, 0f, -5f), Vector3.zero, 40f);
                preview.HideFromRuntimeCameras();

                yield return null;
                Color32[] afterConstruct = RenderCamera(worldCamera, worldTarget);
                AssertPixelDeltaAtMost(baseline, afterConstruct, 64,
                    "Constructing and configuring a PlayMode Toon preview must not affect an external world camera.");

                Color32 previewCenter = CenterPixel(Read(preview.PrepareFrame(PreviewSize, PreviewSize)));
                TestContext.WriteLine("Red-lit Toon preview positive control center pixel: " + previewCenter);
                Assert.That(previewCenter.r, Is.GreaterThan(previewCenter.g + 30),
                    "The isolated Toon preview itself must receive its configured red key light.");

                yield return null;
                Color32[] afterPrepare = RenderCamera(worldCamera, worldTarget);
                AssertPixelDeltaAtMost(baseline, afterPrepare, 64,
                    "An external world camera must stay unaffected after PrepareFrame renders a Toon preview.");

                GameObject lateProbe = null;
                MeshRenderer lateRenderer = null;
                preview.Rendering += _ =>
                {
                    if (lateProbe == null)
                    {
                        var lateMaterial = new Material(Shader.Find("Pal3/Opaque"))
                        {
                            mainTexture = greenTexture,
                        };
                        lateProbe = CreatePreviewQuad(preview, "LateWorldLeakProbe", Vector3.back, 3f, lateMaterial);
                        lateProbe.transform.position = new Vector3(0f, 0f, -1f);
                        lateRenderer = lateProbe.GetComponent<MeshRenderer>();
                    }

                    throw new InvalidOperationException("Simulated preview callback failure");
                };

                Assert.Throws<InvalidOperationException>(() => preview.PrepareFrame(PreviewSize, PreviewSize));
                Assert.That(lateRenderer, Is.Not.Null);
                Assert.That(lateRenderer.forceRenderingOff, Is.True,
                    "Late-created renderer must be hidden after a callback exception.");
                Assert.That(lateProbe.layer, Is.EqualTo(0),
                    "Late-created object must have its layer restored after a callback exception.");

                yield return null;
                Color32[] afterException = RenderCamera(worldCamera, worldTarget);
                AssertPixelDeltaAtMost(baseline, afterException, 64,
                    "External world camera must remain unaffected even after a Rendering callback throws.");
            }
            finally
            {
                RenderSettings.fog = previousFog;
                Object.DestroyImmediate(worldCameraObject);
                Object.DestroyImmediate(worldQuad);
                Object.DestroyImmediate(worldMesh);
                Object.DestroyImmediate(worldMaterial);
                Object.DestroyImmediate(grayTexture);
                Object.DestroyImmediate(greenTexture);
                worldTarget.Release();
                Object.DestroyImmediate(worldTarget);
            }
        }

        [UnityTest]
        public IEnumerator PreparedPreviewRendersLateCallbackGeometryOnFirstFrameAndRestoresState()
        {
            bool previousFog = RenderSettings.fog;
            using var preview = new global::Pal3.ResourceBrowser.ResourceModelPreview(null, false);
            var greenTexture = CreateSolidTexture(Color.green);
            var overlayMaterial = new Material(Shader.Find("Pal3/Opaque"))
            {
                mainTexture = greenTexture,
            };
            var overlayMesh = CreateQuadMesh(Vector3.back, 0.5f);
            int customLayer = LayerMask.NameToLayer("VFX");
            if (customLayer < 0)
            {
                customLayer = 3;
            }

            GameObject existingChild = preview.CreateObject("ExistingCustomLayerChild");
            existingChild.layer = customLayer;
            GameObject lateQuad = null;
            MeshRenderer lateRenderer = null;
            GameObject cameraOverlay = null;
            MeshRenderer cameraOverlayRenderer = null;
            int lateLayerInsideCallback = -1;

            try
            {
                RenderSettings.fog = false;
                preview.SetCamera(new Vector3(0f, 0f, -5f), Vector3.zero, 40f);
                preview.Rendering += camera =>
                {
                    if (lateQuad != null)
                    {
                        return;
                    }

                    var lateMaterial = new Material(Shader.Find("Pal3/Opaque"))
                    {
                        mainTexture = greenTexture,
                    };
                    lateQuad = CreatePreviewQuad(preview, "LateCallbackQuad", Vector3.back, 2.5f, lateMaterial);
                    lateLayerInsideCallback = lateQuad.layer;
                    lateRenderer = lateQuad.GetComponent<MeshRenderer>();

                    cameraOverlay = preview.CreateObject("LateCameraOverlay");
                    cameraOverlay.transform.SetParent(camera.transform, false);
                    cameraOverlay.transform.localPosition = new Vector3(0f, 0f, 20f);
                    cameraOverlay.AddComponent<MeshFilter>().sharedMesh = overlayMesh;
                    cameraOverlayRenderer = cameraOverlay.AddComponent<MeshRenderer>();
                    cameraOverlayRenderer.sharedMaterial = overlayMaterial;
                };

                yield return null;
                Color32 firstFrameCenter = CenterPixel(Read(preview.PrepareFrame(PreviewSize, PreviewSize)));
                TestContext.WriteLine("Late callback first frame center pixel: " + firstFrameCenter);

                Assert.That(lateLayerInsideCallback, Is.EqualTo(PreviewIsolationLayer),
                    "CreateObject inside Rendering must inherit the active preview isolation layer immediately.");
                Assert.That(firstFrameCenter.g, Is.GreaterThan(firstFrameCenter.r + 20),
                    "Late-created Rendering callback geometry must be visible on its very first frame.");
                Assert.That(firstFrameCenter.g, Is.GreaterThan(firstFrameCenter.b + 20),
                    "Late-created Rendering callback geometry must retain its green color on its very first frame.");
                Assert.That(lateRenderer.forceRenderingOff, Is.True,
                    "Late-created renderer must have forceRenderingOff set after isolated render.");
                Assert.That(cameraOverlayRenderer.forceRenderingOff, Is.True,
                    "Camera-parented late renderer must also have forceRenderingOff set after isolated render.");
                Assert.That(lateQuad.layer, Is.EqualTo(0),
                    "Late-created object layer must be restored after isolated render.");
                Assert.That(cameraOverlay.layer, Is.EqualTo(0),
                    "Camera-parented late object layer must be restored after isolated render.");
                Assert.That(preview.Root.layer, Is.EqualTo(0),
                    "Preview root layer must be restored after isolated render.");
                Assert.That(existingChild.layer, Is.EqualTo(customLayer),
                    "Pre-existing child custom layer must be restored after isolated render.");

                yield return null;
                Color32 secondFrameCenter = CenterPixel(Read(preview.PrepareFrame(PreviewSize, PreviewSize)));
                Assert.That(secondFrameCenter.g, Is.GreaterThan(secondFrameCenter.r + 20),
                    "Previously hidden late renderer must render again on subsequent frames.");
                Assert.That(lateRenderer.forceRenderingOff, Is.True);
                Assert.That(cameraOverlayRenderer.forceRenderingOff, Is.True);
                Assert.That(lateQuad.layer, Is.EqualTo(0));
                Assert.That(existingChild.layer, Is.EqualTo(customLayer));
            }
            finally
            {
                RenderSettings.fog = previousFog;
                if (overlayMesh != null)
                {
                    Object.DestroyImmediate(overlayMesh);
                }

                if (overlayMaterial != null)
                {
                    Object.DestroyImmediate(overlayMaterial);
                }

                Object.DestroyImmediate(greenTexture);
            }
        }

        [UnityTest]
        public IEnumerator PreparedToonPreviewRestoresLayersVisibilityFogAndKeyLightOnCallbackException()
        {
            bool previousFog = RenderSettings.fog;
            using var preview = new global::Pal3.ResourceBrowser.ResourceModelPreview(null, true);
            Light keyLight = preview.Root.GetComponentInChildren<Light>(true);
            var grayTexture = CreateSolidTexture(new Color(0.75f, 0.75f, 0.75f, 1f));
            int customLayer = LayerMask.NameToLayer("VFX");
            if (customLayer < 0)
            {
                customLayer = 3;
            }

            GameObject existingChild = preview.CreateObject("ExistingCustomLayerChild");
            existingChild.layer = customLayer;
            GameObject lateQuad = null;
            MeshRenderer lateRenderer = null;
            bool keyEnabledDuringCallback = false;
            int keyMaskDuringCallback = 0;
            int rootLayerDuringCallback = -1;
            int existingLayerDuringCallback = -1;
            int lateLayerDuringCallback = -1;
            bool fogDuringCallback = true;

            try
            {
                RenderSettings.fog = true;
                preview.Rendering += _ =>
                {
                    keyEnabledDuringCallback = keyLight.enabled;
                    keyMaskDuringCallback = keyLight.cullingMask;
                    rootLayerDuringCallback = preview.Root.layer;
                    existingLayerDuringCallback = existingChild.layer;
                    fogDuringCallback = RenderSettings.fog;

                    lateQuad = CreatePreviewQuad(preview, "LateExceptionQuad", Vector3.back, 2f, CreateToonMaterial(grayTexture));
                    lateLayerDuringCallback = lateQuad.layer;
                    lateRenderer = lateQuad.GetComponent<MeshRenderer>();
                    throw new InvalidOperationException("Callback failed after creating late renderer");
                };

                yield return null;
                Assert.Throws<InvalidOperationException>(() => preview.PrepareFrame(PreviewSize, PreviewSize));

                Assert.That(keyEnabledDuringCallback, Is.True);
                Assert.That(keyMaskDuringCallback, Is.EqualTo(1 << PreviewIsolationLayer));
                Assert.That(rootLayerDuringCallback, Is.EqualTo(PreviewIsolationLayer));
                Assert.That(existingLayerDuringCallback, Is.EqualTo(PreviewIsolationLayer));
                Assert.That(lateLayerDuringCallback, Is.EqualTo(PreviewIsolationLayer));
                Assert.That(fogDuringCallback, Is.False);

                Assert.That(RenderSettings.fog, Is.True,
                    "Overworld fog must be restored when a Toon Rendering callback throws.");
                Assert.That(preview.Root.layer, Is.EqualTo(0),
                    "Preview root layer must be restored on callback exception.");
                Assert.That(existingChild.layer, Is.EqualTo(customLayer),
                    "Pre-existing child layer must be restored on callback exception.");
                Assert.That(lateQuad.layer, Is.EqualTo(0),
                    "Late-created child layer must be restored on callback exception.");
                Assert.That(lateRenderer.forceRenderingOff, Is.True,
                    "Late-created renderer must be hidden on callback exception.");
                Assert.That(keyLight.enabled, Is.False,
                    "PlayMode Toon key light must be disabled on callback exception.");
                Assert.That(keyLight.cullingMask & LayerMask.GetMask("Default", "VFX"), Is.EqualTo(0),
                    "PlayMode Toon key light must not leak to world layers on callback exception.");
            }
            finally
            {
                RenderSettings.fog = previousFog;
                Object.DestroyImmediate(grayTexture);
            }
        }

        private static IEnumerator RejectExternalWorldRenderers(bool toon)
        {
            bool fog = RenderSettings.fog;
            using var preview = new global::Pal3.ResourceBrowser.ResourceModelPreview(null, toon);
            var worldCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var previewCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var worldMaterial = new Material(Shader.Find(toon ? "Pal3/ToonOpaque" : "Pal3/Opaque"));
            var previewMaterial = new Material(Shader.Find(toon ? "Pal3/ToonOpaque" : "Pal3/Opaque"));
            var redTexture = new Texture2D(1, 1);
            redTexture.SetPixel(0, 0, Color.red);
            redTexture.Apply();
            worldMaterial.mainTexture = redTexture;
            var greenTexture = new Texture2D(1, 1);
            greenTexture.SetPixel(0, 0, Color.green);
            greenTexture.Apply();
            previewMaterial.mainTexture = greenTexture;
            previewCube.GetComponent<MeshFilter>().sharedMesh = Object.Instantiate(previewCube.GetComponent<MeshFilter>().sharedMesh);
            SceneManager.MoveGameObjectToScene(previewCube, preview.Root.scene);
            previewCube.transform.SetParent(preview.Root.transform, false);
            previewCube.transform.localScale = Vector3.one * 2;
            previewCube.GetComponent<MeshRenderer>().sharedMaterial = previewMaterial;
            preview.ProjectReference(Vector3.zero, PreviewSize, PreviewSize);
            preview.GetCamera(out Vector3 cameraPosition, out Vector3 cameraTarget, out _);
            worldCube.transform.position = Vector3.MoveTowards(cameraPosition, cameraTarget, 2);
            worldCube.GetComponent<MeshRenderer>().sharedMaterial = worldMaterial;
            try
            {
                RenderSettings.fog = false;
                worldCube.SetActive(false);
                yield return null;
                var expected = Read(preview.PrepareFrame(PreviewSize, PreviewSize));
                Assert.That(expected.Any(pixel => pixel.g > pixel.r + 20 && pixel.g > pixel.b + 20), Is.True, "The isolated green model must be visible in the positive control.");
                worldCube.SetActive(true);
                yield return null;
                var actual = Read(preview.PrepareFrame(PreviewSize, PreviewSize));
                long delta = 0;
                for (int i = 0; i < expected.Length; i++)
                {
                    delta += Math.Abs(expected[i].r - actual[i].r) + Math.Abs(expected[i].g - actual[i].g) + Math.Abs(expected[i].b - actual[i].b);
                }

                TestContext.WriteLine("External world renderer pixel delta: " + delta);
                Assert.That(delta, Is.LessThanOrEqualTo(64));
            }
            finally
            {
                RenderSettings.fog = fog;
                Object.DestroyImmediate(worldCube);
                Object.DestroyImmediate(worldMaterial);
                Object.DestroyImmediate(redTexture);
                Object.DestroyImmediate(greenTexture);
            }
        }

        private static Texture2D CreateSolidTexture(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

        private static Material CreateToonMaterial(Texture2D texture)
        {
            var material = new Material(Shader.Find("Pal3/ToonOpaque"))
            {
                mainTexture = texture,
            };
            material.SetFloat("_ReceiveShadows", 1f);
            material.SetFloat("_IsCharacter", 0f);
            return material;
        }

        private static GameObject CreatePreviewQuad(
            global::Pal3.ResourceBrowser.ResourceModelPreview preview,
            string name,
            Vector3 normal,
            float halfSize,
            Material material)
        {
            GameObject quad = preview.CreateObject(name);
            quad.AddComponent<MeshFilter>().sharedMesh = CreateQuadMesh(normal, halfSize);
            MeshRenderer renderer = quad.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.receiveShadows = true;
            return quad;
        }

        private static GameObject CreatePreviewCube(
            global::Pal3.ResourceBrowser.ResourceModelPreview preview,
            string name,
            Material material)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            MeshFilter filter = cube.GetComponent<MeshFilter>();
            filter.sharedMesh = Object.Instantiate(filter.sharedMesh);
            SceneManager.MoveGameObjectToScene(cube, preview.Root.scene);
            cube.transform.SetParent(preview.Root.transform, false);
            MeshRenderer renderer = cube.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = true;
            return cube;
        }

        private static Mesh CreateQuadMesh(Vector3 normal, float halfSize)
        {
            Vector3 unitNormal = normal.normalized;
            Vector3 referenceUp = Mathf.Abs(Vector3.Dot(unitNormal, Vector3.up)) > 0.95f ? Vector3.back : Vector3.up;
            Vector3 tangentRight = Vector3.Cross(unitNormal, referenceUp).normalized;
            Vector3 tangentUp = Vector3.Cross(tangentRight, unitNormal).normalized;
            return new Mesh
            {
                vertices = new[]
                {
                    (-tangentRight - tangentUp) * halfSize,
                    (-tangentRight + tangentUp) * halfSize,
                    (tangentRight + tangentUp) * halfSize,
                    (tangentRight - tangentUp) * halfSize,
                },
                normals = new[]
                {
                    unitNormal,
                    unitNormal,
                    unitNormal,
                    unitNormal,
                },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(1f, 0f),
                },
                triangles = new[]
                {
                    0, 1, 2,
                    0, 2, 3,
                },
            };
        }

        private static Color32[] RenderCamera(Camera camera, RenderTexture target)
        {
            RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest
            {
                destination = target,
            });
            return Read(target);
        }

        private static Color32 CenterPixel(Color32[] pixels) => pixels[(PreviewSize / 2) * PreviewSize + (PreviewSize / 2)];

        private static float Luminance(Color32 pixel) => 0.2126f * pixel.r + 0.7152f * pixel.g + 0.0722f * pixel.b;

        private static void AssertPixelDeltaAtMost(Color32[] expected, Color32[] actual, long maxDelta, string message)
        {
            long delta = 0;
            for (int i = 0; i < expected.Length; i++)
            {
                delta += Math.Abs(expected[i].r - actual[i].r) +
                    Math.Abs(expected[i].g - actual[i].g) +
                    Math.Abs(expected[i].b - actual[i].b);
            }

            TestContext.WriteLine(message + " Pixel delta: " + delta);
            Assert.That(delta, Is.LessThanOrEqualTo(maxDelta), message);
        }

        private static Color32[] Read(RenderTexture target)
        {
            var previous = RenderTexture.active;
            var image = new Texture2D(PreviewSize, PreviewSize, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, PreviewSize, PreviewSize), 0, 0);
                image.Apply();
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }
    }
}
