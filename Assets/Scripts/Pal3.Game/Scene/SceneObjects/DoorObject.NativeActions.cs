// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using Script;
    using Script.Waiter;
    using State;

    public sealed partial class DoorObject
    {
        private enum NativeDoorPhase
        {
            None, Start, Animation, StartScript, Script
        }

        private NativeDoorPhase _nativeDoorPhase;
        private bool _nativeStateKnown = true;
        private bool _nativeLegacyOpen;
        private bool _nativeCompleted;
        private bool _nativeFullAction;
        private bool _nativeAnimationOnly;
        private int _nativeCangoFlag;
        private int _nativeDoorVersion;
        private InteractionContext _nativeContext;
        private WaitUntilScriptFinished _nativeScript;

        internal int NativeDoorInteractionCount
        {
            get; private set;
        }

        internal int NativeDoorInteractionState
        {
            get; private set;
        }

        internal bool NativeDoorCompleted => _nativeCompleted;
        internal bool RuntimeNonBlocking => ObjectInfo.IsNonBlocking != 0;
        internal bool HasNativeDoorAction => _nativeDoorPhase != NativeDoorPhase.None;

        internal static bool HasNativeDoorRecord(SceneObjectStateOverride state) => state != null &&
            (state.DoorInteractionCount.HasValue || state.DoorInteractionState.HasValue ||
             state.DoorSubState.HasValue || state.DoorNonBlocking.HasValue ||
             state.InteractionAnimationCompleted.HasValue);

        internal void RestoreNativeDoorState(SceneObjectStateOverride state)
        {
            _nativeStateKnown = HasNativeDoorRecord(state);
            if (_nativeStateKnown && state.IsActivated is { } active)
            {
                var updatedInfo = ObjectInfo;
                updatedInfo.InitActive = active ? (byte)1 : (byte)0;
                ObjectInfo = updatedInfo;
            }
            _nativeLegacyOpen = !_nativeStateKnown && ObjectInfo.SwitchState != 0;
            NativeDoorInteractionCount = state?.DoorInteractionCount ?? 0;
            NativeDoorInteractionState = state?.DoorInteractionState ?? 0;
            ScriptMovementSpecialState = state?.DoorSubState ?? 0;
            _nativeCompleted = _nativeStateKnown ? state.InteractionAnimationCompleted == true :
                _nativeLegacyOpen && ModelType == SceneObjectModelType.CvdModel;
            if (_nativeStateKnown && state.DoorNonBlocking is { } cango)
            {
                var updatedInfo2 = ObjectInfo;
                updatedInfo2.IsNonBlocking = cango ? (byte)1 : (byte)0;
                ObjectInfo = updatedInfo2;
            }
            else if (_nativeLegacyOpen)
            {
                var updatedInfo3 = ObjectInfo;
                updatedInfo3.IsNonBlocking = 1;
                ObjectInfo = updatedInfo3;
            }
            if (_nativeCompleted && ModelType == SceneObjectModelType.CvdModel)
            {
                CancelNativeDoorActions();
                var updatedInfo4 = ObjectInfo;
                updatedInfo4.IsNonBlocking = 1;
                ObjectInfo = updatedInfo4;
                ResetNativeAnimation(completedPose: true);
            }
            ApplyNativeDoorVisualState();
            if (ObjectInfo.ScriptMoved != 0)
                SetRuntimeMovementPosition(ObjectInfo.GameBoxPosition.ToUnityPosition());
        }

        internal void ApplyNativeDoorVisualState()
        {
            if (!IsActivated || GetGameEntity().IsNullOrDisposed())
                return;
            if (!_nativeStateKnown && HasPersistentBarrier)
            {
                ApplyBarrierState(_nativeLegacyOpen);
                return;
            }
            if (HasPersistentBarrier)
            {
                if (RuntimeNonBlocking && _meshCollider != null)
                {
                    _meshCollider.Destroy();
                    _meshCollider = null;
                }
                else if (!RuntimeNonBlocking && _meshCollider == null)
                    _meshCollider = GetGameEntity().AddComponent<Common.SceneObjectMeshCollider>();
            }
            SynchronizeNativeAnimationPose();
        }

        internal void PersistNativeDoorState()
        {
            if (!_nativeStateKnown || ObjectInfo.GetParameterValue(1) == 0f)
                return;
            var states = ServiceLocator.GetExisting<SceneStateManager>();
            states?.SetNativeDoorState(SceneInfo, ObjectInfo.Id, NativeDoorInteractionCount,
                NativeDoorInteractionState, ScriptMovementSpecialState, _nativeCompleted, RuntimeNonBlocking);
        }

        internal void BindCreatedNativeDoor(GameScene scene)
        {
            if (string.IsNullOrEmpty(ObjectInfo.DependentSceneName) || ObjectInfo.DependentObjectId == byte.MaxValue ||
                ModelType != SceneObjectModelType.CvdModel || _nativeCompleted)
                return;
            var states = ServiceLocator.Instance.Get<SceneStateManager>();
            if (states.TryGetSceneObjectStateOverride(SceneInfo.CityName, ObjectInfo.DependentSceneName,
                    ObjectInfo.DependentObjectId, out var dependency) && dependency.SwitchState is > 0)
                EnqueueNativeDoorInteraction(new InteractionContext
                {
                    CurrentScene = scene,
                    InitObjectId = ObjectInfo.Id,
                    PlayerActorGameEntity = scene.GetActorGameEntity(ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId()),
                });
        }

        internal int EnqueueNativeDoorInteraction(InteractionContext context, bool deferUse = false)
        {
            bool directTouch = context.StartedByPlayer && context.InitObjectId == ObjectInfo.Id;
            // M20/1 script 1301 opens #3 then #1. A canceled waiter can
            // leave #3 spent mid-animation or #1 already open. On replay,
            // finish the interrupted CVD and never toggle an open door shut.
            bool exitScript = !context.StartedByPlayer && context.InitObjectId == ObjectInfo.Id &&
                ObjectInfo.Id is 1 or 3 && SceneInfo.Is("m20", "1");
            if (exitScript && (HasNativeDoorAction || (_nativeCompleted && RuntimeNonBlocking)))
                return _nativeDoorVersion;
            bool resume = exitScript && ScriptMovementSpecialState == 1 && !_nativeCompleted;
            if ((ObjectInfo.Times == 0 && !resume) || (ObjectInfo.GetParameterValue(1) != 0f && directTouch))
                return _nativeDoorVersion;
            // Native clears the old chain before checking a nonzero154 state.
            CancelNativeDoorActions();
            _nativeContext = context;
            if (NativeDoorInteractionState != 0)
            {
                if (ScriptMovementSpecialState != 2)
                    return _nativeDoorVersion;
                _nativeAnimationOnly = true;
                _nativeFullAction = false;
                _nativeCangoFlag = -1;
            }
            else
            {
                _nativeAnimationOnly = false;
                _nativeFullAction = ObjectInfo.GetParameterValue(0) == 0f;
                _nativeCangoFlag = (int)ObjectInfo.GetParameterValue(2);
                if (_nativeFullAction)
                {
                    if (ModelType == SceneObjectModelType.CvdModel)
                        ScriptMovementSpecialState = 1;
                    else
                        context.CurrentScene.SetNativeDoorActivation(this, !IsActivated);
                    // A one-shot type 27 commits both uses with its follow-up
                    // script. A canceled door must still accept the next touch.
                    if (!deferUse)
                        IsInteractableBasedOnTimesCount();
                }
            }
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(
                ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId()));
            _nativeStateKnown = true;
            _nativeDoorPhase = NativeDoorPhase.Start;
            _isInteractionInProgress = true;
            PersistNativeDoorState();
            return _nativeDoorVersion;
        }

        internal void TickNativeDoorActions(GameScene scene)
        {
            if (!HasNativeDoorAction || !ReferenceEquals(scene, _nativeContext.CurrentScene))
                return;
            while (HasNativeDoorAction)
            {
                switch (_nativeDoorPhase)
                {
                    case NativeDoorPhase.Start:
                        if (_nativeFullAction)
                        {
                            scene.SetNativeDoorPlayerControl(false, this);
                            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(
                                ServiceLocator.Instance.Get<PlayerActorManager>().GetPlayerActorId()));
                            PlaySfxIfAny();
                        }
                        if ((_nativeFullAction || _nativeAnimationOnly) && ModelType == SceneObjectModelType.CvdModel)
                        {
                            StartNativeAnimation();
                            _nativeDoorPhase = NativeDoorPhase.Animation;
                            return;
                        }
                        _nativeDoorPhase = _nativeAnimationOnly ? NativeDoorPhase.None : NativeDoorPhase.StartScript;
                        break;
                    case NativeDoorPhase.Animation:
                        if (!NativeAnimationIsOver)
                            return;
                        ResetNativeAnimation(completedPose: true);
                        _nativeCompleted = true;
                        NativeDoorInteractionState = 0;
                        if (_nativeCangoFlag > 0)
                        {
                            var updatedInfo = ObjectInfo;
                            updatedInfo.IsNonBlocking = RuntimeNonBlocking ? (byte)0 : (byte)1;
                            ObjectInfo = updatedInfo;
                        }
                        ApplyNativeDoorVisualState();
                        PersistNativeDoorState();
                        _nativeDoorPhase = _nativeAnimationOnly ? NativeDoorPhase.None : NativeDoorPhase.StartScript;
                        break;
                    case NativeDoorPhase.StartScript:
                        if (_nativeFullAction)
                            scene.SetNativeDoorPlayerControl(true, this);
                        _nativeScript = ObjectInfo.ScriptId > 0 && ObjectInfo.ScriptId != ushort.MaxValue
                            ? ServiceLocator.Instance.Get<ScriptManager>().StartInteractionScript(ObjectInfo.ScriptId) : null;
                        _nativeDoorPhase = _nativeScript == null ? NativeDoorPhase.None : NativeDoorPhase.Script;
                        break;
                    case NativeDoorPhase.Script:
                        if (_nativeScript.keepWaiting)
                            return;
                        _nativeScript.Dispose();
                        _nativeScript = null;
                        _nativeDoorPhase = NativeDoorPhase.None;
                        break;
                }
            }
            scene.PlayerDoorEntries.Remove(this);
            _isInteractionInProgress = false;
        }

        internal void CancelNativeDoorActions()
        {
            _nativeContext.CurrentScene?.PlayerDoorEntries.Remove(this);
            _nativeDoorVersion++;
            _isInteractionInProgress = false;
            _nativeDoorPhase = NativeDoorPhase.None;
            _nativeScript?.Dispose();
            _nativeScript = null;
            // Native ClearChain never executes the removed enable callback.
            // A replacement chain keeps the same scene gate without a gap;
            // scene destruction/reset explicitly releases that gate instead.
        }
    }
}
#endif
