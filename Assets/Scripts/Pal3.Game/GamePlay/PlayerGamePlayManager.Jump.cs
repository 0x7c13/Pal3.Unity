// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Renderer;
    using Scene;
#if PAL3
    using Actor.Controllers;
    using Engine.Services;
    using GameSystems.Minimap;
    using Scene.SceneObjects.Common;
    using Script.Waiter;
    using Scene.SceneObjects;
#endif
    using State;

    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    public partial class PlayerGamePlayManager
    {
        private const float MIN_JUMP_DISTANCE = 1.2f;
        private const float MAX_JUMP_DISTANCE = 8f;
        private const float MAX_JUMP_Y_DIFFERENTIAL = 3.5f;
#if PAL3A
        private const float JUMP_HEIGHT = 6f;
#endif

        private int _jumpableAreaEnterCount;

        private IGameEntity _jumpIndicatorGameEntity;
        private AnimatedBillboardRenderer _jumpIndicatorRenderer;

#if PAL3
        private DivineTreePortalObject _lotus;
        private IGameEntity _lotusEntity;
        private bool _sceneHasLotus;

        // Type 38 occupies a circle of original NAV cells. The standing platform
        // collider carries the rider, but its square corners do not allow jumping.
        private DivineTreePortalObject LotusAt(GameScene scene, int layer, Vector2Int tile)
        {
            if (!_sceneHasLotus || scene == null)
                return null;
            var map = ServiceLocator.Instance.Get<MinimapManager>().GetInteractionNavigationMap(scene, refresh: false);
            if (map == null || !map.TryGetObjectOwnerId(layer, tile.x, tile.y, out int id))
                return null;
            return scene.GetSceneObject(id) is DivineTreePortalObject { IsActivated: true } lotus ? lotus : null;
        }

        private void UpdateLotusContact(float deltaTime)
        {
            var scene = _sceneManager.GetCurrentScene();
            var lotus = LotusAt(scene, _playerActorMovementController.GetCurrentLayerIndex(),
                _playerActorMovementController.GetTilePosition());
            // Reactivation can replace the platform between field updates
            // while the scene keeps the same DivineTreePortalObject.
            if (ReferenceEquals(_lotus, lotus) && ReferenceEquals(_lotusEntity, lotus?.GetGameEntity()))
            {
                // Only advance after rechecking the actual tile. Battle suspension
                // and scripts can relocate the player before field control resumes.
                if (lotus != null && lotus.TryAdvanceCountdown(deltaTime))
                {
                    LeaveLotus();
                    StartInteraction(InteractWithSceneObjectAsync(lotus, startedByPlayer: false));
                }
                return;
            }

            LeaveLotus();
            if (lotus != null)
            {
                _lotus = lotus;
                _lotusEntity = lotus.GetGameEntity();
                PlayerActorEnteredJumpableArea();
                lotus.EnterPlatform();
            }
        }

        private static Vector3 FindTargetedJumpLanding(GameScene scene, int layer, Vector3 start, Vector3 target)
        {
            var navigation = ServiceLocator.Instance.Get<MinimapManager>().GetInteractionNavigationMap(scene);
            if (navigation == null)
                return start;
            Tilemap map = scene.GetTilemap();
            // Role::JumpTo measures the full offset before replacing its height.
            Vector3 destination = Vector3.MoveTowards(start, target, 168f.ToUnityDistance());
            Vector2Int from = map.GetTilePosition(start, layer);
            Vector2Int to = map.GetTilePosition(destination, layer);
            Vector2Int nearest = navigation.FindReachableJumpTile(layer, from, to);
            if (nearest != to)
                destination = map.GetWorldPosition(nearest, layer);
            destination.y = navigation.GetGroundHeight(layer, destination);
            // A lotus can support a rider over blocked NAV. Ordinary landings
            // retain the walk-off check for isolated one- and two-cell islands.
            if (!navigation.CanGoTile(layer, nearest.x, nearest.y) || !map.TryGetTile(nearest, layer, out var tile))
                return start;
            if (navigation.TryGetObjectOwnerId(layer, nearest.x, nearest.y, out int id) &&
                scene.GetSceneObject(id) is { IsActivated: true } owner)
            {
                if (owner is DivineTreePortalObject)
                    return destination;
                if (!tile.IsWalkable() && owner.GetGameEntity()?.GetComponent<StandingPlatformController>() is { } platform &&
                    platform.LayerIndex == layer && platform.ContainsStandingPoint(destination) &&
                    platform.AllowsStandingAt(destination, layer))
                    return destination;
            }
            if (!tile.IsWalkable() || scene.FindTrap(layer, nearest, destination) != null ||
                !HasWalkingExit(scene, layer, nearest, destination.y))
                return start;
            if (scene.IsPositionInsideJumpableArea(layer, nearest) ||
                map.HasDirectWalkingRoute(layer, destination, start))
                return destination;

            // On the far bank the tap can be just beyond the trigger (M01/1).
            // Require a walk back into the same jump area, not across the gap.
            var trace = map.TraceTiles(layer, destination, start);
            while (trace.Cell != trace.Target)
            {
                trace.Advance(out _);
                var cell = trace.Cell;
                if (!navigation.CanGoTile(layer, cell.x, cell.y))
                    break;
                if (scene.IsPositionInsideJumpableArea(layer, cell, from) &&
                    map.HasDirectWalkingRoute(layer, destination, map.GetWorldPosition(cell, layer)))
                    return destination;
            }
            return start;
        }

        private void LeaveLotus()
        {
            if (_lotus == null)
                return;
            _lotus.CancelCountdown();
            _lotus = null;
            _lotusEntity = null;
            PlayerActorExitedJumpableArea();
        }
#endif

        private void JumpToTapPosition()
        {
            if (!_lastInputTapPosition.HasValue)
                return;

            if (!_physicsManager.TryCameraRaycastFromScreenPoint(_lastInputTapPosition.Value,
                    out (Vector3 hitPoint, IGameEntity colliderGameEntity) hitResult))
                return;

#if PAL3
            int layer = _playerActorMovementController.GetCurrentLayerIndex();
            var scene = _sceneManager.GetCurrentScene();
            if (_sceneHasLotus && scene != null &&
                LotusAt(scene, layer, scene.GetTilemap().GetTilePosition(hitResult.hitPoint, layer)) is { } lotus &&
                ReferenceEquals(hitResult.colliderGameEntity.NativeObject, lotus.GetGameEntity().NativeObject))
            {
                StartInteraction(JumpAsync(hitResult.hitPoint));
                return;
            }
            if (hitResult.colliderGameEntity.GetComponent<NavMesh>() is { } mesh &&
                mesh.NavLayerIndex == layer)
#elif PAL3A
            if (hitResult.colliderGameEntity.GetComponent<NavMesh>() != null)
#endif
            {
                StartInteraction(JumpAsync(hitResult.hitPoint));
            }
        }

        public void PlayerActorEnteredJumpableArea()
        {
            if (_jumpIndicatorGameEntity.IsNullOrDisposed())
            {
                ISprite[] sprites = _resourceProvider.GetJumpIndicatorSprites();

                _jumpIndicatorGameEntity = GameEntityFactory.Create($"JumpIndicator",
                    _playerActorGameEntity, worldPositionStays: false);
                _jumpIndicatorGameEntity.Transform.LocalScale = new Vector3(3f, 3f, 3f);
                _jumpIndicatorGameEntity.Transform.LocalPosition = new Vector3(0f,
                    _playerActorActionController.GetActorHeight() + 1f, 0f);

                _jumpIndicatorRenderer = _jumpIndicatorGameEntity.AddComponent<AnimatedBillboardRenderer>();
                _jumpIndicatorRenderer.Init(sprites, 4);
            }

            if (_jumpableAreaEnterCount == 0)
            {
                _jumpIndicatorRenderer.StartAnimation(-1);
            }

            _jumpableAreaEnterCount++;
        }

        public void PlayerActorExitedJumpableArea()
        {
            // Scene teardown can reset the indicator before its areas deactivate.
            if (_jumpableAreaEnterCount == 0)
                return;

            _jumpableAreaEnterCount--;

            if (_jumpableAreaEnterCount == 0 && _jumpIndicatorRenderer != null)
            {
                _jumpIndicatorRenderer.StopAnimation();
            }
        }

        // Input callbacks may precede the field update after a teleport, leader
        // change or area activation. Use the takeoff tile, not last frame's prompt.
        private bool CanJumpFromCurrentTile()
        {
            if (_gameStateManager.GetCurrentState() != GameState.Gameplay ||
                !_playerActorManager.IsPlayerInputEnabled() || !_playerActorManager.IsPlayerActorControlEnabled() ||
                _playerActorGameEntity.IsNullOrDisposed() || _sceneManager.GetCurrentScene() is not { } scene)
                return false;

            int layer = _playerActorMovementController.GetCurrentLayerIndex();
            Vector2Int tile = _playerActorMovementController.GetTilePosition();
#if PAL3
            if (LotusAt(scene, layer, tile) != null)
                return true;
#endif
            // A jump input can precede the first field update after a script.
            if (scene.HasTraps && scene.FindTrap(layer, tile, _playerActorGameEntity.Transform.Position) != null)
                return false;
            return scene.IsPositionInsideJumpableArea(layer, tile);
        }

        private bool IsPlayerActorInsideJumpableArea()
        {
            return _jumpableAreaEnterCount > 0;
        }

        private void ResetAndDisposeJumpIndicators()
        {
            _jumpableAreaEnterCount = 0;

            if (_jumpIndicatorRenderer != null)
            {
                _jumpIndicatorRenderer.StopAnimation();
                _jumpIndicatorRenderer.Destroy();
                _jumpIndicatorRenderer = null;
            }

            if (_jumpIndicatorGameEntity != null)
            {
                _jumpIndicatorGameEntity.Destroy();
                _jumpIndicatorGameEntity = null;
            }
        }

        // Two tile centers can be a few float ULPs short of 1.2 after
        // conversion from the scene origin, particularly near map edges.
        private static bool InJumpRange(float distance) =>
            distance >= MIN_JUMP_DISTANCE - .0001f && distance <= MAX_JUMP_DISTANCE + .0001f;

        // Some NAV islands are only one or two walkable cells. Require a
        // third reachable cell so the actor can walk away from the landing.
        private static bool HasWalkingExit(GameScene scene, int layer, Vector2Int tile, float height)
        {
            Tilemap map = scene.GetTilemap();
            bool TryStep(Vector2Int origin, float y, Vector2Int excluded, out Vector2Int next)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        next = origin + new Vector2Int(dx, dy);
                        if (next != origin && next != excluded &&
                            map.TryGetTile(next, layer, out var neighbor) && neighbor.IsWalkable() &&
                            MathF.Abs(neighbor.GameBoxYPosition.ToUnityYPosition() - y) <= scene.MaxWalkingStep)
                            return true;
                    }
                }
                next = default;
                return false;
            }

            return TryStep(tile, height, tile, out var first) &&
                (TryStep(tile, height, first, out _) ||
                    TryStep(first, map.GetWorldPosition(first, layer).y, tile, out _));
        }

