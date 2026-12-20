// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Common;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Engine.Animation;
    using Engine.Extensions;
    using UnityEngine;

    [ScnSceneObject(SceneObjectType.Trap)]
    public sealed class TrapObject : SceneObject
    {
        private bool _falling;
        private System.Action _cancelDrop;

        public TrapObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

#if PAL3A
        internal bool HasPersistentTrigger => ObjectInfo.GetParameterValue(3) > 0f;
#endif

        internal bool Contains(int layer, Vector2Int tile, Vector3 position)
        {
            if (ObjectInfo.LayerIndex != layer || ObjectInfo.Times == 0 ||
                !ObjectInfo.TileMapTriggerRect.IsPointInsideRect(tile.x, tile.y))
                return false;

            GameBoxVector3 point = position.ToGameBoxPosition();
            GameBoxVector3 center = ObjectInfo.GameBoxPosition;
#if PAL3
            float dx = point.X - center.X;
            float dz = point.Z - center.Z;
            return IsActivated && dx * dx + dz * dz < 48f * 48f;
#elif PAL3A
            // M16 still has a hole once the model has dropped out of sight.
            // Falling below the lip is part of this contact. Keep it latched
            // until we leave the footprint, including a same-room rollback.
            return (IsActivated || HasPersistentTrigger) && (_falling || point.Y > center.Y - 6f);
#endif
        }

        internal void Enter(GameScene scene)
        {
#if PAL3A
            if (!IsActivated && HasPersistentTrigger)
            {
                Engine.Services.ServiceLocator.Instance.Get<GamePlay.PlayerGamePlayManager>().EnterHiddenTrap(scene, this);
                return;
            }
#endif
            RequestForInteraction();
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx)
        {
            // The M16 room trigger outlives its visible model. Keep one
            // owner through the script, including the hidden return path.
            if (_falling || ObjectInfo.Times == 0)
                yield break;
            _falling = true;
            try
            {
                yield return FallAsync(ctx);
            }
            finally
            {
                _falling = false;
            }
        }

        private IEnumerator FallAsync(InteractionContext ctx)
        {
#if PAL3A
            if (!IsActivated)
            {
                // The trap is already down. Repeat the floor transition
                // without touching a destroyed POL or replaying its fall.
                if (HasPersistentTrigger && ReferenceEquals(ctx.CurrentScene?.GetSceneObject(ObjectInfo.Id), this))
                {
                    Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));
                    RecordInteraction();
                    yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
                }
                yield break;
            }
#endif
            if (!IsActivated)
                yield break;
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(ActorConstants.PlayerActorVirtualID));

#if PAL3
            PlaySfx("wg007");
#elif PAL3A
            PlaySfxIfAny();
#endif

            // Hiding the trap during its animation cancels the drop. Do
            // not leave gravity enabled or spend a use in the restored room.
            using var motion = new PendingMotion(this);
            var body = ctx.PlayerActorGameEntity.GetComponent<Rigidbody>();
            bool gravity = body != null && body.useGravity;
            bool kinematic = body != null && body.isKinematic;
            var constraints = body != null ? body.constraints : default;
            // A newly placed actor can still have the previous room's
            // Rigidbody position until the first physics sync.
            var position = ctx.PlayerActorGameEntity.Transform.Position;
            var velocity = body != null ? body.linearVelocity : default;
            void RestoreBody(bool cancelled)
            {
                if (body != null && IsCurrentRoom(ctx))
                {
                    // A script may teleport the player without loading a room.
                    var current = ctx.PlayerActorGameEntity.Transform.Position;
                    if (cancelled || (current.x == position.x && current.z == position.z && current.y < position.y))
                    {
                        body.position = position;
                        ctx.PlayerActorGameEntity.Transform.Position = position;
                    }
                    body.constraints = constraints;
                    body.useGravity = gravity;
                    body.isKinematic = kinematic;
                    if (!kinematic)
                        body.linearVelocity = velocity;
                }
            }

            _cancelDrop = () => RestoreBody(true);
            try
            {
                if (body != null)
                {
                    body.useGravity = true;
                    body.constraints = RigidbodyConstraints.FreezeRotation;
                    body.isKinematic = false;
                }

                if (ModelType == SceneObjectModelType.CvdModel)
                {
                    yield return GetCvdModelRenderer().PlayOneTimeAnimationAsync(true);
                }
#if PAL3A
                else
                {
                    var transform = GetGameEntity().Transform;
                    float yOffset = ObjectInfo.GetParameterValue(2).ToUnityDistance();
                    yield return transform.MoveAsync(transform.Position - Vector3.up * yOffset, 0.5f);
                }
#endif
                if (!motion.IsCurrent)
                    yield break;
                motion.Commit();
                _cancelDrop = null;
            }
            finally
            {
                CancelDrop();
            }
            try
            {
#if PAL3A
                RecordInteraction();
                if (HasPersistentTrigger)
                    ctx.CurrentScene.SetNativeMechanismActivation(this, false);
#endif
                yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
            }
            finally
            {
                RestoreBody(false);
            }
        }

        private void CancelDrop()
        {
            var cancel = _cancelDrop;
            _cancelDrop = null;
            cancel?.Invoke();
        }

        public override void Deactivate()
        {
            // Command 85 can be followed by a teleport in the same frame.
            // Restore physics before that command, never on a later resume.
            CancelDrop();
            base.Deactivate();
        }
    }
}
