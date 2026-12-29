// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Actor;
    using Actor.Controllers;
    using Camera;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using GameSystems.Team;
    using Input;
    using Scene;
    using Scene.SceneObjects;
    using State;
    using UnityEngine.InputSystem;

    using Quaternion = UnityEngine.Quaternion;
    using Vector2 = UnityEngine.Vector2;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    public partial class PlayerGamePlayManager : IDisposable,
        ICommandExecutor<ActorEnablePlayerControlCommand>,
        ICommandExecutor<PlayerEnableInputCommand>,
        ICommandExecutor<GameStateChangedNotification>,
#if PAL3
        ICommandExecutor<LongKuiSwitchModeCommand>,
#endif
        ICommandExecutor<SceneLeavingCurrentSceneNotification>,
        ICommandExecutor<ScenePostLoadingNotification>,
        ICommandExecutor<PlayerActorLookAtSceneObjectCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
        private readonly GameResourceProvider _resourceProvider;
        private readonly GameStateManager _gameStateManager;
        private readonly PlayerActorManager _playerActorManager;
        private readonly TeamManager _teamManager;
        private readonly PlayerProgressManager _progress;
        private readonly PlayerInputActions _inputActions;
        private readonly SceneManager _sceneManager;
        private readonly CameraManager _cameraManager;
        private readonly IPhysicsManager _physicsManager;

        private string _currentMovementSfxAudioName = string.Empty;

        private Vector2? _lastInputTapPosition;
        private bool _isTilePositionPendingNotify;

        private string _lastKnownPlayerActorAction = string.Empty;

#if PAL3
        private int _longKuiLastKnownMode = 0;
