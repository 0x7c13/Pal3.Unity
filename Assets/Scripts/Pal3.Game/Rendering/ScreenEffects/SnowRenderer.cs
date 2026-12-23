// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.ScreenEffects
{
    using System;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Services;
    using Scene.Details;
    using UnityEngine;
    using UnityEngine.Rendering;

    internal sealed class SnowRenderer : MonoBehaviour
    {
        internal const string ShaderPath = "Shaders/Pal3SnowParticles";
        private static readonly int Capacity = SnowCatalog.Weather.Max(entry => entry.Count);
        private static readonly Bounds FieldBounds = new(Vector3.zero, Vector3.one * 36f);
        private static readonly int MotionId = Shader.PropertyToID("_SnowMotion");
        private Camera _camera;
        private Pal3ScreenEffects _owner;
        private Func<bool> _suspended;
        private Mesh _mesh;
        private Material _material;
        private Vector4 _motion;
        private int _lastSubmittedFrame = -1;

        internal int AliveCount
        {
            get; private set;
        }

        internal int LastSubmittedFrame => _lastSubmittedFrame;

        internal void Initialize(Camera camera, Pal3ScreenEffects owner, Func<bool> suspended)
        {
            _camera = camera;
            _owner = owner;
            _suspended = suspended;
        }

        internal bool Configure(ScnSceneInfo scene)
        {
            Clear();
            if (scene.SceneType == SceneType.InDoor)
                return false;

            foreach (var entry in SnowCatalog.Weather)
            {
                if (!scene.IsCity(entry.City))
                {
                    continue;
                }
                foreach (string room in entry.Rooms)
                {
                    if (scene.IsScene(room))
                    {
                        return SetWeather(entry.Count, entry.Motion);
                    }
                }
            }
            return false;
        }

        private bool SetWeather(int count, Vector3 motion)
        {
            if (_material == null)
            {
                var shader = Resources.Load<Shader>(ShaderPath);
                if (shader == null || !shader.isSupported)
                    return false;
                _material = new Material(shader) { hideFlags = HideFlags.DontSave };
            }
            if (_mesh == null)
                _mesh = CreateField();

            _mesh.SetSubMesh(0, DrawRange(count), MeshUpdateFlags.DontRecalculateBounds);
            _motion = motion;
            AliveCount = count;
            return true;
        }

        private static SubMeshDescriptor DrawRange(int count) => new(0, count * 6)
        {
            bounds = FieldBounds,
            vertexCount = count * 4
        };

        // One interleaved stream in Unity's vertex attribute order.
        private struct SnowVertex
        {
            internal Vector3 Seed;
            internal Color32 Variation;
            internal Vector2 Corner;
        }

        // Write directly to the mesh. Lighter weather draws a stable prefix
        // of the same field without rebuilding or uploading particle buffers.
        private static Mesh CreateField()
        {
            var writable = Mesh.AllocateWritableMeshData(1);
            try
            {
                FillField(writable[0]);
            }
            catch
            {
                writable.Dispose();
                throw;
            }
            var mesh = new Mesh { name = "World snow", hideFlags = HideFlags.DontSave };
            Mesh.ApplyAndDisposeWritableMeshData(writable, mesh, MeshUpdateFlags.DontRecalculateBounds);
            mesh.bounds = FieldBounds;
            return mesh;
        }

        private static void FillField(Mesh.MeshData data)
        {
            data.SetVertexBufferParams(Capacity * 4,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            data.SetIndexBufferParams(Capacity * 6, IndexFormat.UInt16);
            var vertices = data.GetVertexData<SnowVertex>();
            var indices = data.GetIndexData<ushort>();
            var random = new System.Random(1988);
            float Sample() => (float)random.NextDouble();
            for (int i = 0; i < Capacity; i++)
            {
                var seed = new Vector3(Sample(), Sample(), Sample());
                Color32 variation = new Color(Sample(), Sample(), Sample(), Sample());
                int v = 4 * i;
                for (int j = 0; j < 4; j++)
                {
                    vertices[v + j] = new SnowVertex
                    {
                        Seed = seed,
                        Variation = variation,
                        Corner = new Vector2((j & 1) * 2 - 1, (j & 2) - 1)
                    };
                }
                int k = 6 * i;
                indices[k] = (ushort)v;
                indices[k + 1] = indices[k + 4] = (ushort)(v + 1);
                indices[k + 2] = indices[k + 3] = (ushort)(v + 2);
                indices[k + 5] = (ushort)(v + 3);
            }

            data.subMeshCount = 1;
            data.SetSubMesh(0, DrawRange(Capacity), MeshUpdateFlags.DontRecalculateBounds);
        }

        private bool CanDraw(Camera camera) =>
            camera != null && camera == _camera && isActiveAndEnabled && AliveCount > 0 &&
            _owner != null && _owner.isActiveAndEnabled && _owner.Snow && _owner.ParticleSnow == this && !_suspended();

        internal bool TryGetDrawData(Camera camera, out Mesh mesh, out Material material, out Matrix4x4 matrix)
        {
            mesh = _mesh;
            material = _material;
            matrix = Matrix4x4.identity;
            if (!CanDraw(camera) || mesh == null || material == null)
                return false;

            var clock = GameTimeProvider.Instance;
            _motion.w = clock.PauseRequested == null ? Time.time : (float)clock.TimeSinceStartup;
            material.SetVector(MotionId, _motion);
            // Scripted views can override the transform's world position.
            matrix = Matrix4x4.Translate(camera.cameraToWorldMatrix.GetColumn(3));
            return true;
        }

        internal bool IsDrawDataCurrent(Camera camera, Mesh mesh, Material material) =>
            CanDraw(camera) && mesh != null && mesh == _mesh && material != null && material == _material;

        internal void RecordDrawSubmission(Camera camera, Mesh mesh, Material material)
        {
            if (IsDrawDataCurrent(camera, mesh, material))
                _lastSubmittedFrame = Time.frameCount;
        }

        internal void Clear()
        {
            AliveCount = 0;
            _lastSubmittedFrame = -1;
        }

        internal void ReleaseResources()
        {
            Clear();
            Destroy(_mesh);
            Destroy(_material);
            _mesh = null;
            _material = null;
            _suspended = null;
            _owner = null;
            _camera = null;
        }

        private void OnDestroy() => ReleaseResources();
    }
}
