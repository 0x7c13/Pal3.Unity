// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Rendering.Water
{
    using System;
    using System.Collections.Generic;
    using Engine.Extensions;
    using UnityEngine;

    internal readonly struct WaterCameraSnapshot
    {
        internal Vector3 Position
        {
            get;
        }

        internal Quaternion Rotation
        {
            get;
        }

        internal Matrix4x4 ViewProjection
        {
            get;
        }

        internal Plane[] FrustumPlanes
        {
            get;
        }

        internal float Aspect
        {
            get;
        }

        internal float FieldOfView
        {
            get;
        }

        internal static WaterCameraSnapshot Capture(UnityEngine.Camera camera, Plane[] planes)
        {
            // Water selection runs before beginCameraRendering synchronizes the transform.
            Pose pose = camera.GetViewPose();
            Matrix4x4 viewProjection = camera.projectionMatrix * camera.worldToCameraMatrix;
            GeometryUtility.CalculateFrustumPlanes(viewProjection, planes);
            return new WaterCameraSnapshot(pose.position, pose.rotation, viewProjection, planes, camera.aspect, camera.fieldOfView);
        }

        internal WaterCameraSnapshot(
            Vector3 position,
            Quaternion rotation,
            Matrix4x4 viewProjection,
            Plane[] frustumPlanes,
            float aspect,
            float fieldOfView)
        {
            Position = position;
            Rotation = rotation;
            ViewProjection = viewProjection;
            FrustumPlanes = frustumPlanes;
            Aspect = aspect;
            FieldOfView = fieldOfView;
        }
    }

    internal readonly struct WaterPlaneSelection
    {
        internal bool HasActivePlane
        {
            get;
        }

        internal float ActivePlaneY
        {
            get;
        }

        internal float ActiveWeight
        {
            get;
        }

        internal bool PlaneSwitched
        {
            get;
        }

        internal int TotalGroupCount
        {
            get;
        }

        internal bool NeedsRefraction
        {
            get;
        }

        internal WaterPlaneSelection(
            bool hasActivePlane,
            float activePlaneY,
            float activeWeight,
            bool planeSwitched,
            int totalGroupCount,
            bool needsRefraction)
        {
            HasActivePlane = hasActivePlane;
            ActivePlaneY = activePlaneY;
            ActiveWeight = activeWeight;
            PlaneSwitched = planeSwitched;
            TotalGroupCount = totalGroupCount;
            NeedsRefraction = needsRefraction;
        }
    }

    /// <summary>
    /// Groups visible horizontal water surfaces by height and selects one primary reflection plane
    /// by camera-visible projected screen area with hysteresis and smooth fade transitions.
    /// </summary>
    internal sealed class WaterPlaneSelector
    {
        internal const float HeightGroupTolerance = 0.22f;
        internal const float HeightMatchTolerance = 0.14f;
        internal const float SwitchAreaRatio = 1.20f;
        internal const float SwitchHoldSeconds = 0.25f;
        internal const float FadeOutSpeed = 8.0f;
        internal const float FadeInSpeed = 5.5f;
        internal const float MinCameraClearance = 0.05f;
        private const float MinVisibleScore = 1e-4f;
        private const int CoverageGridCols = 12;
        private const int CoverageGridRows = 8;
        private const int TotalCoverageSamples = CoverageGridCols * CoverageGridRows;
        private const float OverlapTriggerRatio = 0.25f;
        private const float SaturatedLowerArea = 0.70f;
        private const float CenterZoneExtent = 0.35f;
        private const float MinOverlapBoostCoverage = 0.08f;
        private const float MinOverlapBoostCenterRatio = 0.25f;
        private const float CenterWeightFalloff = 2.0f;
        private const float MaxRayDistance = 500f;

        private enum TransitionState
        {
            Idle,
            FadingIn,
            Active,
            FadingOutForSwitch,
        }

        private struct VisibleCandidate
        {
            public WaterCandidateSnapshot Snapshot;
            public float ScreenScore;
            public float NdcMinX;
            public float NdcMaxX;
            public float NdcMinY;
            public float NdcMaxY;
        }

        private struct HeightGroup
        {
            public float PlaneY;
            public float WeightedYSum;
            public float WeightSum;
            public float RawScreenArea;
            public float VisibleScore;
            public float NdcMinX;
            public float NdcMaxX;
            public float NdcMinY;
            public float NdcMaxY;
            public int GridHits;
            public int CenterHits;
            public float WeightedGridHits;
            public float WorldArea;
            public int PrimaryMemberId;
            public float PrimaryMemberScore;
            public int MinMemberId;
            public int MemberStart;
            public int MemberCount;
        }

        private readonly List<VisibleCandidate> _visible = new();
        private readonly List<HeightGroup> _groups = new();

        private TransitionState _state = TransitionState.Idle;
        private bool _hasActive;
        private float _activePlaneY;
        private int _trackedMemberId;
        private float _weight;

        private bool _hasChallenger;
        private int _challengerMemberId;
        private float _challengerHold;

        internal void Reset()
        {
            _state = TransitionState.Idle;
            _hasActive = false;
            _activePlaneY = 0f;
            _trackedMemberId = 0;
            _weight = 0f;
            _hasChallenger = false;
            _challengerMemberId = 0;
            _challengerHold = 0f;
        }

        internal WaterPlaneSelection Select(
            IReadOnlyList<WaterCandidateSnapshot> candidates,
            in WaterCameraSnapshot camera,
            float deltaTime,
            bool forceImmediate = false,
            bool reflections = true)
        {
            float dt = Mathf.Max(0f, deltaTime);
            BuildHeightGroups(candidates, camera, reflections, out bool needsRefraction);

            if (_groups.Count == 0)
            {
                bool hadActive = _hasActive;
                Reset();
                return new WaterPlaneSelection(false, 0f, 0f, hadActive, 0, needsRefraction);
            }

            int bestIndex = FindBestGroupIndex();
            HeightGroup best = _groups[bestIndex];
            bool planeSwitched = false;

            if (!_hasActive)
            {
                ActivateGroup(best, forceImmediate);
                planeSwitched = true;
                return new WaterPlaneSelection(true, _activePlaneY, _weight, planeSwitched, _groups.Count, needsRefraction);
            }

            int currentIndex = FindTrackedGroupIndex();
            if (currentIndex < 0)
            {
                // Previous plane disappeared or left camera view; switch immediately without sampling old plane.
                ActivateGroup(best, forceImmediate);
                planeSwitched = true;
                return new WaterPlaneSelection(true, _activePlaneY, _weight, planeSwitched, _groups.Count, needsRefraction);
            }

            HeightGroup current = _groups[currentIndex];
            _activePlaneY = current.PlaneY;
            _trackedMemberId = current.PrimaryMemberId;

            bool challengerBeatsCurrent = bestIndex != currentIndex &&
                best.VisibleScore > current.VisibleScore * SwitchAreaRatio;

            if (challengerBeatsCurrent)
            {
                if (_hasChallenger && GroupContainsMember(best, _challengerMemberId))
                {
                    _challengerHold += dt;
                }
                else
                {
                    _hasChallenger = true;
                    _challengerMemberId = best.PrimaryMemberId;
                    _challengerHold = dt;
                }

                if (forceImmediate)
                {
                    ActivateGroup(best, forceImmediate: true);
                    planeSwitched = true;
                    return new WaterPlaneSelection(true, _activePlaneY, _weight, planeSwitched, _groups.Count, needsRefraction);
                }

                if (_challengerHold >= SwitchHoldSeconds)
                {
                    _state = TransitionState.FadingOutForSwitch;
                }
            }
            else
            {
                _hasChallenger = false;
                _challengerMemberId = 0;
                _challengerHold = 0f;
                if (_state == TransitionState.FadingOutForSwitch)
                {
                    _state = _weight >= 0.999f ? TransitionState.Active : TransitionState.FadingIn;
                }
            }

            switch (_state)
            {
                case TransitionState.FadingOutForSwitch:
                    _weight = Mathf.MoveTowards(_weight, 0f, dt * FadeOutSpeed);
                    if (_weight <= 0.001f)
                    {
                        ActivateGroup(best, forceImmediate: false);
                        planeSwitched = true;
                    }
                    break;

                case TransitionState.FadingIn:
                    _weight = forceImmediate ? 1f : Mathf.MoveTowards(_weight, 1f, dt * FadeInSpeed);
                    if (_weight >= 0.999f)
                    {
                        _weight = 1f;
                        _state = TransitionState.Active;
                    }
                    break;

                case TransitionState.Active:
                    _weight = 1f;
                    break;
            }

            return new WaterPlaneSelection(_hasActive, _activePlaneY, _weight, planeSwitched, _groups.Count, needsRefraction);
        }

        internal static float GetCandidateWeight(
            in WaterCandidateSnapshot candidate,
            in WaterPlaneSelection selection,
            float renderedPlaneY,
            bool hasRenderedReflection)
        {
            if (!selection.HasActivePlane || !hasRenderedReflection || selection.ActiveWeight <= 0.001f)
            {
                return 0f;
            }

            if (Mathf.Abs(candidate.PlaneY - selection.ActivePlaneY) > HeightMatchTolerance ||
                Mathf.Abs(candidate.PlaneY - renderedPlaneY) > HeightMatchTolerance)
            {
                return 0f;
            }

            return selection.ActiveWeight;
        }

        internal static float EstimateScreenArea(Bounds bounds, Matrix4x4 viewProjection)
        {
            return EstimateScreenCoverage(
                bounds,
                bounds.center.y,
                viewProjection,
                out _,
                out _,
                out _,
                out _);
        }

        private static float EstimateScreenCoverage(
            Bounds bounds,
            float planeY,
            Matrix4x4 viewProjection,
            out float minX,
            out float maxX,
            out float minY,
            out float maxY)
        {
            // Clip the horizontal water quad against the camera near plane (clip.w >= eps)
            // so large rivers/lakes whose near corners lie behind the camera still yield
            // exact screen-space coverage even at narrow PAL3 field-of-view angles.
            const float nearEps = 1e-4f;
            Vector3 min = bounds.min;
            Vector3 max = bounds.max;

            Vector4 c0 = viewProjection * new Vector4(min.x, planeY, min.z, 1f);
            Vector4 c1 = viewProjection * new Vector4(max.x, planeY, min.z, 1f);
            Vector4 c2 = viewProjection * new Vector4(max.x, planeY, max.z, 1f);
            Vector4 c3 = viewProjection * new Vector4(min.x, planeY, max.z, 1f);

            minX = 1f;
            maxX = -1f;
            minY = 1f;
            maxY = -1f;
            int clippedCount = 0;

            ClipEdgeNear(c0, c1, nearEps, ref minX, ref maxX, ref minY, ref maxY, ref clippedCount);
            ClipEdgeNear(c1, c2, nearEps, ref minX, ref maxX, ref minY, ref maxY, ref clippedCount);
            ClipEdgeNear(c2, c3, nearEps, ref minX, ref maxX, ref minY, ref maxY, ref clippedCount);
            ClipEdgeNear(c3, c0, nearEps, ref minX, ref maxX, ref minY, ref maxY, ref clippedCount);

            if (clippedCount == 0)
            {
                minX = maxX = minY = maxY = 0f;
                return 0f;
            }

            float width = Mathf.Max(0f, maxX - minX);
            float height = Mathf.Max(0f, maxY - minY);
            return width * height * 0.25f;
        }

        private static void ClipEdgeNear(
            in Vector4 a,
            in Vector4 b,
            float nearEps,
            ref float minX,
            ref float maxX,
            ref float minY,
            ref float maxY,
            ref int count)
        {
            bool aIn = a.w >= nearEps;
            bool bIn = b.w >= nearEps;
            if (!aIn && !bIn)
            {
                return;
            }

            if (aIn)
            {
                AccumulateClipPoint(a, ref minX, ref maxX, ref minY, ref maxY, ref count);
            }

            if (aIn != bIn)
            {
                float denom = b.w - a.w;
                float t = Mathf.Abs(denom) > 1e-6f ? (nearEps - a.w) / denom : 0f;
                Vector4 hit = Vector4.Lerp(a, b, Mathf.Clamp01(t));
                hit.w = nearEps;
                AccumulateClipPoint(hit, ref minX, ref maxX, ref minY, ref maxY, ref count);
            }
        }

        private static void AccumulateClipPoint(
            in Vector4 clip,
            ref float minX,
            ref float maxX,
            ref float minY,
            ref float maxY,
            ref int count)
        {
            float invW = 1f / clip.w;
            float ndcX = Mathf.Clamp(clip.x * invW, -1f, 1f);
            float ndcY = Mathf.Clamp(clip.y * invW, -1f, 1f);
            minX = Mathf.Min(minX, ndcX);
            maxX = Mathf.Max(maxX, ndcX);
            minY = Mathf.Min(minY, ndcY);
            maxY = Mathf.Max(maxY, ndcY);
            count++;
        }

        private void ActivateGroup(in HeightGroup group, bool forceImmediate)
        {
            _hasActive = true;
            _activePlaneY = group.PlaneY;
            _trackedMemberId = group.PrimaryMemberId;
            _weight = forceImmediate ? 1f : 0f;
            _state = forceImmediate ? TransitionState.Active : TransitionState.FadingIn;
            _hasChallenger = false;
            _challengerMemberId = 0;
            _challengerHold = 0f;
        }

        private void BuildHeightGroups(IReadOnlyList<WaterCandidateSnapshot> candidates, in WaterCameraSnapshot camera, bool reflections, out bool needsRefraction)
        {
            needsRefraction = false;
            _visible.Clear();
            _groups.Clear();

            if (candidates == null || candidates.Count == 0)
            {
                return;
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                WaterCandidateSnapshot candidate = candidates[i];
                if (!reflections && candidate.IsOpaque)
                    continue;

                if (camera.FrustumPlanes != null && camera.FrustumPlanes.Length == 6 &&
                    !GeometryUtility.TestPlanesAABB(camera.FrustumPlanes, candidate.WorldBounds))
                {
                    continue;
                }

                float score = EstimateScreenCoverage(
                    candidate.WorldBounds,
                    candidate.PlaneY,
                    camera.ViewProjection,
                    out float minX,
                    out float maxX,
                    out float minY,
                    out float maxY);
                // Even a small visible sliver can sample scene color and depth, independently
                // of the minimum area and camera clearance used for mirror selection.
                needsRefraction |= !candidate.IsOpaque && score > 0f;
                if (!reflections)
                {
                    // Surface-only water still refracts the scene. No mirror groups are needed.
                    if (needsRefraction)
                        return;
                    continue;
                }
                if (score <= MinVisibleScore || camera.Position.y <= candidate.PlaneY + MinCameraClearance)
                {
                    continue;
                }

                _visible.Add(new VisibleCandidate
                {
                    Snapshot = candidate,
                    ScreenScore = score,
                    NdcMinX = minX,
                    NdcMaxX = maxX,
                    NdcMinY = minY,
                    NdcMaxY = maxY,
                });
            }

            if (_visible.Count == 0)
            {
                return;
            }

            // Deterministic in-place insertion sort by PlaneY (zero allocation; small N).
            for (int i = 1; i < _visible.Count; i++)
            {
                VisibleCandidate key = _visible[i];
                int j = i - 1;
                while (j >= 0 && _visible[j].Snapshot.PlaneY > key.Snapshot.PlaneY)
                {
                    _visible[j + 1] = _visible[j];
                    j--;
                }

                _visible[j + 1] = key;
            }

            for (int i = 0; i < _visible.Count; i++)
            {
                VisibleCandidate item = _visible[i];
                float weight = Mathf.Max(item.Snapshot.HorizontalArea, 0.01f);

                if (_groups.Count > 0)
                {
                    HeightGroup last = _groups[_groups.Count - 1];
                    if (Mathf.Abs(item.Snapshot.PlaneY - last.PlaneY) <= HeightGroupTolerance)
                    {
                        last.WeightedYSum += item.Snapshot.PlaneY * weight;
                        last.WeightSum += weight;
                        last.PlaneY = last.WeightedYSum / last.WeightSum;
                        last.RawScreenArea += item.ScreenScore;
                        last.VisibleScore = last.RawScreenArea;
                        last.NdcMinX = Mathf.Min(last.NdcMinX, item.NdcMinX);
                        last.NdcMaxX = Mathf.Max(last.NdcMaxX, item.NdcMaxX);
                        last.NdcMinY = Mathf.Min(last.NdcMinY, item.NdcMinY);
                        last.NdcMaxY = Mathf.Max(last.NdcMaxY, item.NdcMaxY);
                        last.WorldArea += item.Snapshot.HorizontalArea;
                        last.MemberCount++;
                        last.MinMemberId = Math.Min(last.MinMemberId, item.Snapshot.CandidateId);
                        if (item.ScreenScore > last.PrimaryMemberScore)
                        {
                            last.PrimaryMemberScore = item.ScreenScore;
                            last.PrimaryMemberId = item.Snapshot.CandidateId;
                        }

                        _groups[_groups.Count - 1] = last;
                        continue;
                    }
                }

                _groups.Add(new HeightGroup
                {
                    PlaneY = item.Snapshot.PlaneY,
                    WeightedYSum = item.Snapshot.PlaneY * weight,
                    WeightSum = weight,
                    RawScreenArea = item.ScreenScore,
                    VisibleScore = item.ScreenScore,
                    NdcMinX = item.NdcMinX,
                    NdcMaxX = item.NdcMaxX,
                    NdcMinY = item.NdcMinY,
                    NdcMaxY = item.NdcMaxY,
                    WorldArea = item.Snapshot.HorizontalArea,
                    PrimaryMemberId = item.Snapshot.CandidateId,
                    PrimaryMemberScore = item.ScreenScore,
                    MinMemberId = item.Snapshot.CandidateId,
                    MemberStart = i,
                    MemberCount = 1,
                });
            }

            if (_groups.Count > 1 && HasMultiLayerOverlap())
            {
                RefineOverlappingGroupScores(camera);
            }
        }

        private bool HasMultiLayerOverlap()
        {
            for (int lo = 0; lo < _groups.Count - 1; lo++)
            {
                HeightGroup lower = _groups[lo];
                float lowerArea = ComputeRectArea(lower.NdcMinX, lower.NdcMaxX, lower.NdcMinY, lower.NdcMaxY);
                for (int hi = lo + 1; hi < _groups.Count; hi++)
                {
                    HeightGroup higher = _groups[hi];
                    float interArea = ComputeRectIntersectionArea(
                        lower.NdcMinX, lower.NdcMaxX, lower.NdcMinY, lower.NdcMaxY,
                        higher.NdcMinX, higher.NdcMaxX, higher.NdcMinY, higher.NdcMaxY);
                    if (interArea <= MinVisibleScore)
                    {
                        continue;
                    }

                    float higherArea = ComputeRectArea(higher.NdcMinX, higher.NdcMaxX, higher.NdcMinY, higher.NdcMaxY);
                    float minArea = Mathf.Max(Mathf.Min(lowerArea, higherArea), 1e-5f);
                    if (interArea / minArea >= OverlapTriggerRatio || lowerArea >= SaturatedLowerArea)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void RefineOverlappingGroupScores(in WaterCameraSnapshot camera)
        {
            float tanHalfFov = Mathf.Tan(Mathf.Clamp(camera.FieldOfView, 1f, 170f) * 0.5f * Mathf.Deg2Rad);
            float aspect = Mathf.Max(0.1f, camera.Aspect);
            Vector3 forward = camera.Rotation * Vector3.forward;
            Vector3 right = camera.Rotation * Vector3.right * (tanHalfFov * aspect);
            Vector3 up = camera.Rotation * Vector3.up * tanHalfFov;
            Vector3 camPos = camera.Position;

            float totalGridWeight = 0f;
            int totalCenterSamples = 0;

            for (int row = 0; row < CoverageGridRows; row++)
            {
                float ny = ((row + 0.5f) / CoverageGridRows) * 2f - 1f;
                bool centerY = Mathf.Abs(ny) <= CenterZoneExtent;

                for (int col = 0; col < CoverageGridCols; col++)
                {
                    float nx = ((col + 0.5f) / CoverageGridCols) * 2f - 1f;
                    float radialWeight = Mathf.Exp(-CenterWeightFalloff * (nx * nx + ny * ny));
                    totalGridWeight += radialWeight;

                    bool inCenterZone = centerY && Mathf.Abs(nx) <= CenterZoneExtent;
                    Vector3 dir = forward + right * nx + up * ny;
                    if (dir.y >= -1e-4f)
                    {
                        continue;
                    }

                    if (inCenterZone)
                    {
                        totalCenterSamples++;
                    }

                    // Walk highest to lowest plane (front-to-back along every downward camera ray).
                    for (int g = _groups.Count - 1; g >= 0; g--)
                    {
                        HeightGroup group = _groups[g];
                        float t = (group.PlaneY - camPos.y) / dir.y;
                        if (t <= 0f || t > MaxRayDistance)
                        {
                            continue;
                        }

                        float hx = camPos.x + dir.x * t;
                        float hz = camPos.z + dir.z * t;
                        if (!GroupContainsHorizontalPoint(group, hx, hz))
                        {
                            continue;
                        }

                        group.GridHits++;
                        group.WeightedGridHits += radialWeight;
                        if (inCenterZone)
                        {
                            group.CenterHits++;
                        }

                        _groups[g] = group;
                        break;
                    }
                }
            }

            float invTotalWeight = totalGridWeight > 1e-5f ? 1f / totalGridWeight : 0f;
            for (int g = 0; g < _groups.Count; g++)
            {
                HeightGroup group = _groups[g];
                if (group.GridHits > 0)
                {
                    float unoccludedFraction = (float)group.GridHits / TotalCoverageSamples;
                    float score = group.WeightedGridHits * invTotalWeight;

                    if (g > 0 && unoccludedFraction >= MinOverlapBoostCoverage && group.CenterHits > 0 &&
                        OverlapsSaturatedLowerGroup(g))
                    {
                        float centerRatio = totalCenterSamples > 0
                            ? (float)group.CenterHits / totalCenterSamples
                            : 0f;
                        if (centerRatio >= MinOverlapBoostCenterRatio)
                        {
                            score *= 1f + 0.5f * centerRatio;
                        }
                    }

                    group.VisibleScore = score;
                }
                else
                {
                    group.VisibleScore = IsCoveredByHigherGroup(g)
                        ? MinVisibleScore
                        : Mathf.Max(MinVisibleScore, group.RawScreenArea * 0.5f);
                }

                _groups[g] = group;
            }
        }

        private bool GroupContainsHorizontalPoint(in HeightGroup group, float x, float z)
        {
            int end = group.MemberStart + group.MemberCount;
            for (int i = group.MemberStart; i < end; i++)
            {
                Bounds b = _visible[i].Snapshot.WorldBounds;
                if (x >= b.min.x && x <= b.max.x && z >= b.min.z && z <= b.max.z)
                {
                    return true;
                }
            }

            return false;
        }

        private bool OverlapsSaturatedLowerGroup(int groupIndex)
        {
            HeightGroup higher = _groups[groupIndex];
            float higherArea = ComputeRectArea(higher.NdcMinX, higher.NdcMaxX, higher.NdcMinY, higher.NdcMaxY);
            if (higherArea <= 1e-5f)
            {
                return false;
            }

            for (int lo = 0; lo < groupIndex; lo++)
            {
                HeightGroup lower = _groups[lo];
                float lowerArea = ComputeRectArea(lower.NdcMinX, lower.NdcMaxX, lower.NdcMinY, lower.NdcMaxY);
                if (lowerArea < SaturatedLowerArea)
                {
                    continue;
                }

                float interArea = ComputeRectIntersectionArea(
                    lower.NdcMinX, lower.NdcMaxX, lower.NdcMinY, lower.NdcMaxY,
                    higher.NdcMinX, higher.NdcMaxX, higher.NdcMinY, higher.NdcMaxY);
                if (interArea / higherArea >= 0.50f)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsCoveredByHigherGroup(int groupIndex)
        {
            HeightGroup target = _groups[groupIndex];
            float targetArea = ComputeRectArea(target.NdcMinX, target.NdcMaxX, target.NdcMinY, target.NdcMaxY);
            if (targetArea <= 1e-5f)
            {
                return false;
            }

            for (int hi = groupIndex + 1; hi < _groups.Count; hi++)
            {
                HeightGroup higher = _groups[hi];
                float interArea = ComputeRectIntersectionArea(
                    target.NdcMinX, target.NdcMaxX, target.NdcMinY, target.NdcMaxY,
                    higher.NdcMinX, higher.NdcMaxX, higher.NdcMinY, higher.NdcMaxY);
                if (interArea / targetArea >= 0.85f)
                {
                    return true;
                }
            }

            return false;
        }

        private static float ComputeRectArea(float minX, float maxX, float minY, float maxY)
        {
            float w = Mathf.Max(0f, maxX - minX);
            float h = Mathf.Max(0f, maxY - minY);
            return w * h * 0.25f;
        }

        private static float ComputeRectIntersectionArea(
            float aMinX,
            float aMaxX,
            float aMinY,
            float aMaxY,
            float bMinX,
            float bMaxX,
            float bMinY,
            float bMaxY)
        {
            float w = Mathf.Max(0f, Mathf.Min(aMaxX, bMaxX) - Mathf.Max(aMinX, bMinX));
            float h = Mathf.Max(0f, Mathf.Min(aMaxY, bMaxY) - Mathf.Max(aMinY, bMinY));
            return w * h * 0.25f;
        }

        private int FindBestGroupIndex()
        {
            int bestIndex = 0;
            for (int i = 1; i < _groups.Count; i++)
            {
                HeightGroup candidate = _groups[i];
                HeightGroup current = _groups[bestIndex];
                if (candidate.VisibleScore > current.VisibleScore + 1e-5f ||
                    (Mathf.Abs(candidate.VisibleScore - current.VisibleScore) <= 1e-5f &&
                        (candidate.WorldArea > current.WorldArea + 1e-3f ||
                            (Mathf.Abs(candidate.WorldArea - current.WorldArea) <= 1e-3f &&
                                candidate.MinMemberId < current.MinMemberId))))
                {
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        private int FindTrackedGroupIndex()
        {
            // First track by member identity so an elevating/draining active plane stays locked cleanly.
            if (_trackedMemberId != 0)
            {
                for (int i = 0; i < _groups.Count; i++)
                {
                    if (GroupContainsMember(_groups[i], _trackedMemberId))
                    {
                        return i;
                    }
                }
            }

            // Fallback to height match if one member of a multi-mesh plane disappeared.
            int bestMatch = -1;
            float bestDelta = HeightGroupTolerance;
            for (int i = 0; i < _groups.Count; i++)
            {
                float delta = Mathf.Abs(_groups[i].PlaneY - _activePlaneY);
                if (delta <= bestDelta)
                {
                    bestDelta = delta;
                    bestMatch = i;
                }
            }

            return bestMatch;
        }

        private bool GroupContainsMember(in HeightGroup group, int memberId)
        {
            int end = group.MemberStart + group.MemberCount;
            for (int i = group.MemberStart; i < end; i++)
            {
                if (_visible[i].Snapshot.CandidateId == memberId)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
