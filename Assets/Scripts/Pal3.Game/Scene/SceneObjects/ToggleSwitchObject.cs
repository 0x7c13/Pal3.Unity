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
            var states = ServiceLocator.Instance.Get<SceneStateManager>();
            return states.TryGetSceneObjectStateOverride(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, out var saved) &&
                saved.InteractionAnimationCompleted.HasValue
                ? saved.InteractionAnimationCompleted.Value
                : ObjectInfo.SwitchState == 1;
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

            int interactionVersion = ++_interactionVersion;
            int sceneGeneration = CaptureNativeSceneGeneration();
            if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                yield break;

            bool success = false;
            yield return ElementMechanismRules.AttemptAsync(this, ctx, value => success = value);
            if (!success || !IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                yield break;

            if (ObjectInfo.CanOnlyBeTriggeredOnce != 0)
                ElementMechanismRules.CommitSpecialUse(this);
            else if (!IsInteractableBasedOnTimesCount())
                yield break;
            FlipAndSaveSwitchState();

            PlaySfxIfAny();

            if (ModelType == SceneObjectModelType.CvdModel)
            {
                CvdModelRenderer cvdModelRenderer = GetCvdModelRenderer();
                if (cvdModelRenderer != null)
                    yield return cvdModelRenderer.PlayOneTimeAnimationAsync(true);
                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    yield break;
                Pal3.Instance.Execute(new SceneSaveGlobalObjectAnimationCompletedCommand(SceneInfo.CityName, SceneInfo.SceneName, ObjectInfo.Id, true));
            }
            else if (ModelType == SceneObjectModelType.PolModel && ObjectInfo.Parameters.Skip(3).Any(value => value != 0))
            {
                yield return RotateMechanismAsync(ctx, interactionVersion, sceneGeneration);
                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    yield break;
            }

            // Disable associated effect object if any
            if (ObjectInfo.Times == 0 && ObjectInfo.EffectModelType != 0)
            {
                Pal3.Instance.Execute(new SceneActivateObjectCommand((int)ObjectInfo.EffectModelType, 0));
            }

            bool shouldResetCamera = false;
            SceneObject linkedObject = ObjectInfo.LinkedObjectId != INVALID_SCENE_OBJECT_ID
                ? ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId)
                : null;

            // Interact with linked object if any
            if (linkedObject != null)
            {
                GameBoxVector3 linkedObjectGameBoxPosition = linkedObject.ObjectInfo.GameBoxPosition;

                shouldResetCamera = true;

                if (!SceneInfo.Is("m06", "2") &&
                    linkedObject.ObjectInfo.Type
                        is not SceneObjectType.LiftingPlatform
                        and not SceneObjectType.MovableCarrier
                        and not SceneObjectType.WaterSurface)
                {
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

                    yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);
                }

                if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                    yield break;

                yield return WaitForGameSecondsIfCurrentAsync(ctx, 1f, interactionVersion, sceneGeneration);
            }
            else
            {
                yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
            }

            if (shouldResetCamera && IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
            {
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
            if (!IsInteractionCurrent(ctx, interactionVersion, sceneGeneration))
                yield break;

            ResetCamera();

            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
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
            int sceneGeneration)
        {
            IGameEntity entity = GetGameEntity();
            if (entity.IsNullOrDisposed())
                yield break;

            ITransform target = entity.Transform;
            // Euler angle conversion reflects yaw without applying position units or X reflection.
            Vector3 angles = target.EulerAngles;
            angles.y = -angles.y;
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
                    GetGameEntity().IsNullOrDisposed())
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
                GetGameEntity().IsNullOrDisposed())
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
