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
    using Engine.Extensions;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Camera = UnityEngine.Camera;
    using GameBoxVector3 = Core.Primitives.GameBoxVector3;
    using ResourcePreview = global::Pal3.ResourceBrowser.ResourceModelPreview;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsBoundaryRealFireOutsideSixtyCannotQueueAnActivePurchasedTarget()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 5, 6 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                Vector3 trapPoint = GhostProjectionPurchasePoint(round);
                yield return GhostMechanicsBuy(round, type, trapPoint);
                object trap = GhostMechanicsList(round, "_traps")[0];
                var input = GhostPropsBoundaryOutsideInput(round, trapPoint);
                yield return GhostPropsStart(round); // Controlled Park/highHP, formal Start.
                Call(round, "SetPlayerNativePosition", input.Player);
                yield return TitleGhostFrame(round);
                GhostPropsSetStock(2, 1);
                yield return GhostPropsSelect(round, 2);
                double deadline = (double)Field(trap, "ReadyAt");
                Assert.That((bool)Field(trap, "Active"), Is.True);
                Assert.That((bool)Field(trap, "Busy"), Is.False);
                yield return TitleGhostFrame(round, input: new MiniGameInput
                {
                    Secondary = true,
                    PointerPosition = GhostPropsBoundaryPointer(round, input.Endpoint)
                });
                Assert.That(GhostPropsStock(2), Is.Zero);
                Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(2));
                yield return GhostPropsReleaseRealWork(round);
                var fire = (GhostHuntPropState)GhostPropsStates(round)[0];
                GhostPropsAssertModel(round, fire, "DJ03");
                Assert.That(fire.Trajectory, Is.TypeOf<MainTrajectoryAdapter>());
                yield return GhostPropsBoundaryLand(round, fire);
                Assert.That(GhostPropsBoundaryDistance(fire.Position, (Vector3)Field(trap, "Position")), Is.GreaterThan(60d),
                    "The unmodified flight must actually land outside the native range; do not force its position to fix a fixture.");
                Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(2));
                Assert.That(fire.AgeEnabled, Is.True);
                Assert.That(fire.Age, Is.Zero, "Outside60 must not perform Age=Life on this landing callback.");
                Assert.That(fire.Age, Is.LessThan(fire.Life));
                Assert.That((bool)Field(trap, "Active"), Is.True);
                Assert.That((bool)Field(trap, "Busy"), Is.False);
                Assert.That((bool)Field(trap, "Started"), Is.False);
                Assert.That((double)Field(trap, "ReadyAt"), Is.EqualTo(deadline));
                Assert.That((int)Field(trap, "EffectHandle"), Is.LessThanOrEqualTo(0));
                yield return TitleGhostFrame(round, .01f);
                Assert.That(fire.Age, Is.GreaterThan(0f).And.LessThan(fire.Life));
                Assert.That(GhostPropsStates(round).Contains(fire), Is.True);
                Assert.That((bool)Field(trap, "Busy"), Is.False);
                Assert.That((double)Field(trap, "ReadyAt"), Is.EqualTo(deadline));
                GhostScreen(round).Dispose();
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsBoundaryPaperLandingUsesTheLaterRealFireDispatchGlobalSlot()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 oilPoint = GhostProjectionPurchasePoint(round);
            yield return GhostMechanicsBuy(round, 5, oilPoint);
            object oil = GhostMechanicsList(round, "_traps")[0];
            Vector3 playerPoint = GhostPropsBoundaryPaperPlayer(round, oilPoint);
            yield return GhostPropsStart(round);
            Call(round, "SetPlayerNativePosition", playerPoint);
            yield return TitleGhostFrame(round);
            GhostPropsSetStock(1, 1);
            GhostPropsSetStock(2, 1);
            yield return GhostPropsSelect(round, 1);
            Vector2 pointer = GhostPropsBoundaryPointer(round, oilPoint);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Secondary = true, PointerPosition = pointer });
            Assert.That(GhostPropsStock(1), Is.Zero);
            yield return GhostPropsReleaseRealWork(round);
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            var paper = (GhostHuntPropState)GhostPropsStates(round)[0];
            GhostPropsAssertModel(round, paper, "DJ02");
            Assert.That(paper.ItemType, Is.EqualTo(1));
            Assert.That(paper.InFlight, Is.True);
            Assert.That(paper.AgeEnabled, Is.False);
            Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(1));

            // Select/dispatch the later actual fire without advancing paper by
            // a large work-time step. Its global2 must be live at paper landing.
            yield return GhostPropsSelect(round, 2); // Zero simulation delta.
            Assert.That(paper.InFlight, Is.True);
            Assert.That(paper.AgeEnabled, Is.False);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Secondary = true, PointerPosition = pointer });
            Assert.That(GhostPropsStock(2), Is.Zero);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(2));
            Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(2));
            Assert.That(paper.InFlight, Is.True);
            Assert.That(paper.AgeEnabled, Is.False, "This assertion belongs before landing, not after it.");
            yield return GhostPropsBoundaryLand(round, paper); // Only real .01G/actor callbacks.
            Assert.That(GhostPropsBoundaryDistance(paper.Position, (Vector3)Field(oil, "Position")), Is.LessThanOrEqualTo(60d),
                "Actual fixed-range paper flight must reach the real oil; no Target/position override is permitted.");
            Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(2));
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(2),
                "The later fire must still await its own work, making the paper the only landed prop.");
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            Assert.That(GhostPropsStates(round)[0], Is.SameAs(paper));
            Assert.That(paper.AgeEnabled, Is.True, "518CB8 enables age for landed paper as well as fire.");
            Assert.That(paper.Age, Is.EqualTo(paper.Life), "The live global2 landing scan must perform Age=Life even for paper.");
            Assert.That(paper.State, Is.Zero);
            Assert.That((bool)Field(oil, "Busy"), Is.True);
            Assert.That((bool)Field(oil, "Started"), Is.False);
            yield return TitleGhostFrame(round, .01f);
            Assert.That(paper.Age, Is.GreaterThan(paper.Life));
            yield return TitleGhostFrame(round);
            Assert.That(GhostPropsStates(round).Contains(paper), Is.True, "Paper's removal gate is State2, not Age>Life.");
            Assert.That(GhostPropsModels(round).Contains(paper), Is.True);
            GhostPropsAssertModel(round, paper, "DJ02");
            Assert.That((bool)Field(oil, "Busy"), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsBoundaryActualOwnerPreservesTheSingleDifferenceAcceptanceAndOutsideControl()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 5, 6 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                Vector3 purchase = GhostProjectionPurchasePoint(round);
                yield return GhostMechanicsBuy(round, type, purchase);
                object trap = GhostMechanicsList(round, "_traps")[0];
                yield return GhostPropsStart(round);
                GhostPropsSetStock(2, 1);
                yield return GhostPropsSelect(round, 2);
                yield return TitleGhostFrame(round, input: new MiniGameInput
                {
                    Secondary = true,
                    PointerPosition = GhostPropsPointer(round, Vector2.zero)
                });
                yield return GhostPropsReleaseRealWork(round);
                var prop = (GhostHuntPropState)GhostPropsStates(round)[0];
                GhostPropsAssertModel(round, prop, "DJ03");
                Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(2));
                Assert.That((bool)Field(trap, "Active"), Is.True);
                Assert.That((bool)Field(trap, "Busy"), Is.False);
                float targetX = GhostPropsBoundarySingle(0x3f7fffff);
                Vector3 targetUnity = new GameBoxVector3(targetX, 0, 0).ToUnityPosition();
                GhostMechanicsSet(trap, "Position", targetUnity);
                ((GameObject)Field(trap, "Model")).transform.position = targetUnity;
                GameBoxVector3 targetBack = ((Vector3)Field(trap, "Position")).ToGameBoxPosition();
                Assert.That(GhostPropsBoundaryBits(targetBack.X), Is.EqualTo(0x3f7fffff),
                    "The actual Unity/GB target adapter must preserve the below1 Single, not silently round it to1.");
                Assert.That(GhostPropsBoundaryBits(((GameObject)Field(trap, "Model")).transform.position.ToGameBoxPosition().X),
                    Is.EqualTo(0x3f7fffff));
                prop.InFlight = false;
                prop.AgeEnabled = true;
                prop.Age = 0;
                GameObject model = GhostPropsModel(round, prop);
                double deadline = (double)Field(trap, "ReadyAt");
                // This third test deliberately injects canonical landed poses
                // into REAL owners and calls the callback. It is not a natural
                // y01 flight, unlike the two separate UI/G tests above.
                foreach (int bits in new[] { 0x42740001, 0x42780000 }) // next Single after61;62.
                {
                    float outside = GhostPropsBoundarySingle(bits);
                    GameBoxVector3 actual = GhostPropsBoundarySetControlledPropPose(prop, model, outside);
                    Assert.That(GhostPropsBoundaryBits(actual.X), Is.EqualTo(bits), "Prop Unity/GB roundtrip must retain the control.");
                    Assert.That(actual.X - targetBack.X, Is.GreaterThan(60f));
                    if (bits == 0x42740001)
                        Assert.That(GhostPropsBoundaryBits(actual.X - targetBack.X), Is.EqualTo(0x42700001));
                    Call(round, "OnNativeFireLanding", prop);
                    Assert.That(prop.Age, Is.Zero);
                    Assert.That((bool)Field(trap, "Busy"), Is.False);
                    Assert.That((double)Field(trap, "ReadyAt"), Is.EqualTo(deadline));
                }
                GameBoxVector3 accepted = GhostPropsBoundarySetControlledPropPose(prop, model, 61f);
                Assert.That(GhostPropsBoundaryBits(accepted.X), Is.EqualTo(0x42740000));
                Assert.That((double)accepted.X - targetBack.X, Is.GreaterThan(60d), "The old all-double caller must reject this counterexample.");
                float storedDifference = accepted.X - targetBack.X;
                Assert.That(GhostPropsBoundaryBits(storedDifference), Is.EqualTo(0x42700000));
                Call(round, "OnNativeFireLanding", prop);
                Assert.That(prop.Age, Is.EqualTo(prop.Life));
                Assert.That((bool)Field(trap, "Busy"), Is.True);
                Assert.That((bool)Field(trap, "Started"), Is.False);
                Assert.That((double)Field(trap, "ReadyAt"), Is.EqualTo((double)Field(round, "_sceneClock") + .5d));
                GhostScreen(round).Dispose();
            }
            AssertQaAudioMuted();
        }

        private static IEnumerator GhostPropsBoundaryLand(GhostHuntRound round, GhostHuntPropState prop)
        {
            Assert.That(prop.InFlight, Is.True);
            Assert.That(prop.Trajectory, Is.TypeOf<MainTrajectoryAdapter>());
            for (int callback = 0; callback < 800 && prop.InFlight; callback++)
                yield return TitleGhostFrame(round, .01f);
            Assert.That(prop.InFlight, Is.False,
                $"Actual trajectory did not land: target={prop.Target.X},{prop.Target.Y},{prop.Target.Z}; current={prop.Position.X},{prop.Position.Y},{prop.Position.Z}.");
        }

        private static Vector2 GhostPropsBoundaryPointer(GhostHuntRound round, Vector3 world)
        {
            var preview = (ResourcePreview)Field(GhostMechanicsStage(round), "_preview");
            var camera = (Camera)Field(preview, "_camera");
            Vector3 viewport = camera.WorldToViewportPoint(world);
            Assert.That(viewport.z, Is.GreaterThan(0));
            Assert.That(viewport.x, Is.InRange(.05f, .95f), "Controlled endpoint must be in the actual view.");
            Assert.That(viewport.y, Is.InRange(.05f, .95f), "Controlled endpoint must be in the actual view.");
            return GhostPropsPointer(round, new Vector2(viewport.x * 2f - 1f, viewport.y * 2f - 1f));
        }

        private static Vector3[] GhostPropsBoundaryFreePoints(GhostHuntRound round)
        {
            var map = (Tilemap)Field(round, "_map");
            return ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Where(tile => map.TryGetTile(tile, 0, out var info) && info.DistanceToNearestObstacle >= 6)
                .Select(tile => map.GetWorldPosition(tile, 0))
                .Where(point => GhostMechanicsOwners(round).GetOwner(point) == byte.MaxValue && (bool)Call(round, "PlacementAllowed", point))
                .ToArray();
        }

        private static (Vector3 Endpoint, Vector3 Player) GhostPropsBoundaryOutsideInput(GhostHuntRound round, Vector3 trap)
        {
            Vector3[] points = GhostPropsBoundaryFreePoints(round);
            var walls = (IReadOnlyList<GhostHuntGeometry.Wall>)Field(round, "_walls");
            foreach (Vector3 endpoint in points.Where(point => Vector3.Distance(point, trap) is > 8f and < 11f)
                .OrderBy(point => (point - trap).sqrMagnitude))
                foreach (Vector3 player in points.Where(point => Vector3.Distance(point, endpoint) is > 4f and < 6f)
                    .OrderBy(point => (point - endpoint).sqrMagnitude))
                    if (!GhostHuntGeometry.TryHitWalls(walls, player + Vector3.up, endpoint + Vector3.up, out _))
                        return (endpoint, player);
            Assert.Fail("No installed clear actual endpoint/player pair satisfies the outside60 fixture.");
            return default;
        }

        private static Vector3 GhostPropsBoundaryPaperPlayer(GhostHuntRound round, Vector3 oil)
        {
            var walls = (IReadOnlyList<GhostHuntGeometry.Wall>)Field(round, "_walls");
            foreach (Vector3 player in GhostPropsBoundaryFreePoints(round)
                .Where(point => Vector3.Distance(point, oil) is > 13f and < 15f)
                .OrderByDescending(point => Vector3.Distance(point, oil)))
            {
                Vector3 direction = new Vector3(oil.x - player.x, 0, oil.z - player.z).normalized;
                if (!GhostHuntGeometry.TryHitWalls(walls, player + Vector3.up, player + direction * 16f + Vector3.up, out _))
                    return player;
            }
            Assert.Fail("No installed clear13..15Unity paper fixture exists; do not change the real trajectory/target to force it.");
            return default;
        }

        private static double GhostPropsBoundaryDistance(PropVectorGB prop, Vector3 targetUnity)
        {
            GameBoxVector3 target = targetUnity.ToGameBoxPosition();
            double dx = (double)prop.X - target.X;
            double dy = (double)prop.Y - target.Y;
            double dz = (double)prop.Z - target.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static float GhostPropsBoundarySingle(int bits) => BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);

        private static int GhostPropsBoundaryBits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);

        private static GameBoxVector3 GhostPropsBoundarySetControlledPropPose(GhostHuntPropState prop, GameObject model, float x)
        {
            model.transform.position = new GameBoxVector3(x, 0, 0).ToUnityPosition();
            GameBoxVector3 roundtrip = model.transform.position.ToGameBoxPosition();
            prop.Position = new PropVectorGB(roundtrip.X, roundtrip.Y, roundtrip.Z);
            return roundtrip;
        }
    }
}
#endif
