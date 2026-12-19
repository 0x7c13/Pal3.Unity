// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using GamePlay;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class SavingPointInteractionRulesTests
    {
        [Test]
        public void SelectedPointUsesStrictThreeDimensionalSixHundredAndPreservesFiniteTimes()
        {
            Assert.That(SavingPointInteractionRules.CanSelect(Vector3.zero, new Vector3(29.99f, 0, 0), 0, 0, 1), Is.True);
            Assert.That(SavingPointInteractionRules.CanSelect(Vector3.zero, new Vector3(30, 0, 0), 0, 0, 255), Is.False);
            Assert.That(SavingPointInteractionRules.CanSelect(Vector3.zero, new Vector3(0, 30, 0), 0, 0, 255), Is.False);
            Assert.That(SavingPointInteractionRules.CanSelect(Vector3.zero, Vector3.zero, 0, 1, 255), Is.False);
            Assert.That(SavingPointInteractionRules.CanSelect(Vector3.zero, Vector3.zero, 0, 0, 0), Is.False);
        }

        [Test]
        public void SpaceUsesOneHundredRatherThanTheSelectedPointRange()
        {
            Assert.That(SavingPointInteractionRules.IsNearForSpace(Vector3.zero, new Vector3(4.99f, 0, 0), Vector3.right), Is.True);
            Assert.That(SavingPointInteractionRules.IsNearForSpace(Vector3.zero, new Vector3(5, 0, 0), Vector3.right), Is.True,
                "The one-GB model radius leaves the exact 100 GB center distance eligible.");
            Assert.That(SavingPointInteractionRules.IsNearForSpace(Vector3.zero, new Vector3(5, 0, .05f), Vector3.right), Is.False,
                "Squared distance equal to 10000 + radius squared fails the native strict comparison.");
            Assert.That(SavingPointInteractionRules.IsNearForSpace(Vector3.zero, new Vector3(4.9f, 0, 0), Vector3.left), Is.False);
            Assert.That(SavingPointInteractionRules.IsNearForSpace(Vector3.zero, new Vector3(4.79f, 0, 0), Vector3.left), Is.True);
            Assert.That(SavingPointInteractionRules.IsNearForSpace(Vector3.zero, new Vector3(1, 6, 0), Vector3.left), Is.True);
        }

        [TestCase(12f)]
        [TestCase(1f)]
        public void ApproachTargetsTheFortyEightRingEvenWhenThePlayerMustWalkAway(float distance)
        {
            var player = new Vector3(distance, 9, 0);
            Vector3 target = SavingPointInteractionRules.GetApproachTarget(player, Vector3.zero);
            Assert.That(target, Is.EqualTo(new Vector3(2.4f, 9, 0)));
        }

        [Test]
        public void BlockedApproachUsesTheHorizontalNativeObbAndRoleRadiusRestriction()
        {
            Assert.That(SavingPointInteractionRules.IsWithinFinalDistance(new Vector3(6.6f, 50, 0), Vector3.zero), Is.True);
            Assert.That(SavingPointInteractionRules.IsWithinFinalDistance(new Vector3(6.601f, 0, 0), Vector3.zero), Is.False);
            Assert.That(SavingPointInteractionRules.IsWithinFinalDistance(new Vector3(5, 0, 0), Vector3.zero), Is.True,
                "The final restriction must not incorrectly require reaching the 48 GB movement target.");
        }

        [Test]
        public void SpaceKeepsSelectedAndLastEligibleScnDistancesSeparate()
        {
            var info = new Core.DataReader.Scn.ScnObjectInfo
            {
                Type = Core.Contract.Enums.SceneObjectType.SavingPoint,
                Times = 255,
                LayerIndex = 0,
                TriggerType = 0
            };
            var candidates = new[]
            {
                new SavingPointInteractionRules.SpaceCandidate(info, true, new Vector3(3, 0, 0)),
                new SavingPointInteractionRules.SpaceCandidate(info, true, new Vector3(20, 0, 0)),
            };
            var (selected, nearest, last) = SavingPointInteractionRules.FindNativeSpaceCandidate(candidates, Vector3.zero,
                Vector3.right, 0);
            Assert.That(selected, Is.Zero);
            Assert.That(nearest, Is.EqualTo(9f));
            Assert.That(last, Is.EqualTo(400f));
            Assert.That(SavingPointInteractionRules.PassesSavingPointSpaceRange(last), Is.False,
                "The original last-distance gate rejects the nearer save point.");
            candidates[1] = new SavingPointInteractionRules.SpaceCandidate(info, false, new Vector3(20, 0, 0));
            (selected, nearest, last) = SavingPointInteractionRules.FindNativeSpaceCandidate(candidates, Vector3.zero,
                Vector3.right, 0);
            Assert.That(selected, Is.Zero);
            Assert.That(nearest, Is.EqualTo(9f));
            Assert.That(last, Is.EqualTo(9f));
            Assert.That(SavingPointInteractionRules.PassesSavingPointSpaceRange(last), Is.True);
        }

        [Test]
        public void TouchUsesTheNearbyFinalRingWithoutTheNarrowNativeFacingGate()
        {
            var player = Vector3.zero;
            var point = new Vector3(6.5f, 0, 0);
            Assert.That(SavingPointInteractionRules.IsNearForSpace(player, point, Vector3.left), Is.False);
            Assert.That(SavingPointInteractionRules.CanSelectFromTouch(player, point, 0, 0, 255), Is.True);
            Assert.That(SavingPointInteractionRules.CanSelectFromTouch(player, new Vector3(6.61f, 0, 0), 0, 0, 255), Is.False);
            Assert.That(SavingPointInteractionRules.CanSelectFromTouch(player, point, 0, 1, 255), Is.False);
            Assert.That(SavingPointInteractionRules.CanSelectFromTouch(player, point, 0, 0, 0), Is.False);
        }

        [Test]
        public void TouchNearbyPointDoesNotInheritALaterDistantObjectsNativeSpaceRange()
        {
            var point = new Core.DataReader.Scn.ScnObjectInfo
            {
                Type = Core.Contract.Enums.SceneObjectType.SavingPoint,
                Times = 255,
                LayerIndex = 0,
            };
            var clutter = new Core.DataReader.Scn.ScnObjectInfo
            {
                Type = Core.Contract.Enums.SceneObjectType.Chest,
                Times = 255,
                LayerIndex = 0,
            };
            var candidates = new[]
            {
                new SavingPointInteractionRules.SpaceCandidate(point, true, new Vector3(3, 0, 0)),
                new SavingPointInteractionRules.SpaceCandidate(clutter, true, new Vector3(20, 0, 0)),
            };
            var (selected, nearest, last) = SavingPointInteractionRules.FindNativeSpaceCandidate(candidates, Vector3.zero,
                Vector3.right, 0);
            Assert.That(selected, Is.Zero);
            Assert.That(nearest, Is.EqualTo(9f));
            Assert.That(SavingPointInteractionRules.PassesSavingPointSpaceRange(last), Is.False);
            Assert.That(SavingPointInteractionRules.CanSelectFromTouch(Vector3.zero,
                candidates[selected].Position, 0, 0, point.Times), Is.True);
        }

        [Test]
        public void StraightLineChecksBothEndpointsAndUsesTheNativeHalfSlopeTie()
        {
            Assert.That(SavingPointInteractionRules.IsStraightLineClear(Vector2Int.zero, new Vector2Int(4, 2),
                (x, y) => x != 4 || y != 2), Is.False);
            Assert.That(SavingPointInteractionRules.IsStraightLineClear(Vector2Int.zero, new Vector2Int(4, 2),
                (x, y) => x != 1 || y != 1), Is.False,
                "Native error >= 0 advances the minor axis on the exact half-slope tie.");
            Assert.That(SavingPointInteractionRules.IsStraightLineClear(Vector2Int.zero, new Vector2Int(4, 2),
                (x, y) => x != 1 || y != 0), Is.True);
            Assert.That(SavingPointInteractionRules.IsStraightLineClear(Vector2Int.zero, Vector2Int.zero,
                (x, y) => false), Is.False);
        }
    }
}
