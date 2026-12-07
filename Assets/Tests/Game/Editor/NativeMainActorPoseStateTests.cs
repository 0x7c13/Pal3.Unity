// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Linq;
    using System.Reflection;
    using Core.Command.SceCommands;
    using GamePlay;
    using NUnit.Framework;

    public sealed class NativeMainActorPoseStateTests
    {
        [Test]
        public void ConstructorEquivalentEstablishesExactlyFiveKnownYValuesNotPet()
        {
            var state = new NativeMainActorPoseState(true);
            for (int id = 0; id < 5; id++)
                Assert.That(state.Read(id).LogicalYGB, Is.EqualTo(0f));
            Assert.That(state.Read(5).LogicalYGB, Is.Null);
            Assert.That(state.Read(-1).LogicalYGB, Is.Null);
        }

        [Test]
        public void UnknownOwnerDoesNotInventAFreshZero()
        {
            var state = new NativeMainActorPoseState(false);
            Assert.That(state.Read(0).LogicalYGB, Is.Null);
            state.SetLogicalY(0, 37.25f);
            Assert.That(state.Read(0).LogicalYGB, Is.EqualTo(37.25f));
        }

        [Test]
        public void ExplicitRawYKeepsItsSingleBitsAndDoesNotChangeHeading()
        {
            var state = new NativeMainActorPoseState(true);
            state.SetNativeYaw(2, -225f);
            state.SetLogicalY(2, BitConverter.Int32BitsToSingle(0x418E6666));
            Assert.That(BitConverter.SingleToInt32Bits(state.Read(2).LogicalYGB.Value), Is.EqualTo(0x418E6666));
            Assert.That(state.Read(2).NativeYawDegrees, Is.EqualTo(-225f));
            Assert.That(state.Read(2).CompatibleHeading, Is.False);
        }

        [Test]
        public void ActualSpaceStepClearsOnlyThatRolesYAndPreservesRawYaw()
        {
            var state = new NativeMainActorPoseState(true);
            state.SetLogicalY(1, 17.8f);
            state.SetLogicalY(2, 37.25f);
            state.SetNativeYaw(2, 585f);
            Assert.That(state.Read(2).LogicalYGB, Is.EqualTo(37.25f), "Enqueue alone must not call NativeSpaceStep.");
            state.NativeSpaceStep(2);
            Assert.That(state.Read(2).LogicalYGB, Is.EqualTo(0f));
            Assert.That(state.Read(2).NativeYawDegrees, Is.EqualTo(585f));
            Assert.That(state.Read(1).LogicalYGB, Is.EqualTo(17.8f));
        }

        [Test]
        public void TrueCopyKeepsUnknownAndUnwrappedHeadingInsteadOfDestinationFallback()
        {
            var state = new NativeMainActorPoseState(false);
            state.SetLogicalY(0, 37.25f);
            state.SetNativeYaw(2, -225f);
            state.CopyRole(2, 0);
            Assert.That(state.Read(0).LogicalYGB, Is.Null);
            Assert.That(state.Read(0).NativeYawDegrees, Is.EqualTo(-225f));
            state.InvalidateLogicalY(2);
            state.CopyRole(2, 2);
            Assert.That(state.Read(2).LogicalYGB, Is.Null);
        }

        [Test]
        public void SnapshotIsForIsolationAndCannotAliasOrPartiallyRestoreInvalidInput()
        {
            var state = new NativeMainActorPoseState(true);
            state.SetLogicalY(0, 37.25f);
            var copy = state.CaptureForIsolation();
            copy[0] = new NativePlayerEntryPose(12f, -225f, false);
            Assert.That(state.Read(0).LogicalYGB, Is.EqualTo(37.25f));
            copy[4] = new NativePlayerEntryPose(float.NaN, null, false);
            Assert.Throws<ArgumentOutOfRangeException>(() => state.RestoreForIsolation(copy));
            Assert.That(state.Read(0).LogicalYGB, Is.EqualTo(37.25f));
        }

        [Test]
        public void UnprovenSelectionDoesNotInventEitherCopyOrDestinationRetention()
        {
            var state = new NativeMainActorPoseState(true);
            state.UnprovenSelection(2, 0);
            Assert.That(state.Read(0).LogicalYGB, Is.EqualTo(0f), "Both possible sources are exactly0.");
            state.SetLogicalY(2, 37.25f);
            state.SetLogicalY(0, 17.8f);
            state.UnprovenSelection(2, 0);
            Assert.That(state.Read(0).LogicalYGB, Is.Null);
        }

        [Test]
        public void AcceptedAutoPositionNeverMislabelsNonzeroOrUnknownAsExactZero()
        {
            var state = new NativeMainActorPoseState(true);
            state.SetLogicalY(1, 37.25f);
            state.SetNativeYaw(1, -225f);
            Assert.That(state.Read(1).LogicalYGB, Is.EqualTo(37.25f), "Enqueue has not accepted a step.");
            state.AcceptedAutoPositionStep(1);
            Assert.That(state.Read(1).LogicalYGB, Is.Null);
            Assert.That(state.Read(1).NativeYawDegrees, Is.EqualTo(-225f));
            state.AcceptedAutoPositionStep(0);
            Assert.That(BitConverter.SingleToInt32Bits(state.Read(0).LogicalYGB.Value), Is.EqualTo(0));
            state.InvalidateLogicalY(2);
            state.AcceptedAutoPositionStep(2);
            Assert.That(state.Read(2).LogicalYGB, Is.Null);
            state.SetLogicalY(3, BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)));
            state.AcceptedAutoPositionStep(3);
            Assert.That(state.Read(3).LogicalYGB, Is.Null, "Negative zero is not the proven native positive-zero outcome.");
        }

        [Test]
        public void ModernBindingAndMovementWrappersExposeOptionalFacingPreservation()
        {
            Assert.That(new ActorEnablePlayerControlCommand(2).CopiesNativePose(), Is.True);
            Assert.That(ActorEnablePlayerControlCommand.ForBindingOnly(2).CopiesNativePose(), Is.False);
            Assert.That(typeof(ActorEnablePlayerControlCommand).GetConstructors().Length, Is.EqualTo(1));
            Assert.That(typeof(ActorEnablePlayerControlCommand).GetProperties().Select(property => property.Name),
                Is.EquivalentTo(new[] { "ActorId" }));
            MethodInfo movementWrapper = typeof(Actor.Controllers.ActorMovementController).GetMethod(
                "MoveTowardsInternal", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(movementWrapper, Is.Not.Null);
            Assert.That(movementWrapper.GetParameters().Length, Is.EqualTo(9));
            Assert.That(movementWrapper.GetParameters()[8].Name, Is.EqualTo("preserveFacing"));
            Assert.That(movementWrapper.GetParameters()[8].DefaultValue, Is.EqualTo(false));
            MethodInfo qualifiedCore = typeof(Actor.Controllers.ActorMovementController).GetMethod(
                "MoveTowardsInternalCore", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(qualifiedCore, Is.Not.Null);
            Assert.That(qualifiedCore.GetParameters().Length, Is.EqualTo(10));
            Assert.That(qualifiedCore.GetParameters()[8].DefaultValue, Is.EqualTo(false));
            Assert.That(qualifiedCore.GetParameters()[9].Name, Is.EqualTo("preserveFacing"));
            Assert.That(qualifiedCore.GetParameters()[9].DefaultValue, Is.EqualTo(false));
        }
    }
}
#endif
