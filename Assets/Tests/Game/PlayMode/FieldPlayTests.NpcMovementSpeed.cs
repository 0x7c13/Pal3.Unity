// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using System.Reflection;
    using Actor;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Core.Abstraction;
    using Engine.Extensions;
    using Engine.Navigation;
    using NUnit.Framework;
    using Rendering.Renderer;
    using Scene;
    using Scene.SceneObjects;
    using Scene.SceneObjects.Common;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class FieldPlayTests : PlayTestBase
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator RejectedSlideRequestLeavesTheIceValleyEntranceAvailable()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m22", "4");
            var manager = Get<GamePlay.PlayerGamePlayManager>();
            var slide = scene.GetSceneObjects().OfType<SlideWayObject>()
                .First(item => item.IsActivated && item.ObjectInfo.TileMapTriggerRect.IsPointInsideRect(32, 86));
            var trigger = slide.GetGameEntity().GetComponent<TilemapTriggerController>();
            bool replay = manager.IsTitleReplay;
            try
            {
                manager.IsTitleReplay = true;
                Assert.That(trigger.WasTriggered, Is.False);
                trigger.Execute(new PlayerActorTilePositionUpdatedNotification(32, 86, slide.ObjectInfo.LayerIndex, movedByScript: false));
                Assert.That(trigger.WasTriggered, Is.True);
                Assert.That(Field(slide, "_isInteractionInProgress"), Is.False);
            }
            finally
            {
                manager.IsTitleReplay = replay;
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SlideInterruptionRestoresThePlayerAndCannotResetANewerSlide()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = SceneStorageLoad("q01", "1n01a");
#elif PAL3A
            GameScene scene = SceneStorageLoad("q09", "b");
#endif
            yield return null;
            IGameEntity player = scene.GetActorGameEntity(0);
            GameActor actor = scene.GetActor(0);
            var movement = player.GetComponent<ActorMovementController>();
            Vector3 start = player.Transform.Position;
            var slide = new SlideWayObject(new ScnObjectInfo
            {
                Name = "",
                Type = SceneObjectType.SlideWay,
                ScriptId = ScriptConstants.InvalidScriptId,
                Path = new ScnPath
                {
                    NumberOfWaypoints = 1,
                    GameBoxWaypoints = new[] { (player.Transform.Position + Vector3.forward * 5).ToGameBoxPosition() }
                }
            }, scene.GetSceneInfo());
            var context = new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = player };
            try
            {
                bool canceled = false;
                IEnumerator first = GamePlay.PlayerGamePlayManager.RunInteractionAsync(slide.InteractAsync(context), () => canceled);
                Assert.That(first.MoveNext(), Is.True);
                ActorMovementUpdateMethod.Invoke(movement, new object[] { .01f });
                Assert.That(player.Transform.Position.z - start.z, Is.EqualTo(.25f).Within(.01f));
                canceled = true;
                Assert.That(first.MoveNext(), Is.False);
                Assert.That(movement.IsMovementInProgress(), Is.False, "Canceled slides must release their obstacle-ignoring path.");
                Assert.That(actor.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.PlayerActorRunSpeed));
                Assert.That(Field(slide, "_isInteractionInProgress"), Is.False);

                IEnumerator teleported = slide.InteractAsync(context);
                Assert.That(teleported.MoveNext(), Is.True);
                int version = movement.PathVersion;
                int layer = movement.GetCurrentLayerIndex();
                Assert.That(movement.PortalToPosition(start + Vector3.right * 10000f, layer, false), Is.False);
                Assert.That(movement.PathVersion, Is.EqualTo(version));
                Assert.That(teleported.MoveNext(), Is.True);
                Assert.That(movement.PortalToPosition(start, layer, true), Is.True);
                Assert.That(movement.PathVersion, Is.Not.EqualTo(version), "A portal must not count as arrival at the slide exit.");
                Assert.That(teleported.MoveNext(), Is.False);
                Assert.That(Field(slide, "_isInteractionInProgress"), Is.False);
                Assert.That(movement.IsMovementInProgress(), Is.False);

                actor.ChangeMoveSpeed(15);
                IEnumerator interrupted = slide.InteractAsync(context);
                Assert.That(interrupted.MoveNext(), Is.True);
                slide.Deactivate();
                Assert.That(movement.IsMovementInProgress(), Is.False);
                Assert.That(actor.GetMovementSpeed(MovementMode.Run), Is.EqualTo(15));
                IEnumerator next = slide.InteractAsync(context);
                Assert.That(next.MoveNext(), Is.True);
                Assert.That(interrupted.MoveNext(), Is.False);
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(actor.GetMovementSpeed(MovementMode.Run), Is.EqualTo(15), "The slide speed belongs to its path.");
                movement.SetupPath(new[] { start + Vector3.right * 5f }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: true);
                Assert.That(next.MoveNext(), Is.False);
                Assert.That(movement.IsMovementInProgress(), Is.True, "Ending a slide must preserve a replacement path.");
                Assert.That(actor.GetMovementSpeed(MovementMode.Run), Is.EqualTo(15));
                Assert.That(Field(slide, "_isInteractionInProgress"), Is.False);
            }
            finally
            {
                slide.Deactivate();
                movement.CancelMovement();
                player.Transform.Position = start;
                actor.ResetMoveSpeed();
            }
        }

        private static readonly MethodInfo ActorMovementUpdateMethod =
            typeof(ActorMovementController).GetMethod("OnUpdateGameEntity", Members);

        private static float GetRendererAnimationTimeScale(ActorActionController actionController)
        {
            if (actionController is VertexAnimationActorActionController)
            {
                Mv3ModelRenderer renderer = (Mv3ModelRenderer)Field(actionController, "_mv3ModelRenderer");
                Assert.That(renderer, Is.Not.Null);
                return renderer.AnimationTimeScale;
            }

            if (actionController is SkeletalAnimationActorActionController)
            {
                SkeletalModelRenderer renderer = (SkeletalModelRenderer)Field(actionController, "_skeletalModelRenderer");
                Assert.That(renderer, Is.Not.Null);
                return renderer.AnimationTimeScale;
            }

            Assert.Fail($"Unexpected action controller type: {actionController?.GetType().Name ?? "null"}");
            return 0f;
        }

        private static float MeasureHorizontalStepDistance(
            IGameEntity entity,
            ActorMovementController movement,
            Vector3 startPosition,
            Vector3 targetPosition,
            MovementMode movementMode,
            float deltaTime,
            string specialAction = null)
        {
            movement.CancelMovement();
            entity.Transform.Position = startPosition;
            movement.SetupPath(
                new[] { targetPosition },
                movementMode,
                EndOfPathActionType.Idle,
                ignoreObstacle: true,
                specialAction: specialAction);

            Assert.That(ActorMovementUpdateMethod, Is.Not.Null);
            ActorMovementUpdateMethod.Invoke(movement, new object[] { deltaTime });

            Vector3 delta = entity.Transform.Position - startPosition;
            delta.y = 0f;
            return delta.magnitude;
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator WoodenSwordStoryNpcsRunAtNativeSpeedAndAnimationScaleInRealScene()
        {
            yield return BootAndEnter();
            GameScene scene = SceneStorageLoad("q01", "x");
            yield return null;

            GameActor youth = scene.GetActor(11);
            GameActor elder = scene.GetActor(12);
            GameActor taoist = scene.GetActor(13);

            Assert.That(youth.Info.Type, Is.EqualTo(ActorType.StoryNpc));
            Assert.That(youth.Name, Is.EqualTo("234"));
            Assert.That(youth.Info.GameBoxMoveSpeed, Is.EqualTo(0u));
            Assert.That(elder.Info.Type, Is.EqualTo(ActorType.StoryNpc));
            Assert.That(elder.Name, Is.EqualTo("230"));
            Assert.That(elder.Info.GameBoxMoveSpeed, Is.EqualTo(0u));
            Assert.That(taoist.Info.Type, Is.EqualTo(ActorType.StoryNpc));
            Assert.That(taoist.Name, Is.EqualTo("227"));
            Assert.That(taoist.Info.GameBoxMoveSpeed, Is.EqualTo(0u));

            Assert.That(taoist.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(ActorConstants.NpcActorWalkSpeed));
            Assert.That(taoist.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.NpcActorRunSpeed));

            IGameEntity entity = scene.GetActorGameEntity(13);
            ActorController controller = entity.GetComponent<ActorController>();
            ActorMovementController movement = entity.GetComponent<ActorMovementController>();
            ActorActionController action = entity.GetComponent<ActorActionController>();

            bool wasActive = controller.IsActive;
            Vector3 originalPosition = entity.Transform.Position;

            try
            {
                controller.IsActive = true;
                yield return null;

                Tilemap tilemap = scene.GetTilemap();
                Vector3 fleeStart = tilemap.GetWorldPosition(new Vector2Int(117, 43), 0);
                Vector3 fleeTarget = tilemap.GetWorldPosition(new Vector2Int(151, 41), 0);
                const float stepDelta = 0.05f;

                float runStep = MeasureHorizontalStepDistance(entity, movement, fleeStart, fleeTarget, MovementMode.Run, stepDelta);
                Assert.That(runStep, Is.EqualTo(ActorConstants.NpcActorRunSpeed * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));

                // Switching from Run to Walk keeps the same z3 clip name on NPC models, so the time scale must still reset to 1x.
                float walkStep = MeasureHorizontalStepDistance(entity, movement, fleeStart, fleeTarget, MovementMode.Walk, stepDelta);
                Assert.That(walkStep, Is.EqualTo(ActorConstants.NpcActorWalkSpeed * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(1f).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(1f).Within(0.001f));

                // Switching back from Walk to Run on the same z3 clip must re-apply 2.4x without restarting playback.
                float secondRunStep = MeasureHorizontalStepDistance(entity, movement, fleeStart, fleeTarget, MovementMode.Run, stepDelta);
                Assert.That(secondRunStep, Is.EqualTo(ActorConstants.NpcActorRunSpeed * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));

                movement.CancelMovement();
                action.PerformAction(taoist.GetIdleAction());
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(1f).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(1f).Within(0.001f));
            }
            finally
            {
                movement.CancelMovement();
                taoist.ResetMoveSpeed();
                entity.Transform.Position = originalPosition;
                controller.IsActive = wasActive;
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator AuthoredSpeedPatrolNpcPreservesWalkSpeedAndRunsAtNativeSpeedWithOverridePriority()
        {
            yield return BootAndEnter();

#if PAL3
            GameScene scene = SceneStorageLoad("q01", "1n01a");
            const int npcId = 15;
            const string expectedModel = "238";
            const uint expectedGameBoxSpeed = 60u;
#elif PAL3A
            GameScene scene = SceneStorageLoad("q09", "b");
            const int npcId = 22;
            const string expectedModel = "254";
            const uint expectedGameBoxSpeed = 50u;
#endif
            yield return null;

            GameActor npc = scene.GetActor(npcId);
            Assert.That(npc.Info.Type, Is.EqualTo(ActorType.StoryNpc));
            Assert.That(npc.Name, Is.EqualTo(expectedModel));
            Assert.That(npc.Info.InitBehaviour, Is.EqualTo(ActorBehaviourType.PathFollow));
            Assert.That(npc.Info.GameBoxMoveSpeed, Is.EqualTo(expectedGameBoxSpeed));

            float expectedWalkSpeed = expectedGameBoxSpeed / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit;
            Assert.That(npc.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(expectedWalkSpeed).Within(0.0001f));
            Assert.That(npc.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.NpcActorRunSpeed));

            IGameEntity entity = scene.GetActorGameEntity(npcId);
            ActorMovementController movement = entity.GetComponent<ActorMovementController>();
            ActorActionController action = entity.GetComponent<ActorActionController>();
            IGameEntity playerEntity = scene.GetActorGameEntity(0);
            GameActor player = scene.GetActor(0);
            ActorMovementController playerMovement = playerEntity.GetComponent<ActorMovementController>();
            ActorActionController playerAction = playerEntity.GetComponent<ActorActionController>();

            Vector3 originalNpcPosition = entity.Transform.Position;
            Vector3 originalPlayerPosition = playerEntity.Transform.Position;

            try
            {
                Vector3 direction = Vector3.forward;
                if (npc.Info.Path.NumberOfWaypoints > 1)
                {
                    Vector3 waypoint0 = npc.Info.Path.GameBoxWaypoints[0].ToUnityPosition();
                    Vector3 waypoint1 = npc.Info.Path.GameBoxWaypoints[1].ToUnityPosition();
                    Vector3 delta = waypoint1 - waypoint0;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > 0.0001f)
                    {
                        direction = delta.normalized;
                    }
                }

                Vector3 npcTarget = originalNpcPosition + (direction * 5f);
                const float stepDelta = 0.05f;

                // Authored patrol / walk speed stays preserved at 1x animation speed.
                float walkStep = MeasureHorizontalStepDistance(entity, movement, originalNpcPosition, npcTarget, MovementMode.Walk, stepDelta);
                Assert.That(walkStep, Is.EqualTo(expectedWalkSpeed * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(1f).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(1f).Within(0.001f));

                // Run mode must not be swallowed by GameBoxMoveSpeed and must apply 2.4x NPC run animation speed.
                float runStep = MeasureHorizontalStepDistance(entity, movement, originalNpcPosition, npcTarget, MovementMode.Run, stepDelta);
                Assert.That(runStep, Is.EqualTo(ActorConstants.NpcActorRunSpeed * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));

                // Explicit script/mechanism speed override keeps highest priority across Walk and Run until reset.
                npc.ChangeMoveSpeed(15u);
                float overrideWalkStep = MeasureHorizontalStepDistance(entity, movement, originalNpcPosition, npcTarget, MovementMode.Walk, stepDelta);
                Assert.That(overrideWalkStep, Is.EqualTo(15f * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(1f).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(1f).Within(0.001f));

                float overrideRunStep = MeasureHorizontalStepDistance(entity, movement, originalNpcPosition, npcTarget, MovementMode.Run, stepDelta);
                Assert.That(overrideRunStep, Is.EqualTo(15f * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale).Within(0.001f));

                // Role::UpdateMove caps displacement at 1.5 times the 12-unit
                // role radius, even with an explicit speed override.
                float hitchStep = MeasureHorizontalStepDistance(entity, movement, originalNpcPosition, npcTarget, MovementMode.Run, 0.1f);
                Assert.That(hitchStep, Is.EqualTo(18f / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit).Within(0.001f));

                npc.ResetMoveSpeed();
                float restoredWalkStep = MeasureHorizontalStepDistance(entity, movement, originalNpcPosition, npcTarget, MovementMode.Walk, stepDelta);
                Assert.That(restoredWalkStep, Is.EqualTo(expectedWalkSpeed * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(1f).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(1f).Within(0.001f));

#if PAL3A
                // PAL3A ActorWalkToUsingActionCommand uses Walk speed and 1x animation scale with a custom action.
                float specialWalkStep = MeasureHorizontalStepDistance(
                    entity,
                    movement,
                    originalNpcPosition,
                    npcTarget,
                    MovementMode.Walk,
                    stepDelta,
                    specialAction: npc.GetIdleAction());
                Assert.That(specialWalkStep, Is.EqualTo(expectedWalkSpeed * stepDelta).Within(0.03f));
                Assert.That(action.CurrentActionTimeScale, Is.EqualTo(1f).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(action), Is.EqualTo(1f).Within(0.001f));
#endif

                // Main actors keep 1x animation scale during both Walk and Run because they have dedicated c03 run clips.
                Vector3 playerTarget = originalPlayerPosition + (Vector3.forward * 5f);
                float playerRunStep = MeasureHorizontalStepDistance(
                    playerEntity,
                    playerMovement,
                    originalPlayerPosition,
                    playerTarget,
                    MovementMode.Run,
                    stepDelta);
                Assert.That(playerRunStep, Is.EqualTo(ActorConstants.PlayerActorRunSpeed * stepDelta).Within(0.03f));
                Assert.That(playerAction.CurrentActionTimeScale, Is.EqualTo(1f).Within(0.001f));
                Assert.That(GetRendererAnimationTimeScale(playerAction), Is.EqualTo(1f).Within(0.001f));
                Assert.That(player.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(ActorConstants.PlayerActorWalkSpeed));
            }
            finally
            {
                movement.CancelMovement();
                npc.ResetMoveSpeed();
                entity.Transform.Position = originalNpcPosition;
                playerMovement.CancelMovement();
                player.ResetMoveSpeed();
                playerEntity.Transform.Position = originalPlayerPosition;
            }
        }
    }
}
