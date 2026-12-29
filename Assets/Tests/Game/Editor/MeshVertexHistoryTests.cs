// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using System.Reflection;
    using Engine.Renderer;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools.Constraints;
    using Is = UnityEngine.TestTools.Constraints.Is;

    public sealed class MeshVertexHistoryTests
    {
        [Test]
        public void NewHistoryReusesWarmBuffersWithoutChangingTheFirstMesh()
        {
            var firstOwner = new GameObject("First history");
            var secondOwner = new GameObject("Second history");
            var first = new Mesh();
            var second = new Mesh();
            try
            {
                first.SetVertices(new[] { Vector3.left, Vector3.down, Vector3.back });
                second.SetVertices(new[] { Vector3.one });
                var initialize = typeof(MeshVertexHistory).GetMethod("Initialize", BindingFlags.Instance | BindingFlags.NonPublic);
                var history = firstOwner.AddComponent<MeshVertexHistory>();
                initialize.Invoke(history, new[] { first });
                var other = secondOwner.AddComponent<MeshVertexHistory>();
                var initializeOther = (System.Action<Mesh>)initialize.CreateDelegate(typeof(System.Action<Mesh>), other);
                Assert.That(() => System.GC.KeepAlive(new byte[256]), Is.AllocatingGCMemory());
                Assert.That(() => initializeOther(second), Is.Not.AllocatingGCMemory());

                var previous = new List<Vector4>();
                first.GetUVs(4, previous);
                Assert.That(previous, Is.EqualTo(new[]
                {
                    new Vector4(-1, 0, 0, 2),
                    new Vector4(0, -1, 0, 2),
                    new Vector4(0, 0, -1, 2),
                }));
                second.GetUVs(4, previous);
                Assert.That(previous, Is.EqualTo(new[] { new Vector4(1, 1, 1, 2) }));
            }
            finally
            {
                Object.DestroyImmediate(firstOwner);
                Object.DestroyImmediate(secondOwner);
                Object.DestroyImmediate(first);
                Object.DestroyImmediate(second);
            }
        }

        [Test]
        public void CameraHostSceneDoesNotRestrictHistoryButSceneOverrideAndLayersDo()
        {
            var owner = new GameObject("History world actor");
            var cameraObject = new GameObject("Camera in another scene");
            var otherScene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var mesh = new Mesh();
            var history = owner.AddComponent<MeshVertexHistory>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            // This runtime component does not execute automatically in EditMode.
            void Enable() => typeof(MeshVertexHistory).GetMethod("OnEnable", flags).Invoke(history, null);
            void Disable() => typeof(MeshVertexHistory).GetMethod("OnDisable", flags).Invoke(history, null);
            try
            {
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(cameraObject, otherScene);
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                mesh.vertices = new[] { Vector3.zero };
                Enable();
                typeof(MeshVertexHistory).GetMethod("Initialize", flags).Invoke(history, new[] { mesh });
                var commit = typeof(MeshVertexHistory).GetMethod("EndFrame", BindingFlags.Static | BindingFlags.NonPublic);
                void Frame() => commit.Invoke(null, new object[] { default(UnityEngine.Rendering.ScriptableRenderContext), new List<Camera> { camera } });
                Vector4 Previous()
                {
                    var vertices = new List<Vector4>();
                    mesh.GetUVs(4, vertices);
                    return vertices[0];
                }
                var upload = (System.Action<Vector3[]>)typeof(MeshVertexHistory).GetMethod("SetVertices", flags)
                    .CreateDelegate(typeof(System.Action<Vector3[]>), history);
                upload(new[] { Vector3.up });
                upload(new[] { Vector3.one });
                Frame();
                Assert.That(Previous().x, Is.Zero, "A non-temporal camera must not copy the pending pose.");
                camera.depthTextureMode = DepthTextureMode.MotionVectors;
                camera.cullingMask = 0;
                Frame();
                Assert.That(Previous().x, Is.Zero, "A camera excluding the object layer must not commit it.");
                camera.cullingMask = -1;
                camera.scene = otherScene;
                Frame();
                Assert.That(Previous().x, Is.Zero, "An explicit camera scene cannot commit another scene's objects.");
                camera.scene = default;
                Assert.That(camera.gameObject.scene, Is.Not.EqualTo(owner.scene));
                camera.cameraType = CameraType.Preview;
                Frame();
                Assert.That(Previous().x, Is.Zero, "A snapshot must not consume the pending pose.");
                camera.cameraType = CameraType.Game;
                Frame();
                Assert.That(Previous(), Is.EqualTo(new Vector4(1, 1, 1, 2)), "A normal camera renders across host-scene boundaries.");

                // A marker in the history channel exposes redundant writes on stationary frames.
                mesh.SetUVs(4, new[] { Vector4.zero });
                mesh.SetUVs(0, new[] { Vector2.one });
                Frame();
                Assert.That(Previous(), Is.EqualTo(Vector4.zero));
                upload(new[] { Vector3.right });
                Frame();
                Assert.That(Previous(), Is.EqualTo(new Vector4(1, 0, 0, 2)));

                Disable();
                upload(new[] { Vector3.forward });
                Frame();
                Assert.That(Previous(), Is.EqualTo(new Vector4(1, 0, 0, 2)));
                Enable();
                Assert.That(Previous(), Is.EqualTo(new Vector4(0, 0, 1, 2)), "Reappearing geometry must not inherit a hidden animation.");
            }
            finally
            {
                Disable();
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(cameraObject);
                Object.DestroyImmediate(mesh);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(otherScene);
            }
        }

        [Test]
        public void SeveralAnimationSamplesRetainThePreviousDisplayedGeometryUntilFrameCommit()
        {
            var owner = new GameObject("Vertex history test");
            var mesh = new Mesh();
            try
            {
                mesh.SetVertices(new[] { Vector3.zero, Vector3.right });
                var history = owner.AddComponent<MeshVertexHistory>();
                typeof(MeshVertexHistory).GetMethod("Initialize", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(history, new[] { mesh });
                mesh.SetVertices(new[] { Vector3.up, Vector3.one });
                mesh.SetVertices(new[] { Vector3.up * 2, Vector3.one * 2 });
                var previous = new List<Vector4>();
                mesh.GetUVs(4, previous);
                Assert.That(previous[0], Is.EqualTo(new Vector4(0, 0, 0, 2)));
                Assert.That(previous[1], Is.EqualTo(new Vector4(1, 0, 0, 2)));
                typeof(MeshVertexHistory).GetMethod("Capture", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(history, null);
                mesh.GetUVs(4, previous);
                Assert.That(previous[0], Is.EqualTo(new Vector4(0, 2, 0, 2)));
                Assert.That(previous[1], Is.EqualTo(new Vector4(2, 2, 2, 2)));
            }
            finally
            {
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
