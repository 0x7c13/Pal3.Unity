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

    using Bounds = UnityEngine.Bounds;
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

            Bounds bounds = GetMeshBounds();

            bool towerStones = SceneInfo.Is("m17", "3") &&
                ObjectInfo.Name.Equals("_d.pol", StringComparison.OrdinalIgnoreCase);
            if (towerStones)
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.5f, 0f),
                    size = new Vector3(3.5f, 1.2f, 19.6f),
                };
            }
            else if (SceneInfo.IsCity("m19") &&
                     ObjectInfo.Name.Equals("_a.pol", StringComparison.OrdinalIgnoreCase))
            {
                bounds = new Bounds
                {
                    center = new Vector3(0f, -0.4f, 0f),
                    size = new Vector3(3.5f, 1f, 23f),
                };
            }

            _platformController = sceneObjectGameEntity.AddComponent<StandingPlatformController>();
            _platformController.Init(bounds, ObjectInfo.LayerIndex);
            if (towerStones)
                _platformController.UseTowerStones();

            return sceneObjectGameEntity;
        }

        // Both endpoints can be ground hits outside the boarding trigger.
        // Only try this after ordinary navigation failed between the banks.
        internal static void AppendBankCrossing(int layer, Vector3 from, Vector3 to, List<Vector3> path)
        {
            var scene = ServiceLocator.GetExisting<SceneManager>()?.GetCurrentScene();
            if (scene == null || !scene.GetSceneInfo().Is("m17", "3"))
                return;

            foreach (var obj in scene.GetAllSceneObjects().Values)
            {
                if (obj is RotatingBridgeObject { IsActivated: true } bridge &&
                    bridge._platformController is { AppendTapWayPoints: not null } deck &&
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
