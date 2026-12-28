// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System.Collections.Generic;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Scene;
    using Scene.SceneObjects.Common;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;

    using Quaternion = UnityEngine.Quaternion;
    using Vector2 = UnityEngine.Vector2;
    using Vector3 = UnityEngine.Vector3;

    public partial class PlayerGamePlayManager
    {
        private const float PLAYER_ACTOR_MOVEMENT_SFX_WALK_VOLUME = 0.6f;
        private const float PLAYER_ACTOR_MOVEMENT_SFX_RUN_VOLUME = 1.0f;

#if PAL3A
        private int _doorArrivalFrame = -1;
#endif

        private bool IsDoorEntryBlockingMovement()
        {
#if PAL3A
            return _doorArrivalFrame == UnityEngine.Time.frameCount ||
                _sceneManager.GetCurrentScene()?.PlayerDoorEntries.Count > 0;
#elif PAL3
            // PAL3 doors already hold the cutscene state.
            return false;
#endif
        }

        private void ReadInputAndMovePlayerIfNeeded(float deltaTime)
        {
            if (IsDoorEntryBlockingMovement())
                return;

            Vector2 movement = _inputActions.Gameplay.Movement.ReadValue<Vector2>();
            if (movement.magnitude <= 0.01f)
                return;

            MovementMode movementMode = movement.magnitude < 0.7f ? MovementMode.Walk : MovementMode.Run;
            ActorActionType movementAction = movementMode == MovementMode.Walk ? ActorActionType.Walk : ActorActionType.Run;
            CancelPointerApproach();
            _playerActorMovementController.CancelMovement();
            ITransform cameraTransform = _cameraManager.GetCameraTransform();
            Vector3 right = cameraTransform.Right;
            right.y = 0f;
            right.Normalize();
            Vector3 forward = Vector3.Cross(right, Vector3.up);
            Vector3 inputDirection = (forward * movement.y + right * movement.x).normalized;
            MovementResult result = PlayerActorMoveTowards(inputDirection, movementMode, deltaTime);
            _playerActorActionController.PerformAction(result == MovementResult.Blocked
                ? ActorActionType.Stand
                : movementAction);
        }

        private void PortalToTapPosition()
        {
            if (!_lastInputTapPosition.HasValue)
                return;

            if (!_physicsManager.TryCameraRaycastFromScreenPoint(_lastInputTapPosition.Value,
                    out (Vector3 hitPoint, IGameEntity colliderGameEntity) hitResult))
                return;

            int layerIndex;
            bool isPositionOnStandingPlatform;

            if (hitResult.colliderGameEntity.GetComponent<StandingPlatformController>() is { } standingPlatformController)
            {
                if (!standingPlatformController.AllowsStandingAt(hitResult.hitPoint, standingPlatformController.LayerIndex))
                    return;
                layerIndex = standingPlatformController.LayerIndex;
                isPositionOnStandingPlatform = true;
            }
            else if (hitResult.colliderGameEntity.GetComponent<NavMesh>() is { } navMesh)
            {
                layerIndex = navMesh.NavLayerIndex;
                isPositionOnStandingPlatform = false;
            }
            else // Raycast hit a collider that is neither a standing platform nor a navmesh
            {
                return; // Do nothing
            }

            if (_playerActorMovementController.PortalToPosition(hitResult.hitPoint, layerIndex, isPositionOnStandingPlatform))
            {
                _cameraManager.OnPlayerPlaced(_playerActorGameEntity.Transform.Position);
                CancelPointerApproach();
            }
        }

        // Raycast caches to avoid GC
        private readonly (Vector3 hitPoint, IGameEntity colliderGameEntity)[] _hitResults = new (Vector3, IGameEntity)[10];
        private readonly Dictionary<int, (Vector3 point, bool isPlatform)> _validTapPoints = new();

        private readonly List<RaycastResult> _tapUiHits = new();

        private PointerEventData _pointerEvent;
        private EventSystem _pointerEvents;

        private bool IsPointerOverUi(Vector2 point)
        {
            var hud = Engine.Services.ServiceLocator.GetExisting<UI.TouchControlUIManager>()?.Hud;
            if (hud?.ContainsControl(point) == true)
                return true;
            EventSystem events = EventSystem.current;
            if (events == null)
                return false;
            if (_pointerEvents != events)
            {
                _pointerEvents = events;
                _pointerEvent = new PointerEventData(events);
            }
            _pointerEvent.Reset();
            _pointerEvent.position = point;
            events.RaycastAll(_pointerEvent, _tapUiHits);
            bool blocked = false;
            foreach (RaycastResult hit in _tapUiHits)
            {
                // The fade image and the editor's touch regions cover the world even
                // when transparent. Block real controls, not every Graphic hit.
                if (hit.gameObject.GetComponentInParent<Selectable>() is { } selectable && selectable.IsActive())
                {
                    blocked = true;
                    break;
                }
            }
            _tapUiHits.Clear();
            return blocked;
        }

        private void MoveToTapPosition(bool isDoubleTap)
        {
            _validTapPoints.Clear();
            if (!_lastInputTapPosition.HasValue)
                return;

            if (IsPointerOverUi(_lastInputTapPosition.Value))
                return;
            CancelPointerApproach();
            GameScene currentScene = _sceneManager.GetCurrentScene();
            if (TryInteractWithTappedTarget())
                return;

            int hitCount = _physicsManager.CameraRaycastFromScreenPoint(
                _lastInputTapPosition.Value,
                _hitResults);

            Tilemap tilemap = currentScene.GetTilemap();
            var ray = _cameraManager.GetScreenPointRay(_lastInputTapPosition.Value);
            for (int layer = 0; layer < tilemap.GetLayerCount(); layer++)
            {
                if (currentScene.TryRaycastNavLayer(ray, layer, out var point) &&
                    tilemap.TryGetTile(point, layer, out _))
                    _validTapPoints[layer] = (point, false);
            }

            StandingPlatformController tappedPlatform = null;
            for (int i = 0; i < hitCount; i++)
            {
                var (point, entity) = _hitResults[i];
                var platform = entity.GetComponent<StandingPlatformController>();
                if (platform == null || !platform.AllowsStandingAt(point, platform.LayerIndex))
                    continue;
                int layer = platform.LayerIndex;
                if (!_validTapPoints.TryGetValue(layer, out var existing) ||
                    (ray.origin - point).sqrMagnitude < (ray.origin - existing.point).sqrMagnitude)
                {
                    _validTapPoints[layer] = (point, true);
                    if (layer == _playerActorMovementController.GetCurrentLayerIndex())
                        tappedPlatform = platform;
                }
            }

            StartTapMovement(isDoubleTap, tappedPlatform);
        }

        private void StartTapMovement(bool isDoubleTap, StandingPlatformController tappedPlatform = null)
        {
            if (_validTapPoints.Count > 0 &&
                !_playerActorMovementController.MoveToTapPoint(_validTapPoints, isDoubleTap, tappedPlatform))
                _validTapPoints.Clear();
        }

        /// <summary>
        /// Adjust some degrees to the inputDirection to prevent player actor
        /// from hitting into the wall and gets blocked.
        /// This process is purely for improving the gameplay experience.
        /// </summary>
        /// <param name="inputDirection">User input direction in game space</param>
        /// <param name="movementMode">Player actor movement mode</param>
        /// <param name="deltaTime">Delta time</param>
        /// <returns>MovementResult</returns>
        private MovementResult PlayerActorMoveTowards(Vector3 inputDirection, MovementMode movementMode, float deltaTime)
        {
            _playerActorMovementController.RecoverPlayerAtNavEdge();
            Vector3 playerActorPosition = _playerActorGameEntity.Transform.Position;

            float maxDistanceDelta = UnityEngine.Mathf.Min(_playerActor.GetMovementSpeed(movementMode) * deltaTime, ActorMovementController.MaxGroundStep);
            float maxRadiansDelta = _playerActor.GetRotationSpeed() * deltaTime;

            MovementResult result = _playerActorMovementController.MoveTowards(
                playerActorPosition + inputDirection,
                movementMode,
                ignoreObstacle: false,
                maxDistanceDelta,
                maxRadiansDelta);

            if (result != MovementResult.Blocked)
                return result;

            if (_playerActorMovementController.IsDuringCollision())
                return result;

            // Don't adjust direction if player actor is inside jumpable area
            if (IsPlayerActorInsideJumpableArea())
                return result;

            // Sliding probes are not new input. Turning a blocked step
            // toward a wall must not rotate it through a stair entrance.
            for (int degrees = 2; degrees <= 80; degrees += 2)
            {
                result = Slide(degrees);
                if (result != MovementResult.Blocked)
                    return result;
                result = Slide(-degrees);
                if (result != MovementResult.Blocked)
                    return result;
            }

            MovementResult Slide(int angle) => _playerActorMovementController.MoveTowardsOnCurrentLayer(
                playerActorPosition + Quaternion.Euler(0f, angle, 0f) * inputDirection,
                movementMode, maxDistanceDelta, maxRadiansDelta);

            return result;
        }

        private string GetMovementSfxName(ActorActionType movementAction)
        {
            if (movementAction is not (ActorActionType.Walk or ActorActionType.Run))
                return string.Empty;

#if PAL3
            string sfxPrefix = movementAction == ActorActionType.Walk ?
                AudioConstants.MainActorWalkSfxNamePrefix : AudioConstants.MainActorRunSfxNamePrefix;

            Tilemap tileMap = _sceneManager.GetCurrentScene().GetTilemap();
            if ((_playerActorManager.LastKnownPosition.HasValue &&
                 _playerActorManager.LastKnownLayerIndex.HasValue) &&
                tileMap.TryGetTile(_playerActorManager.LastKnownPosition.Value,
                    _playerActorManager.LastKnownLayerIndex.Value, out NavTile tile))
            {
                return tile.FloorType switch
                {
                    FloorType.Grass => sfxPrefix + 'b',
                    FloorType.Snow => sfxPrefix + 'c',
                    FloorType.Sand => sfxPrefix + 'd',
                    _ => sfxPrefix + 'a'
                };
            }
            else
            {
                return sfxPrefix + 'a';
            }
#elif PAL3A
            if (movementAction == ActorActionType.Walk)
            {
                return AudioConstants.MainActorWalkSfxName;
            }
            else
            {
                return _playerActor.Id == (int)PlayerActorId.WangPengXu ?
                    AudioConstants.WangPengXuFlySfxName : AudioConstants.MainActorRunSfxName;
            }
#endif
        }

        private void UpdatePlayerActorMovementSfx(string playerActorAction)
        {
            string newMovementSfxAudioFileName = string.Empty;
            ActorActionType actionType = ActorActionType.Walk;

            if (string.Equals(playerActorAction, ActorConstants.ActionToNameMap[ActorActionType.Walk]))
            {
                newMovementSfxAudioFileName = GetMovementSfxName(ActorActionType.Walk);
                actionType = ActorActionType.Walk;
            }
            else if (string.Equals(playerActorAction, ActorConstants.ActionToNameMap[ActorActionType.Run]))
            {
                newMovementSfxAudioFileName = GetMovementSfxName(ActorActionType.Run);
                actionType = ActorActionType.Run;
            }

            if (string.Equals(_currentMovementSfxAudioName, newMovementSfxAudioFileName))
                return;

            _currentMovementSfxAudioName = newMovementSfxAudioFileName;

            if (string.IsNullOrEmpty(_currentMovementSfxAudioName))
            {
                Pal3.Instance.Execute(new StopSfxPlayingAtGameEntityRequest(_playerActorGameEntity,
                        AudioConstants.PlayerActorMovementSfxAudioSourceName,
                        disposeSource: false));
            }
            else
            {
                Pal3.Instance.Execute(new AttachSfxToGameEntityRequest(_playerActorGameEntity,
                        newMovementSfxAudioFileName,
                        AudioConstants.PlayerActorMovementSfxAudioSourceName,
                        loopCount: -1,
                        actionType == ActorActionType.Walk
                            ? PLAYER_ACTOR_MOVEMENT_SFX_WALK_VOLUME
                            : PLAYER_ACTOR_MOVEMENT_SFX_RUN_VOLUME,
                        startDelayInSeconds: 0f,
                        interval: 0f));
            }
        }
    }
}
