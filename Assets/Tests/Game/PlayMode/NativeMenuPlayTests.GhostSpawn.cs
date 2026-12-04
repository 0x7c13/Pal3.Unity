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
    using Core.DataReader.Nav;
    using Core.DataReader.Scn;
    using Engine.Extensions;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    // Controlled Spawn vectors supplement the normal Alternate-driven entry.
    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostSpawnActualResourcesAlternateStartsBossAndSixNormalsInCurrentCrtOrder()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(); // formal command/Host, no private Begin level
            yield return ReadyTitleGhost(round);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            Assert.That((int)Field(round, "_level"), Is.Zero);
            var expected = GhostSpawnOracleFor(round, 0x13579bdfu);
            expected.Start(6);
            NativeType17Random.Restore(0x13579bdfu);
            NativeBattleRandom.Restore(0x76543210u, 31u);
            // Keep the normal input -> Next -> world callback route. No private
            // Next, Start button interception, stopping or prepositioned ghosts.
            // The following world callback may move actors legitimately: exact
            // initial-position assertions belong only to the inline Start legs.
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            // Native synchronous Start itself has NO extra Add/Patrol draws.
            // This SAME input callback then runs its actual actor-H Step:
            // Boss Stop retains Wander behavior1; Boss plus six normals each consume three CRT draws, even at dt0.
            expected.AdmittedWanderCallbacks(7);
            GhostSpawnAssertStart(round, expected, 6, exactInitialPosition: false);
            NativeRandomAssertCustom(0x76543210u, 31u, "normal Alternate Start uses only the CRT stream");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostSpawnControlledStartAllFiveLevelsPreservesCountsTypesAndSixPointPositions()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            for (int level = 0; level < 5; level++)
            {
                if (level != 0)
                {
                    float carriedClock = GhostRecoveryPlayer(round).PlaybackTime;
                    Call(round, "Begin", level); // explicit tier-selection seam, not natural victories
                    Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));
                    Assert.That(GhostRecoveryPlayer(round).PlaybackTime, Is.EqualTo(carriedClock));
                }
                Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
                int count = new[] { 6, 8, 10, 12, 14 }[level];
                uint seed = 0x10203040u + (uint)level;
                var expected = GhostSpawnOracleFor(round, seed);
                expected.Start(count);
                yield return null;
                NativeType17Random.Restore(seed);
                NativeBattleRandom.Restore(0x12345678u, 19u);
                GhostSpawnStartInline(round);
                GhostSpawnAssertStart(round, expected, count);
                NativeRandomAssertCustom(0x12345678u, 19u, $"level{level} current owner callbacks");
                if (level < 4)
                {
                    // Obtain a nonzero standing clock through a real world
                    // callback. Stop this controlled bank before the callback,
                    // not the normal Alternate method above. Next Begin must
                    // preserve this clock, and same-c01 Start must not reset it.
                    foreach (object ghost in GhostMechanicsList(round, "_ghosts"))
                        GhostAiStateOf(ghost).Recovery.FixedStopped = true;
                    yield return TitleGhostFrame(round, .03125f);
                    Assert.That(GhostRecoveryPlayer(round).Action, Is.EqualTo("c01"));
                    Assert.That(GhostRecoveryPlayer(round).PlaybackTime, Is.GreaterThan(0f));
                }
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostSpawnEditingCancelAndRetryDoNotDrawSeedOrAdvanceTheHiddenPlayer()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            NativeType17Random.Restore(0x31415926u);
            NativeBattleRandom.Restore(0x27182818u, 29u);
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            GhostSpawnAssertHiddenEditing(round, 0x31415926u, 0x27182818u, 29u);
            var player = GhostRecoveryPlayer(round);
            var pose = (GhostHuntActorPose)Field(round, "_playerPose");
            GameBoxVector3 logical = pose.Logical, render = pose.Render;
            string action = player.Action;
            float modelTime = player.PlaybackTime;
            yield return TitleGhostFrame(round, .125f);
            yield return TitleGhostFrame(round, .25f);
            Assert.That(player.Action, Is.EqualTo(action));
            Assert.That(player.PlaybackTime, Is.EqualTo(modelTime));
            Assert.That(pose.Logical, Is.EqualTo(logical));
            Assert.That(pose.Render, Is.EqualTo(render));
            GhostSpawnAssertHiddenEditing(round, 0x31415926u, 0x27182818u, 29u);
            yield return null;
            GhostSpawnStartInline(round);
            Call(round, "Finish", false); // controlled loss, actual RetryChoice and real confirmation
            yield return TitleGhostFrame(round);
            Assert.That(GhostResult(round).Stage, Is.EqualTo(GhostHuntResultStage.RetryChoice));
            yield return ArmTitleGhostChoice(round);
            NativeType17Random.Restore(0x11223344u);
            NativeBattleRandom.Restore(0x55667788u, 17u);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            GhostSpawnAssertHiddenEditing(round, 0x11223344u, 0x55667788u, 17u);
            // Confirm actual edit cancellation after its600ms modal gate.
            yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
            Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True);
            yield return ArmTitleGhostChoice(round);
            uint beforeCancel = NativeType17Random.State;
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(NativeType17Random.State, Is.EqualTo(beforeCancel));
            NativeRandomAssertCustom(0x55667788u, 17u, "confirmed edit exit and Dispose do not seed or draw");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostSpawnRealRecoveryReadsCurrentRawNavAndThePerLevelFixedInfoSnapshot()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            var baseline = GhostSpawnOracleFor(round, 1u);
            var nav = ((Tilemap)Field(round, "_map")).GetLayer(0);
            object firstFixed = GhostMechanicsList(round, "_fixed")[0];
            ScnObjectInfo savedInfo = (ScnObjectInfo)Field(firstFixed, "Info");
            Transform fixedModel = ((GameObject)Field(firstFixed, "Model")).transform;
            Vector3 modelPosition = fixedModel.position;
            int changedIndex = -1;
            NavTile savedTile = default;
            try
            {
                // Snapshot source is authored fixed Info.pos, not render pose
                // or the139 trigger list. Later Info changes cannot replace it.
                var cached = (IReadOnlyList<GameBoxVector3>)Field(Field(round, "_nativeSpawn"), "_fixedPositions");
                CollectionAssert.AreEqual(baseline.Fixed, cached);
                Assert.That(cached.Count, Is.EqualTo(8));
                Assert.That(GhostMechanicsList(round, "_fixed").Cast<object>()
                    .All(x => (int)((ScnObjectInfo)Field(x, "Info")).Type is 57 or 58), Is.True);
                fixedModel.position += Vector3.up * 200f;
                ScnObjectInfo changedInfo = savedInfo;
                changedInfo.GameBoxPosition = new GameBoxVector3(100000f, 100000f, 100000f);
                GhostMechanicsSet(firstFixed, "Info", changedInfo);
                yield return null;
                GhostSpawnStartInline(round);
                object normal = GhostRecoveryNormal(round);
                // Controlled write to the actual live NAV after preparation,
                // not a substitute raw-distance delegate or a fabricated save.
                uint navSeed = GhostSpawnFindSeed(baseline, requireFixedRejection: false);
                var first = new GhostSpawnOracle(nav, baseline.Fixed, navSeed);
                Vector2Int firstTile = first.DrawTile();
                changedIndex = firstTile.x + firstTile.y * nav.Width;
                savedTile = nav.Tiles[changedIndex];
                Assert.That(savedTile.DistanceToNearestObstacle, Is.GreaterThanOrEqualTo(3));
                nav.Tiles[changedIndex].DistanceToNearestObstacle = 2;
                var expected = new GhostSpawnOracle(nav, baseline.Fixed, navSeed);
                GameBoxVector3 spawn = expected.Candidate();
                Assert.That(expected.RawRejections, Is.GreaterThan(0));
                GhostSpawnRespawn(round, normal, navSeed);
                GhostSpawnAssertXZ(((GhostHuntActorPose)Field(normal, "Pose")).Logical, spawn);
                Assert.That(NativeType17Random.State, Is.EqualTo(expected.State));
                nav.Tiles[changedIndex] = savedTile;
                changedIndex = -1;
                // Independent existing-resource seed whose first candidate is
                // excluded by an actual fixed Info point within FreeRangeL100.
                uint fixedSeed = GhostSpawnFindSeed(baseline, requireFixedRejection: true);
                expected = new GhostSpawnOracle(nav, baseline.Fixed, fixedSeed);
                spawn = expected.Candidate();
                Assert.That(expected.FixedRejections, Is.GreaterThan(0));
                GhostSpawnRespawn(round, normal, fixedSeed);
                GhostSpawnAssertXZ(((GhostHuntActorPose)Field(normal, "Pose")).Logical, spawn);
                Assert.That(NativeType17Random.State, Is.EqualTo(expected.State));
                NativeRandomAssertCustom(0x789abcdeu, 23u, "both real Recovery respawns leave custom untouched");
                CollectionAssert.AreEqual(baseline.Fixed, cached);
            }
            finally
            {
                if (changedIndex >= 0)
                    nav.Tiles[changedIndex] = savedTile;
                GhostMechanicsSet(firstFixed, "Info", savedInfo);
                fixedModel.position = modelPosition;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostSpawnDirectGameBoxEntryKeepsSingleBitsLogicalYAndResamplesDynamicGround()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return null;
            GhostSpawnStartInline(round);
            object normal = GhostRecoveryNormal(round);
            var pose = (GhostHuntActorPose)Field(normal, "Pose");
            var playerPose = (GhostHuntActorPose)Field(round, "_playerPose");
            var nav = ((Tilemap)Field(round, "_map")).GetLayer(0);
            Vector3 free = GhostMechanicsFreePoint(round);
            GameBoxVector3 native = free.ToGameBoxPosition();
            int bits = BitConverter.ToInt32(BitConverter.GetBytes(native.X), 0);
            bool found = false;
            for (int step = 1; step <= 256; step++)
            {
                native.X = BitConverter.ToSingle(BitConverter.GetBytes(bits + step), 0);
                if (GhostSpawnBits(native.X) != GhostSpawnBits(native.ToUnityPosition().ToGameBoxPosition().X))
                {
                    found = true;
                    break;
                }
            }
            Assert.That(found, Is.True, "A representable controlled GB vector must discriminate an unnecessary Unity roundtrip.");
            Vector2Int tile = (Vector2Int)Call(round, "NativeTilePosition", native);
            int index = tile.x + tile.y * nav.Width;
            NavTile saved = nav.Tiles[index];
            try
            {
                nav.Tiles[index].DistanceToNearestObstacle = 3;
                nav.Tiles[index].GameBoxYPosition = 500.125f;
                pose.SetLogical(new GameBoxVector3(pose.Logical.X, 37.125f, pose.Logical.Z));
                playerPose.SetLogical(new GameBoxVector3(playerPose.Logical.X, 19.25f, playerPose.Logical.Z));
                native.Y = 999f; // caller NAV height is not permission to replace logicalY
                Call(round, "SetGhostNativePositionGB", normal, native);
                Call(round, "SetPlayerNativePositionGB", native);
                foreach (GhostHuntActorPose current in new[] { pose, playerPose })
                {
                    GhostSpawnAssertXZ(current.Logical, native);
                    Assert.That(current.Wanted, Is.EqualTo(current.Logical));
                    Assert.That(current.Ground.Y, Is.EqualTo(500.125f));
                    Assert.That(current.Render.Y, Is.EqualTo(502.125f));
                }
                Assert.That(pose.Logical.Y, Is.EqualTo(37.125f));
                Assert.That(playerPose.Logical.Y, Is.EqualTo(19.25f));
                Assert.That(GhostRecoveryModel(normal).Root.transform.position, Is.EqualTo(pose.Render.ToUnityPosition()));
                Assert.That(GhostRecoveryPlayer(round).Root.transform.position, Is.EqualTo(playerPose.Render.ToUnityPosition()));
            }
            finally
            {
                nav.Tiles[index] = saved;
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostSpawnBeginAndDisposeRejectCapturedOldRecoveryRespawnCallbacks()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return null;
            GhostSpawnStartInline(round);
            GhostHuntRecovery oldBank = GhostRecoveryOwner(round);
            Action<RecoveryEvent> oldEmit = oldBank.Emit;
            Assert.That(oldEmit, Is.Not.Null);
            object oldNormal = GhostRecoveryNormal(round);
            Call(round, "Begin", 1);
            Assert.That(oldBank.Emit, Is.Null);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            yield return null;
            GhostSpawnStartInline(round);
            object newNormal = GhostMechanicsList(round, "_ghosts")[1];
            Assert.That(newNormal, Is.Not.SameAs(oldNormal));
            var pose = (GhostHuntActorPose)Field(newNormal, "Pose");
            GameBoxVector3 before = pose.Logical;
            NativeType17Random.Restore(0xabcdef01u);
            NativeBattleRandom.Restore(0x10293847u, 37u);
            oldEmit(new RecoveryEvent(RecoveryEventKind.RespawnNormal, 1));
            Assert.That(pose.Logical, Is.EqualTo(before));
            Assert.That(NativeType17Random.State, Is.EqualTo(0xabcdef01u));
            GhostHuntRecovery current = GhostRecoveryOwner(round);
            Action<RecoveryEvent> currentEmit = current.Emit;
            GhostScreen(round).Dispose();
            currentEmit(new RecoveryEvent(RecoveryEventKind.RespawnNormal, 1));
            oldEmit(new RecoveryEvent(RecoveryEventKind.RespawnNormal, 1));
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(pose.Logical, Is.EqualTo(before));
            Assert.That(NativeType17Random.State, Is.EqualTo(0xabcdef01u));
            NativeRandomAssertCustom(0x10293847u, 37u, "old bank callbacks cannot publish/draw after Begin or Dispose");
            AssertQaAudioMuted();
        }

        private static void GhostSpawnStartInline(GhostHuntRound round)
        {
            // Caller yields a new Unity frame first. Real enabled Start button
            // invokes production Next; no screen/world callback has yet run.
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Button button = (Button)Field(round, "_start");
            Assert.That(button.gameObject.activeInHierarchy && button.interactable, Is.True);
            var player = GhostRecoveryPlayer(round);
            bool alreadyStanding = player.Action == "c01";
            float before = player.PlaybackTime;
            button.onClick.Invoke();
            if (alreadyStanding)
                Assert.That(player.PlaybackTime, Is.EqualTo(before), "Same c01 selects standing without restarting its clock; no world sample has run yet.");
            Assert.That((bool)Field(round, "_editing"), Is.False);
        }

        private static void GhostSpawnAssertHiddenEditing(GhostHuntRound round, uint crt, uint custom, uint calls)
        {
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.False);
            Assert.That(NativeType17Random.State, Is.EqualTo(crt));
            NativeRandomAssertCustom(custom, calls, "editing has no birth draw/seed");
        }

        private static void GhostSpawnRespawn(GhostHuntRound round, object normal, uint seed)
        {
            // Actual admitted Hit -> C fade -> C wait/respawn notification ->
            // production OnRecoveryEvent. This is controlled callback cadence,
            // not a fake save-slot or naturally played projectile claim.
            Call(round, "Hit", normal, 1, true);
            Call(round, "AdvanceRecovery", 10f);
            Assert.That(GhostRecoveryActor(normal).Phase, Is.EqualTo(2));
            NativeType17Random.Restore(seed);
            NativeBattleRandom.Restore(0x789abcdeu, 23u);
            Call(round, "AdvanceRecovery", 10f);
            Assert.That(GhostRecoveryActor(normal).Phase, Is.EqualTo(3));
        }

        private static int GhostSpawnBits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);

        private static void GhostSpawnAssertXZ(GameBoxVector3 actual, GameBoxVector3 expected)
        {
            Assert.That(GhostSpawnBits(actual.X), Is.EqualTo(GhostSpawnBits(expected.X)));
            Assert.That(GhostSpawnBits(actual.Z), Is.EqualTo(GhostSpawnBits(expected.Z)));
        }

        private static GhostSpawnOracle GhostSpawnOracleFor(GhostHuntRound round, uint seed)
        {
            Assert.That((float)Call(round, "ReadNativeSpawnFreeRange"), Is.EqualTo(100f), "Read the actual scene.txt, not image BSS0.");
            return new GhostSpawnOracle(((Tilemap)Field(round, "_map")).GetLayer(0),
                GhostMechanicsList(round, "_fixed").Cast<object>().Select(x => ((ScnObjectInfo)Field(x, "Info")).GameBoxPosition).ToArray(), seed);
        }

        private static void GhostSpawnAssertStart(GhostHuntRound round, GhostSpawnOracle expected, int ordinaryCount, bool exactInitialPosition = true)
        {
            IList actors = GhostMechanicsList(round, "_ghosts");
            Assert.That((bool)Field(round, "_editing"), Is.False);
            Assert.That(actors.Count, Is.EqualTo(ordinaryCount + 1));
            Assert.That((int)Field(actors[0], "Type"), Is.Zero);
            for (int index = 0; index < actors.Count; index++)
            {
                object ghost = actors[index];
                Assert.That((int)Field(ghost, "Type"), Is.EqualTo(expected.Types[index]));
                var pose = (GhostHuntActorPose)Field(ghost, "Pose");
                if (exactInitialPosition)
                    GhostSpawnAssertXZ(pose.Logical, expected.Positions[index]);
                Assert.That(GhostRecoveryVisible(GhostRecoveryModel(ghost)), Is.True);
                Assert.That(GhostRecoveryModel(ghost).Root.GetComponentsInChildren<MeshFilter>(true)
                    .Any(x => x.sharedMesh != null), Is.True, "Installed character meshes, not template placeholders.");
                Assert.That(GhostRecoveryModel(ghost).Root.transform.position, Is.EqualTo(pose.Render.ToUnityPosition()));
                Assert.That(pose.Render.Y, Is.EqualTo(pose.Ground.Y + 2f));
            }
            if (exactInitialPosition)
                GhostSpawnAssertXZ(((GhostHuntActorPose)Field(round, "_playerPose")).Logical, expected.Player);
            Assert.That(expected.PlayerIndex, Is.Not.EqualTo(expected.BossIndex));
            Assert.That(NativeType17Random.State, Is.EqualTo(expected.State));
            Debug.Log($"[GhostSpawnHost] level={Field(round, "_level")} actors={actors.Count} crt={expected.State:x8} draws={expected.Draws} player={expected.PlayerIndex} boss={expected.BossIndex}");
        }

        private static uint GhostSpawnFindSeed(GhostSpawnOracle source, bool requireFixedRejection)
        {
            // Finite test-vector discovery only, not a production retry cap.
            for (uint seed = 1; seed <= 200000; seed++)
            {
                var probe = new GhostSpawnOracle(source.Nav, source.Fixed, seed);
                Vector2Int tile = probe.DrawTile();
                if (source.Nav.Tiles[tile.x + tile.y * source.Nav.Width].DistanceToNearestObstacle < 3)
                    continue;
                bool excluded = probe.Excluded(probe.Center(tile));
                if (excluded == requireFixedRejection)
                    return seed;
            }
            Assert.Fail("Actual resource must supply a nonvacuous requested spawn predicate vector.");
            return 0;
        }

        // Test oracle uses the documented CRT recurrence plus actual resource
        // inputs; never calls GhostHuntSpawn.Candidate/ExactStart. This checks
        // native birth draws separately from admitted Actor-H Wander draws; Add/Patrol has no game-side draw.
        private sealed class GhostSpawnOracle
        {
            internal readonly NavLayer Nav;
            internal readonly GameBoxVector3[] Fixed;
            internal readonly List<int> Types = new List<int>();
            internal readonly List<GameBoxVector3> Positions = new List<GameBoxVector3>();
            internal uint State;
            internal int Draws, RawRejections, FixedRejections;
            internal int PlayerIndex, BossIndex;
            internal GameBoxVector3 Player;
            internal GameBoxVector3 InitialBossHome;
            private static readonly Vector2Int[] Six =
            {
                new Vector2Int(72, 7), new Vector2Int(89, 97), new Vector2Int(203, 99),
                new Vector2Int(6, 182), new Vector2Int(181, 212), new Vector2Int(107, 271),
            };

            internal GhostSpawnOracle(NavLayer nav, GameBoxVector3[] fixedPositions, uint seed)
            {
                Nav = nav;
                Fixed = (GameBoxVector3[])fixedPositions.Clone();
                State = seed;
            }

            private int Draw()
            {
                State = unchecked(State * 214013u + 2531011u);
                Draws++;
                return (int)(State >> 16) & 32767;
            }

            internal Vector2Int DrawTile() => new Vector2Int(Draw() % Nav.Width, Draw() % Nav.Height);

            internal GameBoxVector3 Center(Vector2Int tile) => new GameBoxVector3(
                (float)(((double)tile.x + .5d) * 12d + Nav.GameBoxMinWorldPosition.X),
                Nav.Tiles[tile.x + tile.y * Nav.Width].GameBoxYPosition,
                (float)(((double)tile.y + .5d) * 12d + Nav.GameBoxMinWorldPosition.Z));

            internal bool Excluded(GameBoxVector3 point)
            {
                foreach (GameBoxVector3 fixedPoint in Fixed)
                {
                    float x = point.X - fixedPoint.X, y = point.Y - fixedPoint.Y, z = point.Z - fixedPoint.Z;
                    float distance = (float)Math.Sqrt((double)x * x + (double)y * y + (double)z * z);
                    if (!(distance >= 100f))
                        return true;
                }
                return false;
            }

            internal GameBoxVector3 Candidate()
            {
                for (int verificationLimit = 0; verificationLimit < 100000; verificationLimit++)
                {
                    Vector2Int tile = DrawTile();
                    if (Nav.Tiles[tile.x + tile.y * Nav.Width].DistanceToNearestObstacle < 3)
                    {
                        RawRejections++;
                        continue;
                    }
                    GameBoxVector3 position = Center(tile);
                    if (Excluded(position))
                    {
                        FixedRejections++;
                        continue;
                    }
                    return position;
                }
                throw new InvalidOperationException("Test oracle cannot find a valid actual-resource point; never silently fallback.");
            }

            internal void AdmittedWanderCallbacks(int count)
            {
                for (int actor = 0; actor < count; actor++)
                {
                    Draw();
                    Draw();
                    Draw();
                }
            }

            internal void Start(int ordinary)
            {
                Types.Add(0);
                Positions.Add(Candidate()); // initial Add home remains even after final six-point relocation
                InitialBossHome = Positions[0];
                for (int i = 0; i < ordinary; i++)
                {
                    Types.Add(Draw() % 3 + 1);
                    Positions.Add(Candidate());
                }
                PlayerIndex = Draw() % 6;
                Player = Center(Six[PlayerIndex]);
                do
                {
                    BossIndex = Draw() % 6;
                }
                while (BossIndex == PlayerIndex);
                Positions[0] = Center(Six[BossIndex]);
            }
        }
    }
}
#endif
