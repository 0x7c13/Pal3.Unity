// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GamePlay
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Actor;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Logging;
    using Engine.Services;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Script.Waiter;
    using State;
    using UnityEngine.InputSystem;

    using Quaternion = UnityEngine.Quaternion;
    using Vector2 = UnityEngine.Vector2;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    public partial class PlayerGamePlayManager :
        ICommandExecutor<PlayerInteractionRequest>,
        ICommandExecutor<PlayerInteractWithObjectCommand>
    {
        internal bool IsTitleReplay
        {
            get; set;
        }

#if PAL3A
        // Virtual CG SceneChange cannot leave old world Jump/Climb or
        // interaction coroutine callbacks qualified to write the shared role
        // bank. Invalidate ownership without activating or moving old entities.
        internal void InvalidateWorldInteractionWritersForNativeFrame()
        {
            CancelPointerApproach();
            _interactionGeneration++;
            AdvanceSpecialActionGeneration();
        }

        // Ordinary world RoleCtrl and the CG player phase observe the same
        // registered owners. No getter/Reset/lifecycle shortcut prunes them.
        private void UpdateNativeInteractionOwners() =>
            ServiceLocator.Instance.Get<ScriptManager>().NativeInteractions.Update();
#endif

        private int _interactionGeneration;

#if PAL3A
        internal event Action ActorInteractionStarted;
#endif

        private void StartInteraction(IEnumerator routine)
        {
            if (IsTitleReplay || _gameStateManager.GetCurrentState() == GameState.Combat)
                return;

            int generation = _interactionGeneration;
            Pal3.Instance.StartCoroutine(RunInteractionAsync(routine, () => generation != _interactionGeneration));
        }

        // Unwind the entire interaction chain when a script wait is canceled or the game resets.
        internal static IEnumerator RunInteractionAsync(IEnumerator routine, Func<bool> isCanceled)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            try
            {
                while (stack.Count > 0 && !isCanceled())
                {
                    IEnumerator current = stack.Peek();
                    if (!current.MoveNext())
                    {
                        stack.Pop();
                        (current as IDisposable)?.Dispose();
                        if (current is WaitUntilScriptFinished { IsCanceled: true })
                            yield break;
                    }
                    else if (current.Current is IEnumerator nested)
                    {
                        stack.Push(nested);
                    }
                    else
                    {
                        if (isCanceled())
                            yield break;
                        yield return current.Current;
                    }
                }
            }
            finally
            {
                while (stack.Count > 0)
                    (stack.Pop() as IDisposable)?.Dispose();
            }
        }

#if PAL3A
        // Only actual tile contact can trigger a hidden type 6. Script 124
        // and other hidden objects keep the normal activation checks.
        internal void EnterHiddenTrap(GameScene scene, TrapObject trap)
        {
            if (trap.HasPersistentTrigger && !trap.IsActivated &&
                ReferenceEquals(scene, _sceneManager.GetCurrentScene()) &&
                ReferenceEquals(scene.GetSceneObject(trap.ObjectInfo.Id), trap))
                Pal3.Instance.StartCoroutine(WaitForBattleThenInteract(scene, trap));
        }