#if PAL3A
        // The upper and lower branches share one NAV layer in both rooms.
        private const float MAX_BRANCH_DROP = 5.5f;

        private static bool IsShaoyangBranch(GameScene scene) =>
            scene.GetSceneInfo().Is("m16", "1") || scene.GetSceneInfo().Is("m16", "3");

        // The high bank can extend almost to either endpoint. Travel horizontally
        // while the actor is above both banks, easing in and out at the edges.
        internal static Vector3 BranchJumpPosition(Vector3 start, Vector3 landing, float progress)
        {
            if (progress <= 0f)
                return start;
            if (progress >= 1f)
                return landing;

            const float rise = JUMP_HEIGHT * .5f;
            float peak = MathF.Max(start.y, landing.y) + rise;
            float phase = 2f * progress - 1f;
            float height = peak - (phase < 0f ? start.y : landing.y);

            // At +/-span the longer half of the parabola meets the higher bank.
            float span = MathF.Sqrt(rise / (rise + MathF.Abs(start.y - landing.y)));
            float u = Math.Clamp(.5f * (1f + phase / span), 0f, 1f);
            Vector3 position = Vector3.Lerp(start, landing, u * u * (3f - 2f * u));
            position.y = peak - height * phase * phase;
            return position;
        }

        // Only assist a missed ray. Never turn a valid jump along the bank
        // into a one-way drop, or leave the activated takeoff rectangle.
        private static Vector3 FindLowerBranch(GameScene scene, int layer, Vector3 start, Vector3 forward)
        {
            Tilemap map = scene.GetTilemap();
            Vector2Int from = map.GetTilePosition(start, layer);
            Vector3 landing = start;
            float bestAlignment = UnityEngine.Mathf.Cos(22.5f * UnityEngine.Mathf.Deg2Rad);
            int bestClearance = 0;
            foreach (int id in scene.GetAllActivatedSceneObjects())
            {
                var info = scene.GetSceneObject(id).ObjectInfo;
                var rect = info.TileMapTriggerRect;
                if (info.Type != SceneObjectType.JumpableArea || info.LayerIndex != layer ||
                    !rect.IsPointInsideRect(from.x, from.y))
                    continue;

                for (int y = rect.Top; y <= rect.Bottom; y++)
                {
                    for (int x = rect.Left; x <= rect.Right; x++)
                    {
                        Vector2Int tile = new(x, y);
                        if (!map.TryGetTile(tile, layer, out var floor) || !floor.IsWalkable())
                            continue;
                        Vector3 candidate = map.GetWorldPosition(tile, layer);
                        float drop = start.y - candidate.y;
                        if (drop <= scene.MaxWalkingStep || drop > MAX_BRANCH_DROP)
                            continue;
                        Vector3 offset = candidate - start;
                        offset.y = 0f;
                        float distance = offset.magnitude;
                        if (!InJumpRange(distance))
                            continue;
                        float alignment = Vector3.Dot(forward, offset / distance);
                        if (alignment < bestAlignment ||
                            (UnityEngine.Mathf.Approximately(alignment, bestAlignment) && floor.DistanceToNearestObstacle <= bestClearance) ||
                            scene.FindTrap(layer, tile, candidate) != null || !HasWalkingExit(scene, layer, tile, candidate.y))
                            continue;
                        bestAlignment = alignment;
                        bestClearance = floor.DistanceToNearestObstacle;
                        landing = candidate;
                    }
                }
            }
            return landing;
        }
