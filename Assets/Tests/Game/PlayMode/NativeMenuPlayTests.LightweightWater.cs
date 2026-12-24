// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Dev;
    using NUnit.Framework;
    using Rendering.Water;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterPreparesStaticBanksDuringLoadWithoutDrawing()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var camera = Camera.main;
            var water = camera.GetComponent<WaterReflectionController>();
            bool previousWater = settings.ToonWaterReflection;
            bool previousDetails = settings.ToonSceneDetails;
            try
            {
                Get<MainMenu>().HideMenu();
                settings.ToonWaterReflection = false;
                settings.ToonSceneDetails = true;
                settings.ToonWaterReflection = true;
                water.ResetCounters();

                // These banks exceed the load budget. Changing scenes should release
                // their materials even if the camera never saw the water.
#if PAL3
                Get<SceneManager>().LoadScene("m18", "1", saveCurrentScene: false);
#elif PAL3A
                Get<SceneManager>().LoadScene("m08", "1", saveCurrentScene: false);
#endif
                Call(Get<ScriptManager>(), "ClearScripts");
                int denseBank = water.Renderer.CachedSceneMaterialCount;
                Assert.That(water.Renderer.PreparedSectionCount, Is.EqualTo(1024));
                Assert.That(denseBank, Is.Positive);
                var scenes = Get<SceneManager>();
                GameScene denseScene = scenes.GetCurrentScene();
                scenes.SuspendOverworldForBattle(denseScene);
                Assert.That(water.Renderer.HasReflectionTexture, Is.False);
                Assert.That(water.Renderer.PreparedSectionCount, Is.EqualTo(1024));
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.EqualTo(denseBank));
                scenes.ResumeOverworldAfterBattle(denseScene, restoreScene: true);
                Assert.That(water.Renderer.PreparedSectionCount, Is.EqualTo(1024));
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.EqualTo(denseBank));

                scenes.SuspendOverworldForBattle(denseScene);
                water.HandleLowMemory();
                Assert.That(water.Renderer.PreparedSectionCount, Is.Zero);
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.Zero);
                scenes.ResumeOverworldAfterBattle(denseScene, restoreScene: true);
                Assert.That(water.Renderer.PreparedSectionCount, Is.EqualTo(1024));
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.EqualTo(denseBank));
                Assert.That(water.RenderCount, Is.Zero);

#if PAL3
                var scene = Get<SceneManager>().LoadScene("q03", "q03", saveCurrentScene: false);
                Vector3 pivot = scene.GetTilemap().GetWorldPosition(new Vector2Int(175, 122), 0);
                Quaternion look = Quaternion.Euler(30f, 127f, 0f);
                const float distance = 46f;
#elif PAL3A
                var scene = Get<SceneManager>().LoadScene("m03", "1", saveCurrentScene: false);
                Vector3 pivot = new(87f, -2f, -27f);
                Quaternion look = Quaternion.Euler(35f, 145f, 0f);
                const float distance = 32f;
