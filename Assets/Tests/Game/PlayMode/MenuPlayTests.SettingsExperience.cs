// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using BattleEditor;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using UI;
    using Engine.Display;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UIElements;
    using UnityEngine.Rendering.Universal;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        [TestCase(false, 1, 0, "由系统管理")]
        [TestCase(true, 0, 0, "关闭")]
        [TestCase(true, 1, 2, "开启")]
        [TestCase(true, 1, 0, "仅软件限帧")]
        public void VSyncValueReflectsActualPacing(bool configurable, int preference, int applied, string expected)
        {
            Assert.That(MainMenu.VSyncValue(configurable, preference, applied), Is.EqualTo(expected));
        }

        [TestCase(DisplayPlatformKind.Desktop, 240, 60, 60, "STP · 适配目标 60 帧")]
        [TestCase(DisplayPlatformKind.Desktop, 60, 59.94, 59.94, "STP")]
        [TestCase(DisplayPlatformKind.Desktop, -1, 144, 144, "STP")]
        [TestCase(DisplayPlatformKind.Android, 60, 90, 45, "STP · 适配目标 45 帧")]
        [TestCase(DisplayPlatformKind.IOS, 90, 120, 60, "STP")]
        [TestCase(DisplayPlatformKind.IOS, 90, 60, 60, "STP · 适配目标 60 帧")]
        public void DisplayStatusDistinguishesAdaptationFromTheSavedCap(DisplayPlatformKind platform,
            int requested, double refresh, double adapted, string expected)
        {
            var capabilities = new DisplayCapabilities(platform, refresh, null);
            Assert.That(MainMenu.DisplayStatus("STP", requested, adapted, capabilities), Is.EqualTo(expected));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PlayerPlacementInvalidatesOnlyTheNextWorldFrame()
        {
            yield return BootAndEnter();
            var manager = Get<global::Pal3.Game.Camera.CameraManager>();
            var upscaling = Get<RenderingSettingsManager>().Upscaling;
            var camera = UnityEngine.Camera.main;
            var follow = (Vector3)Field(manager, "_lastLookAtPoint");
            Call(manager, "SnapToPlayer", follow);
            void BeginFrame() => Call(upscaling, "OnBeginCamera", default(UnityEngine.Rendering.ScriptableRenderContext), camera);
            BeginFrame();

            var state = ((IDictionary)Field(upscaling, "_cameras"))[camera];
            bool WouldReset()
            {
                // Probe a copy so only the real render callback consumes the invalidation.
                var history = (UpscalingController.CameraHistory)Field(state, "History");
                return history.BeginRender(camera.transform.position, camera.transform.rotation, Time.frameCount);
            }

            var rendering = Get<RenderingSettingsManager>();
            rendering.SetPaused(true);
            rendering.SetPaused(false);
            Assert.That(WouldReset(), Is.True, "A resume can lose textures without skipping a Unity frame.");
            BeginFrame();
            rendering.SetPaused(false);
            Assert.That(WouldReset(), Is.False);

            manager.OnPlayerPlaced(follow);
            Assert.That(WouldReset(), Is.False, "Placing a stationary player must not discard history.");
            var start = camera.transform.position;
            var rotation = camera.transform.rotation;
            manager.OnPlayerPlaced(follow + Vector3.right * 7.5f);
            Assert.That(Vector3.Distance(start, camera.transform.position), Is.EqualTo(7.5f).Within(.01f));
            Assert.That(Quaternion.Angle(rotation, camera.transform.rotation), Is.LessThan(.1f));
            Assert.That(WouldReset(), Is.True);
            BeginFrame();
            Assert.That(WouldReset(), Is.False);
#if PAL3A
            // With a fixed camera position a teleport can change only the view direction.
            manager.Execute(new CameraLockLegacyPositionCommand(1f, 2f, 3f));
            Call(manager, "SnapToPlayer", follow);
            BeginFrame();
            start = camera.transform.position;
            rotation = camera.transform.rotation;
            manager.OnPlayerPlaced(follow + camera.transform.right * (Vector3.Distance(follow, start) * .25f));
            Assert.That(camera.transform.position, Is.EqualTo(start));
            Assert.That(Quaternion.Angle(rotation, camera.transform.rotation), Is.InRange(1f, 44f));
            Assert.That(WouldReset(), Is.True);
            BeginFrame();
            Assert.That(WouldReset(), Is.False);

            // A pending lock defers placement until the next follow update.
            manager.Execute(new CameraLockLegacyPositionCommand(1f, 2f, 3f));
            manager.OnPlayerPlaced(follow);
            manager.LateUpdate(1f / 60f);
            Assert.That(camera.transform.position, Is.EqualTo(start));
            Assert.That(WouldReset(), Is.True);
            BeginFrame();
            Assert.That(WouldReset(), Is.False);

            // A three-phase bridge can leave the spring tracking while the script
            // changes the lock. Isolate the cut from the spring's own movement.
            manager.BindNativeThreePhasePoint(follow + camera.transform.right * 5f);
            manager.LateUpdate(1f / 60f);
            Assert.That(WouldReset(), Is.False, "A smooth spring pan must keep history.");
            BeginFrame();
            start = camera.transform.position;
            rotation = camera.transform.rotation;
            manager.Execute(new CameraSetHorizontalDirectionCommand(0f, 0f, 100f, 0f));
            manager.LateUpdate(0f);
            Assert.That(manager.IsNativeSpringActive, Is.True);
            Assert.That(Vector3.Distance(start, camera.transform.position), Is.InRange(.01f, .11f));
            Assert.That(Quaternion.Angle(rotation, camera.transform.rotation), Is.LessThan(45f));
            Assert.That(WouldReset(), Is.True, "The new lock moved the spring camera.");
            BeginFrame();
            manager.Execute(new CameraSetHorizontalDirectionCommand(0f, 0f, 100f, 0f));
            manager.LateUpdate(1f / 60f);
            Assert.That(WouldReset(), Is.False, "Repeating the same lock during a pan is not a cut.");
            manager.Execute(new CameraResetHorizontalDirectionCommand());
#endif
            manager.Execute(new CameraSetTransformCommand(0, 0, 200, 0, 0, 0));
            BeginFrame();
            var cut = new CameraSetTransformCommand(0, 0, 200, 20, 0, 0);
            manager.Execute(cut);
            Assert.That(WouldReset(), Is.True);
            BeginFrame();
            manager.Execute(cut);
            Assert.That(WouldReset(), Is.False);
            rotation = camera.transform.rotation;
            camera.transform.rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
            manager.Execute(cut);
            Assert.That(WouldReset(), Is.False, "An equivalent rotation must preserve history.");

            manager.Execute(new CameraPushStateCommand());
            manager.Execute(new CameraInterpolateTransformCommand(0, 0, 200, 40, 0, 0, 0));
            Assert.That(WouldReset(), Is.True, "Instant script move");
            BeginFrame();
            manager.Execute(new CameraPopStateCommand());
            Assert.That(WouldReset(), Is.True, "Restored script view");
            BeginFrame();
            manager.Execute(new CameraSetYawCommand(.05f));
            Assert.That(WouldReset(), Is.True, "Small yaw cut");
            BeginFrame();
            var fov = new CameraSetFieldOfViewCommand(camera.fieldOfView + 2f);
            manager.Execute(fov);
            Assert.That(WouldReset(), Is.True, "FOV only");
            BeginFrame();
            manager.Execute(fov);
            Assert.That(WouldReset(), Is.False);
            manager.Execute(new CameraInterpolateTransformCommand(5, 0, 200, 50, 0, 0, 1));
            Assert.That(WouldReset(), Is.False, "Continuous motion must keep the first frame's history.");

            manager.Execute(new CameraSetDefaultTransformCommand(0));
            BeginFrame();
            start = camera.transform.position;
            camera.transform.position += Vector3.right;
            manager.Execute(new CameraSetDefaultTransformCommand(0));
            Assert.That(camera.transform.position, Is.EqualTo(start));
            Assert.That(WouldReset(), Is.True);

#if PAL3A
            manager.Execute(new CameraUnlockLegacyPositionCommand());
#endif
            manager.Execute(new CameraSetDefaultTransformCommand(1));
            BeginFrame();
            start = camera.transform.position;
            var restore = manager.SetTeamTransitionDistance(30);
            Assert.That(Vector3.Distance(start, camera.transform.position), Is.InRange(.01f, 7.99f));
            Assert.That(WouldReset(), Is.True, "Team entry");
            BeginFrame();
            Assert.That(WouldReset(), Is.False);
            restore();
            Assert.That(WouldReset(), Is.True, "Team exit");
            BeginFrame();
            Assert.That(WouldReset(), Is.False);
            var focus = manager.CaptureCheckpointFocus();
            camera.transform.position += Vector3.right;
            BeginFrame();
            manager.RestoreCheckpointFocus(focus);
            Assert.That(WouldReset(), Is.True, "Restored checkpoint focus");
            BeginFrame();
            Assert.That(WouldReset(), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldRotationUsesTheRenderedEyeAndRestoresTheScriptPose()
        {
            yield return BootAndEnter();
            var manager = Get<global::Pal3.Game.Camera.CameraManager>();
            var source = UnityEngine.Camera.main;
            var settings = Get<GameSettings>();
            var upscaling = Get<RenderingSettingsManager>().Upscaling;
            var originalMethod = settings.Upscaling;
            var originalTarget = source.targetTexture;
            var target = RenderTexture.GetTemporary(320, 240, 24);
            var data = source.GetUniversalAdditionalCameraData();
            Vector3 Eye(string property)
            {
                // STP reads the eye history separately from the GPU view matrices.
                var motion = typeof(UniversalAdditionalCameraData).GetProperty("motionVectorsPersistentData", Members).GetValue(data);
                return (Vector3)motion.GetType().GetProperty(property, Members).GetValue(motion);
            }

            Vector3 renderEye = default;
            bool reset = false;
            void Observe(UnityEngine.Rendering.ScriptableRenderContext context, UnityEngine.Camera camera)
            {
                if (camera == source)
                {
                    renderEye = camera.transform.position;
                    reset = data.resetHistory;
                }
            }

            manager.Execute(new CameraPushStateCommand());
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += Observe;
            try
            {
                if (!string.IsNullOrEmpty(upscaling.UnavailableReason(UpscalingMethod.STP)))
                    Assert.Ignore("STP unavailable on this device");
                settings.Upscaling = UpscalingMethod.STP;
                upscaling.Update();
                source.targetTexture = target;
                manager.Execute(new CameraFollowPlayerCommand(0));
                var position = new Vector3(12f, 5f, -4f);
                var rotation = Quaternion.Euler(10f, 20f, 0f);
                source.transform.SetPositionAndRotation(position, rotation);
                Call(manager, "SetSceneRotation", new Vector3(0, 30, 0), true);
                yield return null;
                yield return null;
                Assert.That(upscaling.EffectiveMethod, Is.EqualTo(UpscalingMethod.STP));
                Vector3 first = source.cameraToWorldMatrix.GetColumn(3);
                Assert.That(Vector3.Distance(first, position), Is.GreaterThan(1f));
                Assert.That(Vector3.Distance(renderEye, first), Is.LessThan(.001f), "Scene culling must use the rendered eye.");
                Assert.That(Vector3.Distance(Eye("worldSpaceCameraPos"), first), Is.LessThan(.001f));

                Call(manager, "SetSceneRotation", new Vector3(1, 31, 2), false);
                yield return null;
                Vector3 second = source.cameraToWorldMatrix.GetColumn(3);
                Assert.That(Vector3.Distance(second, first), Is.GreaterThan(.01f));
                Ray center = manager.GetScreenPointRay(source.pixelRect.center);
                Assert.That(Vector3.Distance(center.origin, second), Is.LessThan(.001f));
                Assert.That(Vector3.Angle(center.direction, -source.cameraToWorldMatrix.GetColumn(2)), Is.LessThan(.05f));
                Assert.That(Vector3.Distance(Eye("previousWorldSpaceCameraPos"), first), Is.LessThan(.001f));
                Assert.That(Vector3.Distance(Eye("worldSpaceCameraPos"), second), Is.LessThan(.001f));
                var state = ((IDictionary)Field(upscaling, "_cameras"))[source];
                var history = Field(state, "History");
                Assert.That(Vector3.Distance((Vector3)Field(history, "_position"), second), Is.LessThan(.001f));
                Assert.That(Vector3.Angle((Quaternion)Field(history, "_rotation") * Vector3.forward, center.direction), Is.LessThan(.05f));
                Assert.That(reset, Is.False, "Small view rotations must retain temporal history.");
                Assert.That(source.transform.position, Is.EqualTo(position));
                Assert.That(Quaternion.Angle(source.transform.rotation, rotation), Is.LessThan(.01f));

                var snapshots = Get<RenderingSettingsManager>().Snapshots;
                snapshots.Render(source, target);
                var snapshot = (UnityEngine.Camera)Field(snapshots, "_camera");
                Assert.That(Vector3.Distance(snapshot.transform.position, second), Is.LessThan(.001f));
                Assert.That(Vector3.Angle(snapshot.transform.forward, -source.cameraToWorldMatrix.GetColumn(2)), Is.LessThan(.05f));
                Assert.That(snapshot.depthTextureMode & DepthTextureMode.MotionVectors, Is.EqualTo(DepthTextureMode.None));

                Call(manager, "SetSceneRotation", new Vector3(0, 120, 0), false);
                yield return null;
                Assert.That(reset, Is.True, "A large rendered rotation can leave the script transform unchanged.");
                yield return null;
                Assert.That(reset, Is.False, "A cut must reset only one frame.");

                // Simulate a failed begin-camera callback without aborting URP.
                var context = default(UnityEngine.Rendering.ScriptableRenderContext);
                Call(manager, "BeginRotatedView", context, source);
                Call(manager, "EndRotatedContext", context, new System.Collections.Generic.List<UnityEngine.Camera> { source });
                Assert.That(source.transform.position, Is.EqualTo(position));
            }
            finally
            {
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= Observe;
                Call(manager, "ResetSceneRotation");
                manager.Execute(new CameraPopStateCommand());
                source.targetTexture = originalTarget;
                RenderTexture.ReleaseTemporary(target);
                settings.Upscaling = originalMethod;
                upscaling.Update();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TemporalCameraReleasesOnlyItsOwnDepthFlags()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var upscaling = Get<RenderingSettingsManager>().Upscaling;
            if (!string.IsNullOrEmpty(upscaling.UnavailableReason(UpscalingMethod.STP)))
                Assert.Ignore("STP unavailable on this device");
            var original = settings.Upscaling;
            var camera = UnityEngine.Camera.main;
            var previousTarget = camera.targetTexture;
            var target = RenderTexture.GetTemporary(320, 240, 24);
            settings.Upscaling = UpscalingMethod.Basic;
            upscaling.Update();
            var flags = camera.depthTextureMode;
            try
            {
                camera.targetTexture = target;
                camera.depthTextureMode = DepthTextureMode.DepthNormals;
                settings.Upscaling = UpscalingMethod.STP;
                upscaling.Update();
                yield return null;
                yield return null;
                Assert.That(camera.depthTextureMode.HasFlag(DepthTextureMode.MotionVectors), Is.True);
                settings.Upscaling = UpscalingMethod.Basic;
                upscaling.Update();
                Assert.That(camera.depthTextureMode, Is.EqualTo(DepthTextureMode.DepthNormals));
                camera.depthTextureMode = DepthTextureMode.Depth;
                settings.Upscaling = UpscalingMethod.STP;
                upscaling.Update();
                yield return null;
                camera.depthTextureMode |= DepthTextureMode.DepthNormals;
                settings.Upscaling = UpscalingMethod.Native;
                upscaling.Update();
                Assert.That(camera.depthTextureMode, Is.EqualTo(DepthTextureMode.Depth | DepthTextureMode.DepthNormals));
                camera.depthTextureMode = DepthTextureMode.MotionVectors;
                var existing = camera.depthTextureMode;
                settings.Upscaling = UpscalingMethod.STP;
                upscaling.Update();
                settings.Upscaling = UpscalingMethod.Basic;
                upscaling.Update();
                Assert.That(camera.depthTextureMode, Is.EqualTo(existing));
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.ReleaseTemporary(target);
                settings.Upscaling = UpscalingMethod.Basic;
                upscaling.Update();
                camera.depthTextureMode = flags;
                settings.Upscaling = original;
                upscaling.Update();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RestartedWorldRotationClearsTheMatrixOnTheCutFrame()
        {
            yield return BootAndEnter();
            var manager = Get<global::Pal3.Game.Camera.CameraManager>();
            var camera = UnityEngine.Camera.main;
            manager.Execute(new CameraFollowPlayerCommand(0));
            var unrotated = camera.worldToCameraMatrix;
            try
            {
                Call(manager, "StartSceneRotation", Vector3.zero, new Vector3(0, 30, 0), 0f);
                manager.LateUpdate(0f);
                Assert.That(camera.worldToCameraMatrix, Is.Not.EqualTo(unrotated));

                // The next inverse rotation starts at zero. The first frame
                // consumes the cut, so it must already use the unrotated view.
                manager.Execute(new SceneRotateWorldInverseCommand(0, 60, 0));
                manager.LateUpdate(0f);
                Assert.That(camera.worldToCameraMatrix, Is.EqualTo(unrotated));
            }
            finally
            {
                Call(manager, "ResetSceneRotation");
                manager.Execute(new CameraFollowPlayerCommand(1));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldSnapshotsFollowSceneSkyboxChanges()
        {
            yield return BootAndEnter();
            var host = new GameObject("Snapshot sky test");
            var sky = new Material(Shader.Find("Skybox/6 Sided"));
            var target = RenderTexture.GetTemporary(64, 64, 24);
            var sample = new Texture2D(1, 1);
            var previous = RenderTexture.active;
            var globalSky = RenderSettings.skybox;
            try
            {
                var source = host.AddComponent<UnityEngine.Camera>();
                source.enabled = false;
                source.clearFlags = CameraClearFlags.Skybox;
                source.backgroundColor = Color.blue;
                source.cullingMask = 0;
                RenderSettings.skybox = null;
                var local = host.AddComponent<Skybox>();
                foreach (string side in new[] { "_FrontTex", "_BackTex", "_LeftTex", "_RightTex", "_UpTex", "_DownTex" })
                    sky.SetTexture(side, Texture2D.whiteTexture);
                sky.SetColor("_Tint", Color.red);
                local.material = sky;
                Color Capture()
                {
                    Rendering.WorldSnapshotRenderer.Capture(source, target);
                    RenderTexture.active = target;
                    sample.ReadPixels(new Rect(32, 32, 1, 1), 0, 0);
                    return sample.GetPixel(0, 0);
                }

                var withSky = Capture();
                Assert.That(withSky.r, Is.GreaterThan(withSky.b + .25f), withSky.ToString());
                local.material = null;
                var withoutSky = Capture();
                Assert.That(withoutSky.b, Is.GreaterThan(withoutSky.r + .25f), withoutSky.ToString());
            }
            finally
            {
                RenderSettings.skybox = globalSky;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(sample);
                UnityEngine.Object.Destroy(sky);
                UnityEngine.Object.Destroy(host);
            }
        }

        [Test]
        public void AutoSaveReadbackPreservesVerticalOrientation()
        {
            if (!SystemInfo.supportsAsyncGPUReadback)
                Assert.Ignore("GPU readback is unavailable.");
            const int size = SaveScreenshot.Size;
            var image = new Texture2D(1, 2, TextureFormat.RGB24, false) { filterMode = FilterMode.Point };
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            try
            {
                image.SetPixel(0, 0, Color.blue);
                image.SetPixel(0, 1, Color.red);
                image.Apply();
                Graphics.Blit(image, target);
                RenderTexture.active = previous;
                var preview = new SaveScreenshot.AutoSavePreview(null);
                if (!preview.TryBegin(target))
                    Assert.Ignore("Readback of this target format is unavailable.");
                target = null; // Ownership passed to the completion callback.
                var save = new GameSaveSnapshot();
                Assert.That(preview.Finish(save, wait: true), Is.True);
                Assert.That(image.LoadImage(save.Screenshot), Is.True);
                Assert.That(image.GetPixel(size / 2, size / 4).b, Is.GreaterThan(.8f));
                Assert.That(image.GetPixel(size / 2, 3 * size / 4).r, Is.GreaterThan(.8f));
            }
            finally
            {
                RenderTexture.active = previous;
                if (target != null)
                    RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(image);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldSnapshotsKeepTheWorldCameraAndItsHistoryIsolated()
        {
            yield return BootAndEnter();
            var source = UnityEngine.Camera.main;
            var originalTarget = source.targetTexture;
            var originalActive = RenderTexture.active;
            var cameraData = source.GetUniversalAdditionalCameraData();
            bool reset = cameraData.resetHistory;
            var depth = cameraData.requiresDepthOption;
            var color = cameraData.requiresColorOption;
            UnityEngine.Camera snapshot = null;
            int renders = 0;
            bool reused = true;
            bool usesSource = true;
            void Observe(UnityEngine.Rendering.ScriptableRenderContext context, UnityEngine.Camera camera)
            {
                if (renders == 0)
                    snapshot = camera;
                reused &= camera == snapshot;
                usesSource &= Rendering.WorldSnapshotRenderer.SceneCamera(camera) == source;
                renders++;
            }

            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += Observe;
            try
            {
                cameraData.requiresDepthOption = CameraOverrideOption.On;
                cameraData.requiresColorOption = CameraOverrideOption.On;
                byte[] manual = SaveScreenshot.CaptureScene(source);
                Assert.That(manual, Is.Not.Null);
                Assert.That(SaveScreenshot.IsValid(manual), Is.True);
                var snapshotData = snapshot.GetUniversalAdditionalCameraData();
                Assert.That(snapshotData.requiresDepthOption, Is.EqualTo(CameraOverrideOption.On));
                Assert.That(snapshotData.requiresColorOption, Is.EqualTo(CameraOverrideOption.On));
                Assert.That(snapshotData.antialiasing, Is.EqualTo(AntialiasingMode.None));
                cameraData.requiresDepthOption = CameraOverrideOption.UsePipelineSettings;
                cameraData.requiresColorOption = CameraOverrideOption.Off;
                var preview = new SaveScreenshot.AutoSavePreview(source);
                Assert.That(snapshotData.requiresDepthOption, Is.EqualTo(CameraOverrideOption.UsePipelineSettings));
                Assert.That(snapshotData.requiresColorOption, Is.EqualTo(CameraOverrideOption.Off));
                var save = new GameSaveSnapshot();
                Assert.That(preview.Finish(save, wait: true), Is.True);
                Assert.That(save.Screenshot, Is.Not.Null);
                Assert.That(SaveScreenshot.IsValid(save.Screenshot), Is.True);
#if PAL3A
                byte[] picture = SaveScreenshot.CaptureTaskPicture(source);
                Assert.That(picture, Is.Not.Null);
                Assert.That(SaveScreenshot.IsValid(picture), Is.True);
#endif
                Assert.That(renders, Is.GreaterThanOrEqualTo(2));
                Assert.That(reused, Is.True);
                Assert.That(usesSource, Is.True);
                Assert.That(Rendering.WorldSnapshotRenderer.SceneCamera(snapshot), Is.SameAs(snapshot));
                Assert.That(snapshot, Is.Not.SameAs(source));
                Assert.That(snapshot.cameraType, Is.EqualTo(CameraType.Preview));
                Assert.That(snapshot.enabled, Is.False);
                Assert.That(snapshot.targetTexture, Is.Null);
                Assert.That(source.targetTexture, Is.SameAs(originalTarget));
                Assert.That(RenderTexture.active, Is.SameAs(originalActive));
                Assert.That(cameraData.resetHistory, Is.EqualTo(reset));
            }
            finally
            {
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= Observe;
                cameraData.requiresDepthOption = depth;
                cameraData.requiresColorOption = color;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UpscalingCoordinatesStoryFiltersWithRenderedCameraData()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var rendering = Get<RenderingSettingsManager>();
            var effects = Get<Effect.PostProcessing.PostProcessManager>();
            var previousMethod = settings.Upscaling;
            var previousQuality = settings.UpscalingQuality;
            int previousEffect = effects.GetCurrentAppliedEffectMode();
            var camera = UnityEngine.Camera.main;
            var previousTarget = camera.targetTexture;
            var target = new RenderTexture(320, 240, 24);
            camera.targetTexture = target;
            try
            {
                // Spatial MetalFX bypasses the pass at a saved custom scale of 100%.
                settings.UpscalingQuality = UpscalingQuality.Quality;
                foreach (var method in UpscalingPolicy.Methods)
                {
                    if (!string.IsNullOrEmpty(rendering.Upscaling.UnavailableReason(method)))
                        continue;
                    settings.Upscaling = method;
                    foreach (int filter in new[] { -1, 1, -1 })
                    {
                        Pal3.Instance.Execute(new EffectSetScreenEffectCommand(filter));
                        yield return null;
                        yield return null;
                        Assert.That(camera.allowHDR, Is.False, method + " main camera HDR");
                        Assert.That(rendering.Upscaling.EffectiveMethod, Is.EqualTo(method));
                        bool expected = UpscalingPolicy.RequiresPostProcessing(method) || filter == 1;
                        Assert.That(camera.GetUniversalAdditionalCameraData().renderPostProcessing, Is.EqualTo(expected), method + " live camera flag");
                        Assert.That((bool)Field(rendering.Upscaling, "_postProcessingObserved"), Is.EqualTo(expected), method + " submitted camera data");
                        Assert.That(rendering.Upscaling.Status(), Does.Contain("→"), method.ToString());
                        Debug.Log($"[UpscalingQA] Post {method} filter={filter} submitted={expected}");
                    }
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                UnityEngine.Object.Destroy(target);
                settings.UpscalingQuality = previousQuality;
                settings.Upscaling = previousMethod;
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(previousEffect));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator UpscalingStatusRequiresTheCurrentRenderContext()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var upscaling = Get<RenderingSettingsManager>().Upscaling;
            Assert.That(upscaling.IsReady, Is.True);
            string unavailable = upscaling.UnavailableReason(UpscalingMethod.STP);
            if (!string.IsNullOrEmpty(unavailable))
                Assert.Ignore(unavailable);
            var previous = settings.Upscaling;
            var camera = UnityEngine.Camera.main;
            var previousTarget = camera.targetTexture;
            var target = new RenderTexture(480, 360, 24);
            try
            {
                camera.targetTexture = target;
                settings.Upscaling = UpscalingMethod.STP;
                yield return null;
                yield return null;
                Assert.That(upscaling.EffectiveMethod, Is.EqualTo(UpscalingMethod.STP));
                Assert.That(upscaling.Status(), Does.Contain("→"));
                // Same camera and flags, but the upscaler did not acquire a context this time.
                Call(upscaling, "ReportFrame", camera, 320, 240, 480, 360, true);
                Assert.That(upscaling.Status(), Is.EqualTo("当前相机未执行时域重建"));
                yield return null;
                Assert.That(upscaling.Status(), Does.Contain("→"));
            }
            finally
            {
                camera.targetTexture = previousTarget;
                UnityEngine.Object.Destroy(target);
                settings.Upscaling = previous;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RenderingSettingsReleaseOnlyOwnedFrameLimits()
        {
            yield return BootAndEnter();
            int sync = QualitySettings.vSyncCount;
            int rate = Application.targetFrameRate;
            try
            {
                QualitySettings.vSyncCount = 3;
                Application.targetFrameRate = 13;
                var settings = Get<GameSettings>();
                using (var owner = new RenderingSettingsManager(settings))
                {
                    Assert.That(Application.targetFrameRate, Is.EqualTo(owner.DisplaySettings.Plan.FrameRate));
                }
                Assert.That(QualitySettings.vSyncCount, Is.EqualTo(3));
                Assert.That(Application.targetFrameRate, Is.EqualTo(13));
                int replacementSync;
                using (var owner = new RenderingSettingsManager(settings))
                {
                    Application.targetFrameRate = 23;
                    replacementSync = owner.DisplaySettings.Plan.VSyncCount == 2 ? 1 : 2;
                    QualitySettings.vSyncCount = replacementSync;
                }
                Assert.That(QualitySettings.vSyncCount, Is.EqualTo(replacementSync));
                Assert.That(Application.targetFrameRate, Is.EqualTo(23));
            }
            finally
            {
                QualitySettings.vSyncCount = sync;
                Application.targetFrameRate = rate;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SettingsWaterOffersThreeQualityLevels()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            var original = settings.ToonWaterQuality;
            bool toon = settings.ToonRendering;
            try
            {
                settings.ToonRendering = true;
                settings.ToonWaterQuality = WaterQuality.RealtimeReflection;
                menu.ShowMenu();
                Call(menu, "OpenSettings", UI.Options.SettingsTab.Effects, 0);
                var screen = (UI.Options.SettingsScreen)Field(menu, "_options");
                var items = (System.Collections.Generic.List<UI.Options.SettingItem>)Field(screen, "_items");
                int index = items.FindIndex(item => item.Preview == UI.Options.SettingPreview.Water);
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                Assert.That(items[index].Choices, Has.Length.EqualTo(3));
                Assert.That(items[index].Value, Is.EqualTo(2));
                var row = (VisualElement)((IList)Field(screen, "_rows"))[index];
                yield return Wait(() => row.worldBound.width > 0, "water choice layout");
                yield return TapSetting(row.Q(className: "word"));
                Assert.That(screen.FocusIndex, Is.EqualTo(index));
                yield return TapSetting(row.Q("value"));
                var choices = (ScrollView)Field(screen, "_choices");
                Assert.That(choices.childCount, Is.EqualTo(3));
                var middle = choices[(int)WaterQuality.Enhanced];
                yield return Wait(() => middle.worldBound.width > 0, "water choice popup");
                yield return TapSetting(middle);
                Assert.That(Field(screen, "_overlay"), Is.Null);
                Assert.That(settings.ToonWaterQuality, Is.EqualTo(WaterQuality.Enhanced));

                foreach (var expected in new[] { WaterQuality.Off, WaterQuality.RealtimeReflection, WaterQuality.Enhanced })
                {
                    Call(screen, "Adjust", -1);
                    Assert.That(settings.ToonWaterQuality, Is.EqualTo(expected));
                }
            }
            finally
            {
                settings.ToonWaterQuality = original;
                settings.ToonRendering = toon;
                settings.SaveSettings();
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SettingsToggleOnlyChangesFromItsCaptionOrSwitch()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            bool enhanced = settings.ToonRendering;
            bool original = settings.ToonContactShadows;
            try
            {
                settings.ToonRendering = true;
                menu.ShowMenu();
                Call(menu, "OpenSettings", UI.Options.SettingsTab.Effects, 0);
                var screen = (UI.Options.SettingsScreen)Field(menu, "_options");
                var items = (System.Collections.Generic.List<UI.Options.SettingItem>)Field(screen, "_items");
                int index = items.FindIndex(item => item.Preview == UI.Options.SettingPreview.Ambient);
                var row = (VisualElement)((IList)Field(screen, "_rows"))[index];
                yield return Wait(() => row.worldBound.width > 0, "effects toggle layout");
                foreach (string device in new[] { "touch", "mouse" })
                {
                    foreach (var target in new[] { row.Q(className: "word"), row, row.Q(className: "glyph") })
                    {
                        yield return TapSetting(target, device);
                        Assert.That(screen.FocusIndex, Is.EqualTo(index));
                        Assert.That(settings.ToonContactShadows, Is.EqualTo(original), device);
                    }
                    yield return TapSetting(row.Q("value"), device);
                    Assert.That(settings.ToonContactShadows, Is.EqualTo(!original), device);
                    yield return TapSetting(row.Q(className: "toggle"), device);
                    Assert.That(settings.ToonContactShadows, Is.EqualTo(original), device);
                }
                var choice = (VisualElement)((IList)Field(screen, "_rows"))[0];
                yield return TapSetting(choice.Q(className: "word"));
                Assert.That(Field(screen, "_overlay"), Is.Null);
                yield return TapSetting(choice.Q("value"));
                Assert.That(Field(screen, "_overlay"), Is.Not.Null);
            }
            finally
            {
                settings.ToonContactShadows = original;
                settings.ToonRendering = enhanced;
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator EditorSettingTitlesOnlySelectThePreview()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            try
            {
                Call(menu, "ShowEditorGlobalSettings");
                var screen = (UI.Toolkit.LibraryScreen)Field(menu, "_library");
                var page = screen.CurrentPage;
                var entry = page.Rows[1];
                var row = ((IList)Field(screen, "_buttons")).Cast<VisualElement>().First(v => v.userData == entry);
                yield return Wait(() => row.worldBound.width > 0, "editor settings layout");
                for (int i = 0; i < 2; i++)
                {
                    yield return TapSetting(row.Q(className: "word"));
                    Assert.That(screen.CurrentPage, Is.SameAs(page));
                }
                yield return TapSetting(row.Q("value"));
                Assert.That(screen.CurrentPage.Rows[1].Value, Is.Not.EqualTo(entry.Value));

                var book = screen.CurrentPage.Rows.Single(e => e.Name == "开启降妖谱");
                row = ((IList)Field(screen, "_buttons")).Cast<VisualElement>().First(v => v.userData == book);
                yield return Wait(() => row.worldBound.width > 0, "justice book toggle layout");
                yield return TapSetting(row.Q(className: "word"));
                Assert.That(screen.CurrentPage.Rows.Single(e => e.Name == book.Name).Toggle, Is.EqualTo(book.Toggle));
                yield return TapSetting(row.Q("value"));
                Assert.That(screen.CurrentPage.Rows.Single(e => e.Name == book.Name).Toggle, Is.EqualTo(!book.Toggle));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator LongPluginDescriptionScrollsWithoutMovingSelection()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var pad = CreateTestDevice<Gamepad>();
            var restoreSize = SetRenderSize(new Vector2Int(720, 960));
            try
            {
                yield return null;
                menu.ShowMenu();
                Call(menu, "ShowSettings");
                var screen = (UI.Options.SettingsScreen)Field(menu, "_options");
                yield return MenuPress(screen, "keyboard", null, Key.Q);
                Assert.That(screen.Tab, Is.EqualTo(UI.Options.SettingsTab.Plugins));
                var items = (System.Collections.Generic.List<UI.Options.SettingItem>)Field(screen, "_items");
                int previous = items.FindIndex(item => item.BuiltInPack && item.Enabled);
                Assert.That(previous, Is.Positive);
                int index = previous + 1;
                items[index] = new UI.Options.SettingItem("导入测试", "box", UI.Options.SettingPreview.Pack,
                    new string('剑', 200), "导入")
                {
                    Write = _ => Assert.Fail("Scrolling toggled the plugin")
                };
                Call(screen, "Focus", previous, true);
                yield return null;
                // The same deflection first selects the imported pack, then scrolls its description.
                InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.down });
                yield return new WaitForSecondsRealtime(.6f);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(screen.FocusIndex, Is.EqualTo(index));
                var body = ((VisualElement)Field(screen, "_preview")).Q<ScrollView>();
                Assert.That(body.scrollOffset.y, Is.Positive);
                body.scrollOffset = Vector2.zero;
                yield return MenuPress(screen, "keyboard", null, Key.PageDown);
                Assert.That(body.scrollOffset.y, Is.Positive);
                yield return MenuPress(screen, "keyboard", null, Key.PageUp);
                Assert.That(body.scrollOffset.y, Is.Zero);
                InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.down });
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(body.scrollOffset.y, Is.Positive);
                Assert.That(screen.FocusIndex, Is.EqualTo(index));
                // While navigating with the left stick, moving the right one must not cancel repeat.
                items[index + 1] = items[index];
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.down });
                yield return null;
                yield return null;
                Assert.That(screen.FocusIndex, Is.EqualTo(index + 1));
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = Vector2.down, rightStick = Vector2.right });
                yield return new WaitForSecondsRealtime(.55f);
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(screen.FocusIndex, Is.GreaterThan(index + 1));

                // The full name on the removal page must stay above the pack ID.
                items[index + 2] = new UI.Options.SettingItem("卸载插件", "box", UI.Options.SettingPreview.TextOnly,
                    new string('剑', 80), "custom-pack")
                {
                    LinkCaption = "卸载",
                    Open = () => Assert.Fail("Unexpected uninstall")
                };
                Call(screen, "Focus", index + 1, true);
                yield return MenuPress(screen, "keyboard", null, Key.DownArrow);
                Assert.That(screen.FocusIndex, Is.EqualTo(index + 2));
                var name = ((VisualElement)Field(screen, "_preview")).Q<ScrollView>();
                var note = (Label)Field(screen, "_note");
                Assert.That(name.worldBound.yMax, Is.LessThanOrEqualTo(note.worldBound.yMin + 1));
            }
            finally
            {
                menu.HideMenu();
                restoreSize();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator RepeatedPluginTitleTapsNeverToggleThePlugin()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            try
            {
                Call(menu, "ShowSettings");
                var screen = (UI.Options.SettingsScreen)Field(menu, "_options");
                yield return MenuPress(screen, "keyboard", null, UnityEngine.InputSystem.Key.Q);
                Assert.That(screen.Tab, Is.EqualTo(UI.Options.SettingsTab.Plugins));
                var items = (System.Collections.Generic.List<UI.Options.SettingItem>)Field(screen, "_items");
                int index = items.FindIndex(item => item.BuiltInPack && item.Enabled);
                Assert.That(index, Is.Positive);
                int toggles = 0;
                items[index].Write = _ => toggles++;
                var row = (VisualElement)((IList)Field(screen, "_rows"))[index];
                yield return Wait(() => row.worldBound.width > 0, "plugin list layout");
                ((ScrollView)Field(screen, "_list")).ScrollTo(row);
                yield return null;
                yield return TapSetting(row.Q(className: "word"));
                yield return TapSetting(row.Q(className: "word"), "mouse");
                Assert.That(screen.FocusIndex, Is.EqualTo(index));
                Assert.That(Field(screen, "_compare"), Is.Not.Null);
                Assert.That(toggles, Is.Zero);
                yield return TapSetting(row.Q("value"));
                Assert.That(toggles, Is.EqualTo(1));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator FormationStrategyTitlesOnlyMoveFocus()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            try
            {
                menu.ShowFormation((Core.Contract.Enums.PlayerActorId)0);
                var screen = (UI.Party.FormationScreen)Field(menu, "_party");
                var lineup = (UI.Party.FormationMenu)Field(screen, "_lineup");
                int flags = 33;
                lineup.Strategy = _ => flags;
                lineup.Toggle = (_, bit) => flags ^= 1 << bit;
                var controls = (VisualElement)Field(screen, "_controls");
                var strategy = controls.Children().First(v => v.userData?.ToString() == "Strategy");
                yield return Wait(() => strategy.worldBound.width > 0, "formation controls");
                yield return TapSetting(strategy);
                VisualElement Row() => controls.Children().First(v => v.userData is int i && i == 1);
                yield return TapSetting(Row());
                Assert.That(Field(screen, "_option"), Is.EqualTo(1));
                Assert.That(flags, Is.EqualTo(33));
                yield return TapSetting(Row().Q(className: "toggle"));
                Assert.That(flags, Is.EqualTo(49));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        private static IEnumerator TapSetting(VisualElement target, string device = "touch")
        {
            var point = target.worldBound.center * (Screen.height / target.panel.visualTree.worldBound.height);
            return ActivatePoint(new Vector2(point.x, Screen.height - point.y), device);
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SettingsReadBrowserPreservesItsParentAndVsyncKeepsFocus()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            int sync = settings.VSyncCount;
            int rate = settings.TargetFrameRate;
            bool returnedToOrigin = false;
            menu.ShowMenu();
            typeof(MainMenu).GetField("_settingsReturn", Members).SetValue(menu, (System.Action)(() => returnedToOrigin = true));
            try
            {
                Call(menu, "OpenSettings", UI.Options.SettingsTab.Display, 0);
                yield return null;
                var screen = (UI.Options.SettingsScreen)Field(menu, "_options");
                int Row(UI.Options.SettingPreview preview) =>
                    ((System.Collections.Generic.List<UI.Options.SettingItem>)Field(screen, "_items"))
                    .FindIndex(item => item.Preview == preview);
                int vsync = Row(UI.Options.SettingPreview.Sync);
                if (vsync >= 0)
                {
                    Call(screen, "Focus", vsync, true);
                    settings.TargetFrameRate = 17;
                    Call(screen, "OnCommand", UI.Toolkit.MenuCommand.Confirm, null);
                    yield return null;
                    Assert.That(settings.VSyncCount > 0, Is.EqualTo(sync == 0));
                    Assert.That(screen.FocusIndex, Is.EqualTo(vsync));
                    Assert.That(settings.TargetFrameRate, Is.EqualTo(17));
                }

                Call(screen, "SwitchTab", (int)UI.Options.SettingsTab.Advanced);
                int saves = Row(UI.Options.SettingPreview.Saves);
                Assert.That(saves, Is.GreaterThanOrEqualTo(0));
                Call(screen, "Focus", saves, true);
                for (int i = 0; i < 2; i++)
                {
                    Call(screen, "OnCommand", UI.Toolkit.MenuCommand.Confirm, null);
                    yield return null;
                    var browser = (UI.Saves.SaveScreen)Field(menu, "_saves");
                    Assert.That(((UI.Saves.SaveBrowser)Field(browser, "_model")).Page, Is.EqualTo(UI.Saves.SavePage.Manage));
                    browser.Back();
                    yield return null;
                    screen = (UI.Options.SettingsScreen)Field(menu, "_options");
                    Assert.That(screen.Tab, Is.EqualTo(UI.Options.SettingsTab.Advanced));
                    Assert.That(screen.FocusIndex, Is.EqualTo(saves));
                    Assert.That((bool)Field(menu, "_settingsSaveBrowser"), Is.False);
                }
                screen.Back();
                yield return null;
                Assert.That(returnedToOrigin, Is.True, "Nested save-page settings must preserve the original settings destination.");
            }
            finally
            {
                settings.TargetFrameRate = rate;
                settings.VSyncCount = sync;
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator BattleSamplesMotionAndCameraBetweenSimulationSteps()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var states = Get<GameStateManager>();
            bool previousBattles = settings.IsTurnBasedCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                uint enemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var session = manager.Session;
                session.SetAutomatic(global::Pal3.Battle.BattleSide.Ally, false);
                session.SetAutomatic(global::Pal3.Battle.BattleSide.Enemy, false);
                var preview = (BattlePreview)Field(manager, "_view");
                Assert.That(preview.View.LimitToDisplayRefreshRate, Is.False);
                preview.Camera.StopList();
                preview.Camera.SetQuake(20, 3, .1f);
                // Start between steps so float rounding at a boundary cannot shift the first tick.
                manager.Update(.125f);
                var actors = (IDictionary)Field(preview, "_actors");
                string id = session.Actors.First(actor => actor.AliveFlag && actor.NativeAnimationClip != null).Id;
                long start = session.Tick;
                uint Pose() => (uint)Field(Field(actors[id], "Renderer"), "_lastGeometryTick");
                uint previousPose = Pose();
                preview.View.GetCamera(out Vector3 previousCamera, out _, out _);
                foreach (int fps in new[] { 60, 120 })
                {
                    int poses = 0, cameras = 0;
                    for (int frame = 0; frame < fps; frame++)
                    {
                        manager.Update(1f / fps);
                        uint pose = Pose();
                        preview.View.GetCamera(out Vector3 camera, out _, out _);
                        if (pose != previousPose)
                            poses++;
                        if (camera != previousCamera)
                            cameras++;
                        previousPose = pose;
                        previousCamera = camera;
                    }
                    Debug.Log($"[BattleMotionQA] {fps} Hz: {poses} body changes, {cameras} camera changes, {session.Tick - start} steps");
                    Assert.That(session.Tick - start, Is.EqualTo(50));
                    Assert.That(poses, Is.GreaterThanOrEqualTo(fps - 3));
                    Assert.That(cameras, Is.GreaterThanOrEqualTo(fps - 3));
                    start = session.Tick;
                }
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                settings.IsTurnBasedCombatEnabled = previousBattles;
            }
        }

        private static void CheckBattleVolumeIsolation(BattlePreview preview, UnityEngine.Camera camera)
        {
            var volumes = UnityEngine.Rendering.VolumeManager.instance;
            var previous = volumes.stack;
            var scene = volumes.CreateStack();
            volumes.Update(scene, null, 0);
            var color = scene.GetComponent<ColorAdjustments>();
            float baseline = color.postExposure.value;
            color.postExposure.Override(baseline + 4f);
            float? exposure = null;
            void Observe(UnityEngine.Rendering.ScriptableRenderContext context, UnityEngine.Camera current)
            {
                if (current == camera)
                    exposure = volumes.stack.GetComponent<ColorAdjustments>().postExposure.value;
            }

            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += Observe;
            try
            {
                volumes.stack = scene;
                preview.View.Render(800, 600);
                Assert.That(exposure, Is.EqualTo(baseline));
                Assert.That(volumes.stack, Is.SameAs(scene));
                Assert.That(color.postExposure.value, Is.EqualTo(baseline + 4f));
            }
            finally
            {
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= Observe;
                volumes.stack = previous;
                volumes.DestroyStack(scene);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator BattleUpscalingRendersOffscreenWithAndWithoutOriginalTrail()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var rendering = Get<RenderingSettingsManager>();
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var states = Get<GameStateManager>();
            var previousMethod = settings.Upscaling;
            var previousQuality = settings.UpscalingQuality;
            bool previousBattles = settings.IsTurnBasedCombatEnabled;
            int previousSamples = settings.AntiAliasing;
            var errors = new System.Collections.Generic.List<string>();
            void Observe(string message, string stack, LogType type)
            {
                if (type is LogType.Error or LogType.Exception)
                    errors.Add(message + "\n" + stack);
            }
            Application.logMessageReceived += Observe;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.UpscalingQuality = UpscalingQuality.Quality;
                settings.AntiAliasing = 4;
                uint enemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                Assert.That(manager.Session, Is.Not.Null);
                MuteRuntimeBattleAudio(manager);
                manager.Session.SetAutomatic(global::Pal3.Battle.BattleSide.Ally, false);
                manager.Session.SetAutomatic(global::Pal3.Battle.BattleSide.Enemy, false);
                var preview = (BattlePreview)Field(manager, "_view");
                var camera = (UnityEngine.Camera)Field(preview.View, "_camera");
                var overlay = Field(manager, "_overlay");
                var display = (UnityEngine.Camera)Field(overlay, "_displayCamera");
                preview.View.Render(800, 600);
                var controller = preview.Camera.Controller;
                var state = ((IDictionary)Field(rendering.Upscaling, "_cameras"))[camera];
                bool WouldReset()
                {
                    var history = (UpscalingController.CameraHistory)Field(state, "History");
                    return history.BeginRender(camera.transform.position, camera.transform.rotation, Time.frameCount);
                }

                Assert.That(WouldReset(), Is.False);
                controller.SetPose(controller.Pose, controller.FieldOfView + 2f);
                Call(preview, "CaptureCamera", manager.Session.Tick);
                Assert.That(WouldReset(), Is.True, "A FOV-only battle cut must invalidate history.");
                preview.View.Render(800, 600);
                Call(preview, "CaptureCamera", manager.Session.Tick);
                Assert.That(WouldReset(), Is.False, "The same shot must keep accumulating history.");
#if PAL3
                // The second Chong Lou phase replaces the arena without requiring a cut.
                var phaseScene = manager.Session.GetType().GetField("_activeEncounterScene", Members);
                var animations = (BattleAnimationCatalog)Field(manager, "_animations");
                var previousScene = phaseScene.GetValue(manager.Session);
                try
                {
                    phaseScene.SetValue(manager.Session, "z39");
                    preview.ApplyBattle(manager.Session, animations);
                    Assert.That(WouldReset(), Is.True, "Changing the arena must discard the previous image.");
                    preview.View.Render(800, 600);
                    preview.ApplyBattle(manager.Session, animations);
                    Assert.That(WouldReset(), Is.False);
                }
                finally
                {
                    phaseScene.SetValue(manager.Session, previousScene);
                    preview.ApplyBattle(manager.Session, animations);
                }
#endif

                foreach (var method in UpscalingPolicy.Methods)
                {
                    if (!string.IsNullOrEmpty(rendering.Upscaling.UnavailableReason(method)))
                        continue;
                    settings.Upscaling = method;
                    yield return null;
                    Assert.That(rendering.Upscaling.EffectiveMethod, Is.EqualTo(method));
                    // Let the overlay apply the effective method in LateUpdate.
                    yield return null;
                    Assert.That(display.isActiveAndEnabled, Is.True);
                    Assert.That(display.cullingMask, Is.Zero);
                    Assert.That(display.allowHDR, Is.False);
                    Assert.That(display.allowMSAA, Is.False);
                    Assert.That(display.TryGetComponent<UniversalAdditionalCameraData>(out _), Is.False);
                    var expected = rendering.Upscaling.IsTemporal
                        ? DepthTextureMode.Depth | DepthTextureMode.MotionVectors
                        : DepthTextureMode.None;
                    Assert.That(display.depthTextureMode, Is.EqualTo(expected), method.ToString());
                    if (rendering.Upscaling.IsTemporal)
                        CheckBattleVolumeIsolation(preview, camera);
                    UnityEngine.Rendering.IUpscalerContext normalContext = null;
                    foreach (var (enabled, suspended) in new[] { (false, false), (true, false), (true, true) })
                    {
                        preview.Trail.Enabled = enabled;
                        preview.Trail.Suspended = suspended;
                        bool trail = enabled && !suspended;
                        Call(overlay, "SyncMotionVectors");
                        Assert.That(display.depthTextureMode, Is.EqualTo(trail ? DepthTextureMode.None : expected), method.ToString());
                        Vector2Int input = default;
                        bool post = false;
                        void ObserveFrame(UnityEngine.Camera source, int width, int height, int outputWidth, int outputHeight, bool processing)
                        {
                            if (source != camera)
                                return;
                            input = new Vector2Int(width, height);
                            post = processing;
                        }
                        Rendering.UpscalingMetricsFeature.FrameObserved += ObserveFrame;
                        RenderTexture output;
                        try
                        {
                            output = preview.View.Render(800, 600);
                        }
                        finally
                        {
                            Rendering.UpscalingMetricsFeature.FrameObserved -= ObserveFrame;
                        }
                        var target = (RenderTexture)Field(preview.View, "_target");
                        Assert.That(new Vector2Int(output.width, output.height), Is.EqualTo(new Vector2Int(800, 600)));
                        Assert.That(target.antiAliasing, Is.EqualTo(1));
                        Assert.That(camera.cameraType, Is.EqualTo(CameraType.Game));
                        if (trail)
                        {
                            Assert.That(input, Is.EqualTo(new Vector2Int(256, 192)), method.ToString());
                            Assert.That(post, Is.False);
                            Assert.That(Field(rendering.Upscaling, "_reportedContext"), Is.Null);
                            continue;
                        }
                        var current = (UnityEngine.Rendering.IUpscalerContext)Field(rendering.Upscaling, "_reportedContext");
                        if (suspended && normalContext != null)
                            Assert.That(current, Is.SameAs(normalContext), method.ToString());
                        normalContext = current;
                        Assert.That(camera.GetUniversalAdditionalCameraData().renderPostProcessing,
                            Is.EqualTo(UpscalingPolicy.RequiresPostProcessing(rendering.Upscaling.EffectiveMethod)));
                        Assert.That(camera.GetUniversalAdditionalCameraData().antialiasing,
                            Is.EqualTo(rendering.Upscaling.IsTemporal ? AntialiasingMode.TemporalAntiAliasing : AntialiasingMode.None));
                        Assert.That(rendering.Upscaling.Status(), Does.Contain("→"));
                        Debug.Log($"[UpscalingQA] Battle {method} trail={trail}: {rendering.Upscaling.Status()}");
                    }
                }
                Assert.That(errors, Is.Empty);
            }
            finally
            {
                Application.logMessageReceived -= Observe;
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                states.TryGoToState(GameState.Gameplay);
                settings.Upscaling = previousMethod;
                settings.UpscalingQuality = previousQuality;
                settings.AntiAliasing = previousSamples;
                settings.IsTurnBasedCombatEnabled = previousBattles;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UpscalingPresetTransitionsUseActualCameraSizesAndPreserveFallbackChoice()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var upscaling = Get<RenderingSettingsManager>().Upscaling;
            var camera = UnityEngine.Camera.main;
            var previousTarget = camera.targetTexture;
            var previousMethod = settings.Upscaling;
            var previousQuality = settings.UpscalingQuality;
            float previousScale = settings.ResolutionScale;
            var target = new RenderTexture(1280, 720, 24);
            try
            {
                camera.targetTexture = target;
                foreach (var method in UpscalingPolicy.Methods)
                {
                    if (method == UpscalingMethod.Native ||
                        !string.IsNullOrEmpty(upscaling.UnavailableReason(method)))
                        continue;
                    settings.Upscaling = method;
                    settings.ResolutionScale = .5f;
                    foreach (var quality in new[] { UpscalingQuality.Quality, UpscalingQuality.Balanced,
                        UpscalingQuality.Performance, UpscalingQuality.Custom, UpscalingQuality.Performance })
                    {
                        settings.UpscalingQuality = quality;
                        yield return null;
                        yield return null;
                        Assert.That(upscaling.EffectiveMethod, Is.EqualTo(method));
                        var asset = UniversalRenderPipeline.asset;
                        var options = asset.upscalerOptions.Find(o => o != null && o.upscalerId == UpscalingPolicy.Id(method));
                        bool nativePreset = UpscalingPolicy.HasNativePresets(method) && quality != UpscalingQuality.Custom;
                        if (options != null)
                            Assert.That(options.resolutionMode == UnityEngine.Rendering.UpscalerResolutionMode.QualityMode, Is.EqualTo(nativePreset));
                        if (method == UpscalingMethod.FSR2)
                        {
                            Assert.That(options, Is.Not.Null);
                            Assert.That(options.enableReactiveMaskPass, Is.True);
                            Assert.That(asset.supportsCameraOpaqueTexture, Is.True);
                        }
                        if (method is UpscalingMethod.DLSS or UpscalingMethod.FSR4 or UpscalingMethod.FSR1 or UpscalingMethod.Basic)
                            Assert.That(asset.supportsCameraOpaqueTexture, Is.False);
                        int width = (int)Field(upscaling, "_inputWidth");
                        int height = (int)Field(upscaling, "_inputHeight");
                        float scale = UpscalingPolicy.Scale(method, quality, .5f);
                        Debug.Log($"[PresetQA] {method} {quality} {upscaling.Status()} opaque={asset.supportsCameraOpaqueTexture}");
                        // SDK presets can differ from the generic ratio, e.g. DLSS Balanced
                        // uses 58% on RTX 4090, while FSR Balanced uses 1/1.7.
                        if (nativePreset)
                        {
                            Assert.That(options, Is.Not.Null);
                            var registration = UnityEngine.Rendering.UpscalerRegistry.s_RegisteredUpscalers[UpscalingPolicy.Id(method)];
                            var backend = (UnityEngine.Rendering.IUpscaler)System.Activator.CreateInstance(registration.UpscalerType);
                            var info = backend.GetResolutionInfo(new Vector2Int(1280, 720), options);
                            Assert.That(info.constraint, Is.EqualTo(UnityEngine.Rendering.UpscalerResolutionConstraint.Fixed));
                            Assert.That(new Vector2Int(width, height), Is.EqualTo(info.qualityModeResolution));
                            Assert.That(width / 1280f, Is.EqualTo(scale).Within(.02f), method + " " + quality);
                        }
                        else
                        {
                            Assert.That(width, Is.EqualTo(1280 * scale).Within(2), method + " " + quality);
                            Assert.That(height, Is.EqualTo(720 * scale).Within(2), method + " " + quality);
                        }
                    }
                }

                if (string.IsNullOrEmpty(upscaling.UnavailableReason(UpscalingMethod.MetalFXSpatial)))
                {
                    settings.Upscaling = UpscalingMethod.MetalFXSpatial;
                    settings.UpscalingQuality = UpscalingQuality.Custom;
                    foreach (float scale in new[] { .95f, .96f, 1f, .95f })
                    {
                        settings.ResolutionScale = scale;
                        yield return null;
                        yield return null;
                        bool native = scale > .95f;
                        Assert.That(upscaling.Status(), Does.Contain(native ? "无需空间放大" : "MetalFX"));
                        Assert.That(camera.GetUniversalAdditionalCameraData().renderPostProcessing, Is.EqualTo(!native));
                    }
                }

                // A stale capability probe can outlive the pipeline's registration.
                if (!UnityEngine.Rendering.UpscalerRegistry.s_RegisteredUpscalers.ContainsKey(UpscalingPolicy.Id(UpscalingMethod.DLSS)))
                {
                    var available = (System.Collections.Generic.List<UpscalingMethod>)Field(upscaling, "_available");
                    available.Add(UpscalingMethod.DLSS);
                    settings.Upscaling = UpscalingMethod.DLSS;
                    yield return null;
                    yield return null;
                    Assert.That(upscaling.EffectiveMethod, Is.EqualTo(UpscalingMethod.Basic));
                    Assert.That(settings.Upscaling, Is.EqualTo(UpscalingMethod.DLSS));
                    Assert.That(available.Contains(UpscalingMethod.DLSS), Is.False);
                    Assert.That(upscaling.UnavailableReason(UpscalingMethod.DLSS), Is.Not.Empty);
                    Assert.That(upscaling.Status(), Does.Contain("已回退"));
                }
            }
            finally
            {
                camera.targetTexture = previousTarget;
                UnityEngine.Object.Destroy(target);
                settings.Upscaling = previousMethod;
                settings.UpscalingQuality = previousQuality;
                settings.ResolutionScale = previousScale;
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UpscalingRuntimeTransitionsPreserveAntialiasingAndReportRenderedSize()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var rendering = Get<RenderingSettingsManager>();
            var previousMethod = settings.Upscaling;
            var previousQuality = settings.UpscalingQuality;
            float previousScale = settings.ResolutionScale;
            int previousSamples = settings.AntiAliasing;
            var captureSize = new Vector2Int(1280, 720);
            var restoreSize = SetRenderSize(captureSize);
            var errors = new System.Collections.Generic.List<string>();
            void Record(string message, string stack, LogType type)
            {
                if (type == LogType.Exception || type == LogType.Error &&
                    (message.Contains("Shader") || message.Contains("MetalFX") || message.Contains("RenderGraph") || message.Contains("Upscal")))
                    errors.Add(message + "\n" + stack);
            }
            Application.logMessageReceived += Record;
            var camera = UnityEngine.Camera.main;
            var previousTarget = camera.targetTexture;
            RenderTexture target = null;
            try
            {
                yield return WaitForRenderSize(captureSize);
                settings.UpscalingQuality = UpscalingQuality.Custom;
                settings.ResolutionScale = 2f / 3f;
                foreach (int samples in new[] { 4, 0, 2 })
                {
                    settings.AntiAliasing = samples;
                    target = new RenderTexture(1280, 720, 24) { antiAliasing = 1 };
                    target.Create();
                    camera.targetTexture = target;
                    Color32[] nativePixels = null;
                    foreach (var method in UpscalingPolicy.Methods)
                    {
                        if (!string.IsNullOrEmpty(rendering.Upscaling.UnavailableReason(method)))
                            continue;
                        settings.Upscaling = method;
                        for (int frame = 0; frame < 4; frame++)
                        {
                            yield return null;
                            // Render normal frames with the production single-sample target;
                            // legacy saved MSAA values must never reactivate multisampling.
                            Color32[] pixels = ScreenEffectsPlayTests.Read(target, "Upscaling-render-" + method + "-MSAA" + samples);
                            if (method == UpscalingMethod.Native)
                                nativePixels = pixels;
                            else if (frame == 3)
                            {
                                int lit = 0;
                                int missing = 0;
                                int magenta = 0;
                                for (int i = 0; i < pixels.Length; i++)
                                {
                                    if (nativePixels[i].r + nativePixels[i].g + nativePixels[i].b <= 60)
                                        continue;
                                    lit++;
                                    if (pixels[i].r > 240 && pixels[i].b > 240 && pixels[i].g < 20)
                                        magenta++;
                                    if (pixels[i].r + pixels[i].g + pixels[i].b < 8)
                                        missing++;
                                }
                                Debug.Log($"[UpscalingQA] {method}: missing={missing}/{lit}, magenta={magenta}, post={camera.GetUniversalAdditionalCameraData().renderPostProcessing}");
                                Assert.That(camera.allowMSAA, Is.False);
                                Assert.That(lit, Is.GreaterThan(10000), "The reference must contain a visible scene.");
                                Assert.That((float)magenta / lit, Is.LessThan(.01f), method + ": scene must not contain invalid magenta tiles.");
                                Assert.That((float)missing / lit, Is.LessThan(.1f), method + ": scene must not be replaced by black tiles.");
                            }
                        }
                        Assert.That(rendering.Upscaling.EffectiveMethod, Is.EqualTo(method));
                        Assert.That(UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.msaaSampleCount, Is.EqualTo(1));
                        Assert.That(settings.AntiAliasing, Is.EqualTo(samples), "Temporal rendering must not overwrite the spatial preference.");
                        Assert.That(UnityEngine.Rendering.Universal.UniversalRenderPipeline.asset.renderScale,
                            Is.EqualTo(method == UpscalingMethod.Native ? 1f : 2f / 3f).Within(.001f));
                        Assert.That(rendering.Upscaling.Status(), Does.Contain("→"), method.ToString());
                        Debug.Log("[UpscalingQA] " + method + ": " + rendering.Upscaling.Status());
                        var menu = Get<MainMenu>();
                        menu.ShowMenu();
                        Call(menu, "OpenSettings", UI.Options.SettingsTab.Display, 0);
                        yield return CaptureSettingsNativeFrame(new Vector2Int(1280, 720), "Upscaling-" + method);
                        menu.HideMenu();
                    }
                    camera.targetTexture = previousTarget;
                    UnityEngine.Object.Destroy(target);
                    target = null;
                }
                Assert.That(errors, Is.Empty);
            }
            finally
            {
                camera.targetTexture = previousTarget;
                UnityEngine.Object.Destroy(target);
                Application.logMessageReceived -= Record;
                settings.Upscaling = previousMethod;
                settings.UpscalingQuality = previousQuality;
                settings.ResolutionScale = previousScale;
                settings.AntiAliasing = previousSamples;
                settings.SaveSettings();
                Get<MainMenu>().HideMenu();
                restoreSize();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SkippingBattlesPreservesForcedDefeatOnlyForTheMarkedEncounter()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var coordinator = Get<BattleCoordinator>();
            var progress = Get<BattleManager>().Progress;
            bool enabled = settings.IsTurnBasedCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = false;
                var fight = new CombatEnterBossFightCommand(1, 0, 0, 0, 0, 0);
                coordinator.Execute(new CombatSetUnbeatableCommand());
                coordinator.Execute(fight);
                Assert.That(coordinator.HasActiveBattle, Is.False);
                Assert.That(progress.ScriptReportsSuccess, Is.False);
                // PAL3 M10/1005 combines 131 and 83 before starting the fight with Luo Rulie.
                coordinator.Execute(new CombatSetNoGameOverWhenLoseCommand());
                coordinator.Execute(new CombatSetUnbeatableCommand());
                coordinator.Execute(new CombatEnterBossFightCommand(0, 0, 0, 0, 0, 726));
                Assert.That(progress.ScriptReportsSuccess, Is.False);
                coordinator.Execute(new CombatSetNoGameOverWhenLoseCommand());
                coordinator.Execute(fight);
                Assert.That(progress.ScriptReportsSuccess, Is.True);
            }
            finally
            {
                settings.IsTurnBasedCombatEnabled = enabled;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DepthOfFieldFollowsTheCastWithoutMovingTheScriptedCameraPivot()
        {
            yield return BootAndEnter();
            var manager = Get<global::Pal3.Game.Camera.CameraManager>();
            var camera = UnityEngine.Camera.main;
            var entity = Get<Scene.SceneManager>().GetCurrentScene().GetActorGameEntity(0);
            var player = entity.Transform;
            var pose = entity.GetComponent<ActorActionController>();
            var states = Get<GameStateManager>();
            var previous = player.Position;
            float nearClip = camera.nearClipPlane;
            states.TryGoToState(GameState.Cutscene);
            try
            {
                // PAL3 M10/1004 frames the party at about 30 units, with the orbit pivot at 69.2.
                manager.Execute(new CameraFollowPlayerCommand(0));
                manager.Execute(new CameraSetTransformCommand(-3.3f, -19.12f, 1384f, -653.81f, 453.25f, -223.2f));
                Vector3 pivot = camera.transform.position + camera.transform.forward * 69.2f;
                float FocusDepth() => camera.WorldToViewportPoint(manager.GetDepthOfFieldFocus().Value).z;

                void Place(float x, float depth)
                {
                    player.Position += camera.ViewportToWorldPoint(new Vector3(x, .55f, depth)) - pose.GetRendererBounds().center;
                }

                Place(.52f, 29.28f);
                Assert.That(FocusDepth(), Is.EqualTo(29.28f).Within(.01f));
                Place(.95f, 30f);
                Assert.That(FocusDepth(), Is.EqualTo(30f).Within(.01f), "an edge subject must stay in focus");
                Place(1.1f, 30f);
                Assert.That(Vector3.Distance(manager.GetDepthOfFieldFocus().Value, pivot), Is.LessThan(.01f));
                Place(.5f, -10f);
                Assert.That(FocusDepth(), Is.EqualTo(69.2f).Within(.01f));
                // In a downward shot the head can cross behind the lens while
                // the body is in front of the near plane but below the image.
                camera.nearClipPlane = .05f;
                player.Position += camera.ViewportToWorldPoint(new Vector3(.5f, -60f, .1f)) - pose.GetRendererBounds().center;
                Bounds cropped = pose.GetRendererBounds();
                Assert.That(camera.WorldToViewportPoint(cropped.center + Vector3.up * cropped.extents.y).z, Is.Negative);
                Assert.That(FocusDepth(), Is.EqualTo(69.2f).Within(.01f));

                camera.nearClipPlane = 2f;
                player.Position += camera.ViewportToWorldPoint(new Vector3(.5f, -.15f, 2.2f)) - pose.GetRendererBounds().center;
                Assert.That(FocusDepth(), Is.EqualTo(2.2f).Within(.01f), "upper body intersects the visible frustum");
                player.Position += camera.ViewportToWorldPoint(new Vector3(.99f, -.5f, 2.2f)) - pose.GetRendererBounds().center;
                Assert.That(FocusDepth(), Is.EqualTo(69.2f).Within(.01f), "upper-body center line misses the lower right corner");
                camera.nearClipPlane = nearClip;
                Place(.5f, 18f);
                Assert.That(FocusDepth(), Is.EqualTo(18f).Within(.01f));
                manager.Execute(new CameraFollowPlayerCommand(1));
                Vector3 start = camera.transform.position;
#if PAL3
                manager.Execute(new CameraPushCommand(1284f, 1f, 0));
#elif PAL3A
                manager.Execute(new CameraPushCommand(1284f, 1f, 0, 0));
#endif
                yield return Wait(() => Vector3.Distance(start, camera.transform.position) > 1f, "scripted push advances");
                Assert.That(FocusDepth(), Is.EqualTo(camera.WorldToViewportPoint(pose.GetRendererBounds().center).z).Within(.01f));
                Assert.That(Vector3.Distance((Vector3)Field(manager, "_lastLookAtPoint"), pivot), Is.LessThan(.01f));
                manager.Execute(new CameraFocusOnPositionCommand(0, 0, 0));
                Assert.That(manager.GetDepthOfFieldFocus(), Is.EqualTo(Vector3.zero));
            }
            finally
            {
                camera.nearClipPlane = nearClip;
                player.Position = previous;
                manager.Execute(new CameraSetDefaultTransformCommand(0));
                states.TryGoToState(GameState.Gameplay);
            }
        }

        private sealed class DialogueFocusProbe : MonoBehaviour
        {
            [NonSerialized]
            public DialogueManager Dialogue;
            public int Frames;
            public int MissingSpeakerFrames;

            private void LateUpdate()
            {
                Frames++;
                if (Dialogue.FocusSpeakerId != 0)
                    MissingSpeakerFrames++;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DepthOfFieldPrefersTheSpeakingActorOverACloserSilentNpc()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = LoadMazeWithoutCombatNpcs("m10", "5");
            const int npc = 13;
#elif PAL3A
            var scene = LoadMazeWithoutCombatNpcs("m04", "1");
            const int npc = 46;
#endif
            var manager = Get<global::Pal3.Game.Camera.CameraManager>();
            var camera = UnityEngine.Camera.main;
            var dialogue = Get<DialogueManager>();
            try
            {
                Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                manager.Execute(new CameraFollowPlayerCommand(0));
                Pal3.Instance.Execute(new ActorActivateCommand(npc, 1));
                var actor = scene.GetActorGameEntity(npc);
                var player = scene.GetActorGameEntity(0);
                var near = actor.GetComponent<ActorActionController>();
                var far = player.GetComponent<ActorActionController>();
                actor.Transform.Position += camera.ViewportToWorldPoint(new Vector3(.45f, .55f, 15f)) - near.GetRendererBounds().center;
                player.Transform.Position += camera.ViewportToWorldPoint(new Vector3(.78f, .55f, 34f)) - far.GetRendererBounds().center;

                Vector3 Focus() => manager.GetDepthOfFieldFocus(dialogue.FocusSpeakerId).Value;

                Assert.That(Focus(), Is.EqualTo(near.GetRendererBounds().center));
                Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(0, "101A", 1));
                Pal3.Instance.Execute(new DialogueRenderTextCommand("远景对白"));
                yield return Wait(() => NpcPointerDialogueVisible("远景"), "speaker enters dialogue");
                Assert.That(dialogue.FocusSpeakerId, Is.EqualTo(0));
                Assert.That(Focus(), Is.EqualTo(far.GetRendererBounds().center));

                // Batch mode has no Game view. Observe after the dialogue coroutines
                // and before the next script update can start another line.
                var probe = camera.gameObject.AddComponent<DialogueFocusProbe>();
                probe.Dialogue = dialogue;
                Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(0, "101A", 1));
                Pal3.Instance.Execute(new DialogueRenderTextCommand("接着说"));
                try
                {
                    yield return NaturalOpeningKey(UnityEngine.InputSystem.Key.Space);
                    yield return NaturalOpeningKey(UnityEngine.InputSystem.Key.Space);
                    yield return Wait(() => NpcPointerDialogueVisible("接着说"), "same speaker continues");
                    Assert.That(probe.Frames, Is.Positive);
                    Assert.That(probe.MissingSpeakerFrames, Is.Zero, "focus dropped between two lines from the same speaker");
                }
                finally
                {
                    UnityEngine.Object.Destroy(probe);
                }

                player.Transform.Position += camera.ViewportToWorldPoint(new Vector3(.925f, .55f, 34f)) - far.GetRendererBounds().center;
                Assert.That(Focus(), Is.EqualTo(far.GetRendererBounds().center), "edge speaker stays sharp beside a nearer NPC");
                Pal3.Instance.Execute(new DialogueRenderActorAvatarCommand(npc, "217C", 0));
                Assert.That(Focus(), Is.EqualTo(far.GetRendererBounds().center), "pending portrait cannot take focus");
                Pal3.Instance.Execute(new ActorActivateCommand(0, 0));
                Assert.That(Focus(), Is.EqualTo(near.GetRendererBounds().center), "hidden speaker leaves the NPC in focus");
                Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                manager.Execute(new CameraFollowPlayerCommand(1));
                manager.Execute(new CameraFocusOnActorCommand(npc));
                Assert.That(Focus(), Is.EqualTo(near.GetRendererBounds().center), "explicit actor lock takes precedence");
                manager.Execute(new CameraFollowPlayerCommand(0));
                Assert.That(Focus(), Is.EqualTo(far.GetRendererBounds().center), "detached camera can follow the speaker again");
                manager.Execute(new CameraFocusOnPositionCommand(0, 0, 0));
                Assert.That(Focus(), Is.EqualTo(Vector3.zero));
                yield return NaturalOpeningKey(UnityEngine.InputSystem.Key.Space);
                yield return NaturalOpeningKey(UnityEngine.InputSystem.Key.Space);
                yield return Wait(() => dialogue.FocusSpeakerId == null, "completed dialogue releases speaker focus");

                manager.Execute(new CameraSetDefaultTransformCommand(0));
                manager.LateUpdate(1f / 60f);
                actor.Transform.Position += camera.ViewportToWorldPoint(new Vector3(.5f, .5f, 10f)) - near.GetRendererBounds().center;
                Assert.That(Focus(), Is.EqualTo(player.Transform.Position + Vector3.up * .9f), "a passerby cannot steal follow");
                Assert.That(manager.GetDepthOfFieldFocus(npc), Is.EqualTo(near.GetRendererBounds().center));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                manager.ReturnToPlayer();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DepthOfFieldTracksTheMovingBoatCenterUntilTheScriptChangesTarget()
        {
            yield return BootAndEnter();
#if PAL3
            // Tang Fortress departure and Zhenjiang arrival.
            CheckBoatFocus("q05", "q05", new SceneMoveObjectCommand(60, -2000, 0, 0, 20f));
            CheckBoatFocus("q03", "q03", new SceneMoveObjectCommand(59, 500, 0, -500, 8f));
#elif PAL3A
            // Both directions of the Yuzhou ferry.
            CheckBoatFocus("q09", "b", new SceneMoveObjectCommand(37, -520, 0, -257, 5f));
            CheckBoatFocus("q09", "x", new SceneMoveObjectCommand(13, 680, 0, -7, 5f));
#endif
        }

        private static void CheckBoatFocus(string city, string room, SceneMoveObjectCommand movement)
        {
            var scene = SceneStorageLoad(city, room);
            int id = movement.ObjectId;
            var manager = Get<global::Pal3.Game.Camera.CameraManager>();
            try
            {
                Get<GameStateManager>().TryGoToState(GameState.Cutscene);
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
                var boat = scene.GetSceneObject(id);
                manager.Execute(new CameraFollowPlayerCommand(1));
                manager.Execute(new CameraFocusOnSceneObjectCommand(id));

                Vector3 CheckCenter()
                {
                    manager.LateUpdate(1f / 60f);
                    Vector3 center = boat.GetRendererBounds().center;
                    Assert.That(Vector3.Distance(center, boat.GetGameEntity().Transform.Position), Is.GreaterThan(.01f));
                    Assert.That(manager.GetDepthOfFieldFocus(0), Is.EqualTo(center));
                    return center;
                }

                Vector3 start = CheckCenter();
                Pal3.Instance.Execute(movement);
                scene.TickScriptObjectMovements(movement.Duration * .5f);
                Vector3 middle = CheckCenter();
                Assert.That(Vector3.Distance(start, middle), Is.GreaterThan(1f));
                scene.TickScriptObjectMovements(movement.Duration * .5f);
                Assert.That(Vector3.Distance(middle, CheckCenter()), Is.GreaterThan(1f));
                manager.Execute(new CameraFocusOnPositionCommand(0, 0, 0));
                Assert.That(manager.GetDepthOfFieldFocus(0), Is.EqualTo(Vector3.zero));
            }
            finally
            {
                manager.ReturnToPlayer();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator DepthOfFieldKeepsTheDisplayedPanPointDuringShake()
        {
            yield return BootAndEnter();
            var manager = Get<global::Pal3.Game.Camera.CameraManager>();
            try
            {
                Vector3 destination = manager.GetDepthOfFieldFocus().Value + UnityEngine.Camera.main.transform.forward * 20f;
                manager.BindNativeThreePhasePoint(destination);
                manager.LateUpdate(1f / 60f);
                Vector3 displayed = manager.GetDepthOfFieldFocus().Value;
                Assert.That(Vector3.Distance(displayed, destination), Is.GreaterThan(1f));
                manager.Execute(new CameraShakeEffectCommand(.5f, 1f));
                Assert.That(manager.GetDepthOfFieldFocus(), Is.EqualTo(displayed));
            }
            finally
            {
                manager.ReturnToPlayer();
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator DepthOfFieldTracksTheWorldCameraAndSkipsMenus()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var camera = UnityEngine.Camera.main;
            var effects = camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>();
            var previous = settings.DepthOfField;
            bool toon = settings.ToonRendering;
            var menu = Get<MainMenu>();
            try
            {
                settings.ToonRendering = true;
                settings.DepthOfField = DepthOfFieldQuality.Off;
                Assert.That(effects.DepthOfField().Mode, Is.EqualTo(DepthOfFieldQuality.Off));
                var original = ScreenEffectsPlayTests.CaptureCamera(camera, "game-off");
                foreach (var mode in new[] { DepthOfFieldQuality.Light, DepthOfFieldQuality.Enhanced })
                {
                    settings.DepthOfField = mode;
                    var field = effects.DepthOfField();
                    if (!settings.EnhancedGraphicsActive)
                    {
                        Assert.That(field.Mode, Is.EqualTo(DepthOfFieldQuality.Off));
                        Assert.That(settings.DepthOfField, Is.EqualTo(mode));
                        continue;
                    }
                    Assert.That(field.Mode, Is.EqualTo(mode));
                    Vector3 player = Get<Scene.SceneManager>().GetCurrentScene().GetActorGameEntity(0).Transform.Position;
                    Assert.That(Vector3.Distance(field.Focus, player + Vector3.up * .9f), Is.LessThan(.01f));
                    var pixels = ScreenEffectsPlayTests.CaptureCamera(camera, "game-" + mode);
                    Assert.That(pixels.Where((p, i) => Math.Abs(p.r - original[i].r) > 5).Count(), Is.GreaterThan(100));
                }
                if (settings.EnhancedGraphicsActive)
                {
                    var manager = Get<global::Pal3.Game.Camera.CameraManager>();
                    Vector3 destination = effects.DepthOfField().Focus + camera.transform.forward * 20f;
                    using var pan = manager.BeginMechanismFocus(destination);
                    Assert.That(pan, Is.Not.Null);
                    manager.LateUpdate(1f / 60f);
                    Vector3 current = effects.DepthOfField().Focus;
                    Assert.That(Vector3.Distance(current, destination), Is.GreaterThan(1f));
                    Assert.That(current, Is.EqualTo((Vector3)Field(manager, "_actualLookAtPoint")));
                }
                settings.ToonRendering = false;
                Assert.That(effects.DepthOfField().Mode, Is.EqualTo(DepthOfFieldQuality.Off));
                Assert.That(settings.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Enhanced));
                settings.ToonRendering = true;
                Assert.That(effects.DepthOfField().Mode, Is.EqualTo(settings.EnhancedGraphicsActive
                    ? DepthOfFieldQuality.Enhanced : DepthOfFieldQuality.Off));
                menu.ShowMenu();
                Assert.That(effects.DepthOfField().Mode, Is.EqualTo(DepthOfFieldQuality.Off));
                Assert.That(settings.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Enhanced));
            }
            finally
            {
                settings.DepthOfField = previous;
                settings.ToonRendering = toon;
                menu.HideMenu();
            }
        }
    }
}
