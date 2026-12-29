// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using UI.Field;
    using System.Collections;
    using System.Linq;
    using Actor.Controllers;
    using Engine.Core.Abstraction;
    using GameSystems.Minimap;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class MapPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator RevealedUpperVoidMatchesRestoredMapInActualLayeredMazes()
        {
            yield return BootAndEnter();
            var map = Get<MinimapManager>();
            var native = (MinimapView)Field(map, "_view");
            var restoreSize = SetRenderSize(new Vector2Int(1440, 1080));
            try
            {
                yield return WaitForRenderSize(new Vector2Int(1440, 1080));
                foreach (var sample in new[] { ("m03", new Vector2Int(212, 261)), ("m11", new Vector2Int(202, 216)) })
                {
                    string room = sample.Item1 == "m03" ? "1" : "4";
                    var scene = SceneStorageLoad(sample.Item1, room);
                    IsolateCameraResumeFieldSampling(scene);
                    Assert.That(scene.GetTilemap().GetLayerCount(), Is.EqualTo(2));
                    var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
                    movement.PortalToPosition(scene.GetTilemap().GetWorldPosition(sample.Item2, 0), 0, false);
                    map.Restore(null);
                    if (!native.Expanded)
                        map.ToggleExpanded();
                    var camera = Get<global::Pal3.Game.Camera.CameraManager>();
                    camera.ReturnToPlayer();
                    camera.SynchronizeAfterGameplayResume();
                    yield return camera.FadeForRest(true, out _);
                    map.LateUpdate(MinimapView.OpeningDuration);
                    var live = (Texture2D)((ITexture2D[])Field(map, "_miniMapTextures"))[1].NativeObject;
                    Color32[] livePixels = live.GetPixels32();
                    MinimapExplorationState snapshot = map.Capture();
                    yield return CaptureMinimap(map, $"F49-upper-void-live-{sample.Item1}-{room}");
                    map.Restore(snapshot);
                    yield return null;
                    map.LateUpdate(0f);
                    var restored = (Texture2D)((ITexture2D[])Field(map, "_miniMapTextures"))[1].NativeObject;
                    Color32[] restoredPixels = restored.GetPixels32();
                    yield return CaptureMinimap(map, $"F49-upper-void-restored-{sample.Item1}-{room}");
                    int different = livePixels.Where((pixel, i) => !pixel.Equals(restoredPixels[i])).Count();
                    TestContext.WriteLine($"Upper void {sample.Item1}/{room}: changed pixels after restoring same exploration={different}");
                    Assert.That(different, Is.Zero, "Restoring a static layered maze must preserve its upper-layer exploration shading.");
                    CollectionAssert.AreEqual(snapshot.Layers[1].Bits, map.Capture().Layers[1].Bits);
                }
            }
            finally
            {
                restoreSize();
            }
        }
    }
}
#endif