#endif

        public void Execute(PlayerInteractWithObjectCommand command)
        {
#if PAL3A
            // A124 reads the lowWORD; do not wrap it further to its byte ID.
            int objectId = unchecked((ushort)command.SceneObjectId);
#elif PAL3
            int objectId = command.SceneObjectId;
#endif
            GameScene currentScene = _sceneManager.GetCurrentScene();
#if PAL3A
            if (currentScene?.GetSceneObject(objectId) is PaperweightObject paperweight)
            {
                paperweight.EnqueueNativePaperweightInteraction(new InteractionContext
                {
                    CorrelationId = Guid.NewGuid(),
                    InitObjectId = paperweight.ObjectInfo.Id,
                    CurrentScene = currentScene,
                    PlayerActorGameEntity = _playerActorGameEntity,
                    StartedByPlayer = false,
                });
                return;
            }
            if (currentScene?.GetSceneObject(objectId) is PaperweightDeskObject desk)
            {
                desk.EnqueueNativePaperweightDeskInteraction(new InteractionContext
                {
                    CorrelationId = Guid.NewGuid(),
                    InitObjectId = desk.ObjectInfo.Id,
                    CurrentScene = currentScene,
                    PlayerActorGameEntity = _playerActorGameEntity,
                    StartedByPlayer = false,
                });
                return;
            }
#endif
#if PAL3A
            if (currentScene?.GetSceneObject(objectId) is WaterSurfaceObject { UsesNativeWater: true } water)
            {
                water.EnqueueNativeWaterInteraction(new InteractionContext
                {
                    CorrelationId = Guid.NewGuid(),
                    InitObjectId = water.ObjectInfo.Id,
                    CurrentScene = currentScene,
                    PlayerActorGameEntity = _playerActorGameEntity,
                    StartedByPlayer = false,
                });
                return;
            }
#endif
#if PAL3A
            if (currentScene?.GetSceneObject(objectId) is DoorObject door)
            {
                door.EnqueueNativeDoorInteraction(new InteractionContext
                {
                    CorrelationId = Guid.NewGuid(),
                    InitObjectId = door.ObjectInfo.Id,
                    CurrentScene = currentScene,
                    PlayerActorGameEntity = _playerActorGameEntity,
                    StartedByPlayer = false,
                });
                return;
            }
#endif
#if PAL3A
            if (currentScene?.GetSceneObject(objectId) is RoadElevatorOrBlockerObject road)
            {
                road.EnqueueNativeRoadInteraction(new InteractionContext
                {
                    CorrelationId = Guid.NewGuid(),
                    InitObjectId = road.ObjectInfo.Id,
                    CurrentScene = currentScene,
                    PlayerActorGameEntity = _playerActorGameEntity,
                    StartedByPlayer = false,
                });
                return;
            }
#endif
            if (currentScene?.GetSceneObject(objectId) is StaticOrAnimatedObject { UsesNativeType17: true } animated)
            {
                animated.EnqueueNativeType17Interaction(new InteractionContext
                {
                    CorrelationId = Guid.NewGuid(),
                    InitObjectId = animated.ObjectInfo.Id,
                    CurrentScene = currentScene,
                    PlayerActorGameEntity = _playerActorGameEntity,
                    StartedByPlayer = false,
                });
                return;
            }
#if PAL3A
            if (currentScene?.GetSceneObject(objectId) is { UsesNativeChest: true })
                return; // actual opcode124 is touch2, rejected by both chest branches
#endif
#if PAL3A
            // Native124 ignores an absent lowWORD ID. In particular,0103 is
            // not a byte-wrapped alias of03.
            if (currentScene?.GetSceneObject(objectId) == null)
                return;
#endif
            if (currentScene == null || !currentScene.GetAllActivatedSceneObjects().Contains(objectId))
            {
                EngineLogger.LogError($"Scene object not found or not activated yet: {objectId}");
                return;
            }

            SceneObject sceneObject = currentScene.GetSceneObject(objectId);
#if PAL3A
            if (sceneObject.ObjectInfo.Type is SceneObjectType.ElementSwitch or SceneObjectType.ToggleSwitch)
                return;
#endif
            if (_gameStateManager.GetCurrentState() == GameState.Combat)
            {
                // Automatic triggers can already be committed to this interaction.
                Pal3.Instance.StartCoroutine(WaitForBattleThenInteract(currentScene, sceneObject));
                return;
            }

            StartInteraction(InteractWithSceneObjectAsync(sceneObject, startedByPlayer: false));
        }

        private IEnumerator WaitForBattleThenInteract(GameScene scene, SceneObject sceneObject)
        {
            int generation = _interactionGeneration;
            // A tile contact can coincide with the start of combat. Resume
            // only its original allocation in its original visibility state,
            // including PAL3A traps whose model had already disappeared.
            bool activeAtContact = sceneObject.IsActivated;
            bool IsCurrent() => generation == _interactionGeneration && sceneObject.IsActivated == activeAtContact &&
                ReferenceEquals(scene, _sceneManager.GetCurrentScene()) &&
                ReferenceEquals(scene.GetSceneObject(sceneObject.ObjectInfo.Id), sceneObject);

            while (IsCurrent() && _gameStateManager.GetCurrentState() == GameState.Combat)
                yield return null;

            if (IsCurrent())
                StartInteraction(InteractWithSceneObjectAsync(sceneObject, startedByPlayer: false));
        }

        public void Execute(PlayerInteractionRequest command)
        {
            if (IsApproachingSavingPoint)
                return;
            CancelPointerApproach();
            InteractWithFacingInteractable(command.PreferNearbySavingPoint);
        }

        private void InteractionPerformed(InputAction.CallbackContext _)
        {
            if (!_playerActorManager.IsPlayerActorControlEnabled() ||
                !_playerActorManager.IsPlayerInputEnabled())
            {
                return;
            }

            CancelPointerApproach();
            InteractWithFacingInteractable();
        }

        /// <summary>
        /// Interact with the nearby interactable object by the player actor facing direction.
        /// </summary>
        private void InteractWithFacingInteractable(bool preferNearbySavingPoint = false)
        {
            // Input can still arrive between a world reset and the next scene binding.
            if (_playerActorMovementController == null || _playerActorActionController == null ||
                _sceneManager.GetCurrentScene() == null)
                return;

            if (TryInspectActor())
                return;

            bool canJump = CanJumpFromCurrentTile();
#if PAL3A
            if (canJump)
            {
                StartInteraction(JumpAsync());
                return;
            }
#endif
            Vector3 actorFacingDirection = _playerActorMovementController.Transform.Forward;
            Vector3 actorCenterPosition = _playerActorActionController.GetRendererBounds().center;
            int currentLayerIndex = _playerActorMovementController.GetCurrentLayerIndex();

            // Turning away from a pickup on a ledge must still allow an immediate jump.
            float nearestInteractableFacingAngle = canJump ? 90f : 181f;
            IEnumerator interactionRoutine = null;

            bool investigating = false;
            foreach (int sceneObjectId in
                     _sceneManager.GetCurrentScene().GetAllActivatedSceneObjects())
            {
                SceneObject sceneObject = _sceneManager.GetCurrentScene().GetSceneObject(sceneObjectId);

#if PAL3
                // Some ledges (M20/3) are entirely covered by overlapping jump
                // triggers. Allow a visible pickup in reach before jumping.
                if (canJump && (sceneObject is not CollectableObject || sceneObject.ObjectInfo.Times == 0 ||
                    sceneObject.ObjectInfo.Parameters[1] == 1))
                    continue;
#endif
                // Match CanInvestigateFromPointer even when two floors overlap in world space.
                if (sceneObject.ObjectInfo.Type == SceneObjectType.VirtualInvestigationTrigger &&
                    sceneObject.ObjectInfo.LayerIndex != currentLayerIndex)
                    continue;

                var bounds = sceneObject is CollectableObject pickup ? pickup.GetInteractionBounds() : sceneObject.GetRendererBounds();
                Vector3 closestPoint = bounds.ClosestPoint(actorCenterPosition);
                float distanceToActor = Vector3.Distance(actorCenterPosition, closestPoint);
                // A pickup's mesh can be off-center (M20/3). Use the ground
                // positions for facing so a pickup beside the player cannot take a jump.
                Vector3 actorToObjectFacing = canJump
                    ? sceneObject.GetGameEntity().Transform.Position - _playerActorGameEntity.Transform.Position
                    : closestPoint - actorCenterPosition;
                float facingAngle = Vector2.Angle(
                    new Vector2(actorFacingDirection.x, actorFacingDirection.z),
                    new Vector2(actorToObjectFacing.x, actorToObjectFacing.z));

                if (sceneObject is SavingPointObject
#if PAL3A
                    or ThreePhaseSwitchObject { IsNativeThreePhase: true } or { UsesNativeChest: true }
#endif
                    || !sceneObject.IsDirectlyInteractable(distanceToActor))
                    continue;
#if PAL3
                if (!CanReachFieldObject(sceneObject, currentLayerIndex))
                    continue;
#elif PAL3A
                if (sceneObject is ElementSwitchObject wall && !wall.CanReachFrom(_playerActorGameEntity.Transform.Position))
                    continue;
                if (sceneObject is ClimbableObject ladder &&
                    !ladder.IsInInteractionRange(_playerActorGameEntity.Transform.Position, actorFacingDirection))
                    continue;
#endif
                if (facingAngle < nearestInteractableFacingAngle)
                {
                    investigating = sceneObject.ObjectInfo.Type == SceneObjectType.VirtualInvestigationTrigger;
                    nearestInteractableFacingAngle = facingAngle;
                    interactionRoutine = InteractWithSceneObjectAsync(sceneObject, startedByPlayer: true);
                }
            }

#if PAL3
            if (canJump)
            {
                StartInteraction(interactionRoutine ?? JumpAsync());
                return;
            }
#endif

            // A virtual investigation box (such as the bed in QN08) may
            // surround the player and win every angle comparison at zero.
            if (investigating && SelectNativeInteractionActor() is { } speaker)
            {
                var controller = speaker.Entity.GetComponent<ActorController>();
                // Nearby party members pass native selection even to the side.
                // Only the normal forward cone takes priority over an object.
                Vector3 toward = speaker.Entity.Transform.Position - _playerActorGameEntity.Transform.Position;
                toward.y = 0f;
                Vector3 forward = actorFacingDirection;
                forward.y = 0f;
                if (controller.GetActor().Info.Type != ActorType.CombatNpc && controller.HasInteractionScript &&
                    speaker.Entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex() == currentLayerIndex &&
                    Vector3.Dot(forward.normalized, toward.normalized) > .87f)
                {
                    InteractWithSelectedNativeActor(speaker);
                    return;
                }
            }

            if (TrySelectNativeSpaceSavingPoint(out SceneObject savingPoint))
            {
                var actor = SelectNativeInteractionActor();
                if (actor is { } selectedActor)
                {
                    InteractWithSelectedNativeActor(selectedActor);
                    return;
                }
                // Touch assistance must not replace an ordinary faced object or
                // one of PAL3A's native chest/switch targets with a save point.
                if (!preferNearbySavingPoint || savingPoint is not null and not SavingPointObject)
                {
                    if (savingPoint != null)
                        StartInteraction(InteractWithSceneObjectAsync(savingPoint, startedByPlayer: true));
                    return;
                }
            }

            foreach (KeyValuePair<int, IGameEntity> actorInfo in
                     _sceneManager.GetCurrentScene().GetAllActorGameEntities())
            {
                ActorController actorController = actorInfo.Value.GetComponent<ActorController>();
                ActorMovementController actorMovementController = actorInfo.Value.GetComponent<ActorMovementController>();

                if (actorMovementController.GetCurrentLayerIndex() != currentLayerIndex ||
                    actorInfo.Key == _playerActorManager.GetPlayerActorId() ||
                    !actorController.IsActive)
                    continue;

                Vector3 targetActorCenterPosition = actorController.GetInteractionCenter();
                float distance = Vector3.Distance(actorCenterPosition, targetActorCenterPosition);
                Vector3 actorToActorFacing = targetActorCenterPosition - actorCenterPosition;
                float facingAngle = Vector2.Angle(
                    new Vector2(actorFacingDirection.x, actorFacingDirection.z),
                    new Vector2(actorToActorFacing.x, actorToActorFacing.z));

                if (facingAngle >= nearestInteractableFacingAngle)
                    continue;

                // Extend the interaction key only on the customer side of
                // a counter, with the player actually facing the keeper.
                if (actorController.IsDirectlyInteractable(distance) ||
                    facingAngle < 30f && actorController.HasInteractionScript &&
                    CanTalkAcrossCounter(_sceneManager.GetCurrentScene(), currentLayerIndex, actorInfo.Value,
                        _playerActorGameEntity.Transform.Position))
                {
                    //Debug.DrawLine(actorCenterPosition, targetActorCenterPosition, Color.white, 1000);
                    nearestInteractableFacingAngle = facingAngle;
                    interactionRoutine = InteractWithActorAsync(actorInfo.Key, actorInfo.Value);
                }
            }

            // Keep a point already accepted by native Space selection. Only the
            // expanded touch range needs the additional visibility query.
            if (preferNearbySavingPoint && (savingPoint is SavingPointObject || TrySelectNearbyTouchSavingPoint(out savingPoint)))
            {
                Vector3 towardPoint = savingPoint.GetGameEntity().Transform.Position - _playerActorGameEntity.Transform.Position;
                float savingPointAngle = Vector2.Angle(new Vector2(actorFacingDirection.x, actorFacingDirection.z),
                    new Vector2(towardPoint.x, towardPoint.z));
                if (interactionRoutine == null || savingPointAngle < nearestInteractableFacingAngle)
                {
                    StartInteraction(InteractWithSceneObjectAsync(savingPoint, startedByPlayer: true));
                    return;
                }
            }
            if (interactionRoutine != null)
            {
                StartInteraction(interactionRoutine);
            }
        }