#endif

        // A ray can clip a one- or two-cell notch in the takeoff bank.
        // Check for a short walk along its rim before treating it as a gap.
        private static bool CanSkirtNotch(GameScene scene, int layer, Vector2Int from, Vector2Int to, float height,
            int remaining = 3)
        {
            static int Distance(Vector2Int a, Vector2Int b) => Math.Max(Math.Abs(a.x - b.x), Math.Abs(a.y - b.y));

            int steps = Distance(from, to);
            if (steps > remaining)
                return false;

            Tilemap map = scene.GetTilemap();
            if (steps == 1)
                return MathF.Abs(map.GetWorldPosition(to, layer).y - height) <= scene.MaxWalkingStep;

            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    Vector2Int next = from + new Vector2Int(dx, dy);
                    // A diagonal notch can require a sideways step first.
                    if (next == from || Distance(next, to) >= remaining ||
                        !map.TryGetTile(next, layer, out var floor) || !floor.IsWalkable())
                        continue;
                    float y = floor.GameBoxYPosition.ToUnityYPosition();
                    if (MathF.Abs(y - height) <= scene.MaxWalkingStep && CanSkirtNotch(scene, layer, next, to, y, remaining - 1))
                        return true;
                }
            }
            return false;
        }

        private enum LandingPriority
        {
            None,
            NearBank,
            BeyondNotch,
            FarBank,
            OtherLayer,
            SelectedPoint
        }

        internal static (Vector3 position, int layer) FindJumpLanding(GameScene scene, int layer,
            Vector3 start, Vector3 forward, Vector3? target = null)
        {
            Tilemap map = scene.GetTilemap();
            Vector2Int from = map.GetTilePosition(start, layer);
#if PAL3
            // The two damaged NAV areas need their existing rim and takeoff-only
            // handling, including old saves on the M10 wall margin. Unaimed
            // controller jumps still choose a reachable bank along the facing.
            if (target.HasValue && !scene.GetSceneInfo().Is("m10", "2") && !scene.GetSceneInfo().Is("m15", "b1"))
                return (FindTargetedJumpLanding(scene, layer, start, target.Value), layer);
#elif PAL3A
            bool branches = IsShaoyangBranch(scene);
            bool atRim = branches && map.TryGetTile(from, layer, out var origin) && origin.DistanceToNearestObstacle == 2;

            bool HasRisingLip(Vector2Int destination)
            {
                var edge = from + new Vector2Int(Math.Sign(destination.x - from.x), Math.Sign(destination.y - from.y));
                if (!map.TryGetTile(edge, layer, out var tile) || !tile.HasGround() || tile.DistanceToNearestObstacle != 1)
                    return false;
                float rise = tile.GameBoxYPosition.ToUnityYPosition() - start.y;
                return rise > .001f && rise <= 12f.ToUnityDistance();
            }
#endif
            bool CanLand(int index, Vector2Int tile, float height, bool sameArea)
            {
                float drop = start.y - height;
                bool withinHeight = MathF.Abs(drop) <= MAX_JUMP_Y_DIFFERENTIAL;
#if PAL3A
                // A narrow branch loses its last few takeoff cells to the
                // wall margin. Keep the return jump within the same trigger
                // and allow at most half a tile of additional rise.
                if (!withinHeight && branches && sameArea)
                    withinHeight = drop > 0f ? drop <= MAX_BRANCH_DROP :
                        atRim && -drop <= MAX_JUMP_Y_DIFFERENTIAL + 6f.ToUnityDistance() && HasRisingLip(tile);
#endif
                if (!withinHeight)
                    return false;
#if PAL3
                // M15/B1 has takeoff triggers only.
                if (scene.GetSceneInfo().Is("m15", "b1"))
                    return true;
#endif
                return (sameArea || scene.IsPositionInsideJumpableArea(index, tile)) &&
                    HasWalkingExit(scene, index, tile, height);
            }

            Vector3 direction = target.HasValue ? target.Value - start : forward;
            direction.y = 0f;
            float distance = direction.magnitude;
            if (distance < .0001f)
                return (start, layer);
            direction /= distance;

            // A short click must never turn into a full-range drop. Inspect
            // the exact endpoint as well as the intermediate ray samples.
            float limit = target.HasValue ? MathF.Min(distance, MAX_JUMP_DISTANCE) : MAX_JUMP_DISTANCE;
            if (!InJumpRange(limit))
                return (start, layer);
            Vector3 best = start;
            int bestLayer = layer;
            LandingPriority bestPriority = LandingPriority.None;
            int bestClearance = 0;
            float bestHeightError = float.PositiveInfinity;
            int steps = (int)MathF.Ceiling(limit * 10f);
            for (int index = 0; index < map.GetLayerCount(); index++)
            {
#if PAL3
                if (target.HasValue && index != layer)
                    continue;
#endif
                bool crossedNotch = false;
                bool crossedFalseFloor = false;
                bool crossedGap = false;
                bool reachedBank = false;
                Vector2Int previousFloor = map.GetTilePosition(start, index);
                float previousHeight = start.y;
                bool crossedEmptyCell = false;
                Vector2Int? lastCandidate = null;
                for (int step = 1; step <= steps; step++)
                {
                    bool selected = step == steps && target.HasValue && InJumpRange(distance);
                    float range = step == steps ? limit : step * .1f;
                    Vector3 candidate = selected ? target.Value : start + direction * range;
                    Vector2Int tile = map.GetTilePosition(candidate, index);
                    bool walkable = map.TryGetTile(tile, index, out var floor) && floor.IsWalkable();
#if PAL3
                    // Five M10/2 rim cells report zero instead of either overlapping
                    // surface. They cannot support a landing or connect the two banks.
                    if (walkable && index == 1 && tile.y == 79 && tile.x is >= 14 and <= 18 &&
                        floor.GameBoxYPosition == 0f && scene.GetSceneInfo().Is("m10", "2"))
                    {
                        crossedFalseFloor = true;
                        walkable = false;
                    }
#endif
                    if (!walkable)
                    {
                        crossedEmptyCell = true;
                        continue;
                    }

                    candidate.y = floor.GameBoxYPosition.ToUnityYPosition();
                    Vector2Int delta = tile - previousFloor;
                    bool gap = Math.Abs(delta.x) > 1 || Math.Abs(delta.y) > 1;
                    if (!gap && MathF.Abs(candidate.y - previousHeight) > scene.MaxWalkingStep)
                    {
                        // A diagonal through an exact grid corner can miss
                        // both empty cells between two disconnected ledges.
                        gap = crossedEmptyCell || (delta.x != 0 && delta.y != 0 &&
                            (!map.TryGetTile(new Vector2Int(tile.x, previousFloor.y), index, out var sideX) || !sideX.IsWalkable()) &&
                            (!map.TryGetTile(new Vector2Int(previousFloor.x, tile.y), index, out var sideY) || !sideY.IsWalkable()));
                    }
                    if (gap)
                    {
                        // Beyond the false floor the ray may clip a corner of the
                        // same lower bank. Stop only if it is a separate island.
                        if (reachedBank && (!crossedFalseFloor ||
                            !CanSkirtNotch(scene, index, previousFloor, tile, previousHeight)))
                            break;

                        // Keep the rim as a fallback if there is no farther bank.
                        if (!crossedGap && index == layer && MathF.Abs(candidate.y - previousHeight) <= scene.MaxWalkingStep &&
                            CanSkirtNotch(scene, index, previousFloor, tile, previousHeight))
                            crossedNotch = true;
                        else
                            crossedGap = true;
                    }
                    // M10/2 has a walkable cliff foot directly below the ledge.
                    // An unwalkable rise can start the far bank, but must not
                    // split it again if the ray already crossed the gap.
                    else if (!crossedGap && index == layer && candidate.y > start.y &&
                        candidate.y - previousHeight > scene.MaxWalkingStep && scene.IsPositionInsideJumpableArea(index, tile, from))
                    {
                        crossedGap = true;
                    }
                    crossedEmptyCell = false;
                    previousFloor = tile;
                    previousHeight = candidate.y;
                    if (!InJumpRange(range) || (!selected && lastCandidate == tile))
                        continue;
                    lastCandidate = tile;
                    bool sameArea = index == layer && scene.IsPositionInsideJumpableArea(index, tile, from);
                    // A high central platform (M16/3 area 22) may slope down
                    // into reach. Do not jump through it to a second low bank.
                    if (crossedGap && sameArea && candidate.y - start.y > MAX_JUMP_Y_DIFFERENTIAL)
                        reachedBank = true;
                    if (scene.FindTrap(index, tile, candidate) != null || !CanLand(index, tile, candidate.y, sameArea))
                        continue;
                    reachedBank = crossedGap;
                    LandingPriority priority = LandingPriority.NearBank;
                    if (selected)
                    {
                        float error = MathF.Abs(target.Value.y - candidate.y);
                        if (error >= bestHeightError)
                            continue;
                        bestHeightError = error;
                        priority = LandingPriority.SelectedPoint;
                    }
                    else if (index != layer)
                        priority = LandingPriority.OtherLayer;
                    else if (crossedGap)
                        priority = LandingPriority.FarBank;
                    else if (crossedNotch)
                        priority = LandingPriority.BeyondNotch;

                    if (priority < bestPriority)
                        continue;
                    if (!selected && priority == bestPriority)
                    {
                        // In M10/2 the walkable foot of a cliff can span several
                        // diagonal samples. Compare the entire bank, not one step.
                        bool cliff = priority == LandingPriority.FarBank &&
                            MathF.Abs(candidate.y - best.y) > scene.MaxWalkingStep;
                        if (cliff ? candidate.y < best.y : floor.DistanceToNearestObstacle <= bestClearance)
                            continue;
                    }
                    best = candidate;
                    bestLayer = index;
                    bestPriority = priority;
                    bestClearance = floor.DistanceToNearestObstacle;
                }
            }
#if PAL3A
            if (bestPriority == LandingPriority.None && branches && !target.HasValue)
                best = FindLowerBranch(scene, layer, start, direction);
#endif
            return (best, bestLayer);
        }

