// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Primitives;
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Minimap;
    using State;
    using Vector3 = UnityEngine.Vector3;

    public sealed partial class RoadElevatorOrBlockerObject
    {
        private readonly NativeRoadActionTimeline _nativeActions = new();
        private bool _nativeStateKnown = true;
        private bool _nativeCompleted;
        private bool _nativeModelCreated;
        private bool _motionInitialized;
        private bool _animationInitialized;
        private Vector3 _motionOrigin;
        private float _velocity;
        private float _initialVelocity;
        private float _acceleration;
        private float _distance;
        private int _flipCango;
        private float _objectDelta;
        private bool _ownsPoseObservation;
        private GameScene _actionScene;
        private InteractionContext _nativeContext;

        internal int InteractionState
        {
            get; private set;
        }

        internal bool RuntimeNonBlocking => ObjectInfo.IsNonBlocking != 0;

        internal bool NativeRoadCompleted => _nativeCompleted;

        internal bool HasNativeRoadActions => _nativeActions.HasPendingActions;

        internal float NativeRoadClock => _nativeActions.Clock;

        internal float NativeRoadVelocity => _velocity;

        internal float? NativeMotionStartedAt => _nativeActions.MotionStartedAt;

        internal float? NativeLinkedStartedAt => _nativeActions.LinkedStartedAt;

        // Mirrors the native object's +60 scale. No new script/UI setting is
        // introduced; ordinary created objects retain its native default1.
        internal float NativeActionTimeScale { get; set; } = 1f;

        internal bool HasNativeRoadState => _nativeStateKnown;

        internal void RestoreNativeRoadState(SceneObjectStateOverride saved)
        {
            _nativeStateKnown = saved?.HasNativeRoadState == true;
            if (_nativeStateKnown && saved.IsActivated is { } active)
            {
                var updatedInfo = ObjectInfo;
                updatedInfo.InitActive = active ? (byte)1 : (byte)0;
                ObjectInfo = updatedInfo;
            }
            InteractionCount = saved?.RoadMechanismInteractionCount ?? 0;
            InteractionState = _nativeStateKnown ? saved.RoadInteractionState.Value : 0;
            ScriptMovementSpecialState = _nativeStateKnown ? saved.ScriptMovementSpecialState.Value : (byte)0;
            _nativeCompleted = _nativeStateKnown && saved.InteractionAnimationCompleted.Value;
            if (_nativeStateKnown)
            {
                var updatedInfo2 = ObjectInfo;
                updatedInfo2.IsNonBlocking = saved.RoadNonBlocking.Value ? (byte)1 : (byte)0;
                ObjectInfo = updatedInfo2;
            }
            UpdateNativeRoadCollisions();
        }

        internal void PrepareNativeRoad(Data.GameResourceProvider resources)
        {
            PrepareNativeAnimation(resources);
            if (_nativeModelCreated)
                return;
            _nativeModelCreated = true;
            if (_nativeStateKnown && ModelType == SceneObjectModelType.CvdModel)
                ResetNativeAnimation(completedPose: false);
        }

        internal void PersistNativeRoadAnimationState()
        {
            if (ModelType != SceneObjectModelType.CvdModel)
                return;
            if (!_nativeStateKnown)
            {
                var updatedInfo = ObjectInfo;
                updatedInfo.GameBoxPosition = ScriptMovementPosition.ToGameBoxPosition();
                ObjectInfo = updatedInfo;
                _nativeStateKnown = true;
                UpdateNativeRoadCollisions();
            }
            PersistNativeRoadState();
        }

        internal void PersistNativeRoadState()
        {
            if (!_nativeStateKnown)
                return;
            var states = ServiceLocator.Instance.GetAllRegisteredServices().OfType<SceneStateManager>().FirstOrDefault();
            states?.SetNativeRoadState(SceneInfo, ObjectInfo.Id, InteractionCount, InteractionState,
                ScriptMovementSpecialState, _nativeCompleted, RuntimeNonBlocking, ObjectInfo.GameBoxPosition);
        }

        internal void ReplayNativeRoadRestore(GameScene scene, MinimapManager ownership, SceneObjectStateOverride saved)
        {
            CancelNativeRoadActions();
            RestoreNativeRoadState(saved);
            SetRuntimeMovementPosition(ObjectInfo.GameBoxPosition.ToUnityPosition());
            ownership?.BeginNativeObjectPoseUpdate(scene, ObjectInfo.Id);
            try
            {
                ownership?.WriteNativeRoadFootprint(scene, ObjectInfo.Id, clear: true);
                var updatedInfo = ObjectInfo;
                updatedInfo.IsNonBlocking = ObjectInfo.GetParameterValue(5) > 0f ? (byte)1 : (byte)0;
                ObjectInfo = updatedInfo;
                ownership?.WriteNativeRoadFootprint(scene, ObjectInfo.Id, clear: false);
                if (_nativeCompleted)
                {
                    ResetNativeAnimation(completedPose: true);
                    var updatedInfo2 = ObjectInfo;
                    updatedInfo2.IsNonBlocking = 0;
                    ObjectInfo = updatedInfo2;
                }
                UpdateNativeRoadCollisions();
            }
            finally
            {
                ownership?.EndNativeObjectPoseUpdate(scene, ObjectInfo.Id);
            }
        }

        internal void EnqueueNativeRoadInteraction(InteractionContext context)
        {
            bool directTouch = context.StartedByPlayer && context.InitObjectId == ObjectInfo.Id;
            if (directTouch || ObjectInfo.Times == 0 || InteractionState != 0)
                return;
            CancelNativeRoadActions();
            if (!_nativeStateKnown)
            {
                // A legacy endpoint is the current native origin at the first
                // accepted new action. Merely loading/resaving never upgrades it.
                var updatedInfo = ObjectInfo;
                updatedInfo.GameBoxPosition = ScriptMovementPosition.ToGameBoxPosition();
                ObjectInfo = updatedInfo;
                _nativeStateKnown = true;
            }
            _actionScene = context.CurrentScene;
            _nativeContext = context;
            InteractionCount = unchecked(InteractionCount + 1);
            InteractionState = 1;
            uint count = unchecked((uint)InteractionCount);
            _initialVelocity = ObjectInfo.GetParameterValue(0);
            if (count >= 2u && (count & 1u) == 0u)
                _initialVelocity = -_initialVelocity;
            _acceleration = ObjectInfo.GetParameterValue(1);
            _distance = MathF.Abs(ObjectInfo.GetParameterValue(2));
            _flipCango = (int)ObjectInfo.GetParameterValue(4);
            _motionInitialized = false;
            _animationInitialized = false;
            _nativeActions.Begin(() =>
            {
                PlaySfxIfAny();
                return true;
            }, PollNativeMotion,
                ObjectInfo.GetParameterValue(3),
                ObjectInfo.LinkedObjectId != INVALID_SCENE_OBJECT_ID && context.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId) != null
                    ? PollNativeLinked : null);
            UpdateNativeRoadCollisions();
            PersistNativeRoadState();
        }

        internal void TickNativeRoadActions(GameScene scene, float deltaTime)
        {
            _objectDelta = deltaTime * NativeActionTimeScale;
            if (_actionScene != null && !ReferenceEquals(scene, _actionScene))
                return;
            _nativeActions.Tick(_objectDelta);
        }

        private bool PollNativeMotion()
        {
            if (!_motionInitialized)
            {
                _motionInitialized = true;
                GameBoxVector3 origin = ObjectInfo.GameBoxPosition;
                _motionOrigin = new Vector3(origin.X, origin.Y, origin.Z);
                _velocity = _initialVelocity;
                Ownership()?.BeginNativeObjectPoseUpdate(_actionScene, ObjectInfo.Id);
                _ownsPoseObservation = true;
            }
            GameBoxVector3 info = ObjectInfo.GameBoxPosition;
            Vector3 position = new(info.X, info.Y + _velocity * _objectDelta, info.Z);
            _velocity += _velocity * _acceleration;
            float distance = (position - _motionOrigin).magnitude;
            bool finished = distance >= _distance;
            if (finished)
                position.y += (_initialVelocity < 0f ? 1f : -1f) * (distance - _distance);
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxPosition = new GameBoxVector3(position.x, position.y, position.z);
            ObjectInfo = updatedInfo;
            SetRuntimeMovementPosition(ObjectInfo.GameBoxPosition.ToUnityPosition());
            PersistNativeRoadState();
            if (!finished)
                return false;
            InteractionState = 0;
            if (_flipCango > 0)
            {
                Ownership()?.WriteNativeRoadFootprint(_actionScene, ObjectInfo.Id, clear: true);
                var updatedInfo2 = ObjectInfo;
                updatedInfo2.IsNonBlocking = RuntimeNonBlocking ? (byte)0 : (byte)1;
                ObjectInfo = updatedInfo2;
                Ownership()?.WriteNativeRoadFootprint(_actionScene, ObjectInfo.Id, clear: false);
            }
            IsInteractableBasedOnTimesCount();
            EndPoseObservation();
            UpdateNativeRoadCollisions();
            PersistNativeRoadState();
            _nativeActions.AppendRunning(PollNativeAnimation);
            return true;
        }

        private bool PollNativeLinked()
        {
            SceneObject target = _actionScene.GetSceneObject(ObjectInfo.LinkedObjectId);
            if (target is RoadElevatorOrBlockerObject road)
                road.EnqueueNativeRoadInteraction(_nativeContext);
            else if (target is DoorObject door)
                door.EnqueueNativeDoorInteraction(_nativeContext);
            else if (target != null)
            {
                GameScene source = _actionScene;
                source.StartNativeObjectAction(GamePlay.PlayerGamePlayManager.RunInteractionAsync(
                    target.InteractAsync(_nativeContext), () => !ReferenceEquals(source,
                        ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene()) ||
                        !ReferenceEquals(source.GetSceneObject(target.ObjectInfo.Id), target)));
            }
            InteractionState = 0;
            PersistNativeRoadState();
            return true;
        }

        private bool PollNativeAnimation()
        {
            if (ModelType != SceneObjectModelType.CvdModel)
                return true;
            if (!_animationInitialized)
            {
                _animationInitialized = true;
                StartNativeAnimation();
            }
            if (!NativeAnimationIsOver)
                return false;
            ResetNativeAnimation(completedPose: true);
            _nativeCompleted = true;
            PersistNativeRoadState();
            return true;
        }

        private (bool Owned, bool Passable) QueryNativeRoadStanding(Vector3 position)
        {
            var manager = ServiceLocator.Instance.GetAllRegisteredServices().OfType<SceneManager>().FirstOrDefault();
            GameScene scene = manager?.GetCurrentScene();
            if (scene == null || !ReferenceEquals(scene.GetSceneObject(ObjectInfo.Id), this))
                return (false, false);
            bool passable = false;
            bool owned = Ownership()?.TryGetNativeRoadPassability(scene, ObjectInfo.Id,
                NativeMapLayer, position, out passable) == true;
            return (owned, passable);
        }

        private MinimapManager Ownership() => ServiceLocator.Instance.GetAllRegisteredServices()
            .OfType<MinimapManager>().FirstOrDefault();

        private void EndPoseObservation()
        {
            if (!_ownsPoseObservation)
                return;
            _ownsPoseObservation = false;
            Ownership()?.EndNativeObjectPoseUpdate(_actionScene, ObjectInfo.Id);
        }

        internal void CancelNativeRoadActions()
        {
            _nativeActions.Clear();
            EndPoseObservation();
            _actionScene = null;
        }
    }
}
#endif
