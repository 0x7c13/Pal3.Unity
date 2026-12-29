// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using Core.DataReader.Scn;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;
    using GameBoxRect = Core.Primitives.GameBoxRect;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        private sealed class GhostTrapSoundSpy : IDisposable
        {
            private readonly MiniGameContext _context;
            private readonly Action<string> _previous;
            private readonly List<string> _calls = new();
            internal Action<string> Observe;

            internal GhostTrapSoundSpy(GhostHuntRound round)
            {
                _context = GhostScreen(round).Context;
                _previous = _context.PlaySound;
                _context.PlaySound = name =>
                {
                    _calls.Add(name);
                    Observe?.Invoke(name);
                }; // Never forward: these tests inspect dispatch, not audible playback.
            }

            internal string[] TrapCalls => _calls.Where(name => name is "wd050" or "wd042" or "wd043" or "wd041").ToArray();

            public void Dispose() => _context.PlaySound = _previous;
        }

        private static void GhostTrapSoundsPlaceBossOnOwner(GhostHuntRound round, object trap)
        {
            var rect = (GameBoxRect)Field(trap, "InfoRect");
            var map = (Tilemap)Field(round, "_map");
            Vector3 point = map.GetWorldPosition(new Vector2Int((rect.Left + rect.Right) / 2,
                (rect.Top + rect.Bottom) / 2), 0);
            byte allocation = checked((byte)(GhostMechanicsList(round, "_fixed").Count +
                GhostMechanicsList(round, "_traps").IndexOf(trap)));
            Assert.That(GhostMechanicsOwners(round).GetOwner(point), Is.EqualTo(allocation));
            object boss = GhostMechanicsList(round, "_ghosts")[0];
            Assert.That((int)Field(boss, "Type"), Is.Zero);
            GhostAiStateOf(boss).State = 1; // Proven legal trigger state; this is controlled contact, not natural AI discovery.
            GhostMechanicsPose(boss, point); // Production native pose/Wanted update; real owner scan runs on the next frame.
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostTrapSoundsPurchasedWoodSpearAndStoneSoundAtAdmissionThenOnlyTheirFirstCallback()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 0, 2, 1, 3 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                MiniGameContext context = GhostScreen(round).Context;
                Action<string> originalSound = context.PlaySound;
                using (var spy = new GhostTrapSoundSpy(round))
                {
                    Vector3 anchor = GhostMechanicsFreePoint(round);
                    yield return GhostMechanicsBuy(round, type, anchor); // Actual paid Primary;0..3 also perform the real second confirmation.
                    object trap = GhostMechanicsList(round, "_traps")[0];
                    yield return null;
                    GhostFixtureStartAndPark(round, anchor);
                    GhostTrapSoundsPlaceBossOnOwner(round, trap);
                    string startSound = type is 0 or 2 ? "wd042" : type == 1 ? "wd043" : "wd041";
                    var busyAtAdmission = new List<bool>();
                    var startedAtStartSound = new List<bool>();
                    spy.Observe = name =>
                    {
                        if (name == "wd050")
                            busyAtAdmission.Add((bool)Field(trap, "Busy"));
                        if (name == startSound)
                            startedAtStartSound.Add((bool)Field(trap, "Started"));
                    };
                    yield return TitleGhostFrame(round);
                    Assert.That((bool)Field(trap, "Busy"), Is.True);
                    Assert.That((bool)Field(trap, "Started"), Is.False, "Real contact enqueues after this callback's object actions.");
                    Assert.That(Field(trap, "Context"), Is.SameAs(GhostMechanicsList(round, "_ghosts")[0]));
                    CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    CollectionAssert.AreEqual(new[] { false }, busyAtAdmission, "Admission sound is before the busy/enqueue write.");
                    double deadline = (double)Field(trap, "ReadyAt");
                    // Narrow rejected-request vector: the real scan already admitted this actual purchased trap.
                    Call(round, "QueueTrap", trap, null, false, 9f);
                    Assert.That((double)Field(trap, "ReadyAt"), Is.EqualTo(deadline));
                    CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    yield return TitleGhostFrame(round);
                    Assert.That((bool)Field(trap, "Started"), Is.True);
                    CollectionAssert.AreEqual(new[] { "wd050", startSound }, spy.TrapCalls);
                    CollectionAssert.AreEqual(new[] { true }, startedAtStartSound);
                    yield return TitleGhostFrame(round);
                    yield return TitleGhostFrame(round);
                    Call(round, "QueueTrap", trap, null, false, 0f); // Busy or already-consumed/inactive requests cannot replay either sound.
                    CollectionAssert.AreEqual(new[] { "wd050", startSound }, spy.TrapCalls);
                    GhostScreen(round).Dispose();
                }
                Assert.That(context.PlaySound, Is.SameAs(originalSound), "Spy cleanup restores the actual context delegate.");
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostTrapSoundsSpikeAndFallingHaveNoMovingStartSoundAndFlameOnlyOilPowderHaveNoAdmissionSound()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 4, 7, 8, 5, 6 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                MiniGameContext context = GhostScreen(round).Context;
                Action<string> originalSound = context.PlaySound;
                using (var spy = new GhostTrapSoundSpy(round))
                {
                    Vector3 anchor = GhostMechanicsFreePoint(round);
                    yield return GhostMechanicsBuy(round, type, anchor);
                    object trap = GhostMechanicsList(round, "_traps")[0];
                    yield return null;
                    GhostFixtureStartAndPark(round, anchor);
                    GhostTrapSoundsPlaceBossOnOwner(round, trap);
                    yield return TitleGhostFrame(round);
                    if (type is 5 or 6)
                    {
                        Assert.That((bool)Field(trap, "Busy"), Is.False, "Ordinary contact cannot ignite oil or powder.");
                        Assert.That(spy.TrapCalls, Is.Empty);
                        Call(round, "QueueTrap", trap, null, false, 0f);
                        Assert.That((bool)Field(trap, "Busy"), Is.False);
                        Assert.That(spy.TrapCalls, Is.Empty);
                        // Controlled legal mode2; this exercises the production flame branch, not an invented ordinary contact.
                        Call(round, "QueueTrap", trap, null, true, .5f);
                        Assert.That((bool)Field(trap, "Busy"), Is.True);
                        Assert.That((bool)Field(trap, "Started"), Is.False);
                        double deadline = (double)Field(trap, "ReadyAt");
                        Assert.That(spy.TrapCalls, Is.Empty, "Native65/66 shared42A8C1 does not request wd050 even on accepted flame.");
                        yield return TitleGhostFrame(round, .25f);
                        Assert.That((bool)Field(trap, "Started"), Is.False);
                        Assert.That(spy.TrapCalls, Is.Empty);
                        Call(round, "QueueTrap", trap, null, true, 9f);
                        Assert.That((double)Field(trap, "ReadyAt"), Is.EqualTo(deadline));
                        yield return TitleGhostFrame(round, .25f);
                        Assert.That((bool)Field(trap, "Started"), Is.True);
                        Assert.That((bool)Field(trap, "Active"), Is.False);
                        yield return TitleGhostFrame(round);
                        Assert.That(spy.TrapCalls, Is.Empty);
                    }
                    else
                    {
                        Assert.That((bool)Field(trap, "Busy"), Is.True);
                        Assert.That((bool)Field(trap, "Started"), Is.False);
                        CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                        yield return TitleGhostFrame(round);
                        Assert.That((bool)Field(trap, "Started"), Is.True);
                        yield return TitleGhostFrame(round);
                        CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls,
                            "Spike/falling may produce their impact effects, but never wood/spear/stone's first-action sounds.");
                    }
                    GhostScreen(round).Dispose();
                }
                Assert.That(context.PlaySound, Is.SameAs(originalSound));
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostTrapSoundsBothFixedTypesRejectBusySameOwnerAndCompletionCooldownWithoutReplayingAdmission()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 57, 58 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                MiniGameContext context = GhostScreen(round).Context;
                Action<string> originalSound = context.PlaySound;
                using (var spy = new GhostTrapSoundSpy(round))
                {
                    object trap = GhostMechanicsList(round, "_fixed").Cast<object>()
                        .First(value => (int)((ScnObjectInfo)Field(value, "Info")).Type == type);
                    Vector3 contact = GhostMechanicsFixedPoint(round, trap);
                    // Advance the real editing clock instead of fabricating a first-admission completion timestamp.
                    yield return TitleGhostFrame(round, 11f);
                    yield return null;
                    GhostFixtureStartAndPark(round, contact);
                    Vector3 free = (Vector3)Field(round, "_position");
                    GhostMechanicsSet(round, "_position", contact);
                    yield return TitleGhostFrame(round);
                    Assert.That((bool)Field(trap, "Busy"), Is.True);
                    Assert.That((bool)Field(trap, "Started"), Is.False);
                    CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    Call(round, "ScanFixedContact", free);
                    Call(round, "ScanFixedContact", contact); // Different-owner entry isolates Busy rejection.
                    CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    yield return TitleGhostFrame(round);
                    Assert.That((bool)Field(trap, "Started"), Is.True);
                    CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    for (int frame = 0; frame < 400 && (bool)Field(trap, "Busy"); frame++)
                        yield return TitleGhostFrame(round, .05f);
                    Assert.That((bool)Field(trap, "Busy"), Is.False, "Actual center/scatter effects must finish, not a synthetic completed flag.");
                    CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    float completed = (float)Field(trap, "CompletedAt");
                    Assert.That(completed, Is.EqualTo((double)Field(round, "_absoluteClock")).Within(.001));
                    GhostMechanicsPark(round, contact);
                    free = (Vector3)Field(round, "_position");
                    Call(round, "ScanFixedContact", free);
                    Call(round, "ScanFixedContact", contact); // Actual just-completed cooldown rejection also records this owner.
                    Assert.That((bool)Field(trap, "Busy"), Is.False);
                    // Pure negative gate vector only: retain this real scan's last-owner while temporarily making history eligible.
                    // No frame/action runs during the scoped timestamp override; actual completion time is restored for the real10s leg.
                    try
                    {
                        GhostMechanicsSet(trap, "CompletedAt", (float)((double)Field(round, "_absoluteClock") - 11));
                        Call(round, "ScanFixedContact", contact);
                        Assert.That((bool)Field(trap, "Busy"), Is.False, "Same owner rejects even with no Busy and an eligible cooldown.");
                        CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    }
                    finally
                    {
                        GhostMechanicsSet(trap, "CompletedAt", completed);
                    }
                    Call(round, "ScanFixedContact", free);
                    GhostMechanicsSet(round, "_position", contact);
                    yield return TitleGhostFrame(round, 9.5f);
                    Assert.That((bool)Field(trap, "Busy"), Is.False);
                    CollectionAssert.AreEqual(new[] { "wd050" }, spy.TrapCalls);
                    yield return TitleGhostFrame(round, .6f);
                    Assert.That((bool)Field(trap, "Busy"), Is.True);
                    Assert.That((bool)Field(trap, "Started"), Is.False);
                    CollectionAssert.AreEqual(new[] { "wd050", "wd050" }, spy.TrapCalls,
                        "A new successful contact after10s gets exactly one new admission sound.");
                    GhostScreen(round).Dispose();
                }
                Assert.That(context.PlaySound, Is.SameAs(originalSound));
                AssertQaAudioMuted();
            }
        }
    }
}
#endif