#if PAL3
        // Integrate Role::JumpTo's constant gravity analytically so the apex and
        // exact landing are independent of the host's render frame rate.
        internal readonly struct JumpFlight
        {
            private const float Gravity = 9.8f * 50f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            private const float Height = 50f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            private readonly Vector3 _start;
            private readonly Vector3 _end;
            internal readonly float Duration;

            internal JumpFlight(Vector3 start, Vector3 end)
            {
                _start = start;
                _end = end;
                Duration = MathF.Sqrt(2f * Height / Gravity) +
                    MathF.Sqrt(2f * (Height + MathF.Abs(end.y - start.y)) / Gravity);
            }

            internal Vector3 Position(float progress)
            {
                Vector3 point = Vector3.Lerp(_start, _end, progress);
                point.y += .5f * Gravity * Duration * Duration * progress * (1f - progress);
                return point;
            }
        }

        private static IEnumerator PlayJumpAsync(IGameEntity entity, ActorActionController action, JumpFlight flight, Func<bool> isCurrent)
        {
            var animation = action as VertexAnimationActorActionController;
            var waiter = new WaitUntilCanceled();
            bool takeoff = false;
            bool landed = false;
            void AnimationEvent(object sender, string name)
            {
                if (!isCurrent() || landed || !waiter.ShouldWait())
                    return;
                if (name.Equals("holds", StringComparison.OrdinalIgnoreCase))
                {
                    takeoff = true;
                    action.SetOwnedActionTimeScale(waiter, 1);
                }
                else if (name.Equals("hold", StringComparison.OrdinalIgnoreCase))
                    action.SetOwnedActionTimeScale(waiter, 0);
            }

            if (animation != null)
                animation.AnimationEventTriggered += AnimationEvent;
            try
            {
                action.PerformAction(ActorActionType.Jump, overwrite: true, loopCount: 1, waiter: waiter);
                action.SetOwnedActionTimeScale(waiter, 4);
                float elapsed = 0;
                while (isCurrent() && !takeoff && elapsed <= .5f)
                {
                    yield return null;
                    elapsed += GameTimeProvider.Instance.DeltaTime;
                }
                if (!isCurrent())
                    yield break;
                if (!takeoff)
                    action.SetOwnedActionTimeScale(waiter, 1);
                elapsed = 0;
                while (isCurrent() && elapsed < flight.Duration)
                {
                    elapsed += GameTimeProvider.Instance.DeltaTime;
                    entity.Transform.Position = flight.Position(MathF.Min(1, elapsed / flight.Duration));
                    yield return null;
                }
                if (!isCurrent())
                    yield break;

                landed = true;
                action.SetOwnedActionTimeScale(waiter, 2);
                while (isCurrent() && waiter.ShouldWait())
                    yield return null;
            }
            finally
            {
                if (animation != null)
                    animation.AnimationEventTriggered -= AnimationEvent;
                // Never reset the model if a replacement action now owns it.
                if (action != null)
                    action.SetOwnedActionTimeScale(waiter, 1);
            }
        }
