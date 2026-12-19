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
#if PAL3
            return CanCollectReward && distance < MAX_INTERACTION_DISTANCE;
#elif PAL3A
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
            if (RewardCollected)
            {
                var model = GetCvdModelRenderer();
                if (model != null)
                    model.SetCurrentTime(model.GetDefaultAnimationDuration());
                return sceneObjectGameEntity;
            }
#endif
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
                return InteractNativeChest41Async(ctx);
#endif
            // Reward and use are committed after the animation. Until then
            // a second request must not restart the same model playback.
            return RunExclusiveInteraction(OpenChestAsync());
        }

        private IEnumerator OpenChestAsync()
        {
#if PAL3A
            if (!IsActivated || ObjectInfo.Times == 0)
                yield break;
#elif PAL3
            // Leave the chest closed so the player can make room and try again.
            if (!CanCollectReward || !CheckPickupCapacity())
                yield break;
#endif
            var entity = GetGameEntity();

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
            Pal3.Instance.Execute(new ActorPerformActionCommand(ActorConstants.PlayerActorVirtualID,
                    ActorConstants.ActionToNameMap[ActorActionType.Check], 1));

            PlaySfx("wg011");

            if (ModelType == SceneObjectModelType.CvdModel)
                yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);

            if (!ReferenceEquals(entity, GetGameEntity()))
                yield break;
#if PAL3A
            // A legacy override has no native chest record. Commit both
            // the use and the switch only if this opening still owns the box.
            if (!IsInteractableBasedOnTimesCount())
                yield break;
            FlipAndSaveSwitchState();
            RememberLegacyChestCompletion(2);
            ServiceLocator.Instance.Get<SceneStateManager>().SetChestState(SceneInfo, ObjectInfo.Id, 2);
            ChangeAndSaveActivationState(false);
            ExecuteScriptIfAny();

            for (int i = 0; i < 4; i++)
            {
                if (ObjectInfo.Parameters[i] != 0)
                {
                    Pal3.Instance.Execute(new InventoryAddItemCommand(ObjectInfo.Parameters[i], 1));
                }
            }

            if (ObjectInfo.Parameters[5] != 0) // money
            {
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(ObjectInfo.Parameters[5]));
            }
#elif PAL3
            CollectSmallChest();
#endif
        }

#if PAL3
        // Both normal inspection and boat contact consume the same SubObj.
        // Parameter 2 is money in PAL3, not another item ID.
        internal void CollectSmallChest()
        {
            if (!TryCollectReward())
                return;
            ExecuteScriptIfAny();
            // Boat contact skips OpenChestAsync. Report a full stack only after
            // the one-shot contact has been consumed, never on every boat step.
            if (ObjectInfo.Parameters[0] != 0 && CheckPickupCapacity())
                Pal3.Instance.Execute(new InventoryAddItemCommand(ObjectInfo.Parameters[0], 1));
            if (ObjectInfo.Parameters[2] != 0)
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(ObjectInfo.Parameters[2]));
        }
#endif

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
