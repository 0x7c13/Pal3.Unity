// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.ResourceBrowser.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Core.DataReader.Mv3;
    using Core.DataReader.Pol;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Game.Rendering;
    using Game.Rendering.Material;
    using Game.Rendering.Renderer;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.Rendering;
    using Object = UnityEngine.Object;
    using Color = Core.Primitives.Color;

    public sealed class ModelOpacityTests
    {
        private sealed class CountingFactory : IMaterialFactory
        {
            public readonly List<IMaterial> Materials = new();
            private readonly UnityMaterialFactory _factory = new();

            public IMaterial CreateMaterial(string shaderName)
            {
                IMaterial material = _factory.CreateMaterial(shaderName);
                Materials.Add(material);
                return material;
            }

            public IMaterial CreateMaterialFrom(IMaterial template)
            {
                IMaterial material = _factory.CreateMaterialFrom(template);
                Materials.Add(material);
                return material;
            }
        }

        private sealed class Textures : ITextureResourceProvider, IDisposable
        {
            private readonly UnityTexture2D _texture;

            public Textures(bool fullyOpaque = false)
            {
                var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                texture.SetPixel(0, 0, UnityEngine.Color.white);
                texture.Apply();
                _texture = new UnityTexture2D(texture, isFullyOpaque: fullyOpaque);
            }

            public string GetTexturePath(string name) => "opacity/" + name;

            public ITexture2D GetTexture(string name) => GetTexture(name, out _);

            public ITexture2D GetTexture(string name, out bool alpha)
            {
                alpha = name.StartsWith("alpha", StringComparison.Ordinal);
                return _texture;
            }

            public void Dispose() => _texture.Destroy();
        }

        private static readonly GameBoxVector3[] Vertices =
        {
            new(-10, -10, 0), new(0, 10, 0), new(10, -10, 0)
        };

        private static Mv3File Model() => new(4800, Array.Empty<Mv3AnimationEvent>(),
            new[] { new Mv3TagNode { Name = "tag_weapon1", TagFrames = new[] { new Mv3TagFrame { GameBoxRotation = new GameBoxQuaternion(0, 0, 0, 1) } } } },
            new[]
            {
                new Mv3Mesh
                {
                    Name = "body", Attributes = new[] { new Mv3Attribute { MaterialId = 0 } },
                    GameBoxTriangles = new[] { 0, 1, 2 }, NormalIndices = new[] { 0, 1, 2 }, NormalCount = 3,
                    Uvs = new[] { new GameBoxVector2(0, 0), new GameBoxVector2(0, 1), new GameBoxVector2(1, 0) },
                    KeyFrames = new[] { new Mv3AnimationKeyFrame { GameBoxVertices = Vertices } }
                }
            }, new[] { new GameBoxMaterial { TextureFileNames = new[] { "opaque.tga" } } });

        private static Mv3File PackedModel(GameBoxVector3[] end)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(new byte[] { (byte)'M', (byte)'V', (byte)'3', 0 });
            writer.Write(100);
            writer.Write(4800u);
            writer.Write(1); // material
            writer.Write(0); // tags
            writer.Write(1); // mesh
            writer.Write(0); // events
            writer.Write(new byte[68]); // colors and specular power
            byte[] texture = System.Text.Encoding.ASCII.GetBytes("opaque.tga");
            writer.Write(texture.Length);
            writer.Write(texture);
            writer.Write(new byte[12 + 64]); // remaining texture lengths and mesh name
            writer.Write(3);
            writer.Write(new byte[24]); // bounds
            writer.Write(2); // frames
            for (int frame = 0; frame < 2; frame++)
            {
                writer.Write(frame * 2400);
                // Rotate source order so this also checks the render-to-source remap.
                foreach (int source in new[] { 2, 0, 1 })
                {
                    GameBoxVector3 p = (frame == 0 ? Vertices : end)[source];
                    writer.Write((short)p.X);
                    writer.Write((short)p.Y);
                    writer.Write((short)p.Z);
                    writer.Write((ushort)0);
                }
            }
            writer.Write(0); // default UV
            writer.Write(1); // material groups
            writer.Write(0); // material index
            writer.Write(1); // triangles
            foreach (ushort index in new ushort[] { 1, 2, 0, 0, 0, 0 })
                writer.Write(index);
            writer.Write(0); // commands
            return new Mv3FileReader().ReadForPlayback(stream.ToArray(), 936);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void SampledMv3PositionsNormalsAndBoundsFollowThePoseIncludingWrap(bool toon, bool packed)
        {
            using var manager = new GameMaterialManager(new CountingFactory(), toon);
            using var textures = new Textures();
            var root = new GameObject("MV3 bounds");
            try
            {
                GameBoxVector3[] end = { new(1260, -10, 0), new(1270, 10, 20), new(1280, -10, 0) };
                var model = packed ? PackedModel(end) : Model();
                if (packed)
                {
                    Assert.That(model.Meshes[0].KeyFrames[0].GameBoxVertices, Is.Null);
                }
                else
                {
                    model.Meshes[0].KeyFrames = new[]
                    {
                        new Mv3AnimationKeyFrame { GameBoxVertices = Vertices },
                        new Mv3AnimationKeyFrame { GameBoxTick = 2400, GameBoxVertices = end }
                    };
                }
                var renderer = root.AddComponent<Mv3ModelRenderer>();
                renderer.Init(model, manager, textures, textureFactory: new UnityTextureFactory());
                Mesh mesh = root.GetComponentInChildren<MeshFilter>().sharedMesh;
                foreach (float time in new[] { 0f, .25f, .5f, .75f, 1f, .25f })
                {
                    renderer.SampleAnimation(time);
                    float weight = 1 - Mathf.Abs(time * 2 - 1);
                    const float scale = UnityPrimitivesConvertor.GameBoxMv3UnitToUnityUnit;
                    var expected = Vertices.Select((v, i) => Vector3.Lerp(v.ToUnityPosition(scale), end[i].ToUnityPosition(scale), weight)).ToArray();
                    Assert.That(mesh.vertices, Is.EqualTo(expected));
                    var bounds = new Bounds(expected[0], Vector3.zero);
                    foreach (var v in expected)
                        bounds.Encapsulate(v);
                    Assert.That(Vector3.Distance(mesh.bounds.center, bounds.center), Is.LessThan(1e-6f));
                    Assert.That(Vector3.Distance(mesh.bounds.size, bounds.size), Is.LessThan(1e-6f));
                    if (toon)
                    {
                        Vector3 normal = Vector3.Cross(expected[1] - expected[2], expected[0] - expected[2]).normalized;
                        foreach (var actual in mesh.normals)
                            Assert.That(Vector3.Distance(actual, normal), Is.LessThan(1e-6f));
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OppositeFacesAndUvSplitsStillRecoverTheFirstValidNormal()
        {
            var data = new MeshDataBuffer(4, 4, 0, 6)
            {
                VertexBuffer = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.zero },
                TriangleBuffer = new[] { 0, 1, 2, 3, 2, 1 }
            };
            data.RebuildNormalsBySourceVertex(new[] { 0, 1, 2, 0 }, new Vector3[3]);
            Assert.That(data.NormalBuffer, Is.All.EqualTo(Vector3.forward));
        }

        private static PolFile Weapon(GameBoxBlendFlag blend = GameBoxBlendFlag.Opaque, string texture = "opaque.tga") => new(1,
            new[] { new PolGeometryNode { Name = "weapon" } },
            new[]
            {
                new PolMesh
                {
                    VertexInfo = new PolVertexInfo
                    {
                        GameBoxPositions = Vertices, GameBoxNormals = new[] { new GameBoxVector3(0, 0, 1), new GameBoxVector3(0, 0, 1), new GameBoxVector3(0, 0, 1) },
                        Uvs = new[] { new[] { new GameBoxVector2(0, 0), new GameBoxVector2(0, 1), new GameBoxVector2(1, 0) } }
                    },
                    Textures = new[] { new PolTexture { BlendFlag = blend, Material = new GameBoxMaterial { TextureFileNames = new[] { texture } }, GameBoxTriangles = new[] { 0, 1, 2 } } }
                }
            }, Array.Empty<TagNode>());

        [TestCase(false)]
        [TestCase(true)]
        public void ToonAttachmentUsesCharacterFillAndOnlyReconstructsMissingNormals(bool authoredNormals)
        {
            using var manager = new GameMaterialManager(new UnityMaterialFactory(), true);
            using var textures = new Textures();
            var root = new GameObject("Attachment lighting");
            try
            {
                PolFile pol = Weapon();
                pol.Meshes[0].VertexFvfFlag = authoredNormals ? (uint)GameBoxVertexType.Normal : 0u;
                pol.Meshes[0].Textures[0].GameBoxTriangles = new[] { 0, 1, 2, 2, 1, 0 };
                var actor = root.AddComponent<Mv3ModelRenderer>();
                actor.Init(Model(), manager, textures, tagNodePolFile: pol, tagNodeTextureProvider: textures,
                    textureFactory: new UnityTextureFactory(), animateTagWater: false);
                var attachment = root.GetComponentInChildren<PolyModelRenderer>().GetComponentInChildren<MeshRenderer>();
                Mesh mesh = attachment.GetComponent<MeshFilter>().sharedMesh;
                if (authoredNormals)
                {
                    Assert.That(mesh.vertexCount, Is.EqualTo(3));
                    Assert.That(mesh.normals, Is.All.EqualTo(Vector3.forward));
                }
                else
                {
                    Assert.That(mesh.vertexCount, Is.EqualTo(6));
                    Vector3[] normals = mesh.normals;
                    Vector3[] vertices = mesh.vertices;
                    int[] triangles = mesh.triangles;
                    Assert.That(normals[0], Is.EqualTo(-normals[5]));
                    for (int i = 0; i < triangles.Length; i += 3)
                    {
                        Vector3 origin = vertices[triangles[i]];
                        Vector3 face = Vector3.Cross(vertices[triangles[i + 1]] - origin, vertices[triangles[i + 2]] - origin).normalized;
                        for (int j = 0; j < 3; j++)
                            Assert.That(normals[triangles[i + j]], Is.EqualTo(face));
                    }
                }
                foreach (float opacity in new[] { 1f, .4f, 1f })
                {
                    actor.SetOpacity(opacity);
                    foreach (Material material in attachment.sharedMaterials)
                        Assert.That(material.GetFloat("_IsCharacter"), Is.EqualTo(1f));
                }
                actor.Dispose();
                var sceneModel = root.AddComponent<PolyModelRenderer>();
                sceneModel.Render(pol, textures, manager, false, textureFactory: new UnityTextureFactory());
                Assert.That(sceneModel.GetComponentInChildren<MeshRenderer>().sharedMaterial.GetFloat("_IsCharacter"), Is.Zero);
                Assert.That(sceneModel.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount, Is.EqualTo(3));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ConsecutivePolUploadsKeepIndependentVerticesIndicesAndUvs()
        {
            using var manager = new GameMaterialManager(new CountingFactory(), true);
            using var textures = new Textures();
            var root = new GameObject("POL upload");
            try
            {
                var first = Weapon(GameBoxBlendFlag.AlphaBlend);
                var second = Weapon(GameBoxBlendFlag.AlphaBlend);
                second.Meshes[0].VertexInfo.GameBoxPositions = new GameBoxVector3[] { new(30, 0, 0), new(30, 10, 0), new(30, 0, 10) };
                second.Meshes[0].VertexInfo.Uvs[0][0] = new GameBoxVector2(.25f, .75f);
                second.Meshes[0].Textures[0].GameBoxTriangles = new[] { 0, 1, 2, 2, 1, 0 };
                var source = new PolFile(1, new[] { first.NodeDescriptions[0], second.NodeDescriptions[0] },
                    new[] { first.Meshes[0], second.Meshes[0] }, Array.Empty<TagNode>());
                root.AddComponent<PolyModelRenderer>().Render(source, textures, manager, true,
                    textureFactory: new UnityTextureFactory(), animateWater: false);
                Mesh[] meshes = root.GetComponentsInChildren<MeshFilter>().Select(f => f.sharedMesh).ToArray();
                Assert.That(meshes.Length, Is.EqualTo(2));
                Assert.That(meshes[0].vertices, Is.EqualTo(Vertices.ToUnityPositions()));
                Assert.That(meshes[1].vertices, Is.EqualTo(second.Meshes[0].VertexInfo.GameBoxPositions.ToUnityPositions()));
                Assert.That(meshes[0].triangles, Is.EqualTo(new[] { 2, 1, 0 }));
                Assert.That(meshes[1].triangles, Is.EqualTo(new[] { 0, 1, 2, 2, 1, 0 }));
                Assert.That(meshes[0].uv[0], Is.Not.EqualTo(meshes[1].uv[0]));
                Assert.That(meshes[0].uv2, Is.EqualTo(meshes[0].uv));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase("same")]
        [TestCase("texture")]
        [TestCase("scale")]
        [TestCase("offset")]
        [TestCase("threshold")]
        public void CutoutShadowsOnlyBatchWhenAllAlphaSamplingInputsMatch(string difference)
        {
            using var manager = new GameMaterialManager(new CountingFactory(), true);
            using var textures = new Textures();
            var root = new GameObject("Cutout shadows");
            var common = new Material(Shader.Find("Pal3/ToonCutout")) { mainTexture = Texture2D.whiteTexture };
            var other = new Material(common);
            try
            {
                switch (difference)
                {
                    case "texture":
                        other.mainTexture = Texture2D.blackTexture;
                        break;
                    case "scale":
                        other.mainTextureScale = new Vector2(2, 1);
                        break;
                    case "offset":
                        other.mainTextureOffset = new Vector2(0, .25f);
                        break;
                    case "threshold":
                        other.SetFloat("_Threshold", common.GetFloat("_Threshold") + .1f);
                        break;
                }

                var part = Weapon(GameBoxBlendFlag.AlphaBlend);
                var source = new PolFile(1, Enumerable.Repeat(part.NodeDescriptions[0], 5).ToArray(),
                    Enumerable.Repeat(part.Meshes[0], 5).ToArray(), Array.Empty<TagNode>());
                var model = root.AddComponent<PolyModelRenderer>();
                model.Render(source, textures, manager, true, textureFactory: new UnityTextureFactory(), animateWater: false);
                var originals = root.GetComponentsInChildren<MeshRenderer>();
                Assert.That(originals.Length, Is.EqualTo(5));
                for (int i = 0; i < originals.Length; i++)
                    originals[i].sharedMaterial = i == 4 ? other : common;
                model.BatchSceneShadows();
                var batch = root.GetComponentsInChildren<MeshRenderer>().Single(r => r.shadowCastingMode == ShadowCastingMode.ShadowsOnly);
                Assert.That(batch.GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.EqualTo(difference == "same" ? 15 : 12));
                Assert.That(originals.Take(4).All(r => r.shadowCastingMode == ShadowCastingMode.Off), Is.True);
                Assert.That(originals[4].shadowCastingMode, Is.EqualTo(difference == "same" ? ShadowCastingMode.Off : ShadowCastingMode.On));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(other);
                Object.DestroyImmediate(common);
            }
        }

        [TestCase(true, true, 1)]
        [TestCase(false, true, 0)]
        [TestCase(true, false, 0)]
        public void SceneShadowBatchesKeepVisibleMaterialsAndReleaseCombinedMeshes(bool toon, bool isStatic, int batches)
        {
            using var manager = new GameMaterialManager(new CountingFactory(), toon);
            using var textures = new Textures();
            var root = new GameObject("POL shadows");
            try
            {
                var part = Weapon(GameBoxBlendFlag.AlphaBlend);
                var source = new PolFile(1, Enumerable.Repeat(part.NodeDescriptions[0], 4).ToArray(),
                    Enumerable.Repeat(part.Meshes[0], 4).ToArray(), Array.Empty<TagNode>());
                var model = root.AddComponent<PolyModelRenderer>();
                model.Render(source, textures, manager, isStatic, textureFactory: new UnityTextureFactory(), animateWater: false);
                var originals = root.GetComponentsInChildren<MeshRenderer>();
                var materials = originals.SelectMany(r => r.sharedMaterials).ToArray();
                model.BatchSceneShadows();
                model.BatchSceneShadows();
                Assert.That(originals.Length, Is.EqualTo(4));
                Assert.That(originals.SelectMany(r => r.sharedMaterials), Is.EqualTo(materials));
                Assert.That(originals.All(r => r.shadowCastingMode == (batches > 0 ? ShadowCastingMode.Off : ShadowCastingMode.On)), Is.True);
                Mesh[] shadows = root.GetComponentsInChildren<MeshRenderer>()
                    .Where(r => r.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                    .Select(r => r.GetComponent<MeshFilter>().sharedMesh).ToArray();
                Assert.That(shadows.Length, Is.EqualTo(batches));
                Assert.That(shadows.Sum(m => m.vertexCount), Is.EqualTo(batches * 12));
                model.Dispose();
                Assert.That(shadows.All(mesh => mesh == null), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FullyOpaqueAlphaPolKeepsCutoutOrderingAndRestoresBlendForFades(bool toon)
        {
            var factory = new CountingFactory();
            using var manager = new GameMaterialManager(factory, toon);
            using var textures = new Textures(fullyOpaque: true);
            var root = new GameObject("Opaque alpha POL");
            try
            {
                var model = root.AddComponent<PolyModelRenderer>();
                model.Render(Weapon(GameBoxBlendFlag.AlphaBlend), textures, manager, false,
                    textureFactory: new UnityTextureFactory(), animateWater: false);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                Material cutout = renderer.sharedMaterials[0];
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(toon ? 1 : 2));
                Assert.That(cutout.renderQueue, Is.EqualTo(2000));
                int allocated = factory.Materials.Count;
                model.SetOpacity(.4f);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(2));
                Assert.That(renderer.sharedMaterials.All(material => material.GetFloat("_Threshold") == 2), Is.True);
                model.SetOpacity(1);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(toon ? 1 : 2));
                Assert.That(renderer.sharedMaterials[0], Is.SameAs(cutout));
                Assert.That(factory.Materials.Count, Is.EqualTo(allocated));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WhiteSceneVerticesBatchWithUncoloredGeometry(bool toon)
        {
            using var manager = new GameMaterialManager(new UnityMaterialFactory(), toon);
            using var textures = new Textures(fullyOpaque: true);
            var root = new GameObject("White scene POL");
            try
            {
                var part = Weapon();
                var white = part.Meshes[0];
                white.VertexFvfFlag |= GameBoxVertexType.Diffuse;
                white.VertexInfo.DiffuseColors = Enumerable.Repeat(Core.Primitives.Color32.White, Vertices.Length).ToArray();
                var pol = new PolFile(1, new[] { part.NodeDescriptions[0], part.NodeDescriptions[0] },
                    new[] { white, part.Meshes[0] }, Array.Empty<TagNode>());
                root.AddComponent<PolyModelRenderer>().Render(pol, textures, manager, true,
                    textureFactory: new UnityTextureFactory(), animateWater: false);
                var meshes = root.GetComponentsInChildren<MeshFilter>();
                Assert.That(meshes.Length, Is.EqualTo(1));
                Assert.That(meshes[0].sharedMesh.vertexCount, Is.EqualTo(2 * Vertices.Length));
                Assert.That(meshes[0].sharedMesh.colors32, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OpaqueAndBlendedGroupsSharingVerticesKeepIndependentFadeAlpha(bool opaqueFirst)
        {
            using var manager = new GameMaterialManager(new UnityMaterialFactory(), true);
            using var textures = new Textures(fullyOpaque: true);
            var root = new GameObject("Shared POL vertices");
            try
            {
                var source = Weapon();
                var opaque = source.Meshes[0].Textures[0];
                var blended = opaque;
                blended.BlendFlag = GameBoxBlendFlag.AlphaBlend;
                source.Meshes[0].Textures = opaqueFirst ? new[] { opaque, blended } : new[] { blended, opaque };
                source.Meshes[0].VertexFvfFlag |= GameBoxVertexType.Diffuse;
                source.Meshes[0].VertexInfo.DiffuseColors = new Core.Primitives.Color32[]
                {
                    new(224, 32, 16, 0), new(224, 32, 16, 80), new(224, 32, 16, 255)
                };

                var model = root.AddComponent<PolyModelRenderer>();
                model.Render(source, textures, manager, false, textureFactory: new UnityTextureFactory(), animateWater: false);
                var meshes = root.GetComponentsInChildren<MeshFilter>();
                Assert.That(meshes.Length, Is.EqualTo(2));
                foreach (float opacity in new[] { 1f, .99f, .5f, 1f })
                {
                    model.SetOpacity(opacity);
                    Assert.That(meshes[opaqueFirst ? 0 : 1].sharedMesh.colors32,
                        Is.EqualTo(Enumerable.Repeat(new UnityEngine.Color32(224, 32, 16, 255), 3)));
                    Assert.That(meshes[opaqueFirst ? 1 : 0].sharedMesh.colors32.Select(color => (int)color.a),
                        Is.EquivalentTo(new[] { 0, 80, 255 }));
                }
                Assert.That(source.Meshes[0].VertexInfo.DiffuseColors[0].A, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SharedOpaqueTextureDoesNotHideVertexAlpha(bool translucentFirst)
        {
            using var manager = new GameMaterialManager(new UnityMaterialFactory(), true);
            using var textures = new Textures(fullyOpaque: true);
            var root = new GameObject("Vertex alpha POL");
            try
            {
                var part = Weapon(GameBoxBlendFlag.AlphaBlend);
                var white = Core.Primitives.Color32.White;
                PolMesh MakeMesh(bool translucent)
                {
                    var mesh = part.Meshes[0];
                    mesh.VertexFvfFlag = GameBoxVertexType.Diffuse;
                    mesh.VertexInfo.DiffuseColors = new[] { white, white, new Core.Primitives.Color32(224, 32, 16, translucent ? (byte)80 : byte.MaxValue) };
                    return mesh;
                }

                var pol = new PolFile(1, new[] { part.NodeDescriptions[0], part.NodeDescriptions[0] },
                    new[] { MakeMesh(translucentFirst), MakeMesh(!translucentFirst) }, Array.Empty<TagNode>());
                var model = root.AddComponent<PolyModelRenderer>();
                model.Render(pol, textures, manager, true, textureFactory: new UnityTextureFactory(), animateWater: false);
                model.SetOpacity(.5f);
                model.SetOpacity(1f);
                var renderers = root.GetComponentsInChildren<MeshRenderer>();
                Assert.That(renderers.Length, Is.EqualTo(2));
                var gradient = renderers[translucentFirst ? 0 : 1].GetComponent<MeshFilter>().sharedMesh.colors32;
                Assert.That(gradient.Select(c => (int)c.a), Is.EquivalentTo(new[] { 255, 255, 80 }));
                Assert.That(renderers[0].sharedMaterials.Length, Is.EqualTo(translucentFirst ? 2 : 1));
                Assert.That(renderers[1].sharedMaterials.Length, Is.EqualTo(translucentFirst ? 1 : 2));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OpaqueAlphaOptimizationReevaluatesTextureChangesAndRetainsUnknownCoverage()
        {
            using var manager = new GameMaterialManager(new UnityMaterialFactory(), true);
            using var textures = new Textures(fullyOpaque: true);
            var unknown = new UnityTexture2D(new Texture2D(1, 1));
            try
            {
                ITexture2D opaque = textures.GetTexture("opaque");
                using var model = new RenderModelOpacity(manager, RendererType.Pol, ("opaque", opaque), default,
                    Color.White, GameBoxBlendFlag.AlphaBlend, allowOpaqueAlphaOptimization: true);
                model.SetOpacity(1);
                Assert.That(model.Materials.Length, Is.EqualTo(1));
                model.ChangeTexture("missing", null);
                Assert.That(model.Materials.Length, Is.EqualTo(2));
                model.ChangeTexture("unknown", unknown);
                Assert.That(model.Materials.Length, Is.EqualTo(2));
                model.SetOpacity(.5f);
                model.ChangeTexture("opaque", opaque);
                Assert.That(model.Materials.Length, Is.EqualTo(2));
                model.SetOpacity(1);
                Assert.That(model.Materials.Length, Is.EqualTo(1));
            }
            finally
            {
                unknown.Destroy();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ContinuousFadeKeepsMaterialsPooledAndWeaponOpacityAcrossRebuilds(bool toon)
        {
            var factory = new CountingFactory();
            using var manager = new GameMaterialManager(factory, toon);
            using var textures = new Textures();
            var root = new GameObject("Opacity lifecycle");
            try
            {
                var renderer = root.AddComponent<Mv3ModelRenderer>();
                renderer.SetOpacity(0.44f);
                renderer.Init(Model(), manager, textures, tagNodePolFile: Weapon(), tagNodeTextureProvider: textures,
                    textureFactory: new UnityTextureFactory(), animateTagWater: false);
                AssertFade(root, 0.44f, 2);
                int allocated = factory.Materials.Count;
                for (int cycle = 0; cycle < 4; cycle++)
                {
                    for (int step = 0; step <= 50; step++)
                        renderer.SetOpacity(step / 50f);
                    renderer.SetOpacity(0.44f);
                    AssertFade(root, 0.44f, 2);
                }
                Assert.That(factory.Materials.Count, Is.EqualTo(allocated), "A fade must reuse its material pair.");
                renderer.ChangeTexture("alpha.tga");
                AssertFade(root, 0.44f, 2);
                renderer.ChangeTexture("opaque2.tga");
                AssertFade(root, 0.44f, 2);
                renderer.Init(Model(), manager, textures, tagNodePolFile: Weapon(), tagNodeTextureProvider: textures,
                    textureFactory: new UnityTextureFactory(), animateTagWater: false);
                AssertFade(root, 0.44f, 2);
                renderer.SetOpacity(1f);
                Assert.That(root.GetComponentsInChildren<MeshRenderer>().All(mesh => mesh.sharedMaterials.Length == 1), Is.True);
                renderer.Dispose();
                Assert.That(root.GetComponentsInChildren<MeshFilter>(), Is.Empty);
                renderer.Dispose();
                manager.Dispose();
                Assert.That(factory.Materials.All(material => material.IsNativeObjectDisposed), Is.True);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AlphaTextureCutoutIsDisabledDuringFadeAndRestoredAtFullOpacity(bool toon)
        {
            using var manager = new GameMaterialManager(new UnityMaterialFactory(), toon);
            using var textures = new Textures();
            var root = new GameObject("Alpha opacity");
            try
            {
                var renderer = root.AddComponent<PolyModelRenderer>();
                renderer.Render(Weapon(GameBoxBlendFlag.AlphaBlend), textures, manager, false,
                    tintColor: new Color(0.5f, 0.6f, 0.7f, 0.8f), textureFactory: new UnityTextureFactory(), animateWater: false);
                Material[] materials = root.GetComponentInChildren<MeshRenderer>().sharedMaterials;
                float[] thresholds = materials.Select(material => material.GetFloat("_Threshold")).ToArray();
                renderer.SetOpacity(0.44f);
                Assert.That(materials.All(material => material.GetFloat("_Threshold") == 2f), Is.True);
                Assert.That(materials.All(material => Math.Abs(material.GetColor("_TintColor").a - 0.352f) < 0.0001f), Is.True);
                renderer.SetOpacity(1f);
                Assert.That(materials.Select(material => material.GetFloat("_Threshold")), Is.EqualTo(thresholds));
                Assert.That(materials[0].GetColor("_TintColor").r, Is.EqualTo(0.5f));
                Assert.That(materials[0].GetColor("_TintColor").a, Is.EqualTo(0.8f));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SelectionReleasesItsOwnPropertyBlockAndPreservesExistingLighting(bool existing)
        {
            using var manager = new GameMaterialManager(new UnityMaterialFactory(), true);
            using var textures = new Textures();
            var root = new GameObject("Selection batching") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var model = root.AddComponent<Mv3ModelRenderer>();
                model.Init(Model(), manager, textures);
                MeshRenderer renderer = root.GetComponentInChildren<MeshRenderer>();
                if (existing)
                {
                    var lighting = new MaterialPropertyBlock();
                    lighting.SetFloat("_GbLightCount", 2);
                    renderer.SetPropertyBlock(lighting);
                }
                model.SetSelectionLuminance(-1);
                Assert.That(renderer.HasPropertyBlock(), Is.EqualTo(existing));
                model.SetSelectionLuminance(.8f);
                Assert.That(renderer.HasPropertyBlock(), Is.True);
                model.SetOpacity(.44f);
                model.SetSelectionLuminance(.35f);
                var pulse = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(pulse);
                Assert.That(pulse.GetFloat("_BattleSelection"), Is.EqualTo(.35f));
                model.SetSelectionLuminance(-1);
                Assert.That(renderer.HasPropertyBlock(), Is.EqualTo(existing));
                var restored = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(restored);
                if (existing)
                    Assert.That(restored.GetFloat("_GbLightCount"), Is.EqualTo(2));
                model.Dispose();
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OpacityRejectsNonFiniteValuesAndClampsFiniteValues()
        {
            var root = new GameObject("Opacity bounds");
            try
            {
                var renderer = root.AddComponent<Mv3ModelRenderer>();
                Assert.Throws<ArgumentOutOfRangeException>(() => renderer.SetOpacity(float.NaN));
                Assert.Throws<ArgumentOutOfRangeException>(() => renderer.SetOpacity(float.PositiveInfinity));
                Assert.DoesNotThrow(() => renderer.SetOpacity(-1f));
                Assert.DoesNotThrow(() => renderer.SetOpacity(2f));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WaterFadeSurvivesPolRerenderAndReleasesItsGeometry(bool toon)
        {
            var factory = new CountingFactory();
            using var manager = new GameMaterialManager(factory, toon);
            using var textures = new Textures();
            var root = new GameObject("Water opacity");
            try
            {
                var renderer = root.AddComponent<PolyModelRenderer>();
                renderer.SetOpacity(0.44f);
                for (int i = 0; i < 3; i++)
                {
                    renderer.Render(Weapon(texture: "w0001.dds"), textures, manager, false,
                        textureFactory: new UnityTextureFactory(), animateWater: false);
                    Assert.That(root.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(1));
                    Material material = root.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                    Assert.That(material.GetFloat("_Alpha"), Is.EqualTo(0.44f).Within(0.00001f));
                }
                Assert.That(factory.Materials.Count, Is.EqualTo(5), "Re-render must reuse the returned water material.");
                renderer.Dispose();
                Assert.That(root.transform.childCount, Is.Zero);
                manager.Dispose();
                Assert.That(factory.Materials.All(material => material.IsNativeObjectDisposed), Is.True);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void AssertFade(GameObject root, float opacity, int count)
        {
            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>();
            Assert.That(renderers, Has.Length.EqualTo(count));
            foreach (MeshRenderer renderer in renderers)
            {
                Assert.That(renderer.sharedMaterials, Has.Length.EqualTo(2));
                foreach (Material material in renderer.sharedMaterials)
                {
                    Assert.That(material.GetColor("_TintColor").a, Is.EqualTo(opacity).Within(0.00001f));
                    Assert.That(material.GetFloat("_Threshold"), Is.EqualTo(2f));
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [Category("ResourceBrowserLocalData")]
        public void RealActorAndWeaponFadeToBackgroundInBothMaterialStyles(bool toon)
        {
            string variant = ResourceBrowserWindow.Variant;
            string dataRoot = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT") ??
                Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", variant));
            if (!Directory.Exists(dataRoot))
                Assert.Ignore("Local game data is unavailable: " + dataRoot);
            using var catalog = ResourceCatalog.Load(dataRoot, 936, variant);
            var actorModel = catalog.Entries.Where(entry => entry.Extension == ".mv3")
                .Select(entry => (entry, model: (Mv3File)ResourceFormats.Read(entry, catalog.Read(entry), catalog.Codepage)))
                .First(value => value.model.TagNodes.Any(tag => tag.Name.Equals("tag_weapon1", StringComparison.OrdinalIgnoreCase) || tag.Name.Equals("tag_weapon2", StringComparison.OrdinalIgnoreCase)));
            ResourceEntry actor = actorModel.entry;
            Mv3File model = actorModel.model;
            // Exercise a hand-held model without authored normals in each game.
#if PAL3
            const string weaponName = "JT13";
#elif PAL3A
            const string weaponName = "WHA";
#endif
            ResourceEntry weaponEntry = catalog.Find(Core.Contract.Constants.FileConstants.GetWeaponModelFileVirtualPath(weaponName));
            var weapon = (PolFile)ResourceFormats.Read(weaponEntry, catalog.Read(weaponEntry), catalog.Codepage);
            using var preview = new ResourceModelPreview(catalog, toon);
            GameObject target = preview.CreateObject("Opacity actor");
            Mv3ModelRenderer renderer = preview.SetVertexModel(target, actor.Path, model, weaponEntry.Path, weapon);
            var attachment = target.GetComponentInChildren<PolyModelRenderer>();
            Assert.That(attachment, Is.Not.Null, "The real tag hierarchy must include its weapon.");
            if (toon)
            {
                Vector3[] normals = attachment.GetComponentInChildren<MeshFilter>().sharedMesh.normals;
                Assert.That(normals.Any(normal => normal.y > .5f), Is.True);
                Assert.That(normals.Any(normal => normal.y < -.5f), Is.True);
            }
            TestContext.WriteLine(variant + ": actor=" + actor.Path + "; weapon=" + weaponEntry.Path + "; toon=" + toon);
            preview.Frame();
            renderer.SetOpacity(1f);
            UnityEngine.Color32[] opaque = Read(preview);
            renderer.SetOpacity(0f);
            UnityEngine.Color32[] background = Read(preview);
            MeshRenderer[] meshes = target.GetComponentsInChildren<MeshRenderer>();
            foreach (MeshRenderer mesh in meshes)
                mesh.enabled = false;
            UnityEngine.Color32[] empty = Read(preview);
            Assert.That(background.Zip(empty, (a, b) => Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b)).Sum(),
                Is.LessThan(64), "Zero opacity must match the empty background.");
            foreach (MeshRenderer mesh in meshes)
                mesh.enabled = true;
            renderer.SetOpacity(0.44f);
            UnityEngine.Color32[] faded = Read(preview);
            Material[] fadedMaterials = target.GetComponentsInChildren<MeshRenderer>()
                .SelectMany(mesh => mesh.sharedMaterials).ToArray();
            for (int step = 0; step < 204; step++)
                renderer.SetOpacity(step % 51 / 50f);
            renderer.SetOpacity(0.44f);
            Assert.That(target.GetComponentsInChildren<MeshRenderer>().SelectMany(mesh => mesh.sharedMaterials),
                Is.EqualTo(fadedMaterials), "Continuous real-model fading must reuse the same materials.");
            Assert.That(Read(preview), Is.EqualTo(faded), "Repeated fading must produce the same pixels.");
            long Distance(UnityEngine.Color32[] pixels) => pixels.Zip(background, (a, b) =>
                (long)Math.Abs(a.r - b.r) + Math.Abs(a.g - b.g) + Math.Abs(a.b - b.b)).Sum();
            Assert.That(Distance(opaque), Is.GreaterThan(1000), actor.Path);
            Assert.That(Distance(faded), Is.GreaterThan(100).And.LessThan(Distance(opaque)), actor.Path);
            TestContext.WriteLine("opaqueDiff=" + Distance(opaque) + "; faded044Diff=" + Distance(faded));
            string output = Environment.GetEnvironmentVariable("PAL3_OPACITY_QA_ROOT");
            if (!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                foreach (var sample in new[] { ("opaque", opaque), ("invisible044", faded), ("zero", background) })
                {
                    var image = new Texture2D(256, 256, TextureFormat.RGBA32, false);
                    try
                    {
                        image.SetPixels32(sample.Item2);
                        image.Apply();
                        File.WriteAllBytes(Path.Combine(output, variant + (toon ? "-toon-" : "-original-") + sample.Item1 + ".png"), image.EncodeToPNG());
                    }
                    finally { Object.DestroyImmediate(image); }
                }
            }
        }

        private static UnityEngine.Color32[] Read(ResourceModelPreview preview)
        {
            RenderTexture target = preview.Render(256, 256);
            RenderTexture previous = RenderTexture.active;
            var image = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
                image.Apply();
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }
    }
}
