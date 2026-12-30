// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Engine.Services;
    using UI;
    using NUnit.Framework;
    using Rendering.Water;
    using Scene;
    using Script;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator WaterfallRestoresTheAnimatedSceneMaterialsWhenDisabled()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            var previous = settings.ToonWaterQuality;
            try
            {
                Get<MainMenu>().HideMenu();
                settings.ToonWaterReflection = true;
#if PAL3
                var scene = Get<SceneManager>().LoadScene("q11", "q11", saveCurrentScene: false);
#elif PAL3A
                var scene = Get<SceneManager>().LoadScene("q02", "q", saveCurrentScene: false);
#endif
                Call(Get<ScriptManager>(), "ClearScripts");
                MeshRenderer[] falls = scene.GetComponentsInChildren<MeshRenderer>()
                    .Where(renderer => renderer.sharedMaterial.shader.name == "Pal3/Waterfall").ToArray();
                Assert.That(falls, Is.Not.Empty);
                var originalFall = falls[0].sharedMaterial;
                settings.ToonWaterQuality = WaterQuality.Enhanced;
                Assert.That(falls[0].sharedMaterial, Is.SameAs(originalFall));
                settings.ToonWaterQuality = WaterQuality.RealtimeReflection;
                Assert.That(falls[0].sharedMaterial, Is.SameAs(originalFall));
                WaterLook look = scene.WaterStyle.ForSurface(WaterMaterialStyle.DefaultPalette, 0);
                foreach (MeshRenderer fall in falls)
                {
                    Assert.That(fall.sharedMaterial.GetColor("_Water"), Is.EqualTo(look.Water));
                    Assert.That(fall.sharedMaterial.GetColor("_Sky"), Is.EqualTo(look.Sky));
                    Assert.That(fall.GetComponent<MeshFilter>().sharedMesh.uv2, Is.Not.Empty);
                }
                // A material property would mask the shared unscaled clock on the map.
                Assert.That(falls[0].sharedMaterial.HasProperty("_Pal3WaterTime"), Is.False);
                var controller = Camera.main.GetComponent<WaterReflectionController>();
                controller.RefreshNow(forceImmediateSelection: true);
                var pool = scene.GetComponentsInChildren<MeshRenderer>().First(r =>
                    r.sharedMaterial.shader.name == "Pal3/ToonWaterReflection" &&
                    r.sharedMaterial.GetVector("_ImpactRect").z > 0f);
                var contact = pool.sharedMaterial.GetTexture("_ImpactMap");
                Assert.That(contact, Is.Not.Null);
#if PAL3A
                Assert.That(falls.SelectMany(fall => fall.GetComponent<MeshFilter>().sharedMesh.uv2)
                    .Select(range => Mathf.RoundToInt(range.x)).Distinct().Count(), Is.GreaterThanOrEqualTo(3),
                    "The short branch must splash in the intermediate basin.");
                Vector4 heights = pool.sharedMaterial.GetVector("_ImpactHeight");
                Vector4 scales = pool.sharedMaterial.GetVector("_ImpactScale");
                var levels = Enumerable.Range(0, 4).Where(i => scales[i] > 0f).Select(i => heights[i]).OrderBy(y => y).ToArray();
                Assert.That(levels, Is.EqualTo(new[] { -1.07f, 4.06f, 5.76f }).Within(0.02f),
                    "Overlapping basins must keep independent foam channels.");
#endif
                bool wasEnabled = controller.enabled;
                float speed = Time.timeScale;
                try
                {
                    controller.enabled = false;
                    Time.timeScale = 2f;
                    Shader.SetGlobalFloat("_Pal3WaterTime", -1f);
                    float now = (float)GameTimeProvider.Instance.UnscaledTimeSinceStartup;
                    yield return null;
                    Assert.That(Shader.GetGlobalFloat("_Pal3WaterTime"), Is.EqualTo(now));
                    Assert.That(contact == null, Is.True, "Disabling water should release the contact map.");
                }
                finally
                {
                    Time.timeScale = speed;
                    controller.enabled = wasEnabled;
                }

                settings.ToonWaterReflection = false;
                var original = falls.Select(renderer => renderer.sharedMaterials).ToArray();
                Assert.That(falls.All(renderer => renderer.GetComponent<MeshFilter>().sharedMesh.uv2.Length == 0), Is.True);
                Assert.That(original.All(passes => passes.Length == 2 && passes.All(m => m.shader.name != "Pal3/Waterfall")), Is.True);
                settings.ToonWaterReflection = true;
                Assert.That(falls.All(renderer => renderer.sharedMaterial.shader.name == "Pal3/Waterfall"), Is.True);
                controller.RefreshNow(forceImmediateSelection: true);
                Assert.That(pool.sharedMaterial.GetVector("_ImpactRect").z, Is.Positive);
                settings.ToonWaterReflection = false;
                for (int i = 0; i < falls.Length; i++)
                    Assert.That(falls[i].sharedMaterials, Is.EqualTo(original[i]));
            }
            finally
            {
                settings.ToonWaterQuality = previous;
            }
        }
    }
}
#endif
