// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Camera;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Dev;
    using Engine.Core.Abstraction;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using Scene;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator RestoredPartialMinimapRendersNewCloudStoneExplorationBeyondTheInitialSpriteBounds()
        {
            yield return BootAndEnter();
            Get<MainMenu>().HideMenu();
            GameScene scene = Get<SceneManager>().LoadScene("m25", "2");
            Call(Get<ScriptManager>(), "ClearScripts");
            IsolateCameraResumeFieldSampling(scene);
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Tilemap tiles = scene.GetTilemap();
            var layer = tiles.GetLayer(1);
            var actor = scene.GetActorGameEntity(0);
            var movement = actor.GetComponent<ActorMovementController>();
            var camera = Get<CameraManager>();
            var map = Get<MinimapManager>();
            var native = (NativeMinimapView)Field(map, "_view");
            // Walk down the middle of the causeway. Row 88 skirts blocked
            // tiles and cannot accommodate the player's collision radius.
            Vector3 origin = tiles.GetWorldPosition(new Vector2Int(211, 86), 1);
            Vector3 target = tiles.GetWorldPosition(new Vector2Int(303, 86), 1);
            movement.PortalToPosition(origin, 1, false);
            camera.ReturnToPlayer();
            camera.SynchronizeAfterGameplayResume();
            yield return camera.FadeForRest(fadeIn: true, out _);
            map.Restore(new MinimapExplorationState { CurrentScene = MinimapExplorationState.SceneKey("m25", "2") });
            map.LateUpdate(NativeMinimapView.OpeningDuration);
            MinimapExplorationState partial = map.Capture();
            Assert.That(partial.Layers[1].IsRevealed(211, 88), Is.True);
            Assert.That(partial.Layers[1].IsRevealed(305, 88), Is.False);
            int distant = Enumerable.Range(0, layer.Tiles.Length).First(index =>
                layer.Tiles[index].DistanceToNearestObstacle > 0 && Mathf.Abs(index / layer.Width - 88) > 40);
            Vector2Int unseen = new(distant % layer.Width, distant / layer.Width);
            float previousCaptureDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 900) })
                {
                    var restoreSize = SetRenderSize(size);
                    try
                    {
                        movement.PortalToPosition(origin, 1, false);
                        // Restore must create sprites from an already partly visible texture,
                        // rather than the empty-texture fallback used on a fresh scene entry.
                        map.Restore(partial);
                        if (!native.Expanded)
                            map.ToggleExpanded();
                        yield return null;
                        yield return null;
                        camera.SynchronizeAfterGameplayResume();
                        Vector3 previous = actor.Transform.Position;
                        int stationaryFrames = 0;
                        for (int frame = 0; frame < 800 && stationaryFrames < 5; frame++)
                        {
                            movement.MoveTowardsOnCurrentLayer(target, MovementMode.Walk, .12f, 1f);
                            yield return null;
                            stationaryFrames = actor.Transform.Position == previous ? stationaryFrames + 1 : 0;
                            previous = actor.Transform.Position;
                        }
                        Assert.That(movement.GetCurrentLayerIndex(), Is.EqualTo(1));
                        Assert.That(movement.GetTilePosition().x, Is.GreaterThanOrEqualTo(300),
                            "The real controller must walk beyond the initially revealed sprite area.");
                        Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                        map.LateUpdate(NativeMinimapView.OpeningDuration);
                        camera.SynchronizeAfterGameplayResume();
                        MinimapExplorationState explored = map.Capture();
                        Assert.That(explored.Layers[1].IsRevealed(305, 88), Is.True);
                        Assert.That(explored.Layers[1].IsRevealed(unseen.x, unseen.y), Is.False);
                        var texture = (Texture2D)((ITexture2D[])Field(map, "_miniMapTextures"))[1].NativeObject;
                        Assert.That(texture.GetPixel(253, 154).a, Is.GreaterThan(.5f),
                            "The already uploaded route pixels alone do not prove they are drawn by the Image.");
                        Color32[] visible = CaptureMinimap(map, "F12-restored-stone-route-" + size.x + "x" + size.y);
                        AssertNewRoutePixels(native, visible);
                        map.Restore(explored);
                        map.LateUpdate(NativeMinimapView.OpeningDuration);
                        CollectionAssert.AreEqual(explored.Layers[1].Bits, map.Capture().Layers[1].Bits);
                        Assert.That(map.Capture().Layers[1].IsRevealed(unseen.x, unseen.y), Is.False);
                        AssertNewRoutePixels(native, CaptureMinimap(map, "F12-reloaded-stone-route-" + size.x + "x" + size.y));
                    }
                    finally
                    {
                        restoreSize();
                    }
                    yield return null;
                    yield return null;
                }
            }
            finally
            {
                Time.captureDeltaTime = previousCaptureDelta;
            }
        }

        private static void AssertNewRoutePixels(NativeMinimapView native, Color32[] pixels)
        {
            var corners = new Vector3[4];
            native.MapViewport.GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            Vector2 center = (min + max) * .5f;
            Vector2 size = max - min;
            // Probe the new route just left of the centered player arrow. This excludes
            // the arrow itself and the old terrain left at the viewport's far edge.
            int orange = 0;
            for (int y = Mathf.Max(0, Mathf.CeilToInt(center.y - size.y * .04f)); y < Mathf.Min(Screen.height, center.y + size.y * .04f); y++)
                for (int x = Mathf.Max(0, Mathf.CeilToInt(center.x - size.x * .20f)); x < Mathf.Min(Screen.width, center.x - size.x * .05f); x++)
                {
                    Color32 value = pixels[y * Screen.width + x];
                    if (value.r > 90 && value.g is > 20 and < 150 && value.b < value.r / 2)
                        orange++;
                }
            Assert.That(orange, Is.GreaterThan(12),
                "Newly explored cloud stones must render on the GPU beyond the sprite's initial alpha bounds.");
        }
    }
}
#endif
