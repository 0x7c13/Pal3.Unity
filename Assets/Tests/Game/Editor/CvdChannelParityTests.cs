// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Core.DataReader;
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.FileSystem;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using NUnit.Framework;
    using Rendering;
    using Engine.Renderer;
    using Rendering.Material;
    using Rendering.Native;
    using Rendering.Renderer;
    using UnityEngine;

    public sealed class CvdChannelParityTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        [TestCase(0), TestCase(1), TestCase(2)]
        public void IndependentFullChannelUpdatesMatchStaticUvsUvOnlyMorphsTransformsAndReinitialization(int mode)
        {
            CvdGeometryNode root = NativeCvdPlaybackStateTests.Geometry(1f);
            root.Mesh.MeshSections = new[] { Section(false), Section(true) };
            root.Children = new[] { NativeCvdPlaybackStateTests.Geometry(1f) };
            root.Children[0].Mesh.MeshSections = new[] { Section(false) };
            root.Children[0].PositionKeyInfos = new[] { root.Children[0].PositionKeyInfos[0] };
            Verify(new CvdFile(1f, new[] { root }), mode, false);
            // Resource previews replace/reinitialize models after editing. Classification
            // must be recomputed by Init rather than shared globally by file identity.
            CvdVertex edited = root.Mesh.MeshSections[0].FrameVertices[1][0];
            edited.Uv = new GameBoxVector2(.31f, .72f);
            root.Mesh.MeshSections[0].FrameVertices[1][0] = edited;
            Verify(new CvdFile(1f, new[] { root }), mode, true);
        }

        [TestCase("PAL3", "q01.cpk\\b\\_bn04a.cvd", 0)]
        [TestCase("PAL3", "m01.cpk\\1\\1.cvd", 1)]
        [TestCase("PAL3", "m10.cpk\\3\\3.cvd", 2)]
        [TestCase("PAL3A", "m03.cpk\\1\\_c.cvd", 0)]
        [TestCase("PAL3A", "q03.cpk\\q03\\q03.cvd", 1)]
        [TestCase("PAL3A", "q10.cpk\\q10\\q10.cvd", 2)]
        [TestCase("PAL3A", "m19.cpk\\3\\3.cvd", 0)]
        [TestCase("PAL3A", "m19.cpk\\3\\3.cvd", 1)]
        [Category("LocalGameData")]
        public void RealAssetChannelsMatchFullUpdates(string variant, string suffix, int mode)
        {
            string root = Environment.GetEnvironmentVariable(variant + "_TEST_DATA_ROOT");
            Assert.That(Directory.Exists(root), Is.True, "Both original game datasets are required for this parity run.");
            var crc = new Crc32Hash();
            crc.Init();
            var files = new CpkFileSystem(root, crc, 936);
            try
            {
                foreach (string archive in Directory.EnumerateFiles(Path.Combine(root, "scene")).Where(p => p.EndsWith(".cpk", StringComparison.OrdinalIgnoreCase)))
                    files.Mount(Path.GetRelativePath(root, archive), 936);
                string path = files.Search(".cvd").Single(p => p.Replace('/', '\\').EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
                using var reader = new SafeBinaryReader(files.ReadAllBytes(path));
                Verify(new CvdFileReader().Read(reader, 936), mode);
            }
            finally
            {
                files.DisposeAllInMemoryArchives();
            }
        }

        [Test]
        public void ReinitializingTheSameRendererAndFileReclassifiesEditedUvs()
        {
            CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
            CvdMeshSection section = Section(false);
            node.Mesh.MeshSections = new[] { section };
            var file = new CvdFile(1f, new[] { node });
            var entity = new GameObject("CVD source edit reinitialization");
            var texture = new Texture2D(2, 2);
            var materials = new GameMaterialManager(new UnityMaterialFactory(), true);
            CvdModelRenderer renderer = null;
            try
            {
                renderer = entity.AddComponent<CvdModelRenderer>();
                var provider = new TextureProvider(new UnityTexture2D(texture));
                renderer.Init(file, provider, materials);
                renderer.SetCurrentTime(.25f);
                CvdVertex edited = section.FrameVertices[1][0];
                edited.Uv = new GameBoxVector2(.31f, .72f);
                section.FrameVertices[1][0] = edited;
                renderer.Init(file, provider, materials);
                renderer.SetCurrentTime(.25f);
                Vector2 expected = Vector2.Lerp(section.FrameVertices[0][0].Uv.ToUnityVector2(), edited.Uv.ToUnityVector2(), .25f);
                Assert.That(entity.GetComponentInChildren<MeshFilter>().sharedMesh.uv[0], Is.EqualTo(expected));
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [TestCase(0), TestCase(1), TestCase(2)]
        public void NativeMaterialStillAdvancesWhenEveryGeometryChannelIsConstant(int mode)
        {
            CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(4f);
            node.PositionKeyInfos = new[] { node.PositionKeyInfos[0] };
            CvdMeshSection section = Section(false);
            section.FrameVertices[1] = (CvdVertex[])section.FrameVertices[0].Clone();
            section.AnimationTimeKeys = new[] { 0f, 4f };
            section.AnimationMaterials = new[]
            {
                new GameBoxMaterial { Diffuse = new Core.Primitives.Color(.2f, .2f, .2f, .2f) },
                new GameBoxMaterial { Diffuse = new Core.Primitives.Color(.8f, .8f, .8f, .8f) }
            };
            node.Mesh.MeshSections = new[] { section };
            var entity = new GameObject("Static CVD material animation");
            var texture = new Texture2D(2, 2);
            GameBoxNativeLighting lighting = mode == 1 ? new GameBoxNativeLighting("PAL3") : null;
            var materials = new GameMaterialManager(new UnityMaterialFactory(), mode == 0, lighting);
            CvdModelRenderer renderer = null;
            try
            {
                var file = new CvdFile(4f, new[] { node });
                renderer = entity.AddComponent<CvdModelRenderer>();
                renderer.Init(file, new TextureProvider(new UnityTexture2D(texture)), materials);
                object renderNode = ((IEnumerable)Field(renderer, "_renderers")).Cast<object>().First();
                AssertChannels(renderNode, 0, false, false);
                Mesh mesh = entity.GetComponentInChildren<MeshFilter>().sharedMesh;
                Vector3[] initial = mesh.vertices;
                UnityEngine.Material material = entity.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                var state = new NativeCvdPlaybackState(file);
                state.Update(1d);
                state.Synchronize(renderer);
                float first = mode == 0 ? material.GetFloat("_SourceDiffuseAlpha") : material.GetColor("_GbMaterialDiffuse").r;
                state.Update(2d);
                state.Synchronize(renderer);
                float second = mode == 0 ? material.GetFloat("_SourceDiffuseAlpha") : material.GetColor("_GbMaterialDiffuse").r;
                Assert.That(first, Is.EqualTo(.65f).Within(1e-6f));
                Assert.That(second, Is.EqualTo(.35f).Within(1e-6f));
                Assert.That(mesh.vertices, Is.EqualTo(initial));
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials.Dispose();
                lighting?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void UvStepRecomputesPendingToonNormalsAfterRoundedTranslation()
        {
            CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
            CvdMeshSection section = Section(true);
            section.FrameVertices[0][0].GameBoxPosition = new GameBoxVector3(10.123f, 6.278f, 20.345f);
            section.FrameVertices[0][1].GameBoxPosition = new GameBoxVector3(30.254f, 10.367f, 10.134f);
            section.FrameVertices[0][2].GameBoxPosition = new GameBoxVector3(17.289f, 8.932f, 30.278f);
            for (int i = 0; i < 3; i++)
                section.FrameVertices[1][i].GameBoxPosition = section.FrameVertices[0][i].GameBoxPosition;
            node.Mesh.MeshSections = new[] { section };
            var entity = new GameObject("CVD translation then UV normal refresh");
            var texture = new Texture2D(2, 2);
            var materials = new GameMaterialManager(new UnityMaterialFactory(), true);
            CvdModelRenderer renderer = null;
            Reference reference = null;
            try
            {
                renderer = entity.AddComponent<CvdModelRenderer>();
                renderer.Init(new CvdFile(1f, new[] { node }), new TextureProvider(new UnityTexture2D(texture)), materials);
                object state = ((IEnumerable)Field(renderer, "_renderers")).Cast<object>().First();
                AssertChannels(state, 0, false, true);
                object row = ((IEnumerable)Field(state, "Sections")).Cast<object>().First();
                var component = (RenderMeshComponent)Field(row, "Item2");
                var original = ((Matrix4x4, int, float))Field(state, "Pose");
                reference = new Reference(node, section, component, true, false, original);
                Vector3[] originalNormals = component.Mesh.normals;
                Matrix4x4 translated = original.Item1;
                translated.SetColumn(3, new Vector4(50000f, 30000f, 110000f, 1f));
                Apply((translated, 0, 0f));
                Apply((translated, 0, .5f));
                Assert.That(reference.Expected.normals, Is.Not.EqualTo(originalNormals),
                    "The slanted triangle must expose translation-rounding differences, otherwise this would not exercise pending normal refresh.");

                void Apply((Matrix4x4, int, float) pose)
                {
                    typeof(CvdModelRenderer).GetMethod("ApplyNodePose", Members).Invoke(renderer, new object[] { state, pose });
                    reference.FullUpdate(pose);
                    reference.AssertEqual();
                }
            }
            finally
            {
                if (reference != null)
                    UnityEngine.Object.DestroyImmediate(reference.Expected);
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [TestCase(0), TestCase(1), TestCase(2)]
        public void FinitePoseRestoresStaticChannelsAfterNonfiniteInterpolation(int mode)
        {
            CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
            CvdMeshSection section = Section(false);
            section.FrameVertices[1] = (CvdVertex[])section.FrameVertices[0].Clone();
            node.Mesh.MeshSections = new[] { section };
            var entity = new GameObject("CVD invalid pose recovery");
            var texture = new Texture2D(2, 2);
            GameBoxNativeLighting lighting = mode == 1 ? new GameBoxNativeLighting("PAL3") : null;
            var materials = new GameMaterialManager(new UnityMaterialFactory(), mode == 0, lighting);
            bool previousIgnore = UnityEngine.TestTools.LogAssert.ignoreFailingMessages;
            CvdModelRenderer renderer = null;
            try
            {
                renderer = entity.AddComponent<CvdModelRenderer>();
                renderer.Init(new CvdFile(1f, new[] { node }), new TextureProvider(new UnityTexture2D(texture)), materials);
                Mesh mesh = entity.GetComponentInChildren<MeshFilter>().sharedMesh;
                Vector3[] vertices = mesh.vertices;
                Vector3[] normals = mesh.normals;
                Vector2[] uvs = mesh.uv;
                object state = ((IEnumerable)Field(renderer, "_renderers")).Cast<object>().First();
                AssertChannels(state, 0, false, false);
                var pose = ((Matrix4x4, int, float))Field(state, "Pose");
                MethodInfo apply = typeof(CvdModelRenderer).GetMethod("ApplyNodePose", Members);
                // Deliberately invalid mesh bounds may log during this one
                // intermediate step; the following valid pose must recover.
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
                apply.Invoke(renderer, new object[] { state, (pose.Item1, 0, float.NaN) });
                apply.Invoke(renderer, new object[] { state, (pose.Item1, 0, .25f) });
                Assert.That(mesh.vertices, Is.EqualTo(vertices));
                Assert.That(mesh.uv, Is.EqualTo(uvs));
                Assert.That(mesh.normals, Is.EqualTo(normals));
                Assert.That(mesh.bounds.size.sqrMagnitude, Is.GreaterThan(0f));
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials.Dispose();
                lighting?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = previousIgnore;
            }
        }

        private static void Verify(CvdFile file, int mode, bool? expectedFirstUvAnimation = null)
        {
            var entity = new GameObject("CVD channel parity");
            var texture = new Texture2D(2, 2);
            GameBoxNativeLighting lighting = mode == 1 ? new GameBoxNativeLighting("PAL3") : null;
            var materials = new GameMaterialManager(new UnityMaterialFactory(), mode == 0, lighting);
            CvdModelRenderer renderer = null;
            var references = new List<Reference>();
            try
            {
                renderer = entity.AddComponent<CvdModelRenderer>();
                float initial = file.AnimationDuration * .37f;
                renderer.Init(file, new TextureProvider(new UnityTexture2D(texture)), materials, initTime: initial);
                foreach (object renderNode in (IEnumerable)Field(renderer, "_renderers"))
                {
                    if (expectedFirstUvAnimation.HasValue && (int)Field(renderNode, "NativeNodeIndex") == 0)
                    {
                        AssertChannels(renderNode, 0, true, expectedFirstUvAnimation.Value);
                        AssertChannels(renderNode, 1, false, true);
                    }
                }
                foreach (object node in (IEnumerable)Field(renderer, "_renderers"))
                    foreach (object row in (IEnumerable)Field(node, "Sections"))
                    {
                        var source = (CvdGeometryNode)Field(node, "Node");
                        int index = (int)Field(row, "Item1");
                        var component = (RenderMeshComponent)Field(row, "Item2");
                        references.Add(new Reference(source, source.Mesh.MeshSections[index], component, materials.UsesToonRendering, lighting != null,
                            ((Matrix4x4, int, float))Field(node, "Pose"), (int)Field(node, "NativeNodeIndex")));
                    }
                Assert.That(references, Is.Not.Empty);
                foreach (float fraction in new[] { 0f, .03f, .2f, .5f, .99f, 1f, .7f, .13f, 0f })
                {
                    float time = file.AnimationDuration * fraction;
                    renderer.SetCurrentTime(time);
                    foreach (Reference reference in references)
                    {
                        var pose = ((Matrix4x4, int, float))typeof(CvdModelRenderer).GetMethod("SamplePose", Members).Invoke(renderer, new object[] { reference.Node, time });
                        reference.FullUpdate(pose);
                        reference.AssertEqual();
                    }
                }
                var state = new NativeCvdPlaybackState(file);
                state.Update(file.AnimationDuration * .63d);
                CompareNative();
                state.Reset(file.AnimationDuration * .17f);
                CompareNative();
                state.SetTimeScale(0f);
                state.Update(0d);
                CompareNative();
                state.SetTimeScale(1f);
                state.Update(file.AnimationDuration * 1.4d);
                CompareNative();

                void CompareNative()
                {
                    state.Synchronize(renderer);
                    foreach (Reference reference in references)
                    {
                        int index = reference.NativeIndex;
                        reference.FullUpdate(CvdModelRenderer.SampleNativePose(state.Timing.Nodes[index], state.GetNodeSample(index)));
                        reference.AssertEqual();
                    }
                }
            }
            finally
            {
                foreach (Reference reference in references)
                    UnityEngine.Object.DestroyImmediate(reference.Expected);
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials.Dispose();
                lighting?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private sealed class Reference
        {
            internal readonly CvdGeometryNode Node;
            internal readonly int NativeIndex;
            internal readonly Mesh Expected;
            private readonly Mesh _actual;
            private readonly CvdMeshSection _source;
            private readonly MeshDataBuffer _buffer;
            private readonly bool _toon;
            private readonly bool _native;
            private (Matrix4x4 matrix, int frame, float influence) _previous;

            internal Reference(CvdGeometryNode node, CvdMeshSection source, RenderMeshComponent component, bool toon, bool native,
                (Matrix4x4, int, float) pose, int nativeIndex = 0)
            {
                Node = node;
                NativeIndex = nativeIndex;
                _source = source;
                _actual = component.Mesh;
                Expected = UnityEngine.Object.Instantiate(_actual);
                _buffer = new MeshDataBuffer(_actual.vertexCount, native ? _actual.vertexCount : 0, _actual.vertexCount, _actual.triangles.Length);
                _toon = toon;
                _native = native;
                _previous = pose;
            }

            internal void FullUpdate((Matrix4x4 matrix, int frame, float influence) pose)
            {
                if (pose.matrix.Equals(_previous.matrix) && pose.frame == _previous.frame && pose.influence == _previous.influence)
                    return;
                MethodInfo method = typeof(CvdModelRenderer).GetMethod("UpdateMeshDataBuffer", Members);
                object[] arguments = { _buffer, _source, pose.frame, pose.influence, pose.matrix };
                // Exercise the full, default initialization path independently of
                // per-section runtime dirty flags; interpolation math is unchanged.
                object[] full = arguments.Concat(method.GetParameters().Skip(5).Select(p => p.DefaultValue)).ToArray();
                method.Invoke(null, full);
                Expected.SetVertices(_buffer.VertexBuffer);
                if (_native)
                    Expected.SetNormals(_buffer.NormalBuffer);
                bool morph = pose.frame != _previous.frame || pose.influence != _previous.influence;
                bool normalMatrix = Enumerable.Range(0, 3).Any(i => !pose.matrix.GetColumn(i).Equals(_previous.matrix.GetColumn(i)));
                if (_toon && (morph || normalMatrix))
                    Expected.RecalculateNormals();
                Expected.SetUVs(0, _buffer.UvBuffer);
                Expected.RecalculateBounds();
                _previous = pose;
            }

            internal void AssertEqual()
            {
                Assert.That(_actual.vertices, Is.EqualTo(Expected.vertices));
                Assert.That(_actual.normals, Is.EqualTo(Expected.normals));
                Assert.That(_actual.uv, Is.EqualTo(Expected.uv));
                Assert.That(_actual.bounds.center, Is.EqualTo(Expected.bounds.center));
                Assert.That(_actual.bounds.extents, Is.EqualTo(Expected.bounds.extents));
            }
        }

        private static void AssertChannels(object renderNode, int section, bool positions, bool uvs)
        {
            var channels = ((bool positions, bool uvs)[])Field(renderNode, "AnimatedChannels");
            Assert.That(channels[section].positions, Is.EqualTo(positions), "Fixture must exercise the intended position-update branch.");
            Assert.That(channels[section].uvs, Is.EqualTo(uvs), "Fixture must exercise the intended UV-update branch.");
        }

        private static object Field(object obj, string name) => obj.GetType().GetField(name, Members).GetValue(obj);

        private static CvdMeshSection Section(bool uvOnly)
        {
            var frames = new CvdVertex[2][];
            for (int frame = 0; frame < 2; frame++)
                frames[frame] = new[] { Vertex(10f, 10f, frame), Vertex(30f, 10f, frame), Vertex(10f, 30f, frame) };
            return new CvdMeshSection
            {
                FrameVertices = frames,
                GameBoxTriangles = new[] { 0, 1, 2 },
                Material = new GameBoxMaterial { TextureFileNames = new[] { "test" }, Diffuse = Core.Primitives.Color.White, Ambient = Core.Primitives.Color.White },
                AnimationTimeKeys = Array.Empty<float>(),
                AnimationMaterials = Array.Empty<GameBoxMaterial>()
            };

            CvdVertex Vertex(float x, float z, int frame) => new()
            {
                GameBoxPosition = new GameBoxVector3(x + (uvOnly ? 0f : frame * 20f), 5f, z),
                GameBoxNormal = new GameBoxVector3(0f, 1f, 0f),
                Uv = new GameBoxVector2(x / 100f + (uvOnly ? frame * .25f : 0f), z / 100f)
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
