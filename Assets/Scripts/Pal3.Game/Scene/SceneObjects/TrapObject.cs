// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Scene.SceneObjects
{
    using System.Collections;
    using Command;
    using Common;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using UnityEngine;

    using Color = Core.Primitives.Color;

    [ScnSceneObject(SceneObjectType.Trap)]
    public sealed class TrapObject : SceneObject
    {
        private TilemapTriggerController _triggerController;
        private bool _falling;
        private System.Action _cancelDrop;

        public TrapObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider,
            Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();
            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

#if PAL3A
            if (HasPersistentTrigger)
                return sceneObjectGameEntity;
#endif
            _triggerController = CreateTrigger(sceneObjectGameEntity);
            _triggerController.OnPlayerActorEntered += OnPlayerActorEntered;
            return sceneObjectGameEntity;
        }

#if PAL3A
        internal bool HasPersistentTrigger => ObjectInfo.GetParameterValue(3) > 0f;

        // PAL3A M16 keeps the floor trigger after the model drops out of
        // sight. Own it on the room so hide/show cannot remove or duplicate
        // it. Resolve the live object again after a checkpoint rebuild.
        internal void AttachRoomTrigger(GameScene scene)
        {
            int id = ObjectInfo.Id;
            var trigger = CreateTrigger(scene.GameEntity);
            trigger.OnPlayerActorEntered += (_, _) =>
            {
                if (scene.GetSceneObject(id) is not TrapObject { HasPersistentTrigger: true } trap)
                    return;
                if (trap.IsActivated)
                    trap.RequestForInteraction();
                else
                    Engine.Services.ServiceLocator.Instance.Get<GamePlay.PlayerGamePlayManager>()
                        .EnterHiddenTrap(scene, trap);
            };
        }
#endif

        private TilemapTriggerController CreateTrigger(IGameEntity owner)
        {
            // Keep the existing one-tile inset for both visible and hidden traps.
            GameBoxRect triggerRect = new()
            {
                Left = ObjectInfo.TileMapTriggerRect.Left + 1,
                Right = ObjectInfo.TileMapTriggerRect.Right - 1,
                Top = ObjectInfo.TileMapTriggerRect.Top + 1,
                Bottom = ObjectInfo.TileMapTriggerRect.Bottom - 1
            };

            var trigger = owner.AddComponent<TilemapTriggerController>();
            trigger.Init(triggerRect, ObjectInfo.LayerIndex);
            return trigger;
        }

        private void OnPlayerActorEntered(object sender, (int x, int y) tilePosition)
        {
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
            _cancelDrop = () =>
            {
                if (body != null && IsCurrentRoom(ctx))
                {
                    body.position = position;
                    ctx.PlayerActorGameEntity.Transform.Position = position;
                    body.constraints = constraints;
                    body.useGravity = gravity;
                    body.isKinematic = kinematic;
                    if (!kinematic)
                        body.linearVelocity = velocity;
                }
            };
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
#if PAL3A
            RecordInteraction();
            if (HasPersistentTrigger)
                ctx.CurrentScene.SetNativeMechanismActivation(this, false);
#endif
            yield return ExecuteScriptAndWaitForFinishIfAnyAsync();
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
