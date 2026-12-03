// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Command;
    using Command.Extensions;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using State;

    using Color = Core.Primitives.Color;
    using Quaternion = UnityEngine.Quaternion;

    [ScnSceneObject(SceneObjectType.ThreePhaseSwitch)]
    public sealed partial class ThreePhaseSwitchObject : NativeThreePhaseObject,
        ICommandExecutor<ThreePhaseSwitchStateChangedNotification>
    {
        private const float MAX_INTERACTION_DISTANCE = 3f;
        private const float SWITCH_ANIMATION_DURATION = 2f;
        private const float SWITCH_ROTAION_ANGLE = 30f;

        private SceneObjectMeshCollider _meshCollider;

        // State is either -1, 0 or 1 (0 is the default state)
        // -1 means the switch is in the left position
        // 1 means the switch is in the right position
        private int _previousState;
        private int _currentState;

        private int RotationDirection => ObjectInfo.Parameters[3] < 0 ? -1 : 1;

        public ThreePhaseSwitchObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _currentState = objectInfo.Parameters[1];
        }

        internal void RestorePhase(SceneObjectStateOverride state)
        {
            _previousState = state?.ThreePhaseSwitchPreviousState ?? 0;
            _currentState = state?.ThreePhaseSwitchCurrentState ?? ObjectInfo.Parameters[1];
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            if (IsNativeThreePhase)
                return IsActivated && ObjectInfo.Times != 0 && NativeInteractionState == 0;
            return IsActivated &&
                   distance < MAX_INTERACTION_DISTANCE &&
                   ObjectInfo is {Times: > 0};
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => !IsNativeThreePhase;

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            if (IsNativeThreePhase)
                return sceneObjectGameEntity;

            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();

            sceneObjectGameEntity.Transform.Rotation *=
                Quaternion.Euler(0, 0, SWITCH_ROTAION_ANGLE * -_currentState * RotationDirection);

            CommandExecutorRegistry<ICommand>.Instance.Register(this);

            return sceneObjectGameEntity;
        }

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (IsNativeThreePhase)
            {
                EnqueueNativeThreePhaseInteraction(ctx);
                yield break;
            }
            if (ctx.StartedByPlayer && ctx.InitObjectId == ObjectInfo.Id)
            {
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
                Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
                Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                        ActorConstants.ActionToNameMap[ActorActionType.Check], 1));

                int nextState = _currentState switch
                {
                    1 or -1 => 0,
                    0 when _previousState == 1 => -1,
                    0 when _previousState is -1 or 0 => 1,
                    _ => _currentState
                };

                _previousState = _currentState;
                _currentState = nextState;

                // Notify other three phase switches as well as three phase bridges
                Pal3.Instance.Execute(new ThreePhaseSwitchStateChangedNotification(
                    ObjectInfo.Id, _previousState, _currentState, ObjectInfo.Parameters[1] == 1));

                PlaySfxIfAny();
            }

            ITransform objectTransform = GetGameEntity().Transform;
            Quaternion rotation = objectTransform.Rotation;
            int phaseChange = _currentState - _previousState;
            Quaternion targetRotation = rotation * Quaternion.Euler(0, 0, SWITCH_ROTAION_ANGLE * -phaseChange * RotationDirection);

            yield return objectTransform.RotateAsync(targetRotation, SWITCH_ANIMATION_DURATION, AnimationCurveType.Sine);

            // Save my state
            Pal3.Instance.Execute(new SceneSaveGlobalThreePhaseSwitchStateCommand(
                SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, _previousState, _currentState));
        }

        public void Execute(ThreePhaseSwitchStateChangedNotification notification)
        {
            if (IsNativeThreePhase)
                return;
            if (notification.ObjectId == ObjectInfo.Id) return; // Ignore self

            if (_previousState != notification.PreviousState ||
                _currentState != notification.CurrentState)
            {
                // Sync state
                _previousState = notification.PreviousState;
                _currentState = notification.CurrentState;
                RequestForInteraction();
            }
        }

        public override void Deactivate()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

            base.Deactivate();
        }
    }
}

#endif
