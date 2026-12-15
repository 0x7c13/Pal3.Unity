// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Command;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;

    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.FallableObstacle)]
    public sealed class FallableObstacleObject : SceneObject
    {
        private const float FALLING_DURATION = 1.1f;

        private SceneObjectMeshCollider _meshCollider;
        private TilemapTriggerController _triggerController;
        private IGameEntity _fallOwner;

        private bool CanFall => IsActivated && ObjectInfo.Times != 0 && _fallOwner == null;

        public FallableObstacleObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            // Add collider to block player
            _meshCollider = sceneObjectGameEntity.AddComponent<SceneObjectMeshCollider>();

            _triggerController = sceneObjectGameEntity.AddComponent<TilemapTriggerController>();
            _triggerController.Init(ObjectInfo.TileMapTriggerRect, ObjectInfo.LayerIndex);
            _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;

            return sceneObjectGameEntity;
        }

        private void OnPlayerActorEntered(object sender, (int x, int y) tilePosition)
        {
            if (CanFall)
                RequestForInteraction();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            if (!CanFall)
                yield break;

            // M18/2 rocks 35 and 36 point at one another. Native LinkObject
            // starts both drops and the pending state stops the return link.
            // Do not recurse through generic link traversal for this pair.
            var linked = ctx.CurrentScene.GetSceneObject(ObjectInfo.LinkedObjectId) as FallableObstacleObject;
            if (ReferenceEquals(linked, this) || linked?.CanFall != true)
                linked = null;

            var owner = _fallOwner = GetGameEntity();
            var other = linked?.GetGameEntity();
            if (linked != null)
                linked._fallOwner = other;
            try
            {
                Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
                PlaySfx("wg009");
                using var firstMotion = new PendingMotion(this);
                using var secondMotion = linked == null ? null : new PendingMotion(linked);
                var fall = Fall(ctx);
                var second = linked?.Fall(ctx);
                // MoveAsync advances one frame per step. Commit both positions
                // together so cancellation cannot leave a saved half-pair.
                using var firstSteps = fall as System.IDisposable;
                using var secondSteps = second as System.IDisposable;
                while (true)
                {
                    // A script can hide either rock without unloading M18.
                    // Stop before advancing either transform on that frame.
                    if (!firstMotion.IsCurrent || secondMotion?.IsCurrent == false)
                        yield break;
                    if (!(fall.MoveNext() | (second?.MoveNext() == true)))
                        break;
                    yield return null;
                }
                firstMotion.Commit();
                secondMotion?.Commit();
                CommitFall(ctx);
                linked?.CommitFall(ctx);
            }
            finally
            {
                if (ReferenceEquals(owner, _fallOwner))
                    _fallOwner = null;
                if (linked != null && ReferenceEquals(other, linked._fallOwner))
                    linked._fallOwner = null;
            }

            // Both members of the pair use the same scene script (500).
            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
        }

        private IEnumerator Fall(InteractionContext ctx)
        {
            var transform = GetGameEntity().Transform;
            var position = transform.Position;
            position.y = ctx.CurrentScene.GetTilemap().TryGetTile(position, ObjectInfo.LayerIndex, out NavTile tile)
                ? tile.GameBoxYPosition.ToUnityYPosition()
                : ctx.PlayerActorGameEntity.Transform.Position.y;
            return transform.MoveAsync(position, FALLING_DURATION);
        }

        private void CommitFall(InteractionContext ctx)
        {
            // Match the importer's representation of native SubObj.state 2.
            IsInteractableBasedOnTimesCount();
            SaveCurrentPosition(updateAnchor: true);
            ctx.CurrentScene.GetTilemap().SetPlayerBarrier(this, true);
        }

        public override void Deactivate()
        {
            _fallOwner = null;
            if (_meshCollider != null)
            {
                _meshCollider.Destroy();
                _meshCollider = null;
            }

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
