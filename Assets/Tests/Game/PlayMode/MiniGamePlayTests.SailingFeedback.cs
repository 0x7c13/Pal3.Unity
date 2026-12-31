// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using State;
    using UI;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.Rendering;
    using UnityEngine.TestTools;

    public sealed partial class MiniGamePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator SailingRiverReflectionTracksWaterUnderHullAcrossBothRamps()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var settings = Get<GameSettings>();
            var previousWater = settings.ToonWaterQuality;
            MeshCollider reference = null;
            try
            {
                settings.ToonWaterReflection = true;
                var camera = Camera.main;
                var controller = camera.GetComponent<Rendering.Water.WaterReflectionController>();
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(scripts, "ClearScripts");
                sailing.Update(0);
                sailing.Update(.15f);
                var scene = Get<Scene.SceneManager>().GetCurrentScene();
                controller.RefreshNow(forceImmediateSelection: true);
                var surface = FindSceneWaterRenderers(scene, Rendering.Water.WaterMaterialStyle.ReflectionShaderName).Single();
                // Use physics only as an independent reference for the rendered river mesh.
                reference = surface.gameObject.AddComponent<MeshCollider>();
                reference.sharedMesh = surface.GetComponent<MeshFilter>().sharedMesh;
                Physics.SyncTransforms();
                var boat = (IGameEntity)Field(sailing, "_ship");
                var map = new MiniGames.SailingMap(scene.GetTilemap());
                float MoveTo(float z)
                {
                    var point = new Vector3(0, map.Height(0, z) + 2.9f, z);
                    Assert.IsTrue(reference.Raycast(new Ray(new Vector3(0, 100, z), Vector3.down), out var hit, 250f));
                    Vector3 eye = MiniGames.SailingView.Eye(point, 0, 2.26f, default);
                    camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(point - eye));
                    boat.Transform.Position = point;
                    return hit.point.y;
                }

                foreach (int z in new[] { 50, 90, 110, 150, 210, 230, 250, 330 })
                {
                    float height = MoveTo(z);
                    // These samples teleport both the camera and the hull in the same frame.
                    int renders = controller.RenderCount;
                    controller.NotifyCameraCut();
                    controller.RefreshNow();
                    Assert.That(controller.RenderCount, Is.EqualTo(renders + 1));
                    Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(height).Within(.01f), $"Z={z}");
                    Assert.That(surface.sharedMaterial.GetFloat("_ReflectionWeight"), Is.Positive);
                    Assert.That(boat.GetComponent<Rendering.Renderer.PolyModelRenderer>().GetRendererBounds().max.y,
                        Is.GreaterThan(controller.LastRenderedPlaneY));
                }

                // One simulation step per display frame at twice the mirror rate.
                // The sampled water level advances even on frames reusing the mirror.
                foreach (int start in new[] { 90, 210 })
                {
                    float previousHeight = MoveTo(start);
                    controller.NotifyCameraCut();
                    controller.RefreshNow();
                    int before = controller.RenderCount;
                    float dt = .5f / settings.WaterReflectionRateLimit;
                    for (int i = 1; i <= 24; i++)
                    {
                        float height = MoveTo(start + i * (2.26f / 20f));
                        controller.RefreshNow(explicitDeltaTime: dt);
                        Assert.That(controller.LastSelection.ActivePlaneY, Is.EqualTo(height).Within(.01f));
                        Assert.That(controller.RenderCount - before, Is.EqualTo(i / 2), $"Ramp at Z={start}, frame {i}");
                        float mirrorHeight = i % 2 == 0 ? height : previousHeight;
                        Assert.That(controller.LastRenderedPlaneY, Is.EqualTo(mirrorHeight).Within(.01f));
                        previousHeight = height;
                        Assert.That(surface.sharedMaterial.GetFloat("_ReflectionWeight"), Is.Positive);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(reference);
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                settings.ToonWaterQuality = previousWater;
                settings.SaveSettings();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator SailingWakeFollowsTheHullAndClearsOnStop()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var settings = Get<GameSettings>();
            var previousWater = settings.ToonWaterQuality;
            try
            {
                settings.ToonWaterReflection = true;
                var controller = Camera.main.GetComponent<Rendering.Water.WaterReflectionController>();
                foreach (var route in new[] { 0, 1 })
                {
                    sailing.Execute(new MiniGameStartSailingCommand(route, 0));
                    Call(scripts, "ClearScripts");
                    var scene = Get<Scene.SceneManager>().GetCurrentScene();
                    Assert.That(scene.WaterWake.Motion, Is.EqualTo(Vector4.zero));
                    sailing.Update(0);
                    typeof(SailingMiniGame).GetField("_heldTurn", Members).SetValue(sailing, 1f);
                    sailing.Update(0.15f);
                    controller.RefreshNow(forceImmediateSelection: true);
                    var surface = FindSceneWaterRenderers(scene, Rendering.Water.WaterMaterialStyle.ReflectionShaderName).First();
                    var material = surface.sharedMaterial;
                    var frame = material.GetVector("_WakeFrame");
                    var miniWaves = material.GetVector("_WaterWaves");
                    var position = (Vector3)Field(sailing, "_position");
                    Assert.That(frame.x, Is.EqualTo(position.x).Within(0.001f));
                    Assert.That(frame.y, Is.EqualTo(position.z).Within(0.001f));
                    Assert.That(frame.z, Is.Positive);
                    Assert.That(frame.w, Is.Positive);
                    Assert.That(material.GetVector("_WakeMotion").x, Is.Positive);
                    Assert.That(material.GetVector("_WakeMotion").y, Is.Positive);

                    Call(sailing, "Stop");
                    controller.RefreshNow(forceImmediateSelection: true);
                    Assert.That(scene.WaterWake, Is.Null);
                    Assert.That(material.GetVector("_WakeMotion"), Is.EqualTo(Vector4.zero));
                    var normalWaves = material.GetVector("_WaterWaves");
                    Assert.That(miniWaves.x, Is.GreaterThan(normalWaves.x));
                    Assert.That(miniWaves.z, Is.LessThan(normalWaves.z));
                }
            }
            finally
            {
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                settings.ToonWaterQuality = previousWater;
                settings.SaveSettings();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingFeedbackCameraAppliesBeforeReadyAndRestoresGameplayFollowAcrossRooms()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            bool originalFollow = (bool)Field(camera, "_cameraFollowPlayer");
            float originalFov = camera.GetFieldOfView();
            System.Action release = null;
            void AssertLoadedView()
            {
                Vector3 position = (Vector3)Field(sailing, "_position");
                Vector3 eye = position - Vector3.forward * 13 + Vector3.up * 8.4f;
                Assert.That((bool)Field(sailing, "_ready"), Is.False);
                Assert.That(camera.GetFieldOfView(), Is.EqualTo(
                    global::Pal3.Game.Camera.CameraManager.HorizontalToVerticalFov(50, 4f / 3f)).Within(.001f));
                Assert.That(Vector3.Distance(camera.GetCameraTransform().Position, eye), Is.LessThan(.001f),
                    "Scene defaults must already be replaced before scripts finish or another Update runs.");
                Assert.That(Vector3.Angle(camera.GetCameraTransform().Forward, position - eye), Is.LessThan(.01f));
            }
            try
            {
                states.TryGoToState(GameState.Cutscene);
                camera.Execute(new CameraFollowPlayerCommand(0));
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                AssertLoadedView();
                Call(scripts, "ClearScripts");
                sailing.Update(0);
                // An oversized hull forces a stationary scrape at the real M04 spawn.
                typeof(SailingMiniGame).GetField("_shipSize", Members).SetValue(sailing, Vector3.one * 10000);
                Vector3 anchor = (Vector3)Field(sailing, "_position");
                Call(sailing, "Step", 0f);
                Call(sailing, "Step", 0f);
                Call(sailing, "UpdateCamera");
                Vector3 shaken = anchor + new Vector3(-.08f, 8.48f, -13.08f);
                Assert.That(Vector3.Distance(camera.GetCameraTransform().Position, shaken), Is.LessThan(.001f));
                Assert.That(Vector3.Angle(camera.GetCameraTransform().Forward, anchor - shaken), Is.LessThan(.03f));
                foreach (int segment in new[] { 1, 0 })
                {
                    // Exercise the same load path used by a transfer and checkpoint restart.
                    Call(sailing, "LoadSegment", segment);
                    AssertLoadedView();
                    Call(scripts, "ClearScripts");
                    sailing.Update(0);
                }
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Call(sailing, "Stop");
                Assert.That((bool)Field(camera, "_cameraFollowPlayer"), Is.True,
                    "A previous room's cutscene lock must not freeze the destination gameplay camera.");
                Assert.That(camera.GetFieldOfView(), Is.EqualTo(originalFov).Within(.001f));
                camera.Execute(new CameraFollowPlayerCommand(0));
                release = camera.BeginManualView(40);
                release();
                release();
                Assert.That((bool)Field(camera, "_cameraFollowPlayer"), Is.False,
                    "Without a room change, the captured follow-off state is restored exactly and release is idempotent.");
                Assert.That((int)Field(camera, "_manualViewDepth"), Is.Zero);
            }
            finally
            {
                release?.Invoke();
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(GameState.Gameplay);
                camera.Execute(new CameraFollowPlayerCommand(originalFollow ? 1 : 0));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingFeedbackKeepsTheBoatVisibleAfterSceneScriptsAndAllowsAPausedInventoryMenu()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
            float originalFov = cameraManager.GetFieldOfView();
            bool originalFollow = (bool)Field(cameraManager, "_cameraFollowPlayer");
            System.Action clickProbe = null;
            UI.FieldHudButton menuButton = null;
            try
            {
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(scripts, "ClearScripts");
                sailing.Update(0);
                var scene = Get<Scene.SceneManager>().GetCurrentScene();
                // This is what a delayed scene-entry script does after LoadSegment hid the proxy.
                Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                var actor = (GameObject)scene.GetActorGameEntity(0).NativeObject;
                Assert.That(actor.GetComponentsInChildren<Renderer>(true).Length, Is.GreaterThan(0));
                bool observed = false;
                bool visible = false;
                void ObserveCamera(ScriptableRenderContext context, UnityEngine.Camera camera)
                {
                    if (camera.cameraType != CameraType.Game)
                        return;
                    observed = true;
                    visible |= actor.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled);
                }

                RenderPipelineManager.beginCameraRendering += ObserveCamera;
                try
                {
                    // Let LateUpdate hide the proxy before submitting the camera pass
                    // ourselves when batch mode has no Game view.
                    yield return null;
                    if (Application.isBatchMode && !observed)
                    {
                        var target = RenderTexture.GetTemporary(Screen.width, Screen.height, 24);
                        try
                        {
                            RenderPipeline.SubmitRenderRequest(Camera.main,
                                new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                        }
                        finally
                        {
                            RenderTexture.ReleaseTemporary(target);
                        }
                    }
                }
                finally
                {
                    RenderPipelineManager.beginCameraRendering -= ObserveCamera;
                }
                Assert.That(observed, Is.True);
                Assert.That(visible, Is.False, "The reactivated proxy must be hidden before the first camera pass.");
                Assert.That(actor.GetComponentsInChildren<Renderer>(true).All(renderer => !renderer.enabled), Is.True,
                    "Scene reactivation must not draw JingTian over the river boat.");
                var boat = (GameObject)((IGameEntity)Field(sailing, "_ship")).NativeObject;
                Assert.That(boat.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
                Assert.That(boat.transform.forward.z, Is.LessThan(-.99f), "The POL retains its native 180-degree presentation rotation.");
                var controls = Get<TouchControlUIManager>();
                controls.Update();
                var view = (FieldControlView)Field(controls, "_view");
                Assert.That(view.MenuButton.Enabled, Is.True);
                Assert.That(Get<GamePlay.PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False,
                    "The menu entry must not release the boat's normal movement lock.");
                Assert.That(view.TouchVisible, Is.False);
                Assert.That(view.InteractionArea.isActiveAndEnabled, Is.False);
                // ClearScripts skips the scene-entry fade waiter; finish that real fade
                // before testing a visible menu target rather than clicking its black cover.
                yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
                if (Application.isBatchMode)
                    yield return null;
                else
                    yield return new WaitForEndOfFrame();
                string captures = System.Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (!Application.isBatchMode && !string.IsNullOrEmpty(captures))
                {
                    System.IO.Directory.CreateDirectory(captures);
                    Texture2D screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(captures, "PAL3-sailing-fixed.png"), screenshot.EncodeToPNG());
                    UnityEngine.Object.Destroy(screenshot);
                }
                Assert.That(cameraManager.GetFieldOfView(), Is.EqualTo(
                    global::Pal3.Game.Camera.CameraManager.HorizontalToVerticalFov(50, 4f / 3f)).Within(.001f));
                Camera camera = Camera.main;
                Bounds hull = boat.GetComponentsInChildren<Renderer>().First().bounds;
                foreach (Renderer renderer in boat.GetComponentsInChildren<Renderer>())
                    hull.Encapsulate(renderer.bounds);
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = hull.center + Vector3.Scale(hull.extents, new Vector3(
                        (corner & 1) == 0 ? 1 : -1, (corner & 2) == 0 ? 1 : -1, (corner & 4) == 0 ? 1 : -1));
                    Vector3 projected = camera.WorldToViewportPoint(point);
                    Assert.That(projected.z, Is.GreaterThan(0));
                    Assert.That(projected.x, Is.InRange(.02f, .98f));
                    Assert.That(projected.y, Is.InRange(.17f, .95f), "The full boat must remain above the lower sailing controls.");
                }
                menuButton = view.MenuButton;
                int buttonClicks = 0;
                string MenuState()
                {
                    var module = EventSystem.current.GetComponent<InputSystemUIInputModule>();
                    var menu = Get<MainMenu>();
                    return $"frame={Time.frameCount} state={states.GetCurrentState()} running={sailing.IsRunning} ready={Field(sailing, "_ready")} " +
                        $"canMenu={sailing.CanOpenMenu} enabled={menuButton.Enabled} focus={Application.isFocused}/{EventSystem.current.isFocused} " +
                        $"menuOpen={menu.IsOpen} init={menu.IsInInitView} service={menu.IsServiceMenuOpen} " +
                        $"pointAction={module.point?.action?.enabled} clickAction={module.leftClick?.action?.enabled} " +
                        $"touchPressed={UnityEngine.InputSystem.Touchscreen.current?.primaryTouch.press.isPressed}";
                }
                clickProbe = () =>
                {
                    buttonClicks++;
                    Debug.Log("Sailing menu Button.onClick: " + MenuState());
                };
                menuButton.Clicked += clickProbe;
                Assert.That(sailing.CanOpenMenu, Is.True, MenuState());
                Debug.Log("Sailing menu before first tap: " + MenuState());
                yield return ActivatePoint(menuButton.Bounds.center, "touch");
                Debug.Log($"Sailing menu after first tap button={buttonClicks}: {MenuState()}");
                Assert.That(Get<MainMenu>().IsOpen, Is.True,
                    $"First tap must open inventory; button={buttonClicks}; {MenuState()}");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Vector3 position = (Vector3)Field(sailing, "_position");
                int health = sailing.ShipHealth;
                sailing.Update(1f);
                Assert.That((Vector3)Field(sailing, "_position"), Is.EqualTo(position));
                Assert.That(sailing.ShipHealth, Is.EqualTo(health));
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
                Vector3 manualPosition = cameraManager.GetCameraTransform().Position;
                Assert.That((bool)Field(cameraManager, "_cameraFollowPlayer"), Is.False,
                    "Closing inventory must not release the temporary view before the boat's next Update.");
                cameraManager.LateUpdate(0);
                Assert.That(cameraManager.GetCameraTransform().Position, Is.EqualTo(manualPosition),
                    "LateUpdate can run before the next boat Update after an EventSystem menu-close callback.");
                sailing.Update(0);
                Assert.That(sailing.CanOpenMenu, Is.True);
                Call(sailing, "Stop");
                Assert.That(cameraManager.GetFieldOfView(), Is.EqualTo(originalFov).Within(.001f));
                Assert.That((bool)Field(cameraManager, "_cameraFollowPlayer"), Is.EqualTo(originalFollow));
            }
            finally
            {
                if (menuButton != null && clickProbe != null)
                    menuButton.Clicked -= clickProbe;
                Get<MainMenu>().HideMenu();
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingFeedbackCollectsOneUseChestsThroughTheirNativeFootprintWithoutPreconsumingThem()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            try
            {
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                yield return Wait(() => sailing.CanOpenMenu, "river ready");
                var scene = Get<Scene.SceneManager>().GetCurrentScene();
                var chests = scene.GetAllSceneObjects().Values.OfType<ChestObject>().Where(chest => chest.IsActivated).ToArray();
                Assert.That(chests, Is.Not.Empty);
                var attempts = chests.ToDictionary(chest => chest.ObjectInfo.Id, chest => chest.ObjectInfo.Times);
                Assert.That(attempts.Values.All(value => value == 1), Is.True, "The real river chests have a single use.");
                sailing.Update(1f / 60);
                Assert.That(chests.Select(chest => chest.ObjectInfo.Times), Is.EqualTo(chests.Select(chest => attempts[chest.ObjectInfo.Id])),
                    "An unrelated sailing step must not consume any distant chest.");
                Assert.That(chests.All(chest => chest.IsActivated && !chest.RewardCollected), Is.True);
                var selectedChest = chests.First();
                Assert.That(selectedChest.ObjectInfo.TileMapTriggerRect.IsEmpty, Is.True, "These real chest records have no rectangular trigger.");
                var inventory = Get<InventoryManager>();
                int item = selectedChest.ObjectInfo.Parameters[0];
                int before = inventory.GetQuantity(item);
                Vector3 position = SailingChestPosition(scene, selectedChest);
                typeof(SailingMiniGame).GetField("_position", Members).SetValue(sailing, position);
                typeof(SailingMiniGame).GetField("_speed", Members).SetValue(sailing, 0f);
                typeof(SailingMiniGame).GetField("_targetSpeed", Members).SetValue(sailing, 0f);
                Call(sailing, "UpdateCamera");
                sailing.Update(1f / 60);
                Assert.That(selectedChest.IsActivated, Is.False);
                Assert.That(sailing.CanOpenMenu, Is.True, "Picking up a chest must not interrupt sailing.");
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1));
                var actor = (GameObject)scene.GetActorGameEntity(0).NativeObject;
                Assert.That(actor.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.False);
                yield return null;
                Assert.That(actor.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.False);
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1));
                Assert.That(selectedChest.RewardCollected, Is.True);
                Assert.That(selectedChest.ObjectInfo.Times, Is.EqualTo(attempts[selectedChest.ObjectInfo.Id]),
                    "Boat collection records the reward without spending native Times.");
                selectedChest.CollectSmallChest();
                Assert.That(inventory.GetQuantity(item), Is.EqualTo(before + 1), "Repeated contact must not award the item twice.");
            }
            finally
            {
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        private static Vector3 SailingChestPosition(Scene.GameScene scene, ChestObject chest)
        {
            var tiles = scene.GetTilemap();
            var layer = tiles.GetLayer(0);
            var owners = Get<MinimapManager>().GetInteractionNavigationMap(scene);
            for (int y = 0; y < layer.Height; y++)
            {
                for (int x = 0; x < layer.Width; x++)
                {
                    if (owners.TryGetObjectOwnerId(0, x, y, out int owner) && owner == chest.ObjectInfo.Id)
                        return tiles.GetWorldPosition(new Vector2Int(x, y), 0) + Vector3.up * (58f / 20);
                }
            }
            throw new AssertionException("Missing river chest footprint.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingRiverMoneyChestAndDockingKeepTheBoatVisibleUntilSceneChange()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scenes = Get<Scene.SceneManager>();
            var story = Get<IUserVariableStore<ushort, int>>();
            int previous = story.Get(ScriptConstants.MainStoryVariableId);
            try
            {
                story.Set(ScriptConstants.MainStoryVariableId, 20800);
                sailing.Execute(new MiniGameStartSailingCommand(0, 1001));
                yield return Wait(() => sailing.CanOpenMenu, "river ready");
                Call(sailing, "LoadSegment", 1);
                yield return Wait(() => sailing.CanOpenMenu, "second river ready");
                var scene = scenes.GetCurrentScene();
                var chest = scene.GetAllSceneObjects().Values.OfType<ChestObject>()
                    .Single(c => c.IsActivated && c.ObjectInfo.Parameters[2] == 160);
                var inventory = Get<InventoryManager>();
                int before = inventory.GetTotalMoney();
                typeof(SailingMiniGame).GetField("_position", Members).SetValue(sailing, SailingChestPosition(scene, chest));
                Call(sailing, "Step", 0f);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before + 160));
                Assert.That(chest.IsActivated, Is.False);
                Assert.That(sailing.CanOpenMenu, Is.True);

                PositionAtSailingExit(sailing, scene);
                var boat = (GameObject)((IGameEntity)Field(sailing, "_ship")).NativeObject;
                sailing.Update(1f / 60);
                Assert.That(sailing.CanOpenMenu, Is.False);
                yield return null;
                Assert.That(boat != null && boat.GetComponentsInChildren<Renderer>().Any(r => r.enabled), Is.True,
                    "The boat must survive the first frame of the docking fade.");
                yield return Wait(() => scenes.GetCurrentScene() != scene, "river docking script");
                Assert.That(scenes.GetCurrentScene().GetSceneInfo().IsCity("q03"), Is.True);
                Assert.That(sailing.IsRunning, Is.False);
                Assert.That(Get<GamePlay.PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
            }
            finally
            {
                Call(sailing, "Stop");
                Call(Get<ScriptManager>(), "ClearScripts");
                story.Set(ScriptConstants.MainStoryVariableId, previous);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        private static void PositionAtSailingExit(SailingMiniGame sailing, Scene.GameScene scene)
        {
            var tiles = scene.GetTilemap();
            var layer = tiles.GetLayer(0);
            int exit = System.Array.FindIndex(layer.Tiles, t => t.FloorType == FloorType.Snow && t.DistanceToNearestObstacle > 2);
            Assert.That(exit, Is.GreaterThanOrEqualTo(0));
            Vector3 position = tiles.GetWorldPosition(new Vector2Int(exit % layer.Width, exit / layer.Width), 0) + Vector3.up * 2.9f;
            typeof(SailingMiniGame).GetField("_position", Members).SetValue(sailing, position);
            typeof(SailingMiniGame).GetField("_speed", Members).SetValue(sailing, 0f);
            typeof(SailingMiniGame).GetField("_targetSpeed", Members).SetValue(sailing, 0f);
            Call(sailing, "UpdateCamera");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingSeaLandingStaysCoveredUntilTheDockCameraIsReady() =>
            SailingSeaLanding(false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingSeaLandingReachesThePierAfterALongLoadingFrame() =>
            SailingSeaLanding(true);

        private static IEnumerator SailingSeaLanding(bool stallAfterLoad)
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scenes = Get<Scene.SceneManager>();
            var story = Get<IUserVariableStore<ushort, int>>();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var curtain = (UnityEngine.UIElements.VisualElement)Field(camera, "_curtainImage");
            float previousDelta = Time.captureDeltaTime;
            int previous = story.Get(ScriptConstants.MainStoryVariableId);
            try
            {
                story.Set(ScriptConstants.MainStoryVariableId, 21100);
                camera.Execute(new CameraFollowPlayerCommand(0));
                sailing.Execute(new MiniGameStartSailingCommand(1, 1001));
                yield return Wait(() => sailing.CanOpenMenu, "sea ready");
                Call(sailing, "LoadSegment", 4);
                yield return Wait(() => sailing.CanOpenMenu, "final sea segment ready");
                var scene = scenes.GetCurrentScene();
                Time.captureDeltaTime = 1f / 64;
                PositionAtSailingExit(sailing, scene);
                Vector3 seaCamera = camera.GetCameraTransform().Position;
                sailing.Update(1f / 60);
                yield return Wait(() => scenes.GetCurrentScene() != scene, "sea docking script");
                Assert.That(scenes.GetCurrentScene().GetSceneInfo().Is("m06", "1"), Is.True);
                Assert.That(curtain.style.backgroundColor.value.a, Is.EqualTo(1f), "Hide the old sea view from the first frame in Penglai.");
                var boat = scenes.GetCurrentScene().GetSceneObject(10);
                var dock = Get<Data.GameResourceProvider>().GetGameResourceFile<Core.DataReader.Scn.ScnFile>(
                    FileConstants.GetScnFileVirtualPath("m06", "1")).ObjectInfos.Single(info => info.Id == 10);
                if (stallAfterLoad)
                {
                    // The first frame after loading can consume the entire 0.2 s wait in script 1601.
                    Time.captureDeltaTime = .25f;
                    yield return null;
                    Assert.That(Time.deltaTime, Is.GreaterThanOrEqualTo(.2f));
                    Time.captureDeltaTime = 1f / 64;
                }
                yield return Wait(() => curtain.style.backgroundColor.value.a < 1f, "Penglai fade-in");
                Assert.That(Vector3.Distance(camera.GetCameraTransform().Position, seaCamera), Is.GreaterThan(1f));
                yield return Wait(() => curtain.style.backgroundColor.value.a == 0f, "visible dock");
                Assert.That(boat.HasPendingScriptMovement, Is.True);
                yield return Wait(() => !boat.HasPendingScriptMovement, "boat reaches the pier");
                Assert.That(boat.ObjectInfo.GameBoxPosition.X, Is.EqualTo(dock.GameBoxPosition.X).Within(.01f));
            }
            finally
            {
                Time.captureDeltaTime = previousDelta;
                Call(sailing, "Stop");
                Call(Get<ScriptManager>(), "ClearScripts");
                story.Set(ScriptConstants.MainStoryVariableId, previous);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator SailingContactStartsNormalCombatAndResumesAtTheSamePosition()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var manager = Get<BattleManager>();
            var coordinator = Get<BattleCoordinator>();
            var settings = Get<GameSettings>();
            var progress = Get<PlayerProgressManager>();
            var saved = progress.CaptureProgress();
            var battleProgress = manager.Progress.Capture();
            var inventory = Get<InventoryManager>();
            var items = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            bool combat = settings.IsTurnBasedCombatEnabled;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                progress.Execute(new PlayerSetProgressCommand(0, 80, 0));
                Pal3.Instance.Execute(new ActorSetAttributeToFullCommand(0, (int)ActorAttributeType.Hp));
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                yield return Wait(() => sailing.CanOpenMenu, "river ready");
                var scene = Get<Scene.SceneManager>().GetCurrentScene();
                var enemy = scene.GetAllActors().Values.First(e => e.Info.Type == ActorType.CombatNpc && e.IsActive);
                var target = scene.GetActorGameEntity(enemy.Id);
                var player = scene.GetActorGameEntity(0);
                var actor = (GameObject)player.NativeObject;
                float halfLength = ((Vector3)Field(sailing, "_shipSize")).z / 2;
                Vector3 position = target.Transform.Position - Vector3.forward * halfLength;
                position.y = ((Vector3)Field(sailing, "_position")).y;
                typeof(SailingMiniGame).GetField("_position", Members).SetValue(sailing, position);
                typeof(SailingMiniGame).GetField("_hp", Members).SetValue(sailing, 730);
                Call(sailing, "UpdateCamera");
                player.Transform.Rotation = target.Transform.Rotation = Quaternion.identity;
                coordinator.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, 0));
                Assert.That(coordinator.HasActiveBattle, Is.False, "Field collisions must not bypass the ship test.");
                sailing.Update(1f / 60);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Combat));
                var context = (BattleContext)Field(coordinator, "_activeBattle");
                Assert.That(context.MazeActorId, Is.EqualTo(enemy.Id));
                Assert.That(context.MeetType, Is.EqualTo(MeetType.RunningIntoEachOther));
                Assert.That(context.IsScriptTriggeredBattle, Is.False);
                Vector3 contact = (Vector3)Field(sailing, "_position");
                var session = manager.Session;
                session.SetAutomatic(global::Pal3.Battle.BattleSide.Ally, true);
                for (int frame = 0; frame < 1200 && coordinator.HasActiveBattle; frame++)
                {
                    Assert.That(manager.ShowingGameOver, Is.False);
                    if (manager.Results != null)
                        manager.SkipResultStep();
                    manager.Update(.25f);
                    if (frame % 4 == 0 && coordinator.HasActiveBattle)
                        yield return null;
                }
                Assert.That(coordinator.HasActiveBattle, Is.False);
                Assert.That(session.Result.Winner, Is.EqualTo(global::Pal3.Battle.BattleSide.Ally));
                Assert.That(enemy.IsActive, Is.False);
                Assert.That(sailing.CanOpenMenu, Is.True);
                Assert.That(sailing.Segment, Is.Zero);
                Assert.That(sailing.ShipHealth, Is.EqualTo(730));
                Assert.That((Vector3)Field(sailing, "_position"), Is.EqualTo(contact));
                sailing.Update(1f / 60);
                Assert.That(((Vector3)Field(sailing, "_position")).z, Is.GreaterThan(contact.z));
                yield return null;
                Assert.That(actor.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.False);
                Assert.That(coordinator.HasActiveBattle, Is.False);
            }
            finally
            {
                if (coordinator.HasActiveBattle)
                    Call(coordinator, "CancelActiveBattle", true, false);
                Call(sailing, "Stop");
                Call(Get<ScriptManager>(), "ClearScripts");
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                progress.RestoreProgress(saved);
                manager.Progress.Restore(battleProgress);
                inventory.RestoreInventory(money, items);
                settings.IsTurnBasedCombatEnabled = combat;
            }
        }
    }
}
#endif
