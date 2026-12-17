// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
#if PAL3A
    using Actor.Controllers;
    using Engine.Services;
    using GameSystems.Team;
#endif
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
    using Rendering.Renderer;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.PiranhaFlower)]
    public sealed class PiranhaFlowerObject : SceneObject
    {
        private TilemapTriggerController _triggerController;

        public PiranhaFlowerObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

#if PAL3A
            if (ModelType == SceneObjectModelType.CvdModel && SavedAnimationCompleted() == true)
            {
                var renderer = GetCvdModelRenderer();
                renderer.SetCurrentTime(renderer.GetDefaultAnimationDuration());
            }
#endif
            _triggerController = sceneObjectGameEntity.AddComponent<TilemapTriggerController>();
            _triggerController.Init(ObjectInfo.TileMapTriggerRect, ObjectInfo.LayerIndex);
            _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;

            return sceneObjectGameEntity;
        }

        private void OnPlayerActorEntered(object sender, (int x, int y) tilePosition)
        {
            RequestForInteraction();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(TransportAsync(ctx));

        private IEnumerator TransportAsync(InteractionContext ctx)
        {
            var trigger = _triggerController;
            if (trigger == null || ObjectInfo.Times == 0)
                yield break;

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            Pal3.Instance.Execute(new ActorActivateCommand(ActorConstants.PlayerActorVirtualID, 0));
            bool delivered = false;
            try
            {
                Pal3.Instance.Execute(new CameraFocusOnSceneObjectCommand(ObjectInfo.Id));

                PlaySfx("wg008");

                // Unloading the room cancels the animation. Its caller can still
                // resume after a different room has taken over the player and camera.
#if PAL3
                yield return GetCvdModelRenderer().PlayAnimationAsync(2f, 1, 0.5f, true);

                if (!ReferenceEquals(trigger, _triggerController))
                    yield break;

                int portalToFlowerObjectId = ObjectInfo.Parameters[2];

                Pal3.Instance.Execute(new CameraFocusOnSceneObjectCommand(portalToFlowerObjectId));

                SceneObject portalToFlowerObject = ctx.CurrentScene.GetSceneObject(portalToFlowerObjectId);

                if (portalToFlowerObject?.IsActivated != true)
                    yield break;
                var destination = portalToFlowerObject.GetGameEntity();
                CvdModelRenderer portalToFlowerObjectCvdModelRenderer = portalToFlowerObject.GetCvdModelRenderer();

                // Skip part of the animation, start from 80% of the animation
                portalToFlowerObjectCvdModelRenderer.SetCurrentTime(
                    portalToFlowerObjectCvdModelRenderer.GetDefaultAnimationDuration() * 0.80f);

                // Play reverse animation on portal to flower object
                yield return portalToFlowerObjectCvdModelRenderer.PlayAnimationAsync(-2f, 1, 1f, false);

                if (!ReferenceEquals(trigger, _triggerController) || !ReferenceEquals(destination, portalToFlowerObject.GetGameEntity()))
                    yield break;

                IsInteractableBasedOnTimesCount();
                Pal3.Instance.Execute(new ActorActivateCommand(ActorConstants.PlayerActorVirtualID, 1));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(ActorConstants.PlayerActorVirtualID,
                        ObjectInfo.Parameters[0],
                        ObjectInfo.Parameters[1]));
                var player = ctx.PlayerActorGameEntity.Transform;
                Vector3 exit = player.Position - destination.Transform.Position;
                exit.y = 0f;
                if (exit.sqrMagnitude > 0.0001f)
                    player.Forward = exit.normalized;
                delivered = true;
#elif PAL3A
                yield return GetCvdModelRenderer().PlayAnimationAsync(1.9f, 1, 1f, true);

                if (!ReferenceEquals(trigger, _triggerController))
                    yield break;

                IsInteractableBasedOnTimesCount();
                RecordInteraction();
                SaveCompletedAnimation();
                Vector3 worldPosition = new GameBoxVector3(
                        ObjectInfo.Parameters[0],
                        0f,
                        ObjectInfo.Parameters[1]).ToUnityPosition();

                Pal3.Instance.Execute(new ActorActivateCommand(ActorConstants.PlayerActorVirtualID, 1));
                Pal3.Instance.Execute(new ActorSetWorldPositionCommand(ActorConstants.PlayerActorVirtualID, worldPosition.x, worldPosition.z));
                delivered = true;

                // PAL3A Obj_Hurt(0.05f, 1, 1) affects only the controlled actor.
                int leader = ctx.PlayerActorGameEntity.GetComponent<ActorController>().GetActor().Id;
                var progress = ServiceLocator.Instance.Get<PlayerProgressManager>();
                var (hp, maximum) = progress.GetHp(leader);
                int remaining = System.Math.Max(1, (int)(hp - maximum * .05f));
                progress.Execute(new ActorSetAttributeValueCommand(leader, 0, remaining));
                Pal3.Instance.PlayFieldHurtVoice(leader);
                Pal3.Instance.ShowFieldDamage(ctx.PlayerActorGameEntity, hp - remaining);
#endif
            }
            finally
            {
                // A script can hide a flower without unloading the scene.
                // Undo only our own disappearance, never the next room's.
                if (IsCurrentRoom(ctx))
                {
                    if (!delivered)
                        Pal3.Instance.Execute(new ActorActivateCommand(ActorConstants.PlayerActorVirtualID, 1));
                    ResetCamera();
                }
            }
#if PAL3A
            // PAL3A M08 pairs share a group, not a link ID. The return flower
            // can be hidden in an imported archive. Keep its own animation
            // and counter when it reappears, and retire only the source.
            foreach (var other in ctx.CurrentScene.GetAllSceneObjects().Values)
            {
                if (other is PiranhaFlowerObject && other.ObjectInfo.Id != ObjectInfo.Id &&
                    other.ObjectInfo.LinkedObjectGroupId == ObjectInfo.LinkedObjectGroupId)
                    ctx.CurrentScene.SetNativeMechanismActivation(other, true);
            }
            ctx.CurrentScene.SetNativeMechanismActivation(this, false);
#endif
        }

        public override void Deactivate()
        {
            if (_triggerController != null)
            {
                _triggerController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _triggerController.Destroy();
                _triggerController = null;
            }

            base.Deactivate();
        }
    }
}
