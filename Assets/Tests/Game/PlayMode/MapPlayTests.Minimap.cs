// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using UI.Field;
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using Core.Contract.Enums;
    using GameSystems.Minimap;
    using GameSystems.Team;
    using Data;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MapPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapRetainsExplorationAcrossTownsAndOtherMazes()
        {
            yield return BootAndEnter();
            var map = Get<MinimapManager>();
            map.Execute(new ResetGameStateCommand());
            var scene = SceneStorageLoad("m03", "1");
            var layer = scene.GetTilemap().GetLayer(0);
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
            int first = System.Array.FindIndex(layer.Tiles, tile => tile.DistanceToNearestObstacle > 1);
            int x = first % layer.Width;
            int y = first / layer.Width;
            map.Execute(new PlayerActorTilePositionUpdatedNotification(x, y, 0, false));
            var before = map.Capture().Layers[0];
            int far = Enumerable.Range(0, layer.Tiles.Length).Last(index =>
                layer.Tiles[index].DistanceToNearestObstacle > 1 && !before.IsRevealed(index % layer.Width, index / layer.Width));
            int farX = far % layer.Width;
            int farY = far / layer.Width;
            int unexplored = Enumerable.Range(0, layer.Tiles.Length).First(index =>
                layer.Tiles[index].DistanceToNearestObstacle > 1 && !before.IsRevealed(index % layer.Width, index / layer.Width) &&
                (Mathf.Abs(index % layer.Width - farX) > 32 || Mathf.Abs(index / layer.Width - farY) > 32));
            int nextX = unexplored % layer.Width;
            int nextY = unexplored / layer.Width;
            map.Execute(new PlayerActorTilePositionUpdatedNotification(farX, farY, 0, false));

#if PAL3
            SceneStorageLoad("q01", "b");
#elif PAL3A
            SceneStorageLoad("q03", "q03");
#endif
            SceneStorageLoad("m03", "1");
            var returned = map.Capture().Layers[0];
            Assert.That(returned.IsRevealed(farX, farY), Is.True, "Walking away from the entrance must survive a trip to town.");
            Assert.That(returned.IsRevealed(nextX, nextY), Is.False, "Returning via town must not build the entire maze.");
            map.Execute(new PlayerActorTilePositionUpdatedNotification(nextX, nextY, 0, false));
            Assert.That(map.Capture().Layers[0].IsRevealed(nextX, nextY), Is.True, "Walking must still clear the fog.");
            var explored = map.Capture().Layers[0];
            SceneStorageLoad("m02", "1");
            SceneStorageLoad("m03", "1");
            CollectionAssert.AreEqual(explored.Bits, map.Capture().Layers[0].Bits,
                "Visiting a different maze must preserve the original footprints.");
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapSingleLayerMazePreservesBothEarlierLayers()
        {
            yield return BootAndEnter();
            var map = Get<MinimapManager>();
            map.Execute(new ResetGameStateCommand());
            SceneStorageLoad("m18", "3");
            var original = map.Capture();
            Assert.That(original.Layers.Count, Is.EqualTo(2));
            Assert.That(original.Layers[1].IsRevealed(0, 0), Is.False);
            SceneStorageLoad("m18", "4");
            Assert.That(map.Capture().Layers.Count, Is.EqualTo(1));
            SceneStorageLoad("m18", "3");
            var returned = map.Capture();
            Assert.That(returned.Layers[0].IsRevealed(0, 0), Is.False);
            Assert.That(returned.Layers[1].IsRevealed(0, 0), Is.False);
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapSlotWithOnlyVisitedScenesRebuildsTheActiveRoom()
        {
            yield return BootAndEnter();
            using var slotScope = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            snapshot.Minimap = new MinimapExplorationState { VisitedScenes = { "m03/1" } };
            Assert.That(slots.Write(99, snapshot, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "Visited-only slot load completes");

            var scene = Get<SceneManager>().GetCurrentScene();
            var map = Get<MinimapManager>();
            var restored = map.Capture();
            Assert.That(restored.CurrentScene, Is.EqualTo(MinimapExplorationState.SceneKey(snapshot.City, snapshot.Scene)));
            Assert.That(restored.VisitedScenes, Does.Contain("m03/1"));
            Assert.That(restored.Layers.Count, Is.EqualTo(scene.GetTilemap().GetLayerCount()));
#if PAL3A
            Assert.That(map.GetInteractionObjectMap(scene), Is.Not.Null);
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapIgnoresLatePostLoadFromTheRoomBeforeARedirect()
        {
            yield return BootAndEnter();
            var map = Get<MinimapManager>();
            var oldRoom = Get<SceneManager>().GetCurrentScene().GetSceneInfo();
            oldRoom.CityName = "m03";
            oldRoom.SceneName = "1";
            oldRoom.SceneType = SceneType.Maze;
            var textures = Field(map, "_miniMapTextures");
            Assert.That(textures, Is.Not.Null);
            map.Execute(new ScenePostLoadingNotification(oldRoom, 0));
            Assert.That(Field(map, "_miniMapTextures"), Is.SameAs(textures));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionMinimapImportsTheActualOriginalArchives()
        {
            yield return BootAndEnter();
            string data = Get<GameResourceProvider>().DataRoot;
#if PAL3
            string folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(data, "..", "..", "PAL3 Installation", "save"));
#elif PAL3A
            string folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(data, "..", "..", "others", "游戏存档", "PAL3A", "save"));
#endif
            if (!System.IO.Directory.Exists(folder))
                Assert.Ignore("Original local archives are required.");
            int maps = 0;
            foreach (string path in System.IO.Directory.GetFiles(folder, "*.arc"))
            {
#if PAL3A
                // Native slot 98 is an inheritance record, not a playable checkpoint.
                if (string.Equals(System.IO.Path.GetFileName(path), "pal3a98.arc", System.StringComparison.OrdinalIgnoreCase))
                    continue;
#endif
                GameSaveSnapshot save = OriginalSaveImporter.Read(System.IO.File.ReadAllBytes(path),
                    Get<GameResourceProvider>(), Get<PlayerProgressManager>());
                Assert.That((bool)Call(Get<SaveManager>(), "ValidateSnapshot", save), Is.True, path);
                Assert.That(save.NativeType17Semantics, Is.True, path);
                Assert.That(save.KeepSceneEntryObjectChanges, Is.True, path);
                Assert.That(save.Minimap.IsValid(), Is.True, path);
                Assert.That(save.Minimap.CurrentScene, Is.EqualTo(MinimapExplorationState.SceneKey(save.City, save.Scene)));
                Assert.That(save.Minimap.VisitedScenes.Count, Is.Positive);
                maps += save.Minimap.Layers.Count;
            }
            Assert.That(maps, Is.Positive, "At least one native maze save must contain a real exploration bitmap.");
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapRestoreProjectsLeaderPositionOntoEachOffsetGrid()
        {
            yield return BootAndEnter();
            var map = Get<MinimapManager>();
            foreach (var entry in new[]
            {
                ("m22", "3", 0, new Vector3(-38.8904724f, 0.00336694275f, -62.6662674f)),
                ("m11", "1", 1, new Vector3(-120.507568f, 15.3077545f, 59.75234f)),
            })
            {
                var (city, room, layer, position) = entry;
                GameScene scene = Get<SceneManager>().LoadScene(city, room);
                Call(Get<ScriptManager>(), "ClearScripts");
                Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, layer));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                scene.GetActorGameEntity(0).Transform.Position = position;
                var tilemap = scene.GetTilemap();
                int other = 1 - layer;
                var tile = tilemap.GetTilePosition(position, layer);
                var projected = tilemap.GetTilePosition(position, other);
                Assert.That(tilemap.GetTilePosition(tilemap.GetWorldPosition(tile, layer), other), Is.Not.EqualTo(projected));

                map.Restore(null);
                map.Execute(new PlayerActorTilePositionUpdatedNotification(tile.x, tile.y, layer, false));
                var actual = map.Capture().Layers.Single(item => item.Layer == other);
                var expected = new MinimapLayerExploration(other, actual.Width, actual.Height);
                expected.Reveal(projected.x, projected.y);
                Assert.That(actual.Bits, Is.EqualTo(expected.Bits), city);
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionMinimapRevealsSavesResumesAndTogglesWithoutBlockingMenus()
        {
            yield return BootAndEnter();
            var map = Get<MinimapManager>();
            map.Execute(new ResetGameStateCommand());
#if PAL3
            GameScene scene = Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            GameScene scene = Get<SceneManager>().LoadScene("m12", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            var tilemap = scene.GetTilemap();
            var layer = tilemap.GetLayer(0);
            Assert.That(scene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
            int first = System.Array.FindIndex(layer.Tiles, tile => tile.DistanceToNearestObstacle == 2);
            int tileX = first % layer.Width;
            int tileY = first / layer.Width;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tileX, tileY));
            map.Execute(new PlayerActorTilePositionUpdatedNotification(tileX, tileY, 0, false));
            int distant = Enumerable.Range(0, layer.Tiles.Length).First(index =>
                layer.Tiles[index].DistanceToNearestObstacle == 2 &&
                !map.Capture().Layers[0].IsRevealed(index % layer.Width, index / layer.Width) &&
                (Mathf.Abs(index % layer.Width - tileX) > 32 || Mathf.Abs(index / layer.Width - tileY) > 32));
            int farX = distant % layer.Width;
            int farY = distant / layer.Width;
            var state = map.Capture();
            Assert.That(state.Layers[0].IsRevealed(tileX, tileY), Is.True);
            Assert.That(state.Layers[0].IsRevealed(farX, farY), Is.False);
            var textures = (Engine.Core.Abstraction.ITexture2D[])Field(map, "_miniMapTextures");
            var texture = (Texture2D)textures[0].NativeObject;
            Assert.That(texture.width, Is.EqualTo(256));
            Assert.That(texture.height, Is.EqualTo(256));
            Assert.That(texture.GetPixels32().Count(pixel => pixel.a > 0), Is.Positive);
            var hud = (UI.Field.FieldHud)Field(map, "_hud");
            var images = (System.Collections.Generic.List<UnityEngine.UIElements.Image>)Field(hud, "_layers");
            Assert.That(images.Count, Is.EqualTo(2));
            Assert.That(images.All(image => image.pickingMode == UnityEngine.UIElements.PickingMode.Ignore), Is.True);
            var native = (MinimapView)Field(map, "_view");
            if (native.Expanded)
                map.ToggleExpanded();
            Assert.That(native.Expanded, Is.False);
            map.LateUpdate(MinimapView.OpeningDuration);
            Assert.That(native.DrawMap, Is.False);
            map.ToggleExpanded();
            map.LateUpdate(MinimapView.OpeningDuration);
            Assert.That(native.DrawMap, Is.True);
            Assert.That(images[1].style.opacity.value, Is.EqualTo(200f / 255f).Within(.0001f));
            map.ToggleExpanded();
            map.LateUpdate(MinimapView.OpeningDuration);
            Assert.That(native.DrawMap, Is.False);
            map.ToggleExpanded();
            map.LateUpdate(MinimapView.OpeningDuration);
            Assert.That(native.Probe.Enabled, Is.True);
            Get<GameStateManager>().TryGoToState(GameState.UI);
            Assert.That(native.Probe.Enabled, Is.False);
            map.Execute(new ResetGameStateCommand());
            map.Restore(state);
#if PAL3
            Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            Get<SceneManager>().LoadScene("m12", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Assert.That(map.Capture().Layers[0].IsRevealed(tileX, tileY), Is.True);
            Assert.That(map.Capture().Layers[0].IsRevealed(farX, farY), Is.False);
            // FinishRestore reapplies progression after entry scripts. Renderers must bind
            // to that replacement state, so subsequent walking also reaches the next save.
            map.Restore(state);
            map.Execute(new PlayerActorTilePositionUpdatedNotification(farX, farY, 0, false));
            Assert.That(map.Capture().Layers[0].IsRevealed(farX, farY), Is.True);
            map.Restore(state);
            Assert.That(map.Capture().Layers[0].IsRevealed(farX, farY), Is.False);
            map.Execute(new SceneLeavingCurrentSceneNotification());
#if PAL3
            Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            Get<SceneManager>().LoadScene("m12", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Assert.That(map.Capture().Layers[0].IsRevealed(farX, farY), Is.False, "Reloading the same maze reuses the cached map.");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return null;
            map.LateUpdate(MinimapView.OpeningDuration);
            Color32[] expanded = null, collapsed = null;
            yield return CaptureMinimap(map, "SceneCompletion-minimap", pixels => expanded = pixels);
            map.ToggleExpanded();
            map.LateUpdate(MinimapView.OpeningDuration);
            yield return CaptureMinimap(map, "SceneCompletion-minimap-collapsed", pixels => collapsed = pixels);
            Assert.That(expanded.Where((pixel, index) => !pixel.Equals(collapsed[index])).Count(), Is.GreaterThan(100),
                "The real HUD must render the map and its collapse state on the GPU.");
            map.ToggleExpanded();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionCompassProjectsWorldNorthForEveryCameraHeading()
        {
            yield return BootAndEnter();
#if PAL3
            SceneStorageLoad("m09", "1");
#elif PAL3A
            SceneStorageLoad("m12", "1");
#endif
            var map = Get<MinimapManager>();
            var hud = Get<UI.TouchControlUIManager>().Hud;
            var dial = (UnityEngine.UIElements.VisualElement)Field(hud, "_dial");
            var cameraManager = Get<global::Pal3.Game.Camera.CameraManager>();
            var camera = (UnityEngine.Camera)Field(cameraManager, "_camera");
            cameraManager.Execute(new CameraPushStateCommand());
            try
            {
                foreach (float nativeYaw in new[] { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f })
                {
                    cameraManager.Execute(new CameraSetYawCommand(nativeYaw * Mathf.Deg2Rad));
                    map.LateUpdate(0f);
                    Vector3 groundForward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up).normalized;
                    Vector3 groundRight = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
                    Vector3 worldNorth = Vector3.back;
                    Vector2 expected = new Vector2(Vector3.Dot(worldNorth, groundRight), Vector3.Dot(worldNorth, groundForward)).normalized;
                    float angle = dial.style.rotate.value.angle.value * Mathf.Deg2Rad;
                    Vector2 actual = new(Mathf.Sin(angle), Mathf.Cos(angle));
                    Assert.That(Vector2.Dot(actual, expected), Is.GreaterThan(.98f),
                        $"The real camera's ground-plane north projection must match the loaded north glyph (native yaw {nativeYaw}).");
                }
            }
            finally
            {
                cameraManager.Execute(new CameraPopStateCommand());
                map.LateUpdate(0f);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MouseResetDoesNotToggleMinimap() => ResetMinimapPress(false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MouseResetBeforePointerDispatchDoesNotToggleMinimap() => ResetMinimapPress(true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapProbeCannotKeepAPressWhileHidden() => ResetMinimapPress(false, hide: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapProbeDropsPressAcrossDebug() => ResetMinimapPress(false, debug: true);

        private IEnumerator ResetMinimapPress(bool sameFrame, bool hide = false, bool debug = false)
        {
            yield return BootAndEnter();
            var mouse = _activeFieldInput.AddDevice<Mouse>();
            var map = Get<MinimapManager>();
#if PAL3
            Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            Get<SceneManager>().LoadScene("m12", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            var native = (MinimapView)Field(map, "_view");
            map.LateUpdate(MinimapView.OpeningDuration);
            yield return null;
            Assert.That(native.Probe.Enabled, Is.True);
            bool expanded = native.Expanded;
            Vector2 point = native.Probe.Bounds.center;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point }.WithButton(MouseButton.Left));
            if (sameFrame)
                InputSystem.Update();
            else
                yield return null;
            Assert.That(mouse.leftButton.isPressed, Is.True);
            if (debug)
            {
                yield return CrossDebugOverlay();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            else if (hide)
            {
                Get<GameStateManager>().TryGoToState(GameState.UI);
                yield return null;
                Assert.That(native.Probe.Enabled, Is.False);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                yield return null;
                Assert.That(native.Probe.Enabled, Is.True);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            else
            {
                InputSystem.ResetDevice(mouse);
            }
            yield return null;
            Assert.That(native.Expanded, Is.EqualTo(expanded));
            yield return ActivatePoint(native.Probe.Bounds.center, "mouse");
            Assert.That(native.Expanded, Is.Not.EqualTo(expanded));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionMinimapOpensPausesAndHandlesAllInputs()
        {
            yield return BootAndEnter();
            Get<UI.MainMenu>().HideMenu();
            var map = Get<MinimapManager>();
            map.Execute(new ResetGameStateCommand());
#if PAL3
            Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            Get<SceneManager>().LoadScene("m12", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            var native = (MinimapView)Field(map, "_view");
            // A shared application preserves the HUD state across earlier scenarios.
            if (native.Expanded)
                map.ToggleExpanded();
            Assert.That(native.Expanded, Is.False);
            map.LateUpdate(MinimapView.OpeningDuration);
            map.ToggleExpanded();
            map.LateUpdate(MinimapView.OpeningDuration * .5f);
            Assert.That(native.OpeningProgress, Is.EqualTo(.5f).Within(.01f));
            float progress = native.OpeningProgress;
            Get<GameStateManager>().TryGoToState(GameState.UI);
            map.LateUpdate(1f);
            Assert.That(native.OpeningProgress, Is.EqualTo(progress));
            Assert.That(native.Probe.Enabled, Is.False);
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            map.LateUpdate(MinimapView.OpeningDuration);
            Assert.That(native.OpeningProgress, Is.EqualTo(1f));
            Assert.That(native.DrawMap, Is.True);
            var mouse = CreateTestDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            var keyboard = CreateTestDevice<Keyboard>();
            var pad = CreateTestDevice<Gamepad>();
            int clicks = 0;
            System.Action recordClick = () => clicks++;
            native.Probe.Clicked += recordClick;
            try
            {
                yield return null;
                yield return null;
                map.LateUpdate(0f);
                Assert.That(native.Probe.Enabled, Is.True);
                yield return ActivatePoint(native.Probe.Bounds.center, "mouse");
                Assert.That(native.Expanded, Is.False,
                    "Mouse clicks=" + clicks + ", state=" + Get<GameStateManager>().GetCurrentState() +
                    ", interactable=" + native.Probe.Enabled);
                yield return ActivatePoint(native.Probe.Bounds.center, "touch");
                Assert.That(native.Expanded, Is.True);
                var menu = Get<UI.MainMenu>();
                var states = Get<GameStateManager>();
                map.Execute(new PlayerActorTilePositionUpdatedNotification(1, 1, 0, false));
                yield return PressMapShortcut(keyboard, hold: true);
                Assert.That(native.Expanded, Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay), "Releasing a hold must not open the panorama.");

                yield return PressMapShortcut(keyboard);
                Assert.That(Field(menu, "_panorama"), Is.Not.Null);
                yield return PressMapShortcut(keyboard);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(native.Expanded, Is.False, "Viewing the panorama must leave the minimap collapsed.");

                yield return PressMapShortcut(pad, hold: true);
                Assert.That(native.Expanded, Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                yield return PressMapShortcut(pad);
                Assert.That(Field(menu, "_panorama"), Is.Not.Null);
                yield return PressMapShortcut(pad);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(native.Expanded, Is.True, "Viewing the panorama must leave the minimap expanded.");

                yield return PressMapShortcut(keyboard);
                Assert.That(Field(menu, "_panorama"), Is.Not.Null);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.M));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.M, Key.Escape));
                yield return null;
                yield return null;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(Field(menu, "_panorama"), Is.Null, "Releasing M after Escape must not reopen the panorama.");
                Assert.That(native.Expanded, Is.True);

                states.TryGoToState(GameState.UI);
                yield return PressMapShortcut(keyboard);
                Assert.That(Field(menu, "_panorama"), Is.Null);
                yield return PressMapShortcut(keyboard, hold: true);
                Assert.That(native.Expanded, Is.True, "A menu must not toggle the hidden HUD.");
                states.TryGoToState(GameState.Gameplay);
                Assert.That(native.Expanded, Is.True, "Expanded state survives temporary menu hiding.");
            }
            finally
            {
                native.Probe.Clicked -= recordClick;
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(touch);
                InputSystem.RemoveDevice(keyboard);
                InputSystem.RemoveDevice(pad);
            }
            // SceneMgr hides the whole compass indoors in both originals, while
            // retaining the same HUD object's expanded state for the next room.
#if PAL3
            GameScene indoor = Get<SceneManager>().LoadScene("q01", "1n01");
#elif PAL3A
            GameScene indoor = Get<SceneManager>().LoadScene("q01", "n01");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return null;
            Assert.That(indoor.GetSceneInfo().SceneType, Is.EqualTo(SceneType.InDoor));
            Assert.That(native.DrawMap, Is.False);
            Assert.That(native.Probe.Enabled, Is.False);
            Assert.That(native.Expanded, Is.True);
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionMinimapBuildsTheActualModelBoundsForEveryAuthoredMaze()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var files = Get<Core.FileSystem.ICpkFileSystem>();
            var modelType = typeof(NativeMinimapObjectMap).GetNestedType("ModelBounds", System.Reflection.BindingFlags.NonPublic);
            int mazes = 0;
            int requested = 0;
            int supported = 0;
            foreach (string path in files.Search(".scn").Where(path => path.EndsWith(".scn", System.StringComparison.OrdinalIgnoreCase)))
            {
                var scn = resources.GetGameResourceFile<Core.DataReader.Scn.ScnFile>(path);
                if (scn.SceneInfo.SceneType != SceneType.Maze)
                    continue;
                var nav = resources.GetGameResourceFile<Core.DataReader.Nav.NavFile>(
                    Core.Contract.Constants.FileConstants.GetNavFileVirtualPath(scn.SceneInfo.CityName, scn.SceneInfo.Model));
                object models = System.Activator.CreateInstance(modelType, resources, files, scn.SceneInfo);
                NativeMinimapObjectMap.NativeObb? Bounds(Core.DataReader.Scn.ScnObjectInfo info)
                {
                    requested++;
                    var box = (NativeMinimapObjectMap.NativeObb?)Call(models, "Get", info);
                    if (box.HasValue)
                    {
                        supported++;
                        Assert.That(float.IsFinite(box.Value.Size.x) && float.IsFinite(box.Value.Size.y) &&
                            float.IsFinite(box.Value.Size.z), Is.True, path + ": " + info.Id);
                        Assert.That(box.Value.Size.x >= 0 && box.Value.Size.y >= 0 && box.Value.Size.z >= 0, Is.True,
                            path + ": " + info.Id);
                    }
                    return box;
                }
                var ownerMap = new NativeMinimapObjectMap(scn.SceneInfo, nav.Layers, scn.ObjectInfos, index =>
                {
                    var info = scn.ObjectInfos[index];
                    return new NativeMinimapObjectMap.ObjectSnapshot(info, info.InitActive != 0,
                        new Vector3(info.GameBoxPosition.X, info.GameBoxPosition.Y, info.GameBoxPosition.Z),
                        NativeMinimapObjectMap.NativeRotation(info));
                }, Bounds, info => (NativeMinimapObjectMap.NativeObb?)Call(models, "GetSubObject", info));
                Assert.That(ownerMap.UnsupportedObjectIds, scn.SceneInfo.Is("m02", "1")
                    ? Is.EquivalentTo(new[] { 26 }) : Is.Empty, path);
                mazes++;
                if (mazes % 10 == 0)
                    yield return null;
            }
            Assert.That(mazes, Is.EqualTo(90));
            Assert.That(requested, Is.EqualTo(919));
            Assert.That(supported, Is.EqualTo(918), "Only the known unnamed inactive native record has no defined bounds.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionMinimapRoadCounterSurvivesRestoreAndRejectsConcurrentInteractions()
        {
            yield return BootAndEnter();
            GameScene scene = Get<SceneManager>().LoadScene("m06", "2");
            Call(Get<ScriptManager>(), "ClearScripts");
            var road = scene.GetAllSceneObjects().Values.OfType<Scene.SceneObjects.RoadElevatorOrBlockerObject>()
                .First(item => item.IsActivated && item.ObjectInfo.Times != 0);
            int before = road.InteractionCount;
            var context = new Scene.SceneObjects.InteractionContext
            {
                CurrentScene = scene,
                InitObjectId = road.ObjectInfo.Id,
                PlayerActorGameEntity = scene.GetActorGameEntity(0),
            };
            IEnumerator first = road.InteractAsync(context);
            try
            {
                Assert.That(first.MoveNext(), Is.False,
                    "Native touch2 enqueues a scene action without yielding a visual interaction waiter.");
                Assert.That(road.InteractionCount, Is.EqualTo(before + 1));
                Assert.That(road.InteractionState, Is.EqualTo(1));
                Assert.That(road.HasNativeRoadActions, Is.True);
                Assert.That(road.InteractAsync(context).MoveNext(), Is.False);
                Assert.That(road.InteractionCount, Is.EqualTo(before + 1));
            }
            finally
            {
                (first as System.IDisposable)?.Dispose();
            }
            Assert.That(road.HasNativeRoadActions, Is.True,
                "Disposing the completed coroutine cannot cancel the separately owned native action.");
            var states = Get<SceneStateManager>();
            var world = states.GetSceneObjectStateOverrides().Select(entry => new SavedSceneObject
            {
                City = entry.Key.cityName,
                Scene = entry.Key.sceneName,
                Id = entry.Key.objectId,
                State = entry.Value.Copy(),
            }).ToArray();
            world = Newtonsoft.Json.JsonConvert.DeserializeObject<SavedSceneObject[]>(
                Newtonsoft.Json.JsonConvert.SerializeObject(world));
            states.RestoreOverrides(world);
            scene = Get<SceneManager>().LoadScene("m06", "2");
            Call(Get<ScriptManager>(), "ClearScripts");
            var restored = (Scene.SceneObjects.RoadElevatorOrBlockerObject)scene.GetSceneObject(road.ObjectInfo.Id);
            Assert.That(restored.InteractionCount, Is.EqualTo(before + 1));
            Assert.That(restored.InteractionState, Is.EqualTo(1));
            Assert.That(restored.HasNativeRoadActions, Is.False,
                "Native records keep busy but do not serialize an action queue.");
            context.CurrentScene = scene;
            context.PlayerActorGameEntity = scene.GetActorGameEntity(0);
            byte times = restored.ObjectInfo.Times;
            var updatedInfo = restored.ObjectInfo;
            updatedInfo.Times = 0;
            restored.ObjectInfo = updatedInfo;
            Assert.That(restored.InteractAsync(context).MoveNext(), Is.False);
            Assert.That(restored.InteractionCount, Is.EqualTo(before + 1));
            var updatedInfo2 = restored.ObjectInfo;
            updatedInfo2.Times = times;
            restored.ObjectInfo = updatedInfo2;
        }
#endif

        private static Rect MapBounds(MinimapManager map)
        {
            var hud = (UI.Field.FieldHud)Field(map, "_hud");
            var rect = ((UnityEngine.UIElements.VisualElement)Field(hud, "_viewport")).worldBound;
            return new Rect(rect.x * hud.Unit, Screen.height - rect.yMax * hud.Unit, rect.width * hud.Unit, rect.height * hud.Unit);
        }

        private static IEnumerator CaptureMinimap(MinimapManager map, string name, System.Action<Color32[]> read = null)
        {
            var hud = (UI.Field.FieldHud)Field(map, "_hud");
            var panel = (UnityEngine.UIElements.PanelSettings)Field(hud, "_panel");
            var previous = panel.targetTexture;
            var target = RenderTexture.GetTemporary(Screen.width, Screen.height, 24, RenderTextureFormat.ARGB32);
            var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                panel.targetTexture = target;
                hud.Root.MarkDirtyRepaint();
                yield return null;
                yield return null;
                var active = RenderTexture.active;
                try
                {
                    RenderTexture.active = target;
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                }
                finally
                {
                    RenderTexture.active = active;
                }
                read?.Invoke(image.GetPixels32());
                string folder = System.Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
                if (!string.IsNullOrEmpty(folder))
                {
                    System.IO.Directory.CreateDirectory(folder);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, Constants.GameConstants.AppName + "-" + name + ".png"), image.EncodeToPNG());
                }
            }
            finally
            {
                panel.targetTexture = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(image);
            }
        }
    }
}
