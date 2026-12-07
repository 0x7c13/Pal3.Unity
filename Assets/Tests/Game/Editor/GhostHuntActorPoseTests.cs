// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using Core.Primitives;
    using Engine.Extensions;
    using MiniGames;
    using NUnit.Framework;

    public sealed class GhostHuntActorPoseTests
    {
        [Test]
        public void NativePositionKeepsLogicalYAndSynchronizesWantedWithTheLogicalPosition()
        {
            int queries = 0;
            GameBoxVector3 queriedPosition = default;
            var pose = new GhostHuntActorPose(position =>
            {
                queries++;
                queriedPosition = position;
                return 31.125f;
            });
            pose.SetLogical(new GameBoxVector3(1, 17, 2));
            pose.SetWanted(new GameBoxVector3(81, 82, 83));

            pose.SetNativePosition(new GameBoxVector3(25.125f, 9000, -51.4375f));

            Assert.That(pose.Logical, Is.EqualTo(new GameBoxVector3(25.125f, 17, -51.4375f)));
            Assert.That(pose.Wanted, Is.EqualTo(pose.Logical));
            Assert.That(queriedPosition, Is.EqualTo(pose.Logical));
            Assert.That(pose.Ground, Is.EqualTo(new GameBoxVector3(25.125f, 31.125f, -51.4375f)));
            Assert.That(pose.Render, Is.EqualTo(new GameBoxVector3(25.125f, 33.125f, -51.4375f)));
            Assert.That(queries, Is.EqualTo(1));
        }

        [TestCase(0f, 2f)]
        [TestCase(14.233039855957031f, 16.233039855957031f)]
        [TestCase(-17.5f, -15.5f)]
        public void RepeatedRespawnRebuildsTheRenderOffsetWithoutAccumulatingIt(float height, float expectedRenderY)
        {
            int queries = 0;
            var pose = new GhostHuntActorPose(_ =>
            {
                queries++;
                return height;
            });
            for (int i = 0; i < 4; i++)
            {
                pose.SetNativePosition(new GameBoxVector3(125 + i, 2000 + i, -500 - i));
                Assert.That(pose.Render.Y, Is.EqualTo(expectedRenderY));
                Assert.That(pose.Ground.Y, Is.EqualTo(height));
                Assert.That(pose.Logical.Y, Is.Zero, "Incoming spawn Y does not overwrite logical Y.");
            }
            Assert.That(queries, Is.EqualTo(4));
        }

        [Test]
        public void IdleReadsRetainThePreviousCachesUntilAnExplicitSynchronization()
        {
            int queries = 0;
            float height = 8;
            var pose = new GhostHuntActorPose(_ =>
            {
                queries++;
                return height;
            });
            Assert.That(queries, Is.Zero, "Construction must not query an uninitialized scene.");
            pose.SetNativePosition(new GameBoxVector3(23.25f, 0, -45.75f));
            height = 80;

            // The caller's Stop/idle path performs no pose synchronization.
            for (int i = 0; i < 4; i++)
            {
                Assert.That(pose.Logical, Is.EqualTo(new GameBoxVector3(23.25f, 0, -45.75f)));
                Assert.That(pose.Wanted, Is.EqualTo(pose.Logical));
                Assert.That(pose.Ground.Y, Is.EqualTo(8));
                Assert.That(pose.Render.Y, Is.EqualTo(10));
            }
            Assert.That(queries, Is.EqualTo(1));

            pose.SyncGroundAndRender();
            Assert.That(pose.Ground.Y, Is.EqualTo(80));
            Assert.That(pose.Render.Y, Is.EqualTo(82));
            Assert.That(queries, Is.EqualTo(2));
        }

        [Test]
        public void ContinuousMovementKeepsExactXZAndWaitsForExplicitGroundSynchronization()
        {
            int queries = 0;
            GameBoxVector3 queriedPosition = default;
            var pose = new GhostHuntActorPose(position =>
            {
                queries++;
                queriedPosition = position;
                return 7.25f;
            });
            pose.SetNativePosition(new GameBoxVector3(0, 0, 0));
            var candidate = new GameBoxVector3(12.03125f, -3.75f, -24.0625f);
            pose.SetWanted(candidate);
            pose.SetLogical(candidate);

            Assert.That(queries, Is.EqualTo(1));
            Assert.That(pose.Ground, Is.EqualTo(new GameBoxVector3(0, 7.25f, 0)));
            pose.SyncGroundAndRender();

            Assert.That(queriedPosition, Is.EqualTo(candidate));
            Assert.That(pose.Ground, Is.EqualTo(new GameBoxVector3(12.03125f, 7.25f, -24.0625f)));
            Assert.That(pose.Render, Is.EqualTo(new GameBoxVector3(12.03125f, 9.25f, -24.0625f)));
            Assert.That(pose.Render.ToUnityPosition().x, Is.EqualTo(-.6015625f));
            Assert.That(pose.Render.ToUnityPosition().z, Is.EqualTo(-1.203125f));
            Assert.That(queries, Is.EqualTo(2));
        }

        [Test]
        public void CorrectingLogicalPositionDoesNotEraseTheOriginalWantedCandidate()
        {
            var pose = new GhostHuntActorPose(_ => 0);
            pose.SetNativePosition(new GameBoxVector3(10, 0, 20));
            var wanted = new GameBoxVector3(21, 0, 31);
            var accepted = new GameBoxVector3(19, 0, 29);
            pose.SetWanted(wanted);
            pose.SetLogical(accepted);
            pose.SyncGroundAndRender();

            Assert.That(pose.Wanted, Is.EqualTo(wanted));
            Assert.That(pose.Logical, Is.EqualTo(accepted));
            Assert.That(pose.Render, Is.EqualTo(new GameBoxVector3(19, 2, 29)));
        }

        [Test]
        public void TwoGBOffsetIsAddedBeforeUnityConversionAtTheNativeFloatSpill()
        {
            // Controlled units vector, not an authored y01 height claim.
            // (1000.1f + 2f) / 20f differs from 1000.1f / 20f + .1f.
            var pose = new GhostHuntActorPose(_ => 1000.1f);
            pose.SetNativePosition(GameBoxVector3.Zero);

            float actual = pose.Render.ToUnityPosition().y;
            float convertedTooEarly = pose.Ground.ToUnityPosition().y + .1f;
            Assert.That(System.BitConverter.SingleToInt32Bits(actual), Is.EqualTo(0x42486B85));
            Assert.That(System.BitConverter.SingleToInt32Bits(convertedTooEarly), Is.EqualTo(0x42486B84));
            Assert.That(actual, Is.Not.EqualTo(convertedTooEarly));
        }
    }
}
#endif
