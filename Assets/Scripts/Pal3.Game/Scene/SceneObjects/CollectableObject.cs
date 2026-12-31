// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Command;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Services;
    using GameSystems.Inventory;

    [ScnSceneObject(SceneObjectType.Collectable)]
    public sealed class CollectableObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 3.8f;

        internal float InteractionReach => Patch.PickupReach(ObjectInfo) ?? MAX_INTERACTION_DISTANCE;

        internal UnityEngine.Bounds GetInteractionBounds() =>
            Patch.PickupBounds(ObjectInfo, GetRendererBounds());

        public CollectableObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo, hasModel: objectInfo.Parameters[1] != 1)
        {
        }

        public override bool IsDirectlyInteractable(float distance) =>
            CanCollectReward && distance < InteractionReach && !OwnsHiddenTreasure;

        internal bool IsAvailableHiddenTreasure => ObjectInfo.Parameters[1] == 1 && CanCollectReward && !OwnsHiddenTreasure;

        private bool OwnsHiddenTreasure => ObjectInfo.Parameters[1] == 1 &&
            ServiceLocator.Instance.Get<InventoryManager>().GetQuantity(ObjectInfo.Parameters[0]) > 0;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // Only a direct investigation (native touch 1) grants the item.
            // Scripted and linked touches must not advance the pickup quest.
            if (!ctx.StartedByPlayer || ctx.InitObjectId != ObjectInfo.Id || !CanCollectReward || OwnsHiddenTreasure)
                yield break;
#if PAL3A
            // Q09/SN01C #3 runs script 3014 before handing over item 6649.
            // A second interaction must not run that quest step again.
            if (ObjectInfo.ScriptId != ScriptConstants.InvalidScriptId)
            {
                yield return RunExclusiveInteraction(CollectAfterScriptAsync());
                yield break;
            }
#endif
            Collect();
        }

#if PAL3A
        private IEnumerator CollectAfterScriptAsync()
        {
            var entity = GetGameEntity();
            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
            if (ReferenceEquals(entity, GetGameEntity()))
                Collect();
        }
#endif

        private void Collect()
        {
#if PAL3
            if (!CheckPickupCapacity())
                return;
#endif
            if (!TryCollectReward())
                return;

            int itemId = ObjectInfo.Parameters[0];
            if (itemId != 0) // Game item
            {
                Pal3.Instance.Execute(new InventoryAddItemCommand(itemId, 1));
            }

            // Money is independent of the item (Q09/BN01A #2 grants both).
            // Parameter 1 equal to one marks an antique, not one coin.
            if (ObjectInfo.Parameters[1] != 0 && ObjectInfo.Parameters[1] != 1)
            {
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(ObjectInfo.Parameters[1]));
            }
            else if (ObjectInfo.Parameters[2] != 0)
            {
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(ObjectInfo.Parameters[2]));
            }
        }
    }
}
