// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Data;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator NightInnMouseKeepsReadableExposedDetailInToonLighting()
        {
            yield return BootAndEnter();
            if (!Get<GameResourceProvider>().GetMaterialManager().UsesToonRendering)
                Assert.Ignore("This visual regression requires the Toon rendering profile.");
            var scene = SceneStorageLoad("q01", "xn02a");
            var mouse = scene.GetSceneObject(5);
            Assert.That(mouse.IsActivated, Is.True);
            Assert.That(mouse.ObjectInfo.Parameters[0], Is.EqualTo(6407));
            var mouseRenderers = mouse.GetGameEntity().GetComponentsInChildren<Renderer>();
            var camera = Camera.main;
            Vector3 position = camera.transform.position;
            Quaternion rotation = camera.transform.rotation;
            try
            {
                // Preserve the authored corner/flower-stand occlusion. A fixed
                // indoor view measures only the mouse pixels actually exposed.
                Vector3 center = mouse.GetRendererBounds().center + Vector3.up * 1.5f;
                camera.transform.position = center + Quaternion.Euler(0, 315, 0) * new Vector3(0, 12, 28);
                camera.transform.LookAt(center);
                var shown = ScreenEffectsPlayTests.CaptureCamera(camera, "night-inn-mouse-shown");
                foreach (var renderer in mouseRenderers)
                    renderer.enabled = false;
                var hidden = ScreenEffectsPlayTests.CaptureCamera(camera, "night-inn-mouse-hidden");
                var exposed = shown.Zip(hidden, (a, b) => (a, b)).Where(pair => !pair.a.Equals(pair.b)).ToArray();
                Assert.That(exposed.Length, Is.GreaterThan(250), "The authored stand must leave mouse detail exposed in this view.");
                double contrast = exposed.Average(pair => (System.Math.Abs(pair.a.r - pair.b.r) +
                    System.Math.Abs(pair.a.g - pair.b.g) + System.Math.Abs(pair.a.b - pair.b.b)) / 3d);
                Assert.That(contrast, Is.GreaterThan(12), "Exposed gray mouse detail must remain distinguishable from the night background.");
            }
            finally
            {
                foreach (var renderer in mouseRenderers)
                    if (renderer != null)
                        renderer.enabled = true;
                camera.transform.SetPositionAndRotation(position, rotation);
            }
        }
    }
}
#endif
