// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Linq;
    using System.Threading;
    using Camera;
    using Command.Extensions;
    using Common;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using Rendering.Renderer;
    using Script;
    using State;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.ToggleSwitch)]
    public sealed class ToggleSwitchObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 3f;

        private SceneObjectMeshCollider _meshCollider;
        private int _interactionVersion;

        public ToggleSwitchObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            if (CompletedAnimation() && ModelType == SceneObjectModelType.CvdModel)
            {
                CvdModelRenderer cvdModelRenderer = GetCvdModelRenderer();
                cvdModelRenderer.SetCurrentTime(cvdModelRenderer.GetDefaultAnimationDuration());
            }

            // Add collider to block player
            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();

            LimitSwitchFootprint();
            return sceneObjectGameEntity;
        }

        private void LimitSwitchFootprint()
        {
            // Preserve a way back from the narrow ledges behind these controls.
            if (SceneInfo.Is("m02", "1") && ObjectInfo.Id == 35)
            {
                _meshCollider.LimitFootprint(2.25f, 1.8f);
            }
            else if (SceneInfo.Is("m06", "1") && ObjectInfo.Id is 10 or 11)
            {
                _meshCollider.LimitFootprint(1.1f, 1.1f);
            }
            else if (SceneInfo.Is("m10", "2") && ObjectInfo.Id == 9)
            {
                _meshCollider.LimitFootprint(4.8f, 3.6f);
            }
            else if (SceneInfo.Is("m11", "9") && ObjectInfo.Id == 6)
            {
                _meshCollider.LimitFootprint(3.2f, 2.4f);
            }
            else if (SceneInfo.Is("m14", "3") && ObjectInfo.Id is 6 or 8)
            {
                _meshCollider.LimitFootprint(4.8f, 4.8f);
            }
            else if (SceneInfo.Is("m15", "1") && ObjectInfo.Id == 18)
            {
                _meshCollider.LimitFootprint(.6f, 1.2f);
            }
        }

        private bool CompletedAnimation()
        {
            return SavedAnimationCompleted() ?? ObjectInfo.SwitchState == 1;
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            return IsActivated &&
                   distance < MAX_INTERACTION_DISTANCE &&
                   ObjectInfo.Times > 0;
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // Native touch type 1 only: direct scripts and linked-object interactions are rejected.
            if (!ctx.StartedByPlayer || ctx.InitObjectId != ObjectInfo.Id || ObjectInfo.Times == 0)
                yield break;

            // One-shot M10/2 and M15/2 switches commit the whole route on
            // success. A failed roll must not touch any linked object.
            var oneShotTarget = ObjectInfo.CanOnlyBeTriggeredOnce != 0 && ObjectInfo.LinkedObjectId != INVALID_SCENE_OBJECT_ID
                ? ctx.CurrentScene?.GetSceneObject(ObjectInfo.LinkedObjectId)
                : null;
            var blocker = ObjectInfo.Parameters[1] == 0 ? oneShotTarget as RetractableBlockerObject : null;
            var bridge = ObjectInfo.Parameters[1] == 0 ? oneShotTarget as SectorBridgeObject : null;
            var door = oneShotTarget as DoorObject;
            bool DoorReady() => door == null || (!door.HasNativeDoorAction &&
                ReferenceEquals(ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId), door));
            if (!DoorReady() || (blocker != null && (!blocker.IsActivated || blocker.HasPendingMotion)))
                yield break;

            int interactionVersion = ++_interactionVersion;
            int sceneGeneration = CaptureNativeSceneGeneration();
            if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                yield break;

            (int Actor, int Percent)? reward = null;
            // The approach can outlive the linked model. Recheck before
            // spending HP or awarding XP, while the switch is still usable.
            bool CanRoll() => DoorReady() && IsInteractionCurrent(ctx, interactionVersion, sceneGeneration) &&
                (blocker == null || (blocker.IsActivated && !blocker.HasPendingMotion &&
                    ReferenceEquals(ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId), blocker)));
            yield return ElementMechanismRules.AttemptAsync(this, ctx, RecordInteraction, value => reward = value, CanRoll);
            if (reward == null || !IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                yield break;

            if (ObjectInfo.CanOnlyBeTriggeredOnce != 0)
            {
                bool scriptOnly = ObjectInfo.LinkedObjectId == INVALID_SCENE_OBJECT_ID &&
                    ObjectInfo.ScriptId != ScriptConstants.InvalidScriptId;
                // Hidden CVD doors still accept native touch2. Their clock
                // cannot advance until shown, so use the non-waiting link
                // path below just like script 124 (M19/2 #30 -> #12).
                if (door is { IsActivated: true, ModelType: SceneObjectModelType.CvdModel } || scriptOnly)
                {
                    yield return OpenOneShotRouteAsync(ctx, door, reward.Value, interactionVersion, sceneGeneration);
                    yield break;
                }
            }

            if (ObjectInfo.CanOnlyBeTriggeredOnce != 0)
                ElementMechanismRules.CommitSpecialUse(this, reward.Value);
            else if (!IsInteractableBasedOnTimesCount())
                yield break;
            ElementMechanismRules.HideSpentEffect(ctx.CurrentScene, this);
            // Type 27 counts failures too, but flips only after a successful roll.
            FlipAndSaveSwitchState();
            using var trip = blocker?.CommitLinkedTrip();
            using var extension = bridge?.CommitLinkedExtension(ctx.CurrentScene);
            if (trip != null || extension != null)
                SaveCompletedAnimation();
            PlaySfxIfAny();

            if (ModelType == SceneObjectModelType.CvdModel)
            {
                CvdModelRenderer cvdModelRenderer = GetCvdModelRenderer();
                if (cvdModelRenderer != null)
                    yield return cvdModelRenderer.PlayOneTimeAnimationAsync(true);
                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    yield break;
                if (trip == null && extension == null)
                    SaveCompletedAnimation();
            }
            else if (ModelType == SceneObjectModelType.PolModel && ObjectInfo.Parameters.Skip(3).Any(value => value != 0))
            {
                yield return RotateMechanismAsync(ctx, interactionVersion, sceneGeneration, CommitRotation);
                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    yield break;
            }

            SceneObject linkedObject = ObjectInfo.LinkedObjectId != INVALID_SCENE_OBJECT_ID
                ? ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId)
                : null;

            if (linkedObject == null)
            {
                yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
                yield break;
            }

            GameBoxVector3 linkedObjectGameBoxPosition = linkedObject.ObjectInfo.GameBoxPosition;
            bool resetCamera = false;
            try
            {
                if (!SceneInfo.Is("m06", "2") &&
                    linkedObject.ObjectInfo.Type
                        is not SceneObjectType.LiftingPlatform
                        and not SceneObjectType.MovableCarrier
                        and not SceneObjectType.WaterSurface)
                {
                    resetCamera = true;
                    yield return MoveCameraToLinkedObjectIfCurrentAsync(
                        ctx,
                        linkedObjectGameBoxPosition.ToUnityPosition(),
                        interactionVersion,
                        sceneGeneration);
                    if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                        yield break;
                }

                if (linkedObject is DoorObject linkedDoor)
                {
                    yield return InteractWithLinkedDoorSequenceAsync(
                        ctx,
                        linkedDoor,
                        interactionVersion,
                        sceneGeneration);
                    if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                        yield break;
                    ResetCamera();
                    resetCamera = false;
                    yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
                    yield break;
                }

                if (ObjectInfo.Parameters[1] == 1)
                {
                    yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);
                    if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                        yield break;
                    yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
                }
                else
                {
                    ExecuteScriptIfAny();
                    if (SceneInfo.Is("m06", "2"))
                    {
                        yield return WaitForGameSecondsIfCurrentAsync(ctx, 1f, interactionVersion, sceneGeneration);
                        if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                            yield break;
                    }

                    if (trip != null)
                        yield return blocker.ShowLinkedTripAsync(trip);
                    else
                        yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);
                }

                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    yield break;

                yield return WaitForGameSecondsIfCurrentAsync(ctx, 1f, interactionVersion, sceneGeneration);
                resetCamera = true;
            }
            finally
            {
                // Disposing a nested pan must not leave a saved camera detached.
                // Never reset the camera of a newer interaction or another room.
                if (resetCamera && IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    ResetCamera();
            }
        }

        private IEnumerator OpenOneShotRouteAsync(InteractionContext ctx, DoorObject door,
            (int Actor, int Percent) reward, int interactionVersion, int sceneGeneration)
        {
            // M13/5 and M18/4 need the switch script to enable the exit even
            // after the door has opened. Reserve the handle locally during the
            // cutscene, but publish neither use nor XP until that script can run.
            var owner = GetGameEntity();
            var doorOwner = door?.GetGameEntity();
            bool Current() => IsInteractionCurrent(ctx, interactionVersion, sceneGeneration) &&
                IsActivated && ReferenceEquals(owner, GetGameEntity()) &&
                (door == null || (door.IsActivated && ReferenceEquals(doorOwner, door.GetGameEntity()) &&
                    ReferenceEquals(ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId), door)));
            if (!Current() || door?.HasNativeDoorAction == true || HasPendingMotion)
                yield break;

            using var motion = new PendingMotion(this);
            var info = ObjectInfo;
            byte remaining = info.Times;
            info.Times = 0;
            ObjectInfo = info;
            bool committed = false;
            bool cameraMoved = false;
            try
            {
                PlaySfxIfAny();
                Vector3? rotation = null;
                if (ModelType == SceneObjectModelType.CvdModel)
                    yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);
                else if (ModelType == SceneObjectModelType.PolModel)
                    yield return RotateMechanismAsync(ctx, interactionVersion, sceneGeneration, end => rotation = end);
                if (!Current())
                    yield break;

                if (door == null)
                {
                    // M12/2 and M20/1 have no direct link. The script itself
                    // opens the route after one or more camera waits.
                    yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
                    if (!Current())
                        yield break;
                }
                else
                {
                    cameraMoved = true;
                    yield return MoveCameraToLinkedObjectIfCurrentAsync(ctx, door.ObjectInfo.GameBoxPosition.ToUnityPosition(),
                        interactionVersion, sceneGeneration);
                    if (!Current())
                        yield break;

                    // A previous attempt may have finished the door before the
                    // camera hold was canceled. Replaying it would toggle collision.
                    if (!door.NativeDoorCompleted)
                    {
                        door.EnqueueNativeDoorInteraction(ctx, deferUse: true);
                        while (Current() && door.HasNativeDoorAction)
                            yield return null;
                        if (!Current() || !door.NativeDoorCompleted)
                            yield break;
                    }

                    yield return WaitForGameSecondsIfCurrentAsync(ctx, 1f, interactionVersion, sceneGeneration);
                    if (!Current())
                        yield break;

                    door.IsInteractableBasedOnTimesCount();
                }

                ElementMechanismRules.CommitSpecialUse(this, reward);
                FlipAndSaveSwitchState();
                if (ModelType == SceneObjectModelType.CvdModel)
                    SaveCompletedAnimation();
                if (rotation.HasValue)
                    CommitRotation(rotation.Value);
                motion.Commit();
                committed = true;
                ElementMechanismRules.HideSpentEffect(ctx.CurrentScene, this);
                if (door != null)
                {
                    ResetCamera();
                    cameraMoved = false;
                    yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
                }
            }
            finally
            {
                if (!committed && interactionVersion == _interactionVersion)
                {
                    info = ObjectInfo;
                    info.Times = remaining;
                    ObjectInfo = info;
                    if (ModelType == SceneObjectModelType.CvdModel && motion.IsCurrent && IsCurrentRoom(ctx))
                        GetCvdModelRenderer().SetCurrentTime(0);
                }
                if (cameraMoved && IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    ResetCamera();
            }
        }

        private IEnumerator InteractWithLinkedDoorSequenceAsync(
            InteractionContext ctx,
            DoorObject linkedDoor,
            int interactionVersion,
            int sceneGeneration)
        {
            yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);

            // Native PAL3A Type 27 (0x429260..0x42943f) executes LinkObject ->
            // camera hold -> camera restore -> MachineCtrl(TRUE) -> own ScriptId.
            // Wait for a progressable linked door to finish its native action
            // and model clock (releasing its door control lock) before restoring
            // the camera and running own ScriptId, while never busy-waiting on a
            // hidden CVD door or forcing unlocks.
            while (IsInteractionCurrent(ctx, interactionVersion, sceneGeneration) &&
                   linkedDoor.HasNativeDoorAction &&
                   CanLinkedDoorProgress(linkedDoor))
            {
                yield return null;
            }

            if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                yield break;

            yield return WaitForGameSecondsIfCurrentAsync(ctx, 1f, interactionVersion, sceneGeneration);
        }

        private static bool CanLinkedDoorProgress(DoorObject linkedDoor)
        {
            return linkedDoor.IsActivated || linkedDoor.ModelType != SceneObjectModelType.CvdModel;
        }

        private static int CaptureNativeSceneGeneration()
        {
            return ServiceLocator.GetExisting<ScriptManager>()?.NativeInteractions.SceneGeneration ?? 0;
        }

        private bool IsInteractionCurrent(InteractionContext ctx, int interactionVersion, int sceneGeneration)
        {
            if (interactionVersion != _interactionVersion || ctx.CurrentScene == null)
                return false;

            SceneManager sceneManager = ServiceLocator.GetExisting<SceneManager>();
            if (sceneManager != null && !ReferenceEquals(sceneManager.GetCurrentScene(), ctx.CurrentScene))
                return false;

            if (!ReferenceEquals(ctx.CurrentScene.GetSceneObject(ObjectInfo.Id), this))
                return false;

            ScriptManager scriptManager = ServiceLocator.GetExisting<ScriptManager>();
            if (scriptManager != null && scriptManager.NativeInteractions.SceneGeneration != sceneGeneration)
                return false;

            return true;
        }

        private IEnumerator MoveCameraToLinkedObjectIfCurrentAsync(
            InteractionContext ctx,
            Vector3 linkedObjectPosition,
            int interactionVersion,
            int sceneGeneration)
        {
            if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration) ||
                ctx.PlayerActorGameEntity.IsNullOrDisposed())
            {
                yield break;
            }

            CameraManager cameraManager = ServiceLocator.GetExisting<CameraManager>();
            ITransform cameraTransform = cameraManager?.GetCameraTransform();
            if (cameraTransform == null || cameraTransform.IsNativeObjectDisposed)
                yield break;

            Pal3.Instance.Execute(new CameraFollowPlayerCommand(0));
            Vector3 offset = linkedObjectPosition - ctx.PlayerActorGameEntity.Transform.Position;
            Vector3 targetPosition = cameraTransform.Position + offset;

            using CancellationTokenSource cts = new();
            IEnumerator move = cameraTransform.MoveAsync(targetPosition, 2f, AnimationCurveType.Sine, cts.Token);
            try
            {
                while (true)
                {
                    if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    {
                        cts.Cancel();
                        yield break;
                    }

                    if (!move.MoveNext())
                        break;

                    yield return move.Current;
                }
            }
            finally
            {
                cts.Cancel();
                (move as IDisposable)?.Dispose();
            }
        }

        private IEnumerator WaitForGameSecondsIfCurrentAsync(
            InteractionContext ctx,
            float seconds,
            int interactionVersion,
            int sceneGeneration)
        {
            float elapsed = 0f;
            while (elapsed < seconds)
            {
                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    yield break;

                if (!GameTimeProvider.Instance.IsPaused)
                    elapsed += GameTimeProvider.Instance.DeltaTime;

                yield return null;
            }
        }

        private IEnumerator RotateMechanismAsync(
            InteractionContext ctx,
            int interactionVersion,
            int sceneGeneration,
            Action<Vector3> onArrival)
        {
            IGameEntity entity = GetGameEntity();
            if (entity.IsNullOrDisposed())
                yield break;

            ITransform target = entity.Transform;
            // M12/2 starts at 270 degrees and saves 450. Reading back Unity
            // Euler angles would discard whole turns before applying the delta.
            Vector3 angles = new(ObjectInfo.GameBoxXRotation, ObjectInfo.GameBoxYRotation, ObjectInfo.GameBoxZRotation);
            Vector3 delta = new(ObjectInfo.Parameters[0], ObjectInfo.Parameters[1], ObjectInfo.Parameters[2]);
            Vector3 speed = new(ObjectInfo.Parameters[3], ObjectInfo.Parameters[4], ObjectInfo.Parameters[5]);
            float duration = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                if (speed[axis] != 0)
                    duration = UnityEngine.Mathf.Max(duration, UnityEngine.Mathf.Abs(delta[axis] / speed[axis]));
            }

            float elapsed = 0;
            while (elapsed < duration)
            {
                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration) ||
                    entity.IsNullOrDisposed() || !ReferenceEquals(entity, GetGameEntity()))
                {
                    yield break;
                }

                if (GameTimeProvider.Instance.IsPaused)
                {
                    yield return null;
                    continue;
                }

                Vector3 value = angles;
                for (int axis = 0; axis < 3; axis++)
                {
                    if (speed[axis] != 0)
                        value[axis] += UnityEngine.Mathf.Sign(delta[axis]) * UnityEngine.Mathf.Min(UnityEngine.Mathf.Abs(delta[axis]), UnityEngine.Mathf.Abs(speed[axis]) * elapsed);
                }

                target.Rotation = new GameBoxVector3(value.x, value.y, value.z).ToUnityQuaternion();
                yield return null;
                elapsed += GameTimeProvider.Instance.DeltaTime;
            }

            if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration) ||
                entity.IsNullOrDisposed() || !ReferenceEquals(entity, GetGameEntity()))
            {
                yield break;
            }

            Vector3 end = angles;
            for (int axis = 0; axis < 3; axis++)
            {
                if (speed[axis] != 0)
                    end[axis] += delta[axis];
            }

            target.Rotation = new GameBoxVector3(end.x, end.y, end.z).ToUnityQuaternion();
            onArrival(end);
        }

        private void CommitRotation(Vector3 end)
        {
            var updatedInfo = ObjectInfo;
            updatedInfo.GameBoxXRotation = end.x;
            updatedInfo.GameBoxYRotation = end.y;
            updatedInfo.GameBoxZRotation = end.z;
            ObjectInfo = updatedInfo;
            Pal3.Instance.Execute(new SceneSaveGlobalObjectRotationCommand(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, end.x, end.y, end.z));
        }

        public override void Deactivate()
        {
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
