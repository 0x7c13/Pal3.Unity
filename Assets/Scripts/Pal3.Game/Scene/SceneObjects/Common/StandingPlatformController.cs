// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects.Common
{
    using System;
    using Actor.Controllers;
    using Engine.Core.Abstraction;
    using Engine.Core.Implementation;
    using Engine.Extensions;
    using Engine.Services;
    using Engine.Utilities;
    using GamePlay;
    using UnityEngine;

    public sealed class StandingPlatformController : GameEntityScript
    {
        public event EventHandler<IGameEntity> OnPlayerActorEntered;
        public event EventHandler<IGameEntity> OnPlayerActorExited;

        public int LayerIndex { get; private set; }

#if PAL3
        internal bool CarriesAcrossLayers
        {
            get; set;
        }

        internal bool ShouldTransferRiderLayer(int actorId, Vector3 position) =>
            CarriesAcrossLayers && IsPlayerOnDeck(actorId, position);
#endif

        internal int CarriedObjectId
        {
            get; set;
        }

        // The lift trigger also covers the shaft. Only accept a player at deck height.
        internal bool IsPlayerOnDeck(int actorId, Vector3 position) =>
            actorId == _playerActorManager.GetPlayerActorId() && MathF.Abs(position.y - GetPlatformHeight()) <= 0.05f;

        // Share the edge tolerance with the worker planning a deck approach.
        internal const float StandingTolerance = 0.3f;

        internal bool ContainsStandingPoint(Vector3 point) =>
            UnityEngineUtility.IsPointInsideCollider(_collider, point, StandingTolerance);

        internal Func<Vector3, bool> StandablePositionPredicate
        {
            get; set;
        }

        internal bool AllowsStandingAt(Vector3 position, int layerIndex) =>
            StandablePositionPredicate == null ||
            (LayerIndex == layerIndex && StandablePositionPredicate(position));

        internal bool HasGroundHeightOverride => _groundHeightOverride != null || GroundHeightAtPosition != null;

        internal Func<Vector3, float> GroundHeightAtPosition
        {
            get; set;
        }

        internal Func<Vector3, (bool Owned, bool Passable)> NativeGroundPassability
        {
            get; set;
        }

        internal (bool Owned, bool Passable) QueryNativeGround(Vector3 position) =>
            NativeGroundPassability?.Invoke(position) ?? (false, false);

        private BoxCollider _collider;
        private Bounds _triggerBounds;
        private float _platformHeightOffset;
        private Func<float> _groundHeightOverride;

        private PlayerActorManager _playerActorManager;

        protected override void OnEnableGameEntity()
        {
            _playerActorManager = ServiceLocator.Instance.Get<PlayerActorManager>();
        }

        protected override void OnDisableGameEntity()
        {
            if (_collider != null)
            {
                _collider.Destroy();
                _collider = null;
            }
        }

        public void Init(Bounds triggerBounds, int layerIndex, float platformHeightOffset = 0f,
            Func<float> groundHeightOverride = null)
        {
            _triggerBounds = triggerBounds;
            LayerIndex = layerIndex;
            _platformHeightOffset = platformHeightOffset;
            _groundHeightOverride = groundHeightOverride;

            if (_collider == null)
            {
                _collider = GameEntity.AddComponent<BoxCollider>();
            }

            _collider.center = _triggerBounds.center;
            _collider.size = _triggerBounds.size;
            _collider.isTrigger = true;
        }

        public Collider GetCollider()
        {
            return _collider;
        }

        internal void SetLayerIndex(int layerIndex) => LayerIndex = layerIndex;

        public float GetPlatformHeight() => GetPlatformHeight(GameEntity.Transform.Position);

        internal float GetPlatformHeight(Vector3 position)
        {
            if (GroundHeightAtPosition != null)
                return GroundHeightAtPosition(position);
            if (_groundHeightOverride != null)
                return _groundHeightOverride();
            // A little bit lower than the collider bounds just to make sure
            // the actor is always inside the collider when standing on the platform.
            return _collider.bounds.max.y + _platformHeightOffset - 0.05f;
        }

        protected override void OnTriggerEnterGameEntity(IGameEntity otherGameEntity)
        {
            if (otherGameEntity.GetComponent<ActorController>() is { } actorController &&
                actorController.GetActor().Id == _playerActorManager.GetPlayerActorId())
            {
                OnPlayerActorEntered?.Invoke(this, otherGameEntity);
            }
        }

        protected override void OnTriggerExitGameEntity(IGameEntity otherGameEntity)
        {
            if (otherGameEntity.GetComponent<ActorController>() is { } actorController &&
                actorController.GetActor().Id == _playerActorManager.GetPlayerActorId())
            {
                OnPlayerActorExited?.Invoke(this, otherGameEntity);
            }
        }
    }
}
