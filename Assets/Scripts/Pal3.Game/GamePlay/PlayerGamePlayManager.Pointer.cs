// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System.Collections;
    using System.Collections.Generic;
    using Actor.Controllers;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Minimap;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UI;
    using UnityEngine;

    public partial class PlayerGamePlayManager
    {
        internal FieldCursor GetFieldCursor(Vector2 point)
        {
            if (IsTitleReplay || _gameStateManager.IsDebugging || _gameStateManager.GetCurrentState() != GameState.Gameplay ||
                !_playerActorManager.IsPlayerInputEnabled() || !_playerActorManager.IsPlayerActorControlEnabled() ||
                _playerActorGameEntity.IsNullOrDisposed() || _sceneManager.GetCurrentScene() == null ||
                !_inputActions.Gameplay.OnTap.enabled || IsPointerOverUi(point))
                return FieldCursor.Normal;

            var target = SelectPointerTarget(point, hover: true);
            if (target.Actor is { } npc)
                return CanTalkToPointerTarget(npc.Entity) ? FieldCursor.Talk : FieldCursor.Normal;
#if PAL3A
            if (target.Object is ThreePhaseSwitchObject { IsNativeThreePhase: true } mechanism &&
                !mechanism.TryFindNativeApproach(_sceneManager.GetCurrentScene(), _playerActorGameEntity, out _))
                return FieldCursor.Normal;
#endif
            if (target.Object is DoorObject door && !FindDoorEntrances(door))
                return FieldCursor.Normal;
            return target.Object != null ? FieldCursor.Check : FieldCursor.Normal;
        }

        private bool TryInteractWithTappedTarget()
        {
            if (!_lastInputTapPosition.HasValue)
                return false;
            var target = SelectPointerTarget(_lastInputTapPosition.Value, hover: false);
            if (target.Actor is { } npc)
            {
                // TalkTo consumes a hit even if the selected actor has no dialogue.
                if (CanTalkToPointerTarget(npc.Entity))
                    StartInteraction(ApproachActorFromPointerAsync(npc));
                return true;
            }
            if (target.Object == null)
                return false;

            if (target.Object is DoorObject door)
            {
                var entrances = new List<Vector2Int>();
                if (!FindDoorEntrances(door, entrances))
                    return false;
                var current = _playerActorMovementController.GetTilePosition();
                if (door.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(current.x, current.y))
                    entrances[0] = current;
                StartInteraction(ApproachObjectFromPointerAsync(door, entrances));
                _tappedDoorOwner = _pointerOwner;
            }
#if PAL3
            else if (target.Object is PushableObject box)
            {
                _validTapPoints[box.ObjectInfo.LayerIndex] = (box.GetGameEntity().Transform.Position, false);
                StartTapMovement(false);
            }
#endif
            else if (target.Object is SavingPointObject
#if PAL3A
                or ThreePhaseSwitchObject { IsNativeThreePhase: true } or { UsesNativeChest: true } or PaperweightDeskObject
#endif
                )
                StartInteraction(InteractWithSceneObjectAsync(target.Object, startedByPlayer: true));
            else
                StartInteraction(ApproachObjectFromPointerAsync(target.Object));
            return true;
        }

        private bool CanTalkToPointerTarget(IGameEntity entity)
        {
            var actor = entity.GetComponent<ActorController>().GetActor();
            return actor.Info.Type != ActorType.CombatNpc && actor.GetScriptId() != ScriptConstants.InvalidScriptId &&
                entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex() == _playerActorMovementController.GetCurrentLayerIndex();
        }

        private ((int Id, IGameEntity Entity)? Actor, SceneObject Object) SelectPointerTarget(Vector2 point, bool hover)
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            Ray ray = _cameraManager.GetScreenPointRay(point);
            var minimap = ServiceLocator.Instance.Get<MinimapManager>();
#if PAL3
            // LateUpdate already synchronized the map for this frame. Input can arrive before it.
            var navigation = minimap.GetInteractionNavigationMap(scene, refresh: !hover);
#elif PAL3A
            var navigation = minimap.GetInteractionObjectMap(scene);
#endif
            SceneObject selected = null;
            Vector3 selectedCenter = default;
            Vector3 camera = _cameraManager.GetCameraTransform().Position;
            float minimum = float.PositiveInfinity;
            // A navigation snapshot can describe only a subset of the scene.
            // Always index its own allocation sequence, including duplicate IDs.
            var authored = navigation == null ? default : navigation.InvestigationObjects;
            for (int i = 0; i < authored.Length; i++)
            {
                bool investigates = SavingPointInteractionRules.HasNativeInvestigationFlag(authored[i]);
#if PAL3A
                investigates |= authored[i].Type == SceneObjectType.PaperweightDesk;
#endif
                if (!investigates || !navigation.TryGetInvestigationRayHitAt(i, ray, out Vector3 center))
                    continue;
                float distance = (center - camera).sqrMagnitude;
                if (distance < minimum)
                {
#if PAL3
                    selected = scene.GetSceneObject(authored[i].Id);
#elif PAL3A
                    selected = navigation.GetInvestigationObject(scene, i);
#endif
                    selectedCenter = center;
                    minimum = distance;
                }
            }

            // RoleCtrl compares each category's camera-nearest hit relative to the player.
            // A tie belongs to the object. Only then does it filter the winner.
            var actor = SelectNativeInteractionActor(ray);
            Vector3 player = _playerActorGameEntity.Transform.Position;
            if (actor is { } npc && (selected == null ||
                    (npc.Entity.Transform.Position - player).sqrMagnitude < (selectedCenter - player).sqrMagnitude))
                return (npc, null);
            return (null, CanInvestigateFromPointer(scene, selected) ? selected : null);
        }

        private bool CanInvestigateFromPointer(GameScene scene, SceneObject target)
        {
            if (target is not { IsActivated: true } || target.GetGameEntity().IsNullOrDisposed())
                return false;
            int layer = _playerActorMovementController.GetCurrentLayerIndex();
            var info = target.ObjectInfo;
            if (target is ClimbableObject)
                return target.IsDirectlyInteractable(0);
            if (info.Times == 0)
                return false;
            if (target is DoorObject door)
                return door.CanEnterFromPointer(layer, _playerActorMovementController.GetTilePosition());
            if (target is SavingPointObject point)
                return !point.IsInteracting && CanSelectSavingPoint(scene, point, _playerActorGameEntity.Transform.Position, layer);
#if PAL3
            if (target is PushableObject box)
                return layer == info.LayerIndex && box.CanPushFromPointer(_playerActorGameEntity.Transform.Position);
            if (target is SwitchObject && !CanReachFieldObject(target, layer))
                return false;
            if (target is CollectableObject && info.Parameters[1] != 1 ||
                info.Type is SceneObjectType.Chest or SceneObjectType.InvestigationTrigger)
                return scene.GetTilemap().GetStaticObjectLayer(target.GetGameEntity().Transform.Position, info.LayerIndex) == layer &&
                    target.IsDirectlyInteractable(0);
#elif PAL3A
            // Filter both the initial pick and every approach update. A lever
            // behind the wall is within the generic pointer search radius.
            if (target is ElementSwitchObject wall && !wall.CanReachFrom(_playerActorGameEntity.Transform.Position))
                return false;
            if (target is RareChestObject { UsesNativeChest: true })
                return target.TryFindNativeChestApproach(scene, _playerActorGameEntity, out _);
            if (target is ChestObject { UsesNativeChest: true })
                return target.CanInteractNativeChest41FromPointer(scene, _playerActorGameEntity);
            // Native three-phase switches consume even rejected clicks and allow a
            // near cross-layer interaction. Keep the native test for the cursor.
            if (target is ThreePhaseSwitchObject { IsNativeThreePhase: true })
                return target.IsDirectlyInteractable(0);
#endif
            // Test availability independently of distance. Actual reach is checked at the handoff.
            return info.LayerIndex == layer && target.IsDirectlyInteractable(0);
        }

        private bool FindDoorEntrances(DoorObject door, List<Vector2Int> entrances = null)
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            Tilemap map = scene.GetTilemap();
            int layer = door.ObjectInfo.LayerIndex;
            if (layer >= map.GetLayerCount())
                return false;
            var minimap = ServiceLocator.Instance.Get<MinimapManager>();
