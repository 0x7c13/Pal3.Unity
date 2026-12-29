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
        public IEnumerator GhostPropsRealFireLandingQueuesPurchasedTargetsAndKeepsTheBusyAgeSideEffect()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 5, 6 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                Vector3 targetPoint = GhostProjectionPurchasePoint(round);
                yield return GhostMechanicsBuy(round, type, targetPoint);
                object trap = GhostMechanicsList(round, "_traps")[0];
                Assert.That((int)Field(trap, "Type"), Is.EqualTo(type));
                Assert.That((bool)Field(trap, "Active"), Is.True);
                Assert.That((bool)Field(trap, "Busy"), Is.False);
                Assert.That(GhostMechanicsVisible(trap), Is.True);
                Vector3 playerPoint = GhostProjectionPlayerPoint(round, targetPoint);
                yield return null;
                GhostFixtureStartAndPark(round, targetPoint);
                Call(round, "SetPlayerNativePosition", playerPoint);
                yield return TitleGhostFrame(round);
                GhostPropsSetStock(2, 1);
                yield return GhostPropsSelect(round, 2);

                var preview = (ResourcePreview)Field(GhostMechanicsStage(round), "_preview");
                var camera = (Camera)Field(preview, "_camera");
                Vector3 viewport = camera.WorldToViewportPoint(targetPoint);
                Assert.That(viewport.z, Is.GreaterThan(0));
                Assert.That(viewport.x, Is.InRange(.05f, .95f), "The real purchased target must be in this actual view.");
                Assert.That(viewport.y, Is.InRange(.05f, .95f), "The real purchased target must be in this actual view.");
                var ndc = new Vector2(viewport.x * 2f - 1f, viewport.y * 2f - 1f);
                Vector2 pointer = GhostPropsPointer(round, ndc);
                bool busy = type == 6;
                double heldDeadline = (double)Field(round, "_sceneClock") + 30d;
                if (busy)
                {
                    // Legal busy-handler state, extended solely to survive the
                    // real work/flight. This is not a naturally timed30s chain.
                    GhostMechanicsSet(trap, "Busy", true);
                    GhostMechanicsSet(trap, "Started", false);
                    GhostMechanicsSet(trap, "ReadyAt", heldDeadline);
                }
                yield return TitleGhostFrame(round, input: new MiniGameInput { Secondary = true, PointerPosition = pointer });
                Assert.That(GhostPropsStock(2), Is.Zero);
                Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(2));
                yield return GhostPropsReleaseRealWork(round);
                Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
                var prop = (GhostHuntPropState)GhostPropsStates(round)[0];
                GhostPropsAssertModel(round, prop, "DJ03");
                GameObject model = GhostPropsModel(round, prop);
                Assert.That(prop.InFlight, Is.True);
                Assert.That(prop.Trajectory, Is.TypeOf<MainTrajectoryAdapter>());
                Assert.That(prop.Age, Is.Zero);
                for (int callback = 0; callback < 800 && prop.InFlight; callback++)
                    yield return TitleGhostFrame(round, .01f);
                Assert.That(prop.InFlight, Is.False,
                    $"Real flight did not land: start={prop.Previous.X},{prop.Previous.Y},{prop.Previous.Z}; target={prop.Target.X},{prop.Target.Y},{prop.Target.Z}; position={prop.Position.X},{prop.Position.Y},{prop.Position.Z}.");
                GameBoxVector3 trapPosition = ((Vector3)Field(trap, "Position")).ToGameBoxPosition();
                double dx = (double)prop.Position.X - trapPosition.X;
                double dy = (double)prop.Position.Y - trapPosition.Y;
                double dz = (double)prop.Position.Z - trapPosition.Z;
                Assert.That(Math.Sqrt(dx * dx + dy * dy + dz * dz), Is.LessThanOrEqualTo(60d),
                    "The unmodified real trajectory must land within the original target gate; fixture failure must not force landing.");
                Assert.That(prop.AgeEnabled, Is.True);
                Assert.That(prop.Age, Is.EqualTo(prop.Life), "Production G landing must run target scan and MarkIgnited, including a busy target.");
                Assert.That(prop.State, Is.Zero);
                Assert.That((bool)Field(trap, "Busy"), Is.True);
                Assert.That((bool)Field(trap, "Started"), Is.False);
                double deadline = (double)Field(trap, "ReadyAt");
                double now = (double)Field(round, "_sceneClock");
                if (busy)
                    Assert.That(deadline, Is.EqualTo(heldDeadline), "Rejected busy mode2 must preserve its original deadline.");
                else
                    Assert.That(deadline - now, Is.EqualTo(.5d - (double).01f).Within(.00001d),
                        "G queues before this callback's H consumes delta; do not invent a new full.5s afterH.");

                yield return TitleGhostFrame(round); // zero-delta G, Age==Life remains alive.
                Assert.That(GhostPropsStates(round).Contains(prop), Is.True);
                Assert.That(prop.Age, Is.EqualTo(prop.Life));
                yield return TitleGhostFrame(round, .01f); // prepass retains, then Age becomes>Life.
                Assert.That(prop.Age, Is.GreaterThan(prop.Life));
                Assert.That(GhostPropsStates(round).Contains(prop), Is.True);
                yield return TitleGhostFrame(round); // next G prepass owns actual removal.
                Assert.That(GhostPropsStates(round).Contains(prop), Is.False);
                Assert.That(GhostPropsModels(round).Contains(prop), Is.False);
                yield return null;
                Assert.That(model == null, Is.True, "Actual DJ03 root must be released.");
                if (!busy)
                {
                    double remaining = deadline - (double)Field(round, "_sceneClock");
                    Assert.That(remaining, Is.GreaterThan(0d));
                    yield return TitleGhostFrame(round, (float)remaining + .001f);
                    Assert.That((bool)Field(trap, "Started"), Is.True);
                    Assert.That((bool)Field(trap, "Active"), Is.False);
                    Assert.That((int)Field(trap, "EffectHandle"), Is.GreaterThan(0), "Real mode2 publishes its native425 effect handle.");
                    yield return TitleGhostFrame(round);
                    Assert.That((int)Field(trap, "EffectHandle"), Is.EqualTo(-1), "A later B consumes the one published area event.");
                }
                else
                {
                    Assert.That((double)Field(trap, "ReadyAt"), Is.EqualTo(heldDeadline));
                    Assert.That((bool)Field(trap, "Active"), Is.True);
                }
                GhostScreen(round).Dispose();
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsRealFireLandingReadsTheLaterPaperSelectionRatherThanItsOwnItemType()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 target = GhostProjectionPurchasePoint(round);
            yield return GhostMechanicsBuy(round, 5, target);
            object trap = GhostMechanicsList(round, "_traps")[0];
            Vector3 player = GhostProjectionPlayerPoint(round, target);
            yield return null;
            GhostFixtureStartAndPark(round, target);
            Call(round, "SetPlayerNativePosition", player);
            yield return TitleGhostFrame(round);
            GhostPropsSetStock(2, 1);
            GhostPropsSetStock(1, 1);
            yield return GhostPropsSelect(round, 2);
            var preview = (ResourcePreview)Field(GhostMechanicsStage(round), "_preview");
            var camera = (Camera)Field(preview, "_camera");
            Vector3 viewport = camera.WorldToViewportPoint(target);
            Assert.That(viewport.z, Is.GreaterThan(0));
            Assert.That(viewport.x, Is.InRange(.05f, .95f));
            Assert.That(viewport.y, Is.InRange(.05f, .95f));
            Vector2 pointer = GhostPropsPointer(round, new Vector2(viewport.x * 2f - 1f, viewport.y * 2f - 1f));
            yield return TitleGhostFrame(round, input: new MiniGameInput { Secondary = true, PointerPosition = pointer });
            yield return GhostPropsReleaseRealWork(round);
            var fire = (GhostHuntPropState)GhostPropsStates(round)[0];
            Assert.That(fire.ItemType, Is.EqualTo(2));
            Assert.That(fire.InFlight, Is.True);
            GhostPropsAssertModel(round, fire, "DJ03");
            yield return GhostPropsSelect(round, 1); // delta0 leaves this real fire in flight.
            yield return TitleGhostFrame(round, input: new MiniGameInput { Secondary = true, PointerPosition = pointer });
            Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(1));
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That(GhostPropsStock(1), Is.Zero);
            for (int callback = 0; callback < 800 && fire.InFlight; callback++)
                yield return TitleGhostFrame(round, .01f);
            Assert.That(fire.InFlight, Is.False);
            GameBoxVector3 trapPosition = ((Vector3)Field(trap, "Position")).ToGameBoxPosition();
            double dx = (double)fire.Position.X - trapPosition.X;
            double dy = (double)fire.Position.Y - trapPosition.Y;
            double dz = (double)fire.Position.Z - trapPosition.Z;
            Assert.That(Math.Sqrt(dx * dx + dy * dy + dz * dz), Is.LessThanOrEqualTo(60d),
                "This is a real qualifying nearby landing; distance must not hide a wrong per-item selector.");
            Assert.That((int)Field(round, "_lastNativeThrowSlot"), Is.EqualTo(1));
            Assert.That((bool)Field(trap, "Active"), Is.True);
            Assert.That((bool)Field(trap, "Busy"), Is.False,
                "The later real paper dispatch changes the landing selector even for a DJ03 already in flight.");
            Assert.That(fire.Age, Is.LessThan(fire.Life), "Suppressed ignition cannot mark Age=Life.");
            AssertQaAudioMuted();
        }

        private static Vector3 GhostProjectionPurchasePoint(GhostHuntRound round)
        {
            var map = (Tilemap)Field(round, "_map");
            return ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Where(tile => map.TryGetTile(tile, 0, out var tileInfo) && tileInfo.DistanceToNearestObstacle >= 6)
                .Select(tile => map.GetWorldPosition(tile, 0))
                .Where(point => (bool)Call(round, "PlacementAllowed", point))
                .OrderBy(point => point.sqrMagnitude).First();
        }

        private static Vector3 GhostProjectionPlayerPoint(GhostHuntRound round, Vector3 target)
        {
            var map = (Tilemap)Field(round, "_map");
            var walls = (IReadOnlyList<GhostHuntGeometry.Wall>)Field(round, "_walls");
            return ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Select(tile => map.GetWorldPosition(tile, 0))
                // Fire(slot2) uses the clicked XZ endpoint. Paper(slot1)
                // alone extends its normalized direction by280GB after spawn.
                .Where(point => Vector3.Distance(point, target) is > 4f and < 6f &&
                    (bool)Call(round, "PlacementAllowed", point) &&
                    !GhostHuntGeometry.TryHitWalls(walls, point + Vector3.up, target + Vector3.up, out _))
                .OrderBy(point => (point - target).sqrMagnitude).First();
        }
    }
}
#endif
