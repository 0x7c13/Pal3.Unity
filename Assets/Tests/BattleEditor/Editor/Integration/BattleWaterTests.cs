// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.IO;
    using System.Linq;
    using Battle;
    using Core.Utilities;
    using Game.Settings;
    using NUnit.Framework;
    using UnityEngine;

    [Category("LocalGameData")]
    public sealed class BattleWaterTests
    {
#if PAL3
        [TestCase("Z34", "w0001", "w0002", 2)]
        [TestCase("Z04", "w0030", "w0029", 1)]
        [TestCase("Z07", "w0030", "w0001", 1)]
        [TestCase("Z28", "shui", null, 1)]
#elif PAL3A
        [TestCase("M07B", "w0001", "w0002", 1)]
        [TestCase("m14a", "w0001", "w0002", 1)]
        [TestCase("m08b", "w0001", "w0002", 1)]
#endif
        public void BattleWaterFollowsPresentationTimeAndRestoresOriginalPasses(string scene, string first, string next, int passes)
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            if (!Directory.Exists(root))
                Assert.Ignore("Local game data is required.");
            using var data = new BattleData(root, 936);
            using var settings = new GameSettings(new InMemoryKeyValueStore(), "", "", RuntimePlatform.OSXPlayer);
            settings.InitOrLoadSettings();
            settings.SpellEffects = EffectQuality.Original;
            foreach (bool toon in new[] { false, true })
            {
                var scenario = new BattleScenario
                {
                    Variant = BattleData.Variant,
                    Scene = scene,
                    DataFingerprint = data.Fingerprint,
                    ToonRendering = toon,
                    Music = "NONE"
                };
                scenario.Participants.Add(data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water));
                scenario.Participants.Add(data.CreateParticipant(data.Database.CombatActorInfos.Keys.First(id =>
                    BattleAnimationCatalog.IsBasicEnemy(data, id)), BattleSide.Enemy, BattleSlot.Water));
                using var preview = new BattlePreview(data, new BattleSetup(scenario));
                var surfaces = preview.View.Root.GetComponentsInChildren<MeshRenderer>().Where(renderer =>
                    renderer.sharedMaterial.mainTexture != null &&
                    renderer.sharedMaterial.mainTexture.name.EndsWith(first + ".dds", StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.That(surfaces, Is.Not.Empty);
                var original = surfaces.Select(renderer => renderer.sharedMaterials).ToArray();
                var indices = surfaces.Select(renderer => renderer.GetComponent<MeshFilter>().sharedMesh.triangles).ToArray();
                var properties = new MaterialPropertyBlock();
                preview.Sample(.051f);
                foreach (MeshRenderer surface in surfaces)
                {
                    surface.GetPropertyBlock(properties);
                    if (next != null)
                    {
                        var frame = (Texture2D)properties.GetTexture("_MainTex");
                        Assert.That(frame.name, Does.EndWith(next + ".dds").IgnoreCase);
                        Assert.That(frame.isReadable, Is.False, "Extra DDS frames should release the decoded CPU pixels.");
                    }
                    else
                        Assert.That(properties.GetVector("_MainTex_ST").z, Is.Not.Zero);
                }
                preview.Sample(0);
                surfaces[0].GetPropertyBlock(properties);
                if (next != null)
                    Assert.That(properties.GetTexture("_MainTex"), Is.SameAs(original[0][0].mainTexture));
                else
                    Assert.That(properties.GetVector("_MainTex_ST").z, Is.Zero);

                settings.ToonWaterReflection = true;
                preview.View.ApplyRuntimeSettings(settings);
                preview.View.Render(320, 240);
                if (toon)
                {
                    Assert.That(surfaces[0].sharedMaterial.shader.name, Is.EqualTo("Pal3/ToonWaterReflection"));
                    Assert.That(surfaces[0].sharedMaterials.Length, Is.EqualTo(passes));
                    if (passes == 2)
                        Assert.That(surfaces[0].sharedMaterials[1].shader.name, Is.EqualTo("Pal3/Waterfall"));
                }
                else
                    Assert.That(surfaces[0].sharedMaterials, Is.EqualTo(original[0]));

                settings.ToonWaterQuality = WaterQuality.Enhanced;
                preview.View.ApplyRuntimeSettings(settings);
                preview.View.Render(320, 240);
                foreach (var surface in surfaces)
                {
                    surface.GetPropertyBlock(properties);
                    if (toon)
                    {
                        Assert.That(surface.sharedMaterial.shader.name, Is.EqualTo("Pal3/ToonWaterReflection"));
                        Assert.That(properties.GetFloat("_ReflectionWeight"), Is.Zero);
                        Assert.That(properties.GetTexture("_Pal3WaterReflectionTex"), Is.Null);
                    }
                    else
                    {
                        Assert.That(surface.sharedMaterial.shader.name, Is.Not.EqualTo("Pal3/ToonWaterReflection"));
                    }
                }

                preview.AdvanceRuntimeMedia(.051f);
                settings.ToonWaterReflection = false;
                preview.View.ApplyRuntimeSettings(settings);
                preview.View.Render(320, 240);
                for (int i = 0; i < surfaces.Length; i++)
                {
                    Assert.That(surfaces[i].sharedMaterials, Is.EqualTo(original[i]));
                    Assert.That(surfaces[i].GetComponent<MeshFilter>().sharedMesh.triangles, Is.EqualTo(indices[i]));
                    surfaces[i].GetPropertyBlock(properties);
                    Assert.That(properties.HasFloat("_Pal3WaterTime"), Is.False);
                    if (next != null)
                        Assert.That(properties.GetTexture("_MainTex").name, Does.EndWith(next + ".dds").IgnoreCase);
                }

                if (toon)
                {
                    foreach (var quality in new[] { WaterQuality.Enhanced, WaterQuality.RealtimeReflection })
                    {
                        if (settings.ToonWaterQuality != WaterQuality.Off)
                        {
                            settings.ToonWaterQuality = WaterQuality.Off;
                            preview.View.ApplyRuntimeSettings(settings);
                            preview.View.Render(320, 240);
                        }

                        settings.ToonWaterQuality = quality;
                        preview.View.ApplyRuntimeSettings(settings);
                        preview.View.Render(320, 240);
                        foreach (var surface in surfaces)
                        {
                            surface.GetPropertyBlock(properties);
                            Assert.That(properties.GetTexture("_MainTex"), Is.Null);
                            Assert.That(properties.GetVector("_MainTex_ST").z, Is.Zero);
                        }
                    }
                }
            }
        }
    }
}
