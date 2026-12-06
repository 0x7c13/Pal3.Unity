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
    using Core.Contract.Enums;
    using Dev;
    using Engine.Core.Abstraction;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using GameSystems.Minimap;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UI;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Events;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.UI;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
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
            EventTrigger pointerProbe = null;
            UnityAction clickProbe = null;
            Button menuButton = null;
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
                sailing.Update(0);
                Assert.That(actor.GetComponentsInChildren<Renderer>(true).All(renderer => !renderer.enabled), Is.True,
                    "Scene reactivation must not draw JingTian over the river boat.");
                var boat = (GameObject)((IGameEntity)Field(sailing, "_ship")).NativeObject;
                Assert.That(boat.GetComponentsInChildren<Renderer>().Any(renderer => renderer.enabled), Is.True);
                Assert.That(boat.transform.forward.z, Is.LessThan(-.99f), "The POL retains its native 180-degree presentation rotation.");
                var controls = Get<TouchControlUIManager>();
                controls.Update();
                var view = (FieldControlView)Field(controls, "_view");
                Assert.That(view.MenuButton.interactable, Is.True);
                Assert.That(Get<GamePlay.PlayerActorManager>().IsPlayerActorControlEnabled(), Is.False,
                    "The menu entry must not release the boat's normal movement lock.");
                Assert.That(view.InteractionArea.gameObject.activeSelf, Is.False);
                // ClearScripts skips the scene-entry fade waiter; finish that real fade
                // before testing a visible menu target rather than clicking its black cover.
                yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
                yield return new WaitForEndOfFrame();
                string captures = System.Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
                if (!string.IsNullOrEmpty(captures))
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
                int downs = 0, ups = 0, clicks = 0, buttonClicks = 0;
                string MenuState()
                {
                    var module = EventSystem.current.GetComponent<InputSystemUIInputModule>();
                    var menu = Get<MainMenu>();
                    return $"frame={Time.frameCount} state={states.GetCurrentState()} running={sailing.IsRunning} ready={Field(sailing, "_ready")} " +
                        $"canMenu={sailing.CanOpenMenu} enabled={menuButton.interactable} focus={Application.isFocused}/{EventSystem.current.isFocused} " +
                        $"menuOpen={menu.IsOpen} init={menu.IsInInitView} service={menu.IsServiceMenuOpen} " +
                        $"pointAction={module.point?.action?.enabled} clickAction={module.leftClick?.action?.enabled} " +
                        $"touchPressed={UnityEngine.InputSystem.Touchscreen.current?.primaryTouch.press.isPressed}";
                }
                pointerProbe = menuButton.gameObject.AddComponent<EventTrigger>();
                void Probe(EventTriggerType phase, System.Action count)
                {
                    var entry = new EventTrigger.Entry { eventID = phase };
                    entry.callback.AddListener(data =>
                    {
                        count();
                        var pointer = (PointerEventData)data;
                        Debug.Log($"Sailing menu {phase} pointer={pointer.pointerId} point={pointer.position}: {MenuState()}");
                    });
                    pointerProbe.triggers.Add(entry);
                }
                Probe(EventTriggerType.PointerDown, () => downs++);
                Probe(EventTriggerType.PointerUp, () => ups++);
                Probe(EventTriggerType.PointerClick, () => clicks++);
                clickProbe = () =>
                {
                    buttonClicks++;
                    Debug.Log("Sailing menu Button.onClick: " + MenuState());
                };
                menuButton.onClick.AddListener(clickProbe);
                Assert.That(sailing.CanOpenMenu, Is.True, MenuState());
                Debug.Log("Sailing menu before first tap: " + MenuState());
                yield return Activate(menuButton, "touch");
                Debug.Log($"Sailing menu after first tap down={downs} up={ups} click={clicks} button={buttonClicks}: {MenuState()}");
                Assert.That(Get<MainMenu>().IsOpen, Is.True,
                    $"First tap must open inventory; down={downs} up={ups} click={clicks} button={buttonClicks}; {MenuState()}");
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
                    menuButton.onClick.RemoveListener(clickProbe);
                if (pointerProbe != null)
                    UnityEngine.Object.Destroy(pointerProbe);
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
                Call(scripts, "ClearScripts");
                sailing.Update(0);
                var scene = Get<Scene.SceneManager>().GetCurrentScene();
                var chests = scene.GetAllSceneObjects().Values.OfType<ChestObject>().Where(chest => chest.IsActivated).ToArray();
                Assert.That(chests, Is.Not.Empty);
                var attempts = chests.ToDictionary(chest => chest.ObjectInfo.Id, chest => chest.ObjectInfo.Times);
                Assert.That(attempts.Values.All(value => value == 1), Is.True, "The real river chests have a single use.");
                sailing.Update(1f / 60);
                Assert.That(chests.Select(chest => chest.ObjectInfo.Times), Is.EqualTo(chests.Select(chest => attempts[chest.ObjectInfo.Id])),
                    "An unrelated sailing step must not consume any distant chest.");
                var selectedChest = chests.First();
                Assert.That(selectedChest.ObjectInfo.TileMapTriggerRect.IsEmpty, Is.True, "These real chest records have no rectangular trigger.");
                var tiles = scene.GetTilemap();
                var layer = tiles.GetLayer(0);
                var owners = Get<MinimapManager>().GetInteractionNavigationMap(scene);
                Vector2Int? target = null;
                for (int y = 0; y < layer.Height && target == null; y++)
                    for (int x = 0; x < layer.Width; x++)
                        if (owners.TryGetObjectOwnerId(0, x, y, out int owner) && owner == selectedChest.ObjectInfo.Id)
                        {
                            target = new Vector2Int(x, y);
                            break;
                        }
                Assert.That(target.HasValue, Is.True, "The native object map must contain the rendered chest footprint.");
                var inventory = Get<InventoryManager>();
                int item = selectedChest.ObjectInfo.Parameters.Take(4).First(id => id != 0);
                int before = inventory.GetQuantity(item);
                Vector3 position = tiles.GetWorldPosition(target.Value, 0) + Vector3.up * (58f / 20);
                typeof(SailingMiniGame).GetField("_position", Members).SetValue(sailing, position);
                typeof(SailingMiniGame).GetField("_speed", Members).SetValue(sailing, 0f);
                typeof(SailingMiniGame).GetField("_targetSpeed", Members).SetValue(sailing, 0f);
                Call(sailing, "Step", 0f);
                yield return Wait(() => !selectedChest.IsActivated, "river chest reward animation");
                Assert.That(inventory.GetQuantity(item), Is.GreaterThan(before));
                Assert.That(selectedChest.ObjectInfo.Times, Is.Zero, "Only the actual collection consumes the chest once.");
            }
            finally
            {
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }
    }
}
#endif
