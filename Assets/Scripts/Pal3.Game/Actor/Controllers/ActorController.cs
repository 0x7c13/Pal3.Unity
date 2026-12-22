// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Actor.Controllers
{
    using System;
    using System.Collections;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Navigation;
    using Engine.Services;
    using Input;
    using GamePlay;
    using Script;
    using Script.Waiter;
    using State;

    using Quaternion = UnityEngine.Quaternion;
    using Vector3 = UnityEngine.Vector3;

    public sealed class ActorController : GameEntityScript,
        ICommandExecutor<ActorSetFacingCommand>,
        ICommandExecutor<ActorSetFacingDirectionCommand>,
        ICommandExecutor<ActorRotateFacingCommand>,
        ICommandExecutor<ActorRotateFacingDirectionCommand>,
        #if PAL3A
        ICommandExecutor<ActorSetNoTurnCommand>,
        #endif
        ICommandExecutor<ActorStopActionCommand>,
        ICommandExecutor<ActorStopActionAndStandCommand>,
        ICommandExecutor<ActorSetScriptCommand>,
        ICommandExecutor<ActorSetYPositionCommand>,
        ICommandExecutor<ActorChangeScaleCommand>
    {
        private GameActor _actor;
        private ActorController _deferredEncounterPlayer;
        private ActorActionController _actionController;
        private ActorMovementController _movementController;
        private PlayerInputActions _inputActions;
        private ActorScaleAnimation _scale;
        private UnityEngine.Coroutine _scaleRoutine;

        public bool IsActive
        {
            get => _actor.IsActive;
            set
            {
                if (value) Activate();
                else DeActivate();

                _actor.IsActive = value;
            }
        }

        private ActorBehaviourType _currentBehaviour;

        protected override void OnEnableGameEntity()
        {
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
            ResumeScaleAnimation();
        }

        protected override void OnDisableGameEntity()
        {
            _deferredEncounterPlayer = null;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            if (_scaleRoutine != null)
            {
                StopCoroutine(_scaleRoutine);
                _scaleRoutine = null;
            }
        }

        public void Init(GameActor actor,
            ActorActionController actionController,
            ActorMovementController movementController)
        {
            _actor = actor;
            _currentBehaviour = actor.Info.InitBehaviour;
            _actionController = actionController;
            _movementController = movementController;

            // Init facing direction
#if PAL3A
            var retainedHeading = GamePlay.NativeMainActorPoseState.Process.Read(_actor.Id).NativeYawDegrees;
            Transform.Rotation = Quaternion.Euler(0, -(retainedHeading ?? _actor.Info.FacingDirection), 0);
            if (!retainedHeading.HasValue)
                GamePlay.NativeMainActorPoseState.Process.SetNativeYaw(_actor.Id, _actor.Info.FacingDirection, compatible: true);
#elif PAL3
            Transform.Rotation = Quaternion.Euler(0, -_actor.Info.FacingDirection, 0);
#endif

            // Activate if InitActive == 1
            if (_actor.Info.InitActive == 1) IsActive = true;
        }

        public void Execute(ActorStopActionCommand command)
        {
            if (_actor.Id != command.ActorId)
                return;
            _actionController.ClearPendingPose();
            ReleaseScenePose();
        }

        public void Execute(ActorStopActionAndStandCommand command)
        {
            if (_actor.Id == command.ActorId)
                ReleaseScenePose();
        }

        internal void ReleaseScenePose()
        {
            // RoleEndAction (Q01/N07A) and RoleStop (Q02/XN01) can both
            // release a pose before the actor has a renderer.
            if (_currentBehaviour != ActorBehaviourType.Hold)
                return;

            _currentBehaviour = ActorBehaviourType.None;
            _actionController.DefaultAutoStand = true;
        }

        public ActorBehaviourType GetCurrentBehaviour()
        {
            return _currentBehaviour;
        }

        #if PAL3A
        public void Execute(ActorSetNoTurnCommand command)
        {
            if (_actor.Id == command.ActorId) _actor.SetNoTurn(command.NoTurn);
        }
        #endif

        internal Vector3 GetInteractionCenter()
        {
            Vector3 center = _actionController.GetRendererBounds().center;
#if PAL3
            // Q10's spear guard includes the upright spear in his bounds.
            // The mesh center alone is higher than the entire talk range.
            if (_actor.Name == "285" && _actor.Info.Type == ActorType.StoryNpc)
                center.y = Transform.Position.y + 2f;
#endif
            return center;
        }

        internal bool HasInteractionScript => ServiceLocator.Instance.Get<ScriptManager>().HasInteractionScript(_actor.GetScriptId());

        public bool IsDirectlyInteractable(float distance) =>
            distance <= _actor.GetInteractionMaxDistance() && HasInteractionScript;

        public GameActor GetActor()
        {
            return _actor;
        }

        private void Activate()
        {
            #if PAL3A
            // Reset NanGongHuang actor name
            if (_actor.Id == (int)PlayerActorId.NanGongHuang &&
                !string.Equals(_actor.Name, ActorConstants.NanGongHuangHumanModeActorName))
            {
                _actor.ChangeName(ActorConstants.NanGongHuangHumanModeActorName);
            }
            #endif

            if (!_actor.IsActive && _actionController.TryRestorePendingPose())
                return;

            if (_actor.Info.Type == ActorType.MainActor)
            {
                if (string.IsNullOrEmpty(_actionController.GetCurrentAction()))
                {
                    _actionController.PerformAction(_actor.GetIdleAction());
                }
                return;
            }

            // Perform init action
            if (!_actor.IsActive)
            {
                if (_currentBehaviour == ActorBehaviourType.Hold)
                {
                    _actionController.PerformAction(_actor.GetInitAction());
                    if (_actor.Info.LoopAction == 0)
                    {
                        _actionController.PauseAnimation(); // Hold at the first frame
                    }
                }
                else
                {
                    _actionController.PerformAction(_actor.GetIdleAction());
                }
            }
            else if (_actor.FieldMonsterId != 0 && _actor.HasFixedPatrol)
            {
                // Repeated activation must not take movement back from the AI.
                // A save restore can still restart a patrol after CancelMovement.
                if (!_movementController.IsMovementOnHold && _actionController.CanFieldMonsterControlAction() &&
                    ServiceLocator.GetExisting<PlayerGamePlayManager>()?.HasPendingMonsterReturn(_actor.Id) != true)
                    ResumeAuthoredPatrol();
                return;
            }

            StartAuthoredPatrol();
        }

        internal void ResumeAuthoredPatrol()
        {
            if (_actor.IsActive && !_movementController.IsMovementInProgress() && !_movementController.IsWaitingToResumePath &&
                !_movementController.HasScriptedMovement)
                StartAuthoredPatrol();
        }

        private void StartAuthoredPatrol()
        {
            // A stationary guard can still have authored waypoints. Starting
            // a zero-speed walk would leave the movement task alive forever.
            if (_currentBehaviour == ActorBehaviourType.PathFollow &&
                !_movementController.MonsterReturnPortal.HasValue && _actor.PatrolSpeed != 0f && _actor.Info.Path.NumberOfWaypoints > 0)
            {
                _movementController.StartAuthoredPatrol();
            }
        }

        private void DeActivate()
        {
            if (_actor.FieldMonsterId != 0)
            {
                _deferredEncounterPlayer = null;
                // A script can reactivate this monster before the next field update.
                ServiceLocator.GetExisting<PlayerGamePlayManager>()?.ForgetFieldMonster(_actor.Id);
                _movementController.FieldVelocity = Vector3.zero;
            }
            _actionController.DeActivate(preserveScriptLoop: _actor.Info.Type == ActorType.StoryNpc &&
                _currentBehaviour is ActorBehaviourType.None or ActorBehaviourType.Hold);
        }

        protected override void OnCollisionEnterGameEntity(IGameEntity otherGameEntity)
        {
            if (_actor.FieldMonsterId != 0 && otherGameEntity.GetComponent<ActorController>() is { } other &&
                ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId() == other.GetActor().Id)
                TryStartContactEncounter(other);
        }

        private void TryStartContactEncounter(ActorController player)
        {
            // Script command 204 can restore the player's dynamic body before input
            // resumes. Role::UpdateMonster tests for combat again on the next scene update.
            GameState state = ServiceLocator.Instance.Get<GameStateManager>().GetCurrentState();
            if (state != GameState.Gameplay)
            {
                // Do not queue a second encounter against an active battle.
                _deferredEncounterPlayer = state == GameState.Combat ? null : player;
                return;
            }
#if PAL3A
            if (!player._movementController.CanEncounterAt(Transform.Position))
            {
                _deferredEncounterPlayer = player;
                return;
            }
#endif
            // Role::UpdateMonster checks foot height. The tall collision capsules
            // can touch across a ledge before the player reaches the same level.
            if (MathF.Abs(Transform.Position.y - player.Transform.Position.y) >= 2f * ActorConstants.RoleRadius.ToUnityDistance())
            {
                _deferredEncounterPlayer = player;
                return;
            }

            _deferredEncounterPlayer = null;
            Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(_actor.Id, player.GetActor().Id));
        }

        private void OnCollisionStay(UnityEngine.Collision collision)
        {
            // Only retry deferred contacts, never a dispatched encounter.
            var player = _deferredEncounterPlayer;
            if (player != null && collision.gameObject == player.gameObject &&
                ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId() == player.GetActor().Id)
                TryStartContactEncounter(player);
        }

        protected override void OnCollisionExitGameEntity(IGameEntity other)
        {
            if (_deferredEncounterPlayer != null && ReferenceEquals(other.NativeObject, _deferredEncounterPlayer.gameObject))
                _deferredEncounterPlayer = null;
        }

        internal void BindScale(ActorScaleAnimation scale)
        {
            _scale = scale;
            ApplyScale();
            ResumeScaleAnimation();
        }

        private void ResumeScaleAnimation()
        {
            if (_scale is { IsRunning: true } && _scaleRoutine == null)
                _scaleRoutine = StartCoroutine(AnimateScaleAsync());
        }

        private IEnumerator AnimateScaleAsync()
        {
            while (_scale.IsRunning)
            {
                yield return null;
                _scale.Advance(GameTimeProvider.Instance.DeltaTime);
                ApplyScale();
            }
            _scaleRoutine = null;
        }

        private void ApplyScale()
        {
            float scale = _scale.Current;
            Transform.LocalScale = new Vector3(scale, scale, scale);
        }

        public void Execute(ActorSetFacingCommand command)
        {
            if (_actor.Id != command.ActorId) return;
            Transform.Rotation = Quaternion.Euler(0, command.Degrees, 0);
#if PAL3A
            GamePlay.NativeMainActorPoseState.Process.SetNativeYaw(_actor.Id, -command.Degrees, compatible: true);
#endif
        }

        public void Execute(ActorRotateFacingCommand command)
        {
            if (_actor.Id != command.ActorId) return;
            #if PAL3
            float currentYAngles = Transform.EulerAngles.y;
            Transform.Rotation = Quaternion.Euler(0, currentYAngles - command.Degrees, 0);
            #elif PAL3A
            Transform.Rotation = Quaternion.Euler(0, - command.Degrees, 0);
            GamePlay.NativeMainActorPoseState.Process.SetNativeYaw(_actor.Id, command.Degrees);
            #endif
        }

        public void Execute(ActorSetFacingDirectionCommand command)
        {
            if (_actor.Id != command.ActorId) return;

            if (command.Direction is >= 0 and < 8)
            {
                Transform.Rotation = Quaternion.Euler(0, -command.Direction * 45, 0);
#if PAL3A
                GamePlay.NativeMainActorPoseState.Process.SetNativeYaw(_actor.Id, command.Direction * 45f);
#endif
            }
            else
            {
                // Note: in the original game scripts, this command is sometimes misused to set the facing direction.
                // Instead of calling ActorRotateFacingCommand, there are places where the script calls
                // ActorSetFacingDirectionCommand. In this case, the direction parameter is actually the degrees
                // to rotate. Thus we need to handle this case here.
                int degrees = command.Direction;
                Execute(new ActorRotateFacingCommand(command.ActorId, degrees));
            }
        }

        public void Execute(ActorRotateFacingDirectionCommand command)
        {
            if (_actor.Id != command.ActorId) return;

            if (command.Direction is >= 0 and < 8)
            {
                Transform.Rotation = Quaternion.Euler(0, -command.Direction * 45, 0);
#if PAL3A
                GamePlay.NativeMainActorPoseState.Process.SetNativeYaw(_actor.Id, command.Direction * 45f);
#endif
            }
            else
            {
                // Note: in the original game scripts, this command is sometimes misused to set the facing direction.
                // Instead of calling ActorRotateFacingCommand, there are places where the script calls
                // ActorRotateFacingDirectionCommand. In this case, the direction parameter is actually the degrees
                // to rotate. Thus we need to handle this case here.
                int degrees = command.Direction;
                Execute(new ActorRotateFacingCommand(command.ActorId, degrees));
            }
        }

        public void Execute(ActorSetScriptCommand command)
        {
            if (command.ActorId != _actor.Id) return;
            if (_actor.GetScriptId() != (uint)command.ScriptId)
            {
                _actor.ChangeScriptId((uint)command.ScriptId);
            }
        }

        public void Execute(ActorChangeScaleCommand command)
        {
            if (command.ActorId != _actor.Id || !float.IsFinite(command.Scale))
                return;

            _scale ??= new ActorScaleAnimation(Transform.LocalScale.x);
            _scale.ChangeTo(command.Scale);
            ResumeScaleAnimation();
        }

        public void Execute(ActorSetYPositionCommand command)
        {
            if (command.ActorId != _actor.Id) return;
#if PAL3A
            GamePlay.NativeMainActorPoseState.Process.SetLogicalY(_actor.Id, command.GameBoxYPosition);
#endif
            Vector3 oldPosition = Transform.Position;
            Transform.Position = new Vector3(oldPosition.x,
                command.GameBoxYPosition.ToUnityYPosition(),
                oldPosition.z);
        }
    }
}