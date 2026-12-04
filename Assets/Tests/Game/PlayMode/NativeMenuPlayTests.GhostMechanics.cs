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
    using Core.DataReader.Scn;
    using Effect.Runtime;
    using Engine.Extensions;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using Rendering.Renderer;
    using Scene;
    using State;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using GameBoxRect = Core.Primitives.GameBoxRect;

    public sealed partial class NativeMenuPlayTests
    {
        private static void GhostMechanicsSet(object target, string name, object value)
        {
            // Controlled teleports use the production native position setter,
            // so logical, wanted, render and the model cannot disagree.
            if (target is GhostHuntRound round && name == "_position" && !(bool)Field(round, "_editing"))
            {
                Call(round, "SetPlayerNativePosition", value);
                return;
            }
            if (name == "Position" && target.GetType().GetField("Pose", Members)?.FieldType == typeof(GhostHuntActorPose))
            {
                Call(target, "SetNativePosition", value);
                return;
            }
            target.GetType().GetField(name, Members).SetValue(target, value);
        }

        private static IList GhostMechanicsList(GhostHuntRound round, string name) => (IList)Field(round, name);

        private static MiniGameModelStage GhostMechanicsStage(GhostHuntRound round) => (MiniGameModelStage)Field(round, "_stage");

        private static GhostHuntGeometry.OwnerGrid GhostMechanicsOwners(GhostHuntRound round) =>
            (GhostHuntGeometry.OwnerGrid)Field(round, "_owners");

        private static IDictionary GhostMechanicsEffects(MiniGameModelStage stage) => (IDictionary)Field(stage, "_nativeEffects");

        private static bool GhostMechanicsVisible(object trap) =>
            ((GameObject)Field(trap, "Model")).GetComponentsInChildren<Renderer>(true).Any(renderer => renderer.enabled);

        private static Vector3 GhostMechanicsFreePoint(GhostHuntRound round, Vector3? awayFrom = null)
        {
            var map = (Tilemap)Field(round, "_map");
            var owners = GhostMechanicsOwners(round);
            var walls = (IReadOnlyList<GhostHuntGeometry.Wall>)Field(round, "_walls");
            return ((IEnumerable<Vector2Int>)Field(round, "_free"))
                .Select(tile => map.GetWorldPosition(tile, 0))
                .Where(point => map.IsTilePositionInsideTileMap(map.GetTilePosition(point, 0), 0) &&
                    owners.GetOwner(point) == byte.MaxValue && !GhostHuntGeometry.TryHitWalls(walls, point, point, out _) &&
                    (bool)Call(round, "PlacementAllowed", point))
                .OrderByDescending(point => awayFrom.HasValue ? (point - awayFrom.Value).sqrMagnitude : 0)
                .First();
        }

        private static void GhostMechanicsPark(GhostHuntRound round, Vector3 awayFrom)
        {
            Assert.That((bool)Field(round, "_editing"), Is.False,
                "Park requires the actual Start-created actor bank, never editing placeholders.");
            Assert.That(GhostMechanicsList(round, "_ghosts").Count,
                Is.EqualTo(7 + 2 * (int)Field(round, "_level")));
            Vector3 parking = GhostMechanicsFreePoint(round, awayFrom);
            // Controlled stopped actors isolate the original object callbacks;
            // these vectors do not claim naturally played AI/five-tier victory.
            foreach (object ghost in GhostMechanicsList(round, "_ghosts"))
            {
                GhostAiStateOf(ghost).Recovery.FixedStopped = true;
                GhostMechanicsPose(ghost, parking);
            }
            GhostMechanicsSet(round, "_position", parking);
            GhostMechanicsSet(round, "_bossHp", 5000);
            GhostMechanicsSet(round, "_hp", 5000);
            GhostMechanicsSet(round, "_lastHit", -10f);
        }

        // Controlled UI/world seam for existing component tests. This calls
        // the REAL Start button listener, then parks the newly created actors
        // synchronously BEFORE the first Screen.Advance. It is not natural AI
        // admission or a physical button/device test. Caller yields a fresh
        // Unity frame first; the formal MiniGameDriver is disabled by OpenTitleGhost.
        private static void GhostFixtureStartAndPark(GhostHuntRound round, Vector3 awayFrom)
        {
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            var start = (UnityEngine.UI.Button)Field(round, "_start");
            Assert.That(start.isActiveAndEnabled && start.interactable, Is.True);
            start.onClick.Invoke();
            Assert.That((bool)Field(round, "_editing"), Is.False);
            IList actors = GhostMechanicsList(round, "_ghosts");
            Assert.That(actors.Count, Is.EqualTo(7 + 2 * (int)Field(round, "_level")));
            Assert.That(actors.Cast<object>().Count(ghost => (int)Field(ghost, "Type") == 0), Is.EqualTo(1));
            Assert.That((int)Field(actors[0], "Type"), Is.Zero);
            Assert.That(actors.Cast<object>().Skip(1).All(ghost => (int)Field(ghost, "Type") is >= 1 and <= 3), Is.True);
            GhostMechanicsPark(round, awayFrom);
        }

        private static void GhostMechanicsPose(object ghost, Vector3 position)
        {
            GhostMechanicsSet(ghost, "Position", position);
        }

        private static IEnumerator GhostMechanicsBuy(GhostHuntRound round, int type, Vector3 point)
        {
            int count = GhostMechanicsList(round, "_traps").Count;
            GhostMechanicsSet(round, "_selected", type);
            GhostMechanicsSet(round, "_position", point);
            Assert.That((bool)Call(round, "PlacementAllowed", point), Is.True);
            // Real Screen.Primary performs the purchase/model creation. Native
            // TOUCH1 types0..3 require a second valid placement cursor. The first
            // anchor is now occupied by C4 and cannot confirm itself again.
            // TOUCH0 types4..8 complete with one confirmation. No private Trap
            // is constructed and no D4/owner/eligibility predicate is bypassed.
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
            Assert.That(GhostMechanicsList(round, "_traps").Count, Is.EqualTo(count + 1));
            object bought = GhostMechanicsList(round, "_traps")[count];
            if (type <= 3)
            {
                Assert.That((bool)Call(round, "PlacementAllowed", point), Is.False);
                var map = (Tilemap)Field(round, "_map");
                Vector3 confirm = ((IEnumerable<Vector2Int>)Field(round, "_free"))
                    .Select(tile => map.GetWorldPosition(tile, 0))
                    .Where(candidate => (bool)Call(round, "PlacementAllowed", candidate))
                    .OrderBy(candidate => (candidate - point).sqrMagnitude).First();
                Assert.That(Vector3.Distance(confirm, point), Is.GreaterThan(0));
                GhostMechanicsSet(round, "_position", confirm);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                Assert.That(Field(round, "_placingTrap"), Is.Null, "The second formal Primary completed the pending placement.");
                Assert.That(GhostMechanicsList(round, "_traps").Count, Is.EqualTo(count + 1));
                var infoRect = (GameBoxRect)Field(bought, "InfoRect");
                var expected = (GameBoxRect)Call(round, "PlacementRect", type is 0 or 2 ? point : confirm);
                Assert.That(infoRect, Is.EqualTo(expected));
                Assert.That(((GhostHuntGeometry.PurchasedRects)Field(bought, "Rects")).Additional, Is.EqualTo(infoRect));
                if (type is 1 or 3)
                    Assert.That(GhostMechanicsOwners(round).GetOwner(confirm), Is.EqualTo(checked((byte)(GhostMechanicsList(round, "_fixed").Count + count))));
            }
            Assert.That((int)Field(bought, "Type"), Is.EqualTo(type));
            Assert.That(GhostMechanicsVisible(bought), Is.True);
        }

        private static void GhostMechanicsPutBossOnTrap(GhostHuntRound round, object trap, bool requireOwner = true)
        {
            object boss = GhostMechanicsList(round, "_ghosts")[0];
            Assert.That((int)Field(boss, "Type"), Is.Zero);
            // Seed the proven legal native +5EC==1 state while these actors
            // are stopped. This isolates contact/action behavior and is not
            // evidence that the natural AI has reached this state by itself.
            GhostAiStateOf(boss).State = 1;
            Assert.That((bool)boss.GetType().GetProperty("CanTriggerTrap", Members).GetValue(boss), Is.True,
                "The production read-only eligibility must derive from the legal AI state, not a test bool.");
            Vector3 origin = (Vector3)Field(trap, "Position");
            var owners = GhostMechanicsOwners(round);
            byte allocation = checked((byte)(GhostMechanicsList(round, "_fixed").Count + GhostMechanicsList(round, "_traps").IndexOf(trap)));
            // Spike's initial action takes its actor directly from the owner
            // trigger. Only the moving projectiles query the actor OBB.
            bool needsHitBox = (int)Field(trap, "Type") != 4;
            bool found = false;
            for (int x = -4; x <= 4 && !found; x++)
                for (int z = -4; z <= 4 && !found; z++)
                {
                    Vector3 position = origin + new Vector3(x * .1f, 0, z * .1f);
                    GhostMechanicsPose(boss, position);
                    found = (!requireOwner || owners.GetOwner(position) == allocation) &&
                        (!needsHitBox || (bool)Call(round, "TrapHitsActor", trap, boss));
                }
            Assert.That(found, Is.True, !needsHitBox
                ? "Spike's real owner cell admits its context actor without an extra OBB predicate."
                : requireOwner
                    ? "A real owner cell and the installed trap/actor OBB both admit this controlled contact."
                    : "The installed model/actor OBB admits the controlled callback hit, independently of the remote D4 trigger.");
        }

        private static Vector3 GhostMechanicsFixedPoint(GhostHuntRound round, object fixedTrap)
        {
            var map = (Tilemap)Field(round, "_map");
            byte allocation = checked((byte)GhostMechanicsList(round, "_fixed").IndexOf(fixedTrap));
            var layer = map.GetLayer(0);
            for (int tileY = 0; tileY < layer.Height; tileY++)
                for (int tileX = 0; tileX < layer.Width; tileX++)
                {
                    var tile = new Vector2Int(tileX, tileY);
                    Vector3 point = map.GetWorldPosition(tile, 0);
                    if (map.TryGetTile(tile, 0, out var info) && info.IsWalkable() &&
                        GhostMechanicsOwners(round).GetOwner(point) == allocation)
                        return point;
                }
            Assert.Fail("The selected real fixed mechanism must own a walkable NAV contact cell.");
            return default;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsPendingCancelThenConfirmedExitRefundsOnlyOutstandingWalletDebits()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            var inventory = Get<InventoryManager>();
            foreach (bool discardFirstPurchase in new[] { false, true })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                int before = inventory.GetTotalMoney();
                Vector3 anchor = GhostMechanicsFreePoint(round);
                int nativeSpend = 0;
                for (int purchase = 0; purchase < 3; purchase++)
                {
                    GhostMechanicsSet(round, "_selected", 3);
                    GhostMechanicsSet(round, "_position", anchor);
                    int previousMoney = inventory.GetTotalMoney();
                    yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                    int cost = previousMoney - inventory.GetTotalMoney();
                    Assert.That(cost, Is.GreaterThan(0));
                    Assert.That(Field(round, "_placingTrap"), Is.Not.Null);
                    nativeSpend += cost;
                    if (discardFirstPurchase && purchase == 0)
                        yield return TitleGhostFrame(round, input: new MiniGameInput { Next = true });
                    else
                        yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
                    Assert.That(Field(round, "_placingTrap"), Is.Null);
                    Assert.That(GhostMechanicsList(round, "_traps").Count, Is.Zero);
                    Assert.That((int)Field(round, "_trapSpend"), Is.EqualTo(nativeSpend),
                        "Native reward expense retains canceled and type-discarded purchases.");
                    Assert.That((int)Field(round, "_refundableTrapSpend"), Is.EqualTo(before - inventory.GetTotalMoney()));
                }
                if (discardFirstPurchase)
                    Assert.That(inventory.GetTotalMoney(), Is.LessThan(before));
                else
                    Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before));
                yield return TitleGhostFrame(round, input: new MiniGameInput { Cancel = true });
                Assert.That((bool)Field(round, "_confirmEditingExit"), Is.True);
                yield return ArmTitleGhostChoice(round);
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
                Assert.That(inventory.GetTotalMoney(), Is.EqualTo(before),
                    "Confirmed exit and its Closing callback must refund each remaining debit once.");
                Assert.That((int)Field(round, "_refundableTrapSpend"), Is.Zero);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsFormalStartKeepsPendingPlacementWhileTypeSelectionDiscardsItWithoutRefund()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (bool start in new[] { true, false })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                Vector3 anchor = GhostMechanicsFreePoint(round);
                GhostMechanicsSet(round, "_selected", start ? 0 : 1);
                GhostMechanicsSet(round, "_position", anchor);
                int before = Get<InventoryManager>().GetTotalMoney();
                yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true });
                object pending = GhostMechanicsList(round, "_traps")[0];
                Assert.That(Field(round, "_placingTrap"), Is.SameAs(pending));
                int spent = (int)Field(round, "_trapSpend");
                int money = Get<InventoryManager>().GetTotalMoney();
                Assert.That(money, Is.EqualTo(before - spent));
                Assert.That(spent, Is.GreaterThan(0));
                var info = (GameBoxRect)Field(pending, "InfoRect");
                var rects = (GhostHuntGeometry.PurchasedRects)Field(pending, "Rects");
                Assert.That(rects.Additional, Is.EqualTo(default(GameBoxRect)));
                Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
                if (start)
                {
                    // Native Start has no Edit48/pending guard. This retains
                    // the unfinished object's actual C4/Info/D4, not a fabricated
                    // second confirmation or a refund of the model purchase.
                    yield return TitleGhostFrame(round, input: new MiniGameInput { Alternate = true });
                    Assert.That((bool)Field(round, "_editing"), Is.False);
                    Assert.That(GhostMechanicsList(round, "_traps").Count, Is.EqualTo(1));
                    Assert.That(GhostMechanicsList(round, "_traps")[0], Is.SameAs(pending));
                    Assert.That((GameBoxRect)Field(pending, "InfoRect"), Is.EqualTo(info));
                    var kept = (GhostHuntGeometry.PurchasedRects)Field(pending, "Rects");
                    Assert.That(kept.Current, Is.EqualTo(rects.Current));
                    Assert.That(kept.Additional, Is.EqualTo(rects.Additional));
                    Assert.That(GhostMechanicsOwners(round).GetOwner(anchor), Is.EqualTo((byte)8));
                }
                else
                {
                    yield return TitleGhostFrame(round, input: new MiniGameInput { Next = true });
                    Assert.That((bool)Field(round, "_editing"), Is.True);
                    Assert.That((int)Field(round, "_selected"), Is.EqualTo(2));
                    Assert.That(GhostMechanicsList(round, "_traps").Count, Is.Zero);
                    Assert.That(GhostMechanicsOwners(round).GetOwner(anchor), Is.EqualTo(byte.MaxValue));
                }
                Assert.That(Field(round, "_placingTrap"), Is.Null);
                Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money), "Neither original operation refunds the pending purchase.");
                Assert.That((int)Field(round, "_trapSpend"), Is.EqualTo(spent));
                GhostScreen(round).Dispose();
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsFormalCursorDeleteReindexesBothRemainingRectsWithoutRebuildingOwners()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 firstAnchor = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 1, firstAnchor);
            Vector3 secondAnchor = GhostMechanicsFreePoint(round, firstAnchor);
            yield return GhostMechanicsBuy(round, 3, secondAnchor);
            var traps = GhostMechanicsList(round, "_traps");
            object first = traps[0], second = traps[1];
            Assert.That(GhostMechanicsList(round, "_fixed").Count, Is.EqualTo(8));
            var owners = GhostMechanicsOwners(round);
            Assert.That(owners.GetOwner(firstAnchor), Is.EqualTo((byte)8));
            Assert.That(owners.GetOwner(secondAnchor), Is.EqualTo((byte)9));
            var firstInfo = (GameBoxRect)Field(first, "InfoRect");
            var firstRects = (GhostHuntGeometry.PurchasedRects)Field(first, "Rects");
            var secondInfo = (GameBoxRect)Field(second, "InfoRect");
            var secondRects = (GhostHuntGeometry.PurchasedRects)Field(second, "Rects");
            var map = (Tilemap)Field(round, "_map");
            var nav = map.GetLayer(0);
            byte[] expected = new byte[nav.Width * nav.Height];
            for (int tileY = 0; tileY < nav.Height; tileY++)
                for (int tileX = 0; tileX < nav.Width; tileX++)
                    expected[tileX + tileY * nav.Width] = owners.GetOwner(new Vector2Int(tileX, tileY));
            // Independent writer oracle: 516EA1 clears the deleted Info/C4,
            // then writes only the shifted allocation's Info/C4 in that order.
            // Keep the exact initial grid so unrelated fixed/history cells
            // cannot be reconstructed from models instead of retaining writes.
            void WriteExpected(GameBoxRect rect, byte owner)
            {
                for (int tileY = Math.Max(0, rect.Top); tileY <= Math.Min(nav.Height - 1, rect.Bottom); tileY++)
                    for (int tileX = Math.Max(0, rect.Left); tileX <= Math.Min(nav.Width - 1, rect.Right); tileX++)
                        expected[tileX + tileY * nav.Width] = owner;
            }
            WriteExpected(firstInfo, byte.MaxValue);
            WriteExpected(firstRects.Current, byte.MaxValue);
            WriteExpected(secondInfo, 8);
            WriteExpected(secondRects.Current, 8);
            GhostMechanicsSet(round, "_position", firstAnchor);
            int money = Get<InventoryManager>().GetTotalMoney();
            yield return TitleGhostFrame(round, input: new MiniGameInput { Delete = true });
            Assert.That(traps.Count, Is.EqualTo(1));
            Assert.That(traps[0], Is.SameAs(second));
            Assert.That(owners.GetOwner(secondAnchor), Is.EqualTo((byte)8));
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.GreaterThan(money));
            Assert.That((GameBoxRect)Field(second, "InfoRect"), Is.EqualTo(secondInfo));
            Assert.That(((GhostHuntGeometry.PurchasedRects)Field(second, "Rects")).Additional, Is.EqualTo(secondRects.Additional));
            for (int tileY = 0; tileY < nav.Height; tileY++)
                for (int tileX = 0; tileX < nav.Width; tileX++)
                    Assert.That(owners.GetOwner(new Vector2Int(tileX, tileY)), Is.EqualTo(expected[tileX + tileY * nav.Width]),
                        $"Native delete writer at({tileX},{tileY})");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsRealEffectGroupsOwnHandlesFinishNaturallyAndRenderWithoutAdvancing()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            MiniGameModelStage stage = GhostMechanicsStage(round);
            Vector3 point = (Vector3)Field(round, "_position");
            var players = new Dictionary<int, EffectPlayer>();
            var handles = new Dictionary<int, int>();
            foreach (int group in new[] { 420, 421, 422, 423, 424, 425, 476 })
            {
                int handle = stage.AddNativeEffect(group, point, checked((uint)(group + 1)), GhostScreen(round).Context.PlaySound);
                handles.Add(group, handle);
                players.Add(group, (EffectPlayer)GhostMechanicsEffects(stage)[handle]);
                Assert.That(handle, Is.GreaterThan(0));
                Assert.That(players[group].Error, Is.Null);
                Assert.That(players[group].AutoAdvance, Is.False);
                Assert.That(stage.NativeEffectIsAlive(handle), Is.EqualTo(group != 476));
            }
            Assert.That(players[476].NodeCount, Is.Zero, "Installed476 is a valid empty group, not a failed effect.");
            foreach (EffectPlayer player in players.Values)
                Assert.That(player.Time, Is.Zero);
            stage.Render(point + new Vector3(0, 12, -12), point, 52);
            yield return null;
            stage.Render(point + new Vector3(0, 12, -12), point, 52);
            foreach (EffectPlayer player in players.Values)
                Assert.That(player.Time, Is.Zero, "Actual preview render and Unity Update cannot double-advance owner-driven effects.");
            int maximum420 = players[420].NodeCount;
            int maximum422 = players[422].NodeCount;
            for (int frame = 0; frame < 400 && handles.Values.Any(stage.NativeEffectIsAlive); frame++)
            {
                stage.AdvanceNativeEffects(.1f);
                if (players[420] != null)
                    maximum420 = Math.Max(maximum420, players[420].NodeCount);
                if (players[422] != null)
                    maximum422 = Math.Max(maximum422, players[422].NodeCount);
                stage.Render(point + new Vector3(0, 12, -12), point, 52);
                yield return null;
            }
            Assert.That(handles.Values.Any(stage.NativeEffectIsAlive), Is.False, "Use actual node completion, not a replacement fixed lifetime.");
            Assert.That(maximum420, Is.EqualTo(14), "The original callback adds group10 twice.");
            Assert.That(maximum422, Is.EqualTo(19), "The original callback adds group9 twice.");
            Assert.That(GhostMechanicsEffects(stage).Count, Is.Zero);
            int old = handles[424];
            int next = stage.AddNativeEffect(424, point, 999);
            Assert.That(next, Is.GreaterThan(old));
            stage.ClearNativeEffects();
            Assert.That(stage.NativeEffectIsAlive(next), Is.False);
            Assert.That(stage.NativeEffectIsAlive(old), Is.False);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsRealSpikeCvdClockHasIndependentRenderRestAndFreshPlaybackEvents()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            MiniGameModelStage stage = GhostMechanicsStage(round);
            var cvd = stage.AddNativeCvd(@"basedata.cpk\object\ZG\JG04.CVD");
            try
            {
                cvd.Start();
                var playback = (NativeCvdPlaybackState)Field(cvd, "_playback");
                var renderer = (CvdModelRenderer)Field(cvd, "_renderer");
                float duration = playback.Timing.RootMaximumTime;
                Assert.That(duration, Is.GreaterThan(0));
                Assert.That(cvd.ConsumeIsOver(), Is.False);
                cvd.Advance(duration * .25f);
                double sampleTime = playback.RootTime;
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(sampleTime).Within(.0001));
                stage.Render(new Vector3(0, 12, -12), Vector3.zero, 52);
                yield return null;
                stage.Render(new Vector3(0, 12, -12), Vector3.zero, 52);
                Assert.That(playback.RootTime, Is.EqualTo(sampleTime));
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(sampleTime).Within(.0001));
                cvd.Advance(duration);
                Assert.That(cvd.ConsumeIsOver(), Is.True, "The installed model supplies its completion state.");
                cvd.StopAtRest();
                Assert.That(playback.TimeScale, Is.Zero);
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(duration * .99f).Within(.0001));
                cvd.Start();
                Assert.That(cvd.ConsumeIsOver(), Is.False, "A previous play's completion cannot end a fresh action.");
            }
            finally { stage.Remove(cvd.Root); }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsFormalSpikeDealsDirectDamageThenRemainsVisibleUntilTheNextIsOverPoll()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 point = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 4, point);
            object trap = GhostMechanicsList(round, "_traps")[0];
            yield return null;
            GhostFixtureStartAndPark(round, point);
            GhostMechanicsPutBossOnTrap(round, trap);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(trap, "Busy"), Is.True);
            Assert.That((bool)Field(trap, "Started"), Is.False, "Contact enqueues after this callback's object update.");
            int before = (int)Field(round, "_bossHp");
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(before - 15));
            Assert.That((bool)Field(trap, "Active"), Is.True);
            Assert.That(GhostMechanicsVisible(trap), Is.True);
            var cvd = (MiniGameModelStage.NativeCvd)Field(trap, "Cvd");
            var playback = (NativeCvdPlaybackState)Field(cvd, "_playback");
            for (int frame = 0; frame < 200 && playback.LoopPast == 0; frame++)
                yield return TitleGhostFrame(round, .05f);
            Assert.That(playback.LoopPast, Is.GreaterThanOrEqualTo(1));
            Assert.That((bool)Field(trap, "Active"), Is.True, "Model update follows the action's IsOver poll.");
            Assert.That(GhostMechanicsVisible(trap), Is.True);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(trap, "Active"), Is.False);
            Assert.That(GhostMechanicsVisible(trap), Is.False);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(before - 15), "No repeated spike damage while the CVD finishes.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsControlledArrowCallbackPublishesDirectHitBeforeNextCgPrepassBossAreaDamage()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 point = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 1, point);
            object trap = GhostMechanicsList(round, "_traps")[0];
            yield return null;
            GhostFixtureStartAndPark(round, point);
            // The real two-stage gun has a remote D4. Its trigger position need
            // not intersect the model at0dt. Isolate the proven callback vector
            // with a controlled original-mode0 ctx at an actual raw OBB hit;
            // a separate case covers the real remote owner-trigger enqueue.
            GhostMechanicsPutBossOnTrap(round, trap, requireOwner: false);
            Call(round, "QueueTrap", trap, GhostMechanicsList(round, "_ghosts")[0], false, 0f);
            Assert.That((bool)Field(trap, "Busy"), Is.True);
            int before = (int)Field(round, "_bossHp");
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(before - 10));
            int handle = (int)Field(trap, "EffectHandle");
            Assert.That(handle, Is.GreaterThan(0));
            Assert.That((bool)Field(trap, "Active"), Is.False);
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(trap, "EffectHandle"), Is.EqualTo(-1));
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(before - 23), "Native float .1f retained in the damage expression truncates the second10-point hit to13; total23.");
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(before - 23));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsControlledLegalAiStateUsesRealRemoteArrowAndRockTriggerOwners()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 1, 3 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                Vector3 anchor = GhostMechanicsFreePoint(round);
                yield return GhostMechanicsBuy(round, type, anchor);
                object trap = GhostMechanicsList(round, "_traps")[0];
                var rect = (GameBoxRect)Field(trap, "InfoRect");
                var map = (Tilemap)Field(round, "_map");
                Vector3 trigger = map.GetWorldPosition(new Vector2Int((rect.Left + rect.Right) / 2, (rect.Top + rect.Bottom) / 2), 0);
                Assert.That(GhostMechanicsOwners(round).GetOwner(trigger), Is.EqualTo(checked((byte)GhostMechanicsList(round, "_fixed").Count)));
                Assert.That(Vector3.Distance(trigger, anchor), Is.GreaterThan(0));
                yield return null;
                GhostFixtureStartAndPark(round, anchor);
                object boss = GhostMechanicsList(round, "_ghosts")[0];
                // Controlled native+5EC==1 selection state, not a claim that
                // natural Boss AI entered the mirror-retreat state by itself.
                GhostAiStateOf(boss).State = 1;
                GhostMechanicsPose(boss, trigger);
                yield return TitleGhostFrame(round);
                Assert.That((bool)Field(trap, "Busy"), Is.True, "The real owner/D4 collision path enqueues this purchased type.");
                Assert.That((bool)Field(trap, "Started"), Is.False, "Collision scanning is after this callback's object actions.");
                Assert.That(Field(trap, "Context"), Is.SameAs(boss));
                yield return TitleGhostFrame(round);
                Assert.That((bool)Field(trap, "Started"), Is.True, "A later object callback starts the admitted context.");
                GhostScreen(round).Dispose();
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsRealEmptyPowderEffectStillDealsOneAreaAndBusyOilKeepsItsFirstChainDeadline()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 point = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 6, point);
            Vector3 oilPoint = GhostMechanicsFreePoint(round, point);
            var map = (Tilemap)Field(round, "_map");
            oilPoint = ((IEnumerable<Vector2Int>)Field(round, "_free")).Select(tile => map.GetWorldPosition(tile, 0))
                .First(candidate => Vector3.Distance(candidate, point) is > 1f and < 3f &&
                    GhostMechanicsOwners(round).GetOwner(candidate) == byte.MaxValue &&
                    (bool)Call(round, "PlacementAllowed", candidate));
            yield return GhostMechanicsBuy(round, 5, oilPoint);
            object powder = GhostMechanicsList(round, "_traps")[0];
            object oil = GhostMechanicsList(round, "_traps")[1];
            yield return null;
            GhostFixtureStartAndPark(round, point);
            object boss = GhostMechanicsList(round, "_ghosts")[0];
            GhostAiStateOf(boss).State = 1;
            Assert.That((bool)boss.GetType().GetProperty("CanTriggerTrap", Members).GetValue(boss), Is.True);
            GhostMechanicsPose(boss, point);
            yield return TitleGhostFrame(round);
            // Controlled legitimate mode2 request; ordinary contact above must
            // not ignite either source. This is not a natural fire-prop route.
            Assert.That((bool)Field(powder, "Busy"), Is.False);
            Assert.That((bool)Field(oil, "Busy"), Is.False);
            Call(round, "QueueTrap", powder, null, true, 0f);
            yield return TitleGhostFrame(round);
            int handle = (int)Field(powder, "EffectHandle");
            Assert.That(handle, Is.GreaterThan(0));
            Assert.That(GhostMechanicsStage(round).NativeEffectIsAlive(handle), Is.False);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(5000));
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(4960));
            Assert.That((bool)Field(oil, "Busy"), Is.True, "The actual powder prepass enqueues the neighboring real oil.");
            double deadline = (double)Field(oil, "ReadyAt");
            yield return TitleGhostFrame(round, .25f);
            Call(round, "QueueTrap", oil, null, true, .5f);
            Assert.That((double)Field(oil, "ReadyAt"), Is.EqualTo(deadline), "A repeated mode2 request cannot postpone a busy chain.");
            yield return TitleGhostFrame(round, .25f);
            Assert.That((bool)Field(oil, "Active"), Is.False, "The original .5 deadline fires, not a reset .75 deadline.");
            yield return TitleGhostFrame(round);
            int afterOil = (int)Field(round, "_bossHp");
            Assert.That(afterOil, Is.EqualTo(4947));
            yield return TitleGhostFrame(round, 1f);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(afterOil), "Oil has one pending range event, not periodic DOT.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsBothFixedTypesWaitForRealCenterAndScatterThenDamageOnceAndCoolDownAfterCompletion()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 57, 58 })
            {
                GhostHuntRound round = OpenTitleGhost(0);
                yield return ReadyTitleGhost(round);
                object trap = GhostMechanicsList(round, "_fixed").Cast<object>()
                    .First(value => (int)((ScnObjectInfo)Field(value, "Info")).Type == type);
                Vector3 contact = GhostMechanicsFixedPoint(round, trap);
                GhostMechanicsSet(trap, "CompletedAt", (float)((double)Field(round, "_absoluteClock") - 11));
                yield return null;
                GhostFixtureStartAndPark(round, contact);
                GhostMechanicsSet(round, "_position", contact);
                yield return TitleGhostFrame(round);
                Assert.That((bool)Field(trap, "Busy"), Is.True);
                yield return TitleGhostFrame(round);
                var work = ((IList)Field(round, "_fixedWork"))[type - 57];
                int center = (int)Field(work, "Center");
                MiniGameModelStage stage = GhostMechanicsStage(round);
                Assert.That((bool)Field(round, "_fixedControls"), Is.True);
                Assert.That((int)Field(work, "Phase"), Is.Zero);
                Assert.That(stage.NativeEffectIsAlive(center), Is.True);
                for (int frame = 0; frame < 200 && stage.NativeEffectIsAlive(center); frame++)
                    yield return TitleGhostFrame(round, .05f);
                Assert.That(stage.NativeEffectIsAlive(center), Is.False);
                Assert.That((int)Field(work, "Phase"), Is.Zero, "Effect update is after the action's live-handle poll.");
                yield return TitleGhostFrame(round);
                Assert.That((int)Field(work, "Phase"), Is.EqualTo(1), "First completed-center poll only latches transition.");
                Assert.That(((int[])Field(work, "Handles")).All(handle => handle == 0), Is.True);
                yield return TitleGhostFrame(round);
                Assert.That((int)Field(work, "Phase"), Is.EqualTo(2));
                int[] scatter = ((int[])Field(work, "Handles")).ToArray();
                Assert.That(scatter.Length, Is.InRange(5, 10));
                Assert.That(scatter.All(stage.NativeEffectIsAlive), Is.True);
                Assert.That((float)Field(work, "Elapsed"), Is.Zero);
                GhostMechanicsPose(GhostMechanicsList(round, "_ghosts")[0], ((Vector3[])Field(work, "Points"))[0]);
                int before = (int)Field(round, "_bossHp");
                yield return TitleGhostFrame(round, 1f);
                Assert.That((bool)Field(work, "Damaged"), Is.False, "Exactly1s is not strictly greater than1s.");
                yield return TitleGhostFrame(round, .01f);
                Assert.That((bool)Field(work, "Damaged"), Is.True);
                Assert.That((int)Field(round, "_bossHp"), Is.LessThan(before));
                int afterDamage = (int)Field(round, "_bossHp");
                for (int frame = 0; frame < 200 && (bool)Field(trap, "Busy"); frame++)
                    yield return TitleGhostFrame(round, .05f);
                Assert.That((bool)Field(trap, "Busy"), Is.False);
                Assert.That(scatter.Any(stage.NativeEffectIsAlive), Is.False);
                Assert.That((bool)Field(round, "_fixedControls"), Is.False);
                Assert.That(Field(round, "_fixedCamera"), Is.Null);
                Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(afterDamage));
                float completed = (float)Field(trap, "CompletedAt");
                Assert.That(completed, Is.EqualTo((double)Field(round, "_absoluteClock")).Within(.001));
                GhostMechanicsPark(round, contact);
                GhostMechanicsSet(round, "_position", contact);
                yield return TitleGhostFrame(round, 9.5f);
                Assert.That((bool)Field(trap, "Busy"), Is.False);
                yield return TitleGhostFrame(round, .6f);
                Assert.That((bool)Field(trap, "Busy"), Is.True, "Crossing10s since completion permits the next real owner contact.");
                GhostScreen(round).Dispose();
                Assert.That(Get<MiniGameHost>().Current, Is.Null);
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsControlledPendingActionsAndEffectsAdvanceDuringEditingAndResult()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            Vector3 point = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 1, point);
            object trap = GhostMechanicsList(round, "_traps")[0];
            Assert.That(GhostMechanicsList(round, "_ghosts").Count, Is.Zero);
            int effect = GhostMechanicsStage(round).AddNativeEffect(425, point, 7);
            var player = (EffectPlayer)GhostMechanicsEffects(GhostMechanicsStage(round))[effect];
            // Controlled already-pending mode0 chain isolates the world clock;
            // it does not claim editing input can naturally trigger a trap.
            Call(round, "QueueTrap", trap, null, false, 0f);
            yield return TitleGhostFrame(round, .1f);
            Assert.That((bool)Field(round, "_editing"), Is.True);
            Vector3 first = (Vector3)Field(trap, "Position");
            Assert.That(Vector3.Distance(first, point), Is.GreaterThan(.01f));
            Assert.That(player.Time, Is.GreaterThan(0));
            yield return null;
            GhostFixtureStartAndPark(round, point);
            yield return TitleGhostFrame(round);
            Call(round, "Finish", false);
            float time = player.Time;
            yield return TitleGhostFrame(round, .1f);
            Assert.That((bool)Field(round, "_finished"), Is.True);
            Assert.That(Vector3.Distance((Vector3)Field(trap, "Position"), first), Is.GreaterThan(.01f));
            Assert.That(player.Time, Is.GreaterThan(time));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostMechanicsSameScreenBeginInvalidatesOldChainsAndResetReleasesTheFormalHost()
        {
            yield return BootAndEnter();
            using var random = new GhostRecoveryRandomScope();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            MiniGameScreen oldScreen = GhostScreen(round);
            MiniGameModelStage oldStage = GhostMechanicsStage(round);
            Vector3 point = GhostMechanicsFreePoint(round);
            yield return GhostMechanicsBuy(round, 6, point);
            object trap = GhostMechanicsList(round, "_traps")[0];
            Call(round, "QueueTrap", trap, null, true, .5f);
            int oldEffect = oldStage.AddNativeEffect(425, point, 8);
            var oldPlayer = (EffectPlayer)GhostMechanicsEffects(oldStage)[oldEffect];
            float oldTime = oldPlayer.Time;
            Call(round, "Begin", 1);
            Assert.That(GhostScreen(round), Is.SameAs(oldScreen));
            Assert.That(GhostMechanicsList(round, "_traps").Count, Is.Zero);
            // Native level setup drops object actions, not the complete FX
            // manager. A retained425 visual may finish naturally; it cannot
            // become a new-level pending damage/chain event.
            Assert.That(oldStage.NativeEffectIsAlive(oldEffect), Is.True);
            Assert.That(oldPlayer.Time, Is.EqualTo(oldTime));
            Assert.That((bool)Field(round, "_fixedControls"), Is.False);
            Assert.That(Field(round, "_fixedCamera"), Is.Null);
            yield return null;
            GhostFixtureStartAndPark(round, point);
            GhostMechanicsPose(GhostMechanicsList(round, "_ghosts")[0], point);
            yield return TitleGhostFrame(round);
            Assert.That((bool)Field(round, "_editing"), Is.False);
            yield return TitleGhostFrame(round, 1f);
            Assert.That((int)Field(round, "_bossHp"), Is.EqualTo(5000),
                "Run the new level's CG prepass past the old .5 deadline with its Boss at the old impact point.");
            Assert.That(oldPlayer.Time, Is.GreaterThan(oldTime), "The original stage-owned FX tail still receives world updates.");
            Assert.That((bool)Field(round, "_fixedControls"), Is.False);
            Assert.That(Field(round, "_fixedCamera"), Is.Null);
            GameScene oldWorld = Get<SceneManager>().GetCurrentScene();
            Assert.That(oldWorld, Is.Not.Null);
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(oldScreen.IsOpen, Is.False);
            Assert.That(oldStage.NativeEffectIsAlive(oldEffect), Is.False);
            Assert.That(GhostMechanicsEffects(oldStage).Count, Is.Zero, "Reset/Dispose owns complete effect release.");
            Assert.That(((ICollection<Guid>)Field(Get<GameStateManager>(), "_gamePlayStateLockers")).Count, Is.Zero);
            Assert.That(Get<SceneManager>().GetCurrentScene(), Is.Null, "Reset also removes the admitted world.");
            GameScene newWorld = SceneStorageLoad("q01", "n04");
            Assert.That(newWorld, Is.SameAs(Get<SceneManager>().GetCurrentScene()).And.Not.SameAs(oldWorld));
            Assert.That(newWorld.GetActorGameEntity(0).IsNullOrDisposed(), Is.False);
            GhostHuntRound next = OpenTitleGhost(0);
            yield return ReadyTitleGhost(next);
            int health = (int)Field(next, "_bossHp");
            oldScreen.Advance(1000f, default);
            Assert.That(Get<MiniGameHost>().Current, Is.SameAs(GhostScreen(next)));
            Assert.That((int)Field(next, "_bossHp"), Is.EqualTo(health));
            Assert.That(GhostMechanicsEffects(GhostMechanicsStage(next)).Count, Is.Zero);
            Assert.That((bool)Field(next, "_fixedControls"), Is.False);
            AssertQaAudioMuted();
        }
    }
}
#endif
