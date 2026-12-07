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
    using Core.Primitives;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using State;

    [ScnSceneObject(SceneObjectType.Chest)]
    public sealed partial class ChestObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 3f;

        private SceneObjectMeshCollider _meshCollider;

        public ChestObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
#if PAL3A
            ConfigureNativeChest(null);
#endif
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            return IsActivated && distance < MAX_INTERACTION_DISTANCE;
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
            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
#if PAL3A
            SynchronizeNativeChestPose();
#endif
            return sceneObjectGameEntity;
        }

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
#if PAL3A
            if (UsesNativeChest)
            {
                yield return InteractNativeChest41Async(ctx);
                yield break;
            }
#endif
            if (!IsInteractableBasedOnTimesCount())
                yield break;

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
            Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                    ActorConstants.ActionToNameMap[ActorActionType.Check], 1));

            PlaySfx("wg011");

            if (ModelType == SceneObjectModelType.CvdModel)
                yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);

#if PAL3A
            RememberLegacyChestCompletion(2);
            ServiceLocator.Instance.Get<SceneStateManager>().SetChestState(SceneInfo, ObjectInfo.Id, 2);
#endif
            ChangeAndSaveActivationState(false);
            ExecuteScriptIfAny();

            for (int i = 0; i < 4; i++)
            {
                if (ObjectInfo.Parameters[i] != 0)
                {
                    Pal3.Instance.Execute(new InventoryAddItemCommand(ObjectInfo.Parameters[i], 1));
                }
            }

#if PAL3A
            if (ObjectInfo.Parameters[5] != 0) // money
            {
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(ObjectInfo.Parameters[5]));
            }
#endif

            PlaySfx("wa006");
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
