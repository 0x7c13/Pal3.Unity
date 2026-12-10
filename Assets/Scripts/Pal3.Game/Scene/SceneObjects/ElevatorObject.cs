// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Actor.Controllers;
    using Camera;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Services;
    using GamePlay;
    using State;

    using Color = Core.Primitives.Color;
    using Vector2Int = UnityEngine.Vector2Int;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.Elevator)]
    public sealed class ElevatorObject : SceneObject
    {
        private const float ELEVATOR_SPEED = 9f;

        private TilemapTriggerController _triggerController;

        private readonly GameStateManager _gameStateManager;
        private object _cameraOrbitLease;

        public ElevatorObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
            _gameStateManager = ServiceLocator.Instance.Get<GameStateManager>();
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated) return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            _triggerController = sceneObjectGameEntity.AddComponent<TilemapTriggerController>();
            _triggerController.Init(ObjectInfo.TileMapTriggerRect, ObjectInfo.LayerIndex);
            _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;

            return sceneObjectGameEntity;
        }

        private void OnPlayerActorEntered(object sender, (int x, int y) tilePosition)
        {
            // To prevent looping interaction between two elevators during the transition
            if (_gameStateManager.GetCurrentState() != GameState.Gameplay) return;

            RequestForInteraction();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            var camera = ServiceLocator.Instance.Get<CameraManager>();
            var scenes = ServiceLocator.Instance.Get<SceneManager>();
            var players = ServiceLocator.Instance.Get<PlayerActorManager>();
            IGameEntity owner = GetGameEntity();
            bool IsCurrentOwner() => ctx.CurrentScene != null && IsActivated && !owner.IsNullOrDisposed() &&
                ReferenceEquals(owner, GetGameEntity()) && ReferenceEquals(ctx.CurrentScene, scenes.GetCurrentScene()) &&
                !ctx.PlayerActorGameEntity.IsNullOrDisposed() &&
                ReferenceEquals(ctx.PlayerActorGameEntity, ctx.CurrentScene.GetActorGameEntity(players.GetPlayerActorId()));
            if (!IsCurrentOwner())
                yield break;
            // Native type39 locks movement through ObjLockInput after camera
            // input is processed. Reuse the existing camera-only cutscene lease.
            object lease = camera.BeginClimbCameraOrbitLease(IsCurrentOwner);
            if (lease != null)
                _cameraOrbitLease = lease;
            try
            {
                yield return PlayerGamePlayManager.RunInteractionAsync(TravelAsync(), () => !IsCurrentOwner());
            }
            finally
            {
                camera.EndClimbCameraOrbitLease(lease);
                if (ReferenceEquals(_cameraOrbitLease, lease))
                    _cameraOrbitLease = null;
            }

            IEnumerator TravelAsync()
            {
                GameBoxRect tileRect = ObjectInfo.TileMapTriggerRect;
                Vector2Int fromCenterTilePosition = new Vector2Int(
                    (tileRect.Left + tileRect.Right) / 2,
                    (tileRect.Top + tileRect.Bottom) / 2);
                byte fromNavLayer = ObjectInfo.LayerIndex;
                int toNavLayer = ObjectInfo.Parameters[0];

                Tilemap tilemap = ctx.CurrentScene.GetTilemap();

                Vector3 fromCenterPosition = tilemap.GetWorldPosition(fromCenterTilePosition, fromNavLayer);
                Vector2Int toCenterTilePosition = tilemap.GetTilePosition(fromCenterPosition, toNavLayer);
                Vector3 toCenterPosition = tilemap.GetWorldPosition(toCenterTilePosition, toNavLayer);

                ActorMovementController actorMovementController = ctx.PlayerActorGameEntity.GetComponent<ActorMovementController>();

                // Move the player to the center of the elevator
                yield return actorMovementController.MoveDirectlyToAsync(fromCenterPosition, 0, true);

                float duration = Vector3.Distance(fromCenterPosition, toCenterPosition) / ELEVATOR_SPEED;

                PlaySfx("wc014");

                // Lifting up/down
                yield return ctx.PlayerActorGameEntity.Transform.MoveAsync(toCenterPosition,
                    duration, AnimationCurveType.Sine);

                actorMovementController.SetNavLayer(toNavLayer);

                const float zOffset = 5f; // Move player actor outside the elevator tilemap rect
                Vector3 finalPosition = new(toCenterPosition.x, toCenterPosition.y, toCenterPosition.z + zOffset);
                finalPosition.y = tilemap.TryGetTile(finalPosition, toNavLayer, out var tile)
                    ? tile.GameBoxYPosition.ToUnityYPosition()
                    : finalPosition.y;

                yield return actorMovementController.MoveDirectlyToAsync(finalPosition, 0, true);
            }
        }

        public override void Deactivate()
        {
            if (_cameraOrbitLease != null)
                ServiceLocator.GetExisting<CameraManager>()?.EndClimbCameraOrbitLease(_cameraOrbitLease);
            _cameraOrbitLease = null;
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

#endif