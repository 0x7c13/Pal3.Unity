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
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using State;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.ThreePhaseBridge)]
    public sealed partial class ThreePhaseBridgeObject : NativeThreePhaseObject,
        ICommandExecutor<ThreePhaseSwitchStateChangedNotification>
    {
        private const float BRIDGE_ANIMATION_DURATION = 2f;
        private const float BRIDGE_MOVEMENT_DISTANCE = 74.6f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;

        private StandingPlatformController _standingPlatformController;

        private bool _isMovingAlongYAxis;
        private bool _hasSettledPosition;
        private int? _targetPhase;
        private GameBoxVector3 _motionOrigin;

        public ThreePhaseBridgeObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _motionOrigin = objectInfo.GameBoxPosition;

            // Three-phase bridges in scene M13-3 and M13-4 are moving along Y axis
            if (sceneInfo.Is("m13", "3") ||
                sceneInfo.Is("m13", "4"))
            {
                _isMovingAlongYAxis = true;
            }
        }

        internal void RestoreMotionState(GameBoxVector3 authoredPosition, SceneObjectStateOverride state)
        {
            _motionOrigin = state?.ThreePhaseBridgeMotionOrigin ?? authoredPosition;
            _hasSettledPosition = state?.GameBoxPosition != null;
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            if (IsNativeThreePhase)
            {
                ActivateNativeThreePhaseStanding(sceneObjectGameEntity);
                return sceneObjectGameEntity;
            }

            Bounds bounds = GetMeshBounds();

            // Parameters[5] == 1 means not walkable
            if (ObjectInfo.Parameters[5] == 0)
            {
                _standingPlatformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
                _standingPlatformController.Init(bounds, ObjectInfo.LayerIndex);
            }

            if (!_hasSettledPosition && _isMovingAlongYAxis)
            {
                sceneObjectGameEntity.Transform.Position +=
                    sceneObjectGameEntity.Transform.Up * -BRIDGE_MOVEMENT_DISTANCE;
            }

            CommandExecutorRegistry<ICommand>.Instance.Register(this);

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => !IsNativeThreePhase;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (IsNativeThreePhase)
                yield break;
            ITransform transform = GetGameEntity().Transform;

            Vector3 movingDirection = _isMovingAlongYAxis ? transform.Up : transform.Right;
            Vector3 finalPosition = transform.Position - movingDirection * BRIDGE_MOVEMENT_DISTANCE;
            if (_targetPhase is { } phase)
            {
                _targetPhase = null;
                int axis = _isMovingAlongYAxis ? 1 : 0;
                finalPosition = transform.Position;
                finalPosition[axis] = _motionOrigin.ToUnityPosition()[axis] - phase * BRIDGE_MOVEMENT_DISTANCE;
            }

            yield return transform.MoveAsync(finalPosition,
                BRIDGE_ANIMATION_DURATION,
                AnimationCurveType.Sine);

            _hasSettledPosition = true;
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxPosition = transform.Position.ToGameBoxPosition();
            ObjectInfo = updatedInfo;
            SaveCurrentPosition();
        }

        public void Execute(ThreePhaseSwitchStateChangedNotification notification)
        {
            if (IsNativeThreePhase)
                return;
            _isMovingAlongYAxis = notification.IsBridgeMovingAlongYAxis;
            _targetPhase = notification.CurrentState;
            RequestForInteraction();
        }

        public override void Deactivate()
        {
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);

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
