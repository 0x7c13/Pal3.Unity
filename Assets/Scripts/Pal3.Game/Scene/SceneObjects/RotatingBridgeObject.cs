// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3

namespace Pal3.Game.Scene.SceneObjects
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using Camera;
    using Common;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Data;
    using Engine.Animation;
    using Engine.Core.Abstraction;
    using Engine.Coroutine;
    using Engine.Extensions;
    using Engine.Services;

    using Color = Core.Primitives.Color;
    using Vector3 = UnityEngine.Vector3;

    [ScnSceneObject(SceneObjectType.RotatingBridge)]
    public sealed class RotatingBridgeObject : SceneObject
    {
        private float ROTATION_ANIMATION_DURATION = 3.5f;

        private StandingPlatformController _platformController;

        public RotatingBridgeObject(ScnObjectInfo objectInfo, ScnSceneInfo sceneInfo)
            : base(objectInfo, sceneInfo)
        {
        }

        public override IGameEntity Activate(GameResourceProvider resourceProvider, Color tintColor)
        {
            if (IsActivated)
                return GetGameEntity();

            IGameEntity sceneObjectGameEntity = base.Activate(resourceProvider, tintColor);

            var (bounds, stones) = Patch.RotatingBridgeBounds(ObjectInfo.Name, GetMeshBounds());

            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);
            if (stones != null)
                _platformController.UseSteppingStones(stones);

            return sceneObjectGameEntity;
        }

        // Both endpoints can be ground hits outside the boarding trigger.
        // Only try this after ordinary navigation failed between the banks.
        internal static void AppendBankCrossing(int layer, Vector3 from, Vector3 to, List<Vector3> path)
        {
            var scene = ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene();
            if (scene == null || !scene.Patch.AllowBankCrossing)
                return;

            foreach (var obj in scene.GetAllSceneObjects().Values)
            {
                if (obj is RotatingBridgeObject { IsActivated: true } bridge &&
                    bridge._platformController is { } deck &&
                    deck.TryAppendStoneBankCrossing(scene.GetTilemap(), layer, from, to, path))
                    return;
            }
        }

        public override bool IsDirectlyInteractable(float distance) => false;

        public override bool ShouldGoToCutsceneWhenInteractionStarted() => true;

        public override IEnumerator InteractAsync(InteractionContext ctx) => RunExclusiveInteraction(RotateBridgeAsync(ctx));

        private IEnumerator RotateBridgeAsync(InteractionContext ctx)
        {
            if (ObjectInfo.Times == 0)
                yield break;
            var entity = GetGameEntity();
            ITransform bridgeObjectTransform = entity.Transform;

            using var motion = new PendingMotion(this);
            using var focus = ServiceLocator.GetExisting<CameraManager>()?.BeginMechanismFocus(bridgeObjectTransform.Position);

            // SceneObj type 7 adds 90 in GameBox space, which reverses Unity yaw.
            float angle = ObjectInfo.GameBoxYRotation + 90f;
            var targetRotation = new GameBoxVector3(ObjectInfo.GameBoxXRotation, angle, 0f).ToUnityQuaternion();

            PlaySfx("wg004");

            yield return bridgeObjectTransform.RotateAsync(targetRotation,
                ROTATION_ANIMATION_DURATION, AnimationCurveType.Sine);

            if (!motion.IsCurrent)
                yield break;
            if (IsInteractableBasedOnTimesCount())
            {
                motion.Commit();
                SaveYRotation(angle);
            }

            if (!IsCurrentRoom(ctx))
                yield break;

            // SceneObj type 7 hands off to the next span without looking back
            // at the player. Keep the final span in view for the native delay.
            ushort nextId = ObjectInfo.LinkedObjectId;
            var next = nextId == INVALID_SCENE_OBJECT_ID ? null : ctx.CurrentScene.GetSceneObject(nextId);
            if (next is RotatingBridgeObject { IsActivated: true, ObjectInfo: { Times: > 0 } })
            {
                yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, nextId);
                yield break;
            }

            yield return CoroutineYieldInstruction.WaitForGameSeconds(2f);
            if (next != null && IsCurrentRoom(ctx))
                yield return ActivateOrInteractWithObjectIfAnyAsync(ctx, nextId);

            if (IsCurrentRoom(ctx) && ReferenceEquals(entity, GetGameEntity()) && !entity.IsNullOrDisposed())
                focus?.Complete();
        }

        public override void Deactivate()
        {
            if (_platformController != null)
            {
                _platformController.Destroy();
                _platformController = null;
            }

            base.Deactivate();
        }
    }
}

#endif
