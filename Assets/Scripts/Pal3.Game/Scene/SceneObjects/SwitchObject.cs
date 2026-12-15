// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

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
    using Core.DataReader.Cpk;
    using Core.DataReader.Cvd;
    using Core.DataReader.Scn;
    using Core.Utilities;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Rendering.Renderer;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.Switch)]
    public sealed class SwitchObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 3f;

        private SceneObjectMeshCollider _meshCollider;
        private bool _linkPending;

        private const string INTERACTION_INDICATOR_MODEL_FILE_NAME = "g03.cvd";

        private CvdModelRenderer _interactionIndicatorRenderer;
        private IGameEntity _interactionIndicatorGameEntity;

        public SwitchObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Reusable switches start at rest even when their logical state is on.
            bool atEnd = IsDivineTreeMasterFlower()
                ? ObjectInfo.SwitchState == 1
                : ObjectInfo.Times == 0 || (ObjectInfo.Parameters[0] != 0 && ObjectInfo.SwitchState != 0);
            if (atEnd && ModelType == SceneObjectModelType.CvdModel)
            {
                CvdModelRenderer cvdModelRenderer = GetCvdModelRenderer();
                cvdModelRenderer.SetCurrentTime(cvdModelRenderer.GetDefaultAnimationDuration());
            }

            if (ObjectInfo.IsNonBlocking == 0)
            {
                if (!(ObjectInfo.SwitchState == 1 && ObjectInfo.Parameters[0] == 1) &&
                    !IsDivineTreeMasterFlower())
                {
                    // Add collider to block player
                    _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
                    LimitSwitchFootprint();
                }
            }

            // Add interaction indicator when switch times is greater than 0
            // and Parameter[1] is 0 (1 means the switch is not directly interactable)
            if (ObjectInfo.Times > 0 && ObjectInfo.Parameters[1] == 0)
            {
                string interactionIndicatorModelPath = FileConstants.GetGameObjectModelFileVirtualPath(
                    INTERACTION_INDICATOR_MODEL_FILE_NAME);

                Vector3 switchPosition = sceneObjectGameEntity.Transform.Position;
                _interactionIndicatorGameEntity = GameEntityFactory.Create("Switch_Interaction_Indicator",
                    sceneObjectGameEntity, worldPositionStays: false);
                _interactionIndicatorGameEntity.Transform.Position =
                    new Vector3(switchPosition.x, GetRendererBounds().max.y + 1f, switchPosition.z);

                CvdFile cvdFile = resourceProvider.GetGameResourceFile<CvdFile>(interactionIndicatorModelPath);
                ITextureResourceProvider textureProvider = resourceProvider.CreateTextureResourceProvider(
                    CoreUtility.GetDirectoryName(interactionIndicatorModelPath, CpkConstants.DirectorySeparatorChar));
                _interactionIndicatorRenderer = _interactionIndicatorGameEntity.AddComponent<CvdModelRenderer>();
                _interactionIndicatorRenderer.Init(cvdFile,
                    textureProvider,
                    resourceProvider.GetMaterialManager(),
                    tintColor);
                _interactionIndicatorRenderer.LoopAnimation();
            }

            return sceneObjectGameEntity;
        }

        private void LimitSwitchFootprint()
        {
            // The ornament spans the entire six-tile spur. Leave room on both
            // sides for the player capsule, including on return after activation.
            if (SceneInfo.Is("m15", "3") && ObjectInfo.Id == 3)
            {
                _meshCollider.LimitFootprint(3.6f, 1.2f);
            }
            // Tower controls can seal off the strip between their base and a wall.
            else if (SceneInfo.Is("m17", "2") && ObjectInfo.Id == 1)
            {
                _meshCollider.LimitFootprint(3.2f, 2.4f);
            }
            else if (SceneInfo.Is("m17", "2") && ObjectInfo.Id == 2)
            {
                _meshCollider.LimitFootprint(4.2f, 6f);
            }
            else if (SceneInfo.Is("m17", "6") && ObjectInfo.Id == 3)
            {
                _meshCollider.LimitFootprint(6.4f, 2f);
            }
            else if (SceneInfo.Is("m17", "7") && ObjectInfo.Id == 12)
            {
                _meshCollider.LimitFootprint(5f, 2f);
            }
        }

        internal void SyncLiftState(byte liftState)
        {
            // Binding a lift after scene creation must also align the handle pose
            // when the saved bit already matches the last completed stop.
            if (ObjectInfo.SwitchState != liftState)
                FlipAndSaveSwitchState();

            if (IsActivated && ModelType == SceneObjectModelType.CvdModel)
            {
                var renderer = GetCvdModelRenderer();
                renderer.SetCurrentTime(liftState == 1 ? renderer.GetDefaultAnimationDuration() : 0f);
            }
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            return IsActivated && !_linkPending &&
                   distance < MAX_INTERACTION_DISTANCE &&
                   ObjectInfo.Times > 0 &&
                   ObjectInfo.Parameters[1] is 0 or 2; // 0 means directly interactable,
                                                       // 2 means interactable but executing script only
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // Consume the last use in the same frame that dispatches the
            // linked mechanism or script. A canceled animation can be retried.
            if (_linkPending)
                yield break;
            var owner = GetGameEntity();
            bool deferLink = ObjectInfo.Times == 1 && ObjectInfo.Parameters[1] == 0 &&
                (ObjectInfo.ScriptId != ScriptConstants.InvalidScriptId || ObjectInfo.LinkedObjectId != INVALID_SCENE_OBJECT_ID);
            if (!deferLink && !IsInteractableBasedOnTimesCount())
                yield break;
            // The handle animates now, but the cross-layer lift commits both states on arrival.
            bool liftControl = ObjectInfo.LinkedObjectId != INVALID_SCENE_OBJECT_ID &&
                ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId) is LiftingPlatformObject lift &&
                lift.IsControlledBy(this);

            bool shouldResetCamera = false;

            if (ObjectInfo.Parameters[1] == 2) // 2 means interactable but executing script only
            {
                ExecuteScriptIfAny();
                yield break;
            }

            _linkPending = deferLink || liftControl;

            // A remote gate must open in the same frame its parent is spent,
            // before the camera can yield control to a different room.
            byte switchStateBeforeInteraction = ObjectInfo.SwitchState;
            bool linkedGate = ctx.InitObjectId != ObjectInfo.Id && ObjectInfo.Parameters[0] == 1 &&
                ObjectInfo.Parameters[1] == 1 && ObjectInfo.Times == 0;
            if (linkedGate)
                CommitSwitch();

            try
            {
                if (ctx.InitObjectId != ObjectInfo.Id && !IsFullyVisibleToCamera())
                {
                    shouldResetCamera = true;
                    yield return MoveCameraToLookAtPointAsync(
                        GetGameEntity().Transform.Position,
                        ctx.PlayerActorGameEntity.Transform);
                    if (!ReferenceEquals(owner, GetGameEntity()))
                        yield break;
                    CameraFocusOnObject(ObjectInfo.Id);
                }

                if (!deferLink && !linkedGate && !liftControl)
                    CommitSwitch();

                if (ctx.StartedByPlayer &&
                    ctx.InitObjectId == ObjectInfo.Id &&
                    ObjectInfo.Parameters[1] == 0)
                {
                    Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
                    Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
                    Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                            ActorConstants.ActionToNameMap[ActorActionType.Check], 1));
                }

                PlaySfxIfAny();

                if (ModelType == SceneObjectModelType.CvdModel)
                {
                    yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true,
                        switchStateBeforeInteraction == 0 ? 1f : -1f);

                    if (!ReferenceEquals(owner, GetGameEntity()))
                        yield break;

                    // Remove collider to allow player to pass through
                    if (ObjectInfo.Parameters[0] == 1 && _meshCollider != null)
                    {
                        _meshCollider.Destroy();
                        _meshCollider = null;
                    }
                }

                if (deferLink)
                {
                    if (!IsInteractableBasedOnTimesCount())
                        yield break;
                    CommitSwitch();
                }

                ExecuteScriptIfAny();
                yield return GamePlay.PlayerGamePlayManager.RunInteractionAsync(
                    ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId),
                    () => !ReferenceEquals(owner, GetGameEntity()));
                if (!ReferenceEquals(owner, GetGameEntity()))
                    yield break;

                // Special handling for master flower switch located in
                // the scene m16 4
                if (IsDivineTreeMasterFlower())
                {
                    // Save master flower switch state
                    Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand(SceneInfo.CityName,
                            SceneInfo.SceneName,
                            ObjectInfo.Id,
                            ObjectInfo.SwitchState));

                    ctx.CurrentScene.RefreshDivineTreeFlowers();
                }
            }
            finally
            {
                // An unspent handle can be retried after disposal. A remote
                // gate, however, was already committed before the camera pan.
                if (ReferenceEquals(owner, GetGameEntity()))
                {
                    _linkPending = false;
                    if (linkedGate && ObjectInfo.SwitchState == 1 && IsActivated && IsCurrentRoom(ctx))
                    {
                        if (ModelType == SceneObjectModelType.CvdModel)
                        {
                            var renderer = GetCvdModelRenderer();
                            renderer.SetCurrentTime(renderer.GetDefaultAnimationDuration());
                        }
                        if (_meshCollider != null)
                        {
                            _meshCollider.Destroy();
                            _meshCollider = null;
                        }
                    }
                }
                if (shouldResetCamera && IsCurrentRoom(ctx))
                    ResetCamera();
            }
        }

        private void CommitSwitch()
        {
            FlipAndSaveSwitchState();

            if (ObjectInfo.Times == 0 && _interactionIndicatorGameEntity != null)
            {
                _interactionIndicatorRenderer.Dispose();
                _interactionIndicatorRenderer.Destroy();
                _interactionIndicatorRenderer = null;

                _interactionIndicatorGameEntity.Destroy();
                _interactionIndicatorGameEntity = null;
            }
        }

        private bool IsDivineTreeMasterFlower()
        {
            return ObjectInfo.Parameters[2] == 1 &&
                   ObjectInfo.Id == 22 &&
                   SceneInfo.Is("m16", "4");
        }

        public override void Deactivate()
        {
            _linkPending = false;
            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

            if (_interactionIndicatorRenderer != null)
            {
                _interactionIndicatorRenderer.Dispose();
                _interactionIndicatorRenderer.Destroy();
                _interactionIndicatorRenderer = null;
            }

            if (_interactionIndicatorGameEntity != null)
            {
                _interactionIndicatorGameEntity.Destroy();
                _interactionIndicatorGameEntity = null;
            }

            base.Deactivate();
        }
    }
}

#endif
