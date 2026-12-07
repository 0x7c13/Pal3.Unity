// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using Audio;
    using NUnit.Framework;

    public sealed class Native2DSoundPolicyTests
    {
        [Test]
        public void FiveSameFrameRequestsUseFourSlotsAndTheFifthPreemptsTheOldestToken()
        {
            var policy = new Native2DSoundPolicy();
            var voices = new Native2DSoundPolicy.Playback[5];
            for (int index = 0; index < voices.Length; index++)
                voices[index] = policy.Play("wd001", 1);
            Assert.That(new[] { voices[0].Slot, voices[1].Slot, voices[2].Slot, voices[3].Slot, voices[4].Slot },
                Is.EqualTo(new[] { 0, 1, 2, 3, 0 }));
            Assert.That(policy.IsCurrent(voices[0]), Is.False);
            Assert.That(policy.IsPlaying(voices[0]), Is.False);
            Assert.That(policy.Complete(voices[0]), Is.False, "Old owner completion cannot stop the fifth voice in its reused slot.");
            Assert.That(policy.IsPlaying(voices[4]), Is.True);
            Assert.That(policy.StopFirst("WD001"), Is.SameAs(voices[1]), "Stop scans cache order, skipping the preempted first node.");
            Assert.That(policy.IsPlaying(voices[4]), Is.True);
            Assert.That(policy.StopFirst("wd001"), Is.SameAs(voices[2]));
            Assert.That(policy.StopFirst("wd001"), Is.SameAs(voices[3]));
            Assert.That(policy.StopFirst("wd001"), Is.SameAs(voices[4]));
            Assert.That(policy.StopFirst("wd001"), Is.Null);
        }

        [Test]
        public void FirstCachedInactiveNameIsRestartedEvenWhenALaterSameNameIsPlaying()
        {
            var policy = new Native2DSoundPolicy();
            var first = policy.Play("wa033", 1);
            var second = policy.Play("WA033", 0);
            Assert.That(policy.Complete(first), Is.True);
            var restart = policy.Play("Wa033", 3);
            Assert.That(restart.Slot, Is.Zero);
            Assert.That(restart.LoopCount, Is.EqualTo(3));
            Assert.That(restart.DetachedSlot, Is.EqualTo(-1));
            Assert.That(policy.IsCurrent(first), Is.False);
            Assert.That(policy.Complete(first), Is.False);
            Assert.That(policy.IsPlaying(second), Is.True);
            Assert.That(policy.StopFirst("wa033"), Is.SameAs(restart));
            Assert.That(policy.IsPlaying(second), Is.True);
        }

        [Test]
        public void APlayingFirstCachedNameDoesNotReuseALaterInactiveDuplicate()
        {
            var policy = new Native2DSoundPolicy();
            var first = policy.Play("wa033", 0);
            var later = policy.Play("wa033", 1);
            Assert.That(policy.Complete(later), Is.True);
            var third = policy.Play("wa033", 1);
            Assert.That(third.Slot, Is.EqualTo(2), "A new cache node takes an empty handle before the inactive duplicate's handle1.");
            Assert.That(policy.IsPlaying(first), Is.True);
            Assert.That(policy.IsCurrent(later), Is.True);
            Assert.That(policy.IsPlaying(later), Is.False);
            Assert.That(policy.IsPlaying(third), Is.True);
        }

        [Test]
        public void EmptyHandlesPrecedeIdleAndIdlePrecedesOldestPlayingHandle()
        {
            var policy = new Native2DSoundPolicy();
            var a = policy.Play("a", 1);
            var b = policy.Play("b", 1);
            Assert.That(policy.Complete(a), Is.True);
            var c = policy.Play("c", 1);
            Assert.That(c.Slot, Is.EqualTo(2), "An unused handle is preferred over completed handle0.");
            var d = policy.Play("d", 1);
            Assert.That(d.Slot, Is.EqualTo(3));
            var e = policy.Play("e", 1);
            Assert.That(e.Slot, Is.Zero, "With no empties, completed handle0 is reused.");
            Assert.That(policy.Complete(c), Is.True);
            var f = policy.Play("f", 1);
            Assert.That(f.Slot, Is.EqualTo(2), "Completed handle2 wins before still-playing oldest handle1.");
            Assert.That(policy.IsCurrent(c), Is.False);
            Assert.That(policy.Complete(c), Is.False);
            Assert.That(policy.IsPlaying(f), Is.True);
            Assert.That(policy.IsPlaying(b), Is.True);
            Assert.That(policy.IsPlaying(d), Is.True);
        }

        [Test]
        public void RestartingAnIdleCachedHandleDoesNotRefreshItsAttachmentAge()
        {
            var policy = new Native2DSoundPolicy();
            var oldest = policy.Play("old", 1);
            var next = policy.Play("next", 1);
            policy.Play("third", 1);
            policy.Play("fourth", 1);
            Assert.That(policy.Complete(oldest), Is.True);
            var restart = policy.Play("old", 0);
            Assert.That(restart.Slot, Is.Zero);
            Assert.That(restart.LoopCount, Is.Zero, "The policy preserves native infinite loop0 without synthesizing a finite completion.");
            var newcomer = policy.Play("new", 1);
            Assert.That(newcomer.Slot, Is.Zero, "The restart did not reattach; it is still older than slot1.");
            Assert.That(policy.IsCurrent(restart), Is.False);
            Assert.That(policy.Complete(restart), Is.False);
            Assert.That(policy.IsPlaying(newcomer), Is.True);
            Assert.That(policy.IsPlaying(next), Is.True);
        }

        [Test]
        public void ThirtyTwoNodeReplacementCursorSurvivesClearAndDetachesTheCorrectLiveNode()
        {
            var policy = new Native2DSoundPolicy();
            for (int index = 0; index < 33; index++)
                policy.Play("before" + index, 1); // One replacement advances the cache cursor to1.
            policy.Clear();
            for (int index = 0; index < 32; index++)
                policy.Play("after" + index, 1);
            var revivedSecondCacheNode = policy.Play("after1", 0);
            Assert.That(revivedSecondCacheNode.Slot, Is.Zero);
            var overflow = policy.Play("overflow", 1);
            Assert.That(overflow.DetachedSlot, Is.Zero, "Cache position1, not0, is replaced after ClearSndBuf.");
            Assert.That(overflow.Slot, Is.Zero, "The cache eviction freed exactly this handle before allocation.");
            Assert.That(policy.IsCurrent(revivedSecondCacheNode), Is.False);
            Assert.That(policy.Complete(revivedSecondCacheNode), Is.False);
            Assert.That(policy.StopFirst("after1"), Is.Null);
            var retainedFirstCacheNode = policy.Play("after0", 1);
            Assert.That(retainedFirstCacheNode.DetachedSlot, Is.EqualTo(-1), "Cache position0 was retained and reused, not recreated by another eviction.");
            Assert.That(retainedFirstCacheNode.Slot, Is.EqualTo(1));
            Assert.That(policy.IsPlaying(overflow), Is.True);
        }

        [Test]
        public void ClearInvalidatesEveryOldPlaybackBeforeANewSlotZeroOwner()
        {
            var policy = new Native2DSoundPolicy();
            var oldLoop = policy.Play("wa033", 0);
            var oldOneShot = policy.Play("wd001", 1);
            policy.Clear();
            var current = policy.Play("new", 1);
            Assert.That(current.Slot, Is.Zero);
            Assert.That(policy.IsCurrent(oldLoop), Is.False);
            Assert.That(policy.IsCurrent(oldOneShot), Is.False);
            Assert.That(policy.Complete(oldLoop), Is.False);
            Assert.That(policy.Complete(oldOneShot), Is.False);
            Assert.That(policy.StopFirst("wa033"), Is.Null);
            Assert.That(policy.IsPlaying(current), Is.True);
        }
    }
}
#elif PAL3A
namespace Pal3.Game.Tests
{
    using MiniGames;
    using NUnit.Framework;

    public sealed class EncampVariantIsolationTests
    {
        [Test]
        public void Pal3ADoesNotCompileThePal3EncampRoundOrTwoDSoundPolicy()
        {
            var game = typeof(MiniGameContext).Assembly;
            Assert.That(game.GetType("Pal3.Game.MiniGames.EncampRoundState", throwOnError: false), Is.Null);
            Assert.That(game.GetType("Pal3.Game.Audio.Native2DSoundPolicy", throwOnError: false), Is.Null);
        }
    }
}
#endif
