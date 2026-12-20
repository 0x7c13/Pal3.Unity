// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using System.IO;
    using Unity.Collections;
    using UnityEngine;
    using UnityEngine.Rendering;

    // A scene owns one instance stream. Register contiguous slices in prototype order.
    public sealed partial class SceneDetailLayer : MonoBehaviour
    {
        private readonly List<Object> _resources = new();
        private bool _activated;

        // Only registered replacements may use the hidden original mesh in reflections.
        private readonly HashSet<MeshRenderer> _reflectionSources = new();

        internal void SetReflectionSource(MeshRenderer renderer, bool active)
        {
            if (active)
            {
                if (!renderer.forceRenderingOff && _reflectionSources.Add(renderer))
                {
                    renderer.forceRenderingOff = true;
                }
            }
            else if (_reflectionSources.Remove(renderer))
            {
                renderer.forceRenderingOff = false;
            }
        }

        internal bool UsesReflectionSource(MeshRenderer renderer) =>
            _reflectionSources.Contains(renderer) && isActiveAndEnabled;

        internal Material CreateMaterial(string name)
        {
            var shader = Resources.Load<Shader>("SceneDetails/" + name);
            if (shader == null || !shader.isSupported)
            {
                throw new InvalidDataException("无法加载场景增强着色器 " + name);
            }
            return Own(new Material(shader));
        }

        internal T Own<T>(T resource) where T : Object
        {
            _resources.Add(resource);
            return resource;
        }

        private Material _material;

        private MaterialPropertyBlock _properties;

        private sealed class Slice
        {
            internal readonly int Start;
            internal readonly int Count;
            internal readonly Bounds Bounds;
            internal readonly float FadeEnd;
            internal bool Visible;

            internal Slice(int start, int count, Bounds bounds, float fadeEnd)
            {
                Start = start;
                Count = count;
                Bounds = bounds;
                FadeEnd = fadeEnd;
            }
        }

        private readonly struct DetailRoot
        {
            internal readonly Vector3 Position;
            internal readonly float NearSquared;
            internal readonly float FarSquared;

            internal DetailRoot(Matrix4x4 pose, float height)
            {
                Position = pose.GetColumn(3);
                float variation = Mathf.Repeat(Position.x * .73f + Position.z * .39f, 1);
                float size = Mathf.Max(.35f, height) * ((Vector3)pose.GetColumn(0)).magnitude;
                float radius = Mathf.Max(.55f, size) * (.9f + variation * .2f);
                NearSquared = 121 * radius * radius;
                FarSquared = 676 * radius * radius;
            }

            internal byte Select(float squared, byte previous)
            {
                // A narrow dead band around the two projected-height thresholds.
                float near = NearSquared * (previous == 0 ? 1.10f : previous == 255 ? 1 : .90f);
                float far = FarSquared * (previous == 2 ? .90f : previous == 255 ? 1 : 1.10f);
                return squared < near ? (byte)0 : squared < far ? (byte)1 : (byte)2;
            }
        }

        // Every prototype owns a fixed window in the shared visibility buffer.
        // A shifting flower LOD cannot invalidate the indices of the grass or stones.
        private sealed class Batch
        {
            private readonly Mesh _mesh;
            private readonly Material _style;
            private readonly bool _contact;
            private readonly int _first;
            private readonly int _begin;
            private readonly int _end;
            private readonly List<DetailRoot> _roots;
            private readonly byte[] _levels;
            private readonly int[] _counts;
            private readonly int[] _triangles;
            private Bounds _bounds;

            internal Batch(Mesh mesh, Material style, bool contact, int first, int begin, int end, List<DetailRoot> roots)
            {
                _mesh = mesh;
                _style = style;
                _contact = contact;
                _first = first;
                _begin = begin;
                _end = end;
                _roots = roots;
                _counts = new int[roots == null ? 1 : 3];
                if (roots != null)
                {
                    _triangles = new int[_counts.Length];
                    for (int i = 0; i < _triangles.Length; i++)
                    {
                        _triangles[i] = (int)mesh.GetIndexCount(i) / 3;
                    }
                    _levels = new byte[roots.Count];
                    System.Array.Fill(_levels, byte.MaxValue);
                }
            }

            internal void Prepare(SceneDetailLayer layer, Vector3 eye, float scale, float ortho, bool reset, bool moving)
            {
                bool dirty = false;
                float scaleSquared = scale * scale;
                for (int i = _begin; i < _end; i++)
                {
                    var part = layer._slices[i];
                    float limit = part.FadeEnd + .5f;
                    bool visible = (part.FadeEnd == 0 || part.Bounds.SqrDistance(eye) * scaleSquared < limit * limit) &&
                        GeometryUtility.TestPlanesAABB(layer._planes, part.Bounds);
                    bool entered = visible && !part.Visible;
                    dirty |= visible != part.Visible;
                    part.Visible = visible;
                    if (!visible || _roots == null || !(moving || entered))
                    {
                        continue;
                    }
                    int start = part.Start - _first;
                    for (int j = start; j < start + part.Count; j++)
                    {
                        var root = _roots[j];
                        float squared = ortho > 0 ? ortho * ortho : (root.Position - eye).sqrMagnitude * scaleSquared;
                        byte next = root.Select(squared, reset || entered ? byte.MaxValue : _levels[j]);
                        dirty |= next != _levels[j];
                        _levels[j] = next;
                    }
                }
                if (!dirty)
                {
                    return;
                }

                bool hasBounds = false;
                int cursor = _first;
                for (int level = 0; level < _counts.Length; level++)
                {
                    int start = cursor;
                    for (int i = _begin; i < _end; i++)
                    {
                        var part = layer._slices[i];
                        if (!part.Visible)
                        {
                            continue;
                        }
                        if (level == 0)
                        {
                            if (!hasBounds)
                            {
                                _bounds = part.Bounds;
                                hasBounds = true;
                            }
                            else
                            {
                                _bounds.Encapsulate(part.Bounds);
                            }
                        }
                        for (int j = part.Start; j < part.Start + part.Count; j++)
                        {
                            if (_levels == null || _levels[j - _first] == level)
                            {
                                layer._indices[cursor++] = j;
                            }
                        }
                    }
                    _counts[level] = cursor - start;
                }
                if (cursor > _first)
                {
                    if (_triangles != null)
                    {
                        MergeSmallLevels();
                    }
                    layer.QueueUpload(_first, cursor);
                }
            }

            // Adjacent ranges already share their material and vertex buffer. Keep
            // the finer silhouettes when an extra draw would save very little.
            private void MergeSmallLevels()
            {
                const int minimumSaving = 1536;
                int finer = -1;
                for (int level = 0; level < _counts.Length; level++)
                {
                    int count = _counts[level];
                    if (count == 0)
                    {
                        continue;
                    }
                    if (finer >= 0 && (long)count * (_triangles[finer] - _triangles[level]) < minimumSaving)
                    {
                        _counts[finer] += count;
                        _counts[level] = 0;
                    }
                    else
                    {
                        finer = level;
                    }
                }
            }

            internal void Draw(SceneDetailLayer layer, RenderParams settings)
            {
                int cursor = _first;
                settings.worldBounds = _bounds;
                settings.material = _style;
                for (int level = 0; level < _counts.Length; level++)
                {
                    int count = _counts[level];
                    if (count == 0)
                    {
                        continue;
                    }
                    layer._properties.SetInteger(InstanceOffset, cursor);
                    Graphics.RenderMeshPrimitives(settings, _mesh, level, count);
                    cursor += count;
                }
                if (_contact && cursor > _first)
                {
                    layer._properties.SetInteger(InstanceOffset, _first);
                    settings.material = layer._contactMaterial;
                    Graphics.RenderMeshPrimitives(settings, layer._contactQuad, 0, cursor - _first);
                }
            }
        }

        private static readonly int LodEye = Shader.PropertyToID("_DetailLodEye");
        private static readonly int InstanceOffset = Shader.PropertyToID("_InstanceOffset");
        private readonly List<Slice> _slices = new();
        private readonly Plane[] _planes = new Plane[6];
        private UnityEngine.Camera _preparedCamera;
        private Matrix4x4 _viewProjection;
        private Vector3 _preparedEye;
        private Vector3 _lodAnchor;
        private float _preparedScale;
        private float _preparedOrtho;
        private GraphicsBuffer _instances;
        // Compact only 4-byte indices, never the transforms. Each active level
        // stays a single draw even when visible cells are disjoint.
        private GraphicsBuffer _visibleIndices;
        private int[] _indices;
        private readonly List<Batch> _batches = new();
        private int _uploadStart;
        private int _uploadEnd;
        private Mesh _contactQuad;
        private Material _contactMaterial;

        public long InstanceBytes => _instances == null ? 0 : (long)_instances.count * (_instances.stride + sizeof(int));

        private void UploadStream<T>(NativeArray<T> data) where T : unmanaged
        {
            _preparedCamera = null;
            _instances = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.Length, System.Runtime.InteropServices.Marshal.SizeOf<T>());
            _instances.SetData(data);
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += ReleaseInstances;
#endif
            _properties = new MaterialPropertyBlock();
            _properties.SetBuffer("_DetailInstances", _instances);
            _indices = new int[data.Length];
            _visibleIndices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.Length, sizeof(int));
            _properties.SetBuffer("_VisibleIndices", _visibleIndices);
            if (isActiveAndEnabled)
            {
                RenderPipelineManager.beginCameraRendering += DrawInstances;
            }
        }

        internal static float LodScale(UnityEngine.Camera camera) =>
            camera.orthographic ? 0 : Mathf.Clamp(Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f) / .435f, .1f, 1.5f);

        // Batches are prepared in buffer order. Merge neighbouring dirty ranges,
        // but skip large unchanged regions such as the grass in a different cell.
        private void QueueUpload(int start, int end)
        {
            const int maxGap = 1024 / sizeof(int);
            if (start - _uploadEnd > maxGap)
            {
                FlushUpload();
            }
            if (_uploadEnd == 0)
            {
                _uploadStart = start;
            }
            _uploadEnd = end;
        }

        private void FlushUpload()
        {
            if (_uploadEnd > 0)
            {
                _visibleIndices.SetData(_indices, _uploadStart, _uploadStart, _uploadEnd - _uploadStart);
                _uploadEnd = 0;
            }
        }

        private void PrepareVisibility(UnityEngine.Camera camera)
        {
            // Only the most recent view owns the shared index buffer. World-space
            // placements and bounds are immutable for the lifetime of this stream.
            var viewProjection = camera.projectionMatrix * camera.worldToCameraMatrix;
            var eye = camera.transform.position;
            float scale = LodScale(camera);
            float ortho = camera.orthographic ? camera.orthographicSize / .435f : 0;
            bool reset = _preparedCamera != camera;
            bool lodChanged = reset || _preparedScale != scale || _preparedOrtho != ortho;
            if (!lodChanged && _preparedEye.Equals(eye) && _viewProjection.Equals(viewProjection))
            {
                return;
            }

            // Accumulate even tiny camera movements from the last LOD selection.
            bool moving = lodChanged || (_lodAnchor - eye).sqrMagnitude > .0064f;
            _preparedCamera = null;
            GeometryUtility.CalculateFrustumPlanes(viewProjection, _planes);
            _properties.SetVector(LodEye, new Vector4(eye.x, eye.y, eye.z, scale));
            foreach (var batch in _batches)
            {
                batch.Prepare(this, eye, scale, ortho, reset, moving);
            }
            FlushUpload();
            if (moving)
            {
                _lodAnchor = eye;
            }
            _preparedCamera = camera;
            _viewProjection = viewProjection;
            _preparedEye = eye;
            _preparedScale = scale;
            _preparedOrtho = ortho;
        }

        private void DrawInstances(ScriptableRenderContext context, UnityEngine.Camera camera)
        {
            if (_instances == null || !isActiveAndEnabled ||
                camera.cameraType is not (CameraType.Game or CameraType.SceneView) ||
                (camera.cullingMask & (1 << gameObject.layer)) == 0)
            {
                return;
            }
            PrepareVisibility(camera);
            var settings = new RenderParams(_material)
            {
                camera = camera,
                layer = gameObject.layer,
                matProps = _properties,
                shadowCastingMode = ShadowCastingMode.Off,
                lightProbeUsage = LightProbeUsage.Off,
                motionVectorMode = MotionVectorGenerationMode.ForceNoMotion
            };
            foreach (var batch in _batches)
            {
                batch.Draw(this, settings);
            }
        }

        private void OnEnable()
        {
            _activated = true;
            if (_instances != null)
            {
                RenderPipelineManager.beginCameraRendering += DrawInstances;
            }
        }

        private void OnDisable()
        {
            _preparedCamera = null;
            RenderPipelineManager.beginCameraRendering -= DrawInstances;
        }

        private void ReleaseInstances()
        {
            _preparedCamera = null;
            _uploadEnd = 0;
            RenderPipelineManager.beginCameraRendering -= DrawInstances;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= ReleaseInstances;
#endif
            _visibleIndices?.Dispose();
            _visibleIndices = null;
            _indices = null;
            _batches.Clear();
            _instances?.Dispose();
            _instances = null;
            _slices.Clear();
        }

        internal void Retire()
        {
            gameObject.SetActive(false);
            // A pack replaced while battle is active may never receive OnDestroy.
            if (!_activated)
            {
                ReleaseResources();
            }
            Destroy(gameObject);
        }

        // Unity may skip OnDestroy for a staging object which has never been active.
        internal void ReleaseResources()
        {
            ReleaseInstances();
            foreach (var resource in _resources)
            {
                if (resource is RenderTexture texture)
                {
                    texture.Release();
                }
                Destroy(resource);
            }
            _resources.Clear();
        }

        private void OnDestroy()
        {
            ReleaseResources();
        }
    }
}
