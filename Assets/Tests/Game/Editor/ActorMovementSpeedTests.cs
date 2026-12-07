// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Reflection;
    using System.Runtime.Serialization;
    using Actor;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using NUnit.Framework;

    public sealed class ActorMovementSpeedTests
    {
        private static readonly FieldInfo InfoBackingField =
            typeof(GameActor).GetField("<Info>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo IdBackingField =
            typeof(ActorBase).GetField("<Id>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo NameBackingField =
            typeof(ActorBase).GetField("<Name>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

#if PAL3
        private const string MainActorModel = "101";
        private const string StoryNpcWithMainActorModel = "107";
        private const string StoryNpcDefaultModel = "227";
        private const string StoryNpcAuthoredSpeedModel = "238";
        private const uint SampleAuthoredGameBoxSpeed = 60u;
#elif PAL3A
        private const string MainActorModel = "101";
        private const string StoryNpcWithMainActorModel = "103";
        private const string StoryNpcDefaultModel = "254";
        private const string StoryNpcAuthoredSpeedModel = "502";
        private const uint SampleAuthoredGameBoxSpeed = 50u;
#endif

        [Test]
        public void AuthoredGameBoxMoveSpeedAppliesOnlyToWalkAndStepBackNotRun()
        {
            GameActor npc = CreateActor(ActorType.StoryNpc, StoryNpcAuthoredSpeedModel, SampleAuthoredGameBoxSpeed);
            float expectedWalkSpeed = SampleAuthoredGameBoxSpeed / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit / 2f;

            Assert.That(npc.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(expectedWalkSpeed).Within(0.0001f));
            Assert.That(npc.GetMovementSpeed(MovementMode.StepBack), Is.EqualTo(expectedWalkSpeed).Within(0.0001f));
            Assert.That(npc.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.NpcActorRunSpeed));
            Assert.That(ActorConstants.NpcActorRunSpeed, Is.EqualTo(ActorConstants.PlayerActorRunSpeed));
        }

        [Test]
        public void DefaultZeroGameBoxMoveSpeedUsesNpcWalkAndNativeRunSpeed()
        {
            GameActor npc = CreateActor(ActorType.StoryNpc, StoryNpcDefaultModel, 0u);

            Assert.That(npc.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(ActorConstants.NpcActorWalkSpeed));
            Assert.That(npc.GetMovementSpeed(MovementMode.StepBack), Is.EqualTo(ActorConstants.NpcActorWalkSpeed));
            Assert.That(npc.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.NpcActorRunSpeed));
        }

        [Test]
        public void ExplicitSpeedOverrideTakesPriorityOverAuthoredAndRunSpeedsUntilReset()
        {
            GameActor npc = CreateActor(ActorType.StoryNpc, StoryNpcAuthoredSpeedModel, SampleAuthoredGameBoxSpeed);
            float expectedWalkSpeed = SampleAuthoredGameBoxSpeed / UnityPrimitivesConvertor.GameBoxUnitToUnityUnit / 2f;

            npc.ChangeMoveSpeed(15u);
            Assert.That(npc.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(15f));
            Assert.That(npc.GetMovementSpeed(MovementMode.Run), Is.EqualTo(15f));
            Assert.That(npc.GetMovementSpeed(MovementMode.StepBack), Is.EqualTo(15f));

            npc.ChangeMoveSpeed(0u);
            Assert.That(npc.GetMovementSpeed(MovementMode.Walk), Is.Zero);
            Assert.That(npc.GetMovementSpeed(MovementMode.Run), Is.Zero);

            npc.ResetMoveSpeed();
            Assert.That(npc.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(expectedWalkSpeed).Within(0.0001f));
            Assert.That(npc.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.NpcActorRunSpeed));
        }

        [Test]
        public void MainActorIgnoresAuthoredGameBoxMoveSpeedAcrossModesAndRespectsExplicitOverride()
        {
            GameActor mainActor = CreateActor(ActorType.MainActor, MainActorModel, SampleAuthoredGameBoxSpeed);

            Assert.That(mainActor.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(ActorConstants.PlayerActorWalkSpeed));
            Assert.That(mainActor.GetMovementSpeed(MovementMode.StepBack), Is.EqualTo(ActorConstants.PlayerActorWalkSpeed));
            Assert.That(mainActor.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.PlayerActorRunSpeed));

            mainActor.ChangeMoveSpeed(15u);
            Assert.That(mainActor.GetMovementSpeed(MovementMode.Run), Is.EqualTo(15f));

            mainActor.ResetMoveSpeed();
            Assert.That(mainActor.GetMovementSpeed(MovementMode.Walk), Is.EqualTo(ActorConstants.PlayerActorWalkSpeed));
            Assert.That(mainActor.GetMovementSpeed(MovementMode.Run), Is.EqualTo(ActorConstants.PlayerActorRunSpeed));
        }

        [Test]
        public void NonMainActorModelsUseNativeRunAnimationTimeScaleOnlyWhenRunning()
        {
            GameActor npc = CreateActor(ActorType.StoryNpc, StoryNpcDefaultModel, 0u);
            GameActor combatNpc = CreateActor(ActorType.CombatNpc, "381", 0u);
            GameActor mainActor = CreateActor(ActorType.MainActor, MainActorModel, 0u);
            GameActor storyNpcUsingMainModel = CreateActor(ActorType.StoryNpc, StoryNpcWithMainActorModel, 0u);

            Assert.That(npc.GetMovementAnimationTimeScale(MovementMode.Walk), Is.EqualTo(1f));
            Assert.That(npc.GetMovementAnimationTimeScale(MovementMode.StepBack), Is.EqualTo(1f));
            Assert.That(npc.GetMovementAnimationTimeScale(MovementMode.Run),
                Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale));

            Assert.That(combatNpc.GetMovementAnimationTimeScale(MovementMode.Walk), Is.EqualTo(1f));
            Assert.That(combatNpc.GetMovementAnimationTimeScale(MovementMode.Run),
                Is.EqualTo(ActorConstants.NpcRunAnimationTimeScale));

            Assert.That(mainActor.GetMovementAnimationTimeScale(MovementMode.Walk), Is.EqualTo(1f));
            Assert.That(mainActor.GetMovementAnimationTimeScale(MovementMode.Run), Is.EqualTo(1f));

            Assert.That(storyNpcUsingMainModel.GetMovementAnimationTimeScale(MovementMode.Walk), Is.EqualTo(1f));
            Assert.That(storyNpcUsingMainModel.GetMovementAnimationTimeScale(MovementMode.Run), Is.EqualTo(1f));
        }

        private static GameActor CreateActor(ActorType type, string name, uint gameBoxMoveSpeed)
        {
            GameActor actor = (GameActor)FormatterServices.GetUninitializedObject(typeof(GameActor));
            ScnNpcInfo info = new()
            {
                Id = 15,
                Type = type,
                Name = name,
                GameBoxMoveSpeed = gameBoxMoveSpeed,
            };

            InfoBackingField.SetValue(actor, info);
            IdBackingField.SetValue(actor, (int)info.Id);
            NameBackingField.SetValue(actor, info.Name);
            return actor;
        }
    }
}
