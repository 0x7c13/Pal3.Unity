// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections;
    using Actor.Controllers;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine;

    public partial class PlayerGamePlayManager
    {
        private object _savingPointOwner;
        private Guid _savingPointControlLocker;
        private ActorMovementController _savingPointMovement;

        internal bool IsApproachingSavingPoint => _savingPointOwner != null;

        private bool TrySelectNearbyTouchSavingPoint(out SceneObject selected)
        {
            // A right-half tap has no world target. Pick a nearby point using its
            // stable scene anchor, independently of the native Space scan's last object.
            selected = null;
            GameScene scene = _sceneManager.GetCurrentScene();
            Vector3 player = _playerActorGameEntity.Transform.Position;
            int layer = _playerActorMovementController.GetCurrentLayerIndex();
            float nearest = float.PositiveInfinity;
            foreach (SceneObject candidate in scene.GetAllSceneObjects().Values)
            {
                if (candidate is not SavingPointObject { IsActivated: true, IsInteracting: false } point ||
                    point.GetGameEntity().IsNullOrDisposed() ||
                    !SavingPointInteractionRules.CanSelectFromTouch(player, point.GetGameEntity().Transform.Position,
                        layer, point.ObjectInfo.LayerIndex, point.ObjectInfo.Times))
                    continue;
                Vector3 offset = point.GetGameEntity().Transform.Position - player;
                offset.y = 0;
                if (offset.sqrMagnitude >= nearest || !CanApproachSavingPointFromTouch(scene, point))
                    continue;
                nearest = offset.sqrMagnitude;
                selected = point;
            }
            return selected != null;
        }

        private bool CanApproachSavingPointFromTouch(GameScene scene, SavingPointObject point)
        {
            Vector3 player = _playerActorGameEntity.Transform.Position;
            int layer = _playerActorMovementController.GetCurrentLayerIndex();
#if PAL3
            var navigation = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
            if (navigation == null)
                return false;
            navigation.Refresh();
            Tilemap map = scene.GetTilemap();
            // Test visibility toward the point. The native movement target can
            // lie behind an already-close player, where an unrelated wall is irrelevant.
            Vector3 target = point.GetGameEntity().Transform.Position;
            return SavingPointInteractionRules.IsStraightLineClear(map.GetTilePosition(player, layer), map.GetTilePosition(target, layer),
                (x, y) => navigation.CanGoInteractionTile(layer, x, y, point.ObjectInfo.Id));
#elif PAL3A
            return CanApproachSavingPointOnStraightLine(scene, point, player, layer);
#endif
        }

        private void CancelSavingPointApproach()
        {
            object owner = _savingPointOwner;
            _savingPointOwner = null;
            if (owner == null)
                return;
            _savingPointMovement?.CancelSavingPointMovement(owner);
            _savingPointMovement = null;
            _playerActorManager.RemoveControlLocker(_savingPointControlLocker);
        }

        internal IEnumerator ApproachSavingPointAsync(SavingPointObject point, InteractionContext context)
        {
            GameScene scene = context.CurrentScene;
            IGameEntity player = context.PlayerActorGameEntity;
            IGameEntity entity = point.GetGameEntity();
            if (IsApproachingSavingPoint || IsTitleReplay || !ReferenceEquals(scene, _sceneManager.GetCurrentScene()) ||
                !ReferenceEquals(player, _playerActorGameEntity) || player.IsNullOrDisposed() || entity.IsNullOrDisposed() ||
                _gameStateManager.GetCurrentState() != GameState.Gameplay ||
                !_playerActorManager.IsPlayerInputEnabled() || !_playerActorManager.IsPlayerActorControlEnabled())
                yield break;

            ActorMovementController movement = player.GetComponent<ActorMovementController>();
            int layer = movement.GetCurrentLayerIndex();
            if (!point.IsActivated || !SavingPointInteractionRules.CanSelect(player.Transform.Position,
                    entity.Transform.Position, layer, point.ObjectInfo.LayerIndex, point.ObjectInfo.Times))
                yield break;
#if PAL3
            if (!HasFieldInteractionFloor(scene, player.Transform.Position, point, layer))
                yield break;
#elif PAL3A
            if (!CanApproachSavingPointOnStraightLine(scene, point, player.Transform.Position, layer))
                yield break;
#endif
            object owner = new();
            _savingPointOwner = owner;
            _savingPointMovement = movement;
            Guid locker = _savingPointControlLocker = Guid.NewGuid();
            _playerActorManager.AddControlLocker(locker);
            int generation = _interactionGeneration;
            bool IsCurrent() => ReferenceEquals(owner, _savingPointOwner) && generation == _interactionGeneration &&
                ReferenceEquals(scene, _sceneManager.GetCurrentScene()) && ReferenceEquals(player, _playerActorGameEntity) &&
                !player.IsNullOrDisposed() && point.IsActivated && !entity.IsNullOrDisposed() &&
                ReferenceEquals(entity, point.GetGameEntity()) && movement.GetCurrentLayerIndex() == layer &&
                point.ObjectInfo.LayerIndex == layer && _playerActorManager.IsPlayerInputEnabled() &&
                _gameStateManager.GetCurrentState() == GameState.Gameplay;

            ActorMovementController.SavingPointMoveResult outcome = ActorMovementController.SavingPointMoveResult.Canceled;
            try
            {
#if PAL3
                var navigation = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
                if (navigation == null)
                    yield break;
#endif
                Vector3 target = SavingPointInteractionRules.GetApproachTarget(player.Transform.Position, entity.Transform.Position);
                bool CanStep(Vector3 next)
                {
                    Tilemap map = scene.GetTilemap();
#if PAL3
                    navigation.Refresh();
                    Vector2Int tilePosition = map.GetTilePosition(next, layer);
                    return navigation.CanGoTile(layer, tilePosition.x, tilePosition.y);
#elif PAL3A
                    var dynamicMap = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
                    Vector2Int tilePosition = map.GetTilePosition(next, layer);
                    return map.TryGetTile(next, layer, out var tile) &&
                        dynamicMap?.CanGoMovementTile(layer, tilePosition.x, tilePosition.y, tile.DistanceToNearestObstacle) == true;
#endif
                }
                bool heightValid = true;
                float GroundHeight(Vector3 next)
                {
#if PAL3
                    float ground = navigation.GetGroundHeight(layer, next);
                    float render = ground + 1f / 20f;
#elif PAL3A
                    var dynamicMap = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
                    float ground = dynamicMap?.GetGroundHeight(layer, next) ?? float.NaN;
                    float render = ground + 2f / 20f;
#endif
                    heightValid &= float.IsFinite(render);
                    return render;
                }
                yield return movement.ApproachSavingPointAsync(target, owner, IsCurrent, CanStep, GroundHeight, result => outcome = result);
                if (!heightValid)
                {
                    Engine.Logging.EngineLogger.LogWarning("Saving-point approach rejected an undefined native ground-height lookup.");
                    yield break;
                }
                if (!IsCurrent() || outcome == ActorMovementController.SavingPointMoveResult.Canceled ||
                    !SavingPointInteractionRules.IsWithinFinalDistance(player.Transform.Position, entity.Transform.Position))
                    yield break;

                // Machine control ends before StateUI captures the party/save.
                _playerActorManager.RemoveControlLocker(locker);
                _savingPointOwner = null;
                _savingPointMovement = null;
                ServiceLocator.Instance.Get<Dev.MainMenu>().TryOpenSavingPointMenu();
            }
            finally
            {
                _playerActorManager.RemoveControlLocker(locker);
                if (ReferenceEquals(owner, _savingPointOwner))
                    CancelSavingPointApproach();
            }
        }

#if PAL3A
        internal bool CanApproachSavingPointOnStraightLine(GameScene scene, SavingPointObject point, Vector3 player, int layer)
        {
            Tilemap map = scene.GetTilemap();
            if (map == null || layer < 0 || layer >= map.GetLayerCount())
                return false;
            Vector3 target = point.GetGameEntity().Transform.Position;
            var owners = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
            if (owners == null)
                return false;
            float targetGround = owners.GetGroundHeight(layer, target);
            if (!float.IsFinite(targetGround) || Math.Abs(targetGround - player.y) > 36f / 20f)
                return false;
            return SavingPointInteractionRules.IsStraightLineClear(map.GetTilePosition(player, layer),
                map.GetTilePosition(target, layer), (x, y) => map.TryGetTile(new Vector2Int(x, y), layer, out var step) &&
                    owners.CanGoTile(layer, x, y, point.ObjectInfo.Id, step.DistanceToNearestObstacle));
        }
#endif

        private bool TryInteractWithTappedTarget()
        {
            if (!_lastInputTapPosition.HasValue)
                return false;
            GameScene scene = _sceneManager.GetCurrentScene();
            Ray ray = _cameraManager.GetScreenPointRay(_lastInputTapPosition.Value);
            var sceneInfo = scene.GetSceneInfo();
            var authored = _resourceProvider.GetGameResourceFile<Core.DataReader.Scn.ScnFile>(
                Core.Contract.Constants.FileConstants.GetScnFileVirtualPath(sceneInfo.CityName, sceneInfo.SceneName)).ObjectInfos;
#if PAL3
            var navigation = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionNavigationMap(scene);
#elif PAL3A
            var navigation = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
#endif
            if (navigation == null)
                return false;
            navigation.Refresh();
            float minimum = float.PositiveInfinity;
            SceneObject selected = null;
            Vector3 selectedCenter = default;
            foreach (var info in authored)
            {
                bool investigates = SavingPointInteractionRules.HasNativeInvestigationFlag(info);
#if PAL3A
                investigates |= (int)info.Type == 47;
#endif
                if (!investigates || !navigation.TryGetInvestigationRayHit(info.Id, ray, out Vector3 center))
                    continue;
                float distance = (center - _cameraManager.GetCameraTransform().Position).sqrMagnitude;
                if (distance < minimum)
                {
                    selected = scene.GetSceneObject(info.Id);
                    selectedCenter = center;
                    minimum = distance;
                }
            }
            var actor = SelectNativeInteractionActor(ray);
            Vector3 player = _playerActorGameEntity.Transform.Position;
            if (actor is { } npc && (selected == null ||
                    (npc.Entity.Transform.Position - player).sqrMagnitude < (selectedCenter - player).sqrMagnitude))
            {
                StartActorInteractionFromPointer(npc);
                return true;
            }

            if (selected is not SavingPointObject
#if PAL3A
                && selected is not ThreePhaseSwitchObject { IsNativeThreePhase: true }
                && selected is not { UsesNativeChest: true }
                && selected is not PaperweightDeskObject
#endif
                )
                return false;
#if PAL3A
            if (selected is ChestObject { UsesNativeChest: true } &&
                !selected.CanInteractNativeChest41FromPointer(scene, _playerActorGameEntity))
                return false;
#endif
            StartInteraction(InteractWithSceneObjectAsync(selected, startedByPlayer: true));
            return true;
        }
    }
}
