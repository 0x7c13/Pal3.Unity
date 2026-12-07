// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using Core.DataReader.Cvd;
    using Core.Primitives;
    using Engine.Extensions;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Rendering.Material;
    using UnityEngine;

    public sealed class NativeCvdRendererTests
    {
        [Test]
        public void ActualRendererRoutesPreorderSamplesToIndependentMeshesAndPreservesLegacySetCurrentTime()
        {
            var parent = NativeCvdPlaybackStateTests.Geometry(4f);
            parent.PositionKeyInfos[0].GameBoxPosition = new GameBoxVector3(200f, 0f, 0f);
            parent.PositionKeyInfos[1].GameBoxPosition = new GameBoxVector3(280f, 0f, 0f);
            parent.Mesh.MeshSections = new[] { Triangle() };
            var child = NativeCvdPlaybackStateTests.Geometry(2f);
            child.PositionKeyInfos[1].GameBoxPosition = new GameBoxVector3(40f, 0f, 0f);
            child.Mesh.MeshSections = new[] { Triangle() };
            parent.Children = new[] { child };
            var file = new CvdFile(4f, new[] { parent });
            var entity = new GameObject("Native CVD sampling fixture");
            var texture = new Texture2D(2, 2);
            GameMaterialManager materials = null;
            CvdModelRenderer renderer = null;
            try
            {
                materials = new GameMaterialManager(new UnityMaterialFactory(), false);
                renderer = entity.AddComponent<CvdModelRenderer>();
                renderer.Init(file, new TextureProvider(new UnityTexture2D(texture)), materials);
                var state = new NativeCvdPlaybackState(file);
                state.Update(1.5d);
                state.Synchronize(renderer);
                Mesh childMesh = entity.GetComponentsInChildren<MeshFilter>().Single(filter => filter.name == "0-0_0").sharedMesh;
                Assert.That(childMesh.vertices[0].x, Is.EqualTo(-2.25f).Within(1e-6f),
                    "Child mesh interpolation and its own transform must not inherit the parent's 230GB translation.");
                state.Reset(0f);
                state.SetTimeScale(0f);
                state.Synchronize(renderer);
                Assert.That(childMesh.vertices[0].x, Is.EqualTo(-1.5f).Within(1e-6f),
                    "Mesh rewinds while the actual renderer keeps the previous transform cache.");
                state.Update(0d);
                state.Synchronize(renderer);
                Assert.That(childMesh.vertices[0].x, Is.Zero);
                renderer.SetCurrentTime(1f);
                Assert.That(childMesh.vertices[0].x, Is.EqualTo(-1.5f).Within(1e-6f));
                renderer.SetCurrentTime(0f);
                Assert.That(childMesh.vertices[0].x, Is.Zero, "Legacy SetCurrentTime still evaluates mesh and transform together.");
                Assert.Throws<ArgumentException>(() => new NativeCvdPlaybackState(new CvdFile(4f, new[] { parent })).Synchronize(renderer));
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void NativeMaterialUpdatesAnUnmovingMeshWithoutMutatingResourceOrAnotherRenderer()
        {
            CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
            node.PositionKeyInfos = new[] { node.PositionKeyInfos[0] };
            node.Mesh.AnimationTimeKeys = new[] { 0f };
            CvdMeshSection section = Triangle();
            section.FrameVertices = new[] { section.FrameVertices[0] };
            section.AnimationTimeKeys = new[] { 0f, 4f };
            section.AnimationMaterials = new[]
            {
                new GameBoxMaterial { Diffuse = new Core.Primitives.Color(0f, 0f, 0f, 1f) },
                new GameBoxMaterial { Diffuse = Core.Primitives.Color.White }
            };
            node.Mesh.MeshSections = new[] { section };
            var file = new CvdFile(0f, new[] { node });
            var first = new GameObject("Native material sampling fixture");
            var second = new GameObject("Legacy material sampling fixture");
            var texture = new Texture2D(2, 2);
            GameMaterialManager materials = null;
            CvdModelRenderer nativeRenderer = null;
            CvdModelRenderer legacyRenderer = null;
            try
            {
                materials = new GameMaterialManager(new UnityMaterialFactory(), false);
                var textures = new TextureProvider(new UnityTexture2D(texture));
                nativeRenderer = first.AddComponent<CvdModelRenderer>();
                legacyRenderer = second.AddComponent<CvdModelRenderer>();
                nativeRenderer.Init(file, textures, materials);
                legacyRenderer.Init(file, textures, materials);
                var state = new NativeCvdPlaybackState(file);
                state.Update(1d);
                state.Synchronize(nativeRenderer);
                UnityEngine.Material native = first.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                UnityEngine.Material legacy = second.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                Assert.That(native, Is.Not.SameAs(legacy));
                Assert.That(native.GetColor("_GbMaterialDiffuse").r, Is.EqualTo(.75f));
                Assert.That(legacy.GetColor("_GbMaterialDiffuse").r, Is.EqualTo(1f));
                Assert.That(section.AnimationMaterials[0].Diffuse.R, Is.Zero);
                Assert.That(section.Material.Diffuse.R, Is.EqualTo(1f));
                Assert.That(first.GetComponentInChildren<MeshFilter>().sharedMesh.vertices[0], Is.EqualTo(Vector3.zero));
            }
            finally
            {
                nativeRenderer?.Dispose();
                legacyRenderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
                materials?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static CvdMeshSection Triangle()
        {
            var vertices = new CvdVertex[2][];
            for (int frame = 0; frame < 2; frame++)
            {
                vertices[frame] = new[]
                {
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(frame * 20f, 0f, 0f), GameBoxNormal = new GameBoxVector3(0f, 0f, 1f) },
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(frame * 20f, 20f, 0f), GameBoxNormal = new GameBoxVector3(0f, 0f, 1f) },
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(frame * 20f, 0f, 20f), GameBoxNormal = new GameBoxVector3(0f, 0f, 1f) }
                };
            }
            return new CvdMeshSection
            {
                FrameVertices = vertices,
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

        private sealed class TextureProvider : ITextureResourceProvider
        {
            private readonly ITexture2D _texture;

            internal TextureProvider(ITexture2D texture)
            {
                _texture = texture;
            }

            public string GetTexturePath(string name) => name;

            public ITexture2D GetTexture(string name) => _texture;

            public ITexture2D GetTexture(string name, out bool hasAlphaChannel)
            {
                hasAlphaChannel = false;
                return _texture;
            }
        }

        [Test]
        public void NativeMaterialSamplingUsesTheSourceWeightsAndClampsOnlyAtTheLastKey()
        {
            var first = new GameBoxMaterial { Diffuse = new Core.Primitives.Color(0f, .2f, .4f, .1f), SpecularPower = 2f };
            var last = new GameBoxMaterial { Diffuse = new Core.Primitives.Color(1f, .6f, .8f, .9f), SpecularPower = 10f };
            var section = new CvdMeshSection { AnimationMaterials = new[] { first, last } };
            var source = CvdModelRenderer.SampleNativeMaterial(section, new[] { 0f, 4f }, 1f);
            Assert.That(source.Diffuse.R, Is.EqualTo(.75f));
            Assert.That(source.Diffuse.A, Is.EqualTo(.7f).Within(1e-6f));
            Assert.That(source.SpecularPower, Is.EqualTo(8f));
            source = CvdModelRenderer.SampleNativeMaterial(section, new[] { 0f, 4f }, 2f);
            Assert.That(source.Diffuse.R, Is.EqualTo(.5f));
            source = CvdModelRenderer.SampleNativeMaterial(section, new[] { 0f, 4f }, 0f);
            Assert.That(source.Diffuse.R, Is.EqualTo(1f), "At t=0 native interpolation uses the second frame.");
            source = CvdModelRenderer.SampleNativeMaterial(section, new[] { 0f, 4f }, 4f);
            Assert.That(source.Diffuse, Is.EqualTo(last.Diffuse));
        }

        [Test]
        [Category("UnityModelMath")]
        public void ProductionRendererSamplesNewMeshTimeWithThePreviousTransformCache()
        {
            CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(2f);
            node.PositionKeyInfos[0].Time = 5f;
            node.PositionKeyInfos[1].Time = 7f;
            node.PositionKeyInfos[1].GameBoxPosition = new GameBoxVector3(40f, 0f, 0f);
            node.Mesh.AnimationTimeKeys = new[] { 0f, 1f, 2f };
            var file = new CvdFile(7f, new[] { node });
            var state = new NativeCvdPlaybackState(file);
            state.Update(1.5d);
            state.Reset(0f);
            state.SetTimeScale(0f);
            var pose = CvdModelRenderer.SampleNativePose(state.Timing.Nodes[0], state.GetNodeSample(0));
            Assert.That(pose.frameIndex, Is.Zero);
            Assert.That(pose.influence, Is.Zero);
            Assert.That(pose.matrix.MultiplyPoint3x4(Vector3.zero), Is.EqualTo(new GameBoxVector3(30f, 0f, 0f).CvdPositionToUnityPosition()));
            state.Update(0d);
            pose = CvdModelRenderer.SampleNativePose(state.Timing.Nodes[0], state.GetNodeSample(0));
            Assert.That(pose.matrix.MultiplyPoint3x4(Vector3.zero), Is.EqualTo(Vector3.zero));
        }

    }
}
