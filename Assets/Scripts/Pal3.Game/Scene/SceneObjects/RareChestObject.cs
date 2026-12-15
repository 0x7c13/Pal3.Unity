// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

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
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using State;

    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.RareChest)]
    public sealed partial class RareChestObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 3f;

        private SceneObjectMeshCollider _meshCollider;

        public RareChestObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
#if PAL3A
            ConfigureNativeChest(null);
#endif
        }

        public override bool IsDirectlyInteractable(float distance)
        {
#if PAL3
            return IsActivated && distance < MAX_INTERACTION_DISTANCE && !_pal3Opening && !Pal3ChestCompleted &&
                GetPal3FailureCount(ServiceLocator.Instance.Get<SceneStateManager>()) < 3;
#elif PAL3A
            if (UsesNativeChest)
                return IsActivated && distance < 600f / 20f && NativeChestRecord.SubState == 0 && NativeChestRecord.SubBoxState != 3;
            return IsActivated && distance < MAX_INTERACTION_DISTANCE;
#endif
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() =>
#if PAL3A
            !UsesNativeChest;
#elif PAL3
            true;
#endif

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);
#if PAL3
            _pal3Tint = tintColor;
            if (Pal3ChestCompleted)
                HoldFinalPal3ChestFrame();
            else
                _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
#elif PAL3A
            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
            SynchronizeNativeChestPose();
#endif
            return sceneObjectGameEntity;
        }

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
#if PAL3A
            if (UsesNativeChest)
            {
                EnqueueNativeRareChestInteraction(ctx);
                yield break;
            }
#endif
#if PAL3
            yield return InteractPal3RareChestAsync(ctx);
            yield break;
#elif PAL3A
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
            Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                    ActorConstants.ActionToNameMap[ActorActionType.Check], 1));

            PlaySfx("wg011");

            if (ModelType == SceneObjectModelType.CvdModel)
            {
                yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);
            }

            for (int i = 0; i < 6; i++)
            {
                if (ObjectInfo.Parameters[i] != 0)
                {
                    Pal3.Instance.Execute(new InventoryAddItemCommand(ObjectInfo.Parameters[i], 1));
                }
            }

#if PAL3A
            RememberLegacyChestCompletion(1);
            ServiceLocator.Instance.Get<SceneStateManager>().SetChestState(SceneInfo, ObjectInfo.Id, 1);
#endif
            ChangeAndSaveActivationState(false);
#endif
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
