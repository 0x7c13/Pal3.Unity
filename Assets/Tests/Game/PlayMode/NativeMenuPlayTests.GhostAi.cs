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
    using Core.Command.SceCommands;
    using Core.DataReader.Gdb;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using GameSystems.MiniGames;
    using GamePlay;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using V = Core.Primitives.GameBoxVector3;
    using Preview = global::Pal3.ResourceBrowser.ResourceModelPreview;
    using Camera = UnityEngine.Camera;

    // WORKSPACE candidate: controlled raw-state legs supplement an actual
    // formal160 -> Alternate/Host callback positive. Real registered3012/frame
    // lifecycle is a separate Frame candidate, never inferred from direct Open.
    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiActualResourcesAndFormalAlternateSeparateBirthSamplingFromZeroDeltaWander()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0); // formal160, not evidence of registration inheritance
            yield return ReadyTitleGhost(round);
            MiniGameScreen screen = GhostScreen(round);
            var db = screen.Resources.GetGameResourceFile<GdbFile>(@"basedata.cpk\cbdata\PAL3A_Softstar.gdb");
            foreach (int id in new[] { 7814, 7815, 7816, 7817 })
            {
                Assert.That(db.CombatActorInfos[id].MoveRangeLevel, Is.EqualTo(3));
                Assert.That(db.CombatActorInfos[id].ChaseSpeedLevel, Is.Zero);
            }
            const uint seed = 0x13579bdfu;
            round.SetNativeFrameInput(false); // actual native27 channel; Start must re-enable it, not rely on Begin defaults
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.False, "Formal Stage control writes must publish to the shared world data channel too.");
            NativeType17Random.Restore(seed);
            NativeBattleRandom.Restore(0x76543210u, 31u);
            yield return TitleGhostFrame(round, .125f);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            Assert.That(NativeType17Random.State, Is.EqualTo(seed), "Editing is neither birth nor actor-H Wander.");
            var expected = GhostSpawnOracleFor(round, seed);
            expected.Start(6); // no invented Add/Patrol UnitRandVec
            expected.AdmittedWanderCallbacks(7); // Boss retains old behavior1 after Stop: SAME Advance runs seven Wander callbacks, even delta0
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            GhostSpawnAssertStart(round, expected, 6, exactInitialPosition: false);
            Assert.That((bool)Field(round, "_fixedControls"), Is.False, "Native517114 enables the same channel after editing27(0).");
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.True, "Actual Start must publish global1, not only clear a local Stage freeze flag.");
            AiActor boss = GhostAiStateOf(GhostMechanicsList(round, "_ghosts")[0]);
            Assert.That(boss.HomeX, Is.EqualTo(expected.InitialBossHome.X));
            Assert.That(boss.HomeZ, Is.EqualTo(expected.InitialBossHome.Z), "Final six-point Boss relocation preserves its initial Add home.");
            foreach (object ghost in GhostMechanicsList(round, "_ghosts"))
            {
                AiActor ai = GhostAiStateOf(ghost);
                Assert.That(ai.Recovery, Is.SameAs(Field(ghost, "Recovery")));
                Assert.That(ai.Pose, Is.SameAs(Field(ghost, "Pose")));
                Assert.That(ai.HomeRange, Is.EqualTo(100f));
                Assert.That(ai.ChaseRange, Is.EqualTo(1000f), "Init computes range with CG marker0, before Add copies CG1.");
                Assert.That(ai.Config.AttackRange, Is.EqualTo(10f));
                Assert.That(ai.Config.FreeSpeedL, Is.EqualTo(100f));
                Assert.That(ai.Config.WalkForce, Is.EqualTo(800f));
                Assert.That(ai.Config.RunSpeed, Is.EqualTo(200f));
                Assert.That(ai.Config.RunForce, Is.EqualTo(1200f));
            }
            NativeRandomAssertCustom(0x76543210u, 31u, "AI/birth use CRT, never fixed/battle custom RNG");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiActualFourStateOwnerConsumesLastControlWriterWithoutFreezingEveryCallback()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object normal = GhostRecoveryNormal(round);
            AiActor ai = GhostAiStateOf(normal);
            GhostAiPlaceControlledPair(round, normal, playerFar: true);
            ai.State = 0;
            ai.Behavior = 1;
            ai.Recovery.FixedStopped = false;
            // Controlled writes to the real service field, not a mock backend
            // or a count-lock. Real fixed-owner positive is covered below.
            GhostMechanicsSet(round, "_fixedControls", true);
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.State, Is.EqualTo(3));
            ai.Behavior = 1;
            ai.HomeX = ai.Position.X;
            ai.HomeZ = ai.Position.Z;
            const uint before = 0x1234abcd;
            NativeType17Random.Restore(before);
            ai.WanderDirection = new V(); // explicit constructor-scalar input, not a claim every Begin clears scratch
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.State, Is.EqualTo(3));
            Assert.That(NativeType17Random.State, Is.EqualTo(GhostAiAdvanceCrt(before, 3)),
                "State3 control-false is dispatched AFTER old Wander steering; it is not a whole-world early pause.");
            uint sample = before;
            float scale = 2f / 32767f;
            sample = GhostAiAdvanceCrt(sample, 1);
            float firstDraw = (float)(((sample >> 16) & 32767u) * (double)scale - 1d);
            sample = GhostAiAdvanceCrt(sample, 1); // middle draw is native Y, removed only AFTER UnitRandVec
            sample = GhostAiAdvanceCrt(sample, 1);
            float thirdDraw = (float)(((sample >> 16) & 32767u) * (double)scale - 1d);
            double horizontalLength = Math.Sqrt((double)thirdDraw * thirdDraw + (double)firstDraw * firstDraw);
            Assert.That(ai.WanderDirection.X, Is.EqualTo((float)(thirdDraw / horizontalLength)).Within(.00001f));
            Assert.That(ai.WanderDirection.Y, Is.Zero);
            Assert.That(ai.WanderDirection.Z, Is.EqualTo((float)(firstDraw / horizontalLength)).Within(.00001f),
                "Native XYZ receives CRT draw3/2/1; the actor callback must not silently use old3/1/2 ordering.");
            GhostMechanicsSet(round, "_fixedControls", true);
            GhostMechanicsSet(round, "_fixedControls", false); // last writer wins; no hidden lock count
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.State, Is.EqualTo(2));
            Assert.That(ai.PathMove, Is.False);
            ai.Behavior = 0;
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.State, Is.Zero);
            Assert.That(ai.Action, Is.Zero, "Common tail Stop follows the return-finished label when behavior is still0.");
            GhostAiPlacePlayer(round, new V(ai.Position.X + 200f, 0f, ai.Position.Z));
            ai.Behavior = 1;
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.State, Is.EqualTo(1));
            Assert.That(ai.CurrentSpeed, Is.EqualTo(240f));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiRealMirrorAndHurtReadIndependentStrictEntryInclusiveMaintenanceAndLatchSources()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(4, 1);
            yield return GhostPropsSelect(round, 4);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostPropsStock(4), Is.Zero);
            Assert.That((float)Field(round, "_mirror"), Is.EqualTo(2.5f));
            object normal = GhostRecoveryNormal(round);
            AiActor ai = GhostAiStateOf(normal);
            ai.Recovery.FixedStopped = false;
            // Raw GB axial positions are explicit scalar-controlled states;
            // no claim that native y01 naturally has a second layer.
            foreach (var vector in new (int State, float D, bool Latch)[] { (2, 144f, false), (2, 143.875f, true),
                (1, 201.5999908447265625f, true), (1, 201.600006103515625f, false) })
            {
                GhostAiPlacePairAtRawDistance(round, normal, vector.D);
                ai.State = vector.State;
                ai.Behavior = 1;
                ai.MirrorLatch = ai.HurtLatch = false;
                yield return GhostAiActorCallback(round, normal, 0f);
                Assert.That(ai.MirrorLatch, Is.EqualTo(vector.Latch), $"mirror state{vector.State} D={vector.D:R}");
            }
            GhostMechanicsSet(round, "_mirror", 0f);
            var recovery = (GhostHuntRecovery)Field(round, "_recovery");
            recovery.Player.HurtRemaining = 2f;
            foreach (var vector in new (int State, float D, bool Latch)[] { (2, 72f, false), (2, 71.875f, true), (1, 72f, true), (1, 72.125f, false) })
            {
                GhostAiPlacePairAtRawDistance(round, normal, vector.D);
                ai.State = vector.State;
                ai.Behavior = 1;
                ai.HurtLatch = ai.MirrorLatch = false;
                yield return GhostAiActorCallback(round, normal, 0f);
                Assert.That(ai.HurtLatch, Is.EqualTo(vector.Latch), $"hurt state{vector.State} D={vector.D:R}");
            }
            GhostAiPlacePairAtRawDistance(round, normal, 60f);
            ai.State = 1;
            ai.MirrorLatch = ai.HurtLatch = true;
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.MirrorLatch, Is.False);
            Assert.That(ai.HurtLatch, Is.True, "Expired mirror must not clear a still-active independent hurt source.");
            recovery.Player.HurtRemaining = 0f;
            recovery.Player.Protected = false;
            GhostAiPlaceControlledPair(round, normal, playerFar: true);
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.HurtLatch, Is.False);
            object boss = GhostMechanicsList(round, "_ghosts")[0];
            AiActor bossAi = GhostAiStateOf(boss);
            GhostAiPlacePairAtRawDistance(round, boss, 60f);
            GhostMechanicsSet(round, "_mirror", 2f);
            recovery.Player.HurtRemaining = 2f;
            bossAi.State = 1;
            bossAi.Behavior = 0;
            bossAi.Recovery.FixedStopped = false;
            yield return GhostAiActorCallback(round, boss, 0f);
            Assert.That(bossAi.MirrorLatch || bossAi.HurtLatch, Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiRealBaitsKeepFirstEqualTargetAndDelayNewStateOneTargetThenConsumeByOwnRadius()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            int hp = (int)Field(round, "_hp");
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(hp - 2));
            var first = (GhostHuntPropState)GhostPropsStates(round)[0];
            var second = (GhostHuntPropState)GhostPropsStates(round)[1];
            GhostPropsAssertModel(round, first, "DJ01");
            GhostPropsAssertModel(round, second, "DJ01");
            object normal = GhostRecoveryNormal(round);
            AiActor ai = GhostAiStateOf(normal);
            GhostAiPlaceControlledPair(round, normal, playerFar: true);
            V anchor = ai.Position;
            GhostAiPlaceProp(round, first, new V(anchor.X - 60f, 18f, anchor.Z));
            GhostAiPlaceProp(round, second, new V(anchor.X + 60f, 18f, anchor.Z));
            ai.State = 0;
            ai.Behavior = 0;
            ai.Bait = null;
            ai.Recovery.FixedStopped = false;
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.Bait, Is.SameAs(first), "Strict nearest comparison retains allocation-first on equal3D distance.");
            Assert.That(ai.CurrentSpeed, Is.EqualTo(160f), "Actual CHASE0 first bait act1; label2 does not recompute speed.");
            Assert.That(first.State, Is.Zero);
            Assert.That(first.Position.X, Is.Not.EqualTo(GhostPosePlayer(round).Logical.X), "This delayed-target vector must distinguish player from bait.");
            ai.State = 1;
            ai.Bait = null;
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.Bait, Is.SameAs(first));
            Assert.That(ai.Target.X, Is.EqualTo(GhostPosePlayer(round).Logical.X), "New state1 bait pointer does not replace this callback's player request.");
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.Target.X, Is.EqualTo(first.Position.X));
            Assert.That(ai.CurrentSpeed, Is.EqualTo(200f));
            GhostAiPlaceProp(round, second, new V(anchor.X + 24f, 18f, anchor.Z));
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.Bait, Is.SameAs(first), "An existing pointer is not replaced by a newly nearer bait every callback.");
            ai.Recovery.FixedStopped = true; // freeze this controlled actor during the real paper model/work/landing sequence
            GhostPropsSetStock(1, 1);
            yield return GhostPropsSelect(round, 1);
            round.SetNativeFramePlayerYaw(135f); // actual native23 provenance, not Unity/Atan2 compatibility
            Assert.That(round.CaptureNativeFramePlayerPose().CompatibleHeading, Is.False);
            yield return TitleGhostFrame(round); // no yaw writer preserves original provenance
            Assert.That(round.CaptureNativeFramePlayerPose().CompatibleHeading, Is.False);
            var cursor = GhostPropsCursorPair(round);
            Assert.That(new Vector2(cursor.Target.X - GhostPosePlayer(round).Render.X, cursor.Target.Z - GhostPosePlayer(round).Render.Z).magnitude, Is.GreaterThan(40f));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Secondary = true, PointerPosition = GhostPropsPointer(round, cursor.First) });
            Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("z10"));
            Assert.That(round.CaptureNativeFramePlayerPose().CompatibleHeading, Is.True, "Actual slot1 throw writes Mathf.Atan2 heading; it must not inherit native23 exact provenance.");
            yield return GhostPropsReleaseRealWork(round);
            var paper = GhostPropsStates(round).Cast<GhostHuntPropState>().Single(p => p.ItemType == 1);
            yield return GhostPropsBoundaryLand(round, paper);
            Assert.That(GhostPropsStock(1), Is.Zero);
            GhostPropsAssertModel(round, paper, "DJ02");
            // After real model/work/landing, controlled scalar placement isolates
            // the ORIGINAL tail's ghost-radius gate without a replacement prop.
            ai.Recovery.FixedStopped = false;
            ai.Bait = paper;
            ai.State = 1;
            ai.Behavior = 0;
            GhostAiPlaceProp(round, paper, ai.Position);
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(paper.State, Is.EqualTo(2));
            Assert.That(ai.Recovery.Busy, Is.False);
            Assert.That(ai.CurrentSpeed, Is.EqualTo(50f));
            ai.Bait = first;
            ai.State = 1;
            ai.Behavior = 0;
            GhostAiPlaceProp(round, first, ai.Position);
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(first.State, Is.EqualTo(2));
            Assert.That(ai.Recovery.Busy, Is.True, "Blood invokes actual neutral recovery; paper only Patrols.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiOldSeekSteerRunsBeforeFirstPlayerOverrideAndNextDirectActionRecomputesSpeed()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object normal = GhostRecoveryNormal(round);
            AiActor ai = GhostAiStateOf(normal);
            GhostAiPlaceControlledPair(round, normal, playerFar: false);
            V p = ai.Position;
            NativeBattleRandom.Restore(0x12345678u, 19u);
            ai.State = 0;
            ai.Behavior = 4;
            ai.Action = 1;
            ai.CurrentSpeed = 50f;
            ai.CurrentForce = 400f;
            ai.Start = new V(p.X - 100f, 0f, p.Z);
            ai.Target = new V(p.X + 100f, 0f, p.Z);
            ai.Velocity = new V(1f, 0f, 2f);
            ai.Recovery.FixedStopped = false;
            // Old seek desired=(50,0,0), steer=(49,0,-2). The new player
            // pursuit act1 does NOT enter OnChangeAct's stop0/5/7 clearing branch.
            // Delta1/8 integrates OLD steer into retained(1,0,2):
            // (7.125,0,1.75), not new-target steering or a fabricated cleared velocity.
            yield return GhostAiActorCallback(round, normal, .125f);
            Assert.That(ai.State, Is.EqualTo(1));
            Assert.That(ai.Action, Is.EqualTo(2));
            Assert.That(ai.CurrentSpeed, Is.EqualTo(240f));
            Assert.That(ai.CurrentForce, Is.EqualTo(800f));
            Assert.That(ai.Velocity.X, Is.EqualTo(7.125f));
            Assert.That(ai.Velocity.Z, Is.EqualTo(1.75f));
            Assert.That(ai.Target.Z, Is.EqualTo(GhostPosePlayer(round).Logical.Z));
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.CurrentSpeed, Is.EqualTo(200f));
            Assert.That(ai.CurrentForce, Is.EqualTo(1200f));
            NativeRandomAssertCustom(0x12345678u, 19u, "controlled AI seek never consumes fixed/battle RNG");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiActualCameraMouseHitPreservesPathMissBuildsAndControlFalseBypassesRayThenFollowsFortyEight()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            using var mouse = new GhostAiMouseScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object boss = GhostMechanicsList(round, "_ghosts")[0];
            AiActor ai = GhostAiStateOf(boss);
            GhostAiPlaceControlledPair(round, boss, playerFar: true);
            var driver = (GhostHuntAiDriver)Field(round, "_nativeAiDriver");
            V target = GhostAiFindActualRoute(round, ai, driver);
            V[] oldPath = ai.Scratch.Path.Points;
            V sentinelTarget = new V(target.X + 12f, 0f, target.Z);
            ai.Target = sentinelTarget;
            ai.RepathCounter = 17;
            // Deliver actual Devices once while every actor is parked. The
            // native gate subsequently reads the LIVE Mouse, not this old snapshot.
            GhostScreen(round).Advance(0f, MiniGameInput.Devices());
            var stage = GhostMechanicsStage(round);
            var model = GhostRecoveryModel(boss);
            GhostHuntGeometry.Box raw = GhostHuntGeometry.ReadActor(model.Model);
            Vector3 center = ai.Pose.Render.ToUnityPosition() + raw.Center;
            stage.Render(center + new Vector3(11f, 15f, -17f), center, 52f);
            Vector2 hit = GhostAiPointerAtWorld(round, center);
            mouse.Queue(hit);
            yield return null;
            MiniGameInput actual = MiniGameInput.Devices();
            Assert.That(actual.DeviceSample, Is.True);
            Assert.That(Mouse.current.position.ReadValue(), Is.EqualTo(hit));
            Assert.That(GhostScreen(round).Input.DeviceSample, Is.True);
            Call(round, "SelectVirtualPropCursor", GhostPropsBoardPoint(round, new Vector2(-.75f, .75f)));
            Assert.That(Vector2.Distance((Vector2)Call(round, "CurrentPropNdc"), new Vector2(-.75f, .75f)), Is.LessThan(.00001f));
            Assert.That((bool)Call(round, "NativeGhostMouseRayHitsRole", ai), Is.True,
                "Project the true current-header native-box interior, not a virtual prop target or Collider surrogate.");
            GhostMechanicsSet(round, "_fixedControls", false);
            driver.RequestReturnHome(ai, target, 1); // actual41102B owner seam, after outer writes
            Assert.That(ai.Scratch.Path.Points, Is.SameAs(oldPath));
            Assert.That(ai.Target, Is.EqualTo(sentinelTarget));
            Assert.That(ai.RepathCounter, Is.EqualTo(17));
            // The actual current-bank H/state3 return caller also reaches this
            // gate. Allow its original state2/pathMove0 writes, preserve its old path.
            ai.State = 3;
            ai.Behavior = 1;
            ai.HomeX = target.X;
            ai.HomeZ = target.Z;
            ai.Recovery.FixedStopped = false;
            yield return GhostAiActorCallback(round, boss, 0f);
            Assert.That(ai.State, Is.EqualTo(2));
            Assert.That(ai.PathMove, Is.False);
            Assert.That(ai.Scratch.Path.Points, Is.SameAs(oldPath));
            ai.Recovery.FixedStopped = true;
            Vector2 miss = GhostAiPointerForNdc(round, new Vector2(4.25f, -3.25f));
            mouse.Queue(miss);
            yield return null;
            Assert.That(MiniGameInput.Devices().DeviceSample, Is.True);
            Vector2 rawNdc = (Vector2)Call(round, "PointerPropNdc", miss);
            Assert.That(rawNdc.x, Is.GreaterThan(4f));
            Assert.That(rawNdc.y, Is.LessThan(-3f));
            Assert.That((bool)Call(round, "NativeGhostMouseRayHitsRole", ai), Is.False);
            driver.RequestReturnHome(ai, target, 1);
            Assert.That(ai.Scratch.Path.Points, Is.Not.SameAs(oldPath));
            Assert.That(ai.Scratch.Path.Points.Length, Is.GreaterThan(1));
            mouse.Queue(hit);
            yield return null;
            Assert.That(MiniGameInput.Devices().DeviceSample, Is.True);
            Assert.That((bool)Call(round, "NativeGhostMouseRayHitsRole", ai), Is.True);
            V[] beforeBypass = ai.Scratch.Path.Points;
            GhostMechanicsSet(round, "_fixedControls", true);
            driver.RequestReturnHome(ai, target, 1);
            Assert.That(ai.Scratch.Path.Points, Is.Not.SameAs(beforeBypass));
            // Use the genuine generated polyline and independent simple
            // segment oracle. This is the actual follower, not a replacement planner.
            GhostMechanicsSet(round, "_fixedControls", false);
            ai.Target = target;
            ai.PathMove = true;
            ai.CurrentSpeed = 50f;
            ai.Recovery.FixedStopped = false;
            V logical = ai.Position;
            V expectedLook = GhostAiIndependentPoint(ai.Scratch.Path.Points, 48f); // delta0, start lies at first path point
            driver.AdvanceMovement(ai, 0f);
            Assert.That(ai.Velocity.X, Is.EqualTo(expectedLook.X - logical.X).Within(.0005f));
            Assert.That(ai.Velocity.Z, Is.EqualTo(expectedLook.Z - logical.Z).Within(.0005f));
            Assert.That(ai.Pose.Render.Y, Is.EqualTo(ai.Pose.Ground.Y + 2f));
            Assert.That(ai.Position, Is.EqualTo(logical));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiLogicalYLeashReanchorsAndSharedFixedRecoveryGatesKeepThreeAlphaAndModelOwnersDistinct()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object normal = GhostRecoveryNormal(round);
            AiActor ai = GhostAiStateOf(normal);
            GhostAiPlaceControlledPair(round, normal, playerFar: true);
            V p = ai.Position;
            GhostAiPlaceGhost(round, normal, new V(p.X, ai.ChaseRange + 1f, p.Z));
            ai.State = 1;
            ai.Behavior = 0;
            ai.HomeX = p.X - 12f;
            ai.HomeZ = p.Z;
            ai.Recovery.FixedStopped = false;
            yield return GhostAiActorCallback(round, normal, 0f);
            Assert.That(ai.State, Is.Zero);
            Assert.That(ai.HomeX, Is.EqualTo(p.X));
            Assert.That(ai.HomeZ, Is.EqualTo(p.Z));
            Assert.That(ai.CurrentSpeed, Is.EqualTo(50f));
            GhostAiPlaceGhost(round, normal, p);
            ai.TrapRemaining = .25f;
            ai.Recovery.FixedStopped = true;
            float clock = GhostRecoveryModel(normal).PlaybackTime;
            yield return GhostAiActorCallback(round, normal, .5f);
            Assert.That(ai.TrapRemaining, Is.EqualTo(.25f));
            Assert.That(GhostRecoveryModel(normal).PlaybackTime, Is.EqualTo(clock));
            ai.Recovery.FixedStopped = false;
            ai.Recovery.InfoActive = false; // explicit previous-render cache, not permanent actor deactivation
            yield return GhostAiActorCallback(round, normal, .5f);
            Assert.That(ai.TrapRemaining, Is.Zero);
            Assert.That(ai.CurrentSpeed, Is.EqualTo(50f));
            Assert.That(GhostRecoveryModel(normal).PlaybackTime, Is.EqualTo(clock));
            ai.Recovery.InfoActive = true;
            yield return GhostAiActorCallback(round, normal, .03125f);
            Assert.That(GhostRecoveryModel(normal).PlaybackTime, Is.GreaterThan(clock));
            // Actual Render caches full current-VIP-box visibility. Keep
            // actor enabled while looking away; renderer.enabled is NOT in-view.
            var stage = GhostMechanicsStage(round);
            var model = GhostRecoveryModel(normal);
            model.SetAction("z3", restart: true);
            GhostHuntGeometry.Box raw = GhostHuntGeometry.ReadActor(model.Model);
            Vector3 center = ai.Pose.Render.ToUnityPosition() + raw.Center;
            stage.Render(center + new Vector3(11f, 15f, -17f), center, 52f);
            Call(round, "CaptureNativeGhostVisibility");
            Assert.That(ai.Recovery.InfoActive, Is.True);
            GhostAiPlacePlayer(round, new V(ai.Position.X + 200f, 0f, ai.Position.Z));
            ai.State = 0;
            ai.Behavior = 0;
            ai.Steer = new V();
            ai.Velocity = new V();
            ai.ModelPlaybackRate = 2.4f;
            yield return GhostAiActorCallback(round, normal, .03125f);
            Assert.That(model.PlaybackTime, Is.EqualTo((float)(.03125d * 2.4f)),
                "Actual model sample consumes the PRE-AI rate; later model-label/rate writes must not resample this callback.");
            Assert.That(ai.ModelPlaybackRate, Is.EqualTo(1f));
            float visibleClock = model.PlaybackTime;
            stage.Render(center + new Vector3(11f, 15f, -17f), center + new Vector3(111f, 115f, -117f), 52f);
            Call(round, "CaptureNativeGhostVisibility");
            Assert.That(ai.Recovery.ActorEnabled, Is.True);
            Assert.That(ai.Recovery.InfoActive, Is.False);
            Assert.That(GhostRecoveryVisible(model), Is.True, "Frustum cache is distinct from activation/renderer enable.");
            yield return GhostAiActorCallback(round, normal, .03125f);
            Assert.That(model.PlaybackTime, Is.EqualTo(visibleClock));
            stage.Render(center + new Vector3(11f, 15f, -17f), center, 52f);
            Call(round, "CaptureNativeGhostVisibility");
            Assert.That(ai.Recovery.InfoActive, Is.True);
            ai.AlphaMode = false;
            ai.Alpha = .25f;
            ai.Recovery.FixedStopped = true;
            Call(round, "Hit", normal, 1, true); // actual admitted direct setter; not natural projectile proof
            Assert.That(ai.Recovery.Busy, Is.True);
            Assert.That(ai.Recovery.DirectTrapFlag, Is.True);
            float recoveryAlpha = ai.Recovery.Alpha;
            Call(round, "AdvanceRecovery", .125f);
            Assert.That(ai.Recovery.Alpha, Is.LessThan(recoveryAlpha), "CG C recovery advances independently of actor fixed freeze.");
            Assert.That(ai.Alpha, Is.EqualTo(.25f), "AIalpha, fade-table alpha and submitted model opacity are distinct sources.");
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(normal)), Is.EqualTo(ai.Recovery.Alpha));
            // Real installed floor owner/contact -> fixed queue -> fixed action
            // must write the SAME flag the actual actor callback reads.
            object fixedTrap = GhostMechanicsList(round, "_fixed")[0];
            Vector3 contact = GhostMechanicsFixedPoint(round, fixedTrap);
            ai.Recovery.FixedStopped = false;
            Call(round, "SetPlayerNativePosition", contact);
            Call(round, "ScanTrapContacts");
            Assert.That((bool)Field(fixedTrap, "Busy"), Is.True);
            Call(round, "AdvanceFixedAction", fixedTrap, 0f);
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            Assert.That(ai.Recovery.FixedStopped, Is.True);
            Assert.That(GhostMechanicsList(round, "_ghosts").Cast<object>().All(g => GhostAiStateOf(g).Recovery.FixedStopped), Is.True);
            Call(round, "Finish", false); // actual outcome owner writes its natural flags/input0
            Assert.That(((GhostHuntRecovery)Field(round, "_recovery")).GameOver, Is.True);
            Assert.That(ai.Recovery.Busy && ai.Recovery.FixedStopped, Is.True);
            Assert.That((bool)Field(round, "_fixedControls"), Is.True);
            // Deliberate post-result eligible actor vector: natural outcome
            // flags above remain separately proven. H still runs in this UI.
            ai.Recovery.ActorEnabled = true;
            ai.Recovery.Busy = false;
            ai.Recovery.FixedStopped = false;
            ai.Recovery.InfoActive = true;
            ai.TrapRemaining = .5f;
            model.SetAction("z3", restart: true);
            ai.ModelPlaybackRate = 1f;
            yield return TitleGhostFrame(round, .125f);
            Assert.That(ai.TrapRemaining, Is.EqualTo(.375f), "Post-result H follows actor flags, never a blanket UIplaying gate.");
            Assert.That(model.PlaybackTime, Is.EqualTo(.125f));
            Assert.That((bool)Field(round, "_fixedControls"), Is.True, "Gameover B/E still owns native input0 independently of continuing H.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostAiRetainedSameSceneScratchAndOldBankCallbacksCannotPublishAfterBeginOrDispose()
        {
            using var poses = new GhostEntryProcessIsolation();
            using var random = new GhostRecoveryRandomScope();
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostRecoveryStartStopped(round);
            object old = GhostRecoveryNormal(round);
            AiActor oldAi = GhostAiStateOf(old);
            var scratch = oldAi.Scratch;
            scratch.WanderDirection = new V(.375f, .25f, -.625f); // constructor-only native scratch sentinel
            var recovery = (GhostHuntRecovery)Field(round, "_recovery");
            Action<RecoveryEvent> late = recovery.Emit;
            int index = oldAi.Recovery.AllocationIndex;
            Call(round, "Begin", 1); // real per-level same-Scene bank rebuild
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            uint editingCrt = NativeType17Random.State;
            late?.Invoke(new RecoveryEvent(RecoveryEventKind.RespawnNormal, index));
            Call(round, "AdvanceNativeGhost", old, 10f);
            Assert.That(NativeType17Random.State, Is.EqualTo(editingCrt));
            yield return null;
            GhostSpawnStartInline(round);
            object next = GhostMechanicsList(round, "_ghosts")[index];
            AiActor nextAi = GhostAiStateOf(next);
            Assert.That(nextAi, Is.Not.SameAs(oldAi));
            Assert.That(nextAi.Scratch, Is.SameAs(scratch));
            Assert.That(nextAi.WanderDirection, Is.EqualTo(new V(.375f, .25f, -.625f)), "Same Scene allocation reuse is not a fresh Ctor.");
            V pose = nextAi.Position;
            float opacity = GhostRecoveryOpacity(GhostRecoveryModel(next));
            uint crt = NativeType17Random.State;
            int hp = (int)Field(round, "_hp");
            late?.Invoke(new RecoveryEvent(RecoveryEventKind.Opacity, index, .125f));
            late?.Invoke(new RecoveryEvent(RecoveryEventKind.RespawnNormal, index));
            Call(round, "AdvanceNativeGhost", old, 10f);
            Assert.That(nextAi.Position, Is.EqualTo(pose));
            Assert.That(GhostRecoveryOpacity(GhostRecoveryModel(next)), Is.EqualTo(opacity));
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(hp));
            Assert.That(NativeType17Random.State, Is.EqualTo(crt));
            MiniGameScreen screen = GhostScreen(round);
            screen.Dispose();
            screen.Advance(1000f, new MiniGameInput { Alternate = true, Primary = true });
            Call(round, "AdvanceNativeGhost", next, 10f);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(NativeType17Random.State, Is.EqualTo(crt));
            AssertQaAudioMuted();
        }

        private static AiActor GhostAiStateOf(object ghost) => (AiActor)Field(ghost, "Ai");

        private static uint GhostAiAdvanceCrt(uint seed, int draws)
        {
            for (int i = 0; i < draws; i++)
                seed = unchecked(seed * 214013u + 2531011u);
            return seed;
        }

        private static IEnumerator GhostAiActorCallback(GhostHuntRound round, object actor, float delta)
        {
            yield return null;
            Call(round, "AdvanceNativeGhost", actor, delta);
        }

        private static void GhostAiPlaceGhost(GhostHuntRound round, object ghost, V point)
        {
            AiActor ai = GhostAiStateOf(ghost);
            Call(round, "SetGhostNativePositionGB", ghost, point);
            ai.Pose.SetLogical(point);
            ai.Pose.SetWanted(point);
            ai.Pose.SyncGroundAndRender();
            GhostRecoveryModel(ghost).Root.transform.position = ai.Pose.Render.ToUnityPosition();
        }

        private static void GhostAiPlacePlayer(GhostHuntRound round, V point)
        {
            Call(round, "SetPlayerNativePositionGB", point);
            GhostPosePlayer(round).SetLogical(point);
            GhostPosePlayer(round).SetWanted(point);
            GhostPosePlayer(round).SyncGroundAndRender();
            GhostRecoveryPlayer(round).Root.transform.position = GhostPosePlayer(round).Render.ToUnityPosition();
        }

        private static void GhostAiPlaceControlledPair(GhostHuntRound round, object ghost, bool playerFar)
        {
            Vector3 anchor = GhostMechanicsFreePoint(round);
            var map = (Tilemap)Field(round, "_map");
            Vector2Int anchorTile = map.GetTilePosition(anchor, 0);
            V native = (V)Call(round, "NativeSpawnTileCenter", anchorTile.x, anchorTile.y);
            native.Y = 0;
            GhostAiPlaceGhost(round, ghost, native);
            AiActor ai = GhostAiStateOf(ghost);
            ai.HomeX = native.X;
            ai.HomeZ = native.Z;
            V player;
            if (playerFar)
            {
                Vector2Int farTile = map.GetTilePosition(GhostMechanicsFreePoint(round, anchor), 0);
                player = (V)Call(round, "NativeSpawnTileCenter", farTile.x, farTile.y);
            }
            else
                player = new V(native.X, 0, native.Z + 200f);
            player.Y = 0;
            if (playerFar)
                Assert.That(Vector3.Distance(player.ToUnityPosition(), native.ToUnityPosition()), Is.GreaterThan(55f));
            GhostAiPlacePlayer(round, player);
        }

        private static void GhostAiPlacePairAtRawDistance(GhostHuntRound round, object ghost, float distance)
        {
            V player = new V(0f, 0f, 0f), actor = new V(distance, 0f, 0f);
            // Explicit raw scalar seam; no claim of natural NAV/body placement.
            GhostAiPlacePlayer(round, player);
            GhostAiPlaceGhost(round, ghost, actor);
            AiActor ai = GhostAiStateOf(ghost);
            ai.HomeX = actor.X;
            ai.HomeZ = actor.Z;
        }

        private static void GhostAiPlaceProp(GhostHuntRound round, GhostHuntPropState prop, V point)
        {
            prop.Position = new PropVectorGB(point.X, point.Y, point.Z);
            GhostPropsModel(round, prop).transform.position = point.ToUnityPosition();
        }

        private sealed class GhostAiMouseScope : IDisposable
        {
            private readonly Mouse _previous = Mouse.current;
            private readonly Mouse _owned = InputSystem.AddDevice<Mouse>();

            internal void Queue(Vector2 point) => InputSystem.QueueStateEvent(_owned, new MouseState { position = point });

            public void Dispose()
            {
                InputSystem.RemoveDevice(_owned);
                _previous?.MakeCurrent();
            }
        }

        private static Vector2 GhostAiPointerAtWorld(GhostHuntRound round, Vector3 world)
        {
            var preview = (Preview)Field(GhostMechanicsStage(round), "_preview");
            var camera = (Camera)Field(preview, "_camera");
            Vector3 viewport = camera.WorldToViewportPoint(world);
            Assert.That(viewport.z, Is.GreaterThan(camera.nearClipPlane));
            return GhostAiPointerForNdc(round, new Vector2(viewport.x * 2f - 1f, viewport.y * 2f - 1f));
        }

        private static Vector2 GhostAiPointerForNdc(GhostHuntRound round, Vector2 ndc)
        {
            var image = (RawImage)Field(GhostMechanicsStage(round), "_image");
            Vector2 local = image.rectTransform.rect.center + Vector2.Scale(ndc * .5f, image.rectTransform.rect.size);
            var screen = GhostScreen(round);
            Camera eventCamera = screen.Canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : screen.Canvas.worldCamera;
            return RectTransformUtility.WorldToScreenPoint(eventCamera, image.rectTransform.TransformPoint(local));
        }

        private static V GhostAiFindActualRoute(GhostHuntRound round, AiActor ai, GhostHuntAiDriver driver)
        {
            GhostMechanicsSet(round, "_fixedControls", true); // explicit control-false bypass, no mouse-dependent path no-op
            var map = (Tilemap)Field(round, "_map");
            foreach (Vector2Int tile in ((IEnumerable<Vector2Int>)Field(round, "_free")))
            {
                V p = (V)Call(round, "NativeSpawnTileCenter", tile.x, tile.y);
                p.Y = 0;
                float dx = p.X - ai.Position.X, dz = p.Z - ai.Position.Z;
                double distance = Math.Sqrt((double)dx * dx + (double)dz * dz);
                if (distance < 120f || distance > 300f)
                    continue;
                driver.RequestReturnHome(ai, p, 1);
                if (ai.Scratch.Path.Points.Length > 1)
                {
                    Assert.That(ai.Position, Is.EqualTo(ai.Scratch.Path.Points[0]), "Start is the actual current NAV center.");
                    return p;
                }
            }
            Assert.Fail("Actual y01 NAV/owner/clearance must supply a genuine short route; no stub/synthetic path.");
            return default;
        }

        private static V GhostAiIndependentPoint(V[] points, float distance)
        {
            for (int i = 1; i < points.Length; i++)
            {
                double x = (double)points[i].X - points[i - 1].X, z = (double)points[i].Z - points[i - 1].Z;
                double length = Math.Sqrt(x * x + z * z);
                if (distance <= length)
                    return new V((float)(points[i - 1].X + x * distance / length), 0f, (float)(points[i - 1].Z + z * distance / length));
                distance = (float)(distance - length);
            }
            return points[points.Length - 1];
        }
    }
}
#endif
