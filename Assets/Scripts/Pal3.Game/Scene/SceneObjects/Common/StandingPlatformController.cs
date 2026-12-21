// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects.Common
{
    using System;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Engine.Utilities;
    using GamePlay;
    using UnityEngine;

    public sealed class StandingPlatformController : GameEntityScript
    {
        public event EventHandler<IGameEntity> OnPlayerActorEntered;
        public event EventHandler<IGameEntity> OnPlayerActorExited;

        internal MovableCarrierObject Carrier
        {
            get; set;
        }

        public int LayerIndex { get; private set; }

#if PAL3
        internal bool CarriesAcrossLayers
        {
            get; set;
        }

        internal bool ShouldTransferRiderLayer(int actorId, Vector3 position) =>
            CarriesAcrossLayers && IsPlayerOnDeck(actorId, position);
#endif

        internal int CarriedObjectId
        {
            get; set;
        }

        // The lift trigger also covers the shaft. Only accept a player at deck height.
        internal bool IsPlayerOnDeck(int actorId, Vector3 position) =>
            actorId == _playerActorManager.GetPlayerActorId() && MathF.Abs(position.y - GetPlatformHeight()) <= 0.05f;

        // Share the edge tolerance with the worker planning a deck approach.
        internal const float StandingTolerance = 0.3f;

        internal bool ContainsStandingPoint(Vector3 point) =>
            UnityEngineUtility.IsPointInsideCollider(_collider, point, StandingTolerance);

        internal Func<Vector3, bool> StandablePositionPredicate
        {
            get; set;
        }

        internal Action<Vector3, Vector3, List<Vector3>> AppendTapWayPoints
        {
            get; set;
        }

        internal Func<Vector3, float> DeckOverhang
        {
            get; set;
        }

        internal bool CanStepOnDeck(Vector3 from, Vector3 to, int layerIndex, Tilemap map)
        {
            if (DeckOverhang == null)
                return AllowsStandingAt(to, layerIndex);
            if (LayerIndex != layerIndex)
                return false;

            // Older saves can place the rider on the padded edge. Always
            // allow a step back towards the deck, never further into space.
            float overhang = DeckOverhang(to);
            if (overhang <= 0f)
                return true;
            // Walking off a valid bank is not a stranded rider recovering.
            return overhang < DeckOverhang(from) &&
                (!map.TryGetTile(from, layerIndex, out var tile) || !tile.IsWalkable());
        }

#if PAL3
        // Only the narrow central path continues over the gaps to the banks.
        private const float LinkEnd = 9.8f;
#elif PAL3A
        private const float LinkEnd = 2 * StonePitch;
#endif

        internal void UseTowerStones()
        {
            var pose = _collider.transform;
            AppendTapWayPoints = (from, to, path) =>
            {
                if (_collider != null)
                    AppendStoneCrossing(pose, pose.InverseTransformPoint(from), pose.InverseTransformPoint(to), path);
            };
            DeckOverhang = point => _collider == null ? float.PositiveInfinity : SteppingStoneOverhang(pose.InverseTransformPoint(point));
        }

        private const float StonePitch = 3.603f;
        private const float StoneApothem = 1.51f;
        private const float CrossingHalfWidth = .49f;

#if PAL3
        internal bool TryAppendStoneBankCrossing(Tilemap map, int layer, Vector3 from, Vector3 to, List<Vector3> path)
        {
            if (layer != LayerIndex || _collider == null)
                return false;
            var pose = _collider.transform;
            Vector3 start = pose.InverseTransformPoint(from);
            Vector3 end = pose.InverseTransformPoint(to);
            // A legacy rider outside the narrow link has no walkable bank to start on.
            if (ContainsStandingPoint(from) && (!map.TryGetTile(from, layer, out var tile) || !tile.IsWalkable()))
            {
                AppendStoneCrossing(pose, start, end, path);
                return true;
            }

            if (MathF.Sign(start.z) == MathF.Sign(end.z) ||
                MathF.Abs(start.z) < 2 * StonePitch || MathF.Abs(end.z) < 2 * StonePitch)
                return false;

            int first = path.Count;
            AppendStoneCrossing(pose, start, end, path);
            if (path.Count == first)
                return false;
            if (map.HasDirectWalkingRoute(layer, from, path[first]) && map.HasDirectWalkingRoute(layer, path[^1], to))
                return true;

            path.RemoveRange(first, path.Count - first);
            return false;
        }
#endif

        private void AppendStoneCrossing(UnityEngine.Transform pose, Vector3 start, Vector3 end, List<Vector3> path)
        {
            float dz = end.z - start.z;
            if (dz == 0f)
                return;

            // All gaps share the same width. Check the first exit and last
            // entry, even when the player retargets from inside a gap.
            float edge = System.MathF.Sign(dz) * StoneApothem;
            float exit = (CrossingEdge(start, edge) - start.z) / dz;
            float entry = (CrossingEdge(end, -edge) - start.z) / dz;
            // An old save beside a gap must rejoin the link before moving along it.
            if (exit < 0f && SteppingStoneOverhang(start) > 0f)
                exit = 0f;
            if (!MissesLink(exit) && !MissesLink(entry))
                return;

            AddTurn(exit);
            if (entry != exit)
                AddTurn(entry);

            float CrossingEdge(Vector3 point, float offset)
            {
                // The first walkable bank tile overlaps the corners of the end stone.
                // A click there needs a turn at the bank's own depth before moving sideways.
                const float endOfDeck = 2 * StonePitch + StoneApothem;
                if (System.MathF.Abs(point.z) > endOfDeck)
                {
#if PAL3
                    return System.Math.Clamp(point.z, -LinkEnd, LinkEnd);
#elif PAL3A
                    // Turn as soon as we enter the last stone. Staying on the
                    // centre line until its far rim can lead into the stairs.
                    var map = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene().GetTilemap();
                    int layer = LayerIndex;
                    float side = System.MathF.Sign(point.z);
                    float near = side * (2 * StonePitch - StoneApothem);
                    float rim = side * endOfDeck;
                    Vector3 bank = pose.TransformPoint(point);

                    // Both banks overlap the outer half of the last stone.
                    // The stone supports the diagonal up to that overlap.
                    float overlap = side * (2 * StonePitch + .5f * StoneApothem);
                    // A straight crossing has no waypoint inset. Check its actual line.
                    float t = (near - start.z) / dz;
                    var turn = MissesLink(t) ? LocalTurn(t) : Vector3.Lerp(start, end, t);
                    var join = Vector3.Lerp(turn, point, (overlap - near) / (point.z - near));
                    if (SteppingStoneOverhang(join) <= 0f && map.HasDirectWalkingRoute(layer, pose.TransformPoint(join), bank))
                        return near;

                    var farTurn = LocalTurn((rim - start.z) / dz);
                    return map.HasDirectWalkingRoute(layer, pose.TransformPoint(farTurn), bank) ? rim : point.z;
#endif
                }
                if (System.MathF.Abs(point.z) > 2 * StonePitch && SteppingStoneOverhang(point) > 0f)
                    return point.z;
                // Inside a gap the exit is already behind us. Rounding to the
                // nearer stone can send the player across it and back again.
                float index = (point.z + offset) / StonePitch;
                float stone = offset > 0f ? System.MathF.Floor(index) : System.MathF.Ceiling(index);
                return stone * StonePitch + offset;
            }

            bool MissesLink(float t) => t >= 0f && t <= 1f && System.MathF.Abs(Vector3.Lerp(start, end, t).x) > CrossingHalfWidth;

            void AddTurn(float t)
            {
                if (t >= 0f && t <= 1f)
                    path.Add(pose.TransformPoint(LocalTurn(t)));
            }

            Vector3 LocalTurn(float t)
            {
                // Leave room for the movement controller's waypoint tolerance.
                const float width = CrossingHalfWidth - ActorMovementController.WaypointArrivalTolerance;
                Vector3 point = Vector3.Lerp(start, end, t);
                point.x = System.Math.Clamp(point.x, -width, width);
                return point;
            }
        }

        private static float SteppingStoneOverhang(Vector3 local)
        {
            // _d.pol and _k.pol both have five regular decagonal tops. Connect the short gaps
            // along the centre line without extending the outer corners.
            float x = System.MathF.Abs(local.x);
            float z = System.MathF.Abs(local.z);
            float gap = System.MathF.Max(x - CrossingHalfWidth, z - LinkEnd);
            z = System.MathF.Abs(z - System.MathF.Min(2f, System.MathF.Round(z / StonePitch)) * StonePitch);
            // Signed distances to the three distinct edge normals in one quadrant.
            float rim = System.MathF.Max(z - StoneApothem, System.MathF.Max(
                .95106f * x + .30902f * z - StoneApothem, .58779f * x + .80902f * z - StoneApothem));
            return System.MathF.Min(gap, rim);
        }

        internal bool AllowsStandingAt(Vector3 position, int layerIndex)
        {
#if PAL3
            // Brushing a carrier must not lift a runner off the bank.
            if (Carrier?.RequiresFootContact == true)
                return ReachedDeck(position);
#endif
            if (DeckOverhang != null)
                return LayerIndex == layerIndex && DeckOverhang(position) <= 0f;
            return StandablePositionPredicate == null ||
                (LayerIndex == layerIndex && StandablePositionPredicate(position));
        }

        internal bool HasGroundHeightOverride => _groundHeightOverride != null || GroundHeightAtPosition != null;

        internal Func<Vector3, float> GroundHeightAtPosition
        {
            get; set;
        }

        internal Func<Vector3, (bool Owned, bool Passable)> NativeGroundPassability
        {
            get; set;
        }

        internal (bool Owned, bool Passable) QueryNativeGround(Vector3 position) =>
            NativeGroundPassability?.Invoke(position) ?? (false, false);

        private BoxCollider _collider;
        private Bounds _triggerBounds;
        private float _platformHeightOffset;
        private Func<float> _groundHeightOverride;

        private PlayerActorManager _playerActorManager;

        protected override void OnEnableGameEntity()
        {
            _playerActorManager = ServiceLocator.Instance.Get<PlayerActorManager>();
        }

        protected override void OnDisableGameEntity()
        {
            if (_collider != null)
            {
                _collider.Destroy();
                _collider = null;
            }
        }

        public void Init(Bounds triggerBounds, int layerIndex, float platformHeightOffset = 0f,
            Func<float> groundHeightOverride = null)
        {
            _triggerBounds = triggerBounds;
            LayerIndex = layerIndex;
            _platformHeightOffset = platformHeightOffset;
            _groundHeightOverride = groundHeightOverride;

            if (_collider == null)
            {
                _collider = GameEntity.AddComponent<BoxCollider>();
            }

            _collider.center = _triggerBounds.center;
            _collider.size = _triggerBounds.size;
            _collider.isTrigger = true;
        }

        public Collider GetCollider()
        {
            return _collider;
        }

        internal void SetLayerIndex(int layerIndex) => LayerIndex = layerIndex;

        public float GetPlatformHeight() => GetPlatformHeight(GameEntity.Transform.Position);

        internal float GetPlatformHeight(Vector3 position)
        {
            if (GroundHeightAtPosition != null)
                return GroundHeightAtPosition(position);
            if (_groundHeightOverride != null)
                return _groundHeightOverride();
            // A little bit lower than the collider bounds just to make sure
            // the actor is always inside the collider when standing on the platform.
            return _collider.bounds.max.y + _platformHeightOffset - 0.05f;
        }

#if PAL3
        private ActorController _approachingLeader;

        // Running animations shift the capsule sideways. A leader passing
        // along the bank can touch the trigger before their feet reach it.
        private bool ReachedDeck(Vector3 position)
        {
            position.y = _collider.bounds.center.y;
            return UnityEngineUtility.IsPointInsideCollider(_collider, position, 0.35f);
        }

        private void OnTriggerStay(Collider other)
        {
            if (_approachingLeader == null || other.gameObject != _approachingLeader.gameObject ||
                !ReachedDeck(_approachingLeader.Transform.Position))
                return;

            var leader = _approachingLeader;
            _approachingLeader = null;
            if (leader.GetActor().Id == _playerActorManager.GetPlayerActorId())
                OnPlayerActorEntered?.Invoke(this, leader.GameEntity);
        }
#endif

        protected override void OnTriggerEnterGameEntity(IGameEntity otherGameEntity)
        {
            if (otherGameEntity.GetComponent<ActorController>() is { } actorController &&
                actorController.GetActor().Id == _playerActorManager.GetPlayerActorId())
            {
#if PAL3
                if (Carrier?.RequiresFootContact == true && !ReachedDeck(otherGameEntity.Transform.Position))
                {
                    _approachingLeader = actorController;
                    return;
                }
#endif
                OnPlayerActorEntered?.Invoke(this, otherGameEntity);
            }
        }

        protected override void OnTriggerExitGameEntity(IGameEntity otherGameEntity)
        {
            if (otherGameEntity.GetComponent<ActorController>() is { } actorController &&
                actorController.GetActor().Id == _playerActorManager.GetPlayerActorId())
            {
#if PAL3
                _approachingLeader = null;
#endif
                OnPlayerActorExited?.Invoke(this, otherGameEntity);
            }
        }
    }
}
