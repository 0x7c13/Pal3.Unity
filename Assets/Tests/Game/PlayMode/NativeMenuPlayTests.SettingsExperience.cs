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
    using Engine.Services;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Settings;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using UnityEngine.Rendering.Universal;

    public sealed partial class NativeMenuPlayTests
    {
        [TestCase(false, 1, 0, "由系统管理")]
        [TestCase(true, 0, 0, "关闭")]
        [TestCase(true, 1, 2, "开启")]
        [TestCase(true, 1, 0, "开启（软件限帧）")]
        public void VSyncValueReflectsActualPacing(bool configurable, int preference, int applied, string expected)
        {
            Assert.That(MainMenu.VSyncValue(configurable, preference, applied), Is.EqualTo(expected));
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
            int previousEffect = effects.GetCurrentAppliedEffectMode();
            var camera = UnityEngine.Camera.main;
            var previousTarget = camera.targetTexture;
            var target = new RenderTexture(320, 240, 24);
            camera.targetTexture = target;
            try
            {
                foreach (var method in new[] { UpscalingMethod.Native, UpscalingMethod.Basic, UpscalingMethod.FSR1,
                    UpscalingMethod.MetalFXSpatial, UpscalingMethod.STP, UpscalingMethod.MetalFXTemporal })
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
                        bool expected = UpscalingPolicy.RequiresPostProcessing(rendering.Upscaling.EffectiveMethod) || filter == 1;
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
                settings.Upscaling = previousMethod;
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(previousEffect));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator SettingsReadBrowserPreservesItsParentAndVsyncKeepsFocus()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            int sync = settings.VSyncCount;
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
                    string previousLabel = label.text;
                    label.text = MainMenu.VSyncValue(true, 1, 0);
                    label.ForceMeshUpdate();
                    Assert.That(label.isTextTruncated, Is.False);
                    label.text = previousLabel;
                    yield return Activate(vsync, "pad");
                    Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.name, Does.StartWith("垂直同步："));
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
                foreach (var method in new[] { UpscalingMethod.Native, UpscalingMethod.FSR1, UpscalingMethod.MetalFXSpatial, UpscalingMethod.STP, UpscalingMethod.MetalFXTemporal })
                {
                    if (!string.IsNullOrEmpty(rendering.Upscaling.UnavailableReason(method)))
                        continue;
                    settings.Upscaling = method;
                    yield return null;
                    foreach (bool trail in new[] { false, true })
                    {
                        preview.Trail.Enabled = trail;
                        preview.Trail.Suspended = false;
                        RenderTexture output = preview.View.Render(800, 600);
                        var target = (RenderTexture)Field(preview.View, "_target");
                        Assert.That(new Vector2Int(output.width, output.height), Is.EqualTo(new Vector2Int(800, 600)));
                        Assert.That(target.antiAliasing, Is.EqualTo(1));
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
                    foreach (var method in new[] { UpscalingMethod.Native, UpscalingMethod.Basic, UpscalingMethod.FSR1,
                    UpscalingMethod.MetalFXSpatial, UpscalingMethod.STP, UpscalingMethod.MetalFXTemporal })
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
