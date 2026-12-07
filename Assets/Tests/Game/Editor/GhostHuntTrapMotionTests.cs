// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class GhostHuntTrapMotionTests
    {
        // Fixed literal vectors come from 516BC6 and 434E13..435B4E,
        // with native positions/velocities divided by 20; no Round copy is used.
        [TestCase(0, .9f, 0f, 90f)]
        [TestCase(1, .6f, 0f, 90f)]
        [TestCase(2, .9f, 0f, 90f)]
        [TestCase(3, .5f, 0f, 90f)]
        [TestCase(7, .05f, 0f, 0f)]
        [TestCase(8, .05f, 0f, 0f)]
        public void ConstructorUsesNativeInitialSpeedHeightAndRawXRotation(int type, float speed, float height, float rotation)
        {
            Vector3 origin = new(2, 3, 4);
            var motion = new GhostHuntTrapMotion(type, origin, Vector3.right * 5);
            Assert.That(motion.Origin, Is.EqualTo(origin));
            Assert.That(motion.Position, Is.EqualTo(origin + Vector3.up * height));
            Assert.That(motion.Velocity, Is.EqualTo((type >= 7 ? Vector3.up : Vector3.right) * speed));
            Assert.That(motion.XRotation, Is.EqualTo(rotation));
            Assert.That(motion.WoodAtEndpoint, Is.False);
            Assert.That(motion.Grounded, Is.False);
        }

        [Test]
        public void ArrowUsesOldVelocityForDisplacementAndStillAcceleratesAtZeroDelta()
        {
            var motion = new GhostHuntTrapMotion(1, Vector3.zero, new Vector3(3, 0, 4));
            motion.Advance(.5f, 0f);
            Assert.That(motion.Position.x, Is.EqualTo(.18f).Within(.000001f));
            Assert.That(motion.Position.z, Is.EqualTo(.24f).Within(.000001f));
            Assert.That(motion.Velocity.x, Is.EqualTo(.504f).Within(.000001f));
            Assert.That(motion.Velocity.z, Is.EqualTo(.672f).Within(.000001f));
            Vector3 before = motion.Position;
            motion.Advance(0f, 0f);
            Assert.That(motion.Position, Is.EqualTo(before));
            Assert.That(motion.Velocity.x, Is.EqualTo(.7056f).Within(.000001f));
            Assert.That(motion.Velocity.z, Is.EqualTo(.9408f).Within(.000001f));
        }

        [TestCase(0, 7, 15.37734375f)]
        [TestCase(1, 14, 66.67204095f)]
        [TestCase(3, 12, 9.67140656f)]
        public void NativeSpeedThresholdStopsFurtherIncrementsWithoutClampingOvershoot(int type, int callbacks, float expected)
        {
            var motion = new GhostHuntTrapMotion(type, Vector3.zero, Vector3.forward);
            for (int index = 0; index < callbacks; index++)
                motion.Advance(0f, 0f);
            Assert.That(motion.Position, Is.EqualTo(Vector3.zero));
            Assert.That(motion.Velocity.z, Is.EqualTo(expected).Within(.0001f));
            motion.Advance(0f, 0f);
            Assert.That(motion.Velocity.z, Is.EqualTo(expected).Within(.0001f),
                "The previous native increment crossed the cap; do not clamp the result back to it.");
        }

        [TestCase(0, 7, 13f, .5f)]
        [TestCase(1, 14, 50f, .4f)]
        [TestCase(3, 12, 8f, .28f)]
        public void ThresholdUsesTheCurrentVelocityRatherThanTheSmallerAccelerationVector(int type, int callbacks, float threshold, float acceleration)
        {
            var motion = new GhostHuntTrapMotion(type, Vector3.zero, Vector3.forward);
            for (int index = 0; index < callbacks; index++)
                motion.Advance(0f, 0f);
            Vector3 before = motion.Velocity;
            Assert.That(before.z, Is.GreaterThan(threshold));
            Assert.That(before.z * acceleration, Is.LessThan(threshold),
                "These raw scalar vectors distinguish the ECX velocity receiver from the unpassed stack temporary.");
            motion.Advance(0f, 0f);
            Assert.That(motion.Velocity, Is.EqualTo(before),
                "Comparing the smaller acceleration vector would incorrectly permit another increment here.");
        }

        [Test]
        public void NativeAccelerationDependsOnCallbackCountRatherThanElapsedSeconds()
        {
            var single = new GhostHuntTrapMotion(1, Vector3.zero, Vector3.right);
            var split = new GhostHuntTrapMotion(1, Vector3.zero, Vector3.right);
            single.Advance(1f, 0f);
            split.Advance(.5f, 0f);
            split.Advance(.5f, 0f);
            Assert.That(single.Position.x, Is.EqualTo(.6f).Within(.000001f));
            Assert.That(split.Position.x, Is.EqualTo(.72f).Within(.000001f));
            Assert.That(single.Velocity.x, Is.EqualTo(.84f).Within(.000001f));
            Assert.That(split.Velocity.x, Is.EqualTo(1.176f).Within(.000001f));
        }

        [TestCase(0, 10f)]
        [TestCase(2, 11f)]
        public void WoodExposesTheOvershotCollisionPoseBeforeItsExactEndpointClamp(int type, float finalX)
        {
            Vector3 issuePose = new(1, 2, 3);
            var motion = new GhostHuntTrapMotion(type, issuePose, Vector3.right);
            motion.BeginAdvance(20f, 0f);
            Assert.That(motion.Position, Is.EqualTo(new Vector3(19, 2, 3)),
                "Native OBB/carry checks see the position reached by the old velocity before endpoint clamping.");
            Assert.That(motion.Velocity.x, Is.EqualTo(1.35f).Within(.000001f));
            Assert.That(motion.WoodAtEndpoint, Is.False);
            motion.CompleteAdvance();
            Assert.That(motion.Position, Is.EqualTo(new Vector3(finalX, 2, 3)));
            Assert.That(motion.Origin, Is.EqualTo(issuePose));
            Assert.That(motion.Velocity.x, Is.EqualTo(.9f).Within(.000001f));
            Assert.That(motion.WoodAtEndpoint, Is.True);
        }

        [Test]
        public void BlueWoodReachesTheEndpointAtEqualityButNotImmediatelyBeforeIt()
        {
            var exact = new GhostHuntTrapMotion(0, Vector3.zero, Vector3.forward);
            var before = new GhostHuntTrapMotion(0, Vector3.zero, Vector3.forward);
            exact.Advance(10f, 0f);
            before.Advance(9.999f, 0f);
            Assert.That(exact.Position.z, Is.EqualTo(9f));
            Assert.That(exact.WoodAtEndpoint, Is.True);
            Assert.That(before.Position.z, Is.EqualTo(8.9991f).Within(.000001f));
            Assert.That(before.WoodAtEndpoint, Is.False);
        }

        [Test]
        public void RockRotatesInNativeDegreesAndZeroDeltaStillIncreasesAngularSpeed()
        {
            var motion = new GhostHuntTrapMotion(3, Vector3.zero, Vector3.right);
            motion.Advance(.25f, 0f);
            Assert.That(motion.XRotation, Is.EqualTo(160f).Within(.0001f));
            motion.Advance(0f, 0f);
            Assert.That(motion.XRotation, Is.EqualTo(160f).Within(.0001f));
            motion.Advance(.5f, 0f);
            Assert.That(motion.XRotation, Is.EqualTo(300.28f).Within(.0001f));
            Assert.That(motion.Position.x, Is.EqualTo(.5346f).Within(.000001f));
        }

        [TestCase(7)]
        [TestCase(8)]
        public void FallingRequiresStrictlyCrossingTheSuppliedGroundAndDoesNotEndAtEquality(int type)
        {
            // Purchased Info.Y already includes516DAC's200GB raise. The
            // action normalizes its initial10GB velocity to1GB before moving.
            var motion = new GhostHuntTrapMotion(type, Vector3.up * 10f, Vector3.right);
            motion.Advance(200f, 0f);
            Assert.That(motion.Position.y, Is.EqualTo(0f));
            Assert.That(motion.Grounded, Is.False, "435AE8 uses ground > Y, not >=.");
            Assert.That(motion.Velocity.y, Is.EqualTo(.075f).Within(.000001f));
            motion.Advance(0f, 0f);
            Assert.That(motion.Position.y, Is.Zero);
            Assert.That(motion.Grounded, Is.False);
            Assert.That(motion.Velocity.y, Is.EqualTo(.1125f).Within(.000001f));
            motion.Advance(1f, 0f);
            Assert.That(motion.Position.y, Is.Zero);
            Assert.That(motion.Grounded, Is.True);
            Assert.That(motion.Velocity.y, Is.EqualTo(.16875f).Within(.000001f));
        }

        [Test]
        public void FallingUsesTheLiveGroundSampleAndHasNoHorizontalSpeedCap()
        {
            Vector3 actualPurchasedPose = new(2, 13, 4);
            var motion = new GhostHuntTrapMotion(8, actualPurchasedPose, Vector3.left);
            Assert.That(motion.Position, Is.EqualTo(actualPurchasedPose), "Do not raise the already-offset Info pose twice.");
            for (int index = 0; index < 20; index++)
                motion.Advance(0f, -20f);
            Assert.That(motion.Position, Is.EqualTo(new Vector3(2, 13, 4)));
            Assert.That(motion.Velocity.y, Is.EqualTo(166.2628365f).Within(.001f));
            motion.Advance(1f, 2.5f);
            Assert.That(motion.Position, Is.EqualTo(new Vector3(2, 2.5f, 4)));
            Assert.That(motion.Grounded, Is.True);
        }

        [TestCase(1, 600f)]
        [TestCase(3, 500f)]
        public void LargeDeltaDoesNotInventAProjectileRangeOrDisplacementClamp(int type, float expectedX)
        {
            var motion = new GhostHuntTrapMotion(type, Vector3.zero, Vector3.right);
            motion.Advance(1000f, 0f);
            Assert.That(motion.Position.x, Is.EqualTo(expectedX).Within(.0001f));
            Assert.That(motion.WoodAtEndpoint, Is.False);
            Assert.That(motion.Grounded, Is.False);
        }

        [TestCase(-1)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(9)]
        public void NonMotionTypesAreRejectedInsteadOfInventingAMotionState(int type)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new GhostHuntTrapMotion(type, Vector3.zero, Vector3.forward));
        }
    }
}
#endif
