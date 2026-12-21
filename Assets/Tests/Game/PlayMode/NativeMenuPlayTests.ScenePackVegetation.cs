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

    public sealed partial class NativeMenuPlayTests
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
