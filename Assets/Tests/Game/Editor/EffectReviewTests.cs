// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.Serialization;
    using Core.Command.SceCommands;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Data;
    using Core.FileSystem;
    using Core.Primitives;
    using Core.Utilities;
    using Effect;
    using Effect.Runtime;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;

    [Category("LocalGameData")]
    public sealed class EffectReviewTests
    {
        private static EffectResources Open(string variant)
        {
            return new EffectResources(OpenFileSystem(variant));
        }

        private static CpkFileSystem OpenFileSystem(string variant)
        {
            string path = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT") ?? Path.GetFullPath("../Game Data/" + variant);
            if (!Directory.Exists(path))
                Assert.Ignore("Local game data is unavailable: " + variant);
            var crc = new Crc32Hash();
            crc.Init();
            var fs = new CpkFileSystem(path, crc, 936);
            fs.Mount("basedata/basedata.cpk", 936);
            return fs;
        }

        [TestCase("PAL3", @"effect\dian.0.tga")]
        [TestCase("PAL3A", @"effect\dian.0.tga")]
        [TestCase("PAL3A", @"effect\b21del.1.tga")]
        [TestCase("PAL3A", @"effect\fengchao\fengchao.tga")]
        [TestCase("PAL3A", @"effect\t058\58.tga")]
        public void EffectPixelsMatchTheOriginalTextureProvider(string variant, string path)
        {
            CpkFileSystem fs = OpenFileSystem(variant);
            using var resources = new EffectResources(fs, 936, null, new EffectResources.TextureInput());
            var provider = new Data.TextureProvider(fs, new Data.TextureLoaderFactory(), new UnityTextureFactory(),
                "basedata.cpk", usage: Data.TextureUsage.Sprite);
            var expected = (Texture2D)provider.GetTexture(path).NativeObject;
            try
            {
                Texture2D actual = resources.Texture(path);
                Assert.That(resources.Texture(path), Is.SameAs(actual));
                Assert.That(actual.width, Is.EqualTo(expected.width));
                Assert.That(actual.height, Is.EqualTo(expected.height));
                Assert.That(actual.GetRawTextureData().AsSpan().SequenceEqual(expected.GetRawTextureData()), Is.True);
            }
            finally
            {
                EffectResources.Destroy(expected);
            }
        }

        [TestCase(255, false)]
        [TestCase(255, true)]
        [TestCase(468, false)]
        [TestCase(468, true)]
        public void TransformationColumnStaysOnTheActorAndFloorDiscs(int group, bool toon)
        {
            using var resources = new EffectResources(OpenFileSystem("PAL3"), toon: toon);
            var root = new GameObject("Transformation");
            try
            {
                var player = root.AddComponent<EffectPlayer>();
                player.AutoAdvance = false;
                player.Initialize(resources, group, 123);
                for (int frame = 0; frame < 100; frame++)
                    player.AdvanceFrame(1f / 60);
                player.Render(null);
                Assert.That(player.Error, Is.Null);
                var particles = root.GetComponentsInChildren<ParticleSystem>().SelectMany(system =>
                {
                    var buffer = new ParticleSystem.Particle[system.particleCount];
                    system.GetParticles(buffer);
                    return buffer;
                }).ToArray();
                Assert.That(particles, Is.Not.Empty);
                var center = new Vector2(particles.Average(p => p.position.x), particles.Average(p => p.position.z));
                Assert.That(center.magnitude, Is.LessThan(.1f));
                var discs = root.GetComponentsInChildren<MeshFilter>().Where(m => m.sharedMesh.vertexCount > 0).ToArray();
                Assert.That(discs, Is.Not.Empty);
                foreach (var disc in discs)
                {
                    var origin = disc.transform.TransformPoint(disc.sharedMesh.bounds.center);
                    Assert.That(Vector2.Distance(center, new Vector2(origin.x, origin.z)), Is.LessThan(.1f));
                }
                var blend = toon ? UnityEngine.Rendering.BlendMode.OneMinusSrcColor : UnityEngine.Rendering.BlendMode.One;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                    Assert.That(renderer.sharedMaterial.GetInt("_DstBlend"), Is.EqualTo((int)blend));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void ToonEffectMaterialsKeepBattleAndAlphaBlendsSeparate(string variant)
        {
            using var resources = new EffectResources(OpenFileSystem(variant), toon: true);
            const string texture = @"effect\dian.0.tga";
            var scene = resources.EffectTextureMaterial(texture, true, false, false);
            var dimmed = resources.EffectTextureMaterial(texture, true, false, false, .65f);
            var battle = resources.EffectTextureMaterial(texture, true, false, true);
            var alpha = resources.EffectTextureMaterial(texture, false, false, false);
            Assert.That(resources.EffectTextureMaterial(texture, true, false, false), Is.SameAs(scene));
            Assert.That(scene.GetFloat("_ScreenWeight"), Is.EqualTo(1f));
            Assert.That(dimmed.GetFloat("_ScreenWeight"), Is.EqualTo(.65f));
            Assert.That(battle, Is.SameAs(resources.Material(texture, true, false)));
            Assert.That(alpha, Is.SameAs(resources.Material(texture, false, false)));
            Assert.That(battle.GetFloat("_ScreenWeight"), Is.Zero);
            Assert.That(alpha.GetFloat("_ScreenWeight"), Is.Zero);
        }

        [Test]
        public void BattleTextureInputReusesOneBoundedBufferAndReleasesItOnSceneTrim()
        {
            const int size = 512 * 512 * 4 + 18;
            var input = new EffectResources.TextureInput();
            Assert.That(input.GetScratch(1024), Is.Null);
            Assert.That(input.GetScratch(16 * 1024 * 1024), Is.Null);
            byte[] first = input.GetScratch(size);
            Assert.That(first, Has.Length.EqualTo(size));
            Assert.That(input.GetScratch(size), Is.SameAs(first));
            byte[] larger = input.GetScratch(size + 32);
            Assert.That(larger, Has.Length.EqualTo(size + 32));
            Assert.That(input.GetScratch(size), Is.SameAs(larger));
            input.Clear();
            Assert.That(input.GetScratch(size), Is.Not.SameAs(larger));
        }

        [TestCase(0, "1234")]
        [TestCase(16, "2143")]
        [TestCase(32, "3412")]
        [TestCase(48, "4321")]
        public void TgaDecoderReadsBothAxesAndSkipsTheImageId(byte origin, string order)
        {
            var loader = new Engine.DataLoader.TgaTextureLoader();
            foreach (int stride in new[] { 3, 4 })
            {
                byte[] input = new byte[64];
                input[0] = 1;
                input[2] = 2;
                input[12] = 2;
                input[14] = 2;
                input[16] = (byte)(stride * 8);
                input[17] = origin;
                input[18] = 99;
                int end = 19;
                for (int i = 1; i <= 4; i++)
                {
                    input[end++] = (byte)(i + 20);
                    input[end++] = (byte)(i + 10);
                    input[end++] = (byte)i;
                    if (stride == 4)
                        input[end++] = (byte)(i + 30);
                }

                Assert.Throws<InvalidDataException>(() => loader.Load(input, end - 1, out _));
                using var source = loader.Load(input, end, out bool alpha);
                Assert.That(alpha, Is.EqualTo(stride == 4));
                var expected = new List<byte>();
                foreach (char c in order)
                {
                    int i = c - '0';
                    expected.AddRange(new byte[] { (byte)i, (byte)(i + 10), (byte)(i + 20), stride == 4 ? (byte)(i + 30) : (byte)255 });
                }
                Assert.That(source.GetMipData(0).AsSpan().SequenceEqual(expected.ToArray()), Is.True);
            }
        }

        [Test]
        public void TgaDecoderRejectsPixelsBeyondTheValidPartOfARental()
        {
            byte[] data = new byte[64];
            data[2] = 2;
            data[12] = 1;
            data[14] = 1;
            data[16] = 32;
            var loader = new Engine.DataLoader.TgaTextureLoader();
            Assert.Throws<InvalidDataException>(() => loader.Load(data, 21, out _));
            using var source = loader.Load(data, 22, out _);
            Assert.That(source.Width, Is.EqualTo(1));
        }

        private sealed class EffectScene : IDisposable
        {
            public readonly GameObject Root = new("Effect position regression");
            public readonly GameScene Scene;
            public readonly EffectManager Manager;
            public readonly EffectResources Resources;
            public readonly EffectRuntime Runtime;

            public EffectScene()
            {
#if PAL3
                var fs = OpenFileSystem("PAL3");
#elif PAL3A
                var fs = OpenFileSystem("PAL3A");
#endif
                Root.SetActive(false);
                Scene = Root.AddComponent<GameScene>();
                Runtime = new EffectRuntime(fs, 936);
                Resources = Runtime.Resources;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var scenes = (SceneManager)FormatterServices.GetUninitializedObject(typeof(SceneManager));
                typeof(SceneManager).GetField("_currentGameScene", flags).SetValue(scenes, Scene);
                typeof(SceneManager).GetField("_currentSceneRoot", flags).SetValue(scenes, new GameEntity(Root));
                Manager = (EffectManager)FormatterServices.GetUninitializedObject(typeof(EffectManager));
                typeof(EffectManager).GetField("_sceneManager", flags).SetValue(Manager, scenes);
                typeof(EffectManager).GetField("_effects", flags).SetValue(Manager, Runtime);
            }

            public EffectPlayer PlayOriginal(int group = 15)
            {
                // These tests exercise command dispatch and placement, including
                // PAL3A's shape-change IDs, without requiring their SPar renderer.
                Resources.Definitions.Groups[group] = new EffectGroup();
                Manager.Execute(new EffectPlayCommand(group));
                EffectPlayer[] players = Root.GetComponentsInChildren<EffectPlayer>(true);
                Assert.That(players, Has.Length.EqualTo(1), "Missing actors must not suppress native playback");
                Assert.That(players[0].Error, Is.Null);
                return players[0];
            }

            public void Dispose()
            {
                Runtime.Dispose();
                UnityEngine.Object.DestroyImmediate(Root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingActorKeepsThePreviousEffectPosition(bool setPosition)
        {
            using var scene = new EffectScene();
            Vector3 expected = Vector3.zero;
            if (setPosition)
            {
                scene.Manager.Execute(new EffectSetPositionCommand(80, 120, -160));
                expected = new GameBoxVector3(80, 120, -160).ToUnityPosition();
            }
            scene.Manager.Execute(new EffectAttachToActorCommand(32767));
            Assert.That(scene.PlayOriginal().transform.localPosition, Is.EqualTo(expected));
        }

        [Test]
        public void RemovedActorDoesNotInvalidateItsCapturedEffectPosition()
        {
            using var scene = new EffectScene();
            scene.Root.transform.position = new Vector3(7, 0, 4);
            scene.Root.transform.rotation = Quaternion.Euler(0, 25, 0);
            var actor = new GameObject("Effect snapshot actor");
            actor.transform.SetParent(scene.Root.transform, false);
            actor.transform.localPosition = new Vector3(2, 3, -4);
            scene.Scene.GetAllActorGameEntities()[7] = new GameEntity(actor);
            scene.Manager.Execute(new EffectAttachToActorCommand(7));
            Vector3 expected = actor.transform.localPosition + Vector3.up * 0.1f;
            UnityEngine.Object.DestroyImmediate(actor);
            Assert.That(Vector3.Distance(scene.PlayOriginal().transform.localPosition, expected), Is.LessThan(0.00001f));
        }

        [TestCase(164)]
        [TestCase(315)]
        public void MissingActorSkipsShapeChangesWithoutSuppressingOriginalEffects(int group)
        {
            using var scene = new EffectScene();
            scene.Manager.Execute(new EffectSetPositionCommand(80, 120, -160));
            scene.Manager.Execute(new EffectAttachToActorCommand(32767));
            Vector3 expected = new GameBoxVector3(80, 120, -160).ToUnityPosition();
            Assert.That(scene.PlayOriginal(group).transform.localPosition, Is.EqualTo(expected));
        }

        [Test]
        public void UnsupportedGroupsProduceOneDiagnosticWithoutCreatingPartialEffects()
        {
            using var scene = new EffectScene();
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Effect -2:"));
            Assert.That(scene.Runtime.Play(-2, new GameEntity(scene.Root), Vector3.zero), Is.False);
            Assert.That(scene.Runtime.Play(-2, new GameEntity(scene.Root), Vector3.zero), Is.False);
            Assert.That(scene.Root.transform.childCount, Is.Zero);
        }

        [Test]
        public void SceneCacheInvalidationCancelsAnInFlightPreload()
        {
            using var runtime = new EffectRuntime(OpenFileSystem("PAL3"), 936);
            var preload = runtime.PreloadAsync(15);
            try
            {
                Assert.That(preload.MoveNext(), Is.True);
                runtime.InvalidatePreloads();
                Assert.That(preload.MoveNext(), Is.False);
            }
            finally
            {
                (preload as IDisposable)?.Dispose();
            }
        }

        private static EffectObjectOverride Object(EffectResources resources, int group, string kind)
        {
            for (int index = 0; index < resources.Definitions.Groups[group].Objects.Length; index++)
            {
                EffectGroupObject obj = resources.Definitions.Groups[group].Objects[index];
                resources.Definitions.TryGetType(obj.TypeCrc, out var definition);
                if (EffectClass.Name(definition.ClassNameCrc) == kind)
                    return new EffectObjectOverride { GroupId = group, ObjectIndex = index, Definition = definition, Tasks = obj.Tasks };
            }
            throw new InvalidOperationException($"Group {group} has no {kind}");
        }

        private static void HideOtherObjects(EffectResources resources, EffectOverrides edits, EffectObjectOverride selected)
        {
            edits.Objects.Add(selected);
            for (int i = 0; i < resources.Definitions.Groups[selected.GroupId].Objects.Length; i++)
                if (i != selected.ObjectIndex)
                    edits.Objects.Add(new EffectObjectOverride { GroupId = selected.GroupId, ObjectIndex = i, Hidden = true });
        }

        [TestCase(".cvd")]
        [TestCase(".unsupported")]
        public void ModelDiagnosisRejectsMissingAndUnknownFormats(string extension)
        {
            using var resources = Open("PAL3");
            var edits = ScriptableObject.CreateInstance<EffectOverrides>();
            try
            {
                var edit = Object(resources, 173, "model");
                edit.Definition.TextureName = "effect\\missing-review-model" + extension;
                edits.Objects.Add(edit);
                Assert.That(resources.Diagnose(173, edits).Any(e => e.Contains(edit.Definition.TextureName)), Is.True);
                Assert.That(resources.Diagnose(173), Is.Empty, "Override failures must not poison the original cache");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(edits);
            }
        }

        [Test]
        public void CvdDiagnosisIncludesNestedModelTextures()
        {
            using var resources = Open("PAL3");
            var d = Object(resources, 173, "model").Definition;
            var node = Geometries(resources.Model(d.TextureName).RootNodes).First();
            node.Mesh.MeshSections[0].Material.TextureFileNames[0] = "missing-review-nested-texture.tga";
            Assert.That(resources.Diagnose(173).Any(e => e.Contains("missing-review-nested-texture.tga")), Is.True);
        }

        private static IEnumerable<CvdGeometryNode> Geometries(IEnumerable<CvdGeometryNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.IsGeometryNode)
                    yield return node;
                foreach (var child in Geometries(node.Children))
                    yield return child;
            }
        }

        [Test]
        public void PolDiagnosisAllowsAnEmptyTextureSlot()
        {
            using var resources = Open("PAL3A");
            var d = Object(resources, 157, "model").Definition;
            resources.PolModel(d.TextureName).Meshes[0].Textures[0].Material.TextureFileNames[0] = "";
            Assert.That(resources.Diagnose(157), Is.Empty);
        }

        [Test]
        public void LivePolModelRetainsItsAuxiliaryTextureWhenResourcesAreTrimmed()
        {
            using var resources = Open("PAL3A");
            var edits = ScriptableObject.CreateInstance<EffectOverrides>();
            var root = new GameObject("POL lightmap lifetime");
            try
            {
                HideOtherObjects(resources, edits, Object(resources, 157, "model"));
                var player = root.AddComponent<EffectPlayer>();
                player.AutoAdvance = false;
                player.Initialize(resources, 157, overrides: edits);
                player.Advance(0.5f);
                player.Render(null);
                Assert.That(player.Error, Is.Null);
                var renderers = root.GetComponentsInChildren<Renderer>();
                Assert.That(renderers, Is.Not.Empty);
                Texture main = renderers[0].sharedMaterial.mainTexture;
                Texture lightmap = resources.Texture("effect\\q08qiao.tga");
                foreach (var renderer in renderers)
                    foreach (var material in renderer.sharedMaterials)
                    {
                        Assert.That(material.HasProperty("_ShadowTex"), Is.True);
                        material.SetTexture("_ShadowTex", lightmap);
                        material.SetFloat("_HasShadowTex", 1);
                    }
                resources.TrimUnusedRenderAssets(new[] { root });
                Assert.That(main != null, Is.True, "Live model main texture was released");
                Assert.That(lightmap != null, Is.True, "Live model auxiliary texture was released");
                UnityEngine.Object.DestroyImmediate(root);
                resources.TrimUnusedRenderAssets(Array.Empty<GameObject>());
                Assert.That(main == null && lightmap == null, Is.True, "Unreferenced model textures were retained");
            }
            finally
            {
                if (root != null)
                    UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(edits);
            }
        }

        [Test]
        public void ExplosiveSubdivisionsUseTheOriginalFloatToIntTruncation()
        {
            using var resources = Open("PAL3A");
            var edits = ScriptableObject.CreateInstance<EffectOverrides>();
            var root = new GameObject("Explosive subdivisions");
            try
            {
                var edit = Object(resources, 173, "explosive");
                edit.Definition.RotationAngle = 1.9f;
                edit.Definition.DivisionCount = 2.9f;
                edit.Tasks = new[] { new EffectTask { IsValid = true, StartTime = -1, Duration = 1 } };
                HideOtherObjects(resources, edits, edit);
                var player = root.AddComponent<EffectPlayer>();
                player.AutoAdvance = false;
                player.Initialize(resources, 173, overrides: edits);
                player.AdvanceFrame(0.1f);
                player.Render(null);
                Assert.That(player.Error, Is.Null);
                Assert.That(player.QuadCount, Is.EqualTo(2), "C++ truncates 1.9 x 2.9 to 1 x 2");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(edits);
            }
        }
    }
}
