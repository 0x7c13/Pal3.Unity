// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.Rendering.Universal;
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
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapRetainsTheLastMazeAcrossTownUntilAnotherMazeReplacesIt()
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
            SceneStorageLoad("m02", "1");
            SceneStorageLoad("m03", "1");
            Assert.That(map.Capture().Layers[0].IsRevealed(0, 0), Is.True, "A different maze replaced the cached map.");
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MinimapSingleLayerMazeOnlyReplacesTheLowerMap()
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
            Assert.That(returned.Layers[0].IsRevealed(0, 0), Is.True);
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
            var images = (Image[])Field(map, "_layerImages");
            Assert.That(images.Length, Is.EqualTo(2), "Both games use a real two-layer NAV fixture.");
            Assert.That(images.All(image => !image.raycastTarget), Is.True);
            var native = (NativeMinimapView)Field(map, "_view");
            if (native.Expanded)
                map.ToggleExpanded();
            Assert.That(native.Expanded, Is.False);
            Assert.That(images.All(image => !image.enabled), Is.True);
            map.ToggleExpanded();
            map.LateUpdate(NativeMinimapView.OpeningDuration);
            Assert.That(images.All(image => image.enabled), Is.True);
            Assert.That(images[0].color.a, Is.EqualTo(1f));
            Assert.That(images[1].color.a, Is.EqualTo(200f / 255f).Within(.0001f));
            map.ToggleExpanded();
            Assert.That(images.All(image => !image.enabled), Is.True, "Closing style 1 is immediate.");
            map.ToggleExpanded();
            map.LateUpdate(NativeMinimapView.OpeningDuration);
            var controls = (CanvasGroup)Field(map, "_toggleGroup");
            Assert.That(controls.blocksRaycasts, Is.True);
            Get<GameStateManager>().TryGoToState(GameState.UI);
            Assert.That(controls.blocksRaycasts, Is.False);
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
            map.LateUpdate(NativeMinimapView.OpeningDuration);
            Color32[] expanded = CaptureMinimap(map, "SceneCompletion-minimap");
            map.ToggleExpanded();
            Color32[] collapsed = CaptureMinimap(map, "SceneCompletion-minimap-collapsed");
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
            var native = (NativeMinimapView)Field(map, "_view");
            var compass = (Image)Field(native, "_compass");
            Sprite sprite = compass.sprite;
            Rect pixels = sprite.rect;
            Color32[] source = sprite.texture.GetPixels32();
            Vector2 glyphCenter = Vector2.zero;
            int glyphPixels = 0;
            for (int y = 0; y < (int)pixels.height; y++)
            {
                for (int x = 0; x < (int)pixels.width; x++)
                {
                    Color32 color = source[((int)pixels.y + y) * sprite.texture.width + (int)pixels.x + x];
                    if (color.r > 150 && color.g > 150 && color.b < 100 && color.a > 128)
                    {
                        glyphCenter += new Vector2(x + .5f, y + .5f);
                        glyphPixels++;
                    }
                }
            }
            Assert.That(glyphPixels, Is.GreaterThan(20), "Read the actual yellow north glyph from the loaded compass sprite.");
            glyphCenter /= glyphPixels;
            Assert.That(glyphCenter.y, Is.GreaterThan(pixels.height * .6f));
            Vector2 artworkNorth = (glyphCenter / pixels.size - compass.rectTransform.pivot) * compass.rectTransform.rect.size;
            Vector2[] vertices = sprite.vertices;
            int top = Enumerable.Range(0, vertices.Length).OrderByDescending(i => vertices[i].y).First();
            int bottom = Enumerable.Range(0, vertices.Length).OrderBy(i => vertices[i].y).First();
            Assert.That(sprite.uv[top].y, Is.GreaterThan(sprite.uv[bottom].y), "The sprite UVs preserve the glyph's vertical direction.");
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
                    Vector2 actual = compass.rectTransform.localRotation * (Vector3)artworkNorth.normalized;
                    // PAL3 artwork places the glyph about nine degrees off its integer rotation pivot.
                    // Preserve that native offset while rejecting the old 90/180-degree bearing errors.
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
        public IEnumerator FieldJoystickFollowsFirstFrameCrossingOntoCompass()
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            var map = Get<MinimapManager>();
#if PAL3
            Get<SceneManager>().LoadScene("m09", "1");
