// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Actor.Controllers;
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
    using Script.Waiter;
    using Engine.Extensions;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.SpecialSwitch)]
    public sealed class SpecialSwitchObject : SceneObject
    {
        private const float MAX_INTERACTION_DISTANCE = 4f;

        private SceneObjectMeshCollider _meshCollider;

        public SpecialSwitchObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Add collider to block player, also make the bounds of the collider a little bit bigger
            // to make sure the player can't walk through the collider
            Vector3 boundsSizeOffset = (PlayerActorId)ObjectInfo.Parameters[0] switch
            {
                PlayerActorId.JingTian => new Vector3(1.5f, 0f, 1.5f),
                PlayerActorId.XueJian => new Vector3(1f, 0f, 1f),
                PlayerActorId.LongKui => new Vector3(2.5f, 0f, 2.5f),
                PlayerActorId.ZiXuan => new Vector3(0.8f, 0f, 0.8f),
                // The player's capsule already supplies the clearance around
                // timber. Inflating both neighbours seals a one-stump opening.
                PlayerActorId.ChangQing => Vector3.zero,
                _ => Vector3.one
            };

            if (GraphicsEffectType == GraphicsEffectType.PoisonFog)
                boundsSizeOffset = Vector3.zero;

            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();
            _meshCollider.Init(boundsSizeOffset);

            return sceneObjectGameEntity;
        }

        public override bool IsDirectlyInteractable(float distance)
        {
            return IsActivated && ObjectInfo.Times != 0 && distance < MAX_INTERACTION_DISTANCE;
        }

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (!IsActivated || ObjectInfo.Times == 0 || !IsCurrentRoom(ctx))
                yield break;

            var owner = GetGameEntity();
            bool IsCurrent() => IsCurrentRoom(ctx) && IsActivated && ReferenceEquals(owner, GetGameEntity());
            var actor = ctx.PlayerActorGameEntity.GetComponent<ActorController>();
            PlayerActorId actorId = (PlayerActorId)actor.GetActor().Id;

            if (!Enum.IsDefined(typeof(PlayerActorId), actorId))
                yield break;

            // Only specified actor can interact with this object
            if ((int)actorId != ObjectInfo.Parameters[0])
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("我不能打开这个机关..."));
                yield break;
            }

            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
            Pal3.Instance.Execute(new PlayerActorLookAtSceneObjectCommand(ObjectInfo.Id));
            var action = ctx.PlayerActorGameEntity.GetComponent<VertexAnimationActorActionController>();
            if (action == null)
                yield break;
            var skill = new WaitUntilCanceled();
            action.PerformAction(ActorActionType.Skill, overwrite: true, loopCount: 1, waiter: skill);
            while (IsCurrent() && actor != null && actor.IsActive && skill.ShouldWait())
                yield return null;

            if (!IsCurrent() || actor == null || !actor.IsActive || action == null || !action.DidFinishAction(skill))
                yield break;

            string sfxName = actorId switch
            {
                PlayerActorId.JingTian => "we026",
                PlayerActorId.XueJian => "we027",
                PlayerActorId.LongKui => "we028",
                PlayerActorId.ZiXuan => "we029",
                PlayerActorId.ChangQing => "we030",
                _ => string.Empty
            };

            if (!string.IsNullOrEmpty(sfxName))
            {
                PlaySfx(sfxName);
            }

            if (ModelType == SceneObjectModelType.CvdModel)
            {
                yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);
                if (!IsCurrent())
                    yield break;
            }

            if (GraphicsEffectType == GraphicsEffectType.PoisonFog &&
                GetGameEntity().GetComponent<Effect.PoisonFogEffect>() is { } fog)
                yield return fog.DissipateAsync();

            // Native type 12 spends finite uses and clears Info.active without
            // script 85. Commit both on completion so canceling the animation
            // cannot leave a blocking model with no remaining use.
            if (IsCurrent() && IsInteractableBasedOnTimesCount())
                ctx.CurrentScene.SetNativeMechanismActivation(this, false);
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

#endif