#if PAL3
        internal bool CanReachFieldObject(SceneObject target, int layer)
        {
            Vector3 player = _playerActorGameEntity.Transform.Position;
            if (target.Patch.CanReach(target, player, layer) is bool reachable)
                return reachable;

            if (target is not CollectableObject || target.ObjectInfo.Parameters[1] == 1)
                return true;

            GameScene scene = _sceneManager.GetCurrentScene();
            Vector3 position = target.GetGameEntity().Transform.Position;
            return scene.GetTilemap().GetStaticObjectLayer(position, target.ObjectInfo.LayerIndex) == layer &&
                HasFieldInteractionFloor(scene, player, target, layer);
        }

        private static bool HasFieldInteractionFloor(GameScene scene, Vector3 player, SceneObject target, int layer)
        {
            if (scene.GetSceneInfo().SceneType != SceneType.Maze)
                return true;

            Tilemap map = scene.GetTilemap();
            var from = map.GetTilePosition(player, layer);
            Vector3 position = target.GetGameEntity().Transform.Position;
            var to = target.Patch.ApproachTile(target.ObjectInfo.Id, map.GetTilePosition(position, layer));

            // Preserve standing platforms and items placed on scenery.
            // A pickup can lie on the wall margin even when the actor cannot stand there.
            if (!map.TryGetTile(from, layer, out var start) || !start.HasGround() ||
                !map.TryGetTile(to, layer, out var end) || !end.HasGround())
                return true;

            bool CanGo(int x, int y) => map.TryGetTile(new Vector2Int(x, y), layer, out var tile) && tile.HasGround();

            if (SavingPointInteractionRules.IsStraightLineClear(from, to, CanGo))
                return true;

            // At a grid tie the reverse trace samples the other edge of the
            // same line. Keep the forward check for distant saving point approaches.
            bool allowReverse = target is CollectableObject ||
                (target is SavingPointObject && SavingPointInteractionRules.IsWithinFinalDistance(player, position));
            return allowReverse && SavingPointInteractionRules.IsStraightLineClear(to, from, CanGo);
        }
