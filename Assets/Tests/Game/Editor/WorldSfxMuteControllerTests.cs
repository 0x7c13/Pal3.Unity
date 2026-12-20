// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using Audio;
    using NUnit.Framework;

    public sealed class WorldSfxMuteControllerTests
    {
        private sealed class FakeWorldSfxSource : IWorldSfxSource
        {
            public bool IsAlive { get; set; } = true;

            public bool Mute
            {
                get; set;
            }

            public float Volume
            {
                get; set;
            }

            public bool HasClip { get; set; } = true;

            public bool Enabled { get; set; } = true;

            public int PlayCount
            {
                get; private set;
            }

            public int PauseCount
            {
                get; private set;
            }

            public int UnPauseCount
            {
                get; private set;
            }

            public void Play()
            {
                PlayCount++;
            }

            public void Pause()
            {
                PauseCount++;
            }

            public void UnPause()
            {
                UnPauseCount++;
            }
        }

        [Test]
        public void VolumeTracksReusedLoopsAndPlayingOneShotsAcrossSuspension()
        {
            var controller = new WorldSfxMuteController();
            var movement = new FakeWorldSfxSource();
            var oneShot = new FakeWorldSfxSource();
            controller.SetVolume(.5f);
            controller.StartLoop(movement, movement, .8f);
            controller.Register(oneShot, oneShot);
            Assert.That(movement.Volume, Is.EqualTo(.4f));
            Assert.That(oneShot.Volume, Is.EqualTo(.5f));
            controller.StartLoop(movement, movement, .4f);
            Assert.That(movement.Volume, Is.EqualTo(.2f));
            controller.SetReason(WorldSfxMuteReasons.Video, true);
            controller.SetVolume(0f);
            Assert.That(movement.Volume, Is.Zero);
            Assert.That(oneShot.Volume, Is.Zero);
            controller.SetVolume(.75f);
            Assert.That(movement.Mute, Is.True);
            controller.SetReason(WorldSfxMuteReasons.Video, false);
            Assert.That(movement.Volume, Is.EqualTo(.3f));
            Assert.That(oneShot.Volume, Is.EqualTo(.75f));
            Assert.That(movement.PlayCount, Is.EqualTo(2));
            Assert.That(movement.UnPauseCount, Is.EqualTo(1));
        }

        [Test]
        public void CombatAndVideoSuspensionMuteAndPauseActiveLoopsAndRestorePreExistingUserMute()
        {
            var controller = new WorldSfxMuteController();
            var ambientLoop = new FakeWorldSfxSource();
            var preMutedLoop = new FakeWorldSfxSource { Mute = true };
            var battlePreviewSource = new FakeWorldSfxSource();

            controller.StartLoop(ambientLoop, ambientLoop);
            controller.StartLoop(preMutedLoop, preMutedLoop);
            Assert.That(ambientLoop.PlayCount, Is.EqualTo(1));
            Assert.That(ambientLoop.Mute, Is.False);
            Assert.That(preMutedLoop.PlayCount, Is.EqualTo(1));
            Assert.That(preMutedLoop.Mute, Is.True);

            controller.SetReason(WorldSfxMuteReasons.OverworldBattleSuspension, true);
            controller.SetReason(WorldSfxMuteReasons.BattleMusicSession, true);
            controller.SetStateReasons(video: false, combatState: true);

            Assert.That(controller.IsSuspended, Is.True);
            Assert.That(ambientLoop.Mute, Is.True);
            Assert.That(ambientLoop.PauseCount, Is.EqualTo(1));
            Assert.That(preMutedLoop.Mute, Is.True);
            Assert.That(preMutedLoop.PauseCount, Is.EqualTo(1));
            Assert.That(battlePreviewSource.Mute, Is.False);
            Assert.That(battlePreviewSource.PauseCount, Is.Zero);

            controller.SetReason(WorldSfxMuteReasons.BattleMusicSession, false);
            Assert.That(controller.IsSuspended, Is.True);
            Assert.That(ambientLoop.Mute, Is.True);
            Assert.That(ambientLoop.UnPauseCount, Is.Zero);

            controller.SetReason(WorldSfxMuteReasons.OverworldBattleSuspension, false);
            Assert.That(controller.IsSuspended, Is.True);
            Assert.That(ambientLoop.Mute, Is.True);
            Assert.That(ambientLoop.UnPauseCount, Is.Zero);

            controller.SetStateReasons(video: false, combatState: false);
            Assert.That(controller.IsSuspended, Is.False);
            Assert.That(ambientLoop.Mute, Is.False);
            Assert.That(ambientLoop.UnPauseCount, Is.EqualTo(1));
            Assert.That(preMutedLoop.Mute, Is.True);
            Assert.That(preMutedLoop.UnPauseCount, Is.EqualTo(1));

            controller.SetReason(WorldSfxMuteReasons.User, true);
            Assert.That(ambientLoop.Mute, Is.True);

            controller.SetStateReasons(video: true, combatState: false);
            Assert.That(ambientLoop.Mute, Is.True);
            Assert.That(ambientLoop.PauseCount, Is.EqualTo(2));

            controller.SetStateReasons(video: false, combatState: false);
            Assert.That(ambientLoop.UnPauseCount, Is.EqualTo(2));
            Assert.That(ambientLoop.Mute, Is.True);
            Assert.That(preMutedLoop.Mute, Is.True);

            controller.SetReason(WorldSfxMuteReasons.User, false);
            Assert.That(ambientLoop.Mute, Is.False);
            Assert.That(preMutedLoop.Mute, Is.True);
            Assert.That(battlePreviewSource.Mute, Is.False);
            Assert.That(battlePreviewSource.PauseCount, Is.Zero);
        }

        [Test]
        public void UserMuteToggledDuringSuspensionIsPreservedAfterResume()
        {
            var controller = new WorldSfxMuteController();
            var loop = new FakeWorldSfxSource();

            controller.StartLoop(loop, loop);
            controller.SetStateReasons(video: false, combatState: true);
            Assert.That(loop.Mute, Is.True);
            Assert.That(loop.PauseCount, Is.EqualTo(1));

            controller.SetReason(WorldSfxMuteReasons.User, true);
            controller.SetStateReasons(video: false, combatState: false);
            Assert.That(loop.UnPauseCount, Is.EqualTo(1));
            Assert.That(loop.Mute, Is.True);

            controller.SetReason(WorldSfxMuteReasons.User, false);
            Assert.That(loop.Mute, Is.False);
        }

        [Test]
        public void NewLoopCreatedWhileSuspendedDefersPlayAndStaysMutedUntilAllReasonsClear()
        {
            var controller = new WorldSfxMuteController();
            var delayedLoop = new FakeWorldSfxSource();

            controller.SetStateReasons(video: true, combatState: true);
            controller.StartLoop(delayedLoop, delayedLoop);

            Assert.That(delayedLoop.Mute, Is.True);
            Assert.That(delayedLoop.PlayCount, Is.Zero);
            Assert.That(delayedLoop.PauseCount, Is.Zero);

            controller.SetStateReasons(video: false, combatState: true);
            Assert.That(delayedLoop.Mute, Is.True);
            Assert.That(delayedLoop.PlayCount, Is.Zero);

            controller.SetStateReasons(video: false, combatState: false);
            Assert.That(delayedLoop.Mute, Is.False);
            Assert.That(delayedLoop.PlayCount, Is.EqualTo(1));
            Assert.That(delayedLoop.UnPauseCount, Is.Zero);
        }

        [Test]
        public void StoppedLoopBeforeOrDuringSuspensionDoesNotResumeOrPlayAfterSuspension()
        {
            var controller = new WorldSfxMuteController();
            var stoppedBefore = new FakeWorldSfxSource();
            var stoppedDuring = new FakeWorldSfxSource();
            var createdAndStoppedDuring = new FakeWorldSfxSource();

            controller.StartLoop(stoppedBefore, stoppedBefore);
            controller.MarkStopped(stoppedBefore);

            controller.StartLoop(stoppedDuring, stoppedDuring);
            controller.SetStateReasons(video: false, combatState: true);
            Assert.That(stoppedBefore.PauseCount, Is.Zero);
            Assert.That(stoppedDuring.PauseCount, Is.EqualTo(1));

            controller.MarkStopped(stoppedDuring);
            controller.StartLoop(createdAndStoppedDuring, createdAndStoppedDuring);
            controller.MarkStopped(createdAndStoppedDuring);

            controller.SetStateReasons(video: false, combatState: false);
            Assert.That(stoppedBefore.UnPauseCount, Is.Zero);
            Assert.That(stoppedBefore.PlayCount, Is.EqualTo(1));
            Assert.That(stoppedDuring.UnPauseCount, Is.Zero);
            Assert.That(stoppedDuring.PlayCount, Is.EqualTo(1));
            Assert.That(createdAndStoppedDuring.UnPauseCount, Is.Zero);
            Assert.That(createdAndStoppedDuring.PlayCount, Is.Zero);
        }

        [Test]
        public void DeadSourceIsPrunedSafelyAcrossTransitions()
        {
            var controller = new WorldSfxMuteController();
            var source = new FakeWorldSfxSource();

            controller.StartLoop(source, source);
            controller.SetStateReasons(video: false, combatState: true);
            source.IsAlive = false;

            Assert.DoesNotThrow(() => controller.SetStateReasons(video: false, combatState: false));
            Assert.That(controller.TrackedCount, Is.Zero);
        }
    }
}
