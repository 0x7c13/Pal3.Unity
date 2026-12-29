// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Core.DataReader.Cpk;
    using Core.DataReader.Data;
    using Core.FileSystem;
    using Effect.Runtime;
    using NUnit.Framework;
    using UnityEditor;
    using UnityEngine;
    using Object = UnityEngine.Object;

    public sealed class ModernEffectTests
    {
        [Test]
        public void EffectShaderAndAllBrushesSupportRepeatableSampling()
        {
            var shader = Resources.Load<Shader>("Shaders/Pal3ModernEffect");
            Assert.That(shader, Is.Not.Null);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            var parent = new GameObject("Preview");
            Material material = null;
            try
            {
                material = new Material(shader);
                using var canvas = new ModernCanvas(parent, material, 3.7f, false);
                canvas.Targets = new[] { Vector3.left, Vector3.right };
                foreach (ModernMotif motif in Enum.GetValues(typeof(ModernMotif)))
                {
                    if (motif is ModernMotif.Accents or ModernMotif.Finish)
                        continue;
                    Vector3[] first = null;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        canvas.Begin(null);
                        bool battle = motif is not (ModernMotif.Dream or ModernMotif.Mandala or ModernMotif.Wraith or ModernMotif.Flare);
                        int group = motif == ModernMotif.MonsterEvent ? 321 : -1;
                        ModernChoreography.Draw(canvas, motif, 1.5f, 1.5f, 2.6f, 42, group, battle: battle);
                        canvas.End();
                        Assert.That(canvas.Count, Is.GreaterThan(0), motif.ToString());
                        var mesh = parent.GetComponentInChildren<MeshFilter>().sharedMesh;
                        Assert.That(mesh.vertexCount, Is.EqualTo(canvas.Count * 4), motif.ToString());
                        Assert.That(mesh.vertexCount, Is.InRange(4, 65532), motif.ToString());
                        var points = mesh.vertices;
                        foreach (var point in points)
                        {
                            if (!float.IsFinite(point.sqrMagnitude))
                                Assert.Fail($"Non-finite geometry in {motif}");
                        }
                        if (first == null)
                            first = points;
                        else
                            CollectionAssert.AreEqual(first, points, motif.ToString());
                    }
                }
            }
            finally
            {
                if (material != null)
                    Object.DestroyImmediate(material);
                Object.DestroyImmediate(parent);
            }
        }

        [TestCase(false, 368)]
        [TestCase(true, 50)]
        [TestCase(true, 927)]
        public void LightningKeepsAngularBranchesAcrossAReplay(bool expansion, int group)
        {
            var shader = Resources.Load<Shader>("Shaders/Pal3ModernEffect");
            Assert.IsNotNull(shader);
            var parent = new GameObject("Lightning");
            Material material = null;
            try
            {
                material = new Material(shader);
                using var canvas = new ModernCanvas(parent, material, 3.7f, false);
                canvas.Targets = new[] { Vector3.zero };
                Vector3[] SampleMesh(float time)
                {
                    canvas.Begin(null);
                    ModernChoreography.Draw(canvas, ModernMotif.Thunder, time, 1.5f, 2.6f, 42, group, expansion);
                    canvas.End();
                    return parent.GetComponentInChildren<MeshFilter>().sharedMesh.vertices;
                }

                var first = SampleMesh(1.5f);
                CollectionAssert.AreNotEqual(first, SampleMesh(1.68f));
                CollectionAssert.AreEqual(first, SampleMesh(1.5f));

                // The tall leader contains pairs of long, straight strips
                // (corona + core). Count contiguous turns high above the sparks.
                Assert.That(first.Length % 4, Is.Zero);
                var segments = new List<(Vector3 From, Vector3 To)>();
                for (int i = 0; i < first.Length; i += 4)
                {
                    Vector3 from = (first[i] + first[i + 3]) * .5f;
                    Vector3 to = (first[i + 1] + first[i + 2]) * .5f;
                    if (from.y > 1 && to.y > 1 && (to - from).magnitude > .065f)
                        segments.Add((from, to));
                }

                Assert.IsTrue(segments.Exists(a => segments.Exists(b =>
                    (a.To - b.From).sqrMagnitude < 1e-7f && Vector3.Angle(a.To - a.From, b.To - b.From) > 32)));
            }
            finally
            {
                if (material != null)
                    Object.DestroyImmediate(material);
                Object.DestroyImmediate(parent);
            }
        }

        [TestCase(false, 362, 1.5f, 2.14f)]
        [TestCase(true, 79, 1.5f, 2.14f)]
        [TestCase(false, 362, 2f, 1.1f)]
        [TestCase(true, 79, 2f, 1.1f)]
        [TestCase(false, 475, 2f, 1.83f)]
        [TestCase(true, 72, 2f, 1.83f)]
        [TestCase(true, 605, .25f, 1.53f)]
        [TestCase(false, 430, 4.44f, 2.35f)]
        [TestCase(false, 437, 9.04f, 3.3f)]
        public void BattleTailsRespectTheCastingAction(bool expansion, int group, float hit, float tail)
        {
            Assert.AreEqual(tail, ModernEffectCatalog.Afterglow(group, expansion, hit));
            var shader = Resources.Load<Shader>("Shaders/Pal3ModernEffect");
            Assert.IsNotNull(shader);
            var parent = new GameObject("Afterglow");
            Material material = null;
            try
            {
                material = new Material(shader);
                using var presentation = new ModernPresentation(parent, material, group, expansion, 43, true,
                    group is 430 or 437 ? null : hit, true, 3f);
                presentation.SetTargets(new[] { Vector3.left, Vector3.right });
                Assert.AreEqual(hit + tail, presentation.VisualEnd, .001f);
                var nodes = new List<EffectNode>();
                if (tail > 1.1f)
                    Assert.Greater(presentation.Draw(null, hit + 1.31f, nodes), 0);
                Assert.AreEqual(0, presentation.Draw(null, hit + tail + .01f, nodes));
            }
            finally
            {
                if (material != null)
                    Object.DestroyImmediate(material);
                Object.DestroyImmediate(parent);
            }
        }

        [TestCase(false, 377, 1.5f)]
        [TestCase(false, 480, 2f)]
        [TestCase(false, 475, 2f)]
        [TestCase(true, 65, 1.5f)]
        [TestCase(true, 73, 2f)]
        [TestCase(true, 72, 2f)]
        [TestCase(false, 430, 4.44f)]
        [TestCase(false, 436, 6.16f)]
        [TestCase(false, 437, 9.04f)]
        [TestCase(false, 443, 11f)]
        [TestCase(true, 1014, 7.5f)]
        [TestCase(true, 1009, 9f)]
        public void LargeSpellsReplayAfterSeekingPastTheImpact(bool expansion, int group, float hit)
        {
            var shader = Resources.Load<Shader>("Shaders/Pal3ModernEffect");
            Assert.IsNotNull(shader);
            var parent = new GameObject("Cinematic");
            Material material = null;
            try
            {
                material = new Material(shader);
                using var canvas = new ModernCanvas(parent, material, 4.35f, true);
                canvas.Targets = new[] { Vector3.left, Vector3.right };
                var motif = ModernEffectCatalog.Resolve(group, expansion, true);
                float? expected = group is 430 or 436 or 443 or 1014 or 1009 ? hit : null;
                Assert.AreEqual(expected, ModernEffectCatalog.CinematicPeak(group, expansion));
                Vector3[] SampleMesh(float time)
                {
                    canvas.Begin(null);
                    ModernChoreography.Draw(canvas, motif, time, hit, hit + 1.1f, 42, group, expansion);
                    canvas.End();
                    Assert.That(canvas.Count, Is.InRange(1, 8192));
                    return parent.GetComponentInChildren<MeshFilter>().sharedMesh.vertices;
                }

                var charge = SampleMesh(hit - .37f);
                var impact = SampleMesh(hit);
                var colors = parent.GetComponentInChildren<MeshFilter>().sharedMesh.colors;
                CollectionAssert.AreNotEqual(charge, impact);
                SampleMesh(hit + .18f);
                CollectionAssert.AreEqual(charge, SampleMesh(hit - .37f));
                CollectionAssert.AreEqual(impact, SampleMesh(hit));
                CollectionAssert.AreEqual(colors, parent.GetComponentInChildren<MeshFilter>().sharedMesh.colors);
            }
            finally
            {
                if (material != null)
                    Object.DestroyImmediate(material);
                Object.DestroyImmediate(parent);
            }
        }

        [TestCase(false, true, 415)]
        [TestCase(false, true, 417)]
        [TestCase(false, true, 419)]
        [TestCase(true, true, 534)]
        [TestCase(true, true, 144)]
        [TestCase(true, true, 900)]
        [TestCase(true, true, 915)]
        [TestCase(true, true, 948)]
        [TestCase(false, true, 445)]
        [TestCase(true, true, 998)]
        [TestCase(true, true, 605)]
        [TestCase(true, true, 425)]
        [TestCase(false, true, 343)]
        [TestCase(false, false, 98)]
        [TestCase(true, false, 175)]
        public void ScriptedAccentsSurviveTheirOwnPeak(bool expansion, bool battle, int group)
        {
            var shader = Resources.Load<Shader>("Shaders/Pal3ModernEffect");
            Assert.IsNotNull(shader);
            bool? previous = ModernEffects.OverrideEnabled;
            var parent = new GameObject("Preview");
            Material material = null;
            try
            {
                material = new Material(shader);
                ModernEffects.OverrideEnabled = true;
                float peak = ModernEffectCatalog.CinematicPeak(group, expansion) ?? 1.5f;
                using var presentation = new ModernPresentation(parent, material, group, expansion, 43, battle, null, false, 3f);
                presentation.SetTargets(new[] { Vector3.left, Vector3.right });
                if (battle)
                    Assert.Greater(presentation.VisualEnd, peak);
                Assert.Greater(presentation.Draw(null, peak, new List<EffectNode>()), 0);
                foreach (Vector3 vertex in parent.GetComponentInChildren<MeshFilter>().sharedMesh.vertices)
                    Assert.IsTrue(float.IsFinite(vertex.sqrMagnitude));
            }
            finally
            {
                ModernEffects.OverrideEnabled = previous;
                if (material != null)
                    Object.DestroyImmediate(material);
                Object.DestroyImmediate(parent);
            }
        }

        [TestCase(true, 7702, 242, true)]
        [TestCase(true, 6216, 242, false)]
        [TestCase(true, 7702, 901, false)]
        [TestCase(false, 7702, 242, false)]
        [TestCase(true, 4503, 304, false)]
        [TestCase(true, 4503, 305, true)]
        [TestCase(false, 4503, 305, false)]
        [TestCase(true, 4204, 567, true)]
        [TestCase(true, 4204, 529, false)]
        public void PairedGroupsKeepTheDesignatedNativeVisuals(bool expansion, int ability, int group, bool original)
        {
            Assert.That(ModernEffectCatalog.UseOriginalGroupOnly(group, expansion, ability), Is.EqualTo(original));
        }

        [TestCase(4103, 558, 557)]
        [TestCase(4403, 579, 577)]
        [TestCase(7709, 924, 925)]
        [TestCase(7710, 926, 927)]
        [TestCase(7713, 941, 948)]
        public void PairedGroupsShareOneImpact(int ability, int first, int second)
        {
            Assert.IsTrue(ModernEffectCatalog.DrawSharedImpact(first, true, ability));
            Assert.IsFalse(ModernEffectCatalog.DrawSharedImpact(second, true, ability));
            Assert.IsTrue(ModernEffectCatalog.DrawSharedImpact(second, false, ability));
        }

        [Test]
        public void StandaloneSwordRainKeepsItsImpact()
        {
            Assert.IsTrue(ModernEffectCatalog.DrawSharedImpact(557, true, 6125));
        }

        [TestCase(139, true)]
        [TestCase(148, true)]
        [TestCase(241, true)]
        [TestCase(242, false)]
        [TestCase(243, true)]
        [TestCase(245, true)]
        public void RemediesKeepTheSharedHammerArtwork(int group, bool replace)
        {
            var motif = ModernEffectCatalog.Resolve(group, true, true);
            Assert.AreEqual(replace, ModernEffectCatalog.Replace(group, true, true, motif));
        }

        [TestCase(false, 397, true)]
        [TestCase(true, 119, true)]
        [TestCase(true, 127, true)]
        [TestCase(true, 534, true)]
        [TestCase(true, 558, true)]
        [TestCase(true, 577, true)]
        [TestCase(false, 392, false)]
        [TestCase(false, 403, true)]
        [TestCase(true, 112, true)]
        [TestCase(false, 432, true)]
        [TestCase(true, 102, false)]
        [TestCase(true, 103, false)]
        [TestCase(true, 104, false)]
        [TestCase(true, 105, false)]
        [TestCase(true, 106, false)]
        [TestCase(true, 571, false)]
        [TestCase(true, 590, false)]
        public void ImpactPlacementRespectsCastingOrigins(bool expansion, int group, bool follows)
        {
            var motif = ModernEffectCatalog.Resolve(group, expansion, true);
            Assert.AreEqual(follows, ModernEffectCatalog.FollowsTargets(motif, group, expansion, true));
        }

        [TestCase(321, 6233, ModernMotif.Shield)]
        [TestCase(324, 901, ModernMotif.Finish)]
        [TestCase(325, 903, ModernMotif.Finish)]
        public void MonsterEventsKeepTheirOwnPresentation(int group, int ability, object expectedAbilityMotif)
        {
            Assert.AreEqual(expectedAbilityMotif, ModernEffectCatalog.Resolve(group, false, true, ability));
            Assert.AreEqual(ModernMotif.MonsterEvent, ModernEffectCatalog.Resolve(group, false, true));
            Assert.AreEqual(ModernMotif.MonsterEvent, ModernEffectCatalog.Resolve(group, true, true));
        }

        [TestCase(false, 370, ModernMotif.Thunder)]
        [TestCase(true, 54, ModernMotif.Thunder)]
        [TestCase(false, 437, ModernMotif.Ultimate)]
        [TestCase(true, 57, ModernMotif.Revive)]
        public void BattleProfilesAreScopedToTheirCallers(bool expansion, int group, object expected)
        {
            Assert.AreEqual(expected, ModernEffectCatalog.Resolve(group, expansion, true));
            Assert.AreEqual(ModernMotif.Accents, ModernEffectCatalog.Resolve(group, expansion, false));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BattleChoreographyIsEmptyAtTheVisualCutoff(bool expansion)
        {
            var shader = Resources.Load<Shader>("Shaders/Pal3ModernEffect");
            Assert.IsNotNull(shader);
            var parent = new GameObject("Battle cutoff");
            Material material = null;
            try
            {
                material = new Material(shader);
                using var canvas = new ModernCanvas(parent, material, 3.7f, true);
                canvas.Targets = new[] { Vector3.left, Vector3.right };
                // Bypass the presentation's early exit to catch any new
                // strokes that would otherwise be truncated by that exit.
                for (int group = 0; group < 1024; group++)
                {
                    var motif = ModernEffectCatalog.Resolve(group, expansion, true);
                    if (motif is ModernMotif.Bridge or ModernMotif.Accents)
                        continue;
                    float hit = ModernEffectCatalog.CinematicPeak(group, expansion) ?? 1.5f;
                    float end = hit + ModernEffectCatalog.Afterglow(group, expansion, hit);
                    canvas.Begin(null);
                    ModernChoreography.Draw(canvas, motif, end, hit, end, 42, group, expansion);
                    canvas.End();
                    Assert.AreEqual(0, canvas.Count, $"Group {group}");
                    Assert.IsNull(parent.GetComponentInChildren<Light>(), $"Group {group}");
                }
            }
            finally
            {
                if (material != null)
                    Object.DestroyImmediate(material);
                Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void VapourLatticeUsesOneLinearTileWithoutACpuCopy()
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.R8))
                Assert.Ignore("This backend uses the procedural shader.");
            var tile = EffectResources.MakeVapourLattice();
            try
            {
                Assert.AreEqual((256, 256), (tile.width, tile.height));
                Assert.AreEqual(TextureFormat.R8, tile.format);
                Assert.IsFalse(tile.isDataSRGB);
                Assert.AreEqual(1, tile.mipmapCount);
                Assert.AreEqual(FilterMode.Bilinear, tile.filterMode);
                Assert.AreEqual(TextureWrapMode.Repeat, tile.wrapMode);
                Assert.IsFalse(tile.isReadable);
            }
            finally
            {
                Object.DestroyImmediate(tile);
            }
        }

        [Test]
        public void BattleMaterialsAreSharedWithinTheirOwnPass()
        {
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(Directory.GetCurrentDirectory(), crc, 936);
            using var scene = new EffectResources(fs);
            Material original = scene.Material("", true, false);
            Material shared;
            using (var battle = new EffectResources(fs, 936, null, null, battleMaterials: true))
            {
                shared = battle.Material("", true, false);
                Assert.AreSame(shared, battle.Material("", true, false));
                Assert.AreNotSame(original, shared);
                Assert.AreEqual(3003, shared.renderQueue);
                Assert.AreEqual(3000, original.renderQueue);
            }
            Assert.IsTrue(shared == null);
            Assert.IsTrue(original != null);
        }

        [Test]
        public void SharedScratchPreservesIndependentMeshesAndRecomputesMovingBounds()
        {
            var shader = Resources.Load<Shader>("Shaders/Pal3ModernEffect");
            Assert.IsNotNull(shader);
            var root = new GameObject("Overlapping strokes");
            Material material = null;
            try
            {
                material = new Material(shader);
                using var first = new ModernCanvas(root, material, 1, true);
                using var second = new ModernCanvas(root, material, 1, true);
                MeshFilter firstFilter = root.transform.GetChild(0).GetComponent<MeshFilter>();
                MeshFilter secondFilter = root.transform.GetChild(1).GetComponent<MeshFilter>();
                void Emit(ModernCanvas canvas, float x)
                {
                    Vector3 p = Vector3.right * x;
                    canvas.Quad(p, p + Vector3.right, p + Vector3.one, p + Vector3.up,
                        Color.white, Color.white, Color.white, Color.white, ModernBrush.Solid);
                }

                first.Begin(null);
                Emit(first, 2);
                second.Begin(null);
                Emit(second, -9);
                second.End();
                first.End();
                Assert.AreEqual(2, firstFilter.sharedMesh.bounds.min.x);
                Assert.AreEqual(-9, secondFilter.sharedMesh.bounds.min.x);

                first.Begin(null);
                Emit(first, 11);
                first.End();
                Assert.AreEqual(11, firstFilter.sharedMesh.bounds.min.x);
                Assert.AreEqual(-9, secondFilter.sharedMesh.vertices[0].x);
                first.Begin(null);
                first.End();
                Assert.AreEqual(0, first.Count);
                Assert.IsFalse(firstFilter.GetComponent<MeshRenderer>().enabled);
                Assert.AreEqual(1, second.Count);
            }
            finally
            {
                if (material != null)
                    Object.DestroyImmediate(material);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LateSoundsPlayOnceWithinTheGroupAndStaySilentDuringSeek()
        {
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(Directory.GetCurrentDirectory(), crc, 936);
            var audio = new EffectDefinition { IsValid = true, ClassNameCrc = crc.Compute("audio", 936), SfxFileNamePrefix = "wd" };
            // A one-second cue sheet like PAL3A 53, plus a duplicate and a cue past the end.
            var shortTask = new EffectTask { IsValid = true, Duration = 1, XStretchSpeed = 501, SpeedY = 315, SpeedZ = 1.5f };
            var copy = new EffectTask { IsValid = true, Duration = 1, XStretchSpeed = 315, SpeedX = 1.5f, SpeedY = 330, SpeedZ = 9, CircleRadius = 502, RotAxisX = 1 };
            var track = new EffectGroupObject { Tasks = new[] { shortTask, copy } };
            var tail = new EffectGroupObject { Tasks = new[] { new EffectTask { IsValid = true, Duration = 2 } } };
            var group = new EffectGroup { Objects = new[] { track, tail } };
            var file = new EffectDefinitionFile(new[] { audio }, new[] { group });
            using var resources = new EffectResources(fs, 936, file, null);
            var root = new GameObject("Late audio");
            try
            {
                var sounds = new List<string>();
                using var player = root.AddComponent<EffectPlayer>();
                player.AutoAdvance = false;
                player.Initialize(resources, 0, sound: sounds.Add);
                player.AdvanceTo(.02);
                player.AdvanceTo(.04);
                player.AdvanceTo(1.02);
                CollectionAssert.AreEqual(new[] { "wd501" }, sounds);
                player.AdvanceTo(1.04);
                CollectionAssert.AreEqual(new[] { "wd501", "wd502" }, sounds);
                player.AdvanceTo(1.54);
                player.Advance(.2f);
                CollectionAssert.AreEqual(new[] { "wd501", "wd502", "wd315" }, sounds);
                player.Seek(1.7f);
                player.Advance(.5f);
                Assert.IsFalse(player.IsAlive);
                Assert.AreEqual(3, sounds.Count);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SoundSlotsPreserveGapsAndIndependentDelays()
        {
            var task = new EffectTask
            {
                XStretchSpeed = 3,
                SpeedX = .75f,
                CircleRadius = 4.6f,
                RotAxisX = .25f,
                RotAxisY = 8,
                RotAxisZ = .5f
            };
            Assert.IsFalse(task.TryGetSound(1, out _, out _));
            Assert.IsTrue(task.TryGetSound(3, out int index, out float delay));
            Assert.AreEqual((8, .5f), (index, delay));
            CollectionAssert.AreEqual(new[] { (3, .75f), (5, .25f), (8, .5f) }, task.Sounds());
        }

        [Test]
        [Category("LocalGameData")]
        public void PersistentGroupKeepsItsStrokesAcrossOverlappingBursts()
        {
            string path = Environment.GetEnvironmentVariable("PAL3_TEST_DATA_ROOT");
            if (!Directory.Exists(path))
                Assert.Ignore("Set PAL3_TEST_DATA_ROOT");
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(path, crc, 936);
            fs.Mount("basedata/basedata.cpk", 936);
            using var resources = new EffectResources(fs);
            var root = new GameObject("Persistent 275");
            bool? previous = ModernEffects.OverrideEnabled;
            try
            {
                ModernEffects.OverrideEnabled = true;
                using var player = root.AddComponent<EffectPlayer>();
                player.AutoAdvance = false;
                player.Initialize(resources, 275);
                player.Loop = true;
                player.RepeatInterval = 9.5f;
                var strokes = root.transform.Find("Spirit strokes");
                Assert.IsNotNull(strokes);
                var renderer = strokes.GetComponent<MeshRenderer>();
                var filter = strokes.GetComponent<MeshFilter>();
                for (int sample = 0; sample < 3; sample++)
                {
                    player.Advance(10f);
                    player.Render(null);
                    Assert.IsNull(player.Error);
                    Assert.IsTrue(renderer.enabled);
                    Assert.Greater(filter.sharedMesh.vertexCount, 0);
                }
                player.Loop = false;
                player.Render(null);
                Assert.IsFalse(renderer.enabled);
            }
            finally
            {
                ModernEffects.OverrideEnabled = previous;
                Object.DestroyImmediate(root);
            }
        }

        [Category("LocalGameData")]
        [TestCase("PAL3", 254)]
        [TestCase("PAL3", 257)]
        [TestCase("PAL3", 262)]
        [TestCase("PAL3", 337)]
        [TestCase("PAL3", 368)]
        [TestCase("PAL3", 376)]
        [TestCase("PAL3", 452)]
        [TestCase("PAL3", 467)]
        [TestCase("PAL3", 468)]
        [TestCase("PAL3A", 40)]
        [TestCase("PAL3A", 50)]
        [TestCase("PAL3A", 170)]
        [TestCase("PAL3A", 174)]
        [TestCase("PAL3A", 254)]
        [TestCase("PAL3", 255)]
        [TestCase("PAL3", 275)]
        [TestCase("PAL3", 465)]
        [TestCase("PAL3A", 164)]
        [TestCase("PAL3A", 315)]
        [TestCase("PAL3A", 344)]
        public void ChangingEditionPreservesTaskLifetimesCallbacksAndAudio(string game, int group)
        {
            string path = Environment.GetEnvironmentVariable(game + "_TEST_DATA_ROOT");
            if (!Directory.Exists(path))
                Assert.Ignore($"Set {game}_TEST_DATA_ROOT");
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(path, crc, 936);
            fs.Mount("basedata/basedata.cpk", 936);
            using var resources = new EffectResources(fs);
            var a = new GameObject("Reference");
            var b = new GameObject("Remaster");
            bool? previous = ModernEffects.OverrideEnabled;
            try
            {
                var sounds = new List<string>();
                var comparison = new List<string>();
                ModernEffects.OverrideEnabled = false;
                using var original = a.AddComponent<EffectPlayer>();
                original.Initialize(resources, group, 91, sound: sounds.Add);
                ModernEffects.OverrideEnabled = true;
                using var modern = b.AddComponent<EffectPlayer>();
                modern.Initialize(resources, group, 91, sound: comparison.Add);
                Assert.IsTrue(original.IsAlive);
                Assert.IsTrue(modern.IsAlive);
                Assert.IsFalse(original.HasModernVisuals);
                Assert.IsTrue(modern.HasModernVisuals);
                for (int step = 0; step < 500 && original.IsAlive; step++)
                {
                    original.Advance(.02f);
                    modern.Advance(.02f);
                    original.Render(null);
                    modern.Render(null);
                    Assert.AreEqual(original.IsAlive, modern.IsAlive);
                    Assert.AreEqual(original.NodeCount, modern.NodeCount);
                    Assert.AreEqual(original.HasBlockingEffects, modern.HasBlockingEffects);
                    CollectionAssert.AreEqual(sounds, comparison);
                }
                Assert.IsNull(original.Error);
                Assert.IsNull(modern.Error);
                int audioCount = comparison.Count;
                modern.Seek(.4f);
                modern.Render(null);
                Assert.AreEqual(audioCount, comparison.Count);
                modern.Dispose();
                Assert.AreEqual(0, b.transform.childCount);
            }
            finally
            {
                ModernEffects.OverrideEnabled = previous;
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
            }
        }
    }
}
