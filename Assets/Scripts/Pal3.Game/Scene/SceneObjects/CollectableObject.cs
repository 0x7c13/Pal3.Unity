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

        // Furniture and NPCs block closer approaches. The nearest connected tiles
        // are about 3.9–4.6 units from the mesh or hidden investigation box.
        // Keep the longer reach local so nearby pickups cannot steal a jump.
        private bool IsBehindFurniture => (ObjectInfo.Id, ObjectInfo.Parameters[0]) switch
        {
#if PAL3
            (3, 6005) => SceneInfo.Is("q01", "bn07") && ObjectInfo.Parameters[1] == 1,
            (1, 6206) => SceneInfo.Is("q05", "n14"),
            (2, 6212) => SceneInfo.Is("q05", "n14a"),
            (2, 6231) => SceneInfo.Is("q09", "cn02b"),
            (2, 6202) => SceneInfo.Is("q16", "n02c"),
            (4, 6230) => SceneInfo.Is("q16", "n09"),
            (2, 6211) => SceneInfo.Is("q13", "n01a"),
#elif PAL3A
            (2, 6341) => SceneInfo.Is("q01", "n01"),
            (2, 6331) => SceneInfo.Is("q02", "hn05"),
            (2, 6406) => SceneInfo.Is("q09", "bn02b"),
#endif
            _ => false
        };

        // PAL3 SceneObj::Common_DistRestrict allows nine 12-GB role radii.
        internal float InteractionReach => IsBehindFurniture ? 9f * 12f / 20f : MAX_INTERACTION_DISTANCE;

#if PAL3
        internal bool IsYuzhouJadeCup => IsBehindFurniture && ObjectInfo.Parameters[1] == 1;
#endif

        internal UnityEngine.Bounds GetInteractionBounds()
        {
            var bounds = GetRendererBounds();
#if PAL3
            // The guiding bee hangs eight units above its only floor. Let
            // the player inspect it from below without moving its mesh.
            if (ObjectInfo.Id == 9 && ObjectInfo.Parameters[0] == 6401 && SceneInfo.Is("q10", "q10"))
                bounds.Encapsulate(bounds.center - UnityEngine.Vector3.up * 8f);
#endif
            return bounds;
        }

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
