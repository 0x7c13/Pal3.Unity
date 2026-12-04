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
    using Command.Extensions;
    using Engine.Extensions;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class GhostRecoveryRandomScope : IDisposable
        {
            private readonly uint _state = NativeType17Random.State;
            private readonly uint _battleState = NativeBattleRandom.State;
            private readonly uint _battleCalls = NativeBattleRandom.CallCount;

            public void Dispose()
            {
                NativeType17Random.Restore(_state);
                NativeBattleRandom.Restore(_battleState, _battleCalls);
            }
        }

        private static GhostHuntRecovery GhostRecoveryOwner(GhostHuntRound round) => (GhostHuntRecovery)Field(round, "_recovery");

        private static GhostRecoveryState GhostRecoveryActor(object ghost) => (GhostRecoveryState)Field(ghost, "Recovery");

        private static MiniGameModelStage.Character GhostRecoveryModel(object ghost) => (MiniGameModelStage.Character)Field(ghost, "Actor");

        private static float GhostRecoveryOpacity(MiniGameModelStage.Character model) => (float)Field(Field(model, "_renderer"), "_opacity");

        private static bool GhostRecoveryVisible(MiniGameModelStage.Character model) =>
            model.Root.GetComponentsInChildren<Renderer>(true).Any(renderer => renderer.enabled);

        private static object GhostRecoveryNormal(GhostHuntRound round) => GhostMechanicsList(round, "_ghosts").Cast<object>()
            .First(ghost => (int)Field(ghost, "Type") > 0);

        private static MiniGameModelStage.Character GhostRecoveryPlayer(GhostHuntRound round) => (MiniGameModelStage.Character)Field(round, "_player");

        private static IEnumerator GhostRecoveryStartStopped(GhostHuntRound round)
        {
            Vector3 awayFrom = (Vector3)Field(round, "_position");
            yield return null;
            GhostFixtureStartAndPark(round, awayFrom);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(round, "_editing"), Is.False);
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));
            Assert.That(GhostRecoveryPlayer(round).Model.TotalGameBoxTicks, Is.EqualTo(7681));
            Assert.That((float)Field(round, "_playerRadius") * 20f, Is.EqualTo(15.251343f).Within(.0001f),
                "Actual101/c01 standing bounds, not the much larger z01 combat model.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostRecoveryRealFixedFreezeStillRunsOrdinaryFadeBeforeActorUpdates()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            object fixedTrap = GhostMechanicsList(round, "_fixed")[0];
            Vector3 contact = GhostMechanicsFixedPoint(round, fixedTrap);
            GhostMechanicsSet(fixedTrap, "CompletedAt", (float)((double)Field(round, "_absoluteClock") - 11));
            yield return null;
            GhostFixtureStartAndPark(round, contact);
            GhostMechanicsSet(round, "_position", contact);
            yield return TitleGhostFrame(round);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(round, "_fixedControls"), Is.True, "Use the actual fixed owner contact and action, not a fabricated freeze flag.");
            object normal = GhostRecoveryNormal(round);
            var state = GhostRecoveryActor(normal);
            Assert.That(GhostAiStateOf(normal).Recovery.FixedStopped, Is.True);
            // Controlled original direct-hit setter into an existing real actor.
            // This does not claim naturally played projectile/AI contact.
            Call(round, "Hit", normal, 1, true);
            Assert.That(state.Phase, Is.EqualTo(1));
            Assert.That(state.DirectTrapFlag, Is.True);
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(normal)), Is.EqualTo(1));
            // A legal fractional fade state makes alpha==0 exact in binary32.
            state.Alpha = .75f;
            yield return TitleGhostFrame(round, .25f);
            Assert.That(state.Alpha, Is.Zero);
            Assert.That(state.Phase, Is.EqualTo(1), "Strict alpha<0, not <=0.");
            yield return TitleGhostFrame(round);
            Assert.That(state.Phase, Is.EqualTo(1), "Zero delta cannot leave the exact-zero fade endpoint.");
            yield return TitleGhostFrame(round, .001f);
            Assert.That(state.Phase, Is.EqualTo(2));
            Assert.That(state.WaitElapsed, Is.Zero, "One C callback cannot consume leftover delta in the wait branch.");
            Assert.That(state.ActorEnabled, Is.False);
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(normal)), Is.Zero);
            Assert.That(GhostRecoveryVisible(GhostRecoveryModel(normal)), Is.False);
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            Assert.That(GhostAiStateOf(normal).Recovery.FixedStopped, Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostRecoveryLargeCallbacksRespawnThroughRealNavAndKeepStrictFadeInEndpoint()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object normal = GhostRecoveryNormal(round);
            var state = GhostRecoveryActor(normal);
            var recovery = GhostRecoveryOwner(round);
            Action<RecoveryEvent> originalSink = recovery.Emit;
            Assert.That(originalSink, Is.Not.Null);
            int respawns = 0;
            bool flagsAtRespawn = false;
            bool flagsAfterRespawn = false;
            Action<RecoveryEvent> observer = notification =>
            {
                bool targetRespawn = notification.Kind == RecoveryEventKind.RespawnNormal &&
                    notification.Actor == state.AllocationIndex;
                if (targetRespawn)
                {
                    respawns++;
                    flagsAtRespawn = state.ActorEnabled && state.InfoActive && state.Busy;
                }
                originalSink(notification); // passive observer: preserve every actual production notification
                if (targetRespawn)
                    flagsAfterRespawn = state.ActorEnabled && state.InfoActive && state.Busy;
            };
            recovery.Emit = observer;
            try
            {
                Call(round, "Hit", normal, 1, true); // controlled original setter
                yield return TitleGhostFrame(round, 10f);
                Assert.That(state.Phase, Is.EqualTo(2));
                Assert.That(state.WaitElapsed, Is.Zero);
                Assert.That(state.Alpha, Is.Zero);
                Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(normal)), Is.Zero);
                yield return TitleGhostFrame(round, 10f);
                Assert.That(state.Phase, Is.EqualTo(3), "A second large callback only performs wait→respawn, without fade-in.");
                Assert.That(state.WaitElapsed, Is.Zero);
                Assert.That(state.Alpha, Is.Zero);
                Assert.That(respawns, Is.EqualTo(1), "The actual C callback must publish this allocation's respawn exactly once.");
                Assert.That(flagsAtRespawn, Is.True, "C must set ActorEnabled, InfoActive and Busy before its real RespawnNormal sink.");
                Assert.That(flagsAfterRespawn, Is.True, "The real respawn sink must preserve all three native C endpoint flags.");
                Assert.That(state.ActorEnabled && state.Busy, Is.True);
                var model = GhostRecoveryModel(normal);
                GhostHuntGeometry.Box bounds = GhostHuntGeometry.ReadActor(model.Model);
                bool inLastRender = GhostMechanicsStage(round).BoxInsideLastNativeRender(bounds.Center, bounds.Size,
                    model.Root.transform.localToWorldMatrix);
                Assert.That(state.InfoActive, Is.EqualTo(inLastRender),
                    "After Render, +90 caches the actual current raw model box/frustum result; it is not persistent activation.");
                Vector3 spawned = (Vector3)Field(normal, "Position");
                var pose = (GhostHuntActorPose)Field(normal, "Pose");
                Assert.That(GhostRecoveryModel(normal).Root.transform.position, Is.EqualTo(pose.Render.ToUnityPosition()));
                Assert.That(pose.Render.Y, Is.EqualTo(pose.Ground.Y + 2f));
                Assert.That(spawned.y, Is.Zero, "Native logical Y is independent of the ground and render caches.");
                Assert.That(GhostAiStateOf(normal).HomeX, Is.EqualTo(pose.Logical.X), "Native respawn replaces X/Z home, not the retained path target.");
                Assert.That(GhostAiStateOf(normal).HomeZ, Is.EqualTo(pose.Logical.Z));
                var map = (Tilemap)Field(round, "_map");
                Assert.That(((IEnumerable<Vector2Int>)Field(round, "_free")).Contains(map.GetTilePosition(spawned, 0)), Is.True);
                Assert.That(GhostRecoveryModel(normal).Action, Is.EqualTo("z3"));
                Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(normal)), Is.Zero, "The respawn branch itself does not submit a new opacity.");
                Assert.That(GhostRecoveryVisible(GhostRecoveryModel(normal)), Is.True);
                state.Alpha = .25f; // controlled legal fade-in state, exact endpoint
                yield return TitleGhostFrame(round, .25f);
                Assert.That(state.Alpha, Is.EqualTo(1));
                Assert.That(state.Phase, Is.EqualTo(3));
                Assert.That(state.Busy && state.DirectTrapFlag, Is.True);
                yield return TitleGhostFrame(round);
                Assert.That(state.Phase, Is.EqualTo(3));
                yield return TitleGhostFrame(round, .001f);
                Assert.That(state.Phase, Is.Zero);
                Assert.That(state.Busy || state.DirectTrapFlag, Is.False);
                Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(normal)), Is.EqualTo(1));
                AssertQaAudioMuted();
            }
            finally
            {
                if (ReferenceEquals(recovery.Emit, observer))
                    recovery.Emit = originalSink;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostRecoveryRepeatedDirectHitKeepsExistingWaitProgressAndInactiveBody()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object normal = GhostRecoveryNormal(round);
            var state = GhostRecoveryActor(normal);
            Call(round, "Hit", normal, 1, true); // controlled actual setter
            yield return TitleGhostFrame(round, 1f);
            yield return TitleGhostFrame(round, 2.75f);
            Assert.That(state.Phase, Is.EqualTo(2));
            Assert.That(state.WaitElapsed, Is.EqualTo(2.75f));
            Assert.That(state.ActorEnabled, Is.False);
            Call(round, "Hit", normal, 1, true);
            Assert.That(state.Phase, Is.EqualTo(1));
            Assert.That(state.Alpha, Is.EqualTo(1));
            Assert.That(state.WaitElapsed, Is.EqualTo(2.75f));
            Assert.That(state.ActorEnabled, Is.False, "The setter does not reactivate the body.");
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(normal)), Is.Zero, "Metadata reset is not an immediate renderer opacity command.");
            yield return TitleGhostFrame(round, 1f);
            Assert.That(state.Phase, Is.EqualTo(2));
            Assert.That(state.WaitElapsed, Is.EqualTo(2.75f));
            yield return TitleGhostFrame(round, .25f);
            Assert.That(state.Phase, Is.EqualTo(3), "The preserved2.75 seconds require only another.25 in the wait branch.");
            Assert.That(state.WaitElapsed, Is.Zero);
            Assert.That(state.ActorEnabled, Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostRecoveryPlayerProtectionGuardsRealHurtActionBeforeContactAndFixedRangeMultipliers()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (bool area in new[] { false, true })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                yield return GhostRecoveryStartStopped(round);
                var recovery = GhostRecoveryOwner(round);
                var player = GhostRecoveryPlayer(round);
                object boss = GhostMechanicsList(round, "_ghosts")[0];
                if (area)
                {
                    // Real elevated y01 terrain makes the old logical-y0
                    // center miss a half-Unity radius despite identical X/Z.
                    var map = (Tilemap)Field(round, "_map");
                    Vector3 highGround = ((IEnumerable<Vector2Int>)Field(round, "_free"))
                        .Select(tile => map.GetWorldPosition(tile, 0))
                        .First(point => (float)Call(round, "NativeGroundHeight", point.ToGameBoxPosition()) > 8f);
                    Call(round, "SetPlayerNativePosition", highGround);
                    var pose = (GhostHuntActorPose)Field(round, "_playerPose");
                    Assert.That(pose.Render.ToUnityPosition().y, Is.GreaterThan(.5f));
                }
                Vector3 rangeCenter = ((GhostHuntActorPose)Field(round, "_playerPose")).Render.ToUnityPosition();
                int before = (int)Field(round, "_hp");
                Assert.That(player.Action, Is.EqualTo("c01"));
                recovery.Player.Protected = true; // controlled legal guard state
                if (area)
                    Call(round, "Area", rangeCenter, .5f, 10, true);
                else
                    Assert.That((bool)Call(round, "TryGhostPlayerContact", boss), Is.False);
                Assert.That((int)Field(round, "_hp"), Is.EqualTo(before));
                Assert.That(player.Action, Is.EqualTo("c01"), "Rejected contact must not start the real z05 action first.");
                Assert.That(recovery.Player.HurtRemaining, Is.Zero);
                recovery.Player.Protected = false;
                if (area)
                    Call(round, "Area", rangeCenter, .5f, 10, true);
                else
                    Assert.That((bool)Call(round, "TryGhostPlayerContact", boss), Is.True);
                Assert.That(player.Action, Is.EqualTo("z05"));
                Assert.That(player.Model.TotalGameBoxTicks, Is.EqualTo(6401), "Installed101/Z05.MV3, not an old cached stand duration.");
                Assert.That(recovery.Player.HurtRemaining, Is.EqualTo(player.Duration * (area ? .5f : 1.5f)).Within(.00001f));
                Assert.That((int)Field(round, "_hp"), Is.EqualTo(before - (area ? 10 : 12)));
                Assert.That(recovery.Player.Protected, Is.True);
                Assert.That((area ? recovery.Range : recovery.Boss).State, Is.EqualTo(1));
                float remaining = recovery.Player.HurtRemaining;
                Assert.That((bool)Call(round, "TryGhostPlayerContact", boss), Is.False);
                Assert.That(recovery.Player.HurtRemaining, Is.EqualTo(remaining));
                Assert.That(player.PlaybackTime, Is.Zero, "The rejected second hit neither restarts nor samples the action.");
                // Existing real GH04 has no optional z05. The original area
                // setter may request it without replacing a valid stand action
                // with an exception or a made-up animation resource.
                Call(round, "Hit", boss, 1, false);
                Assert.That(GhostRecoveryModel(boss).Action, Is.EqualTo("c01"));
                Assert.That(GhostRecoveryActor(boss).Busy, Is.True);
                GhostScreen(round).Dispose();
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostRecoveryBothExistingBanksWriteActualPlayerOpacityInNativeCOrderAndExpireIndependently()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            var recovery = GhostRecoveryOwner(round);
            // Controlled overlapping bank state tests a real byte contract;
            // protected admission does not claim these two hits arise naturally.
            recovery.Player.Protected = true;
            recovery.Boss.State = recovery.Range.State = 1;
            recovery.Boss.Duration = recovery.Range.Duration = 5;
            recovery.Boss.FlashActive = recovery.Range.FlashActive = true;
            recovery.Boss.Down = true;
            recovery.Range.Down = false;
            recovery.Boss.Alpha = .75f;
            recovery.Range.Alpha = .25f;
            var writes = new List<float>();
            Action<RecoveryEvent> original = recovery.Emit;
            recovery.Emit = notification =>
            {
                original?.Invoke(notification);
                if (notification.Kind == RecoveryEventKind.Opacity && notification.Actor == -1)
                    writes.Add(GhostRecoveryOpacity(GhostRecoveryPlayer(round)));
            };
            try
            {
                yield return TitleGhostFrame(round, .03125f);
                CollectionAssert.AreEqual(new[] { .25f, .75f }, writes);
                Assert.That(GhostRecoveryOpacity(GhostRecoveryPlayer(round)), Is.EqualTo(.75f));
                writes.Clear();
                recovery.Boss.Elapsed = 4.96875f;
                recovery.Range.Alpha = .75f;
                recovery.Range.Down = true;
                yield return TitleGhostFrame(round, .03125f);
                CollectionAssert.AreEqual(new[] { 1f, .25f }, writes, "Boss expires first; live range writes last in the same C callback.");
                Assert.That(recovery.Boss.State, Is.Zero);
                Assert.That(recovery.Range.State, Is.EqualTo(1));
                Assert.That(recovery.Player.Protected, Is.True);
                Assert.That(GhostRecoveryOpacity(GhostRecoveryPlayer(round)), Is.EqualTo(.25f));
                writes.Clear();
                recovery.Boss.Alpha = .375f;
                recovery.Range.Elapsed = 4.96875f;
                yield return TitleGhostFrame(round, .03125f);
                CollectionAssert.AreEqual(new[] { .375f }, writes, "Range expiry submits Boss.alpha, not its own reset-to1 alpha.");
                Assert.That(recovery.Range.State, Is.Zero);
                Assert.That(recovery.Player.Protected, Is.False);
                Assert.That(GhostRecoveryOpacity(GhostRecoveryPlayer(round)), Is.EqualTo(.375f));
            }
            finally
            {
                recovery.Emit = original;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostRecoveryResultStillAdvancesFailureBanksWhileVictoryHidesActorsAndKeepsResultOwnership()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (bool victory in new[] { false, true })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                yield return GhostRecoveryStartStopped(round);
                var recovery = GhostRecoveryOwner(round);
                object boss = GhostMechanicsList(round, "_ghosts")[0];
                Assert.That((bool)Call(round, "TryGhostPlayerContact", boss), Is.True); // controlled admitted collision entry
                yield return TitleGhostFrame(round, .01f);
                Assert.That(recovery.Boss.State, Is.EqualTo(1));
                Vector3 position = (Vector3)Field(boss, "Position");
                Call(round, "Finish", victory); // controlled result, not a five-tier victory claim
                Assert.That((bool)Field(round, "_finished"), Is.True);
                Assert.That(recovery.GameOver, Is.True);
                if (victory)
                {
                    Assert.That(recovery.Boss.State, Is.Zero);
                    Assert.That(recovery.Player.Protected, Is.False);
                    Assert.That(GhostRecoveryOpacity(GhostRecoveryPlayer(round)), Is.EqualTo(1));
                    foreach (object ghost in GhostMechanicsList(round, "_ghosts"))
                        Assert.That(GhostRecoveryVisible(GhostRecoveryModel(ghost)), Is.False);
                }
                else
                {
                    Assert.That(recovery.Boss.State, Is.EqualTo(1));
                    Assert.That(recovery.Player.Protected, Is.True);
                }
                yield return TitleGhostFrame(round, 5f);
                Assert.That(recovery.Boss.State, Is.Zero, "Failure does not stop C while the result still owns the Host.");
                Assert.That(GhostRecoveryActor(boss).Busy, Is.True);
                Assert.That(GhostAiStateOf(boss).Recovery.FixedStopped, Is.True);
                Assert.That((Vector3)Field(boss, "Position"), Is.EqualTo(position));
                Assert.That(GhostRecoveryModel(boss).Action, Is.EqualTo("c01"), "Expired failed Boss stays stopped, never patrol c02.");
                Assert.That(GhostScreen(round).IsOpen, Is.True);
                Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(round)));
                GhostScreen(round).Dispose();
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostRecoverySameScreenBeginAndResetRejectOldRecoverySinks()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object normal = GhostRecoveryNormal(round);
            Call(round, "Hit", normal, 1, true);
            var oldRecovery = GhostRecoveryOwner(round);
            var oldActors = ((IEnumerable<GhostRecoveryState>)Field(round, "_recoveryActors")).ToArray();
            Call(round, "Begin", 1);
            var nextRecovery = GhostRecoveryOwner(round);
            Assert.That(nextRecovery, Is.Not.SameAs(oldRecovery));
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            // Old actual bank records must not populate or affect editing.
            oldRecovery.Advance(10f, false, oldActors);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            yield return GhostRecoveryStartStopped(round);
            nextRecovery = GhostRecoveryOwner(round);
            Assert.That(nextRecovery, Is.Not.SameAs(oldRecovery));
            object replacement = GhostMechanicsList(round, "_ghosts")[GhostRecoveryActor(normal).AllocationIndex];
            // Establish the same legitimate stopped-action baseline through
            // the production Stop owner, not an assumed editing-template action.
            GhostPoseStop(round, replacement);
            Vector3 position = (Vector3)Field(replacement, "Position");
            Assert.That(GhostRecoveryModel(replacement).Action, Is.EqualTo("z1"));
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(replacement)), Is.EqualTo(1));
            // Explicit late old-owner delivery; states are actual former
            // session records, not reflection-constructed replacement ghosts.
            oldRecovery.Advance(10f, false, oldActors);
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(replacement)), Is.EqualTo(1));
            oldRecovery.Advance(10f, false, oldActors);
            Assert.That((Vector3)Field(replacement, "Position"), Is.EqualTo(position));
            Assert.That(GhostRecoveryModel(replacement).Action, Is.EqualTo("z1"));
            Assert.That(GhostRecoveryActor(replacement).Busy, Is.False);
            Assert.That(GhostRecoveryVisible(GhostRecoveryModel(replacement)), Is.True,
                "Late old opacity cannot hide the actual Start-created replacement bank.");
            Call(round, "Hit", replacement, 1, true);
            var nextActors = ((IEnumerable<GhostRecoveryState>)Field(round, "_recoveryActors")).ToArray();
            GameScene oldWorld = Get<SceneManager>().GetCurrentScene();
            Assert.That(oldWorld, Is.Not.Null);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null, "Reset leaves no admitted story world.");
            GameScene newWorld = SceneStorageLoad("q01", "n04");
            Assert.That(newWorld, Is.SameAs(Get<SceneManager>().GetCurrentScene()).And.Not.SameAs(oldWorld));
            Assert.That(newWorld.GetActorGameEntity(0).IsNullOrDisposed(), Is.False);
            GhostHuntRound newest = OpenTitleGhost(0);
            yield return ReadyTitleGhost(newest);
            Assert.That(GhostMechanicsList(newest, "_ghosts").Count, Is.Zero);
            yield return GhostRecoveryStartStopped(newest);
            object newestNormal = GhostRecoveryNormal(newest);
            Vector3 newestPosition = (Vector3)Field(newestNormal, "Position");
            nextRecovery.Advance(10f, false, nextActors);
            oldRecovery.Advance(10f, false, oldActors);
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(newestNormal)), Is.EqualTo(1));
            Assert.That((Vector3)Field(newestNormal, "Position"), Is.EqualTo(newestPosition));
            Assert.That(GhostRecoveryActor(newestNormal).Busy, Is.False);
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(newest)));
            AssertQaAudioMuted();
        }
    }
}
#endif
