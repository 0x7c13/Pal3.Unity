// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Actor.Controllers;
    using Common;
    using Core.Contract.Enums;
    using Core.Contract.Constants;
    using Engine.Extensions;
    using Core.DataReader.Scn;
    using Engine.Services;
    using GameSystems.Special;
    using Script;

    [ScnSceneObject(SceneObjectType.WishPool)]
    public sealed class WishPoolObject : SceneObject
    {
        public WishPoolObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo, hasModel: false)
        {
        }

        public override UnityEngine.Bounds GetRendererBounds()
        {
            UnityEngine.Vector3 a = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(ObjectInfo.GameBoxBoundsMin);
            UnityEngine.Vector3 b = Engine.Extensions.UnityPrimitivesConvertor.ToUnityPosition(ObjectInfo.GameBoxBoundsMax);
            return new UnityEngine.Bounds((a + b) * .5f, UnityEngine.Vector3.one);
        }

        // Released init.scs defines global index 9 as g_binhua. Q02 script
        // 1101 sets it after ZiXuan's wish-pool scene, independently of flight.
        private static bool IsUnlocked => ServiceLocator.Instance.Get<IUserVariableStore<ushort, int>>().Get(0x8009) != 0;

        public override bool IsDirectlyInteractable(float distance) => IsUnlocked && IsActivated && distance < 5f && IsOnPlayerNavigationLayer() &&
            !ServiceLocator.Instance.Get<CraftingManager>().WishPoolRewardClaimed;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (IsUnlocked && ctx.StartedByPlayer && ctx.InitObjectId == ObjectInfo.Id &&
                ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>().GetCurrentLayerIndex() == ObjectInfo.LayerIndex)
            {
                UnityEngine.Vector3 direction = GetRendererBounds().center - ctx.PlayerActorGameEntity.Transform.Position;
                direction.y = 0f;
                if (direction.sqrMagnitude > .0001f)
                    ctx.PlayerActorGameEntity.Transform.Forward = direction.normalized;
                yield return ctx.PlayerActorGameEntity.GetComponent<ActorActionController>()
                    .PerformActionAsync(ActorConstants.ActionToNameMap[ActorActionType.Check]);
                if (IsActivated && !ctx.PlayerActorGameEntity.IsNullOrDisposed())
                    ServiceLocator.Instance.Get<CraftingManager>().OpenWishPool(this, ctx.PlayerActorGameEntity);
            }
        }
    }
}
#endif
