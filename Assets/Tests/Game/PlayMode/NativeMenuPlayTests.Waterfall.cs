// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Dev;
    using NUnit.Framework;
    using Rendering.Water;
    using Scene;
    using Script;
    using Settings;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator WaterfallRestoresTheAnimatedSceneMaterialsWhenDisabled()
        {
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            bool previous = settings.ToonWaterReflection;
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
                WaterLook look = scene.WaterStyle.ForSurface(WaterMaterialStyle.DefaultPalette, 0);
                foreach (MeshRenderer fall in falls)
                {
                    Assert.That(fall.sharedMaterial.GetColor("_Water"), Is.EqualTo(look.Water));
                    Assert.That(fall.sharedMaterial.GetColor("_Sky"), Is.EqualTo(look.Sky));
                    Assert.That(fall.GetComponent<MeshFilter>().sharedMesh.uv2, Is.Not.Empty);
                }
                settings.ToonWaterReflection = false;
                var original = falls.Select(renderer => renderer.sharedMaterials).ToArray();
                Assert.That(falls.All(renderer => renderer.GetComponent<MeshFilter>().sharedMesh.uv2.Length == 0), Is.True);
                Assert.That(original.All(passes => passes.Length == 2 && passes.All(m => m.shader.name != "Pal3/Waterfall")), Is.True);
                settings.ToonWaterReflection = true;
                Assert.That(falls.All(renderer => renderer.sharedMaterial.shader.name == "Pal3/Waterfall"), Is.True);
                settings.ToonWaterReflection = false;
                for (int i = 0; i < falls.Length; i++)
                    Assert.That(falls[i].sharedMaterials, Is.EqualTo(original[i]));
            }
            finally
            {
                settings.ToonWaterReflection = previous;
            }
        }
    }
}
#endif
