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

        // Each prototype owns a fixed window in the shared visibility buffer.
        private sealed class Batch
        {
            private readonly Mesh _mesh;
            private readonly Material _style;
            private readonly bool _contact;
            private readonly int _first;
            private readonly int _begin;
            private readonly int _end;
            private int _count;
            private Bounds _bounds;

            internal Batch(Mesh mesh, Material style, bool contact, int first, int begin, int end)
            {
                _mesh = mesh;
                _style = style;
                _contact = contact;
                _first = first;
                _begin = begin;
                _end = end;
            }

            internal void Prepare(SceneDetailLayer layer, Vector3 eye, float scale)
            {
                bool dirty = false;
                float scaleSquared = scale * scale;
                for (int i = _begin; i < _end; i++)
                {
                    var part = layer._slices[i];
                    float limit = part.FadeEnd + .5f;
                    bool visible = (part.FadeEnd == 0 || part.Bounds.SqrDistance(eye) * scaleSquared < limit * limit) &&
                        GeometryUtility.TestPlanesAABB(layer._planes, part.Bounds);
                    dirty |= visible != part.Visible;
                    part.Visible = visible;
                }
                if (!dirty)
                {
                    return;
                }

                int cursor = _first;
                for (int i = _begin; i < _end; i++)
                {
                    var part = layer._slices[i];
                    if (!part.Visible)
                    {
                        continue;
                    }
                    if (cursor == _first)
                    {
                        _bounds = part.Bounds;
                    }
                    else
                    {
                        _bounds.Encapsulate(part.Bounds);
                    }
                    for (int j = part.Start; j < part.Start + part.Count; j++)
                    {
                        layer._indices[cursor++] = j;
                    }
                }
                _count = cursor - _first;
                if (_count > 0)
                {
                    layer.QueueUpload(_first, cursor);
                }
            }

            internal void Draw(SceneDetailLayer layer, RenderParams settings)
            {
                if (_count == 0)
                {
                    return;
                }
                settings.worldBounds = _bounds;
                settings.material = _style;
                layer._properties.SetInteger(InstanceOffset, _first);
                Graphics.RenderMeshPrimitives(settings, _mesh, 0, _count);
                if (_contact)
                {
                    settings.material = layer._contactMaterial;
                    Graphics.RenderMeshPrimitives(settings, layer._contactQuad, 0, _count);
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
        private float _preparedScale;
        private GraphicsBuffer _instances;
        // Compact only 4-byte indices, never the transforms. Each prototype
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
            if (_preparedCamera == camera && _preparedScale == scale &&
                _preparedEye.Equals(eye) && _viewProjection.Equals(viewProjection))
            {
                return;
            }

            _preparedCamera = null;
            GeometryUtility.CalculateFrustumPlanes(viewProjection, _planes);
            _properties.SetVector(LodEye, new Vector4(eye.x, eye.y, eye.z, scale));
            foreach (var batch in _batches)
            {
                batch.Prepare(this, eye, scale);
            }
            FlushUpload();
            _preparedCamera = camera;
            _viewProjection = viewProjection;
            _preparedEye = eye;
            _preparedScale = scale;
        }

        private void DrawInstances(ScriptableRenderContext context, UnityEngine.Camera camera)
        {
            if (_instances == null || !isActiveAndEnabled ||
                Rendering.WorldSnapshotRenderer.SceneCamera(camera).cameraType is not (CameraType.Game or CameraType.SceneView) ||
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
            ResetPlantTrails();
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
            _hasBendablePlants = false;
            _plantGrid?.Dispose();
            _plantGrid = null;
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
