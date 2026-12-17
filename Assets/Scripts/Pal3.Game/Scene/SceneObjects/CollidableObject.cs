// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Rendering.Renderer;
#if PAL3A
    using Engine.Services;
    using State;
#endif

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

#if PAL3
    [ScnSceneObject(SceneObjectType.Collidable)]
#endif
    [ScnSceneObject(SceneObjectType.Shakeable)]
    public sealed class CollidableObject : SceneObject
    {
        private BoundsTriggerController _triggerController;
        private SceneObjectMeshCollider _meshCollider;
#if PAL3
        // SceneObj::IfNeedSave excludes ordinary collisions. A fallen type 2
        // stays down only for this allocation, even in old switch-only slots.
        private bool _hasFallen;
#endif

        public CollidableObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

#if PAL3
            bool completed = _hasFallen;
#elif PAL3A
            var saved = SavedInteraction();
            bool completed = saved?.InteractionAnimationCompleted ?? ObjectInfo.SwitchState == 1;
            // In Q03/N01 #3, SubObj.state blocks further contact even at
            // nine remaining uses. Older slots only retained the final pose.
            ScriptMovementSpecialState = saved?.ScriptMovementSpecialState ?? (completed ? (byte)1 : (byte)0);
#endif
            // Like SceneObj::FillMapRect, start with the upright footprint.
            // Keep one solid box through the animation, including on reload.
            if (ObjectInfo.IsNonBlocking == 0)
            {
                _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
#if PAL3
                if (ObjectInfo.Type == SceneObjectType.Collidable)
#elif PAL3A
                // Contact is consumed before the animation finishes. Restoring
                // that interval must retain the upright object's clearance.
                if (ObjectInfo.Times != 0 || ScriptMovementSpecialState != 0 || completed)
#endif
                    ClipFootprintToPose();
            }

            if (completed && ModelType == SceneObjectModelType.CvdModel)
            {
                CvdModelRenderer cvdModelRenderer = GetCvdModelRenderer();
                cvdModelRenderer.SetCurrentTime(cvdModelRenderer.GetDefaultAnimationDuration());
                ClipFootprintToPose();
            }

            if (CanTrigger)
            {
                _triggerController = sceneObjectGameEntity.AddComponent<BoundsTriggerController>();
                if (_meshCollider == null)
                    _triggerController.SetBounds(GetMeshBounds(), isTrigger: true);
                _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;
            }

            return sceneObjectGameEntity;
        }

#if PAL3
        private bool CanTrigger => !_hasFallen && ObjectInfo.Times != 0;
#elif PAL3A
        private bool CanTrigger => ScriptMovementSpecialState == 0 && ObjectInfo.Times != 0;
#endif

        private void OnPlayerActorEntered(object sender, IGameEntity playerGameEntity)
        {
            if (CanTrigger)
            {
                RequestForInteraction();
            }
        }

        private void ClipFootprintToPose()
        {
            if (_meshCollider == null)
                return;

            // Leave clearance on both sides without lowering the contact height.
            // The settled box may shrink further but must not grow into the exit.
            const float footprintScale = .85f;
            var bounds = GetMeshBounds();
            bounds.size = Vector3.Scale(bounds.size, new Vector3(footprintScale, 1f, footprintScale));
            _meshCollider.ClipToBounds(bounds);
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(ShakeAsync(ctx));

        private IEnumerator ShakeAsync(InteractionContext ctx)
        {
            var trigger = _triggerController;
            if (trigger == null || !CanTrigger || !IsInteractableBasedOnTimesCount())
                yield break;

#if PAL3
            // Type 1 resets after four loops. Neither type changes Info.switch.
            _hasFallen = ObjectInfo.Type == SceneObjectType.Collidable;
            int loops = _hasFallen ? 1 : 4;
#elif PAL3A
            // The native action consumes the contact before the model callback.
            // An interrupted animation must not grant another use on reload.
            ScriptMovementSpecialState = 1;
            ServiceLocator.Instance.Get<SceneStateManager>().SetScriptObjectSpecialState(SceneInfo, ObjectInfo.Id, 1);
            RecordInteraction();
            const int loops = 1;
#endif
            PlaySfxIfAny();
            var renderer = GetCvdModelRenderer();
            yield return renderer.PlayAnimationAsync(1f, loops, 1f, true);
            if (!ReferenceEquals(trigger, _triggerController))
                yield break;
#if PAL3
            if (!_hasFallen)
                renderer.SetCurrentTime(0f);
            else
                ClipFootprintToPose();
#elif PAL3A
            SaveCompletedAnimation();
            ClipFootprintToPose();
#endif

            yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);
            if (!ReferenceEquals(trigger, _triggerController))
                yield break;
            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
        }

        public override void Deactivate()
        {
            if (_triggerController != null)
            {
                _triggerController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _triggerController.Destroy();
                _triggerController = null;
            }

            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

            base.Deactivate();
        }
    }
}