#endif

        private readonly List<SavingPointInteractionRules.SpaceCandidate> _nativeSpaceCandidates = new();

        private bool TrySelectNativeSpaceSavingPoint(out SceneObject selected)
        {
            selected = null;
            GameScene scene = _sceneManager.GetCurrentScene();
            var sceneInfo = scene.GetSceneInfo();
            var authored = _resourceProvider.GetGameResourceFile<Core.DataReader.Scn.ScnFile>(
                FileConstants.GetScnFileVirtualPath(sceneInfo.CityName, sceneInfo.SceneName)).ObjectInfos;
            _nativeSpaceCandidates.Clear();
            foreach (var info in authored)
            {
                SceneObject current = scene.GetSceneObject(info.Id);
                IGameEntity entity = current?.GetGameEntity();
                bool active = current != null && current.IsActivated && !entity.IsNullOrDisposed();
                var candidate = current?.ObjectInfo ?? info;
                if (active && current is SavingPointObject savingPoint)
                {
                    candidate.LayerIndex = (byte)savingPoint.GetInteractionLayer(scene);
#if PAL3A
                    // M01/2 has two points on the same NAV layer but on different terraces.
                    // A point far below cannot be approached and must not overwrite lastDistance.
                    if (candidate.LayerIndex == _playerActorMovementController.GetCurrentLayerIndex())
                    {
                        var owners = ServiceLocator.Instance.Get<GameSystems.Minimap.MinimapManager>().GetInteractionObjectMap(scene);
                        if (owners != null && !IsSavingPointHeightReachable(owners.GetGroundHeight(candidate.LayerIndex,
                            entity.Transform.Position), _playerActorGameEntity.Transform.Position.y))
                            active = false;
                    }
#endif
                }
                _nativeSpaceCandidates.Add(new SavingPointInteractionRules.SpaceCandidate(candidate,
                    active, active ? entity.Transform.Position : Vector3.zero));
            }
            var selection = SavingPointInteractionRules.FindNativeSpaceCandidate(_nativeSpaceCandidates,
                _playerActorGameEntity.Transform.Position, _playerActorGameEntity.Transform.Forward,
                _playerActorMovementController.GetCurrentLayerIndex());
            if (selection.Index < 0)
                return false;
            var selectedInfo = _nativeSpaceCandidates[selection.Index].Info;
            var target = scene.GetSceneObject(selectedInfo.Id);
#if PAL3A
            // M04/2 and M05/1 have distant objects after nearby chests and
            // save points. Only three-phase switches keep the original gate.
            if (target is { UsesNativeChest: true })
            {
                if (target is ChestObject
                    ? target.CanInteractNativeChest41FromSpace(scene, _playerActorGameEntity, selection.NearestSquared)
                    : target.PassesNativeChestSpaceRange(selection.NearestSquared))
                    selected = target;
                return true;
            }
            if (target is ThreePhaseSwitchObject { IsNativeThreePhase: true } nativeSwitch)
            {
                if (nativeSwitch.PassesNativeSpaceRange(selection.LastSquared))
                    selected = nativeSwitch;
                return true;
            }
#endif
            if (selectedInfo.Type != SceneObjectType.SavingPoint)
                return false;
#if PAL3
            if (target is SavingPointObject point &&
                !HasFieldInteractionFloor(scene, _playerActorGameEntity.Transform.Position, point, point.GetInteractionLayer(scene)))
                return false;
            float distanceSquared = selection.LastSquared;
#elif PAL3A
            float distanceSquared = selection.NearestSquared;
#endif
            if (SavingPointInteractionRules.PassesSavingPointSpaceRange(distanceSquared))
                selected = target as SavingPointObject;
            return true;
        }

        private IEnumerator InteractWithSceneObjectAsync(SceneObject sceneObject, bool startedByPlayer)
        {
            Guid correlationId = Guid.NewGuid();
            GameScene sourceScene = _sceneManager.GetCurrentScene();
            IEnumerator interaction = sceneObject.InteractAsync(new InteractionContext
            {
                CorrelationId = correlationId,
                InitObjectId = sceneObject.ObjectInfo.Id,
                PlayerActorGameEntity = _playerActorGameEntity,
                CurrentScene = sourceScene,
                StartedByPlayer = startedByPlayer,
            });

            if (!sceneObject.ShouldGoToCutsceneWhenInteractionStarted())
            {
                yield return interaction;
                yield break;
            }

            int generation = _interactionGeneration;
            bool completed = false;
            GameScene loadedScene = null;
            void TrackSceneLoad(bool loaded) => loadedScene = loaded ? _sceneManager.GetCurrentScene() : null;

            _gameStateManager.TryGoToState(GameState.Cutscene);
            _gameStateManager.AddGamePlayStateLocker(correlationId);
            _sceneManager.SceneLoadFinished += TrackSceneLoad;
            try
            {
                yield return interaction;
                completed = true;
            }
            finally
            {
                _sceneManager.SceneLoadFinished -= TrackSceneLoad;
                _gameStateManager.RemoveGamePlayStateLocker(correlationId);

                // The battle transition may have waited on this locker when the destination finished loading.
                if (completed || (generation == _interactionGeneration && loadedScene != null &&
                    !ReferenceEquals(loadedScene, sourceScene) && ReferenceEquals(loadedScene, _sceneManager.GetCurrentScene()) &&
                    _gameStateManager.GetCurrentState() == GameState.Cutscene && _playerActorManager.IsPlayerInputEnabled()))
                {
                    _gameStateManager.TryGoToState(GameState.Gameplay);
                }
            }
        }

        // An inspection is scripted in place. It may be shared by multiple
        // actors, so use the same resolution for facing, hover and click.
        private (int Id, IGameEntity Entity)? InspectionTarget(int? pointedActor)
        {
            var scene = _sceneManager.GetCurrentScene();
            if (_playerActorMovementController == null ||
                scene?.Patch.Inspect(scene, _playerActorMovementController, pointedActor) is not int target)
                return null;

            var entity = scene.GetActorGameEntity(target);
            return entity.IsNullOrDisposed() ? null : (target, entity);
        }

        private bool TryInspectActor(int? pointedActor = null)
        {
            if (InspectionTarget(pointedActor) is not { } target)
                return false;

            StartInteraction(InteractWithActorAsync(target.Id, target.Entity));
            return true;
        }

        private IEnumerator InteractWithActorAsync(int actorId, IGameEntity actorGameEntity)
        {
            Pal3.Instance.Execute(new GameStateChangeRequest(GameState.Cutscene));
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));

            GameActor targetActor = _sceneManager.GetCurrentScene().GetActor(actorId);
            Quaternion rotationBeforeInteraction = actorGameEntity.Transform.Rotation;

            ActorController actorController = actorGameEntity.GetComponent<ActorController>();
            ActorMovementController movementController = actorGameEntity.GetComponent<ActorMovementController>();
            ActorActionController actionController = actorGameEntity.GetComponent<ActorActionController>();
            ActorBehaviourType behaviourBeforeInteraction = actorController?.GetCurrentBehaviour() ?? targetActor.Info.InitBehaviour;