#endif
                Call(Get<ScriptManager>(), "ClearScripts");
                int prepared = water.Renderer.CachedSceneMaterialCount;
                Assert.That(prepared, Is.Positive);
                Assert.That(water.Renderer.PreparedSectionCount, Is.Positive.And.LessThan(1024));
                Assert.That(water.Renderer.HasReflectionTexture, Is.False);
                Assert.That(water.RenderCount, Is.Zero);
                Assert.That(water.LastSelection.HasActivePlane, Is.False);

                camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * distance, look);
                water.RefreshNow(explicitDeltaTime: 1f / 60f);
                Assert.That(water.LastSelection.HasActivePlane, Is.True);
                Assert.That(water.RenderCount, Is.Zero);
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.GreaterThanOrEqualTo(prepared));

                water.RefreshNow(explicitDeltaTime: 1f / 60f);
                Assert.That(water.RenderCount, Is.EqualTo(1));
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.GreaterThanOrEqualTo(prepared));
                Assert.That(water.Renderer.LastProxyDrawCount, Is.Positive);

                settings.ToonWaterReflection = false;
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.Zero);
                Assert.That(water.Renderer.HasAllocatedGpuResources, Is.False);
            }
            finally
            {
                settings.ToonSceneDetails = previousDetails;
                settings.ToonWaterReflection = previousWater;
                settings.SaveSettings();
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterReplacesBrokenChestMeshesWithoutDroppingBanks()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            bool previousWater = settings.ToonWaterReflection;
            try
            {
                settings.ToonWaterReflection = true;
                var scene = SceneStorageLoad("m18", "1");
                var water = Camera.main.GetComponent<WaterReflectionController>().Renderer;
                var chest = (RareChestObject)scene.GetSceneObject(25);
                var indices = (Dictionary<MeshRenderer, int>)Field(water, "_propIndices");
                var original = chest.GetCvdModelRenderer().MeshRoot.GetComponentsInChildren<MeshRenderer>();
                Assert.That(original, Is.Not.Empty);
                Assert.That(original.All(indices.ContainsKey), Is.True);
                Assert.That(water.PreparedSectionCount, Is.EqualTo(1024));

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    // Resume on the frame of the swap, before deferred destruction.
                    var interaction = GameplayFeedbackChestAttempt(chest, scene, 99);
                    while (interaction.MoveNext())
                    {
                        yield return interaction.Current;
                    }
                }

                AssertCompletedPal3Chest(chest, broken: true);
                var replacement = chest.GetCvdModelRenderer().MeshRoot.GetComponentsInChildren<MeshRenderer>();
                Assert.That(replacement, Is.Not.Empty);
                Assert.That(original.Any(indices.ContainsKey), Is.False);
                Assert.That(replacement.All(indices.ContainsKey), Is.True);
                Assert.That(water.PreparedSectionCount, Is.EqualTo(1024));

                // A water registration change can force a full scan later this frame.
                water.MarkProxySceneDirty();
                using var style = new WaterMaterialStyle();
                water.Render(Camera.main, scene.transform, scene, style, 0, null, prepareOnly: true);
                Assert.That(original.Any(indices.ContainsKey), Is.False);
                Assert.That(replacement.All(indices.ContainsKey), Is.True);
            }
            finally
            {
                settings.ToonWaterReflection = previousWater;
                settings.SaveSettings();
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterTogglesCleanlyAndReleasesResources()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var menu = Get<MainMenu>();
            var sceneManager = Get<SceneManager>();
            var camera = Camera.main;
            Assert.That(camera, Is.Not.Null);
            var controller = camera.GetComponent<WaterReflectionController>();
            Assert.That(controller, Is.Not.Null, "Toon main camera must attach WaterReflectionController.");

            bool previousWater = settings.ToonWaterReflection;
            bool previousDetails = settings.ToonSceneDetails;
            try
            {
                settings.ToonWaterReflection = false;
                settings.ToonSceneDetails = false;
                menu.HideMenu();

#if PAL3
                GameScene scene = sceneManager.LoadScene("q01", "b");
                Vector3 pivot = new(58f, -2.92f, 100f);
                Quaternion look = Quaternion.Euler(35f, 180f, 0f);
                float dist = 32f;
#elif PAL3A
                GameScene scene = sceneManager.LoadScene("m03", "1");
                Vector3 pivot = new(87f, -2f, -27f);
                Quaternion look = Quaternion.Euler(35f, 145f, 0f);
                float dist = 32f;
#endif
                Assert.That(scene, Is.Not.Null);
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<GameStateManager>().TryGoToState(GameState.Debug);
                camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * dist, look);
                yield return null;

                // Switching off restores the original water and releases the reflection resources.
                MeshRenderer[] initialWater = FindSceneWaterRenderers(scene, "Pal3/ToonWater");
                Assert.That(initialWater.Length, Is.GreaterThan(0));
                Assert.That(controller.enabled, Is.False);
                Assert.That(controller.IsActive, Is.False);
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                var cameraData = camera.GetUniversalAdditionalCameraData();
                CameraOverrideOption originalDepth = cameraData.requiresDepthOption;
                CameraOverrideOption originalColor = cameraData.requiresColorOption;

                // Toggle ON through settings UI path ("画面 -> 视觉效果 -> 高级水面").
                menu.ShowMenu();
                Call(menu, "ShowNativeSettings");
                yield return Activate(ButtonFor("画面"), "pad");
                yield return Activate(ButtonFor("视觉效果"), "pad");
                AssertVisibleControlsFit(View(), "视觉效果");
                yield return Activate(ButtonFor("高级水面：关闭"), "pad");
                Assert.That(settings.ToonWaterReflection, Is.True);
                Assert.That(ButtonFor("高级水面：开启"), Is.Not.Null);
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Debug);

                camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * dist, look);
                controller.NotifySceneChanged();
                controller.ResetCounters();
                float baseTime = Time.unscaledTime + 1f;
                controller.RefreshNow(explicitTime: baseTime, explicitDeltaTime: 0.016f, forceImmediateSelection: true);

                Assert.That(controller.enabled, Is.True);
                Assert.That(controller.IsActive, Is.True);
                Assert.That(controller.LastSelection.HasActivePlane, Is.True);
                Assert.That(controller.Renderer.HasReflectionTexture, Is.True);
                Assert.That(FindSceneWaterRenderers(scene, WaterMaterialStyle.ReflectionShaderName).Length, Is.GreaterThan(0));
                Assert.That(cameraData.requiresDepthOption, Is.EqualTo(CameraOverrideOption.On));
                Assert.That(controller.RenderCount, Is.EqualTo(1));

                var effects = camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>();
                bool distortion = effects.Distortion;
                try
                {
                    effects.Distortion = true;
                    controller.RefreshNow(forceImmediateSelection: true);
                    Assert.IsFalse(controller.IsActive);
                    Assert.AreEqual(1, controller.RenderCount);
                }
                finally
                {
                    effects.Distortion = distortion;
                }
                controller.RefreshNow(explicitTime: baseTime, explicitDeltaTime: 0.016f, forceImmediateSelection: true);
                Assert.IsTrue(controller.IsActive);

                // 10 stationary frames render fresh every frame without cache reuse.
                int countBeforeStill = controller.RenderCount;
                for (int i = 1; i <= 10; i++)
                {
                    controller.RefreshNow(explicitTime: baseTime + i / 60f, explicitDeltaTime: 1f / 60f);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(countBeforeStill + 10), "Stationary frames must render fresh every frame without reuse.");

                // 10 frames of slow yaw rotation render every frame (no 15Hz throttling).
                int countBeforeSlow = controller.RenderCount;
                for (int i = 1; i <= 10; i++)
                {
                    Quaternion rot = Quaternion.Euler(35f, (look.eulerAngles.y + i * 0.25f) % 360f, 0f);
                    camera.transform.SetPositionAndRotation(pivot - rot * Vector3.forward * dist, rot);
                    controller.RefreshNow(explicitTime: baseTime + 0.5f + i / 60f, explicitDeltaTime: 1f / 60f);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(countBeforeSlow + 10), "Slow camera motion must render every frame.");

                // 10 frames of fast yaw rotation render every frame.
                int countBeforeFast = controller.RenderCount;
                for (int i = 1; i <= 10; i++)
                {
                    Quaternion rot = Quaternion.Euler(35f, (look.eulerAngles.y + 5f + i * 4f) % 360f, 0f);
                    camera.transform.SetPositionAndRotation(pivot - rot * Vector3.forward * dist, rot);
                    controller.RefreshNow(explicitTime: baseTime + 1.0f + i / 60f, explicitDeltaTime: 1f / 60f);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(countBeforeFast + 10), "Fast camera motion must render every frame.");

                // Looking completely away from water must skip rendering.
                int countBeforeAway = controller.RenderCount;
                int skippedBeforeAway = controller.SkippedRenderCount;
                Quaternion lookSky = Quaternion.Euler(-80f, look.eulerAngles.y, 0f);
                camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * dist, lookSky);
                for (int i = 1; i <= 3; i++)
                {
                    controller.RefreshNow(explicitTime: baseTime + 1.5f + i / 60f, explicitDeltaTime: 1f / 60f);
                    Assert.That(controller.LastSelection.HasActivePlane, Is.False);
                }

                Assert.That(controller.RenderCount, Is.EqualTo(countBeforeAway), "Frames with no visible water must not render reflection.");
                Assert.That(controller.SkippedRenderCount, Is.EqualTo(skippedBeforeAway + 3));

                Assert.That(cameraData.requiresDepthOption, Is.EqualTo(originalDepth));
                Assert.That(cameraData.requiresColorOption, Is.EqualTo(originalColor));
                camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * dist, look);
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(cameraData.requiresColorOption, Is.EqualTo(CameraOverrideOption.On));
                Assert.That(cameraData.requiresDepthOption, Is.EqualTo(CameraOverrideOption.On));

                // Toggle OFF releases GPU resources, restores camera depth override, and returns to Pal3/ToonWater.
                settings.ToonWaterReflection = false;
                yield return null;

                Assert.That(controller.enabled, Is.False);
                Assert.That(controller.IsActive, Is.False);
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                Assert.That(cameraData.requiresDepthOption, Is.EqualTo(originalDepth));
                Assert.That(FindSceneWaterRenderers(scene, WaterMaterialStyle.ReflectionShaderName).Length, Is.EqualTo(0));
                Assert.That(FindSceneWaterRenderers(scene, "Pal3/ToonWater").Length, Is.EqualTo(initialWater.Length));
            }
            finally
            {
                settings.ToonWaterReflection = previousWater;
                settings.ToonSceneDetails = previousDetails;
                settings.SaveSettings();
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterReplacesAndRestoresOpaqueSurfaces()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var camera = Camera.main;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            var controller = camera.GetComponent<WaterReflectionController>();
            bool previousWater = settings.ToonWaterReflection;
            try
            {
#if PAL3
                var rooms = new[] { ("q17", "q17", "Plane01") };
#elif PAL3A
                var rooms = new[]
                {
                    ("m07", "1", "Plane01"), ("m07", "2", "Object02"), ("m07", "3", "Object01"),
                    ("m12", "1", "Plane01"), ("m12", "2", "Plane01"), ("m12", "3", "Plane01"),
                };
#endif
                foreach (var (city, room, name) in rooms)
                {
                    settings.ToonWaterReflection = false;
                    GameScene scene = Get<SceneManager>().LoadScene(city, room);
                    Call(Get<ScriptManager>(), "ClearScripts");
                    yield return null;
                    var renderer = FindSceneWaterRenderers(scene, "Pal3/ToonOpaque").Single(r => r.name == name);
                    var original = renderer.sharedMaterial;
                    var depth = cameraData.requiresDepthOption;
                    var color = cameraData.requiresColorOption;
                    settings.ToonWaterReflection = true;
                    controller.RefreshNow(forceImmediateSelection: true);

                    var material = renderer.sharedMaterial;
                    Assert.That(material.shader.name, Is.EqualTo(WaterMaterialStyle.ReflectionShaderName));
                    Assert.That(material.GetFloat("_WaterZWrite"), Is.EqualTo(1f));
                    Assert.That(material.renderQueue, Is.LessThan(2500));
                    Assert.That(material.IsKeywordEnabled("PAL3_SHIP_WATER"), Is.EqualTo(city == "q17"));
                    Assert.That(material.IsKeywordEnabled("PAL3_SOLID_WATER"), Is.EqualTo(city != "q17"));
                    Assert.That(controller.ActiveCandidateCount, Is.EqualTo(1));
                    Assert.That(cameraData.requiresDepthOption, Is.EqualTo(depth));
                    Assert.That(cameraData.requiresColorOption, Is.EqualTo(color));
                    settings.ToonWaterReflection = false;
                    Assert.That(renderer.sharedMaterial, Is.SameAs(original));
                    Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                }
            }
            finally
            {
                settings.ToonWaterReflection = previousWater;
                settings.SaveSettings();
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterSailingCoursesKeepWakeWithoutRefraction()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var cameraData = Camera.main.GetUniversalAdditionalCameraData();
            var controller = Camera.main.GetComponent<WaterReflectionController>();
            bool previousWater = settings.ToonWaterReflection;
            try
            {
                var courses = new[] { ("m04", "1"), ("m04", "2"), ("m05", "1"), ("m05", "2"), ("m05", "3") };
                foreach (var (city, room) in courses)
                {
                    settings.ToonWaterReflection = false;
                    GameScene scene = Get<SceneManager>().LoadScene(city, room);
                    Call(Get<ScriptManager>(), "ClearScripts");
                    yield return null;
                    var renderer = FindSceneWaterRenderers(scene, "Pal3/ToonWater").Single();
                    var original = renderer.sharedMaterial;
                    var depth = cameraData.requiresDepthOption;
                    var color = cameraData.requiresColorOption;

                    scene.WaterWake = new WaterWake();
                    scene.WaterWake.Advance(Vector3.zero, new Vector2(2f, 5f), 0.3f);
                    settings.ToonWaterReflection = true;
                    controller.RefreshNow(forceImmediateSelection: true);
                    var material = renderer.sharedMaterial;
                    Assert.That(material.IsKeywordEnabled("PAL3_SAILING_WATER"), Is.True);
                    Assert.That(material.renderQueue, Is.LessThan(2500));
                    Assert.That(material.GetFloat("_WaterZWrite"), Is.EqualTo(1f));
                    Assert.That(material.GetVector("_WakeMotion").x, Is.GreaterThan(0f));
                    Assert.That(controller.LastSelection.NeedsRefraction, Is.False);
                    Assert.That(cameraData.requiresDepthOption, Is.EqualTo(depth));
                    Assert.That(cameraData.requiresColorOption, Is.EqualTo(color));

                    scene.WaterWake = null;
                    controller.RefreshNow(forceImmediateSelection: true);
                    Assert.That(material.GetVector("_WakeMotion").x, Is.Zero);
                    settings.ToonWaterReflection = false;
                    Assert.That(renderer.sharedMaterial, Is.SameAs(original));
                }
            }
            finally
            {
                settings.ToonWaterReflection = previousWater;
                settings.SaveSettings();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterSleepsAfterPilitangDrainAndWakesOnNewWater()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var camera = Camera.main;
            var controller = camera.GetComponent<WaterReflectionController>();
            var cameraData = camera.GetUniversalAdditionalCameraData();
            bool previousWater = settings.ToonWaterReflection;
            try
            {
                settings.ToonWaterReflection = false;
                var scene = LoadMazeWithoutCombatNpcs("m09", "2");
                var drain = scene.GetSceneObject(33);
                Assert.That(drain.IsActivated, Is.True);
                yield return null;
                var depth = cameraData.requiresDepthOption;
                var color = cameraData.requiresColorOption;
                settings.ToonWaterReflection = true;
                yield return null;
                Assert.That(controller.IsActive, Is.True);
                Assert.That(controller.ActiveCandidateCount, Is.EqualTo(1));

                Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(15));
                yield return Wait(() => !drain.IsActivated, "Pilitang east drain finishes");
                yield return null;
                Assert.That(controller.enabled, Is.False);
                Assert.That(controller.ActiveCandidateCount, Is.Zero);
                Assert.That(controller.LastSelection.HasActivePlane, Is.False);
                Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                Assert.That(cameraData.requiresDepthOption, Is.EqualTo(depth));
                Assert.That(cameraData.requiresColorOption, Is.EqualTo(color));
                int renders = controller.RenderCount;
                yield return null;
                Assert.That(controller.RenderCount, Is.EqualTo(renders));

                LoadMazeWithoutCombatNpcs("m09", "3");
                yield return null;
                Assert.That(controller.enabled, Is.True);
                Assert.That(controller.IsActive, Is.True);
                Assert.That(controller.ActiveCandidateCount, Is.GreaterThan(0));
            }
            finally
            {
                settings.ToonWaterReflection = previousWater;
                settings.SaveSettings();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterTracksBishanDrainingWaterAndIsolatesOtherHeightLayers()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var camera = Camera.main;
            var controller = camera.GetComponent<WaterReflectionController>();
            bool previousWater = settings.ToonWaterReflection;
            float previousFov = camera.fieldOfView;
            try
            {
                settings.ToonWaterReflection = true;
                GameScene scene = Get<SceneManager>().LoadScene("m01", "1");
                Assert.That(scene, Is.Not.Null);
                Call(Get<ScriptManager>(), "ClearScripts");
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                Get<GameStateManager>().TryGoToState(GameState.Debug);

                WaterSurfaceRoadBlockerObject drain = scene.GetSceneObjects()
                    .OfType<WaterSurfaceRoadBlockerObject>()
                    .FirstOrDefault(obj => obj.ObjectInfo.Id == 22);
                Assert.That(drain, Is.Not.Null);
                Assert.That(drain.IsActivated, Is.True);

                var registry = WaterSurfaceRegistry.Shared;
                var drainRoot = (GameObject)drain.GetGameEntity().NativeObject;
                var drainingSurface = registry.Candidates.Single(c => c.Transform.IsChildOf(drainRoot.transform));
                int originalCount = registry.Count;
                Vector3 pivot = drain.GetGameEntity().Transform.Position;
                Quaternion look = Quaternion.Euler(34f, 146f, 0f);
                Vector3 camPos = pivot - look * Vector3.forward * 30f;

                yield return null;
                camera.fieldOfView = 45f;
                camera.transform.SetPositionAndRotation(camPos, look);
                controller.NotifySceneChanged();
                controller.ResetCounters();
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(controller.RenderCount, Is.EqualTo(1));

                MeshRenderer[] waterRenderers = FindSceneWaterRenderers(scene, WaterMaterialStyle.ReflectionShaderName);
                Assert.That(waterRenderers.Length, Is.GreaterThanOrEqualTo(2));

                // Verify the central #22 draining moat is selected over the buried lower layer,
                // and only meshes matching ActivePlaneY receive reflection weight > 0.
                int weightId = Shader.PropertyToID("_ReflectionWeight");
                float initialDrainY = drain.GetGameEntity().Transform.Position.y;
                float activeY = controller.LastSelection.ActivePlaneY;
                Assert.That(activeY, Is.EqualTo(initialDrainY).Within(0.35f),
                    $"Bishan #22 moat at y={initialDrainY:F2} must win over lower background water, but got activeY={activeY:F2}.");
                foreach (MeshRenderer renderer in waterRenderers)
                {
                    float weight = renderer.sharedMaterial.GetFloat(weightId);
                    if (Mathf.Abs(renderer.bounds.center.y - activeY) > WaterPlaneSelector.HeightMatchTolerance)
                    {
                        Assert.That(weight, Is.EqualTo(0f), $"Non-primary layer {renderer.name} at y={renderer.bounds.center.y:F2} must not sample plane y={activeY:F2}.");
                    }
                    else
                    {
                        Assert.That(weight, Is.GreaterThan(0.5f), $"Primary layer {renderer.name} at y={renderer.bounds.center.y:F2} must receive reflection.");
                    }
                }

                // Trigger real drain interaction on #22 and observe clean motion and deactivation.
                var drainRoutine = drain.InteractAsync(new InteractionContext { CurrentScene = scene, InitObjectId = 22 });
                scene.StartCoroutine(drainRoutine);

                float startY = drain.GetGameEntity().Transform.Position.y;
                float observedLowestY = startY;
                float timeout = Time.realtimeSinceStartup + 8f;
                while (drain.IsActivated && Time.realtimeSinceStartup < timeout)
                {
                    float currentY = drain.GetGameEntity().Transform.Position.y;
                    if (currentY < observedLowestY)
                    {
                        observedLowestY = currentY;
                    }

                    yield return null;
                    // yield return null resumes in the Update coroutine phase after MoveAsync updates #22
                    // and before WaterReflectionController.LateUpdate() runs; evaluate the same-frame
                    // runtime update before checking material weights against the active/rendered plane.
                    int countBeforeDrainFrame = controller.RenderCount;
                    controller.RefreshNow();
                    if (controller.LastSelection.HasActivePlane)
                    {
                        Assert.That(controller.RenderCount, Is.EqualTo(countBeforeDrainFrame + 1),
                            "Every visible frame during water draining must render a fresh reflection.");
                    }

                    float liveActiveY = controller.LastSelection.ActivePlaneY;
                    float liveRenderedY = controller.LastRenderedPlaneY;
                    float drainY = drain.IsActivated ? drain.GetGameEntity().Transform.Position.y : float.NaN;
                    foreach (MeshRenderer renderer in FindSceneWaterRenderers(scene, WaterMaterialStyle.ReflectionShaderName))
                    {
                        if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                        {
                            continue;
                        }

                        float weight = renderer.sharedMaterial.GetFloat(weightId);
                        float rendererY = renderer.bounds.center.y;
                        if (Mathf.Abs(rendererY - liveActiveY) > WaterPlaneSelector.HeightMatchTolerance ||
                            Mathf.Abs(rendererY - liveRenderedY) > WaterPlaneSelector.HeightMatchTolerance)
                        {
                            Assert.That(weight, Is.EqualTo(0f),
                                $"Other height layer {renderer.name} (y={rendererY:F3}) must never sample mismatched reflection during drain (activeY={liveActiveY:F3}, renderedY={liveRenderedY:F3}, drainY={drainY:F3}, weight={weight:F3}).");
                        }
                    }
                }

                Assert.That(observedLowestY, Is.LessThan(startY - 1.0f), "Bishan #22 water must drain downward.");
                Assert.That(drain.IsActivated, Is.False, "Bishan #22 must deactivate after draining.");

                // After deactivation, selector switches cleanly to remaining static lower plane with zero errors.
                yield return null;
                camera.fieldOfView = 45f;
                camera.transform.SetPositionAndRotation(camPos, look);
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(registry.Candidates.Contains(drainingSurface), Is.False);
                Assert.That(registry.Count, Is.EqualTo(originalCount - 1));
                Assert.That(controller.ActiveCandidateCount, Is.EqualTo(registry.Count));
                Assert.That(controller.LastSelection.HasActivePlane, Is.True);
                Assert.That(controller.LastSelection.ActivePlaneY, Is.LessThan(initialDrainY - 1.5f));
            }
            finally
            {
                camera.fieldOfView = previousFov;
                settings.ToonWaterReflection = previousWater;
                settings.SaveSettings();
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterTracksPal3AElevatingWaterSurface()
        {
            yield return BootAndEnter();
            using var processScope = new NativeWaterProcessScope();
            using var errorScope = new NativeWaterUnexpectedErrors();
            var settings = Get<GameSettings>();
            var camera = Camera.main;
            var controller = camera.GetComponent<WaterReflectionController>();
            bool previousWater = settings.ToonWaterReflection;
            float previousFov = camera.fieldOfView;
            try
            {
                settings.ToonWaterReflection = true;
                WaterSurfaceObject water = NativeWaterFixture(out GameScene scene);
                Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
                Get<GameStateManager>().TryGoToState(GameState.Debug);

                Vector3 pivot = water.GetRendererBounds().center;
                Quaternion look = Quaternion.Euler(35f, 180f, 0f);
                yield return null;
                camera.fieldOfView = 45f;
                camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * 24f, look);
                controller.NotifySceneChanged();

                MeshRenderer[] waterRenderers = water.GetGameEntity().GetComponentsInChildren<MeshRenderer>();
                Debug.Log($"PAL3A_M17_WATER renderers={waterRenderers.Length} shaders={string.Join(",", waterRenderers.Select(r => r.sharedMaterial != null ? r.sharedMaterial.shader.name : "null"))} bounds={water.GetRendererBounds()} candidates={controller.ActiveCandidateCount}");

                controller.ResetCounters();
                float baseTime = Time.unscaledTime + 1f;
                controller.RefreshNow(explicitTime: baseTime, explicitDeltaTime: 0.016f, forceImmediateSelection: true);
                Assert.That(controller.LastSelection.HasActivePlane, Is.True);
                Assert.That(controller.RenderCount, Is.EqualTo(1));
                float initialY = water.GetRendererBounds().center.y;

                NativeWaterDispatchRealLink(scene);
                Get<GameStateManager>().TryGoToState(GameState.Debug);
                float t = baseTime + 0.05f;
                for (int step = 0; step < 30 && water.HasNativeWaterMotion; step++)
                {
                    water.TickNativeWaterActions(scene, 0.25f);
                    t += 0.25f;
                    pivot = water.GetRendererBounds().center;
                    camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * 24f, look);
                    int countBeforeStep = controller.RenderCount;
                    controller.RefreshNow(explicitTime: t, explicitDeltaTime: 0.25f);
                    if (controller.LastSelection.HasActivePlane)
                    {
                        Assert.That(controller.RenderCount, Is.EqualTo(countBeforeStep + 1),
                            "Every visible frame during PAL3A water elevation must render a fresh reflection.");
                    }

                    yield return null;
                }

                float finalY = water.GetRendererBounds().center.y;
                Assert.That(Mathf.Abs(finalY - initialY), Is.GreaterThan(0.5f), "PAL3A type-53 water must move vertically.");
                // Stationary frame after motion stops must still render fresh at the final height.
                pivot = water.GetRendererBounds().center;
                camera.transform.SetPositionAndRotation(pivot - look * Vector3.forward * 24f, look);
                int countBeforeFinal = controller.RenderCount;
                controller.RefreshNow(explicitTime: t + 0.30f, explicitDeltaTime: 0.30f);
                Debug.Log($"PAL3A_M17_FINAL state={Get<GameStateManager>().GetCurrentState()} active={controller.IsActive} hasPlane={controller.LastSelection.HasActivePlane} activeY={controller.LastSelection.ActivePlaneY:F3} finalY={finalY:F3} camPos={camera.transform.position} waterActive={water.IsActivated} candidates={controller.ActiveCandidateCount}");
                Assert.That(controller.LastSelection.HasActivePlane, Is.True);
                Assert.That(controller.RenderCount, Is.EqualTo(countBeforeFinal + 1));
                Assert.That(controller.LastSelection.ActivePlaneY, Is.EqualTo(finalY).Within(WaterPlaneSelector.HeightMatchTolerance));
                Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(finalY).Within(WaterPlaneSelector.HeightMatchTolerance));
            }
            finally
            {
                camera.fieldOfView = previousFov;
                settings.ToonWaterReflection = previousWater;
                settings.SaveSettings();
            }
        }
#endif

        private static MeshRenderer[] FindSceneWaterRenderers(GameScene scene, string shaderName)
        {
            return scene.GetComponentsInChildren<MeshRenderer>(includeInactive: false)
                .Where(renderer => renderer != null && renderer.enabled &&
                    renderer.sharedMaterial != null &&
                    renderer.sharedMaterial.shader != null &&
                    renderer.sharedMaterial.shader.name == shaderName)
                .ToArray();
        }
    }
}
#endif
