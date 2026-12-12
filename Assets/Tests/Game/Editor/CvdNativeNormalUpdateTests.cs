// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using Core.DataReader.Cvd;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using NUnit.Framework;
    using Rendering.Material;
    using Rendering.Native;
    using Rendering.Renderer;
    using UnityEngine;

    public sealed class CvdNativeNormalUpdateTests
    {
        [TestCase(0f)]
        [TestCase(.75f)]
        public void InterpolationAndTransformsRetainAuthoredNormalsWhileFrameChangesAndReverseSeeksRefreshThem(float initialTime)
        {
            var entity = new GameObject("CVD authored normal frames");
            var texture = new Texture2D(2, 2);
            CvdModelRenderer renderer = null;
            GameMaterialManager materials = null;
            GameBoxNativeLighting lighting = null;
            try
            {
                lighting = new GameBoxNativeLighting("PAL3");
                materials = new GameMaterialManager(new UnityMaterialFactory(), false, lighting);
                CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
                node.PositionKeyInfos[1].GameBoxPosition = new GameBoxVector3(120f, -30f, 40f);
                node.Mesh.AnimationTimeKeys = new[] { 0f, .5f, 1f };
                node.Mesh.MeshSections = new[] { Triangle() };
                renderer = entity.AddComponent<CvdModelRenderer>();
                var file = new CvdFile(1f, new[] { node });
                renderer.Init(file, new TextureProvider(new UnityTexture2D(texture)), materials, initTime: initialTime);
                Mesh mesh = entity.GetComponentInChildren<MeshFilter>().sharedMesh;
                AssertNormals(mesh, node.Mesh.MeshSections[0].FrameVertices[initialTime >= .5f ? 1 : 0]);
                Vector3 previousVertex = mesh.vertices[0];
                foreach (float time in new[] { .125f, .25f, .5f, .75f, 1f, .625f, .25f, 0f })
                {
                    renderer.SetCurrentTime(time);
                    int frame = time >= 1f ? 2 : time >= .5f ? 1 : 0;
                    AssertNormals(mesh, node.Mesh.MeshSections[0].FrameVertices[frame]);
                    Assert.That(mesh.vertices[0], Is.Not.EqualTo(previousVertex), "The renderer must keep moving/morphing even while authored normals remain in the same frame.");
                    previousVertex = mesh.vertices[0];
                    foreach (Vector3 vertex in mesh.vertices)
                        Assert.That(Vector3.Distance(mesh.bounds.ClosestPoint(vertex), vertex), Is.LessThan(2e-6f));
                }
                var playback = new NativeCvdPlaybackState(file);
                playback.Update(.75d);
                playback.Synchronize(renderer);
                AssertNormals(mesh, node.Mesh.MeshSections[0].FrameVertices[1]);
                playback.Reset(.125f);
                playback.SetTimeScale(0f);
                playback.Synchronize(renderer);
                AssertNormals(mesh, node.Mesh.MeshSections[0].FrameVertices[0]);
                playback.Update(0d);
                playback.Synchronize(renderer);
                AssertNormals(mesh, node.Mesh.MeshSections[0].FrameVertices[0]);
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials?.Dispose();
                lighting?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void SetVerticesWithTheSameVertexCountPreservesExistingNormals()
        {
            var mesh = new Mesh();
            try
            {
                Vector3[] first = { Vector3.zero, Vector3.right, Vector3.up };
                Vector3[] second = { Vector3.forward * 2f, Vector3.right * 3f, Vector3.down * 4f };
                Vector3[] normals = { Vector3.left, Vector3.back, Vector3.right };
                mesh.SetVertices(first);
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.SetNormals(normals);
                mesh.MarkDynamic();
                mesh.SetVertices(second);
                Assert.That(mesh.normals, Is.EqualTo(normals), "Position upload does not erase or transform the already uploaded authored normal channel.");
                mesh.SetUVs(0, new[] { Vector2.zero, Vector2.right, Vector2.up });
                mesh.RecalculateBounds();
                Assert.That(mesh.normals, Is.EqualTo(normals));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        private static void AssertNormals(Mesh mesh, CvdVertex[] source)
        {
            Vector3[] actual = mesh.normals;
            Assert.That(actual.Length, Is.EqualTo(source.Length));
            for (int i = 0; i < source.Length; i++)
                Assert.That(actual[i], Is.EqualTo(source[i].GameBoxNormal.CvdPositionToUnityPosition(1f)), "Native lighting requires the current source frame's authored normals, without position interpolation or node transforms.");
        }

        private static CvdMeshSection Triangle()
        {
            var frames = new CvdVertex[3][];
            for (int frame = 0; frame < frames.Length; frame++)
            {
                frames[frame] = new[]
                {
                    Vertex(frame * 20f, 0f, 0f, frame),
                    Vertex(frame * 20f, 20f, 0f, frame),
                    Vertex(frame * 20f, 0f, 20f, frame)
                };
            }
            return new CvdMeshSection
            {
                FrameVertices = frames,
                GameBoxTriangles = new[] { 0, 1, 2 },
                Material = new GameBoxMaterial
                {
                    TextureFileNames = new[] { "test" },
                    Diffuse = Core.Primitives.Color.White,
                    Ambient = Core.Primitives.Color.White
                },
                AnimationTimeKeys = Array.Empty<float>(),
                AnimationMaterials = Array.Empty<GameBoxMaterial>()
            };
        }

        private static CvdVertex Vertex(float x, float y, float z, int frame)
        {
            return new CvdVertex
            {
                GameBoxPosition = new GameBoxVector3(x, y, z),
                GameBoxNormal = frame == 0 ? new GameBoxVector3(1f, 0f, 0f)
                    : frame == 1 ? new GameBoxVector3(0f, 1f, 0f) : new GameBoxVector3(0f, 0f, 1f),
                Uv = new GameBoxVector2(x / 100f, y / 100f)
            };
        }

        private sealed class TextureProvider : ITextureResourceProvider
        {
            private readonly ITexture2D _texture;

            internal TextureProvider(ITexture2D texture) => _texture = texture;

            public string GetTexturePath(string name) => name;

            public ITexture2D GetTexture(string name) => _texture;

            public ITexture2D GetTexture(string name, out bool hasAlphaChannel)
            {
                hasAlphaChannel = false;
                return _texture;
            }
        }
    }
}
