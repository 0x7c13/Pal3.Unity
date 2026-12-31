// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System.Collections.Generic;
    using Engine.Core.Abstraction;
    using Scene;
    using UnityEngine;

    internal readonly struct WaterGeometryAnalysis
    {
        internal bool IsHorizontal
        {
            get;
        }

        internal Vector3 LocalCentroid
        {
            get;
        }

        internal float HorizontalArea
        {
            get;
        }

        internal float HorizontalRatio
        {
            get;
        }

        internal WaterGeometryAnalysis(bool isHorizontal, Vector3 localCentroid, float horizontalArea, float horizontalRatio)
        {
            IsHorizontal = isHorizontal;
            LocalCentroid = localCentroid;
            HorizontalArea = horizontalArea;
            HorizontalRatio = horizontalRatio;
        }
    }

    internal readonly struct WaterCandidateSnapshot
    {
        internal int CandidateId
        {
            get;
        }

        internal float PlaneY
        {
            get;
        }

        internal Bounds WorldBounds
        {
            get;
        }

        internal float HorizontalArea
        {
            get;
        }

        internal bool IsStatic
        {
            get;
        }

        internal bool IsOpaque
        {
            get;
        }

        internal WaterCandidateSnapshot(int candidateId, float planeY, Bounds worldBounds, float horizontalArea, bool isStatic, bool isOpaque = false)
        {
            CandidateId = candidateId;
            PlaneY = planeY;
            WorldBounds = worldBounds;
            HorizontalArea = horizontalArea;
            IsStatic = isStatic;
            IsOpaque = isOpaque;
        }
    }

    /// <summary>
    /// Tracks a single horizontal Toon water mesh, its original material, and its managed reflection material.
    /// </summary>
    internal sealed class WaterSurfaceCandidate
    {
        internal const float MinHorizontalNormalY = 0.85f;
        internal const float MinHorizontalAreaRatio = 0.70f;
        private const float MinTotalArea = 1e-4f;

        private static readonly int WakeFrameId = Shader.PropertyToID("_WakeFrame");
        private static readonly int WakeMotionId = Shader.PropertyToID("_WakeMotion");
        private static int _nextId;

        internal int Id
        {
            get;
        }

        internal MeshRenderer Renderer
        {
            get;
        }

        internal Transform Transform
        {
            get;
        }

        internal Material OriginalMaterial
        {
            get;
        }

        internal ITexture2D SourceTexture
        {
            get;
        }

        internal WaterGeometryAnalysis Geometry
        {
            get;
        }

        internal bool IsStatic
        {
            get;
        }

        internal bool IsOpaque
        {
            get;
        }

        private readonly bool _hasOriginalAlpha;
        private readonly bool _hasOriginalReceiveShadows;
        private Material _reflectionMaterial;
        private Waterfall _waterfall;
        private WaterImpact _impact;

        internal WaterImpact Impact => _impact ??= new WaterImpact();

        private bool _isSwapped;
        private bool _hasWake;
        private Vector3[] _courseVertices;
        private int[] _courseTriangles;
        private int _courseTriangle;
        private Vector4 _normalWaves;
        private float _appliedWeight = -1f;
        private float _appliedAlpha = float.NaN;
        private float _appliedReceiveShadows = float.NaN;

        internal bool IsAlive => Renderer != null && Transform != null && OriginalMaterial != null;

        internal bool IsRenderable => IsAlive && Renderer.enabled && !Renderer.forceRenderingOff &&
            Renderer.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly && Renderer.gameObject.activeInHierarchy;

        internal bool IsUsingReflectionMaterial => _isSwapped && _reflectionMaterial != null;

        internal float AppliedWeight => _isSwapped ? Mathf.Max(0f, _appliedWeight) : 0f;

        internal WaterSurfaceCandidate(
            MeshRenderer renderer,
            Material originalMaterial,
            ITexture2D sourceTexture,
            WaterGeometryAnalysis geometry,
            bool isStatic,
            bool opaque = false)
        {
            IsOpaque = opaque;
            Id = ++_nextId;
            Renderer = renderer;
            Transform = renderer != null ? renderer.transform : null;
            OriginalMaterial = originalMaterial;
            SourceTexture = sourceTexture;
            Geometry = geometry;
            IsStatic = isStatic;
            _hasOriginalAlpha = originalMaterial != null && WaterMaterialStyle.HasAlphaProperty(originalMaterial);
            _hasOriginalReceiveShadows = originalMaterial != null && WaterMaterialStyle.HasReceiveShadowsProperty(originalMaterial);
        }

        internal static bool TryAnalyzeHorizontalGeometry(
            IReadOnlyList<Vector3> positions,
            IReadOnlyList<int> triangles,
            out WaterGeometryAnalysis analysis)
        {
            if (positions == null || triangles == null || triangles.Count < 3)
            {
                analysis = default;
                return false;
            }

            float totalArea = 0f;
            float horizontalArea = 0f;
            Vector3 weightedCentroid = Vector3.zero;
            int positionCount = positions.Count;

            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                int i0 = triangles[i];
                int i1 = triangles[i + 1];
                int i2 = triangles[i + 2];
                if ((uint)i0 >= (uint)positionCount ||
                    (uint)i1 >= (uint)positionCount ||
                    (uint)i2 >= (uint)positionCount)
                {
                    continue;
                }

                Vector3 v0 = positions[i0];
                Vector3 v1 = positions[i1];
                Vector3 v2 = positions[i2];
                Vector3 cross = Vector3.Cross(v1 - v0, v2 - v0);
                float twiceArea = cross.magnitude;
                if (twiceArea <= 1e-6f)
                {
                    continue;
                }

                float area = twiceArea * 0.5f;
                totalArea += area;

                float upDot = Mathf.Abs(cross.y) / twiceArea;
                if (upDot >= MinHorizontalNormalY)
                {
                    horizontalArea += area;
                    weightedCentroid += (v0 + v1 + v2) * (area / 3f);
                }
            }

            if (totalArea <= MinTotalArea)
            {
                analysis = default;
                return false;
            }

            float ratio = horizontalArea / totalArea;
            bool isHorizontal = ratio >= MinHorizontalAreaRatio && horizontalArea > MinTotalArea;
            Vector3 centroid = horizontalArea > 1e-5f ? weightedCentroid / horizontalArea : Vector3.zero;
            analysis = new WaterGeometryAnalysis(isHorizontal, centroid, horizontalArea, ratio);
            return isHorizontal;
        }

        internal bool TryReadWorldState(bool opaqueCourse, Vector3? hullPosition, out WaterCandidateSnapshot snapshot)
        {
            if (!IsRenderable || !Geometry.IsHorizontal)
            {
                snapshot = default;
                return false;
            }

            Vector3 worldUp = Transform.rotation * Vector3.up;
            if (Mathf.Abs(worldUp.y) < MinHorizontalNormalY)
            {
                snapshot = default;
                return false;
            }

            Bounds bounds = Renderer.bounds;
            float planeY = Transform.TransformPoint(Geometry.LocalCentroid).y;
            if (hullPosition.HasValue && bounds.size.y > 0.01f)
            {
                planeY = CourseHeight(hullPosition.Value, planeY);
            }

            Vector3 lossyScale = Transform.lossyScale;
            float areaScale = Mathf.Abs(lossyScale.x * lossyScale.z);
            snapshot = new WaterCandidateSnapshot(
                Id,
                planeY,
                bounds,
                Geometry.HorizontalArea * areaScale,
                IsStatic,
                IsOpaque || opaqueCourse);
            return true;
        }

        // The river POL spans multiple levels. Keep a single mirror at the water
        // under the hull, including on ramps where the navigation height is stepped.
        private float CourseHeight(Vector3 hull, float fallback)
        {
            if (_courseTriangles == null)
            {
                Mesh mesh = Renderer.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh == null || !mesh.isReadable)
                {
                    _courseTriangles = System.Array.Empty<int>();
                    return fallback;
                }

                _courseVertices = mesh.vertices;
                _courseTriangles = mesh.triangles;
            }

            // Start on the last hit. Most frames only need one XZ triangle test.
            Matrix4x4 world = Transform.localToWorldMatrix;
            int index = _courseTriangle;
            for (int remaining = _courseTriangles.Length; remaining >= 3; remaining -= 3)
            {
                Vector3 origin = world.MultiplyPoint3x4(_courseVertices[_courseTriangles[index]]);
                Vector3 a = world.MultiplyPoint3x4(_courseVertices[_courseTriangles[index + 1]]) - origin;
                Vector3 b = world.MultiplyPoint3x4(_courseVertices[_courseTriangles[index + 2]]) - origin;
                Vector3 normal = Vector3.Cross(a, b);
                if (Mathf.Abs(normal.y) > 1e-6f &&
                    normal.y * normal.y >= MinHorizontalNormalY * MinHorizontalNormalY * normal.sqrMagnitude)
                {
                    Vector3 offset = hull - origin;
                    float u = (offset.z * b.x - offset.x * b.z) / normal.y;
                    float v = (a.z * offset.x - a.x * offset.z) / normal.y;
                    const float tolerance = 1e-5f;
                    if (u >= -tolerance && v >= -tolerance && u + v <= 1f + tolerance)
                    {
                        _courseTriangle = index;
                        return origin.y + u * a.y + v * b.y;
                    }
                }

                index += 3;
                if (index == _courseTriangles.Length)
                {
                    index = 0;
                }
            }

            return fallback;
        }

        internal bool ApplyReflectionMaterial(WaterMaterialStyle style, float reflectionWeight, WaterWake wake = null,
            WaterSceneStyle? sceneStyle = null)
        {
            if (!IsAlive || style == null || !style.IsSurfaceSupported)
            {
                return false;
            }

            if (_reflectionMaterial == null)
            {
                WaterSceneStyle atmosphere = sceneStyle ?? Renderer.GetComponentInParent<GameScene>()?.WaterStyle
                    ?? WaterSceneStyle.Resolve(default, Color.white, false, false);
                Vector3 scale = Transform.lossyScale;
                Color palette = IsOpaque || atmosphere.IsSailingCourse
                    ? WaterMaterialStyle.DefaultPalette
                    : style.ResolvePalette(SourceTexture);
                float area = Geometry.HorizontalArea * Mathf.Abs(scale.x * scale.z);
                _reflectionMaterial = style.CreateReflectionMaterial(OriginalMaterial, atmosphere.ForSurface(palette, area, IsOpaque));
                if (_reflectionMaterial == null)
                {
                    return false;
                }
            }

            if (!_isSwapped || Renderer.sharedMaterial != _reflectionMaterial)
            {
                Renderer.sharedMaterial = _reflectionMaterial;
                if (Geometry.HorizontalRatio < .9999f && _waterfall == null)
                    _waterfall = Waterfall.SplitCurtain(Renderer, _reflectionMaterial);
                _isSwapped = true;
            }

            _impact?.Apply(_reflectionMaterial);
            if (wake != null)
            {
                if (!_hasWake)
                {
                    // The sailing camera follows a miniature boat. Keep the scenery's
                    // normal wave scale outside the game, even in the very same room.
                    _normalWaves = _reflectionMaterial.GetVector(WaterMaterialStyle.WavesId);
                    _reflectionMaterial.SetVector(WaterMaterialStyle.WavesId,
                        Vector4.Scale(_normalWaves, new Vector4(1.7f, 1f, 0.72f, 0.65f)));
                }
                _reflectionMaterial.SetVector(WakeFrameId, wake.Frame);
                _reflectionMaterial.SetVector(WakeMotionId, wake.Motion);
                _hasWake = true;
            }
            else if (_hasWake)
            {
                _reflectionMaterial.SetVector(WaterMaterialStyle.WavesId, _normalWaves);
                _reflectionMaterial.SetVector(WakeMotionId, Vector4.zero);
                _hasWake = false;
            }

            float clampedWeight = Mathf.Clamp01(reflectionWeight);
            WaterMaterialStyle.SyncDynamicProperties(
                _reflectionMaterial,
                OriginalMaterial,
                _hasOriginalAlpha,
                _hasOriginalReceiveShadows,
                clampedWeight,
                ref _appliedWeight,
                ref _appliedAlpha,
                ref _appliedReceiveShadows);
            return true;
        }

        internal void ClearReflectionWeight()
        {
            if (!IsUsingReflectionMaterial || _appliedWeight == 0f)
                return;

            _reflectionMaterial.SetFloat(WaterMaterialStyle.ReflectionWeightId, 0f);
            _appliedWeight = 0f;
        }

        internal void RestoreOriginalMaterial(bool destroyReflectionMaterial)
        {
            _waterfall?.Dispose();
            _waterfall = null;
            if (_isSwapped && Renderer != null && OriginalMaterial != null &&
                Renderer.sharedMaterial == _reflectionMaterial)
            {
                Renderer.sharedMaterial = OriginalMaterial;
            }

            _isSwapped = false;
            _appliedWeight = -1f;
            _appliedAlpha = float.NaN;
            _appliedReceiveShadows = float.NaN;

            if (destroyReflectionMaterial)
            {
                _hasWake = false;
                _impact?.Release();
                WaterMaterialStyle.DestroyMaterial(ref _reflectionMaterial);
            }
        }
    }
}
