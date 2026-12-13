// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Services;
    using Engine.Core.Abstraction;
    using Data;
    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.SavingPoint)]
    public sealed class SavingPointObject : SceneObject
    {
        public SavingPointObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity entity = base.Activate(resourceProvider, tintColor);
            entity.AddComponent<SceneObjectMeshCollider>();
            return entity;
        }

        internal bool IsInteracting
        {
            get; private set;
        }

        internal int GetInteractionLayer(GameScene scene)
        {
            // The upper saving point in PAL3A M11/4 is recorded on the empty
            // lower floor. Keep the native allocation and save data unchanged.
            var map = scene.GetTilemap();
            return map.GetLayerCount() > 1
                ? map.GetStaticObjectLayer(GetGameEntity().Transform.Position, ObjectInfo.LayerIndex)
                : ObjectInfo.LayerIndex;
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            if (!IsActivated || IsInteracting || ObjectInfo.Times == 0)
                return false;
            var scene = ServiceLocator.Instance.Get<SceneManager>().GetCurrentScene();
            int actor = ServiceLocator.Instance.Get<GamePlay.PlayerActorManager>().GetPlayerActorId();
            IGameEntity player = scene?.GetActorGameEntity(actor);
            return player != null && player.GetComponent<Actor.Controllers.ActorMovementController>().GetCurrentLayerIndex() ==
                GetInteractionLayer(scene) && GamePlay.SavingPointInteractionRules.IsNearForSpace(
                player.Transform.Position, GetGameEntity().Transform.Position, player.Transform.Forward);
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => false;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (!ctx.StartedByPlayer || ctx.InitObjectId != ObjectInfo.Id || !IsActivated || IsInteracting || ObjectInfo.Times == 0)
                yield break;
            IsInteracting = true;
            try
            {
                yield return ServiceLocator.Instance.Get<GamePlay.PlayerGamePlayManager>().ApproachSavingPointAsync(this, ctx);
            }
            finally
            {
                IsInteracting = false;
            }
        }
    }
}
