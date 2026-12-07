// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Data;
    using Effect;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator PersistentParticleResourcesSurviveDeferredSceneCacheTrim()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var scenes = Get<SceneManager>();
            Pal3.Instance.Execute(new EffectShowWaterMagicCommand(0));
#if PAL3A
            Pal3.Instance.Execute(new NanGongHuangDisableTransformEffectCommand());
#endif
            yield return null;
            try
            {
                // Scene leaving schedules this trim, then scene entry creates
                // persistent effects in the same frame, before the trim runs.
                resources.Effects.ClearPlayedEffects();
                var roots = new List<GameObject>();
#if PAL3
                Pal3.Instance.Execute(new EffectShowWaterMagicCommand(1));
                object water = Field(scenes.GetCurrentScene(), "_waterMagic");
                Assert.That(water, Is.Not.Null, "PAL3's shipped water particle must be created.");
                roots.Add((GameObject)Field(water, "Root"));
#elif PAL3A
                Pal3.Instance.Execute(new NanGongHuangEnableTransformEffectCommand());
                object aura = Field(Get<EffectManager>(), "_transformAura");
                Assert.That(aura, Is.Not.Null, "PAL3A's shipped transformation particle must be created.");
                roots.Add((GameObject)Field(aura, "Root"));
#endif
                var renderers = roots.SelectMany(root => root.GetComponentsInChildren<Renderer>(true)).ToArray();
                var materials = renderers.SelectMany(renderer => renderer.sharedMaterials).Where(material => material != null).Distinct().ToArray();
                var textures = materials.SelectMany(material => material.GetTexturePropertyNameIDs().Select(material.GetTexture))
                    .Where(texture => texture != null).Distinct().ToArray();
                Assert.That(materials, Is.Not.Empty);
                Assert.That(textures, Is.Not.Empty);
                yield return null;
                yield return null;
                Assert.That(roots.All(root => root != null), Is.True);
                Assert.That(materials.All(material => material != null), Is.True, "The scene cache must retain materials used by persistent effect owners.");
                Assert.That(textures.All(texture => texture != null), Is.True, "Persistent effect textures remain live after the deferred trim.");
                foreach (Renderer renderer in renderers)
                    Assert.That(renderer.sharedMaterials.All(material => material != null), Is.True);
            }
            finally
            {
                Pal3.Instance.Execute(new EffectShowWaterMagicCommand(0));
#if PAL3A
                Pal3.Instance.Execute(new NanGongHuangDisableTransformEffectCommand());
#endif
            }
        }
    }
}
