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
    using Dev;
    using Engine.Display;
    using Engine.Services;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Settings;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using UnityEngine.Rendering.Universal;

    public sealed partial class NativeMenuPlayTests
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator IosUpscalingMenuExcludesBothMetalFXMethods()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            var live = Get<RenderingSettingsManager>().Upscaling;
            var previousMethod = settings.Upscaling;
            try
            {
                // Both controllers share the current URP pipeline. Keep its active method and scale in sync.
                settings.Upscaling = UpscalingMethod.Basic;
                live.Update();
                using var ios = new GameSettings(new Core.Utilities.InMemoryKeyValueStore(), "", "", RuntimePlatform.IPhonePlayer);
                ios.InitOrLoadSettings();
                ios.UpscalingQuality = settings.UpscalingQuality;
                ios.ResolutionScale = settings.ResolutionScale;
                using var upscaling = new UpscalingController(ios, UniversalRenderPipeline.asset);
                upscaling.Update();
                Assert.That(upscaling.IsReady, Is.True);
                Assert.That(upscaling.EffectiveMethod, Is.EqualTo(UpscalingMethod.Basic));

                menu.ShowMenu();
                Call(menu, "ShowSettingsUpscalers", upscaling);
                var labels = View().Content.GetComponentsInChildren<Button>().Select(button => button.name).ToArray();
                CollectionAssert.Contains(labels, UpscalingPolicy.Label(UpscalingMethod.Native));
                CollectionAssert.Contains(labels, UpscalingPolicy.Label(UpscalingMethod.Basic));
                foreach (var method in new[] { UpscalingMethod.MetalFXTemporal, UpscalingMethod.MetalFXSpatial })
                {
                    Assert.That(upscaling.UnavailableReason(method), Is.EqualTo("当前平台暂不提供此方案"), method.ToString());
                    CollectionAssert.DoesNotContain(labels, UpscalingPolicy.Label(method));
                }
            }
            finally
            {
                settings.Upscaling = previousMethod;
                live.Update();
                menu.HideMenu();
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
        public IEnumerator StaticMenuModelsAndSharedIconsRecoverAfterTargetLoss()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            try
            {
                var view = View();
                var resources = Get<Data.GameResourceProvider>();
                var item = resources.GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                var host = view.Rect("Frozen preview", new Rect(0, 0, 144, 144), view.Content);
                Assert.That(NativeMenuModelPreview.TryCreate(resources, view.Art, model, host, rotationSpeed: 0,
                    freezeAtEnd: true, textureOverride: skin), Is.True);
                var image = host.GetComponent<RawImage>();
                view.ItemThumbnail(6201, new Rect(0, 0, 42, 42), host, model, skin, defer: false);
                view.ItemThumbnail(6201, new Rect(42, 0, 42, 42), host, model, skin, defer: true);
                var icons = host.GetComponentsInChildren<RawImage>().Where(raw => raw != image).ToArray();
                Assert.That(icons.Length, Is.EqualTo(2));
                yield return Wait(() => icons.All(raw => raw.texture != null), "shared item thumbnails");

                // Allow the initial viewport fit and its LateUpdate redraw to finish.
                yield return null;
                yield return null;
                var frozen = (RenderTexture)image.texture;
                var shared = (RenderTexture)icons[0].texture;
                Assert.That(icons[1].texture, Is.SameAs(shared));
                static int Visible(RenderTexture target) => ScreenEffectsPlayTests.Read(target).Count(pixel => pixel.a > 16);
                int modelPixels = Visible(frozen);
                int iconPixels = Visible(shared);
                Assert.That(modelPixels, Is.GreaterThan(0));
                Assert.That(iconPixels, Is.GreaterThan(0));
                var size = new Vector2Int(frozen.width, frozen.height);
                var preview = (global::Pal3.ResourceBrowser.ResourceModelPreview)Field(host.GetComponent<NativeMenuModelPreview>(), "_preview");
                var create = preview.CreateTarget;
                LogAssert.Expect(LogType.Warning, $"Cannot allocate preview texture {size.x}x{size.y}: target unavailable");
                preview.CreateTarget = _ => throw new UnityException("target unavailable");
                frozen.Release();
                yield return null;
                Assert.That(image.enabled, Is.False, "An empty RawImage would paint a white rectangle.");
                // RawImage may retain the managed wrapper of a destroyed Unity texture.
                Assert.That(image.texture == null, Is.True);
                preview.CreateTarget = create;
                shared.Release();
                yield return null;
                yield return null;
                Assert.That(image.enabled, Is.True);
                var restored = (RenderTexture)image.texture;
                Assert.That(new Vector2Int(restored.width, restored.height), Is.EqualTo(size));
                Assert.That(restored.IsCreated(), Is.True, "Static preview lost its render texture.");
                Assert.That(Visible(restored), Is.EqualTo(modelPixels));
                Assert.That(shared.IsCreated(), Is.True, "An already displayed icon must recover without changing pages.");
                yield return Wait(() => icons.All(raw => raw.enabled), "rebuilt item thumbnails");
                Assert.That(icons.All(raw => raw.texture == shared), Is.True);
                Assert.That(Visible(shared), Is.EqualTo(iconPixels));

                shared.Release();
                Assert.That(view.Art.GetItemThumbnail(model, skin), Is.SameAs(shared));
                Assert.That(shared.IsCreated(), Is.True, "Cache hits must repair released icons before returning them.");
                Assert.That(Visible(shared), Is.EqualTo(iconPixels));

                shared.Release();
                view.CheckThumbnailTargets();
                Assert.That(icons.All(raw => !raw.enabled), Is.True);
                view.BeginOverlay("Result", null);
                yield return Wait(() => icons.All(raw => raw.enabled), "retained background icons under dialog");
                Assert.That(Visible(shared), Is.EqualTo(iconPixels));

                Call(Pal3.Instance, "OnLowMemory");
                yield return null;
                Assert.That(Visible(shared), Is.EqualTo(iconPixels), "The overlay still displays this page.");
                view.Begin("Next page", null);
                Call(Pal3.Instance, "OnLowMemory");
                yield return null;
                Assert.That(shared == null, Is.True, "Inactive thumbnails must be evicted under memory pressure.");
                var rebuilt = (RenderTexture)view.Art.GetItemThumbnail(model, skin);
                Assert.That(Visible(rebuilt), Is.EqualTo(iconPixels));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator ScrollingThumbnailsEvictOnlyUnboundTextures()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            try
            {
                view.Begin("Long thumbnail list", null);
                menu.ReleaseInactiveThumbnails();
                var item = Get<Data.GameResourceProvider>().GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                const int columns = 10, rows = 26, height = 48;
                var scroll = view.Scroll("Inventory", new Rect(0, 0, 520, height), rows * height);
                for (int i = 0; i < rows * columns; i++)
                {
                    // Distinct skin keys exercise the real cache using one known model.
                    var bounds = new Rect(i % columns * height, i / columns * height, 42, 42);
                    view.ItemThumbnail(6201, bounds, scroll.content, model, i == 0 ? skin : $"qa-skin-{i}.tga", defer: true);
                }
                var icons = scroll.content.GetComponentsInChildren<RawImage>();
                Assert.That(icons.Length, Is.EqualTo(rows * columns));
                var pinned = view.Rect("Persistent icon", new Rect(550, 0, 48, 48), view.Content);
                view.ItemThumbnail(6201, new Rect(0, 0, 42, 42), pinned, model.Replace('\\', '/'), skin.ToUpperInvariant(), defer: false);
                var shared = (RenderTexture)pinned.GetComponentInChildren<RawImage>().texture;
                var cache = (IDictionary)Field(view.Art.ItemThumbnails, "_entries");
                RenderTexture first = null;
                for (int row = 0; row < rows; row++)
                {
                    scroll.content.anchoredPosition = new Vector2(0, row * height);
                    yield return Wait(() => icons.Skip(row * columns).Take(columns).All(icon => icon.enabled && icon.texture != null),
                        "visible row " + row);
                    if (row == 0)
                    {
                        first = (RenderTexture)icons[1].texture;
                        Assert.That(icons[0].texture, Is.SameAs(shared));
                    }
                }
                Assert.That(cache.Count, Is.LessThanOrEqualTo(256));
                Assert.That(first == null || !first.IsCreated(), Is.True);
                Assert.That(shared.IsCreated(), Is.True);
                var last = (RenderTexture)icons[^1].texture;
                view.BeginOverlay("Keep visible icons", null);
                menu.ReleaseInactiveThumbnails();
                Assert.That(cache.Count, Is.EqualTo(columns + 1));
                Assert.That(shared.IsCreated() && last.IsCreated(), Is.True);
                Assert.That(icons[1].enabled, Is.False);
                scroll.content.anchoredPosition = Vector2.zero;
                yield return Wait(() => icons.Take(columns).All(icon => icon.enabled && icon.texture != null), "reloaded first row");
                Assert.That(icons[0].texture, Is.SameAs(shared));
                Assert.That(((RenderTexture)icons[1].texture).IsCreated(), Is.True);

                UnityEngine.Object.Destroy(pinned.gameObject);
                UnityEngine.Object.Destroy(scroll.gameObject);
                yield return null;
                view.CheckThumbnailTargets();
                menu.ReleaseInactiveThumbnails();
                Assert.That(cache.Count, Is.Zero, "Destroyed rows cannot pin their last textures.");
            }
            finally
            {
                menu.HideMenu();
                menu.ReleaseInactiveThumbnails();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TransientItemThumbnailFailuresRecoverOnTheSamePage()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var thumbnails = view.Art.ItemThumbnails;
            var create = thumbnails.CreateTarget;
            try
            {
                var item = Get<Data.GameResourceProvider>().GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                var host = view.Rect("Retry icons", new Rect(0, 0, 144, 48), view.Content);
                view.ItemThumbnail(6201, new Rect(0, 0, 42, 42), host, model, skin, defer: false);
                view.ItemThumbnail(6201, new Rect(42, 0, 42, 42), host, model, skin, defer: true);
                var icons = host.GetComponentsInChildren<RawImage>();
                Assert.That(icons.Length, Is.EqualTo(2));
                yield return Wait(() => icons.All(raw => raw.enabled && raw.texture != null), "shared icons");
                var shared = (RenderTexture)icons[0].texture;
                Assert.That(icons[1].texture, Is.SameAs(shared));
                static int Visible(RenderTexture target) => ScreenEffectsPlayTests.Read(target).Count(pixel => pixel.a > 16);
                int pixels = Visible(shared);
                Assert.That(pixels, Is.GreaterThan(0));

                int attempts = 0;
                thumbnails.CreateTarget = target => ++attempts > 1 && create(target);
                shared.Release();
                view.CheckThumbnailTargets();
                Assert.That(icons.All(raw => !raw.enabled), Is.True);
                double deadline = Time.realtimeSinceStartupAsDouble + 5;
                while (icons.Any(raw => !raw.enabled) && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;

                Assert.That(attempts, Is.EqualTo(2));
                Assert.That(icons.Count(raw => raw.enabled && raw.texture != null), Is.EqualTo(2),
                    "Every instance must rebind after a transient failure, even when the cache recovered first.");
                var restored = (RenderTexture)icons[0].texture;
                Assert.That(icons[1].texture, Is.SameAs(restored));
                Assert.That(restored.IsCreated(), Is.True);
                Assert.That(Visible(restored), Is.EqualTo(pixels));

                // A destroyed Unity object compares equal to null but is not a missing model.
                UnityEngine.Object.Destroy(restored);
                yield return null;
                view.CheckThumbnailTargets();
                yield return Wait(() => icons.All(raw => raw.enabled && raw.texture != null), "destroyed thumbnail replacement");
                Assert.That(icons[0].texture, Is.SameAs(icons[1].texture));
                Assert.That(Visible((RenderTexture)icons[0].texture), Is.EqualTo(pixels));
                Assert.That(attempts, Is.EqualTo(3));
            }
            finally
            {
                thumbnails.CreateTarget = create;
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MalformedModelsDoNotBlockLaterThumbnails()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var lookup = (IDictionary)Field(view.Art.Models, "_lookup");
            string directory = PlayModeTestArtifacts.CreateTempDirectory("MalformedThumbnails");
            const string count = "qa-invalid-count.pol";
            const string color = "qa-invalid-color.pol";
            try
            {
                view.Begin("Invalid models", null);
                menu.ReleaseInactiveThumbnails();
                var host = view.Rect("Icons", new Rect(0, 0, 144, 48), view.Content);
                foreach (string path in new[] { count, color })
                {
                    string file = System.IO.Path.Combine(directory, path);
                    using (var writer = new System.IO.BinaryWriter(System.IO.File.Create(file)))
                    {
                        writer.Write("POLY".ToCharArray());
                        writer.Write(101);
                        writer.Write(path == count ? -1 : 0);
                        if (path == color)
                        {
                            writer.Write(1);
                            writer.Write(new byte[32 + 16 * sizeof(float)]); // Tag name and transform.
                            writer.Write(0);
                            writer.Write(5);
                            writer.Write("x 1 2".ToCharArray());
                        }
                    }
                    lookup.Add(path, new global::Pal3.ResourceBrowser.ResourceEntry(path, file));
                    LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex($"Unable to render item thumbnail '{path}'"));
                    view.ItemThumbnail(6201, new Rect(path == count ? 0 : 48, 0, 42, 42), host, path, null, defer: true);
                }
                var item = Get<Data.GameResourceProvider>().GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                view.ItemThumbnail(6201, new Rect(96, 0, 42, 42), host, model, null, defer: true);
                var icons = host.GetComponentsInChildren<RawImage>();
                Assert.That(icons.Length, Is.EqualTo(3));
                yield return Wait(() => icons[2].enabled && icons[2].texture != null, "valid icon after malformed models");
                Assert.That(icons[0].enabled || icons[1].enabled, Is.False);
                Assert.That(view.Art.ItemThumbnails.Get(count, null).RetryAt, Is.Zero);
                Assert.That(view.Art.ItemThumbnails.Get(color, null).RetryAt, Is.Zero);
            }
            finally
            {
                lookup.Remove(count);
                lookup.Remove(color);
                System.IO.Directory.Delete(directory, true);
                menu.HideMenu();
                menu.ReleaseInactiveThumbnails();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator InvalidItemTriangleDoesNotInterruptDetailCreation()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var lookup = (IDictionary)Field(view.Art.Models, "_lookup");
            string directory = PlayModeTestArtifacts.CreateTempDirectory("ItemTriangle");
            const string path = "qa-invalid-index.pol";
            try
            {
                view.Begin("Invalid item mesh", null);
                string file = System.IO.Path.Combine(directory, path);
                using (var writer = new System.IO.BinaryWriter(System.IO.File.Create(file)))
                {
                    writer.Write("POLY".ToCharArray());
                    writer.Write(100);
                    writer.Write(1);
                    writer.Write(new byte[52]); // One geometry node.
                    writer.Write(new byte[6 * sizeof(float)]); // Bounds.
                    writer.Write(0); // No optional vertex fields.
                    writer.Write(1); // One vertex.
                    writer.Write(1); // One surface.
                    writer.Write(new byte[sizeof(int) + 17 * sizeof(float)]); // Blend and material.
                    writer.Write(1);
                    writer.Write(new byte[64]); // White texture.
                    writer.Write(new byte[3 * sizeof(int)]); // Vertex range.
                    writer.Write(1); // Triangle references two nonexistent vertices.
                    writer.Write((ushort)0);
                    writer.Write((ushort)1);
                    writer.Write((ushort)2);
                }
                lookup.Add(path, new global::Pal3.ResourceBrowser.ResourceEntry(path, file));
                var host = view.Rect("Invalid detail", new Rect(0, 0, 128, 128), view.Content);
                Assert.That(NativeMenuModelPreview.TryCreateItem(Get<Data.GameResourceProvider>(), view.Art, path, host, null), Is.False);
                yield return null;
                Assert.That(host.GetComponent<NativeMenuModelPreview>() == null, Is.True);
                Assert.That(host.GetComponent<RawImage>() == null, Is.True);
            }
            finally
            {
                lookup.Remove(path);
                System.IO.Directory.Delete(directory, true);
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LockedItemModelRecoversWithoutChangingSelection()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var resources = Get<Data.GameResourceProvider>();
            var catalog = view.Art.Models;
            var lookup = (IDictionary)Field(catalog, "_lookup");
            string directory = PlayModeTestArtifacts.CreateTempDirectory("LockedItem");
            const string path = "qa-locked-item.pol";
            try
            {
                view.Begin("Locked item", null);
                var item = resources.GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                var host = view.Rect("Detail", new Rect(0, 0, 128, 128), view.Content);
                var cancelled = view.Rect("Old detail", new Rect(144, 0, 128, 128), view.Content);
                string file = System.IO.Path.Combine(directory, path);
                lookup.Add(path, new global::Pal3.ResourceBrowser.ResourceEntry(path, file));
                using (var locked = System.IO.File.Create(file))
                {
                    Assert.That(NativeMenuModelPreview.TryCreateItem(resources, view.Art, path, host, skin), Is.True);
                    Assert.That(NativeMenuModelPreview.TryCreateItem(resources, view.Art, path, cancelled, skin), Is.True);
                    Assert.That(host.GetComponent<RawImage>() == null, Is.True);
                    cancelled.gameObject.SetActive(false);
                }

                lookup[path] = catalog.Find(model);
                yield return Wait(() => host.GetComponent<RawImage>()?.texture != null, "detail after unlocking item");
                Assert.That(host.GetComponents<NativeMenuModelPreview>().Length, Is.EqualTo(1));
                Assert.That(cancelled.GetComponent<RawImage>() == null, Is.True);
            }
            finally
            {
                lookup.Remove(path);
                System.IO.Directory.Delete(directory, true);
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PreviewCreationFailureDoesNotBlockLaterThumbnails()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var thumbnails = view.Art.ItemThumbnails;
            var create = thumbnails.CreatePreview;
            try
            {
                view.Begin("Preview recovery", null);
                menu.ReleaseInactiveThumbnails();
                var item = Get<Data.GameResourceProvider>().GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                int attempts = 0;
                thumbnails.CreatePreview = catalog => ++attempts switch
                {
                    1 => throw new UnityException("preview unavailable"),
                    2 => throw new System.IO.IOException("archive busy"),
                    _ => create(catalog),
                };
                var host = view.Rect("Preview recovery", new Rect(0, 0, 144, 48), view.Content);
                LogAssert.Expect(LogType.Warning, $"Unable to draw item thumbnail '{model}': preview unavailable");
                LogAssert.Expect(LogType.Warning, $"Unable to draw item thumbnail '{model}': archive busy");
                view.ItemThumbnail(6201, new Rect(0, 0, 42, 42), host, model, skin, defer: true);
                view.ItemThumbnail(6201, new Rect(42, 0, 42, 42), host, model, null, defer: true);
                var icons = host.GetComponentsInChildren<RawImage>();
                Assert.That(icons.Length, Is.EqualTo(2));
                yield return Wait(() => icons.All(raw => raw.enabled && raw.texture != null), "both icons without scrolling");
                Assert.That(attempts, Is.EqualTo(4));
            }
            finally
            {
                thumbnails.CreatePreview = create;
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PersistentThumbnailFailuresSleepUntilFocusOrPageChanges()
        {
            yield return BootAndEnter();
            yield return CheckThumbnailRetryWakeup(changePage: false);
            yield return CheckThumbnailRetryWakeup(changePage: true);
        }

        private static IEnumerator CheckThumbnailRetryWakeup(bool changePage)
        {
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var thumbnails = view.Art.ItemThumbnails;
            var create = thumbnails.CreateTarget;
            try
            {
                view.Begin("Retry limit", null);
                var item = Get<Data.GameResourceProvider>().GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                ((RenderTexture)view.Art.GetItemThumbnail(model, skin)).Release();
                int attempts = 0;
                thumbnails.CreateTarget = _ =>
                {
                    attempts++;
                    return false;
                };
                var host = view.Rect("Failed icons", new Rect(0, 0, 144, 48), view.Content);
                view.ItemThumbnail(6201, new Rect(0, 0, 42, 42), host, model, skin, defer: true);
                view.ItemThumbnail(6201, new Rect(42, 0, 42, 42), host, model.Replace('\\', '/'), skin.ToUpperInvariant(), defer: true);
                yield return Wait(() => double.IsPositiveInfinity((double)Field(view, "_nextThumbnailUpdate")) && attempts > 0,
                    "suspended thumbnail retry");
                Assert.That(attempts, Is.EqualTo(6));
                Assert.That(thumbnails.Get(model, skin).RetryAt, Is.EqualTo(double.PositiveInfinity));
                Assert.That(attempts, Is.EqualTo(6));
                thumbnails.CreateTarget = create;
                if (changePage)
                {
                    view.Begin("Next page", null);
                    var replacement = thumbnails.Get(model, skin);
                    Assert.That(replacement.Texture != null, Is.True);
                    Assert.That(replacement.RetryAt, Is.Zero);
                    yield break;
                }
                Call(view.Root.GetComponent<NativeMenuViewDriver>(), "OnApplicationFocus", true);
                var icons = host.GetComponentsInChildren<RawImage>();
                yield return Wait(() => icons.All(raw => raw.enabled && raw.texture != null), "resume on focus");
                Assert.That(icons[1].texture, Is.SameAs(icons[0].texture));
            }
            finally
            {
                thumbnails.CreateTarget = create;
                menu.HideMenu();
                menu.ReleaseInactiveThumbnails();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LowMemoryEvictsHiddenWarmupThumbnail()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.HideMenu();
            var art = View().Art;
            var item = Get<Data.GameResourceProvider>().GetGameItemInfos()[6201];
            string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
            var warmed = art.GetItemThumbnail(model, item.ModelName + item.ImageId + ".tga");
            Assert.That(warmed != null, Is.True);
            Call(Pal3.Instance, "OnLowMemory");
            yield return null;
            Assert.That(warmed == null, Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ThumbnailCatalogAndSourceFailuresRecoverWithoutScrolling()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var resources = Get<Data.GameResourceProvider>();
            var original = view.Art.ItemThumbnails;
            var cache = typeof(NativeMenuArt).GetField("_itemThumbnails", Members);
            int opens = 0;
            using var thumbnails = new NativeMenuItemThumbnails(() =>
                ++opens == 1 ? throw new System.IO.IOException("archive unavailable") : view.Art.Models, resources.Codepage);
            try
            {
                view.Begin("Catalog retry", null);
                cache.SetValue(view.Art, thumbnails);
                var item = resources.GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                int allocations = 0, renders = 0;
                var create = thumbnails.CreatePreview;
                thumbnails.CreatePreview = catalog =>
                {
                    var preview = create(catalog);
                    preview.CreateTarget = target => ++allocations > 1 && target.Create();
                    preview.Rendering += _ => renders++;
                    return preview;
                };
                var host = view.Rect("Icons", new Rect(0, 0, 96, 48), view.Content);
                LogAssert.Expect(LogType.Warning, "Unable to open item thumbnail catalog: archive unavailable");
                view.ItemThumbnail(6201, new Rect(0, 0, 42, 42), host, model, skin, defer: false);
                view.ItemThumbnail(6201, new Rect(48, 0, 42, 42), host, model, null, defer: true);
                double retry = thumbnails.Get(model, skin).RetryAt;
                Assert.That(retry, Is.GreaterThan(Time.unscaledTimeAsDouble));
                Assert.That(thumbnails.Get(model, null).RetryAt, Is.EqualTo(retry));
                Assert.That(opens, Is.EqualTo(1));
                view.ResumeThumbnailRetries();
                Assert.That(thumbnails.Get(model, skin).RetryAt, Is.EqualTo(retry));
                var icons = host.GetComponentsInChildren<RawImage>();
                Assert.That(icons.Length, Is.EqualTo(2));
                yield return Wait(() => icons.All(icon => icon.enabled && icon.texture != null), "icons after archive and source recovery");
                Assert.That(opens, Is.EqualTo(2));
                Assert.That(allocations, Is.EqualTo(3));
                Assert.That(renders, Is.EqualTo(2), "A failed source must never reach camera rendering.");
            }
            finally
            {
                cache.SetValue(view.Art, original);
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator UnsupportedThumbnailTargetsDoNotScheduleRepeatedDraws()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            try
            {
                var resources = Get<Data.GameResourceProvider>();
                var item = resources.GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                // The game host is shared. A permanent failure must stay local to this test.
                using var thumbnails = new NativeMenuItemThumbnails(() => view.Art.Models, resources.Codepage);
                thumbnails.CreateTarget = _ => throw new NotSupportedException("unsupported format");
                LogAssert.Expect(LogType.Warning, $"Unable to render item thumbnail '{model}': unsupported format");
                var result = thumbnails.Get(model, skin);
                Assert.That(result.Texture, Is.Null);
                Assert.That(result.RetryAt, Is.Zero);
                Assert.That(thumbnails.Get(model, skin).RetryAt, Is.Zero);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ImmediateItemThumbnailsShareRetriesAndSkipMissingModels()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var view = View();
            var thumbnails = view.Art.ItemThumbnails;
            var create = thumbnails.CreateTarget;
            try
            {
                view.Begin("Thumbnail retries", null);
                var item = Get<Data.GameResourceProvider>().GetGameItemInfos()[6201];
                string model = Core.Contract.Constants.FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
                string skin = item.ModelName + item.ImageId + ".tga";
                var released = (RenderTexture)view.Art.GetItemThumbnail(model, skin);
                released.Release();
                var failed = new RenderTexture[2];
                int attempts = 0;
                thumbnails.CreateTarget = target =>
                {
                    if (++attempts > failed.Length)
                        return create(target);
                    failed[attempts - 1] = target;
                    return false;
                };
                var host = view.Rect("Immediate icons", new Rect(0, 0, 144, 48), view.Content);
                view.ItemThumbnail(6201, new Rect(0, 0, 42, 42), host, model, skin, defer: false);
                view.ItemThumbnail(6201, new Rect(42, 0, 42, 42), host, model, skin, defer: false);
                view.ItemThumbnail(0, new Rect(84, 0, 42, 42), host, model + ".missing", skin, defer: false);
                Assert.That(attempts, Is.EqualTo(1), "A second binding must respect the same retry deadline.");
                var pending = (IList)Field(view, "_pendingThumbnails");
                Assert.That(pending.Count, Is.EqualTo(2), "Missing models must not be retried.");
                view.BeginOverlay("Result", null);
                yield return Wait(() => pending.Count == 0, "immediate thumbnail retries under an overlay");

                var icons = host.GetComponentsInChildren<RawImage>();
                Assert.That(attempts, Is.EqualTo(3));
                Assert.That(failed[0], Is.SameAs(released));
                Assert.That(failed[1], Is.Not.SameAs(released));
                // Destroy is deferred. Both failed attempts must have lost their native objects.
                Assert.That(failed.All(target => target is not null && target == null), Is.True);
                Assert.That(icons.Count(raw => raw.enabled && raw.texture != null), Is.EqualTo(2));
                Assert.That(icons.Single(raw => raw.name == "Item 0").enabled, Is.False);
            }
            finally
            {
                thumbnails.CreateTarget = create;
                menu.HideMenu();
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
        public IEnumerator FrameRateChoicesFollowDisplayChanges()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var display = Get<RenderingSettingsManager>().DisplaySettings;
            var rates = display.GetType().GetProperty("AvailableRates");
            var original = display.AvailableRates;
            int preference = Get<GameSettings>().TargetFrameRate;
            int[] fast = { -1, 30, 60, 75, 90, 120, 144, 165, 240 };
            menu.ShowMenu();
            try
            {
                rates.SetValue(display, fast);
                Call(menu, "ShowNativeDisplaySettings");
                View().Selectables.OfType<Button>().Single(b => b.name.StartsWith("帧率上限：")).onClick.Invoke();
                ButtonFor("下一页").onClick.Invoke();
                var high = ButtonFor("240 帧");
                rates.SetValue(display, fast.ToArray());
                Call(menu, "RefreshNativeDisplaySettings");
                Assert.That(ButtonFor("240 帧"), Is.SameAs(high));
                rates.SetValue(display, new[] { -1, 30, 60 });
                Call(menu, "RefreshNativeDisplaySettings");
                Assert.That(View().Selectables.Any(b => b.name == "240 帧" || b.name == "下一页"), Is.False);
                Assert.That(ButtonFor("60 帧"), Is.Not.Null);
                rates.SetValue(display, fast);
                Call(menu, "RefreshNativeDisplaySettings");
                ButtonFor("下一页").onClick.Invoke();
                Assert.That(ButtonFor("240 帧"), Is.Not.Null);
                Assert.That(Get<GameSettings>().TargetFrameRate, Is.EqualTo(preference));
                View().Back();
                rates.SetValue(display, original);
                Call(menu, "RefreshNativeDisplaySettings");
                Assert.That(View().Title, Is.EqualTo("游戏设置"));
            }
            finally
            {
                rates.SetValue(display, original);
                menu.HideMenu();
            }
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
            var group = typeof(MainMenu).GetField("_nativeSaveGroup", Members);
            object previousGroup = group.GetValue(menu);
            group.SetValue(menu, 0);
            menu.ShowMenu();
            typeof(MainMenu).GetField("_nativeSettingsReturn", Members).SetValue(menu, (System.Action)(() => returnedToOrigin = true));
            try
            {
                Call(menu, "ShowNativeDisplaySettings");
                Button vsync = View().Selectables.OfType<Button>().FirstOrDefault(button => button.name.StartsWith("垂直同步："));
                if (vsync != null && vsync.interactable)
                {
                    var label = vsync.GetComponentInChildren<TextMeshProUGUI>();
                    var frameRate = View().Selectables.OfType<Button>().Single(button => button.name.StartsWith("帧率上限："));
                    settings.VSyncCount = 1;
                    settings.TargetFrameRate = 17;
                    Assert.That(frameRate.name, Is.EqualTo("帧率上限：17 帧"));
                    Assert.That(frameRate.GetComponent<NativeMenuControl>().Label, Is.EqualTo(frameRate.name));
                    Assert.That(frameRate.GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo("17 帧"));
                    var display = Get<RenderingSettingsManager>().DisplaySettings;
                    string expected = MainMenu.VSyncValue(true, 1, display.Plan.VSyncCount);
                    Assert.That(vsync.name, Is.EqualTo("垂直同步：" + expected));
                    Assert.That(vsync.GetComponent<NativeMenuControl>().Label, Is.EqualTo(vsync.name));
                    Assert.That(label.text, Is.EqualTo(expected));
                    label.ForceMeshUpdate();
                    Assert.That(label.isTextTruncated, Is.False);
                    settings.TargetFrameRate = 1200;
                    var status = (TextMeshProUGUI)Field(menu, "_settingsRuntimeLabel");
                    Assert.That(status.text, Does.Contain("适配目标"));
                    status.ForceMeshUpdate();
                    Assert.That(status.isTextTruncated, Is.False);
                    Assert.That(frameRate.name, Is.EqualTo("帧率上限：1200 帧"));
                    settings.TargetFrameRate = rate;
                    yield return Activate(vsync, "pad");
                    Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.SameAs(vsync.gameObject));
                    Assert.That(vsync.name, Is.EqualTo("垂直同步：关闭"));
                }
                yield return Activate(ButtonFor("数据与存档"), "pad");
                for (int i = 0; i < 2; i++)
                {
                    yield return Activate(ButtonFor("原版存档：读取／导入存档"), "pad");
#if PAL3A
                    if (i == 1)
                    {
                        yield return Activate(ButtonFor("删除进度"), "touch");
                        yield return Activate(ButtonFor("下一组"), "touch");
                    }
#endif
                    Assert.That(View().Selectables.Any(button => button.name == "设置"), Is.False);
                    yield return Activate(ButtonFor("返回"), i == 0 ? "pad" : "touch");
                    Assert.That(View().Title, Is.EqualTo("游戏设置"));
                    Assert.That((bool)Field(menu, "_settingsSaveBrowser"), Is.False);
                }
                yield return Activate(ButtonFor("原版存档：读取／导入存档"), "pad");
                View().Back();
                yield return null;
                yield return Activate(ButtonFor("关闭设置"), "pad");
                Assert.That(returnedToOrigin, Is.True, "Nested save-page settings must preserve the original settings destination.");
            }
            finally
            {
                settings.TargetFrameRate = rate;
                settings.VSyncCount = sync;
                group.SetValue(menu, previousGroup);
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
            bool previousAutomatic = settings.IsAutomaticCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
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
                settings.IsAutomaticCombatEnabled = previousAutomatic;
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
            bool previousAutomatic = settings.IsAutomaticCombatEnabled;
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
                settings.IsAutomaticCombatEnabled = false;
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
                settings.IsAutomaticCombatEnabled = previousAutomatic;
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
                        Call(menu, "ShowNativeDisplaySettings");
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
        public IEnumerator GlobalSpeedCyclesAndAppliesWhenReturningFromEditor()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            float original = settings.GameSpeed;
            bool mazeSaving = settings.AllowMazeSaving;
            bool combat = settings.IsTurnBasedCombatEnabled;
            try
            {
                Assert.That(settings.TrySaveGlobalSettings(combat, 1f, false, out _), Is.True);
                menu.ShowMenu();
                Call(menu, "OpenSaveEditor");
                yield return EditorSourcesReady();
                yield return Activate(ButtonFor("全局设置"), "pad");
                yield return Activate(ButtonFor("随时存档：关闭"), "touch");
                Assert.That(settings.AllowMazeSaving, Is.False, "The settings draft is not yet applied.");
                yield return Activate(ButtonFor("游戏速度：1 倍"), "touch");
                yield return Activate(ButtonFor("游戏速度：1.2 倍"), "pad");
                yield return Activate(ButtonFor("游戏速度：1.5 倍"), "mouse");
                yield return Activate(ButtonFor("游戏速度：2 倍"), "pad");
                yield return Activate(ButtonFor("游戏速度：1 倍"), "touch");
                Assert.That(Time.timeScale, Is.EqualTo(1f));
                View().Back();
                yield return EditorSourcesReady();
                Assert.That(settings.AllowMazeSaving, Is.True);
                Assert.That(settings.GameSpeed, Is.EqualTo(1.2f));
                Assert.That(settings.IsTurnBasedCombatEnabled, Is.EqualTo(combat));
                Assert.That(Time.timeScale, Is.EqualTo(1.2f));
                Assert.That(GameTimeProvider.Instance.IsPaused, Is.True);
                yield return Activate(ButtonFor("全局设置"), "pad");
                Assert.That(ButtonFor("随时存档：开启"), Is.Not.Null);
                Assert.That(ButtonFor("游戏速度：1.2 倍"), Is.Not.Null);
                Call(menu, "CloseNativeMenu");
                yield return null;
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(GameTimeProvider.Instance.IsPaused, Is.False);
                Assert.That(Time.timeScale, Is.EqualTo(1.2f));

                var saves = Get<SaveManager>();
                foreach (float speed in new[] { 1.2f, 2f })
                {
                    Assert.That(settings.TrySaveGlobalSettings(combat, speed, out _), Is.True);
                    yield return null;
                    double before = saves.PlayTimeSeconds;
                    double elapsed = 0;
                    for (int frame = 0; frame < 5; frame++)
                    {
                        yield return null;
                        Assert.That(Time.timeScale, Is.EqualTo(speed));
                        Assert.That(GameTimeProvider.Instance.DeltaTime, Is.EqualTo(Time.deltaTime));
                        elapsed += Mathf.Min(Time.unscaledDeltaTime, Time.maximumDeltaTime);
                    }
                    Assert.That(elapsed, Is.Positive);
                    Assert.That(saves.PlayTimeSeconds - before, Is.EqualTo(elapsed).Within(.00001d));
                }
            }
            finally
            {
                if (menu.IsOpen)
                    menu.HideMenu();
                Assert.That(settings.TrySaveGlobalSettings(combat, original, mazeSaving, out _), Is.True);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GlobalCombatSettingsAllowDiscardAndRetryWhenSavingFails()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var field = typeof(MainMenu).GetField("_gameSettings", Members);
            object original = field.GetValue(menu);
            var store = new FaultInjectedPlayModeKeyValueStore();
            using var settings = new GameSettings(store, "", "", RuntimePlatform.OSXPlayer);
            settings.InitOrLoadSettings();
            try
            {
                menu.ShowMenu();
                field.SetValue(menu, settings);
                store.FailCommit = () => new PlayerPrefsException("Commit failed");
                Call(menu, "ShowEditorGlobalSettings");
                View().Back();
                yield return EditorSourcesReady();

                foreach (bool retry in new[] { false, true })
                {
                    yield return Activate(ButtonFor("全局设置"), "pad");
                    yield return Activate(ButtonFor("开启战斗：开启"), "pad");
                    yield return Activate(ButtonFor("游戏速度：1 倍"), "touch");
                    View().Back();
                    yield return null;
                    Assert.That(View().Title, Is.EqualTo("重试保存"));
                    Assert.That(settings.IsTurnBasedCombatEnabled, Is.True);
                    if (retry)
                        store.FailCommit = null;
                    yield return Activate(ButtonFor(retry ? "重试保存" : "放弃修改"), "pad");
                    yield return EditorSourcesReady();
                    Assert.That(settings.IsTurnBasedCombatEnabled, Is.EqualTo(!retry));
                    Assert.That(settings.GameSpeed, Is.EqualTo(retry ? 1.2f : 1f));
                }
            }
            finally
            {
                field.SetValue(menu, original);
                menu.HideMenu();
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

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SettingsExperienceCategoriesDependenciesAndBattleSwitch()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            bool battles = settings.IsTurnBasedCombatEnabled;
            bool toon = settings.ToonRendering;
            var spellEffects = settings.SpellEffects;
            bool contact = settings.ToonContactShadows;
            var depthOfField = settings.DepthOfField;
            bool vibration = settings.GamepadVibration;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var method = settings.Upscaling;
            var quality = settings.UpscalingQuality;
            int samples = settings.AntiAliasing;
            var captureSize = new Vector2Int(1280, 720);
            var restoreSize = SetRenderSize(captureSize);
            try
            {
                yield return WaitForRenderSize(captureSize);
                settings.Upscaling = UpscalingMethod.Native;
                menu.ShowMenu();
                Call(menu, "ShowNativeSettings");
                foreach (string category in new[] { "画面", "声音", "操作", "游戏", "数据与存档" })
                {
                    yield return Activate(ButtonFor(category), "pad");
                    AssertVisibleControlsFit(View(), category);
                    Assert.That(View().Selectables.OfType<Button>().Any(button => button.name.StartsWith("人物配音")), Is.False);
                }
                yield return Activate(ButtonFor("操作"), "mouse");
                yield return Activate(ButtonFor("手柄震动：" + (vibration ? "开启" : "关闭")), "pad");
                Assert.That(settings.GamepadVibration, Is.EqualTo(!vibration));
                yield return Activate(ButtonFor("手柄震动：" + (vibration ? "关闭" : "开启")), "mouse");
                Assert.That(settings.GamepadVibration, Is.EqualTo(vibration));

                var ao = UnityEngine.Rendering.VolumeManager.instance.stack.GetComponent<ScreenSpaceAmbientOcclusionVolumeOverride>();
                Assert.That(ao.mode, Is.EqualTo(ScreenSpaceAmbientOcclusionMode.GTAO));
                Assert.That(ao.useComputeShader, Is.False);
                Assert.That(ao.temporalFilter, Is.False);
                Assert.That(ao.method, Is.EqualTo(ScreenSpaceAmbientOcclusionNoiseMethod.InterleavedGradient),
                    "Without temporal filtering, the GTAO sample pattern must stay fixed between frames.");
                yield return Activate(ButtonFor("游戏"), "mouse");
                settings.IsAutomaticCombatEnabled = true;
                settings.IsTurnBasedCombatEnabled = true;
                Call(menu, "ShowNativeSettings");
                Assert.That(View().Selectables.Any(control => control.name.StartsWith("开启战斗：")), Is.False);
                Call(menu, "OpenSaveEditor");
                yield return EditorSourcesReady();
                yield return CaptureSettingsNativeFrame(captureSize, "EditorSources");
                yield return Activate(ButtonFor("全局设置"), "touch");
                Assert.That(NativeLabel("开启战斗 hint"), Is.EqualTo("关闭后秒杀接触到的敌人，战斗自动判胜（除必败战斗以外）"));
                Assert.That(View().Title, Is.EqualTo("全局设置"));
                AssertVisibleControlsFit(View(), "全局设置");
                yield return CaptureSettingsNativeFrame(captureSize, "EditorSettings");
                yield return Activate(ButtonFor("开启战斗：开启"), "pad");
                Assert.That(ButtonFor("开启战斗：关闭"), Is.Not.Null);
                Assert.That(settings.IsTurnBasedCombatEnabled, Is.True);
                View().Back();
                yield return EditorSourcesReady();
                Assert.That(Field(menu, "_editDraft"), Is.Null);
                Call(menu, "ShowNativeSettings");
                Assert.That(settings.IsTurnBasedCombatEnabled, Is.False);
                Assert.That(Get<BattleCoordinator>().EncountersEnabled, Is.False);
                Assert.That(View().Content.GetComponentsInChildren<Button>().Single(button => button.name == "自动战斗：开启").interactable, Is.False);
                Assert.That(NativeLabel("自动战斗 hint"), Does.Contain("标题画面"));
                Assert.That(settings.IsAutomaticCombatEnabled, Is.True, "Disabling battles must retain the automatic battle preference.");
                yield return CaptureSettingsNativeFrame(new Vector2Int(1280, 720), "SettingsExperience-Game");
                yield return Activate(ButtonFor("画面"), "touch");
                yield return Activate(ButtonFor("视觉效果"), "pad");
                settings.ToonRendering = true;
                settings.SpellEffects = EffectQuality.Ultra;
                settings.DepthOfField = settings.EnhancedGraphicsActive ? DepthOfFieldQuality.Off : DepthOfFieldQuality.Light;
                Call(menu, "ShowNativeSettings");
                Assert.That(NativeLabel("新版特效 hint"), Does.Contain(settings.EnhancedGraphicsActive ? "下次播放" : "重启"));
                yield return Activate(ButtonFor("新版特效：开启"), "pad");
                Assert.That(settings.SpellEffects, Is.EqualTo(EffectQuality.Original));
                yield return Activate(ButtonFor("新版特效：关闭"), "mouse");
                Assert.That(settings.SpellEffects, Is.EqualTo(EffectQuality.Ultra));
                yield return Activate(ButtonFor("环境光遮蔽：" + (contact ? "开启" : "关闭")), "pad");
                Assert.That(settings.ToonContactShadows, Is.EqualTo(!contact));
                yield return Activate(ButtonFor("环境光遮蔽：" + (contact ? "关闭" : "开启")), "mouse");
                Assert.That(settings.ToonContactShadows, Is.EqualTo(contact));
                AssertVisibleControlsFit(View(), "视觉效果");
                yield return CaptureSettingsNativeFrame(captureSize, "Graphics-Enhanced");
                if (settings.EnhancedGraphicsActive)
                {
                    yield return Activate(ButtonFor("景深：关闭"), "pad");
                    AssertVisibleControlsFit(View(), "景深");
                    yield return CaptureSettingsNativeFrame(captureSize, "DepthOfField");
                    yield return Activate(ButtonFor("轻量"), "touch");
                    Assert.That(settings.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Light));
                    yield return Activate(ButtonFor("景深：轻量"), "mouse");
                    yield return Activate(ButtonFor("增强"), "pad");
                    Assert.That(settings.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Enhanced));
                }
                else
                {
                    var depthButton = View().Content.GetComponentsInChildren<Button>().Single(button => button.name == "景深：轻量");
                    Assert.That(depthButton.interactable, Is.False);
                    Assert.That(NativeLabel("景深 hint"), Does.Contain("重启"));
                }
                string[] effects = { "新版特效", "环境光遮蔽", "高级水面", "雪地足迹", "火光投影", "景深" };
                bool HasEffect(string title) => View().Content.GetComponentsInChildren<Button>()
                    .Any(button => button.name.StartsWith(title + "：", StringComparison.Ordinal));
                Assert.That(effects.All(HasEffect), Is.True);
                Assert.That(HasEffect("特效") || HasEffect("泛光") || HasEffect("角色光照") || HasEffect("增强夜景火光"), Is.False);
                yield return Activate(ButtonFor("画面效果：增强版"), "pad");
                Assert.That(settings.ToonRendering, Is.False);
                Assert.That(effects.Any(HasEffect), Is.False);
                Assert.That(settings.ToonContactShadows, Is.EqualTo(contact));
                yield return CaptureSettingsNativeFrame(captureSize, "Graphics-Original");
                yield return Activate(ButtonFor("画面效果：原版"), "touch");
                Assert.That(settings.ToonRendering, Is.True);
                Assert.That(effects.All(HasEffect), Is.True);
                if (settings.EnhancedGraphicsActive)
                {
                    yield return Activate(ButtonFor("景深：增强"), "touch");
                    yield return Activate(ButtonFor("关闭"), "mouse");
                    Assert.That(settings.DepthOfField, Is.EqualTo(DepthOfFieldQuality.Off));
                }
                Assert.That(ButtonFor("环境光遮蔽：" + (contact ? "开启" : "关闭")).interactable, Is.True);
                yield return Activate(ButtonFor("显示与清晰度"), "pad");
                yield return CaptureSettingsNativeFrame(new Vector2Int(1280, 720), "SettingsExperience-Display");
                yield return Activate(ButtonFor("声音"), "touch");
                Assert.That(View().Selectables.OfType<Slider>().Count(), Is.EqualTo(2));
                yield return CaptureSettingsNativeFrame(captureSize, "SettingsExperience-Audio");
                yield return Activate(ButtonFor("数据与存档"), "mouse");
                yield return CaptureSettingsNativeFrame(captureSize, "SettingsExperience-Data");
                yield return Activate(ButtonFor("原版存档：读取／导入存档"), "pad");
                View().Back();
                yield return null;
                Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Any(text => text.text == "数据与存档"), Is.True);
            }
            finally
            {
                settings.IsTurnBasedCombatEnabled = battles;
                settings.IsAutomaticCombatEnabled = automatic;
                settings.ToonRendering = toon;
                settings.SpellEffects = spellEffects;
                settings.ToonContactShadows = contact;
                settings.DepthOfField = depthOfField;
                settings.GamepadVibration = vibration;
                settings.Upscaling = method;
                settings.UpscalingQuality = quality;
                settings.AntiAliasing = samples;
                settings.SaveSettings();
                menu.HideMenu();
                restoreSize();
            }
        }
    }
}