#endif

        // Jump/climb ownership is narrower than the interaction-script epoch.
        private int _specialActionGeneration;

        private GameActor _playerActor;
        private IGameEntity _playerActorGameEntity;
        private ActorController _playerActorController;
        private ActorActionController _playerActorActionController;
        private ActorMovementController _playerActorMovementController;

        private const int LAST_KNOWN_SCENE_STATE_LIST_MAX_LENGTH = 2;
        private readonly List<(ScnSceneInfo sceneInfo,
            int actorNavIndex,
            Vector2Int actorTilePosition,
            Vector3 actorFacing)> _playerActorLastKnownSceneState = new();

        public PlayerGamePlayManager(GameResourceProvider resourceProvider,
            GameStateManager gameStateManager,
            PlayerActorManager playerActorManager,
            TeamManager teamManager,
            PlayerProgressManager progress,
            PlayerInputActions inputActions,
            SceneManager sceneManager,
            CameraManager cameraManager,
            IPhysicsManager physicsManager)
        {
            _resourceProvider = Requires.IsNotNull(resourceProvider, nameof(resourceProvider));
            _gameStateManager = Requires.IsNotNull(gameStateManager, nameof(gameStateManager));
            _playerActorManager = Requires.IsNotNull(playerActorManager, nameof(playerActorManager));
            _teamManager = Requires.IsNotNull(teamManager, nameof(teamManager));
            _progress = Requires.IsNotNull(progress, nameof(progress));
            _inputActions = Requires.IsNotNull(inputActions, nameof(inputActions));
            _sceneManager = Requires.IsNotNull(sceneManager, nameof(sceneManager));
            _cameraManager = Requires.IsNotNull(cameraManager, nameof(cameraManager));
            _physicsManager = Requires.IsNotNull(physicsManager, nameof(physicsManager));

            _inputActions.Gameplay.OnTap.performed += OnTapPerformed;
            _inputActions.Gameplay.OnTap.canceled += OnTapCanceled;
            _inputActions.Gameplay.OnMove.performed += OnMovePerformed;
            _inputActions.Gameplay.OnDoubleTap.performed += OnDoubleTapPerformed;
            _inputActions.Gameplay.PortalTo.performed += PortalToPerformed;
            _inputActions.Gameplay.Interact.performed += InteractionPerformed;
            _inputActions.Gameplay.Movement.canceled += MovementCanceled;
            _inputActions.Gameplay.SwitchToPreviousPlayerActor.performed += SwitchToPreviousPlayerActorPerformed;
            _inputActions.Gameplay.SwitchToNextPlayerActor.performed += SwitchToNextPlayerActorPerformed;

            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            _interactionGeneration++;
            AdvanceSpecialActionGeneration();
            CancelPointerApproach();
            CancelSavingPointApproach();
            ResetFieldItemPresentation();
            _inputActions.Gameplay.OnTap.performed -= OnTapPerformed;
            _inputActions.Gameplay.OnTap.canceled -= OnTapCanceled;
            _inputActions.Gameplay.OnMove.performed -= OnMovePerformed;
            _inputActions.Gameplay.OnDoubleTap.performed -= OnDoubleTapPerformed;
            _inputActions.Gameplay.PortalTo.performed -= PortalToPerformed;
            _inputActions.Gameplay.Interact.performed -= InteractionPerformed;
            _inputActions.Gameplay.Movement.canceled -= MovementCanceled;
            _inputActions.Gameplay.SwitchToPreviousPlayerActor.performed -= SwitchToPreviousPlayerActorPerformed;
            _inputActions.Gameplay.SwitchToNextPlayerActor.performed -= SwitchToNextPlayerActorPerformed;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        public void Update(float deltaTime)
        {
            if (_playerActorGameEntity.IsNullOrDisposed())
                return;

            GameState state = _gameStateManager.GetCurrentState();
            if (state is GameState.Gameplay or GameState.Cutscene)
                _progress.UpdateFieldExperienceBoost(deltaTime);

            bool isPlayerInControl = false;

            if (state == GameState.Gameplay &&
                _playerActorManager.IsPlayerInputEnabled() &&
                (_playerActorManager.IsPlayerActorControlEnabled() || IsApproachingSavingPoint))
            {
                isPlayerInControl = !IsApproachingSavingPoint;
                if (isPlayerInControl)
                {
                    // A script may have moved the player or enabled an area underfoot.
                    // Refresh only jump prompts, without triggering doors or scripts again.
                    if (_sceneManager.GetCurrentScene() is { JumpAreaRefreshPending: true } scene)
                        scene.UpdateJumpAreaContacts(_playerActorMovementController.GetCurrentLayerIndex(),
                            _playerActorMovementController.GetTilePosition(), movedByScript: false);

#if PAL3A
                    UpdateNativeInteractionOwners();
#endif
                    ReadInputAndMovePlayerIfNeeded(deltaTime);
                }
                if (!IsTitleReplay)
                    UpdateFieldMonsters(deltaTime);
            }
            else
            {
                StandDownFieldMonsters(overworldHidden: state == GameState.Combat);
            }

#if PAL3
            if (_sceneHasLotus && isPlayerInControl && !IsTitleReplay && !_sceneManager.IsOverworldSuspendedForBattle &&
                _gameStateManager.GetCurrentState() == GameState.Gameplay)
                UpdateLotusContact(deltaTime);
#endif

            bool shouldUpdatePlayerActorMovementSfx = false;

            Vector3 position = _playerActorGameEntity.Transform.Position;
            int layerIndex = _playerActorMovementController.GetCurrentLayerIndex();

            if (_gameStateManager.GetCurrentState() is GameState.Gameplay or GameState.Cutscene &&
                _sceneManager.GetCurrentScene()?.GetTilemap() is { } tilemap &&
                layerIndex >= 0 && layerIndex < tilemap.GetLayerCount())
            {
                var floor = tilemap.TryGetTile(position, layerIndex, out var tile) ? tile.FloorType : FloorType.Default;
                if (_playerActorManager.LastKnownLayerIndex is { } previousLayer && previousLayer != layerIndex)
                    _progress.ClearFieldPoisonPosition(_playerActor.Id);
                var poison = _progress.UpdateFieldPoisonPosition((PlayerActorId)_playerActor.Id, floor, deltaTime, position.ToGameBoxPosition());
                if (poison.Lost > 0)
                {
                    if (poison.FirstHit)
                        Pal3.Instance.PlayFieldHurtVoice(_playerActor.Id);
                    Pal3.Instance.ShowFieldDamage(_playerActorGameEntity, poison.Lost);
                }
                if (poison.Acquired)
                    Pal3.Instance.Execute(new UIDisplayNoteCommand($"{_progress.GetName(_playerActor.Id)}中毒"));
            }

            if (!(position == _playerActorManager.LastKnownPosition &&
                  layerIndex == _playerActorManager.LastKnownLayerIndex))
            {
                _playerActorManager.LastKnownPosition = position;
                Vector2Int tilePosition = _playerActorMovementController.GetTilePosition();
                if (!(tilePosition == _playerActorManager.LastKnownTilePosition &&
                      layerIndex == _playerActorManager.LastKnownLayerIndex))
                {
                    shouldUpdatePlayerActorMovementSfx = true;
                    _playerActorManager.LastKnownTilePosition = tilePosition;
                    _isTilePositionPendingNotify = false;
                    PlayerActorTilePositionChanged(layerIndex, tilePosition, !isPlayerInControl);
                }
                else if (_isTilePositionPendingNotify)
                {
                    _isTilePositionPendingNotify = false;
                    PlayerActorTilePositionChanged(layerIndex, tilePosition, !isPlayerInControl);
                }
                else
                {
                    // A trap's radius or height threshold may cross a tile.
                    _sceneManager.GetCurrentScene()?.UpdateTrapContact(layerIndex, tilePosition, position, !isPlayerInControl);
                }
            }
            else if (isPlayerInControl && _playerActorManager.LastKnownTilePosition is { } currentTile &&
                _sceneManager.GetCurrentScene() is { HasTraps: true } trapScene)
            {
                // Control can return while standing on a trap. Recheck only
                // the footprint, without replaying doors or other tile events.
                trapScene.UpdateTrapContact(layerIndex, currentTile, position, movedByScript: false);
            }

            _playerActorManager.LastKnownLayerIndex = layerIndex;

            // The map freezes the walk animation without cancelling the player's route.
            string currentAction = GameTimeProvider.Instance.IsPaused ? string.Empty : _playerActorActionController.GetCurrentAction();
            if (currentAction != _lastKnownPlayerActorAction)
            {
                _lastKnownPlayerActorAction = currentAction;
                shouldUpdatePlayerActorMovementSfx = true;
            }

            if (shouldUpdatePlayerActorMovementSfx)
            {
                UpdatePlayerActorMovementSfx(_lastKnownPlayerActorAction);
            }
        }

        private void PlayerActorTilePositionChanged(int layerIndex, Vector2Int tilePosition, bool movedByScript)
        {
            _sceneManager.GetCurrentScene()?.UpdateJumpAreaContacts(layerIndex, tilePosition, movedByScript);
            Pal3.Instance.Execute(new PlayerActorTilePositionUpdatedNotification(
                    tilePosition.x,
                    tilePosition.y,
                    layerIndex,
                    movedByScript,
                    _playerActorGameEntity.Transform.Position));
        }

        private void MovementCanceled(InputAction.CallbackContext _)
        {
            // Opening the map disables the movement action after the state has already changed to UI.
            if (_gameStateManager.GetCurrentState() is GameState.Gameplay or GameState.UI)
                StopPlayerLocomotion(cancelTap: false);
        }

        private void StopPlayerLocomotion(bool cancelTap)
        {
            if (IsApproachingSavingPoint ||
                !_playerActorManager.IsPlayerActorControlEnabled() ||
                !_playerActorManager.IsPlayerInputEnabled() ||
                _playerActor is not { IsActive: true } ||
                _playerActorGameEntity.IsNullOrDisposed() ||
                _playerActorActionController == null ||
                !_playerActorActionController.isActiveAndEnabled)
                return;

            if (cancelTap)
                _playerActorMovementController?.CancelTapMovement();

            // A click earlier in the same input update or a script may own the animation.
            if (_playerActorActionController.IsPerformingScriptAction ||
                _playerActorMovementController is { HasScriptedMovement: true } ||
                _playerActorMovementController != null && _playerActorMovementController.IsMovementInProgress())
                return;

            string action = _playerActorActionController.GetCurrentAction();
            if (string.Equals(action, ActorConstants.ActionToNameMap[ActorActionType.Walk], StringComparison.OrdinalIgnoreCase) ||
                string.Equals(action, ActorConstants.ActionToNameMap[ActorActionType.Run], StringComparison.OrdinalIgnoreCase))
            {
                _playerActorActionController.PerformAction(ActorActionType.Stand);
            }
        }

        private object _tappedDoorOwner;

        private (Mouse Mouse, Vector2 Position, double Time) _loadClick;

        private bool _discardLoadRelease;

        internal void RememberLoadClick(Mouse mouse, Vector2 position, double time) =>
            _loadClick = (mouse, position, time);

        internal bool ConsumeLoadDoubleClick(Mouse mouse, Vector2 position, double time)
        {
            var previous = _loadClick;
            _loadClick = default;
            return previous.Mouse == mouse && time >= previous.Time &&
                time - previous.Time <= InputSystem.settings.multiTapDelayTime &&
                (position - previous.Position).sqrMagnitude <= 100f;
        }

        private bool CanAcceptPointerMovement() =>
            _playerActorManager.IsPlayerActorControlEnabled() && _playerActorManager.IsPlayerInputEnabled() &&
            !IsDoorEntryBlockingMovement();

        private (Mouse Mouse, double PressedAt, bool Run, int Generation) _groundPress;
        private float _groundRefreshElapsed;
        private Vector2? _lastHeldPoint;
        private double? _groundTapReleasedAt;

        internal void CancelHeldGroundMovement()
        {
            _groundPress = default;
            _groundTapReleasedAt = null;
        }

        private void OnTapPerformed(InputAction.CallbackContext context)
        {
            // MultiTap only performs on release and times out if the second press is held.
            bool run = _groundTapReleasedAt is { } released &&
                context.time - released <= InputSystem.settings.multiTapDelayTime;
            _groundTapReleasedAt = null;
            _tappedDoorOwner = null;
            _validTapPoints.Clear();
            if (!CanAcceptPointerMovement())
                return;

            if (context.control.device is Mouse mouse)
            {
                Vector2 position = mouse.position.ReadValue();
                if (ConsumeLoadDoubleClick(mouse, position, context.time))
                {
                    _discardLoadRelease = true;
                    return;
                }
                _lastInputTapPosition = position;
                if (MoveToTapPosition(run))
                {
                    _groundPress = (mouse, context.time, run, _playerActorMovementController.MovementGeneration);
                    _groundRefreshElapsed = 0f;
                    _lastHeldPoint = null;
                }
            }
        }

        private void OnTapCanceled(InputAction.CallbackContext context)
        {
            if (_groundPress.Mouse != null)
            {
                // A Button cancellation can report the release itself as context.startTime.
                if (context.time - _groundPress.PressedAt <= InputSystem.settings.defaultTapTime)
                    _groundTapReleasedAt = context.time;
                _groundPress = default;
            }

            // MultiTap shares the mouse button but counts presses independently.
            // End the discarded click here so the next pair can still run.
            if (!_discardLoadRelease)
                return;

            _discardLoadRelease = false;
            _inputActions.Gameplay.OnDoubleTap.Reset();
        }

        private void OnDoubleTapPerformed(InputAction.CallbackContext context)
        {
            if (!CanAcceptPointerMovement())
                return;

            // MultiTap fires on release. The second press already chose a target.
            // A UI press can leave a previous door route running. Only upgrade
            // the ground move or door selected by this press.
            if (_validTapPoints.Count > 0)
                _playerActorMovementController.RunToTappedPoint();
            else if (_tappedDoorOwner != null)
                _pointerMovement?.RunToPointerDoor(_tappedDoorOwner);
        }

        private void PortalToPerformed(InputAction.CallbackContext context)
        {
            if (!CanAcceptPointerMovement())
                return;

            // Pointer motion while control was disabled did not update the cached position.
            if (context.control.device is Mouse mouse)
                _lastInputTapPosition = mouse.position.ReadValue();
            if (!_lastInputTapPosition.HasValue || IsPointerOverUi(_lastInputTapPosition.Value))
                return;

            if (Keyboard.current?.leftCtrlKey.isPressed == true)
            {
                PortalToTapPosition();
            }
            else
            {
                if (CanJumpFromCurrentTile())
                {
                    JumpToTapPosition();
                }
            }
        }

        private void OnMovePerformed(InputAction.CallbackContext ctx)
        {
            if (!_playerActorManager.IsPlayerActorControlEnabled() ||
                !_playerActorManager.IsPlayerInputEnabled())
            {
                return;
            }

            _lastInputTapPosition = ctx.ReadValue<Vector2>();
        }

        public void Execute(PlayerActorLookAtSceneObjectCommand command)
        {
            ITransform actorTransform = _playerActorGameEntity.Transform;
            SceneObject sceneObject = _sceneManager.GetCurrentScene().GetSceneObject(command.SceneObjectId);

            if (sceneObject?.GetGameEntity() is { } sceneObjectGameEntity)
            {
                Vector3 objectPosition = sceneObjectGameEntity.Transform.Position;

                actorTransform.LookAt(new Vector3(
                    objectPosition.x,
                    actorTransform.Position.y,
                    objectPosition.z));
            }
        }

        public void Execute(ActorEnablePlayerControlCommand command)
        {
            CancelPointerApproach();
            CancelSavingPointApproach();
            // Check if actor is player actor.
            if (!Enum.IsDefined(typeof(PlayerActorId), command.ActorId))
            {
                EngineLogger.LogError("Cannot enable player control for actor " +
                               $"{command.ActorId} since actor is not a player actor");
                return;
            }

            // Native initialization scripts can select the protagonist before loading their scene.
            // PlayerActorManager keeps that selection; bind the entity after ScenePostLoadingNotification.
            if (_sceneManager.GetCurrentScene() == null)
                return;

#if PAL3A
            if (command.CopiesNativePose())
                AdvanceSpecialActionGeneration();
            else
                ReleaseClimbCameraLease();
#elif PAL3
            AdvanceSpecialActionGeneration();
#endif

            // Stop & dispose current player actor movement sfx
            if (!_playerActorGameEntity.IsNullOrDisposed())
            {
                _currentMovementSfxAudioName = string.Empty;
                Pal3.Instance.Execute(new StopSfxPlayingAtGameEntityRequest(_playerActorGameEntity,
                        AudioConstants.PlayerActorMovementSfxAudioSourceName,
                        disposeSource: true));
            }

            // Reset & dispose current player actor's jump indicators
            int jumpableAreaEnterCount = _jumpableAreaEnterCount;
            ResetAndDisposeJumpIndicators();

            Vector3? lastActivePlayerActorPosition = null;
            Quaternion? lastActivePlayerActorRotation = null;
            int? lastActivePlayerActorNavLayerIndex = null;

            // Deactivate current player actor
            if (!_playerActorGameEntity.IsNullOrDisposed() &&
                _playerActor.Id != command.ActorId &&
                _playerActorController != null &&
                _playerActorController.IsActive)
            {
                lastActivePlayerActorNavLayerIndex = _playerActorMovementController.GetCurrentLayerIndex();
                _playerActorGameEntity.Transform.GetPositionAndRotation(out Vector3 currentPosition, out Quaternion currentRotation);
                lastActivePlayerActorPosition = currentPosition;
                lastActivePlayerActorRotation = currentRotation;
                Pal3.Instance.Execute(new ActorActivateCommand(_playerActor.Id, 0));
            }

            // Set target actor as player actor
            _playerActor = _sceneManager.GetCurrentScene().GetActor(command.ActorId);
            _playerActorGameEntity = _sceneManager.GetCurrentScene().GetActorGameEntity(command.ActorId);
            _playerActorController = _playerActorGameEntity.GetComponent<ActorController>();
            _playerActorActionController = _playerActorGameEntity.GetComponent<ActorActionController>();
            _playerActorMovementController = _playerActorGameEntity.GetComponent<ActorMovementController>();

#if PAL3
            // LongKui should stay blue form when player control is enabled
            if (command.ActorId == (int)PlayerActorId.LongKui)
            {
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(0));
            }
#endif

            // Just to make sure the new actor is activated
            if (!_playerActorController.IsActive)
            {
                Pal3.Instance.Execute(new ActorActivateCommand(_playerActor.Id, 1));

                // Inherent nav layer index
                if (lastActivePlayerActorNavLayerIndex.HasValue)
                {
                    _playerActorMovementController.SetNavLayer(lastActivePlayerActorNavLayerIndex.Value);
                }
                // Inherent position
                if (lastActivePlayerActorPosition.HasValue)
                {
                    _playerActorGameEntity.Transform.Position = lastActivePlayerActorPosition.Value;
                }
                // Inherent rotation
                if (lastActivePlayerActorRotation.HasValue)
                {
                    _playerActorGameEntity.Transform.Rotation = lastActivePlayerActorRotation.Value;
                }
            }

            // Reset states
            _playerActorManager.LastKnownPosition = null;
            _playerActorManager.LastKnownTilePosition = null;
            _playerActorManager.LastKnownLayerIndex = null;
            _lastKnownPlayerActorAction = string.Empty;

            // Inherent jumpable state
            if (jumpableAreaEnterCount > 0)
            {
                PlayerActorEnteredJumpableArea();
                // Inherent jumpable area enter count
                _jumpableAreaEnterCount = jumpableAreaEnterCount;
            }
        }

        public void Execute(GameStateChangedNotification command)
        {
            if (command.NewState != GameState.Gameplay)
            {
                CancelPointerApproach();
                CancelSavingPointApproach();
                // Doors and boarding prompts can take control before a held stick is released.
                if (command.PreviousState == GameState.Gameplay && command.NewState == GameState.Cutscene && !IsTitleReplay)
                    StopPlayerLocomotion(cancelTap: true);
                StandDownFieldMonsters(overworldHidden: command.NewState == GameState.Combat);
            }
        }

        public void Execute(PlayerEnableInputCommand command)
        {
            if (command.Enable == 0)
            {
                ReleaseClimbCameraLease();
                CancelPointerApproach();
                CancelSavingPointApproach();
                StandDownFieldMonsters(overworldHidden: _gameStateManager.GetCurrentState() == GameState.Combat);
                if (_playerActorMovementController != null)
                {
                    _playerActorMovementController.CancelMovement();
                }

                if (_playerActorActionController != null &&
                    !string.IsNullOrEmpty(_playerActorActionController.GetCurrentAction()) &&
                    !string.Equals(ActorConstants.ActionToNameMap[ActorActionType.Stand],
                        _playerActorActionController.GetCurrentAction(),
                        StringComparison.OrdinalIgnoreCase))
                {
                    _playerActorActionController.PerformAction(ActorActionType.Stand);
                }

                _playerActorManager.LastKnownPosition = null;
                _playerActorManager.LastKnownTilePosition = null;
                _playerActorManager.LastKnownLayerIndex = null;
            }
        }

        internal void OnActorPlaced(int actorId, Vector3 position, bool tileCommand)
        {
            if (actorId != _playerActorManager.GetPlayerActorId())
                return;

            _progress.ClearFieldPoisonPosition(actorId);
            _cameraManager.OnPlayerPlaced(position);
            _isTilePositionPendingNotify |= tileCommand;
        }

        public void Execute(SceneLeavingCurrentSceneNotification command)
        {
#if PAL3
            LeaveLotus();
            _sceneHasLotus = false;
#endif
            _progress.ClearFieldPoisonPosition(_playerActorManager.GetPlayerActorId());
            AdvanceSpecialActionGeneration();
            CancelPointerApproach();
            CancelSavingPointApproach();
            ResetFieldItemPresentation();
            if (_sceneManager.GetCurrentScene() is not { } currentScene)
                return;

#if PAL3A
            // The transfer script can load and unlock the destination before this frame's input poll.
            if (currentScene.PlayerDoorEntries.Count > 0)
                _doorArrivalFrame = UnityEngine.Time.frameCount;
#endif
            ResetAndDisposeJumpIndicators();
            _currentMovementSfxAudioName = string.Empty;

            // A failed post-load listener may leave the old player binding in place.
            if (_playerActor == null || _playerActorGameEntity.IsNullOrDisposed() ||
                !ReferenceEquals(currentScene.GetActorGameEntity(_playerActor.Id), _playerActorGameEntity) ||
                _playerActorGameEntity.GetComponent<ActorMovementController>() is not { } movement)
            {
                return;
            }

            Pal3.Instance.Execute(new StopSfxPlayingAtGameEntityRequest(_playerActorGameEntity,
                AudioConstants.PlayerActorMovementSfxAudioSourceName, disposeSource: true));

            _playerActorLastKnownSceneState.Add((
                currentScene.GetSceneInfo(),
                movement.GetCurrentLayerIndex(),
                movement.GetTilePosition(),
                _playerActorGameEntity.Transform.Forward));

            if (_playerActorLastKnownSceneState.Count > LAST_KNOWN_SCENE_STATE_LIST_MAX_LENGTH)
            {
                _playerActorLastKnownSceneState.RemoveAt(0);
            }
        }

        public void Execute(ScenePostLoadingNotification notification)
        {
            int playerActorId = _playerActorManager.GetPlayerActorId();

            Pal3.Instance.Execute(new ActorActivateCommand(playerActorId, 1));

            // The first poison tick or trap hit can otherwise initialize the
            // battle attribute calculator while the player is moving.
            _progress.PrepareFieldAttributes(playerActorId);

            if (_playerActorLastKnownSceneState.Count > 0 && _playerActorLastKnownSceneState.Any(_ =>
                        _.sceneInfo.ModelEquals(notification.NewSceneInfo)))
            {
                (ScnSceneInfo _, int actorNavIndex, Vector2Int actorTilePosition, Vector3 actorFacing) =
                    _playerActorLastKnownSceneState.Last(_ => _.sceneInfo.ModelEquals(notification.NewSceneInfo));

                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerActorId, actorNavIndex));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(playerActorId, actorTilePosition.x, actorTilePosition.y));

                _sceneManager.GetCurrentScene()
                    .GetActorGameEntity(playerActorId).Transform.Forward = actorFacing;
            }

            if (_playerActorManager.IsPlayerActorControlEnabled())
            {
                Pal3.Instance.Execute(ActorEnablePlayerControlCommand.ForBindingOnly(playerActorId));
            }

            if (_playerActorManager.IsPlayerInputEnabled())
            {
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            }

