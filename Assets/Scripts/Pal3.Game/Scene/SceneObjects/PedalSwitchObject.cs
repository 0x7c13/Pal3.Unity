// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using Actor.Controllers;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using State;

    using Bounds = UnityEngine.Bounds;
    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.PedalSwitch)]
    public sealed class PedalSwitchObject : SceneObject
    {
        private const float GAME_BOX_DROP = 5f;
        private const float DESCENDING_ANIMATION_DURATION = 2f;

        private StandingPlatformController _platformController;

        private readonly GameStateManager _gameStateManager;

        private bool _isInteractionInProgress;

        public PedalSwitchObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _gameStateManager = ServiceLocator.Instance.Get<GameStateManager>();
        }

        internal void RestoreLegacyDepression(ScnObjectInfo authored)
        {
            // Both games restore type 33 directly from Info.pos, which already
            // includes the last step. Remake slots with only a use count need this
            // reconstruction. Use the SCN once, never a retained display pose.
            var info = ObjectInfo;
            info.GameBoxPosition.Y = authored.GameBoxPosition.Y - GAME_BOX_DROP;
            ObjectInfo = info;
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            Bounds bounds = GetMeshBounds();

#if PAL3
            if (SceneInfo.IsCity("m11") &&
                ObjectInfo.Name.Equals("_h1.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.2f, 0f),
                    size = new Vector3(3f, 0.5f, 3f),
                };
            }
            else if ((SceneInfo.Is("m15", "2") || SceneInfo.Is("m15", "3")) &&
                ObjectInfo.Name.Equals("_c.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.2f, -0.5f),
                    size = new Vector3(3.5f, 0.5f, 6f),
                };
            }
#endif

            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);
            _platformController.OnPlayerActorEntered += OnPlayerActorEntered;

            return sceneObjectGameEntity;
        }

        private void OnPlayerActorEntered(object sender, IGameEntity playerActorGameEntity)
        {
            // Prevent duplicate triggers
            if (_gameStateManager.GetCurrentState() != GameState.Gameplay)
                return;

            if (_isInteractionInProgress || ObjectInfo.Times == 0)
                return;
            _isInteractionInProgress = true;

            RequestForInteraction();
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
                    _isInteractionInProgress = false;
            }
        }

        private IEnumerator PressAsync(InteractionContext ctx, IGameEntity pedalSwitchEntity)
        {
            using var motion = new PendingMotion(this);
            Vector3 platformCenterPosition = _platformController.GetCollider().bounds.center;
            Vector3 actorStandingPosition = new(
                platformCenterPosition.x,
                _platformController.GetPlatformHeight(),
                platformCenterPosition.z);

            ActorMovementController actorMovementController = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();

            yield return actorMovementController.MoveDirectlyToAsync(actorStandingPosition, 0, true);

            if (!ReferenceEquals(pedalSwitchEntity, GetGameEntity()))
                yield break;

            // Play descending animation
            Vector3 finalPosition = pedalSwitchEntity.Transform.Position;
            finalPosition.y -= GAME_BOX_DROP.ToUnityYPosition();

            yield return pedalSwitchEntity.Transform.MoveAsync(finalPosition,
                DESCENDING_ANIMATION_DURATION,
                AnimationCurveType.Sine);

            if (!motion.IsCurrent)
                yield break;

            bool CommitStep()
            {
                // Only a physical step consumes a use. A scripted move
                // may have supplied a different starting height.
                if (!motion.IsCurrent || (_isInteractionInProgress && !IsInteractableBasedOnTimesCount()))
                    return false;
                motion.Commit();
                if (_isInteractionInProgress && ObjectInfo.Times == 0)
                    SaveCurrentPosition(updateAnchor: true);
#if PAL3A
                // The original flips before running the plate script.
                FlipAndSaveSwitchState();
#endif
                return true;
            }

#if PAL3A
            // M07/1 has no plate script. Its one use buys the linked
            // teapot's tilt and route script. Keep the plate retryable
            // until the pot reaches its endpoint, even on a display toggle.
            if (_isInteractionInProgress &&
                ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId) is TeapotObject pot)
            {
                yield return GamePlay.PlayerGamePlayManager.RunInteractionAsync(
                    pot.TiltFromPlateAsync(CommitStep), () => !ReferenceEquals(pedalSwitchEntity, GetGameEntity()));
                yield break;
            }
#endif
            if (!CommitStep())
                yield break;

            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
            if (ReferenceEquals(pedalSwitchEntity, GetGameEntity()))
                yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, ObjectInfo.LinkedObjectId);
        }

        public override void Deactivate()
        {
            _isInteractionInProgress = false;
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
