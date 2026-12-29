// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if UNITY_EDITOR
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Actor.Controllers;
    using Core.Command.SceCommands;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Scene;
    using Scene.Details;
    using Script;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed partial class ScenePlayTests : PlayTestBase
    {
        // Same single-triangle fixture as the Studio exporter and edition tests.
        private const string HerbFixture = "AQAAAEwAAAABAAAAAQAAAAVHcmFzcwMAAAADAAAAAAAAAAAAAAAAAAAAIIBAAAAAgD8AAAAAAAAAACCAQAAAAAAAAACAPwAAAAAggEAAAAABAAIAAQAAAAAA//8BAAAAgD8AAABAAABAQAAEACDI";

        [Test]
        public void ScenePackHerbBedMatchesStudioEncoding()
        {
            var data = Convert.FromBase64String(HerbFixture);
            var rows = new[] { "PAL3/m01/1/0/grass.tga/0" };
            var library = new HerbLibrary(data, rows);
            var plant = library.Beds.Single().Plants.Single();
            Assert.AreEqual(new Vector3(1, 2, 3), plant.Root);
            Assert.AreEqual(1f, plant.Scale);
            Assert.AreEqual("Grass", library.Models.Names[plant.Variant]);
            Assert.AreEqual(32, plant.Angle);
            Assert.AreEqual(200, plant.Tone);
            data[^3] = 1;
            Assert.Throws<InvalidDataException>(() => new HerbLibrary(data, rows));
            data[^3] = 0;
            data[^4] = 0;
            Assert.Throws<InvalidDataException>(() => new HerbLibrary(data, rows));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void ScenePackCanopyKeepsAuthoredStyleAcrossDistances(int style)
        {
            if (!SystemInfo.supportsInstancing)
            {
                Assert.Ignore("Canopy rendering requires GPU instancing.");
            }
            var root = new GameObject("Canopy test");
            var layer = root.AddComponent<SceneDetailLayer>();
            var camera = new GameObject("Canopy camera").AddComponent<UnityEngine.Camera>();
            camera.enabled = false;
            var target = RenderTexture.GetTemporary(128, 128, 24);
            try
            {
                camera.targetTexture = target;
                var model = root.AddComponent<PolyModelRenderer>();
                var atlas = layer.Own(new Texture2D(32, 32));
                const string texture = "test.tga";
                typeof(PolyModelRenderer).GetField("_textureCache", Members).SetValue(model,
                    new Dictionary<string, ITexture2D> { [texture] = new UnityTexture2D(atlas) });
                var source = root.AddComponent<MeshRenderer>();
                source.sharedMaterial = layer.Own(new Material(Shader.Find("Unlit/Texture")) { mainTexture = atlas });

                // A fir trunk is identified by its 40 faces. Give the three styles
                // distinct triangle counts so a distance downgrade changes the draw.
                var part = new PolTexture
                {
                    Material = new GameBoxMaterial { TextureFileNames = new[] { texture } },
                    BlendFlag = GameBoxBlendFlag.AlphaBlend,
                    GameBoxTriangles = Enumerable.Range(0, 120).Select(i => i % 3).ToArray()
                };
                var points = new[] { Vector3.zero, Vector3.right, Vector3.up * 8 };
                var node = new PolMesh
                {
                    VertexInfo = new PolVertexInfo { GameBoxPositions = points.Select(p => p.ToGameBoxPosition()).ToArray() },
                    Textures = new[] { part }
                };
                var pol = new PolFile(1, Array.Empty<PolGeometryNode>(), new[] { node }, Array.Empty<TagNode>());
                var library = new ScenePackModels.Model[15];
                for (int i = 0; i < 3; i++)
                {
                    library[(int)SceneCanopy.Family.Fir * 3 + i] = new ScenePackModels.Model
                    {
                        Positions = points,
                        Uv = new Vector2[3],
                        Colors = new UnityEngine.Color32[3],
                        Indices = part.GameBoxTriangles.Take(3 * (i + 1)).ToArray()
                    };
                }
                var row = $"{Constants.GameConstants.AppName}/m01/1/0/{texture}/Fir/1/1";
                var rule = new ScenePackRule { treeQuality = style, canopy = new SceneCanopy(library, new[] { row }) };
                var info = new ScnSceneInfo { CityName = "m01", Model = "1" };
                var forest = root.AddComponent<SceneDetailForest>();
                forest.enabled = false;
                forest.PrepareCanopy(layer, model, pol, info, rule);
                Assert.AreEqual(1, forest.Count);
                forest.enabled = true;
                foreach (float distance in new[] { 12f, 120f, 12f })
                {
                    camera.transform.position = new Vector3(0, 5, -distance);
                    camera.Render();
                    Assert.AreEqual(1, forest.DrawnBatches);
                    Assert.AreEqual(style + 1, forest.DrawnTriangles);
                }
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(camera.gameObject);
                layer.Retire();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ScenePackPlayerTrailResetsOnSwitchPortalAndFade()
        {
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
            var player = scene.GetActorGameEntity(0);
            var other = scene.GetActorGameEntity(1);
            var movement = player.GetComponent<ActorMovementController>();
            var origin = player.Transform.Position;
            var otherOrigin = other.Transform.Position;
            other.Transform.Position = origin + Vector3.right;
            var root = new GameObject("Player-only vegetation");
            var layer = root.AddComponent<SceneDetailLayer>();
            try
            {
                // No instance buffer, even on machines that support instancing.
                var material = layer.CreateMaterial("Foliage");
                typeof(SceneDetailLayer).GetField("_material", Members).SetValue(layer, material);
                typeof(SceneDetailLayer).GetField("_hasBendablePlants", Members).SetValue(layer, true);
                var camera = root.AddComponent<UnityEngine.Camera>();
                camera.enabled = false;
                camera.transform.position = origin + Vector3.back * 10;

                Vector4 Sample(int id)
                {
                    layer.UpdatePlantTrails(scene, camera, id, 1f / 60);
                    return material.GetVector("_PlantFoot");
                }

                Assert.That(Sample(0).x, Is.EqualTo(origin.x));
                Assert.That(Sample(1).x, Is.EqualTo(other.Transform.Position.x));
                Assert.That(Sample(0).x, Is.EqualTo(origin.x), "A stationary leader must replace the previous footprint.");
                Sample(1);
                player.Transform.Position = origin + Vector3.right * 1.5f;
                Assert.That(Sample(0).w, Is.EqualTo(1f), "Changing leaders must not join their paths.");

                Assert.IsTrue(movement.PortalToPosition(origin, movement.GetCurrentLayerIndex(), true));
                Assert.That(Sample(0).w, Is.EqualTo(1f), "Even a short portal starts a new trail.");
                var scale = player.Transform.LocalScale;
                try
                {
                    player.Transform.LocalScale = Vector3.zero;
                    Assert.That(Sample(0), Is.EqualTo(Vector4.zero), "An actor scaled to zero must not bend plants.");
                }
                finally
                {
                    player.Transform.LocalScale = scale;
                }
                Assert.That(Sample(0).w, Is.EqualTo(1f));
                Assert.That(Sample(1).w, Is.EqualTo(1f));
                Pal3.Instance.Execute(new ActorFadeInCommand(1));
                Assert.That(Sample(1), Is.EqualTo(Vector4.zero), "The first fade-in frame is fully transparent.");
            }
            finally
            {
                Object.Destroy(root);
                player.Transform.Position = origin;
                other.Transform.Position = otherOrigin;
                Pal3.Instance.Execute(new ActorActivateCommand(1, 0));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ScenePackPlantGridFollowsVisibleActorsAndReleasesItsBuffer()
        {
            if (!SystemInfo.supportsInstancing || !SystemInfo.supportsComputeShaders ||
                SystemInfo.graphicsShaderLevel < 45 || SystemInfo.maxComputeBufferInputsVertex < 3)
            {
                Assert.Ignore("Multiple plant trails require a third vertex buffer.");
            }
            yield return BootAndEnter();
            var scene = Get<SceneManager>().GetCurrentScene();
            Pal3.Instance.Execute(new ActorActivateCommand(1, 1));
            var player = scene.GetActorGameEntity(0);
            var other = scene.GetActorGameEntity(1);
            var origin = player.Transform.Position;
            var otherOrigin = other.Transform.Position;
            var root = new GameObject("Plant grid");
            var layer = root.AddComponent<SceneDetailLayer>();
            GraphicsBuffer buffer;
            try
            {
                var material = layer.CreateMaterial("Foliage");
                var properties = new MaterialPropertyBlock();
                typeof(SceneDetailLayer).GetField("_material", Members).SetValue(layer, material);
                typeof(SceneDetailLayer).GetField("_properties", Members).SetValue(layer, properties);
                typeof(SceneDetailLayer).GetField("_hasBendablePlants", Members).SetValue(layer, true);
                var camera = root.AddComponent<UnityEngine.Camera>();
                camera.enabled = false;
                camera.farClipPlane = 30;
                // Isolate the two walkers from any other actors in the scene.
                var center = Vector3.one * 1000;
                camera.transform.position = center + Vector3.back * 10;
                player.Transform.Position = center;
                other.Transform.Position = center + Vector3.right;

                void Sample() => layer.UpdatePlantTrails(scene, camera, 0, 1f / 60);

                Sample();
                Assert.IsTrue(material.IsKeywordEnabled("PAL3_TRAIL_GRID"));
                buffer = (GraphicsBuffer)Field(layer, "_plantGrid");
                Assert.IsTrue(buffer.IsValid());
                other.Transform.Position += Vector3.right * 100;
                Sample();
                Assert.IsFalse(material.IsKeywordEnabled("PAL3_TRAIL_GRID"));
                Assert.That(properties.GetVector("_PlantFoot").w, Is.EqualTo(1f));
                player.Transform.Position += Vector3.right * 100;
                Sample();
                Assert.That(properties.GetVector("_PlantFoot"), Is.EqualTo(Vector4.zero));
                player.Transform.Position = center;
                other.Transform.Position = center + Vector3.right;
                Sample();
                Assert.IsTrue(material.IsKeywordEnabled("PAL3_TRAIL_GRID"));
                layer.enabled = false;
                Assert.IsFalse(material.IsKeywordEnabled("PAL3_TRAIL_GRID"));
            }
            finally
            {
                layer.Retire();
                player.Transform.Position = origin;
                other.Transform.Position = otherOrigin;
                Pal3.Instance.Execute(new ActorActivateCommand(1, 0));
            }
            yield return null;
            Assert.IsFalse(buffer.IsValid());
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator ScenePackVegetationRestoresVisibleInstancesAfterCulling()
        {
            if (!SystemInfo.supportsInstancing || !SystemInfo.supportsComputeShaders ||
                SystemInfo.graphicsShaderLevel < 45 || SystemInfo.maxComputeBufferInputsVertex < 2)
            {
                Assert.Ignore("This test exercises the structured instance buffer.");
            }
            yield return BootAndEnter();
            var settings = Get<GameSettings>();
            bool toon = settings.ToonRendering;
            bool details = settings.ToonSceneDetails;
            var camera = new GameObject("Vegetation camera").AddComponent<UnityEngine.Camera>();
            camera.enabled = false;
            var target = RenderTexture.GetTemporary(320, 180, 24);
            try
            {
                settings.ToonRendering = settings.ToonSceneDetails = true;
#if PAL3
                var scene = Get<SceneManager>().LoadScene("q01", "b");
                var center = new Vector3(-115.16f, 5.77f, 11.43f);
#elif PAL3A
                var scene = Get<SceneManager>().LoadScene("q09", "b");
                var center = new Vector3(-116.38f, 5.76f, 16.5f);
#endif
                Call(Get<ScriptManager>(), "ClearScripts");
                Assert.IsTrue(Get<GameStateManager>().TryGoToState(GameState.Debug));
                yield return null;

                var layer = scene.DetailLayer;
                Assert.IsTrue(layer.isActiveAndEnabled);
                Assert.Greater(layer.GetComponent<SceneDetailHerbs>().Count, 0);
                var forests = layer.GetComponents<SceneDetailForest>();
                Assert.AreEqual(2, forests.Count(f => f.Count > 0 && f.SculptFaces > 0), "Expected both tree and bamboo geometry");
                Assert.IsEmpty(layer.GetComponentsInChildren<LODGroup>(true));
                var batches = ((IList)Field(layer, "_batches")).Cast<object>().ToArray();
                Assert.IsNotEmpty(batches);
                var visible = (GraphicsBuffer)Field(layer, "_visibleIndices");
                var cpu = (int[])Field(layer, "_indices");
                var gpu = new int[visible.count];
                camera.targetTexture = target;
                camera.fieldOfView = 19.646f;
                camera.aspect = 16f / 9;
                var rotation = Quaternion.Euler(30.37f, 135, 0);

                int[][] Render(float distance)
                {
                    camera.transform.SetPositionAndRotation(center + rotation * Vector3.back * distance, rotation);
                    camera.Render();
                    visible.GetData(gpu);
                    var snapshot = new int[batches.Length][];
                    for (int i = 0; i < batches.Length; i++)
                    {
                        var batch = batches[i];
                        Assert.AreEqual(1, ((Mesh)Field(batch, "_mesh")).subMeshCount);
                        int first = (int)Field(batch, "_first");
                        int end = i + 1 < batches.Length ? (int)Field(batches[i + 1], "_first") : visible.count;
                        int count = (int)Field(batch, "_count");
                        Assert.That(count, Is.InRange(0, end - first));
                        int previous = first - 1;
                        for (int j = first; j < first + count; j++)
                        {
                            if (gpu[j] != cpu[j] || gpu[j] <= previous || gpu[j] >= end)
                            {
                                Assert.Fail($"Invalid visible instance at batch {i}, slot {j}, distance {distance}");
                            }
                            previous = gpu[j];
                        }
                        snapshot[i] = gpu[first..(first + count)];
                    }
                    return snapshot;
                }

                var near = Render(46);
                Assert.IsTrue(near.Any(range => range.Length > 0));
                Assert.IsTrue(Render(150).Any(range => range.Length > 0));
                Assert.IsTrue(Render(camera.farClipPlane * 10).All(range => range.Length == 0));
                var restored = Render(46);
                for (int i = 0; i < near.Length; i++)
                {
                    CollectionAssert.AreEqual(near[i], restored[i], $"Batch {i} changed after re-entry");
                }
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(camera.gameObject);
                settings.ToonSceneDetails = details;
                settings.ToonRendering = toon;
            }
        }
    }
}
#endif
