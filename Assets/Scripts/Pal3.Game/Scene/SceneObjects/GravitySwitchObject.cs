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
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GameSystems.Team;
    using State;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.GravitySwitch)]
    public sealed class GravitySwitchObject : SceneObject
    {
        // Type 29 moves seven GameBox units, unlike the five-unit type 33
        // pedal. Both the live animation and restored resting pose use this step.
        private const float GAME_BOX_DROP = 7f;
        private const float DESCENDING_ANIMATION_DURATION = 2.5f;

        private StandingPlatformController _platformController;
        private bool _pendingStep;

        private readonly TeamManager _teamManager;

        public GravitySwitchObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _teamManager = ServiceLocator.Instance.Get<TeamManager>();
        }

        internal void RestoreLegacyDepression(ScnObjectInfo authored, SceneObjectStateOverride state)
        {
            // Older imports kept the native seven-unit drop but lost the completed
            // flag. The remake lowers a spent plate from its resting position in Activate.
            var origin = authored.GameBoxPosition;
            var info = ObjectInfo;
            var saved = info.GameBoxPosition;
            const float tolerance = .01f;
            if (MathF.Abs(saved.X - origin.X) > tolerance || MathF.Abs(saved.Z - origin.Z) > tolerance ||
                MathF.Abs(saved.Y - origin.Y + GAME_BOX_DROP) > tolerance || (info.Times != authored.Times && info.Times != 0))
                return;

            state.TimesCount = 0;
            state.GameBoxPosition = origin;
            info.Times = 0;
            info.GameBoxPosition = origin;
            ObjectInfo = info;
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // wz06.cvd
            Bounds bounds = new()
            {
                center = new Vector3(0f, 0.8f, 0f),
                size = new Vector3(4f, 1f, 4f),
            };

            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);
            _platformController.OnPlayerActorEntered += OnPlayerActorEntered;

            // Set to final position if it is already activated
            if (ObjectInfo.Times == 0)
            {
                Vector3 finalPosition = sceneObjectGameEntity.Transform.Position;
                finalPosition.y -= GAME_BOX_DROP.ToUnityYPosition();
                sceneObjectGameEntity.Transform.Position = finalPosition;
            }

            return sceneObjectGameEntity;
        }

        private void OnPlayerActorEntered(object sender, IGameEntity playerActorGameEntity)
        {
            if (_pendingStep || ObjectInfo.Times == 0)
                return;

            // Check if total team members are equal to or greater than required headcount
            if (_teamManager.GetActorsInTeam().Count >= ObjectInfo.Parameters[0])
            {
                _pendingStep = true;
                RequestForInteraction();
            }
            else
            {
                Pal3.Instance.Execute(new UIDisplayNoteCommand("重量不足，无法激活"));
            }
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (!IsActivated || HasPendingMotion)
                yield break;
            var owner = GetGameEntity();
            try
            {
                yield return PressAsync(ctx, owner);
            }
            finally
            {
                if (ReferenceEquals(owner, GetGameEntity()))
                    _pendingStep = false;
            }
        }

        private IEnumerator PressAsync(InteractionContext ctx, IGameEntity gravityTriggerEntity)
        {
            using var motion = new PendingMotion(this);
            Vector3 platformPosition = _platformController.Transform.Position;
            Vector3 actorStandingPosition = new(
                platformPosition.x,
                _platformController.GetPlatformHeight(),
                platformPosition.z);

            ActorMovementController actorMovementController = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();

            yield return actorMovementController.MoveDirectlyToAsync(actorStandingPosition, 0, true);

            if (!ReferenceEquals(gravityTriggerEntity, GetGameEntity()))
                yield break;
            PlaySfx("we026");

            yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);

            if (!ReferenceEquals(gravityTriggerEntity, GetGameEntity()))
                yield break;
            PlaySfx("wg005");

            Vector3 finalPosition = gravityTriggerEntity.Transform.Position;
            finalPosition.y -= GAME_BOX_DROP.ToUnityYPosition();
            yield return gravityTriggerEntity.Transform.MoveAsync(finalPosition,
                DESCENDING_ANIMATION_DURATION,
                AnimationCurveType.Sine);

            if (!ReferenceEquals(gravityTriggerEntity, GetGameEntity()))
                yield break;

            motion.Commit();
            if (_pendingStep)
            {
                _pendingStep = false;
                // M24/3 marks a single-use gravity switch as unlimited.
                if (ObjectInfo.Times == INFINITE_TIMES_COUNT)
                {
                    var updatedInfo = ObjectInfo;
                    updatedInfo.Times = 1;
                    ObjectInfo = updatedInfo;
                }
                if (!IsInteractableBasedOnTimesCount())
                    yield break;
            }

            // A linked bridge may still be moving the camera or animating when
            // its room unloads. Stop the nested interaction before its next tick.
            yield return GamePlay.PlayerGamePlayManager.RunInteractionAsync(
                ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId),
                () => !ReferenceEquals(gravityTriggerEntity, GetGameEntity()));
            if (ReferenceEquals(gravityTriggerEntity, GetGameEntity()))
                ExecuteScriptIfAny();
        }

        public override void Deactivate()
        {
            _pendingStep = false;
            if (_platformController != null)
            {
                _platformController.OnPlayerActorEntered -= OnPlayerActorEntered;
                _platformController.Destroy();
                _platformController = null;
            }

            base.Deactivate();
        }
    }
}

#endif