#if PAL3
            _sceneHasLotus = _sceneManager.GetCurrentScene().GetSceneObjects().Any(item => item is DivineTreePortalObject);
            Pal3.Instance.Execute(new LongKuiSwitchModeCommand(_longKuiLastKnownMode));
#endif

            _isTilePositionPendingNotify = true;
        }

        public void Execute(ResetGameStateCommand command)
        {
            AdvanceSpecialActionGeneration();
            CancelPointerApproach();
            CancelSavingPointApproach();
            ResetFieldItemPresentation();
            _interactionGeneration++;
#if PAL3
            LeaveLotus();
            _sceneHasLotus = false;
#endif
            ResetAndDisposeJumpIndicators();

            _playerActorLastKnownSceneState.Clear();

            _currentMovementSfxAudioName = string.Empty;

            _loadClick = default;
            _discardLoadRelease = false;
            _lastInputTapPosition = null;
            _lastKnownPlayerActorAction = string.Empty;
            _isTilePositionPendingNotify = false;

#if PAL3
            _longKuiLastKnownMode = 0;
#endif

            _playerActor = null;
            _playerActorGameEntity = null;
            _playerActorController = null;
            _playerActorActionController = null;
            _playerActorMovementController = null;
        }

#if PAL3
        public void Execute(LongKuiSwitchModeCommand command)
        {
            _longKuiLastKnownMode = command.Mode;
        }
#endif
    }
}