#if PAL3
            var navigation = minimap.GetInteractionNavigationMap(scene, refresh: false);
#elif PAL3A
            var navigation = minimap.GetInteractionObjectMap(scene);
#endif
            if (navigation == null)
                return false;

            // Role::Check scans from the bottom right. Some SCN rectangles extend
            // outside NAV, including the unused Q08F doorway.
            var rect = door.ObjectInfo.TileMapTriggerRect;
            var nav = map.GetLayer(layer);
            int right = Mathf.Min(rect.Right, nav.Width - 1);
            for (int y = Mathf.Min(rect.Bottom, nav.Height - 1); y >= 0 && y >= rect.Top; y--)
            {
                for (int x = right; x >= 0 && x >= rect.Left; x--)
                {
                    var tile = new Vector2Int(x, y);
                    if (!map.TryGetTile(tile, layer, out var floor) || !floor.IsWalkable())
                        continue;
#if PAL3
                    if (!navigation.CanGoTile(layer, x, y))
                        continue;
#elif PAL3A
                    if (!navigation.CanGoMovementTile(layer, x, y, floor.DistanceToNearestObstacle))
                        continue;
#endif
                    // Hover needs only the first valid hit. Snapshot all candidates
                    // on click so the worker can check reachability in native order.
                    if (entrances == null)
                        return true;
                    entrances.Add(tile);
                }
            }
            return entrances is { Count: > 0 };
        }

        internal static Bounds PointerInteractionBounds(SceneObject target)
        {
            if (target is CollectableObject pickup)
                return pickup.GetInteractionBounds();
            var info = target.ObjectInfo;
            if (info.Type != SceneObjectType.VirtualInvestigationTrigger
#if PAL3
                && info.Type != SceneObjectType.WishPool
#endif
                )
                return target.GetRendererBounds();

            // A virtual box may be across the room from its model-less SCN origin.
            var bounds = new Bounds(info.GameBoxBoundsMin.ToUnityPosition(), Vector3.zero);
            bounds.Encapsulate(info.GameBoxBoundsMax.ToUnityPosition());
            return bounds;
        }

        // Default search radius for climbables and the wish pool.
        // Each object still enforces its own, often smaller, range before interaction.
        private const float DefaultObjectReach = 5f;

        private IEnumerator ApproachObjectFromPointerAsync(SceneObject target, List<Vector2Int> entrances = null)
        {
            GameScene scene = _sceneManager.GetCurrentScene();
            IGameEntity entity = target.GetGameEntity();
            IGameEntity player = _playerActorGameEntity;
            var movement = _playerActorMovementController;
            int layer = movement.GetCurrentLayerIndex();
            int generation = _interactionGeneration;
            object owner = new();
            _pointerOwner = owner;
            _pointerMovement = movement;
            bool IsCurrent() => ReferenceEquals(owner, _pointerOwner) && generation == _interactionGeneration &&
                ReferenceEquals(scene, _sceneManager.GetCurrentScene()) && ReferenceEquals(player, _playerActorGameEntity) &&
                !player.IsNullOrDisposed() && ReferenceEquals(entity, target.GetGameEntity()) &&
                movement.GetCurrentLayerIndex() == layer && _playerActorManager.IsPlayerInputEnabled() &&
                _playerActorManager.IsPlayerActorControlEnabled() && _gameStateManager.GetCurrentState() == GameState.Gameplay &&
                CanInvestigateFromPointer(scene, target);

            bool CanInteract()
            {
                if (!IsCurrent())
                    return false;
                Vector3 center = _playerActorActionController.GetRendererBounds().center;
                float distance = Vector3.Distance(center, PointerInteractionBounds(target).ClosestPoint(center));
#if PAL3
                return target.IsDirectlyInteractable(distance) && CanReachFieldObject(target, layer);
#elif PAL3A
                return target.IsDirectlyInteractable(distance);
#endif
            }

            try
            {
                if (entrances != null && target is DoorObject door)
                {
                    bool arrived = false;
                    yield return movement.ApproachFromPointerAsync(default, null, 0, owner, IsCurrent,
                        canInteract: null, finished: value => arrived = value, doorTiles: entrances);
                    if (arrived && IsCurrent())
                    {
                        var tile = movement.GetTilePosition();
                        yield return door.RecheckPointerEntryAsync(tile, layer, () =>
                            IsCurrent() && !movement.IsMovementInProgress() && movement.GetTilePosition() == tile);
                    }
                    yield break;
                }
                if (movement.IsMovementInProgress())
                {
                    movement.CancelMovement();
                    _playerActorActionController.PerformAction(_playerActor.GetIdleAction());
                }
                if (!CanInteract())
                {
                    bool reached = false;
                    Vector3 center = _playerActorActionController.GetRendererBounds().center;
                    float reach = target is CollectableObject pickup
                        ? Mathf.Max(DefaultObjectReach, pickup.InteractionReach)
                        : DefaultObjectReach;
                    yield return movement.ApproachFromPointerAsync(PointerInteractionBounds(target).ClosestPoint(center), null,
                        reach, owner, IsCurrent, CanInteract, value => reached = value, target.ObjectInfo.Id);
                    if (!reached || !CanInteract())
                        yield break;
                }
                _pointerOwner = null;
                _pointerMovement = null;
                yield return InteractWithSceneObjectAsync(target, startedByPlayer: true);
            }
            finally
            {
                if (ReferenceEquals(owner, _pointerOwner))
                    CancelPointerApproach();
            }
        }
    }
}