#endif

        private IEnumerator JumpAsync(Vector3? jumpTargetPosition = null)
        {
            // Capture at routine creation, before a caller can enqueue it and
            // reset/rebind the mutable player fields before the first MoveNext.
            GameScene ownerScene = _sceneManager.GetCurrentScene();
            var jumpActor = _playerActor;
            var jumpEntity = _playerActorGameEntity;
            var jumpMovement = _playerActorMovementController;
            var jumpAction = _playerActorActionController;
            int jumpActorId = jumpActor?.Id ?? -1;
            int interactionGeneration = _interactionGeneration;
            int queuedSpecialGeneration = _specialActionGeneration;
            bool HasSameOwner() => ownerScene != null &&
                interactionGeneration == _interactionGeneration &&
                ReferenceEquals(ownerScene, _sceneManager.GetCurrentScene()) &&
                ReferenceEquals(jumpActor, _playerActor) && ReferenceEquals(jumpEntity, _playerActorGameEntity) &&
                ReferenceEquals(jumpMovement, _playerActorMovementController) &&
                ReferenceEquals(jumpAction, _playerActorActionController) && !jumpEntity.IsNullOrDisposed();
            return RunJumpAsync();

            IEnumerator RunJumpAsync()
            {
                if (!HasSameOwner() || queuedSpecialGeneration != _specialActionGeneration)
                    yield break;
                int specialGeneration = AdvanceSpecialActionGeneration();
                bool IsCurrentJump() => HasSameOwner() && specialGeneration == _specialActionGeneration;
                _gameStateManager.TryGoToState(GameState.Cutscene);
                if (!IsCurrentJump())
                    yield break;
                jumpMovement.CancelMovement();

                Vector3 currentPosition = jumpMovement.GetWorldPosition();

                GameScene currentScene = ownerScene;
                Tilemap tilemap = currentScene.GetTilemap();

                int startLayer = jumpMovement.GetCurrentLayerIndex();
#if PAL3
                // A controller or touch interaction has no picked point. Jump in
                // place on a lotus so any leader can request the lower floor.
                var takeoff = LotusAt(currentScene, startLayer, tilemap.GetTilePosition(currentPosition, startLayer));
                LeaveLotus();
                var (landing, jumpTargetLayer) = takeoff != null && !jumpTargetPosition.HasValue
                    ? (currentPosition, startLayer)
                    : FindJumpLanding(currentScene, startLayer, currentPosition, jumpEntity.Transform.Forward, jumpTargetPosition);
#elif PAL3A
                var (landing, jumpTargetLayer) = FindJumpLanding(currentScene, startLayer,
                    currentPosition, jumpEntity.Transform.Forward, jumpTargetPosition);
#endif
#if PAL3A
                bool branchJump = jumpTargetLayer == startLayer && landing != currentPosition && IsShaoyangBranch(currentScene);
#endif
                // A tap still turns the actor when no legal landing is in range.
                Vector3 jumpDirection = (jumpTargetPosition ?? landing) - currentPosition;
                jumpDirection.y = 0f;
                if (jumpDirection.magnitude >= .0001f)
                    jumpEntity.Transform.Forward = jumpDirection.normalized;

#if PAL3
                yield return PlayJumpAsync(jumpEntity, jumpAction, new JumpFlight(currentPosition, landing), IsCurrentJump);
                if (!IsCurrentJump())
                    yield break;
#elif PAL3A
                jumpAction.PerformAction(ActorConstants.ActionToNameMap[ActorActionType.Jump],
                     overwrite: true, loopCount: 1);
                yield return CoroutineYieldInstruction.WaitForGameSeconds(0.7f);
                if (!IsCurrentJump())
                    yield break;

                yield return RunInteractionAsync(CoreAnimation.EnumerateValueAsync(0f, 1f, 1.1f, AnimationCurveType.Sine,
                    value =>
                    {
                        if (!IsCurrentJump())
                            return;
                        if (branchJump)
                        {
                            jumpEntity.Transform.Position = BranchJumpPosition(currentPosition, landing, value);
                        }
                        else
                        {
                            Vector3 calculatedPosition = Vector3.Lerp(currentPosition, landing, value);
                            calculatedPosition.y += (0.5f - MathF.Abs(value - 0.5f)) * JUMP_HEIGHT;
                            jumpEntity.Transform.Position = calculatedPosition;
                        }
                        // Native special0 flight (and its landing position) writes
                        // logicalY0; crouch/setup above must retain the prior value.
                        NativeMainActorPoseState.Process.SetLogicalY(jumpActorId, 0f);
                    }), () => !IsCurrentJump());
                if (!IsCurrentJump())
                    yield break;
                yield return CoroutineYieldInstruction.WaitForGameSeconds(0.7f);
                if (!IsCurrentJump())
                    yield break;

                // Native flag3 IsOver writes logicalY0 again after landing hold;
                // this is separate from the final flight callback.
                NativeMainActorPoseState.Process.SetLogicalY(jumpActorId, 0f);
#endif
                jumpMovement.SetNavLayer(jumpTargetLayer);

                PlayerActorTilePositionChanged(jumpTargetLayer,
                    tilemap.GetTilePosition(landing, jumpTargetLayer), false);

#if PAL3
                if (IsCurrentJump() &&
                    LotusAt(currentScene, jumpTargetLayer, jumpMovement.GetTilePosition()) is { } lotus &&
                    lotus.TryBeginDescent())
                {
                    yield return InteractWithSceneObjectAsync(lotus, startedByPlayer: false);
                    yield break;
                }
#endif
                if (IsCurrentJump())
                    _gameStateManager.TryGoToState(GameState.Gameplay);
            }
        }

    }
}
