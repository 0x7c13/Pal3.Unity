// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class GhostHuntTrapAnglesTests
    {
        // Independent finite references derived from the original branch/constants.
        // They are not recorded Windows CRT/native-engine dynamic samples.
        [TestCase(-.6f, .6f, 45f)]
        [TestCase(-.6f, -.6f, -225.0000152587890625f)]
        [TestCase(.6f, -.6f, -135f)]
        [TestCase(.6f, .6f, -45f)]
        [TestCase(-.6f, 0f, 90f)]
        [TestCase(.6f, 0f, -90f)]
        [TestCase(0f, .6f, 0f)]
        [TestCase(0f, -.6f, -180f)]
        public void EditingYawPreservesTheOriginalQuadrantAndAxisBranches(float x, float z, float expected)
        {
            Assert.That(GhostHuntTrapAngles.EditingYaw(Vector3.zero, new Vector3(x, 0, z)), Is.EqualTo(expected));
        }

        [Test]
        public void EditingYawIgnoresHeightsAndDoesNotInventACoincidentHeading()
        {
            Assert.That(GhostHuntTrapAngles.EditingYaw(new Vector3(0, 37, 0), new Vector3(-.6f, -91, -.6f)),
                Is.EqualTo(-225.0000152587890625f));
            Assert.That(float.IsNaN(GhostHuntTrapAngles.EditingYaw(Vector3.one, Vector3.one)), Is.True,
                "The caller's original-anchor rectangle gate prevents this divide-zero input naturally.");
        }

        [TestCase(225f, .7071067094802856f, -.7071068286895752f)]
        [TestCase(-225f, -.7071067094802856f, -.7071068286895752f)]
        public void RawDirectionDoesNotWrapPositiveOrNegative225Degrees(float yaw, float expectedX, float expectedZ)
        {
            Vector3 raw = GhostHuntTrapAngles.RawDirection(yaw, 90);
            Assert.That(raw.x, Is.EqualTo(expectedX));
            Assert.That(raw.y, Is.EqualTo(-4.371138828673793e-8f));
            Assert.That(raw.z, Is.EqualTo(expectedZ));
        }

        [TestCase(0f, 0f, 1f)]
        [TestCase(90f, -1f, -4.371138828673793e-8f)]
        [TestCase(-90f, 1f, -4.371138828673793e-8f)]
        [TestCase(-180f, -8.742277657347586e-8f, -1f)]
        public void RawAxisDirectionsKeepNativeTrigonometricResidues(float yaw, float expectedX, float expectedZ)
        {
            Vector3 raw = GhostHuntTrapAngles.RawDirection(yaw, 90);
            Assert.That(raw.x, Is.EqualTo(expectedX));
            Assert.That(raw.y, Is.EqualTo(-4.371138828673793e-8f));
            Assert.That(raw.z, Is.EqualTo(expectedZ));
        }

        [Test]
        public void OriginalRawYawIsNotTheCanonicalHeadingAtTheFloatSpills()
        {
            float yaw = GhostHuntTrapAngles.EditingYaw(Vector3.zero, new Vector3(-.6f, 0, -.6f));
            Vector3 raw = GhostHuntTrapAngles.RawDirection(yaw, 90);
            Vector3 wrapped = GhostHuntTrapAngles.RawDirection(135f, 90);
            Assert.That(raw.x, Is.EqualTo(-.70710688829422f));
            Assert.That(raw.z, Is.EqualTo(-.7071066498756409f));
            Assert.That(wrapped.x, Is.EqualTo(-.7071067690849304f));
            Assert.That(wrapped.z, Is.EqualTo(-.7071067690849304f));
            Assert.That(raw.x, Is.Not.EqualTo(wrapped.x), "Modulo360 is geometrically similar but does not preserve float spill inputs.");
        }

        [Test]
        public void RawDirectionConsumesPitchAndRollWithoutFlatteningOrScaling()
        {
            // A controlled nonzero-Z vector isolates the full 431ED2 expression;
            // authored purchased traps normally begin with Z=0 and X=90 or0.
            Vector3 raw = GhostHuntTrapAngles.RawDirection(11, 13, 19);
            Assert.That(raw.x, Is.EqualTo(.2790023386478424f));
            Assert.That(raw.y, Is.EqualTo(.9212849736213684f));
            Assert.That(raw.z, Is.EqualTo(.2709088921546936f));
            Assert.That(raw.sqrMagnitude, Is.GreaterThan(.99f), "A direction is reflected but never divided by20.");
        }

        [Test]
        public void RawDirectionLeavesTheFinalNormalizationToTheMotionCaller()
        {
            Vector3 raw = GhostHuntTrapAngles.RawDirection(135, 90);
            Assert.That(raw.x, Is.EqualTo(-.7071067690849304f));
            // Unity's normalization can round back to the input on this
            // platform. Check the stored native components directly instead
            // of relying on Normalize to be a distinguishable negative control.
            Assert.That(System.BitConverter.SingleToInt32Bits(raw.x),
                Is.EqualTo(System.BitConverter.SingleToInt32Bits(-.7071067690849304f)));
            Assert.That(System.BitConverter.SingleToInt32Bits(raw.z),
                Is.EqualTo(System.BitConverter.SingleToInt32Bits(-.7071067690849304f)));
            double lengthSquared = (double)raw.x * raw.x + (double)raw.y * raw.y + (double)raw.z * raw.z;
            Assert.That(lengthSquared, Is.LessThan(1d));
            Assert.That(raw.y, Is.Not.Zero, "An XZ cursor normalization would also erase the native tinyY.");
        }

        [Test]
        public void EditingYawConsumesAnAlreadySnappedCursorPoint()
        {
            Vector3 anchor = new(-.3f, 0, .3f); // Native tile center(6,6).
            Vector3 cellCenter = new(-.9f, 0, .9f); // Native tile center(18,18).
            Vector3 continuousCursor = new(-.95f, 0, .9f); // Same tile, native X19.
            Assert.That(GhostHuntTrapAngles.EditingYaw(anchor, cellCenter), Is.EqualTo(45f));
            Assert.That(GhostHuntTrapAngles.EditingYaw(anchor, continuousCursor), Is.Not.EqualTo(45f),
                "The helper does not guess a NAV origin: Root must pass Ground(cursor), not the raw pointer world point.");
        }
    }
}
#endif
