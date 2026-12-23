// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.Details
{
    using System.Collections.Generic;
    using Actor.Controllers;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    // Two segments at fixed time offsets. Interpolate between samples so that
    // recovery and the length of the wake do not depend on the frame rate.
    internal struct ScenePlantTrail
    {
        private const float Interval = .2f;

        private Vector3 _recent;
        private Vector3 _middle;
        private Vector3 _oldest;
        private float _elapsed;

        internal bool Active
        {
            get; private set;
        }

        internal Vector3 Foot
        {
            get; private set;
        }

        internal Vector3 Middle => Vector3.Lerp(_middle, _recent, _elapsed / Interval);

        internal Vector3 Tail => Vector3.Lerp(_oldest, _middle, _elapsed / Interval);

        // Preserve the three-float UV stride on the combined-mesh path. Rigid
        // details keep wind in [0,2]. Plants encode mode by sign and height in
        // the fractional part. Keep headroom below one so rounding cannot
        // change wind at the upper limit. Foliage.shader decodes the same scale.
        internal static float EncodeMotion(float wind, float mode, float height) =>
            mode == 0 ? wind : mode * (4 + Mathf.Round(wind * 512) + Mathf.Clamp(height, 0, 31) / 32);

        // Match the scene placement range and reject non-finite coordinates.
        internal static bool IsValidPosition(Vector3 point) => point.sqrMagnitude < 1e10f;

        internal bool Advance(Vector3 position, float deltaTime, bool relocated = false)
        {
            if (relocated || !Active || !(deltaTime >= 0 && deltaTime < 2 * Interval) || (position - Foot).sqrMagnitude > 6.25f)
            {
                _recent = _middle = _oldest = Foot = position;
                _elapsed = 0;
                Active = true;
                return true;
            }
            if (position.Equals(Foot) && (deltaTime == 0 ||
                (position.Equals(_recent) && position.Equals(_middle) && position.Equals(_oldest))))
            {
                return false;
            }
            // Keep a sharp reversal even if it falls between regular samples.
            Vector3 incoming = Foot - _recent;
            if (incoming.sqrMagnitude > .04f && Vector3.Dot(incoming, position - Foot) < 0)
            {
                _oldest = Tail;
                _middle = Middle;
                _recent = Foot;
                _elapsed = 0;
            }
            _elapsed += deltaTime;
            while (_elapsed >= Interval)
            {
                _elapsed -= Interval;
                _oldest = _middle;
                _middle = _recent;
                _recent = Vector3.Lerp(position, Foot, _elapsed / deltaTime);
            }
            Foot = position;
            return true;
        }

        internal static Vector4 Segment(Vector3 delta)
        {
            // Age adds half a unit per segment. Even a stationary segment has
            // nonzero length, so projection needs no division on the GPU.
            delta.y *= 1.75f;
            return new Vector4(delta.x, delta.y, delta.z, 1f / (delta.sqrMagnitude + .25f));
        }

        internal Vector4 Sphere()
        {
            float radius = 1 + Mathf.Sqrt(Mathf.Max((Foot - Middle).sqrMagnitude, (Foot - Tail).sqrMagnitude));
            return new Vector4(Foot.x, Foot.y, Foot.z, radius * radius);
        }
    }

    // A small wrapped grid. Collisions only add candidates, never drop actors.
    // Each cell points to a chain of (foot, step, tail) triples. Zero ends it.
    internal sealed class PlantTrailGrid
    {
        private const int Header = 64;
        internal Vector4[] Data = new Vector4[Header + 96];

        internal int Count
        {
            get; private set;
        }

        internal void Clear()
        {
            System.Array.Clear(Data, 0, Header);
            Count = Header;
        }

        internal void Add(in ScenePlantTrail trail)
        {
            var foot = trail.Foot;
            var middle = trail.Middle;
            var tail = trail.Tail;
            var min = Vector3.Min(foot, Vector3.Min(middle, tail)) - Vector3.one;
            var max = Vector3.Max(foot, Vector3.Max(middle, tail)) + Vector3.one;
            var step = ScenePlantTrail.Segment(middle - foot);
            var end = ScenePlantTrail.Segment(tail - middle);
            // Each axis wraps every 16 cells. Visit each bucket at most once per trail.
            int minX = Mathf.FloorToInt(min.x / 4);
            int minZ = Mathf.FloorToInt(min.z / 4);
            int maxX = Mathf.Min(minX + 15, Mathf.FloorToInt(max.x / 4));
            int maxZ = Mathf.Min(minZ + 15, Mathf.FloorToInt(max.z / 4));
            for (int z = minZ; z <= maxZ; z++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (Count + 3 > Data.Length)
                    {
                        System.Array.Resize(ref Data, Data.Length * 2);
                    }
                    int row = (z & 15) * 4 + ((x & 15) >> 2);
                    int lane = x & 3;
                    Data[Count] = new Vector4(foot.x, foot.y, foot.z, Data[row][lane]);
                    Data[row][lane] = Count;
                    Data[Count + 1] = step;
                    Data[Count + 2] = end;
                    Count += 3;
                }
            }
        }
    }

    public sealed partial class SceneDetailLayer
    {
        private static readonly int PlantFoot = Shader.PropertyToID("_PlantFoot");
        private static readonly int PlantStep = Shader.PropertyToID("_PlantStep");
        private static readonly int PlantTail = Shader.PropertyToID("_PlantTail");
        private static readonly int GridId = Shader.PropertyToID("_PlantGrid");
        private bool _hasBendablePlants;
        private bool _usingGrid;
        private readonly List<Walker> _contacts = new();
        private int _soloPlayerId;
        private GraphicsBuffer _plantGrid;
        private PlantTrailGrid _grid;
        private readonly Dictionary<IGameEntity, Walker> _walkers = new();

        private sealed class Walker
        {
            internal ActorMovementController Movement;
            internal int Placement;
            internal ScenePlantTrail Trail;
        }

        private void ResetPlantTrails()
        {
            _walkers.Clear();
            if (_contacts.Count > 0)
            {
                SetGrid(false);
                SetTrailVector(PlantFoot, Vector4.zero);
                _contacts.Clear();
            }
        }

        private void SetGrid(bool enabled)
        {
            if (_usingGrid == enabled)
            {
                return;
            }
            _usingGrid = enabled;
            void Apply(Material material)
            {
                if (material == null)
                {
                    return;
                }
                if (enabled)
                {
                    material.EnableKeyword("PAL3_TRAIL_GRID");
                }
                else
                {
                    material.DisableKeyword("PAL3_TRAIL_GRID");
                }
            }
            Apply(_material);
            Apply(_plants);
        }

        internal void UpdatePlantTrails(GameScene scene, UnityEngine.Camera camera, int playerId, float deltaTime)
        {
            if (!_hasBendablePlants)
            {
                return;
            }
            bool crowd = _properties != null && SystemInfo.maxComputeBufferInputsVertex >= 3;
            if (!crowd && _soloPlayerId != playerId)
            {
                // The old leader is no longer sampled, even if still visible.
                _walkers.Clear();
                _soloPlayerId = playerId;
            }
            GeometryUtility.CalculateFrustumPlanes(camera, _planes);
            int previousCount = _contacts.Count;
            _contacts.Clear();
            bool changed = false;
            foreach (var (id, entity) in scene.GetAllActorGameEntities())
            {
                if ((!crowd && id != playerId) || entity.IsNullOrDisposed())
                {
                    continue;
                }
                if (!_walkers.TryGetValue(entity, out var walker))
                {
                    walker = new Walker { Movement = entity.GetComponent<ActorMovementController>() };
                    _walkers.Add(entity, walker);
                }
                var movement = walker.Movement;
                if (movement == null || !movement.HasVisiblePose)
                {
                    changed |= walker.Trail.Active;
                    walker.Trail = default;
                    continue;
                }
                Vector3 point = entity.Transform.Position;
                if (!ScenePlantTrail.IsValidPosition(point) ||
                    !GeometryUtility.TestPlanesAABB(_planes, new Bounds(point + Vector3.up, new Vector3(2, 4, 2))) ||
                    entity.Transform.LocalScale.x == 0f)
                {
                    changed |= walker.Trail.Active;
                    walker.Trail = default;
                    continue;
                }
                changed |= walker.Trail.Advance(point, deltaTime, walker.Placement != movement.PlacementVersion);
                walker.Placement = movement.PlacementVersion;
                _contacts.Add(walker);
            }
            // Once every trail has settled, reuse the grid already on the GPU.
            int count = _contacts.Count;
            if (!changed && previousCount == count)
            {
                return;
            }
            SetGrid(count > 1);
            if (count > 1)
            {
                _grid ??= new PlantTrailGrid();
                _grid.Clear();
                foreach (var walker in _contacts)
                {
                    _grid.Add(walker.Trail);
                }
                if (_plantGrid == null || _plantGrid.count < _grid.Count)
                {
                    _plantGrid?.Dispose();
                    _plantGrid = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _grid.Data.Length, 16);
                    _properties.SetBuffer(GridId, _plantGrid);
                }
                _plantGrid.SetData(_grid.Data, 0, 0, _grid.Count);
                return;
            }
            if (count == 0)
            {
                SetTrailVector(PlantFoot, Vector4.zero);
            }
            else
            {
                var first = _contacts[0].Trail;
                SetTrailVector(PlantFoot, first.Sphere());
                SetTrailVector(PlantStep, ScenePlantTrail.Segment(first.Middle - first.Foot));
                SetTrailVector(PlantTail, ScenePlantTrail.Segment(first.Tail - first.Middle));
            }
        }

        private void SetTrailVector(int id, Vector4 value)
        {
            if (_properties != null)
            {
                _properties.SetVector(id, value);
            }
            else if (_material != null)
            {
                _material.SetVector(id, value);
            }
        }
    }
}
