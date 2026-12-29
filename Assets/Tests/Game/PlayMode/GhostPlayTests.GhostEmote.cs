// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Engine.Extensions;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        private static GhostHuntBossEmoteOwner GhostEmoteOwner(GhostHuntRound round) =>
            (GhostHuntBossEmoteOwner)Field(round, "_bossEmote");

        private static IList GhostEmoteSlots(GhostHuntBossEmoteOwner owner) => (IList)Field(owner, "_slots");

        private static GhostHuntEmoteClock GhostEmoteClock(object slot) => (GhostHuntEmoteClock)Field(slot, "Clock");

        private static UnityEngine.UIElements.Image GhostEmoteImage(object slot) => (UnityEngine.UIElements.Image)Field(slot, "Image");

        private static bool GhostEmoteVisible(object slot) => (bool)Field(slot, "Visible");

        private static object GhostEmoteBoss(GhostHuntRound round) => GhostMechanicsList(round, "_ghosts").Cast<object>()
            .Single(ghost => (int)Field(ghost, "Type") == 0);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteSixSlotsOverflowAndOlderParentCompletionClearTheSharedHeadRequest()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            IList slots = GhostEmoteSlots(owner);
            // Controlled repeated presentation requests on the actual bound
            // owner, not six naturally played bear collisions or fake slots.
            for (int count = 0; count < 6; count++)
                owner.ShowBossDizzy();
            Assert.That(slots.Cast<object>().Count(GhostEmoteVisible), Is.EqualTo(6));
            yield return TitleGhostFrame(round, .21f);
            Assert.That(slots.Cast<object>().All(slot => GhostEmoteClock(slot).Frame == 1), Is.True);
            owner.ShowBossDizzy();
            Assert.That(GhostEmoteClock(slots[0]).Frame, Is.Zero, "All slots busy reuses allocation zero.");
            Assert.That(slots.Cast<object>().Skip(1).All(slot => GhostEmoteClock(slot).Frame == 1), Is.True);
            for (int count = 0; count < 17; count++)
                yield return TitleGhostFrame(round, .21f);
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(2));
            Assert.That(slots.Cast<object>().Skip(1).All(slot => GhostEmoteClock(slot).LoopsPassed == 3), Is.True);
            Assert.That(slots.Cast<object>().Count(GhostEmoteVisible), Is.EqualTo(6));
            yield return TitleGhostFrame(round);
            Assert.That(slots.Cast<object>().Count(GhostEmoteVisible), Is.EqualTo(1));
            Assert.That(GhostEmoteVisible(slots[0]), Is.True);
            Assert.That(GhostEmoteImage(slots[0]).visible, Is.False,
                "Native reverse UI order completes slots5..1 before reused slot0 publishes in this same callback.");
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero,
                "An older completed slot clears the same actor flag even while allocation zero still runs.");
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slots[0]), Is.True);
            Assert.That(GhostEmoteImage(slots[0]).visible, Is.False);
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(2));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteTwoSlotsPublishNewerOneBeforeOlderCompletionClearsTheSharedFlag()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            IList slots = GhostEmoteSlots(owner);
            owner.ShowBossDizzy(); // controlled requests on the actual bound owner
            for (int count = 0; count < 17; count++)
            {
                yield return TitleGhostFrame(round, .21f);
            }
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(2));
            Assert.That(GhostEmoteClock(slots[0]).Frame, Is.EqualTo(5));
            owner.ShowBossDizzy();
            Assert.That(GhostEmoteVisible(slots[1]), Is.True);
            yield return TitleGhostFrame(round, .21f);
            Assert.That(GhostEmoteClock(slots[0]).LoopsPassed, Is.EqualTo(3));
            Assert.That(GhostEmoteVisible(slots[0]), Is.True,
                "Child completes after its parent poll, so its allocation survives to the next callback.");
            Assert.That(GhostEmoteClock(slots[1]).Frame, Is.EqualTo(1));
            Assert.That((int)Field(owner, "_headRequest"), Is.EqualTo(2));
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slots[0]), Is.False);
            Assert.That(GhostEmoteVisible(slots[1]), Is.True);
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero);
            Assert.That(GhostEmoteImage(slots[1]).visible, Is.True,
                "Native slot1 publishes before slot0 clears the shared flag, the reverse of overflow reuse.");
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slots[1]), Is.True);
            Assert.That(GhostEmoteImage(slots[1]).visible, Is.False);
            Assert.That(GhostEmoteClock(slots[1]).Frame, Is.EqualTo(1));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteEighteenStrictChildAdvancesNeedAnotherParentPollEvenDuringFailureResult()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            owner.ShowBossDizzy();
            object slot = GhostEmoteSlots(owner)[0];
            var clock = GhostEmoteClock(slot);
            yield return TitleGhostFrame(round);
            Assert.That(clock.Frame, Is.Zero);
            yield return TitleGhostFrame(round, .2f);
            Assert.That(clock.Frame, Is.EqualTo(1), "Single .2 is greater than the original unrounded1/5 threshold.");
            yield return TitleGhostFrame(round, 4f);
            Assert.That(clock.Frame, Is.EqualTo(2), "One huge callback advances only one child frame and drops excess time.");
            Assert.That(clock.Past, Is.Zero);
            GhostMechanicsSet(round, "_hp", 0); // controlled loss through the actual next outcome check
            for (int advances = 3; advances <= 18; advances++)
            {
                yield return TitleGhostFrame(round, .21f);
                Assert.That((bool)Field(round, "_finished"), Is.True);
                Assert.That((bool)Field(round, "_won"), Is.False);
                Assert.That(clock.LoopsPassed, Is.EqualTo(advances / 6));
                Assert.That(clock.Frame, Is.EqualTo(advances == 18 ? 5 : advances % 6));
                Assert.That(GhostEmoteVisible(slot), Is.True);
            }
            Assert.That(clock.LoopsPassed, Is.EqualTo(3));
            yield return TitleGhostFrame(round);
            Assert.That(GhostEmoteVisible(slot), Is.False);
            Assert.That(GhostEmoteImage(slot).visible, Is.False);
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero);
            Assert.That(GhostScreen(round).IsOpen, Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostEmoteBeginPreservesOldSlotClocksWhileResetDisposesThemAndRejectsLateOwnerUpdates()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            var owner = GhostEmoteOwner(round);
            object oldBoss = GhostEmoteBoss(round);
            owner.ShowBossDizzy();
            IList slots = GhostEmoteSlots(owner);
            object oldSlot = slots[0];
            yield return TitleGhostFrame(round, .21f);
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(1));
            Call(round, "Begin", 1);
            Assert.That(GhostEmoteOwner(round), Is.SameAs(owner));
            Assert.That(Field(owner, "_boss"), Is.Null);
            Assert.That((int)Field(owner, "_headRequest"), Is.Zero);
            Assert.That(GhostEmoteVisible(oldSlot), Is.True);
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(1));
            yield return TitleGhostFrame(round, .21f);
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(2), "Editing does not reset or pause the old global UI slot.");
            Assert.That(GhostEmoteImage(oldSlot).visible, Is.False);
            yield return GhostPropsStart(round);
            object newBoss = GhostEmoteBoss(round);
            Assert.That(newBoss, Is.Not.SameAs(oldBoss));
            Assert.That(Field(owner, "_boss"), Is.SameAs(GhostRecoveryModel(newBoss)));
            Assert.That(GhostEmoteVisible(oldSlot), Is.True);
            owner.ShowBossDizzy();
            Assert.That(GhostEmoteVisible(slots[1]), Is.True, "The old visible slot remains allocated after actual Start rebinding.");
            Texture texture = GhostEmoteImage(oldSlot).image;
            UnityEngine.UIElements.Image[] oldImages = slots.Cast<object>().Select(GhostEmoteImage).ToArray();
            int oldFrame = GhostEmoteClock(oldSlot).Frame;
            MiniGameScreen oldScreen = GhostScreen(round);
            GameScene oldWorld = Get<SceneManager>().GetCurrentScene();
            Assert.That(oldWorld, Is.Not.Null);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(oldScreen.IsOpen, Is.False);
            Assert.That((bool)Field(owner, "_disposed"), Is.True);
            owner.AdvanceUi(1000f);
            owner.CaptureAfterActorRender();
            Assert.That(GhostEmoteClock(oldSlot).Frame, Is.EqualTo(oldFrame));
            Assert.Throws<ObjectDisposedException>(() => owner.ShowBossDizzy());
            yield return null;
            Assert.That(oldImages.All(image => image.panel == null), Is.True);
            Assert.That(texture == null, Is.True, "Screen owns the one shared texture and releases it on Reset.");
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null, "Reset disposes the admitted world as well as the mini-game.");
            GameScene newWorld = SceneStorageLoad("q01", "n04");
            Assert.That(newWorld, Is.Not.Null.And.SameAs(Get<SceneManager>().GetCurrentScene()).And.Not.SameAs(oldWorld));
            Assert.That(newWorld.GetActorGameEntity(0).IsNullOrDisposed(), Is.False);
            GhostHuntRound next = OpenTitleGhost(0);
            yield return ReadyTitleGhost(next);
            var newOwner = GhostEmoteOwner(next);
            Assert.That(newOwner, Is.Not.SameAs(owner));
            oldScreen.Advance(1000f, default);
            owner.AdvanceUi(1000f);
            owner.CaptureAfterActorRender();
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(next)));
            Assert.That(GhostEmoteSlots(newOwner).Cast<object>().Any(GhostEmoteVisible), Is.False);
            Assert.That((int)Field(newOwner, "_headRequest"), Is.Zero);
            AssertQaAudioMuted();
        }
    }
}
#endif