#if PAL3A
            if (targetActor.Info.Type != ActorType.CombatNpc && behaviourBeforeInteraction != ActorBehaviourType.Seek)
                ActorInteractionStarted?.Invoke();
#endif
            string actionBeforeInteraction = actionController?.GetCurrentAction();
            bool restoreLoopingAction = actionController?.CurrentActionLoopCount == -1;

            bool canTurn = targetActor.TurnsForInteraction;
            // Pause current path follow movement of the interacting actor
            bool pausedMovement = canTurn && actorController != null &&
                movementController != null &&
                actorController.GetCurrentBehaviour() == ActorBehaviourType.PathFollow;
            if (pausedMovement)
            {
                movementController.PauseMovement();
            }

            // Look at the target actor
            Pal3.Instance.Execute(new ActorLookAtActorCommand(_playerActor.Id, targetActor.Id));

            bool shouldResetFacingAfterInteraction = false;

            bool keepScenePose = behaviourBeforeInteraction == ActorBehaviourType.Hold;
#if PAL3
            // Q12/1002 ends the original pose, then scripts the same seated loop again.
            // Preserve that loop during dialogue without changing how subsequent actions end.
            if (behaviourBeforeInteraction == ActorBehaviourType.None &&
                targetActor.Info.InitBehaviour == ActorBehaviourType.Hold && targetActor.Info.LoopAction != 0 &&
                restoreLoopingAction && actionController.IsPerformingScriptAction &&
                string.Equals(actionBeforeInteraction, targetActor.Info.InitAction, StringComparison.OrdinalIgnoreCase))
            {
                keepScenePose = true;
            }
