// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using State;
    using UnityEngine.UI;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator RestoredEarthVeinMinimapDrawsNewExplorationAfterWalkingAndReloading()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m04", "1");
            IsolateCameraResumeFieldSampling(scene);
            var map = Get<MinimapManager>();
            var native = (NativeMinimapView)Field(map, "_view");
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var tiles = scene.GetTilemap();
            Vector3 origin = tiles.GetWorldPosition(new Vector2Int(190, 10), 0);
            Vector3 target = tiles.GetWorldPosition(new Vector2Int(190, 90), 0);
            movement.PortalToPosition(origin, 0, false);
            map.Restore(null);
            map.LateUpdate(0f);
            MinimapExplorationState partial = map.Capture();
            Assert.That(partial.Layers[0].IsRevealed(190, 10), Is.True);
            Assert.That(partial.Layers[0].IsRevealed(190, 90), Is.False);
            if (!native.Expanded)
                map.ToggleExpanded();
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(true, out _);
            float previousDelta = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 900) })
                {
                    var restoreSize = SetRenderSize(size);
                    try
                    {
                        yield return WaitForRenderSize(size);
                        movement.PortalToPosition(origin, 0, false);
                        map.Restore(partial);
                        map.LateUpdate(NativeMinimapView.OpeningDuration);
                        for (int frame = 0; frame < 400 && movement.GetTilePosition().y < 89; frame++)
                        {
                            movement.MoveTowardsOnCurrentLayer(target, MovementMode.Walk, .18f, 1f);
                            yield return null;
                        }
                        Assert.That(movement.GetTilePosition().y, Is.GreaterThanOrEqualTo(89),
                            "Walk the actual purple earth-vein corridor beyond the initially revealed area.");
                        Assert.That(Get<global::Pal3.Game.Scene.SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                        Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                        camera.ReturnToPlayer();
                        camera.SynchronizeAfterGameplayResume();
                        map.LateUpdate(NativeMinimapView.OpeningDuration);
                        MinimapExplorationState explored = map.Capture();
                        Assert.That(explored.Layers[0].IsRevealed(190, 90), Is.True);
                        Assert.That(explored.Layers[0].IsRevealed(350, 400), Is.False);
                        var texture = (Texture2D)((ITexture2D[])Field(map, "_miniMapTextures"))[0].NativeObject;
                        // Native pixel (121, 208) samples newly explored corridor edge tile (184, 91), dist=2.
                        Assert.That(texture.GetPixel(121, 208).a, Is.GreaterThan(.5f),
                            "New corridor edge pixels must be uploaded independently of whether the sprite draws them.");
                        AssertEarthVeinTerrainPixels(map, native, $"F48-earth-vein-walked-{size.x}x{size.y}");
                        map.Restore(explored);
                        map.LateUpdate(NativeMinimapView.OpeningDuration);
                        CollectionAssert.AreEqual(explored.Layers[0].Bits, map.Capture().Layers[0].Bits);
                        AssertEarthVeinTerrainPixels(map, native, $"F48-earth-vein-reloaded-{size.x}x{size.y}");
                    }
                    finally
                    {
                        restoreSize();
                    }
                    yield return null;
                }
            }
            finally
            {
                Time.captureDeltaTime = previousDelta;
            }
        }

        private static void AssertEarthVeinTerrainPixels(MinimapManager map, NativeMinimapView native, string captureName)
        {
            Color32[] pixels = CaptureMinimap(map, captureName);
            var layers = (Image[])Field(map, "_layerImages");
            bool[] enabled = layers.Select(image => image.enabled).ToArray();
            Color32[] withoutTerrain;
            try
            {
                foreach (Image image in layers)
                    image.enabled = false;
                // Same-frame control keeps the 3D background, frame and role arrow unchanged.
                withoutTerrain = CaptureMinimap(map, "EarthVein-no-terrain-control");
            }
            finally
            {
                for (int i = 0; i < layers.Length; i++)
                    layers[i].enabled = enabled[i];
                Canvas.ForceUpdateCanvases();
            }
            var corners = new Vector3[4];
            native.MapViewport.GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            Vector2 center = (min + max) * .5f;
            Vector2 arrowInset = (max - min) * .08f;
            int orange = 0;
            for (int y = Mathf.Max(0, Mathf.CeilToInt(center.y - (max.y - min.y) * .25f)); y < Mathf.Min(Screen.height, center.y + (max.y - min.y) * .25f); y++)
            {
                for (int x = Mathf.Max(0, Mathf.CeilToInt(center.x - (max.x - min.x) * .25f)); x < Mathf.Min(Screen.width, center.x + (max.x - min.x) * .25f); x++)
                {
                    if (Mathf.Abs(x - center.x) < arrowInset.x && Mathf.Abs(y - center.y) < arrowInset.y)
                        continue;
                    Color32 pixel = pixels[x + y * Screen.width];
                    if (!pixel.Equals(withoutTerrain[x + y * Screen.width]) &&
                        pixel.r > 90 && pixel.g is > 20 and < 150 && pixel.b < pixel.r / 2)
                        orange++;
                }
            }
            Assert.That(orange, Is.GreaterThan(30),
                "New earth-vein terrain must reach the actual HUD GPU output, independently of the centered role arrow.");
        }
    }
}
#endif
