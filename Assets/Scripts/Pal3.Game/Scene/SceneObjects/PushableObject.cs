// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Common;
    using Core.Command;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Pol;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using State;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;
    using Quaternion = UnityEngine.Quaternion;
    using Vector2 = UnityEngine.Vector2;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.Pushable)]
    public sealed class PushableObject : SceneObject
    {
        private const float PUSH_ANIMATION_DURATION = 1.7f;
        private const float TombBoxLaneX = -47.5f;

        private BoundsTriggerController _triggerController;
        private StandingPlatformController _standingPlatformController;

        private readonly SceneStateManager _sceneStateManager;
        private readonly Tilemap _tilemap;
        private readonly IPhysicsManager _physicsManager;

        private bool _isInteractionInProgress;

        private int _bidiPushableCurrentState;
        private int _bidiPushableGoalState;

        public PushableObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _sceneStateManager = ServiceLocator.Instance.Get<SceneStateManager>();
            _tilemap = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene().GetTilemap();
            _physicsManager = ServiceLocator.Instance.Get<IPhysicsManager>();
        }

        internal static bool CanRestorePosition(ScnObjectInfo info, ScnSceneInfo scene) =>
            info.ScriptId == ScriptConstants.InvalidScriptId && !scene.IsCity("m02") && info.Parameters[0] > 0;

        internal static bool IsRoomBox(ScnObjectInfo info) =>
            info.Type == SceneObjectType.Pushable && info.Parameters[0] == 0 && info.ScriptId == ScriptConstants.InvalidScriptId;

        internal static Dictionary<int, GameBoxVector3> CaptureRoomPositions(GameScene scene)
        {
            Dictionary<int, GameBoxVector3> positions = null;
            foreach (var obj in scene.GetAllSceneObjects().Values)
            {
                if (obj is not PushableObject { IsActivated: true } box || !IsRoomBox(box.ObjectInfo))
                    continue;
                // An empty layout marks a new checkpoint with no boxes moved.
                positions ??= new();
                var position = box.GetGameEntity().Transform.Position;
                if (Vector3.Distance(position, box.ObjectInfo.GameBoxPosition.ToUnityPosition()) > .01f)
                    positions[box.ObjectInfo.Id] = position.ToGameBoxPosition();
            }
            return positions;
        }

        internal static void RestoreRoomPositions(GameScene scene, int playerId, Dictionary<int, GameBoxVector3> positions)
        {
            // These boxes do not own a persistent scene override. Leaving and
            // re-entering the room remains a way to reset an unsolvable layout.
            if (positions != null)
            {
                foreach (var (id, position) in positions)
                {
                    if (scene.GetSceneObject(id) is PushableObject { IsActivated: true } box && IsRoomBox(box.ObjectInfo))
                        box.GetGameEntity().Transform.Position = position.ToUnityPosition();
                }
            }

            // Old saves may put the player inside a reset box. New saves can
            // capture a step into contact just before the next physics update.
            List<(Vector3 position, Quaternion inverse, Bounds bounds)> boxes = null;
            var player = scene.GetActorGameEntity(playerId);
            Vector3 origin = player.Transform.Position;
            int layer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            foreach (var obj in scene.GetAllSceneObjects().Values)
            {
                if (obj is not PushableObject { IsActivated: true } box || !IsRoomBox(box.ObjectInfo) ||
                    box.ObjectInfo.LayerIndex != layer || !box.IsAtPushHeight(origin))
                    continue;
                var transform = box.GetGameEntity().Transform;
                (boxes ??= new()).Add((transform.Position, Quaternion.Inverse(transform.Rotation), box.GetMeshBounds()));
            }
            if (boxes == null)
                return;

            // An asymmetric player mesh offsets the capsule as the leader turns.
            // Check the same world-space footprint at the saved and candidate positions.
            var capsule = player.GetComponent<ActorActionController>().GetCollider();
            float radius = capsule?.radius ?? .5f;
            var offset = capsule == null ? Vector3.zero : capsule.transform.TransformVector(capsule.center);
            offset.y = 0f;
            bool Occupied(Vector3 point, float clearance, out Vector3 separation)
            {
                foreach (var box in boxes)
                {
                    Vector3 local = box.inverse * (point + offset - box.position);
                    local.y = box.bounds.center.y;
                    Vector3 delta = local - box.bounds.ClosestPoint(local);
                    if (delta.sqrMagnitude >= clearance * clearance)
                        continue;
                    separation = Quaternion.Inverse(box.inverse) * delta;
                    separation.y = 0f;
                    return true;
                }
                separation = Vector3.zero;
                return false;
            }

            // Both colliders use the default contact offset. A small positive
            // gap can still fire OnCollisionEnter on the first physics step.
            float contactDistance = radius + 2f * UnityEngine.Physics.defaultContactOffset;
            if (!Occupied(origin, contactDistance, out var separation))
                return;

            // For a grazing contact just clear the face, preserving the saved
            // approach so walking forward again still pushes the box.
            var map = scene.GetTilemap();
            if (separation.sqrMagnitude > 0f)
            {
                var point = origin + separation.normalized * (contactDistance + .01f - separation.magnitude);
                if (map.TryGetTile(point, layer, out var tile) && tile.IsWalkable() &&
                    MathF.Abs(tile.GameBoxYPosition.ToUnityYPosition() - origin.y) <= 1f &&
                    !map.IsPositionInsidePortalArea(point, layer) && !Occupied(point, contactDistance, out _))
                {
                    player.Transform.Position = point;
                    return;
                }
            }

            // Stay on the same connected floor and favor stepping back toward
            // the approach. Avoid dropping the player into a sealed gap.
            const float searchDistance = 5f;
            var start = map.GetTilePosition(origin, layer);
            var reachable = map.GetReachableFormationTiles(start, start, layer, searchDistance, new HashSet<Vector2Int>());
            var clear = new HashSet<Vector2Int>();
            foreach (var tile in reachable)
            {
                var point = map.GetWorldPosition(tile, layer);
                if (MathF.Abs(point.y - origin.y) <= 1f && !map.IsPositionInsidePortalArea(point, layer) &&
                    !Occupied(point, contactDistance + .05f, out _))
                    clear.Add(tile);
            }
            Vector3 approach = origin - player.Transform.Forward * radius;
            float best = float.PositiveInfinity;
            var destination = origin;
            foreach (var tile in clear)
            {
                if (!clear.Contains(tile + Vector2Int.left) && !clear.Contains(tile + Vector2Int.right) &&
                    !clear.Contains(tile + Vector2Int.up) && !clear.Contains(tile + Vector2Int.down))
                    continue;
                var point = map.GetWorldPosition(tile, layer);
                float score = (point - approach).sqrMagnitude;
                if (score < best && (point - origin).sqrMagnitude <= searchDistance * searchDistance)
                {
                    best = score;
                    destination = point;
                }
            }
            player.Transform.Position = destination;
        }

        internal static GameBoxVector3? GetBidirectionalEndpoint(ScnObjectInfo info,
            float rotation, int direction, PolFile model)
        {
            if (model.Meshes.Length == 0)
                return null;

            // The original uses a fixed world-Z offset. PushableObject moves one mean
            // mesh width along local forward, so a reverse push must land at the SCN center.
            var bounds = new Bounds(model.Meshes[0].GameBoxBoundsMin.ToUnityPosition(), Vector3.zero);
            foreach (var mesh in model.Meshes)
            {
                bounds.Encapsulate(mesh.GameBoxBoundsMin.ToUnityPosition());
                bounds.Encapsulate(mesh.GameBoxBoundsMax.ToUnityPosition());
            }
            float step = (bounds.size.x + bounds.size.z) / 2f;
            Vector3 forward = new GameBoxVector3(info.GameBoxXRotation, rotation, 0f).ToUnityQuaternion() * Vector3.forward;
            return info.GameBoxPosition + (forward * (direction * step)).ToGameBoxPosition();
        }

        internal void RestoreLegacyEndpoint(ScnObjectInfo authored, SceneObjectStateOverride state)
        {
            if (!SceneInfo.IsCity("m21") || authored.Parameters[0] != 2 ||
                state.BidirectionalPushableObjectState is not (1 or -1) || state.GameBoxPosition is not { } saved ||
                !authored.Name.EndsWith(".pol", StringComparison.OrdinalIgnoreCase))
                return;

            // Old original-save imports kept the native Z offset but reversed the push
            // direction. Require both the exact old endpoint and its linked door pair.
            int direction = -state.BidirectionalPushableObjectState.Value;
            var origin = authored.GameBoxPosition;
            const float tolerance = .01f;
            if (MathF.Abs(saved.X - origin.X) > tolerance || MathF.Abs(saved.Y - origin.Y) > tolerance ||
                MathF.Abs(saved.Z - origin.Z - direction * 50f) > tolerance)
                return;

            int DoorState(int index) => _sceneStateManager.TryGetSceneObjectStateOverride(
                SceneInfo.CityName, SceneInfo.SceneName, authored.Parameters[index], out var door) ? door.SwitchState ?? 0 : 0;
            if (DoorState(1) != (direction == -1 ? 1 : 0) || DoorState(2) != (direction == 1 ? 1 : 0))
                return;

            var resources = ServiceLocator.Instance.Get<GameResourceProvider>();
            var model = resources.GetGameResourceFile<PolFile>(ModelFileVirtualPath);
            var info = ObjectInfo;
            if (GetBidirectionalEndpoint(authored, info.GameBoxYRotation, direction, model) is not { } endpoint)
                return;

            // CanPushTo reads the live override independently of the rendered position.
            state.BidirectionalPushableObjectState = direction;
            state.GameBoxPosition = endpoint;
            info.GameBoxPosition = endpoint;
            ObjectInfo = info;
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            Bounds meshBounds = GetMeshBounds();

            // For pushable object player can stand on
            // Boxes in PAL3 M24-3 scene
            if (ObjectInfo.Parameters[0] == 1)
            {
                meshBounds = new Bounds
                {
                    center = new Vector3(0f, 1.1f, 0f),
                    size = new Vector3(2.5f, 2f, 2.5f),
                };
            }

            _triggerController = sceneObjectGameEntity.AddComponent<BoundsTriggerController>();
            _triggerController.SetBounds(meshBounds, false);
            _triggerController.StopsTapMovement = true;
            _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;

            if (ObjectInfo.Parameters[0] == 1)
            {
                // Line up the authored starting position with the two-push lane.
                Vector3 position = sceneObjectGameEntity.Transform.Position;
                if (ObjectInfo.Id == 13 && MathF.Abs(position.x - (-49.04671f)) < .01f)
                {
                    position.x = TombBoxLaneX;
                    sceneObjectGameEntity.Transform.Position = position;
                }

                _standingPlatformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
                UpdateBoxDeck(position);
            }

            return sceneObjectGameEntity;
        }

        private void UpdateBoxDeck(Vector3 position)
        {
            // M24/3 has two gaps beside the upper walkway. Only a box centred
            // in a gap may bridge the NAV margin. Keep the push collider below
            // and the width across the lane unchanged.
            var cell = _tilemap.GetTilePosition(position, ObjectInfo.LayerIndex);
            bool inTomb = SceneInfo.Is("m24", "3");
            bool single = inTomb && cell.x is >= 147 and <= 150 && cell.y is 159 or 160;
            bool pair = inTomb && cell.y is >= 177 and <= 179 && cell.x is >= 119 and <= 125;
            bool alongZ = single || (!pair && ObjectInfo.Id == 13);

            // Fixed boxes retain their full span. Elsewhere a movable box
            // only supports its own length, even one push short of the bank.
            float length = inTomb && !single && !pair && ObjectInfo.Times != 0 ? 2.5f : 3.5f;
            var bounds = new Bounds(new Vector3(0f, 2.8f, 0f),
                alongZ ? new Vector3(1.3f, .7f, length) : new Vector3(length, .7f, 1.3f));

            // The single box and the near half of the pair fall about half
            // a unit short of the bank. Extend only the bank-facing end.
            if (single || (pair && cell.x <= 121))
            {
                const float reach = .8f;
                Vector3 towardBank = single ? Vector3.back : Vector3.right;
                bounds.Encapsulate(bounds.center + towardBank * (length * .5f + reach));
            }

            _standingPlatformController.Init(bounds, ObjectInfo.LayerIndex, -.4f);
        }

        // A click from the top of a standable box belongs to platform movement.
        internal bool CanPushFromPointer(Vector3 player) =>
            !_isInteractionInProgress && (_standingPlatformController == null || IsAtPushHeight(player));

        private bool IsAtPushHeight(Vector3 player) =>
            MathF.Abs(player.y - GetGameEntity().Transform.Position.y) <= 1f;

        private void OnPlayerActorEntered(object sender, IGameEntity playerActorGameEntity)
        {
            IGameEntity pushableEntity = GetGameEntity();

            // Don't allow player to push object if it's not on the same "layer"
            if (!IsAtPushHeight(playerActorGameEntity.Transform.Position))
            {
                return;
            }

            if (_isInteractionInProgress || ObjectInfo.Times == 0)
                return;
            _isInteractionInProgress = true;

            Vector3 playerActorPosition = playerActorGameEntity.Transform.Position;
            Vector3 pushableObjectPosition = pushableEntity.Transform.Position;

            Bounds bounds = GetMeshBounds();
            float movingDistance = (bounds.size.x + bounds.size.z) / 2f;

            Vector3 relativeDirection = pushableObjectPosition - playerActorPosition;
            relativeDirection.y = 0f; // Ignore y axis
            Vector3 movingDirection = GetClosetMovableDirection(relativeDirection);

            Vector3 actorHoldingPosition = pushableObjectPosition + -movingDirection * (movingDistance * 0.8f);
            actorHoldingPosition.y = playerActorPosition.y;

            // Only allow player to push object if actor is close enough
            // to the holding position and there's no obstacle in the way.
            if (Vector3.Distance(playerActorPosition, actorHoldingPosition) < 1f &&
                CanPushTo(movingDirection, movingDistance))
            {
                RequestForInteraction();
            }
            else
            {
                _isInteractionInProgress = false;
            }
        }

        private Vector3 GetClosetMovableDirection(Vector3 vector)
        {
            List<Vector3> validPushingDirections;
            IGameEntity pushableEntity = GetGameEntity();

            // Bi-directional pushable object
            if (ObjectInfo.Parameters[0] == 2)
            {
                Vector3 forwardDirection = pushableEntity.Transform.Forward;
                validPushingDirections = new List<Vector3>()
                {
                    forwardDirection,
                    -forwardDirection,
                };
            }
            else // Normal pushable object
            {
                Vector3 forwardDirection = pushableEntity.Transform.Forward;
                Vector3 rightDirection = pushableEntity.Transform.Right;
                validPushingDirections = new List<Vector3>()
                {
                    forwardDirection,
                    -forwardDirection,
                    rightDirection,
                    -rightDirection,
                };
            }

            float smallestAngle = float.MaxValue;
            Vector3 closetDirection = validPushingDirections[0];

            foreach (Vector3 direction in validPushingDirections)
            {
                float facingAngle = Vector3.Angle(direction, vector);
                if (facingAngle < smallestAngle)
                {
                    smallestAngle = facingAngle;
                    closetDirection = direction;
                }
            }

            return closetDirection;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // A room change can interrupt alignment, the push or the linked door.
            // The driver checks this box before every nested door step, even
            // if only the box was hidden and re-created in the same frame.
            IGameEntity owner = GetGameEntity();
            return GamePlay.PlayerGamePlayManager.RunInteractionAsync(PushAsync(ctx, owner),
                () => !ReferenceEquals(owner, GetGameEntity()) || owner.IsNullOrDisposed() ||
                    ctx.PlayerActorGameEntity.IsNullOrDisposed());
        }

        private IEnumerator PushAsync(InteractionContext ctx, IGameEntity pushableEntity)
        {
            if (HasPendingMotion || ObjectInfo.Times == 0)
                yield break;

            // A push and its M21 door are one move. If either model is
            // replaced, restore the pre-push pose before accepting a retry.
            using var motion = new PendingMotion(this);
            var playerStart = ctx.PlayerActorGameEntity.Transform.Position;
            var boxStart = pushableEntity.Transform.Position;
            bool completed = false;
            void Commit()
            {
                motion.Commit();
                if (_standingPlatformController != null)
                    UpdateBoxDeck(pushableEntity.Transform.Position);
                completed = true;
            }

            try
            {
                yield return MoveAsync(ctx, pushableEntity, Commit);
            }
            finally
            {
                // Do not undo a canceled approach or a scripted teleport.
                // A finished push can leave the player inside the returning box.
                if (!completed && ObjectInfo.Parameters[0] == 2 && IsCurrentRoom(ctx))
                {
                    var player = ctx.PlayerActorGameEntity.Transform;
                    if (Vector3.Distance(player.Position, boxStart) < Vector3.Distance(playerStart, boxStart))
                        player.Position = playerStart;
                }
                if (ReferenceEquals(pushableEntity, GetGameEntity()))
                {
                    _bidiPushableCurrentState = 0;
                    _bidiPushableGoalState = 0;
                    _isInteractionInProgress = false;
                }
            }
        }

        private IEnumerator MoveAsync(InteractionContext ctx, IGameEntity pushableEntity, Action complete)
        {
            ITransform playerActorTransform = ctx.PlayerActorGameEntity.Transform;
            ITransform pushableObjectTransform = pushableEntity.Transform;

            Bounds bounds = GetMeshBounds();
            float movingDistance = (bounds.size.x + bounds.size.z) / 2f;

            Vector3 relativeDirection = pushableObjectTransform.Position - playerActorTransform.Position;
            relativeDirection.y = 0f; // Ignore y axis
            Vector3 movingDirection = GetClosetMovableDirection(relativeDirection);

            // Move player actor to holding position
            ActorMovementController actorMovementController = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();
            actorMovementController.CancelMovement();
            Vector3 actorHoldingPosition = pushableObjectTransform.Position + -movingDirection * (movingDistance * 0.8f);
            actorHoldingPosition.y = playerActorTransform.Position.y;
            yield return actorMovementController.MoveDirectlyToAsync(actorHoldingPosition, 0, false);

            Vector3 actorCurrentPosition = actorMovementController.GetWorldPosition();
            if (Vector2.Distance(new Vector2(actorHoldingPosition.x, actorHoldingPosition.z)
                    , new Vector2(actorCurrentPosition.x, actorCurrentPosition.z)) > 0.1f)
            {
                yield break; // Actor cannot reach the holding position, abort.
            }

            playerActorTransform.Forward = movingDirection;
            ActorActionController actorActionController = ctx.PlayerActorGameEntity.GetComponent<ActorActionController>();
            actorActionController.PerformAction(ActorConstants.ActionToNameMap[ActorActionType.Push],
                overwrite: true, loopCount: -1);

            Vector3 actorInitPosition = playerActorTransform.Position;
            Vector3 objectInitPosition = pushableObjectTransform.Position;

            PlaySfx("we025", 3);

            yield return CoreAnimation.EnumerateValueAsync(0f, movingDistance, PUSH_ANIMATION_DURATION,
                AnimationCurveType.Linear, value =>
                {
                    pushableObjectTransform.Position = objectInitPosition + movingDirection * value;
                    playerActorTransform.Position = actorInitPosition + movingDirection * value;
                });

            // Move player actor back a bit to avoid collision with the pushable object again.
            Vector3 actorFinalPosition = actorInitPosition + movingDirection * (movingDistance - 1f);
            yield return actorMovementController.MoveDirectlyToAsync(actorFinalPosition, 0, true);

            if (ObjectInfo.Parameters[0] != 2)
            {
                IsInteractableBasedOnTimesCount();
                complete();
            }
            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();

            // Trigger script based on bidirectional pushable object state
            if (ObjectInfo.Parameters[0] == 2)
            {
                ushort leftLinkedObjectId = (ushort)ObjectInfo.Parameters[1];
                ushort rightLinkedObjectId = (ushort)ObjectInfo.Parameters[2];

                ushort doorId = _bidiPushableGoalState switch
                {
                    -1 => leftLinkedObjectId,
                    1 => rightLinkedObjectId,
                    0 when _bidiPushableCurrentState == -1 => leftLinkedObjectId,
                    0 when _bidiPushableCurrentState == 1 => rightLinkedObjectId,
                    _ => throw new NotSupportedException($"Unsupported bidirectional pushable state: {_bidiPushableGoalState}")
                };
                if (ctx.CurrentScene.GetSceneObject(doorId) is not ElevatorDoorObject { IsActivated: true } door ||
                    door.HasPendingMotion)
                    yield break;
                var owner = door.GetGameEntity();
                byte previous = door.ObjectInfo.SwitchState;
                yield return door.InteractAsync(ctx);
                // A canceled door coroutine also returns to its caller. Only
                // the same door completing a toggle authorizes a new direction.
                if (!ReferenceEquals(owner, door.GetGameEntity()) || previous == door.ObjectInfo.SwitchState)
                    yield break;
                IsInteractableBasedOnTimesCount();

                // The approach can be interrupted before the box moves. Commit
                // the direction with the completed door and box positions.
                Pal3.Instance.Execute(new SceneSaveGlobalBidirectionalPushableObjectStateCommand(
                        SceneInfo.CityName,
                        SceneInfo.SceneName,
                        ObjectInfo.Id,
                        _bidiPushableGoalState));

                complete();
            }

            if (CanRestorePosition(ObjectInfo, SceneInfo))
            {
                SaveCurrentPosition(updateAnchor: true);
            }
        }

        private bool CanPushTo(Vector3 direction, float distance)
        {
            IGameEntity pushableEntity = GetGameEntity();

            // Bi-directional pushable object
            if (ObjectInfo.Parameters[0] == 2)
            {
                if (_sceneStateManager.TryGetSceneObjectStateOverride(SceneInfo.CityName,
                        SceneInfo.SceneName, ObjectInfo.Id, out SceneObjectStateOverride state) &&
                    state.BidirectionalPushableObjectState.HasValue)
                {
                    Vector3 pushableObjectForwardDirection = pushableEntity.Transform.Forward;

                    bool canPush = state.BidirectionalPushableObjectState.Value switch
                    {
                        1 when pushableObjectForwardDirection == direction => false,
                        -1 when pushableObjectForwardDirection == -direction => false,
                        _ => true
                    };
                    if (!canPush)
                        return false;

                    _bidiPushableCurrentState = state.BidirectionalPushableObjectState.Value;
                }

                _bidiPushableGoalState = _bidiPushableCurrentState +
                                         (pushableEntity.Transform.Forward == direction ? 1 : -1);

                return true;
            }
            else // Normal pushable object
            {
                var origin = pushableEntity.Transform.Position;
                var bounds = GetMeshBounds();
                var centerOffset = GetRendererBounds().center - origin;
                var halfExtents = bounds.extents * .8f;
                bool Blocked(Vector3 from, Vector3 axis, float range) =>
                    IsDirectionBlockedByOtherObjects(from, centerOffset, halfExtents, axis, range);

                // Leave room for both boxes in front and the player's approach behind.
                bool HasClearance(Vector3 from, Vector3 axis) =>
                    !Blocked(from, axis, distance * 2f) && !Blocked(from, -axis, distance);

                if (!HasClearance(origin, direction))
                    return false;

                if (ObjectInfo.Parameters[0] != 1 &&
                    (Blocked(origin, Vector3.up, distance * 2f) || Blocked(origin, Vector3.down, distance * 2f)))
                    return false;

                if (_standingPlatformController != null)
                    return CanMovePlatformBox(direction, distance, bounds, HasClearance);

                Vector3 targetPosition = origin + direction * distance;
                if (!_tilemap.TryGetTile(targetPosition, ObjectInfo.LayerIndex, out NavTile tile) || !tile.HasGround())
                    return false;
                if (!IsRoomBox(ObjectInfo))
                    return true;

                // SceneObj::CanGoTo tests the translated box at all four
                // corners. Our push moves one whole box at a time. Let the
                // rim touch the wall margin, but keep its centre clear.
                var rotation = pushableEntity.Transform.Rotation;
                bool Supported(float x, float z) =>
                    _tilemap.TryGetTile(targetPosition + rotation * new Vector3(x, 0, z), ObjectInfo.LayerIndex, out var corner) &&
                    corner.HasGround();

                return tile.IsWalkable() && Supported(bounds.min.x, bounds.min.z) && Supported(bounds.max.x, bounds.min.z) &&
                    Supported(bounds.min.x, bounds.max.z) && Supported(bounds.max.x, bounds.max.z);
            }
        }

        private bool CanMovePlatformBox(Vector3 direction, float distance, Bounds bounds,
            Func<Vector3, Vector3, bool> hasClearance)
        {
            var transform = GetGameEntity().Transform;
            var current = transform.Position;
            var rotation = transform.Rotation;

            // M24/3 has walkable upper ledges beside the box lanes. Keep the
            // centre, the player's alignment and the retreat on the lower floor.
            bool Supported(Vector3 point) =>
                _tilemap.TryGetTile(point, ObjectInfo.LayerIndex, out var floor) && floor.HasGround() &&
                MathF.Abs(floor.GameBoxYPosition.ToUnityYPosition() - current.y) <= 1f;

            bool CanStep(Vector3 from, Vector3 step) =>
                Supported(from + step) && Supported(from - step * .8f) &&
                Supported(from + step - step.normalized * (distance * .8f + 1f));

            const int allCorners = 0b1111;
            int SupportedCorners(Vector3 center)
            {
                bool Corner(float x, float z) => Supported(center + rotation * new Vector3(x, 0f, z));
                return (Corner(bounds.min.x, bounds.min.z) ? 1 : 0) |
                    (Corner(bounds.min.x, bounds.max.z) ? 2 : 0) |
                    (Corner(bounds.max.x, bounds.min.z) ? 4 : 0) |
                    (Corner(bounds.max.x, bounds.max.z) ? 8 : 0);
            }

            var forward = direction * distance;
            if (!CanStep(current, forward))
                return false;
            var target = current + forward;
            int targetCorners = SupportedCorners(target);
            int currentCorners = SupportedCorners(current);
            if (targetCorners == allCorners && currentCorners == allCorners)
                return true;
            if (!SceneInfo.Is("m24", "3") || !Supported(current))
                return targetCorners == allCorners;

            // An older save can start on a ledge. The nearest fully supported
            // square may be isolated, so require an onward push on solid ground.
            // A second box can close the shortest route. Probe from each
            // prospective position without moving the live box or its collider.
            bool CanPushFrom(Vector3 from, Vector3 delta) =>
                CanStep(from, delta) && hasClearance(from, delta.normalized);

            var side = Vector3.Cross(forward, Vector3.up);
            var steps = new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };
            Vector3 Offset(Vector2Int step) => step.x * forward + step.y * side;

            // A second box can leave only two squares connected. Prefer a
            // landing where the next push need not immediately be reversed.
            bool CanContinue(Vector3 landing, out bool canMove, bool ignoreObstacles = false)
            {
                bool Open(Vector3 from, Vector3 delta) =>
                    SupportedCorners(from + delta) == allCorners && CanStep(from, delta) &&
                    (ignoreObstacles || hasClearance(from, delta.normalized));

                canMove = false;
                foreach (var step in steps)
                {
                    var delta = Offset(step);
                    if (!Open(landing, delta))
                        continue;
                    canMove = true;
                    var next = landing + delta;
                    var turn = Vector3.Cross(delta, Vector3.up);
                    if (Open(next, delta) || Open(next, turn) || Open(next, -turn))
                        return true;
                }
                return false;
            }

            // A save may already be on a short landing cut off by a second box.
            // Only leave solid ground if the normal lane is obstructed and the
            // first step has room to push back from the other side.
            if (currentCorners == allCorners &&
                (!CanPushFrom(target, -forward) || CanContinue(current, out _) ||
                    !CanContinue(current, out _, ignoreObstacles: true)))
                return false;

            // Visit the requested direction first to accept equally short exits.
            bool? nearestFallback = null;
            var seen = new HashSet<Vector2Int> { Vector2Int.zero };
            var queue = new Queue<(Vector2Int offset, bool followsPush)>();
            queue.Enqueue((Vector2Int.zero, true));
            while (queue.Count > 0)
            {
                var (offset, followsPush) = queue.Dequeue();
                var from = current + Offset(offset);
                foreach (var step in steps)
                {
                    var next = offset + step;
                    var delta = Offset(step);
                    if (seen.Contains(next) || !CanPushFrom(from, delta))
                        continue;

                    // When leaving solid ground, require a straight route all the
                    // way across. Another box may prevent changing sides mid-push.
                    // Boxes already on a ledge still need to be able to turn.
                    bool requireForward = offset == Vector2Int.zero || currentCorners == allCorners;
                    bool matchesPush = followsPush && (!requireForward || step == Vector2Int.right);
                    seen.Add(next);
                    if (SupportedCorners(from + delta) == allCorners)
                    {
                        if (CanContinue(from + delta, out bool canMove))
                            return matchesPush;
                        if (canMove)
                            nearestFallback ??= matchesPush;
                        continue;
                    }
                    queue.Enqueue((next, matchesPush));
                }
            }

            // Do not trade a supported position for another dead end.
            if (currentCorners == allCorners)
                return false;

            // Keep a short landing usable if it is the only way off the ledge.
            if (nearestFallback.HasValue)
                return nearestFallback.Value;

            // On isolated ledges allow only reversible slides with the same footing.
            return currentCorners != 0 && currentCorners == targetCorners && CanPushFrom(target, -forward);
        }

        private readonly (Vector3 hitPoint, IGameEntity colliderGameEntity)[] _hitResults = new (Vector3, IGameEntity)[10];

        private bool IsDirectionBlockedByOtherObjects(Vector3 from, Vector3 centerOffset, Vector3 halfExtents,
            Vector3 direction, float distanceCheckRange)
        {
            IGameEntity pushableEntity = GetGameEntity();
            int hitCount = _physicsManager.BoxCast(from + centerOffset,
                halfExtents: halfExtents,
                direction: direction,
                orientation: Quaternion.LookRotation(direction),
                _hitResults);

            for (int i = 0; i < hitCount; i++)
            {
                (Vector3 _, IGameEntity colliderGameEntity) = _hitResults[i];

                // Ignore NavMesh, Actors and self
                if (colliderGameEntity.GetComponent<NavMesh>() != null ||
                    colliderGameEntity.GetComponent<ActorController>() != null ||
                    colliderGameEntity.Name.Equals(pushableEntity.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                // Can't push if there is an object in front of it within the distance
                if (Vector3.Distance(from, colliderGameEntity.Transform.Position) < distanceCheckRange)
                {
                    return true;
                }
            }

            return false;
        }

        public override void Deactivate()
        {
            _bidiPushableCurrentState = 0;
            _bidiPushableGoalState = 0;
            _isInteractionInProgress = false;

            if (_triggerController != null)
            {
                _triggerController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _triggerController.Destroy();
                _triggerController = null;
            }

            if (_standingPlatformController != null)
            {
                _standingPlatformController.Destroy();
                _standingPlatformController = null;
            }

            base.Deactivate();
        }
    }
}

#endif
