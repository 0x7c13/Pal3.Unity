// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Actor.Controllers;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Core.Abstraction;
    using Engine.Extensions;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.SlideWay)]
    public sealed class SlideWayObject : SceneObject
    {
        private const uint ACTOR_SLIDE_SPEED = 25;

        private TilemapTriggerController _triggerController;
        private bool _isInteractionInProgress;
        private ActorMovementController _movement;
        private int _pathVersion;

        public SlideWayObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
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
            // A request can be deferred or rejected. Claim the slide only when it starts.
            if (!_isInteractionInProgress)
                RequestForInteraction();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (_isInteractionInProgress)
                yield break;

            ActorMovementController movement = null;
            int version = 0;
            _isInteractionInProgress = true;
            try
            {
                IGameEntity player = ctx.PlayerActorGameEntity;
                if (player.IsNullOrDisposed())
                    yield break;

                movement = player.GetComponent<ActorMovementController>();
                if (movement == null)
                    yield break;

                Vector3[] waypoints = new Vector3[ObjectInfo.Path.NumberOfWaypoints];
                for (int i = 0; i < waypoints.Length; i++)
                {
                    waypoints[i] = ObjectInfo.Path.GameBoxWaypoints[i].ToUnityPosition();
                }

                version = movement.StartSlide(waypoints, ACTOR_SLIDE_SPEED);
                _movement = movement;
                _pathVersion = version;
                while (!player.IsNullOrDisposed() && movement != null && movement.PathVersion == version && movement.IsMovementInProgress())
                    yield return null;

                if (player.IsNullOrDisposed() || movement == null || movement.PathVersion != version ||
                    !ReferenceEquals(_movement, movement) || _pathVersion != version)
                    yield break;
            }
            finally
            {
                if (_movement is null || (ReferenceEquals(_movement, movement) && _pathVersion == version))
                    EndSlide();
            }

            ExecuteScriptIfAny();
        }

        private void EndSlide()
        {
            if (_movement != null)
                _movement.StopSlide(_pathVersion);
            _movement = null;
            _pathVersion = 0;
            _isInteractionInProgress = false;
        }

        public override void Deactivate()
        {
            // A stopped Unity coroutine may never resume to run its finally block.
            EndSlide();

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