#elif PAL3A
            Get<SceneManager>().LoadScene("m12", "1");
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            var native = (NativeMinimapView)Field(map, "_view");
            map.LateUpdate(NativeMinimapView.OpeningDuration);
            yield return null;
            Assert.That(native.Probe.IsInteractable(), Is.True);
            bool expanded = native.Expanded;
            Vector2 point = MenuButtonCenter(native.Probe);
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            Assert.That(UI.PointerEventExtensions.HitAt(point), Is.SameAs(native.Probe.gameObject));
            var start = new Vector2(Screen.width * .25f, Screen.height * .4f);
            Assert.That(UI.PointerEventExtensions.HitAt(start), Is.SameAs(view.Joystick.gameObject));
            SendContact(touch, 1, start, UnityEngine.InputSystem.TouchPhase.Began);
            SendContact(touch, 1, point, UnityEngine.InputSystem.TouchPhase.Moved);
            yield return null;
            Assert.That(view.Joystick.HasCapture, Is.True);
            SendContact(touch, 1, start + Vector2.right * 36, UnityEngine.InputSystem.TouchPhase.Moved);
            yield return null;
            Assert.That(((InputControl<Vector2>)view.Joystick.control).ReadValue().x, Is.Positive);
            SendContact(touch, 1, point, UnityEngine.InputSystem.TouchPhase.Ended);
            yield return null;
            Assert.That(view.Joystick.HasCapture, Is.False);
            Assert.That(native.Expanded, Is.EqualTo(expanded));
        }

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
            var native = (NativeMinimapView)Field(map, "_view");
            map.LateUpdate(NativeMinimapView.OpeningDuration);
            yield return null;
            Assert.That(native.Probe.IsInteractable(), Is.True);
            bool expanded = native.Expanded;
            Vector2 point = MenuButtonCenter(native.Probe);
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
                Assert.That(native.Probe.IsInteractable(), Is.False);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                yield return null;
                Assert.That(native.Probe.IsInteractable(), Is.True);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            else
            {
                InputSystem.ResetDevice(mouse);
            }
            yield return null;
            Assert.That(native.Expanded, Is.EqualTo(expanded));
            yield return Activate(native.Probe, "mouse");
            Assert.That(native.Expanded, Is.Not.EqualTo(expanded));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SceneCompletionNativeMinimapUsesOriginalArtMotionHeadingsAndInput()
        {
            yield return BootAndEnter();
            Get<Dev.MainMenu>().HideMenu();
            var map = Get<MinimapManager>();
            map.Execute(new ResetGameStateCommand());
#if PAL3
            Get<SceneManager>().LoadScene("m09", "1");
            Vector2 nativeSize = new(182, 182);
            Vector2 viewportSize = new(172, 167);
            Vector2 compassSize = new(61, 61);
            Vector2 openingOrigin = new(36, 563);
            int framePixelSize = 32;
#elif PAL3A
            Get<SceneManager>().LoadScene("m12", "1");
            Vector2 nativeSize = new(220, 220);
            Vector2 viewportSize = new(190, 170);
            Vector2 compassSize = new(64, 74);
            Vector2 openingOrigin = new(11, 589);
            int framePixelSize = 64;
#endif
            Call(Get<ScriptManager>(), "ClearScripts");
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            var native = (NativeMinimapView)Field(map, "_view");
            var frame = (RectTransform)Field(native, "_frame");
            var compass = (Image)Field(native, "_compass");
            var role = (Image)Field(native, "_role");
            var parts = (Image[])Field(native, "_frameParts");
            var freshRoot = new GameObject("Fresh minimap QA", typeof(RectTransform), typeof(CanvasGroup));
            freshRoot.transform.SetParent(frame.GetComponentInParent<Canvas>().transform, false);
            var freshImage = new GameObject("Fresh minimap image", typeof(RectTransform), typeof(Image));
            freshImage.transform.SetParent(freshRoot.transform, false);
            try
            {
                using var fresh = new NativeMinimapView(Get<GameResourceProvider>(), freshRoot.GetComponent<CanvasGroup>(),
                    freshImage.GetComponent<Image>(), () => { });
                Assert.That(fresh.Expanded, Is.False, "A newly constructed application HUD starts collapsed.");
            }
            finally
            {
                Object.Destroy(freshRoot);
            }
            // A shared application preserves the HUD state across earlier scenarios.
            if (native.Expanded)
                map.ToggleExpanded();
            Assert.That(native.Expanded, Is.False);
            Assert.That(native.Probe.image.sprite.name, Does.Contain("probe0"));
            Assert.That(parts.Select(image => image.sprite.rect.width), Is.All.EqualTo(framePixelSize));
            Assert.That(compass.rectTransform.rect.size, Is.EqualTo(compassSize));
            Assert.That(role.rectTransform.rect.size, Is.EqualTo(new Vector2(14, 14)));
            Assert.That(frame.anchoredPosition, Is.EqualTo(openingOrigin), "The collapsed frame starts at its new upper-left corner.");
            Assert.That(native.Probe.image.rectTransform.localScale, Is.EqualTo(new Vector3(1, -1, 1)),
                "The expansion decoration points downward; the map itself is not mirrored.");
            map.ToggleExpanded();
            map.LateUpdate(NativeMinimapView.OpeningDuration * .5f);
            Assert.That(frame.rect.width, Is.EqualTo(nativeSize.x * .5f).Within(1f));
            Assert.That(frame.rect.height, Is.EqualTo(nativeSize.y * .5f).Within(1f));
            Assert.That(frame.anchoredPosition + Vector2.up * frame.rect.height, Is.EqualTo(openingOrigin));
            Assert.That(frame.anchoredPosition.y, Is.LessThan(openingOrigin.y));
            Assert.That(role.enabled, Is.False, "The original role appears after the frame has opened.");
            float progress = native.OpeningProgress;
            Get<GameStateManager>().TryGoToState(GameState.UI);
            map.LateUpdate(1f);
            Assert.That(native.OpeningProgress, Is.EqualTo(progress));
            Assert.That(native.Probe.IsInteractable(), Is.False);
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            map.LateUpdate(NativeMinimapView.OpeningDuration);
            Assert.That(frame.rect.size, Is.EqualTo(nativeSize));
            Assert.That(native.MapViewport.rect.size, Is.EqualTo(viewportSize));
            Assert.That(frame.anchoredPosition + Vector2.up * frame.rect.height, Is.EqualTo(openingOrigin),
                "Opening keeps the upper-left fixed and extends toward the lower-right.");
            Assert.That(frame.anchoredPosition.x + frame.rect.width, Is.EqualTo(openingOrigin.x + nativeSize.x));
            Assert.That(compass.rectTransform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(role.rectTransform.localScale, Is.EqualTo(Vector3.one));
            Assert.That(role.enabled, Is.True);
            native.Update(0f, true, 90f, 180f);
            Assert.That(Mathf.DeltaAngle(compass.rectTransform.localEulerAngles.z, -90f), Is.Zero.Within(.01f));
            Assert.That(Mathf.DeltaAngle(role.rectTransform.localEulerAngles.z, -180f), Is.Zero.Within(.01f));
            var layers = (Image[])Field(map, "_layerImages");
            Assert.That(layers.All(image => Quaternion.Angle(image.rectTransform.localRotation, Quaternion.identity) < .01f), Is.True,
                "The map stays north-up while compass and role rotate independently.");
            Assert.That(layers.All(image => image.rectTransform.localScale == Vector3.one), Is.True,
                "Terrain, text and world-coordinate presentation must not be reflected.");

            foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720),
                new Vector2Int(720, 1280), new Vector2Int(1920, 1080) })
            {
                var restore = SetRenderSize(size);
                try
                {
                    yield return null;
                    yield return null;
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size),
                        "Exercise the actual player render size, including in a windowless batch runner.");
                    map.LateUpdate(0f);
                    var corners = new Vector3[4];
                    frame.GetWorldCorners(corners);
                    Rect safe = Screen.safeArea;
                    if (Application.isBatchMode)
                        Assert.That(safe, Is.EqualTo(new Rect(0, 0, size.x, size.y)),
                            "Windowless QA must resize the display safe area as well as the render target.");
                    foreach (Vector3 corner in corners)
                    {
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(null, corner);
                        Assert.That(point.x, Is.InRange(safe.xMin - 1f, safe.xMax + 1f));
                        Assert.That(point.y, Is.InRange(safe.yMin - 1f, safe.yMax + 1f));
                    }
                    Vector2 mapCenter = RectTransformUtility.WorldToScreenPoint(null, (corners[0] + corners[2]) * .5f);
                    Assert.That(mapCenter.x, Is.LessThan(safe.center.x));
                    Assert.That(mapCenter.y, Is.GreaterThan(safe.center.y));
                    native.Probe.image.rectTransform.GetWorldCorners(corners);
                    foreach (Vector3 corner in corners)
                    {
                        Vector2 point = RectTransformUtility.WorldToScreenPoint(null, corner);
                        Assert.That(point.x, Is.InRange(safe.xMin - 1f, safe.xMax + 1f));
                        Assert.That(point.y, Is.InRange(safe.yMin - 1f, safe.yMax + 1f));
                    }
                    Color32[] expanded = CaptureMinimap(map, "NativeMinimap-" + size.x + "x" + size.y);
                    map.ToggleExpanded();
                    Color32[] collapsed = CaptureMinimap(map, "NativeMinimap-collapsed-" + size.x + "x" + size.y);
                    Assert.That(expanded.Where((pixel, index) => !pixel.Equals(collapsed[index])).Count(), Is.GreaterThan(100));
                    map.ToggleExpanded();
                    map.LateUpdate(NativeMinimapView.OpeningDuration);
                }
                finally
                {
                    restore();
                }
            }
            var mouse = CreateTestDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            var keyboard = CreateTestDevice<Keyboard>();
            var pad = CreateTestDevice<Gamepad>();
            int clicks = 0;
            UnityEngine.Events.UnityAction recordClick = () => clicks++;
            native.Probe.onClick.AddListener(recordClick);
            try
            {
                yield return null;
                yield return null;
                map.LateUpdate(0f);
                Assert.That(native.Probe.IsInteractable(), Is.True);
                yield return Activate(native.Probe, "mouse");
                Assert.That(native.Expanded, Is.False,
                    "Mouse clicks=" + clicks + ", state=" + Get<GameStateManager>().GetCurrentState() +
                    ", interactable=" + native.Probe.IsInteractable());
                yield return Activate(native.Probe, "touch");
                Assert.That(native.Expanded, Is.True);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.N));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.False);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.RightStick));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(native.Expanded, Is.True);
                Get<GameStateManager>().TryGoToState(GameState.UI);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.N));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(native.Expanded, Is.True, "A menu must not toggle the hidden HUD.");
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                Assert.That(native.Expanded, Is.True, "Expanded state survives temporary menu hiding.");
            }
            finally
            {
                native.Probe.onClick.RemoveListener(recordClick);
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
            var group = (CanvasGroup)Field(map, "_miniMapCanvasGroup");
            Assert.That(group.alpha, Is.Zero);
            Assert.That(group.blocksRaycasts, Is.False);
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

        private static Color32[] CaptureMinimap(MinimapManager map, string name)
        {
            // The menu capture helper renders only its own canvas. Include the separate
            // gameplay HUD canvas when checking the minimap in a batch-mode render target.
            Canvas canvas = ((CanvasGroup)Field(map, "_miniMapCanvasGroup")).GetComponentInParent<Canvas>();
            RenderMode mode = canvas.renderMode;
            Camera previous = canvas.worldCamera;
            float distance = canvas.planeDistance;
            Camera camera = Camera.main;
            int mask = camera.cullingMask;
            var cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
            bool postProcessing = cameraData != null && cameraData.renderPostProcessing;
            try
            {
                if (cameraData != null)
                    cameraData.renderPostProcessing = false;
                camera.cullingMask |= 1 << 5;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + .1f);
                Canvas.ForceUpdateCanvases();
                return CapturePixels(View(), name);
            }
            finally
            {
                if (cameraData != null)
                    cameraData.renderPostProcessing = postProcessing;
                camera.cullingMask = mask;
                canvas.renderMode = mode;
                canvas.worldCamera = previous;
                canvas.planeDistance = distance;
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
