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
    using Engine.Extensions;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;
    using GameBoxRect = Core.Primitives.GameBoxRect;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        private static GhostHuntActorPose GhostPosePlayer(GhostHuntRound round) => (GhostHuntActorPose)Field(round, "_playerPose");

        private static GhostHuntActorPose GhostPoseActor(object ghost) => (GhostHuntActorPose)Field(ghost, "Pose");

        private static void GhostPoseAssertPublished(GhostHuntActorPose pose, Vector3 logical, MiniGameModelStage.Character model)
        {
            Assert.That(pose.Logical.Y, Is.Zero, "Normal CG logicalY is independent of NAV/renderY.");
            Assert.That(logical, Is.EqualTo(pose.Logical.ToUnityPosition()));
            Assert.That(pose.Wanted, Is.EqualTo(pose.Logical));
            Assert.That(pose.Ground.X, Is.EqualTo(pose.Logical.X));
            Assert.That(pose.Ground.Z, Is.EqualTo(pose.Logical.Z));
            Assert.That(pose.Render.X, Is.EqualTo(pose.Ground.X));
            Assert.That(pose.Render.Z, Is.EqualTo(pose.Ground.Z));
            Assert.That(pose.Render.Y, Is.EqualTo(pose.Ground.Y + 2f), "Add2GB once before Unity conversion.");
            Assert.That(model.Root.transform.position, Is.EqualTo(pose.Render.ToUnityPosition()), "The actual resource model root publishes the cached native render pose.");
        }

        private static void GhostPoseStop(GhostHuntRound round, object ghost) => Call(round, "StopGhost", ghost);

        private static IEnumerator GhostPoseStartStill(GhostHuntRound round)
        {
            Vector3 awayFrom = (Vector3)Field(round, "_position");
            yield return null;
            GhostFixtureStartAndPark(round, awayFrom);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(round, "_editing"), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPoseFormalBeginAndStartPublishRealModelsFromNativeRenderCaches()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero,
                "Editing has definitions only, never live hidden actor placeholders.");
            Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.False,
                "Native editing render skips the global player as well as the empty NPC bank.");
            // Keep a separate REAL Alternate/Screen path. This method does not
            // intercept the UI/world seam or park the bank before the callback.
            yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
            Assert.That((bool)Field(round, "_editing"), Is.False);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.EqualTo(7));
            Assert.That(GhostRecoveryVisible(GhostRecoveryPlayer(round)), Is.True);
            GhostPoseAssertPublished(GhostPosePlayer(round), (Vector3)Field(round, "_position"), GhostRecoveryPlayer(round));
            foreach (object ghost in GhostMechanicsList(round, "_ghosts"))
            {
                var pose = GhostPoseActor(ghost);
                GhostPoseAssertPublished(pose, (Vector3)Field(ghost, "Position"), GhostRecoveryModel(ghost));
                Assert.That(pose.Ground.Y, Is.EqualTo((float)Call(round, "NativeGroundHeight", pose.Logical)));
                Assert.That(GhostRecoveryVisible(GhostRecoveryModel(ghost)), Is.True);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPoseRealDirectionalMovementKeepsContinuousXzAcrossNativeTileBoundaries()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 center = GhostMechanicsFreePoint(round);
            yield return GhostPoseStartStill(round);
            var map = (Tilemap)Field(round, "_map");
            Vector3 first = center + new Vector3(.07f, 900f, .09f);
            Call(round, "SetPlayerNativePosition", first); // controlled native OnSetPosition, not a device teleport claim
            Vector3 before = (Vector3)Field(round, "_position");
            yield return TitleGhostFrame(round, .001f, new MiniGameInput { Direction = Vector2.right });
            Vector3 moved = (Vector3)Field(round, "_position");
            Assert.That(moved.x - before.x, Is.EqualTo(.01f).Within(.00003f));
            Assert.That(moved.z, Is.EqualTo(before.z));
            Assert.That(Vector3.Distance(moved, map.GetWorldPosition(map.GetTilePosition(moved, 0), 0)), Is.GreaterThan(.02f));
            GhostPoseAssertPublished(GhostPosePlayer(round), moved, GhostRecoveryPlayer(round));
            Vector3 nearBoundary = center + new Vector3(.29f, -900f, .05f);
            Assert.That(map.TryGetTile(nearBoundary, 0, out NavTile firstTile) && firstTile.IsWalkable(), Is.True);
            Assert.That(map.TryGetTile(nearBoundary + Vector3.right * .03f, 0, out NavTile secondTile) && secondTile.IsWalkable(), Is.True);
            Call(round, "SetPlayerNativePosition", nearBoundary);
            Vector2Int beforeTile = (Vector2Int)Call(round, "NativeTilePosition", GhostPosePlayer(round).Logical);
            before = (Vector3)Field(round, "_position");
            yield return TitleGhostFrame(round, .003f, new MiniGameInput { Direction = Vector2.right });
            moved = (Vector3)Field(round, "_position");
            Vector2Int afterTile = (Vector2Int)Call(round, "NativeTilePosition", GhostPosePlayer(round).Logical);
            Assert.That(afterTile, Is.Not.EqualTo(beforeTile));
            Assert.That(moved.x - before.x, Is.EqualTo(.03f).Within(.00003f));
            Assert.That(moved.z, Is.EqualTo(before.z));
            GhostPoseAssertPublished(GhostPosePlayer(round), moved, GhostRecoveryPlayer(round));
            object normal = GhostRecoveryNormal(round);
            Vector3 candidate = center + new Vector3(.11f, 1000f, .13f);
            Call(round, "SetGhostMovementPosition", normal, candidate); // explicitly accepted movement-owner candidate, not an AI/pathfinder simulation
            GhostPoseAssertPublished(GhostPoseActor(normal), (Vector3)Field(normal, "Position"), GhostRecoveryModel(normal));
            Assert.That(((Vector3)Field(normal, "Position")).x, Is.EqualTo(candidate.x).Within(.00002f));
            Assert.That(((Vector3)Field(normal, "Position")).z, Is.EqualTo(candidate.z).Within(.00002f));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPoseStopRetainsGroundAndRenderUntilExplicitPositionSynchronization()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 point = GhostMechanicsFreePoint(round) + new Vector3(.05f, 0, .06f);
            yield return GhostPoseStartStill(round);
            object normal = GhostRecoveryNormal(round);
            Call(round, "SetPlayerNativePosition", point);
            Call(round, "SetGhostNativePosition", normal, point);
            var playerPose = GhostPosePlayer(round);
            var actorPose = GhostPoseActor(normal);
            GameBoxVector3 oldPlayerGround = playerPose.Ground, oldPlayerRender = playerPose.Render;
            GameBoxVector3 oldActorGround = actorPose.Ground, oldActorRender = actorPose.Render;
            var map = (Tilemap)Field(round, "_map");
            Vector2Int tile = (Vector2Int)Call(round, "NativeTilePosition", actorPose.Logical);
            var nav = map.GetLayer(0);
            int index = tile.x + tile.y * nav.Width;
            NavTile original = nav.Tiles[index];
            try
            {
                // Controlled live-NAV change is an observation probe, not a
                // naturally occurring y01 terrain event. Idle must not sample it.
                nav.Tiles[index].GameBoxYPosition = 315.5f;
                Assert.That((float)Call(round, "NativeGroundHeight", actorPose.Logical), Is.EqualTo(315.5f));
                for (int frame = 0; frame < 4; frame++)
                {
                    GhostPoseStop(round, normal);
                    yield return TitleGhostFrame(round, .05f);
                    Assert.That(actorPose.Ground, Is.EqualTo(oldActorGround));
                    Assert.That(actorPose.Render, Is.EqualTo(oldActorRender));
                    Assert.That(playerPose.Ground, Is.EqualTo(oldPlayerGround));
                    Assert.That(playerPose.Render, Is.EqualTo(oldPlayerRender));
                    GhostPoseAssertPublished(actorPose, (Vector3)Field(normal, "Position"), GhostRecoveryModel(normal));
                    GhostPoseAssertPublished(playerPose, (Vector3)Field(round, "_position"), GhostRecoveryPlayer(round));
                }
                Call(round, "SetGhostMovementPosition", normal, (Vector3)Field(normal, "Position"));
                Call(round, "SetPlayerMovementPosition", (Vector3)Field(round, "_position"));
                Assert.That(actorPose.Ground.Y, Is.EqualTo(315.5f));
                Assert.That(playerPose.Ground.Y, Is.EqualTo(315.5f));
                Assert.That(actorPose.Render.Y, Is.EqualTo(317.5f));
                Assert.That(playerPose.Render.Y, Is.EqualTo(317.5f));
                for (int count = 0; count < 3; count++)
                {
                    Call(round, "SetGhostNativePosition", normal, actorPose.Render.ToUnityPosition());
                    Call(round, "SetPlayerNativePosition", playerPose.Render.ToUnityPosition());
                    Assert.That(actorPose.Render.Y, Is.EqualTo(317.5f));
                    Assert.That(playerPose.Render.Y, Is.EqualTo(317.5f));
                }
            }
            finally
            {
                nav.Tiles[index] = original;
                Call(round, "SetGhostNativePosition", normal, point);
                Call(round, "SetPlayerNativePosition", point);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPoseActualPurchasedOwnerHeightRulesAndObbUseCachedRenderInsteadOfLogicalY()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 point = GhostMechanicsFreePoint(round);
            var map = (Tilemap)Field(round, "_map");
            var nav = map.GetLayer(0);
            Vector2Int center = map.GetTilePosition(point, 0);
            var savedTiles = new Dictionary<int, NavTile>();
            object trap = null, boss = null;
            int selectedIndex = -1;
            Vector2Int selectedTile = default;
            byte savedOwner = byte.MaxValue;
            try
            {
                // Explicit controlled real-NAV snapshot: flatten the purchase
                // neighborhood so actual model/actor OBB contact is independent
                // of authored terrain. Do not claim a natural y01 height case.
                for (int tileY = center.y - 1; tileY <= center.y + 1; tileY++)
                    for (int tileX = center.x - 1; tileX <= center.x + 1; tileX++)
                    {
                        int index = tileX + tileY * nav.Width;
                        savedTiles.Add(index, nav.Tiles[index]);
                        nav.Tiles[index].GameBoxYPosition = 0;
                    }
                point.y = 0;
                // Arrow has a real vertical hit volume. Spike's owner-trigger
                // action does not require an intersecting initial actor OBB.
                yield return GhostMechanicsBuy(round, 1, point);
                trap = GhostMechanicsList(round, "_traps")[0];
                yield return GhostPoseStartStill(round);
                GhostMechanicsPutBossOnTrap(round, trap);
                boss = GhostMechanicsList(round, "_ghosts")[0];
                var pose = GhostPoseActor(boss);
                Vector3 actorPoint = pose.Logical.ToUnityPosition();
                selectedTile = (Vector2Int)Call(round, "NativeTilePosition", pose.Logical);
                selectedIndex = selectedTile.x + selectedTile.y * nav.Width;
                Assert.That(savedTiles.ContainsKey(selectedIndex), Is.True);
                savedOwner = GhostMechanicsOwners(round).GetOwner(selectedTile);
                Assert.That(savedOwner, Is.EqualTo((byte)8), "An actual purchased allocation owns this actor cell.");
                Assert.That((bool)Call(round, "TrapHitsActor", trap, boss), Is.True);
                nav.Tiles[selectedIndex].GameBoxYPosition = 500.125f;
                nav.Tiles[selectedIndex].DistanceToNearestObstacle = 1;
                Call(round, "SetGhostNativePosition", boss, actorPoint);
                Assert.That(pose.Ground.Y, Is.Zero, "Active60..68 owner with NAV distance<2 returns0, independent of object modelY.");
                Assert.That(pose.Render.Y, Is.EqualTo(2));
                GhostPoseAssertPublished(pose, (Vector3)Field(boss, "Position"), GhostRecoveryModel(boss));
                GhostMechanicsSet(trap, "Active", false);
                Call(round, "SetGhostNativePosition", boss, actorPoint);
                Assert.That(pose.Ground.Y, Is.EqualTo(500.125f), "Inactive owner returns raw NAV even when distance1.");
                Assert.That(GhostMechanicsOwners(round).GetOwner(selectedTile), Is.EqualTo(savedOwner));
                GhostMechanicsSet(trap, "Active", true);
                var cell = new GameBoxRect(selectedTile.x, selectedTile.y, selectedTile.x, selectedTile.y);
                GhostMechanicsOwners(round).WriteRect(savedOwner, cell, clear: true);
                Call(round, "SetGhostNativePosition", boss, actorPoint);
                Assert.That(pose.Ground.Y, Is.EqualTo(500.125f), "FF owner also returns raw NAV at distance1.");
                GhostMechanicsOwners(round).WriteRect(savedOwner, cell);
                nav.Tiles[selectedIndex].DistanceToNearestObstacle = 2;
                Call(round, "SetGhostNativePosition", boss, actorPoint);
                Assert.That(pose.Ground.Y, Is.EqualTo(500.125f));
                Assert.That(pose.Render.Y, Is.EqualTo(502.125f));
                Assert.That(pose.Logical.Y, Is.Zero);
                Assert.That((bool)Call(round, "TrapHitsActor", trap, boss), Is.False,
                    "Same logicalXZ and actual raw models now separate vertically only because actor OBB reads cached renderY.");
                GhostPoseAssertPublished(pose, (Vector3)Field(boss, "Position"), GhostRecoveryModel(boss));
            }
            finally
            {
                foreach (var entry in savedTiles)
                    nav.Tiles[entry.Key] = entry.Value;
                if (selectedIndex >= 0)
                    GhostMechanicsOwners(round).WriteRect(savedOwner == byte.MaxValue ? (byte)0 : savedOwner,
                        new GameBoxRect(selectedTile.x, selectedTile.y, selectedTile.x, selectedTile.y), clear: savedOwner == byte.MaxValue);
                if (trap != null)
                    GhostMechanicsSet(trap, "Active", true);
                if (boss != null)
                    Call(round, "SetGhostNativePosition", boss, point);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPoseRealRecoveryRespawnSynchronizesRenderBeforeAnySubsequentMovement()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPoseStartStill(round);
            object normal = GhostRecoveryNormal(round);
            var pose = GhostPoseActor(normal);
            for (int cycle = 0; cycle < 2; cycle++)
            {
                Call(round, "Hit", normal, 1, true); // controlled original direct setter, not natural projectile evidence
                yield return TitleGhostFrame(round, 1f);
                Assert.That(GhostRecoveryActor(normal).Phase, Is.EqualTo(2));
                yield return TitleGhostFrame(round, 3f);
                Assert.That(GhostRecoveryActor(normal).Phase, Is.EqualTo(3));
                GhostPoseAssertPublished(pose, (Vector3)Field(normal, "Position"), GhostRecoveryModel(normal));
                Assert.That(pose.Ground.Y, Is.EqualTo((float)Call(round, "NativeGroundHeight", pose.Logical)));
                Assert.That(GhostAiStateOf(normal).HomeX, Is.EqualTo(pose.Logical.X));
                Assert.That(GhostAiStateOf(normal).HomeZ, Is.EqualTo(pose.Logical.Z));
                Vector2Int tile = (Vector2Int)Call(round, "NativeTilePosition", pose.Logical);
                Assert.That(((IEnumerable<Vector2Int>)Field(round, "_free")).Contains(tile), Is.True, "The production recovery obtains a real current NAV spawn.");
                Assert.That(GhostAiStateOf(normal).Recovery.FixedStopped, Is.True, "There was no subsequent AI motion to fix an incorrectly published respawn.");
                yield return TitleGhostFrame(round, 1f);
                Assert.That(GhostRecoveryActor(normal).Phase, Is.Zero);
                GhostPoseAssertPublished(pose, (Vector3)Field(normal, "Position"), GhostRecoveryModel(normal));
            }
            AssertQaAudioMuted();
        }
    }
}
#endif