#endif
            if (canTurn && !keepScenePose)
            {
                actionController?.PerformAction(targetActor.GetIdleAction());
                Pal3.Instance.Execute(new ActorLookAtActorCommand(targetActor.Id, _playerActor.Id));
                shouldResetFacingAfterInteraction = true;
            }

            // Q07/N02 replaces Gao Yong's paused pose with a scripted idle loop.
            // Only the original paused animation should play once on interaction.
            if (canTurn && behaviourBeforeInteraction == ActorBehaviourType.Hold &&
                targetActor.Info.LoopAction == 0 && !actionController.IsPerformingScriptAction)
            {
                actionController.PerformAction(actionController.GetCurrentAction(), false, 1);
            }

            uint scriptId = targetActor.GetScriptId();
#if PAL3A
            using (var completion = ServiceLocator.Instance.Get<ScriptManager>().StartRegisteredInteractionScript(scriptId))
#elif PAL3
            using (var completion = ServiceLocator.Instance.Get<ScriptManager>().StartInteractionScript(scriptId))
#endif
            {
                if (completion != null)
                    yield return completion;
                if (completion is { IsCanceled: true } || actorGameEntity.IsNullOrDisposed())
                    yield break;
            }

            // Resume current path follow movement of the interacting actor
            if (pausedMovement)
            {
                movementController.ResumeMovement();
            }

            // Reset facing rotation of the interacting actor if needed
            if (shouldResetFacingAfterInteraction && targetActor.IsActive && targetActor.NoTurn == 0 &&
                !actorGameEntity.IsNullOrDisposed() && actorController?.GetCurrentBehaviour() != ActorBehaviourType.Hold)
            {
                actorGameEntity.Transform.Rotation = rotationBeforeInteraction;
                // Finite/hold actions were interrupted by dialogue; replaying them
                // with the default loop count would turn them into endless loops.
                if (restoreLoopingAction && !string.IsNullOrEmpty(actionBeforeInteraction))
                {
                    actionController?.PerformAction(actionBeforeInteraction);
                }
            }
        }
    }
}
