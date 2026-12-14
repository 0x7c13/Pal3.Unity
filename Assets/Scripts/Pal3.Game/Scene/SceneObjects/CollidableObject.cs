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

    using Color = Core.Primitives.Color;

    #if PAL3
    [ScnSceneObject(SceneObjectType.Collidable)]
    #endif
    [ScnSceneObject(SceneObjectType.Shakeable)]
    public sealed class CollidableObject : SceneObject
    {
        private BoundsTriggerController _triggerController;
        private SceneObjectMeshCollider _meshCollider;

        public CollidableObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        private bool BlocksAfterFall()
        {
#if PAL3
            // In the Leizhou training hall the fallen quiver spans the only
            // exit behind the rack. Keep the upright collision and animation.
            if (ObjectInfo.Id == 3 && SceneInfo.Is("q09", "cn12"))
                return false;
#endif
            return ObjectInfo.IsNonBlocking == 0;
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
        {
            if (IsActivated) return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Don't add a trigger if the object is already collided (SwitchState sets to 1).
            if (ObjectInfo.SwitchState == 0)
            {
                _triggerController = sceneObjectGameEntity.AddComponent<BoundsTriggerController>();
                _triggerController.SetBounds(GetMeshBounds(), ObjectInfo.IsNonBlocking == 1);
                _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;
                _triggerController.OnPlayerActorExited += OnPlayerActorExited;
            }
            else if (ObjectInfo.SwitchState == 1)
            {
                if (ModelType == SceneObjectModelType.CvdModel)
                {
                    CvdModelRenderer cvdModelRenderer = GetCvdModelRenderer();
                    cvdModelRenderer.SetCurrentTime(cvdModelRenderer.GetDefaultAnimationDuration());
                }

                if (BlocksAfterFall())
                {
                    _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
                }
            }

            return sceneObjectGameEntity;
        }

        private void OnPlayerActorEntered(object sender, IGameEntity playerGameEntity)
        {
            if (ObjectInfo.SwitchState == 0)
            {
                RequestForInteraction();
            }
        }

        private void OnPlayerActorExited(object sender, IGameEntity playerGameEntity)
        {
            if (ObjectInfo.SwitchState == 1 && BlocksAfterFall())
            {
                if (_meshCollider == null)
                {
                    _meshCollider = GetGameEntity().AddComponent<SceneObjectMeshCollider>();
                }
            }
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (ObjectInfo.SwitchState == 1) yield break;

            if (!IsInteractableBasedOnTimesCount()) yield break;

            FlipAndSaveSwitchState();

            PlaySfxIfAny();

            yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);

            yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);

            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();

            // Reset colliders since bounds may change after animation.
            // isTrigger should depend on the object's IsNonBlocking flag
            // but here we just set it to true to avoid the player from
            // getting stuck in the object after the animation.
            _triggerController.SetBounds(GetMeshBounds(), isTrigger: true);

            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }
        }

        public override void Deactivate()
        {
            if (_triggerController != null)
            {
                _triggerController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _triggerController.OnPlayerActorExited -= OnPlayerActorExited;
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