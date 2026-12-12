// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Reflection;
    using Core.DataReader.Cvd;
    using Core.Primitives;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Services;
    using NUnit.Framework;
    using Rendering.Material;
    using Rendering.Renderer;
    using UnityEngine;

    public sealed class CvdAnimationEndpointTests
    {
        [TestCase(1f, false)]
        [TestCase(-1f, false)]
        [TestCase(1f, true)]
        [TestCase(-1f, true)]
        public void OneShotOvershootCommitsTheDirectionalEndpointButCancellationKeepsItsPose(float direction, bool cancel)
        {
            FieldInfo singleton = typeof(GameTimeProvider).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
            object previousClock = singleton.GetValue(null);
            var clock = (GameTimeProvider)Activator.CreateInstance(typeof(GameTimeProvider), nonPublic: true);
            var entity = new GameObject("CVD one-shot endpoint");
            var texture = new Texture2D(2, 2);
            CvdModelRenderer renderer = null;
            GameMaterialManager materials = null;
            try
            {
                singleton.SetValue(null, clock);
                CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
                node.PositionKeyInfos[1].GameBoxPosition = new GameBoxVector3(20f, 0f, 0f);
                node.Mesh.MeshSections = new[] { Triangle() };
                materials = new GameMaterialManager(new UnityMaterialFactory(), false);
                renderer = entity.AddComponent<CvdModelRenderer>();
                renderer.Init(new CvdFile(1f, new[] { node }), new TextureProvider(new UnityTexture2D(texture)), materials);
                var execution = new Stack<IEnumerator>();
                execution.Push(renderer.PlayOneTimeAnimationAsync(true, direction));
                Assert.That(Advance(execution), Is.True);
                clock.Tick(.4f);
                Assert.That(Advance(execution), Is.True);
                float interruptedTime = renderer.GetCurrentAnimationTime();
                if (cancel)
                    renderer.StopCurrentAnimation();
                clock.Tick(.8f);
                Assert.That(Advance(execution), Is.False);
                float expected = cancel ? interruptedTime : direction > 0 ? 1f : 0f;
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(expected).Within(1e-6f));
                Mesh mesh = entity.GetComponentInChildren<MeshFilter>().sharedMesh;
                Assert.That(mesh.vertices[0].x, Is.EqualTo(-2f * expected).Within(1e-6f), "The rendered geometry must match the committed final pose.");
                Assert.That(mesh.bounds.Contains(mesh.vertices[0]), Is.True);
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
                singleton.SetValue(null, previousClock);
            }
        }

        [TestCase(2)]
        [TestCase(-1)]
        public void ResumedPlaybackRestartsLaterLoopsAndAlwaysYields(int loops)
        {
            FieldInfo singleton = typeof(GameTimeProvider).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
            object previousClock = singleton.GetValue(null);
            var clock = (GameTimeProvider)Activator.CreateInstance(typeof(GameTimeProvider), nonPublic: true);
            var entity = new GameObject("CVD resumed loops");
            var texture = new Texture2D(2, 2);
            CvdModelRenderer renderer = null;
            GameMaterialManager materials = null;
            try
            {
                singleton.SetValue(null, clock);
                CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
                node.Mesh.MeshSections = new[] { Triangle() };
                materials = new GameMaterialManager(new UnityMaterialFactory(), false);
                renderer = entity.AddComponent<CvdModelRenderer>();
                renderer.Init(new CvdFile(1f, new[] { node }), new TextureProvider(new UnityTexture2D(texture)), materials);
                renderer.SetCurrentTime(.4f);
                var execution = new Stack<IEnumerator>();
                execution.Push(renderer.PlayAnimationAsync(1f, loops, 1f, false));
                Assert.That(Advance(execution), Is.True);
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(.4f).Within(1e-6f));
                clock.Tick(.8f);
                Assert.That(Advance(execution), Is.True, "The second loop must start as a new animation, not be consumed at the previous endpoint.");
                Assert.That(renderer.GetCurrentAnimationTime(), Is.Zero);
                clock.Tick(.4f);
                Assert.That(Advance(execution), Is.True);
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(.4f).Within(1e-6f));
                if (loops == -1)
                    renderer.StopCurrentAnimation();
                clock.Tick(.8f);
                Assert.That(Advance(execution), Is.False);
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(loops == -1 ? .4f : 1f).Within(1e-6f));
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
                singleton.SetValue(null, previousClock);
            }
        }

        [TestCase(2f, true, 1f, .3f, 0f, .2f)]
        [TestCase(.5f, true, 1f, .3f, 0f, .05f)]
        [TestCase(2f, false, 1f, .4f, .4f, .6f)]
        [TestCase(.5f, false, 1f, .4f, .4f, .45f)]
        [TestCase(-1f, false, 1f, .8f, .8f, .7f)]
        [TestCase(-2f, false, 1f, .8f, .8f, .6f)]
        [TestCase(-.5f, false, 1f, .4f, .4f, .35f)]
        [TestCase(-2f, true, 1f, .3f, 1f, .8f)]
        [TestCase(-.5f, true, 1f, .3f, 1f, .95f)]
        [TestCase(2f, true, .5f, .3f, 0f, .2f)]
        [TestCase(-2f, true, .5f, .3f, .5f, .3f)]
        [TestCase(-2f, false, .5f, .4f, .4f, .2f)]
        public void ScaledPlaybackKeepsItsDirectionalStartingPoseAndAdvancesAtTheRequestedSpeed(
            float speed, bool restart, float durationFraction, float selectedTime, float firstTime, float nextTime)
        {
            FieldInfo singleton = typeof(GameTimeProvider).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
            object previousClock = singleton.GetValue(null);
            var clock = (GameTimeProvider)Activator.CreateInstance(typeof(GameTimeProvider), nonPublic: true);
            var entity = new GameObject("CVD scaled resume");
            var texture = new Texture2D(2, 2);
            CvdModelRenderer renderer = null;
            GameMaterialManager materials = null;
            try
            {
                singleton.SetValue(null, clock);
                CvdGeometryNode node = NativeCvdPlaybackStateTests.Geometry(1f);
                node.PositionKeyInfos[1].GameBoxPosition = new GameBoxVector3(20f, 0f, 0f);
                node.Mesh.MeshSections = new[] { Triangle() };
                materials = new GameMaterialManager(new UnityMaterialFactory(), false);
                renderer = entity.AddComponent<CvdModelRenderer>();
                renderer.Init(new CvdFile(1f, new[] { node }), new TextureProvider(new UnityTexture2D(texture)), materials);
                renderer.SetCurrentTime(selectedTime);
                int completed = 0;
                var execution = new Stack<IEnumerator>();
                execution.Push(renderer.PlayAnimationAsync(speed, 1, durationFraction, restart, () => completed++));
                Assert.That(Advance(execution), Is.True);
                CheckPose(firstTime);
                Assert.That(completed, Is.Zero);
                clock.Tick(.1f);
                Assert.That(Advance(execution), Is.True);
                CheckPose(nextTime);
                clock.Tick(4f);
                Assert.That(Advance(execution), Is.False);
                CheckPose(speed > 0f ? durationFraction : 0f);
                Assert.That(completed, Is.EqualTo(1));

                void CheckPose(float expected)
                {
                    Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(expected).Within(1e-6f));
                    Mesh mesh = entity.GetComponentInChildren<MeshFilter>().sharedMesh;
                    Assert.That(mesh.vertices[0].x, Is.EqualTo(-2f * expected).Within(1e-6f),
                        "The actual mesh must retain the selected animation pose when playback starts.");
                }
            }
            finally
            {
                renderer?.Dispose();
                UnityEngine.Object.DestroyImmediate(entity);
                materials?.Dispose();
                UnityEngine.Object.DestroyImmediate(texture);
                singleton.SetValue(null, previousClock);
            }
        }

        private static bool Advance(Stack<IEnumerator> execution)
        {
            int continuations = 0;
            while (execution.Count > 0)
            {
                Assert.That(++continuations, Is.LessThan(100), "An animation frame must eventually yield instead of synchronously looping forever.");
                IEnumerator current = execution.Peek();
                if (!current.MoveNext())
                {
                    (current as IDisposable)?.Dispose();
                    execution.Pop();
                    continue;
                }
                if (current.Current is IEnumerator nested)
                    execution.Push(nested);
                else
                    return true;
            }
            return false;
        }

        private static CvdMeshSection Triangle() => new()
        {
            FrameVertices = new[]
            {
                new[]
                {
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(0f, 0f, 0f) },
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(0f, 20f, 0f) },
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(0f, 0f, 20f) }
                },
                new[]
                {
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(20f, 0f, 0f) },
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(20f, 20f, 0f) },
                    new CvdVertex { GameBoxPosition = new GameBoxVector3(20f, 0f, 20f) }
                }
            },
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
