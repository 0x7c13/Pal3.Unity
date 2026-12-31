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
    using Engine.Services;
    using UI;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Rendering.Water;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.Rendering.Universal;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterPreparesStaticBanksDuringLoadWithoutDrawing()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var camera = Camera.main;
            var water = camera.GetComponent<WaterReflectionController>();
            var previousWater = settings.ToonWaterQuality;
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

                var clock = GameTimeProvider.Instance;
                var paused = clock.PauseRequested;
                try
                {
                    clock.PauseRequested = () => true;
                    settings.ToonWaterQuality = WaterQuality.Enhanced;
                    Assert.That(water.Renderer.HasAllocatedGpuResources, Is.False);
                    int before = water.RenderCount;
                    settings.ToonWaterQuality = WaterQuality.RealtimeReflection;
                    Call(water, "LateUpdate");
                    Assert.That(water.LastSelection.ActiveWeight, Is.EqualTo(1f));
                    Assert.That(water.RenderCount, Is.EqualTo(before + 1));
                    Call(water, "LateUpdate");
                    Assert.That(water.RenderCount, Is.EqualTo(before + 1));

                    var mirror = (RenderTexture)Shader.GetGlobalTexture("_Pal3WaterReflectionTex");
                    mirror.Release();
                    Call(water, "LateUpdate");
                    Assert.That(mirror.IsCreated(), Is.True);
                    Assert.That(water.RenderCount, Is.EqualTo(before + 2));

                    water.NotifySceneGeometryChanged();
                    Call(water, "LateUpdate");
                    Assert.That(water.RenderCount, Is.EqualTo(before + 3));
                    Call(water, "LateUpdate");
                    Assert.That(water.RenderCount, Is.EqualTo(before + 3));

                    camera.transform.rotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                    water.NotifyCameraCut();
                    Call(water, "LateUpdate");
                    Assert.That(water.IsActive, Is.True);
                    Assert.That(water.LastSelection.HasActivePlane, Is.False);
                    int skipped = water.SkippedRenderCount;
                    Call(water, "LateUpdate");
                    Assert.That(water.SkippedRenderCount, Is.EqualTo(skipped));

                    // Resizing a paused window does not send a camera cut. A cached
                    // empty view must be checked again, then freeze at the new size.
                    try
                    {
                        camera.aspect *= 1.25f;
                        Call(water, "LateUpdate");
                        Assert.That(water.SkippedRenderCount, Is.EqualTo(skipped + 1));
                        Call(water, "LateUpdate");
                        Assert.That(water.SkippedRenderCount, Is.EqualTo(skipped + 1));

                        camera.transform.rotation = look;
                        water.NotifyCameraCut();
                        Call(water, "LateUpdate");
                        Assert.That(water.RenderCount, Is.EqualTo(before + 4));
                        Assert.That(water.LastSelection.ActiveWeight, Is.EqualTo(1f));
                    }
                    finally
                    {
                        camera.ResetAspect();
                    }

                    Call(water, "LateUpdate");
                    Assert.That(water.RenderCount, Is.EqualTo(before + 5));
                    Call(water, "LateUpdate");
                    Assert.That(water.RenderCount, Is.EqualTo(before + 5));
                }
                finally
                {
                    clock.PauseRequested = paused;
                }

                settings.ToonWaterReflection = false;
                Assert.That(water.Renderer.CachedSceneMaterialCount, Is.Zero);
                Assert.That(water.Renderer.HasAllocatedGpuResources, Is.False);
            }
            finally
            {
                settings.ToonSceneDetails = previousDetails;
                settings.ToonWaterQuality = previousWater;
                settings.SaveSettings();
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterReplacesBrokenChestMeshesWithoutDroppingBanks()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var previousWater = settings.ToonWaterQuality;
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
                settings.ToonWaterQuality = previousWater;
                settings.SaveSettings();
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LightweightWaterSkipsHiddenAnimationAndResumesOriginalFrames()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var scenes = Get<SceneManager>();
            var controller = Camera.main.GetComponent<WaterReflectionController>();
            var previous = settings.ToonWaterQuality;
            try
            {
                settings.ToonWaterQuality = WaterQuality.Enhanced;
                var scene = scenes.LoadScene("m03", "1", saveCurrentScene: false);
                Call(Get<ScriptManager>(), "ClearScripts");
                controller.RefreshNow();
                var pool = WaterSurfaceRegistry.Shared.Candidates.First(c =>
                    c.IsUsingReflectionMaterial && c.Transform.IsChildOf(scene.transform));
                var model = pool.Renderer.GetComponentInParent<PolyModelRenderer>();
                var animation = (IEnumerator)Call(model, "AnimateWaterTextures");
                var first = pool.OriginalMaterial.mainTexture;

                // Step deterministically without letting the live coroutine run in between.
                scenes.SuspendOverworldForBattle(scene);
                try
                {
                    Assert.That(pool.Renderer.enabled, Is.False);
                    Assert.That(pool.IsUsingReflectionMaterial, Is.False);
                    for (int i = 0; i < 30; i++)
                    {
                        Assert.That(animation.MoveNext(), Is.True);
                        Assert.That(pool.OriginalMaterial.mainTexture, Is.SameAs(first));
                    }
                }
                finally
                {
                    scenes.ResumeOverworldAfterBattle(scene, restoreScene: true);
                }

                controller.RefreshNow();
                Assert.That(pool.IsUsingReflectionMaterial, Is.True);
                settings.ToonWaterQuality = WaterQuality.Off;
                Assert.That(animation.MoveNext(), Is.True);
                Assert.That(pool.Renderer.sharedMaterial.mainTexture, Is.SameAs(first));
                Assert.That(animation.MoveNext(), Is.True);
                Assert.That(pool.Renderer.sharedMaterial.mainTexture, Is.Not.SameAs(first));
            }
            finally
            {
                settings.ToonWaterQuality = previous;
                settings.SaveSettings();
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
            var previousWater = settings.ToonWaterQuality;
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

                    int draws = controller.RenderCount;
                    settings.ToonWaterQuality = WaterQuality.Enhanced;
                    controller.RefreshNow(forceImmediateSelection: true);
                    Assert.That(controller.RenderCount, Is.EqualTo(draws));
                    Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                    Assert.That(renderer.sharedMaterial.shader.name, Is.EqualTo(WaterMaterialStyle.ReflectionShaderName));
                    Assert.That(renderer.sharedMaterial.GetFloat("_ReflectionWeight"), Is.Zero);
                    Assert.That(cameraData.requiresDepthOption, Is.EqualTo(depth));
                    Assert.That(cameraData.requiresColorOption, Is.EqualTo(color));
                    settings.ToonWaterReflection = false;
                    Assert.That(renderer.sharedMaterial, Is.SameAs(original));
                    Assert.That(controller.Renderer.HasAllocatedGpuResources, Is.False);
                }
            }
            finally
            {
                settings.ToonWaterQuality = previousWater;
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
            var previousWater = settings.ToonWaterQuality;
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
                settings.ToonWaterQuality = previousWater;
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
            var previousWater = settings.ToonWaterQuality;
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
                settings.ToonWaterQuality = previousWater;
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
            var previousWater = settings.ToonWaterQuality;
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
                    controller.RefreshNow();
                    if (controller.LastSelection.HasActivePlane && controller.LastSelection.ActiveWeight > 0f)
                    {
                        Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(controller.LastSelection.ActivePlaneY).Within(.01f),
                            "Reflections must track the draining surface within the allowed height drift.");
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
                settings.ToonWaterQuality = previousWater;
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
            var previousWater = settings.ToonWaterQuality;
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
                settings.ToonWaterQuality = previousWater;
                settings.SaveSettings();
            }
        }
#endif
    }
}
#endif
