// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using NUnit.Framework;
    using Pal3.Tests.EditorSupport;
    using ResourceBrowser;
    using UnityEditor;
    using UnityEngine;
    using UnityEngine.TestTools;
    using Object = UnityEngine.Object;

    public sealed class BattleEnemyStatusDisplayTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static BattleStatusSnapshot SnapshotStatus(
            BattleState state,
            int latentRounds = 0,
            int remainingRounds = 4,
            bool permanent = false)
        {
            var status = new BattleStatusSnapshot();
            typeof(BattleStatusSnapshot).GetProperty(nameof(BattleStatusSnapshot.State), Members).SetValue(status, state);
            typeof(BattleStatusSnapshot).GetProperty(nameof(BattleStatusSnapshot.LatentRounds), Members).SetValue(status, latentRounds);
            typeof(BattleStatusSnapshot).GetProperty(nameof(BattleStatusSnapshot.RemainingRounds), Members).SetValue(status, remainingRounds);
            typeof(BattleStatusSnapshot).GetProperty(nameof(BattleStatusSnapshot.Permanent), Members).SetValue(status, permanent);
            return status;
        }

        private static BattleActorSnapshot SnapshotActor(
            string id,
            BattleSide side,
            bool alive,
            bool escaped,
            params BattleStatusSnapshot[] states)
        {
            var actor = new BattleActorSnapshot();
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Id), Members).SetValue(actor, id);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Side), Members).SetValue(actor, side);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.AliveFlag), Members).SetValue(actor, alive);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Escaped), Members).SetValue(actor, escaped);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Hp), Members).SetValue(actor, alive ? 100 : 0);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.MaxHp), Members).SetValue(actor, 100);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.States), Members).SetValue(actor, Array.AsReadOnly(states));
            return actor;
        }

        [TestCase(BattleState.PoisonThunder)]
        [TestCase(BattleState.PoisonWater)]
        [TestCase(BattleState.PoisonFire)]
        [TestCase(BattleState.PoisonEarth)]
        [TestCase(BattleState.PoisonWind)]
        public void PartyPortraitShowsPoisonBeforeFirstDamageAndClearsOnRecovery(BattleState poison)
        {
            Color Tint(params BattleStatusSnapshot[] states) =>
                BattleHudLayout.FaceTint(SnapshotActor("A", BattleSide.Ally, true, false, states));
            Color active = Tint(SnapshotStatus(poison));
            Assert.That(active, Is.Not.EqualTo(Color.white));
            Assert.That(Tint(SnapshotStatus(poison, latentRounds: 2)), Is.EqualTo(active));
            Assert.That(Tint(SnapshotStatus(poison, remainingRounds: 0)), Is.EqualTo(Color.white));
            Assert.That(Tint(), Is.EqualTo(Color.white));
            var dead = SnapshotActor("A", BattleSide.Ally, false, false, SnapshotStatus(poison));
            Assert.That(BattleHudLayout.FaceTint(dead), Is.EqualTo((Color)new Color32(80, 80, 80, 255)));
        }

        [Test]
        public void SelectedEnemyStatusLayoutMatchesOriginalOrderSpacingAndFiltering()
        {
            // Supply states in BattleState enum order (Luck before Speed) plus poisons,
            // latent states, and expired states; layout must emit only active icon states
            // in original cbstagerole.cpp:1575-1723 order (Speed before Luck).
            BattleActorSnapshot enemy = SnapshotActor(
                "E",
                BattleSide.Enemy,
                alive: true,
                escaped: false,
                SnapshotStatus(BattleState.PoisonWind, latentRounds: 3, remainingRounds: 5),
                SnapshotStatus(BattleState.PoisonWater, latentRounds: 0, remainingRounds: 5),
                SnapshotStatus(BattleState.AttackIncrease, latentRounds: 0, remainingRounds: 5),
                SnapshotStatus(BattleState.DefenseDecrease, latentRounds: 0, remainingRounds: 0, permanent: false), // expired
                SnapshotStatus(BattleState.LuckIncrease, latentRounds: 0, remainingRounds: 5),
                SnapshotStatus(BattleState.SpeedDecrease, latentRounds: 0, remainingRounds: 5),
                SnapshotStatus(BattleState.Paralysis, latentRounds: 1, remainingRounds: 4), // latent
                SnapshotStatus(BattleState.Barrier, latentRounds: 0, remainingRounds: 4),
                SnapshotStatus(BattleState.PoisonResist, latentRounds: 0, remainingRounds: short.MaxValue, permanent: true));

            var icons = new List<BattleHudLayout.SelectedStatusIcon>();
            BattleHudLayout.SelectedTargetLayout layout = BattleHudLayout.LayoutSelectedTarget(
                new Vector2(360f, 240f),
                new Vector2(800f, 600f),
                "100/100",
                enemy,
                icons);

            Assert.That(layout.StatusCount, Is.EqualTo(5));
            Assert.That(icons.Select(icon => icon.State).ToArray(), Is.EqualTo(new[]
            {
                BattleState.AttackIncrease,
                BattleState.SpeedDecrease,
                BattleState.LuckIncrease,
                BattleState.Barrier,
                BattleState.PoisonResist,
            }));

            float baseX = layout.HealthBounds.x;
            float baseY = layout.HealthBounds.yMax + BattleHudLayout.SelectedStatusRowGap;
            Assert.That(icons[0].Rect, Is.EqualTo(new Rect(baseX, baseY, 22f, 23f)));
            Assert.That(icons[1].Rect, Is.EqualTo(new Rect(baseX + 24f, baseY, 22f, 23f)));
            Assert.That(icons[2].Rect, Is.EqualTo(new Rect(baseX + 48f, baseY, 22f, 23f)));
            Assert.That(icons[3].Rect, Is.EqualTo(new Rect(baseX + 72f, baseY + 6f, 19f, 17f)));
            Assert.That(icons[4].Rect, Is.EqualTo(new Rect(baseX + 92f, baseY + 6f, 37f, 17f)));
            Assert.That(layout.StatusBounds, Is.EqualTo(new Rect(baseX, baseY, 129f, 23f)));

            // Allies, dead enemies, and escaped enemies must never render selected-target status rows.
            foreach (BattleActorSnapshot hidden in new[]
            {
                SnapshotActor("A", BattleSide.Ally, alive: true, escaped: false, SnapshotStatus(BattleState.Barrier)),
                SnapshotActor("Dead", BattleSide.Enemy, alive: false, escaped: false, SnapshotStatus(BattleState.Barrier)),
                SnapshotActor("Fled", BattleSide.Enemy, alive: true, escaped: true, SnapshotStatus(BattleState.Barrier)),
            })
            {
                BattleHudLayout.SelectedTargetLayout skipped = BattleHudLayout.LayoutSelectedTarget(
                    new Vector2(360f, 240f),
                    new Vector2(800f, 600f),
                    "100/100",
                    hidden,
                    icons);
                Assert.That(skipped.StatusCount, Is.Zero);
                Assert.That(icons, Is.Empty);
            }
        }

        [Test]
        public void GroupHealthMakesRoomForMiddleSlotBetweenIdenticalEnemies()
        {
            var labels = new List<(BattleHudLayout.SelectedTargetLayout Layout, string Text, BattleSlot Slot, int IconStart)>();
            Add(BattleSlot.Fire, 134);
            Add(BattleSlot.Wind, 316);
            Add(BattleSlot.Center, 206);
            BattleHudLayout.ArrangeSelectedHealth(labels, new List<BattleHudLayout.SelectedStatusIcon>(), 800);
            Assert.That(labels.Select(label => label.Slot), Is.EqualTo(new[] { BattleSlot.Fire, BattleSlot.Center, BattleSlot.Wind }));
            Assert.That(labels[0].Layout.HealthBounds.xMax, Is.LessThan(labels[1].Layout.HealthBounds.xMin));
            Assert.That(labels[1].Layout.HealthBounds.xMax, Is.LessThan(labels[2].Layout.HealthBounds.xMin));

            void Add(BattleSlot slot, float x)
            {
                const string text = "260/260";
                var layout = BattleHudLayout.LayoutSelectedTarget(new Vector2(x, 30), new Vector2(800, 600),
                    text, null, null, aboveMarker: true);
                labels.Add((layout, text, slot, 0));
            }
        }

        [Test]
        public void SelectedEnemyStatusLayoutClampsInsideCanvasAtAllFourEdgesAndBossHiddenHp()
        {
            BattleActorSnapshot boss = SnapshotActor(
                "Boss",
                BattleSide.Enemy,
                alive: true,
                escaped: false,
                SnapshotStatus(BattleState.AttackIncrease),
                SnapshotStatus(BattleState.DefenseIncrease),
                SnapshotStatus(BattleState.SpeedIncrease),
                SnapshotStatus(BattleState.Barrier),
                SnapshotStatus(BattleState.PoisonResist, permanent: true));

            var icons = new List<BattleHudLayout.SelectedStatusIcon>();
            foreach (Vector2 canvasSize in new[] { new Vector2(800f, 600f), new Vector2(1066f, 600f), new Vector2(800f, 800f) })
            {
                foreach (Vector2 point in new[]
                {
                    new Vector2(-20f, 5f),
                    new Vector2(canvasSize.x + 25f, 5f),
                    new Vector2(-20f, canvasSize.y + 40f),
                    new Vector2(canvasSize.x - 5f, canvasSize.y - 4f),
                    new Vector2(canvasSize.x - 10f, 240f),
                })
                {
                    BattleHudLayout.SelectedTargetLayout layout = BattleHudLayout.LayoutSelectedTarget(
                        point,
                        canvasSize,
                        "??????/??????",
                        boss,
                        icons);

                    Assert.That(layout.StatusCount, Is.EqualTo(5));
                    Assert.That(layout.HealthBounds.xMin, Is.GreaterThanOrEqualTo(0f));
                    Assert.That(layout.HealthBounds.xMax, Is.LessThanOrEqualTo(canvasSize.x));
                    Assert.That(layout.HealthBounds.yMin, Is.GreaterThanOrEqualTo(0f));
                    Assert.That(layout.HealthBounds.yMax, Is.LessThanOrEqualTo(canvasSize.y));
                    Assert.That(layout.StatusBounds.yMin, Is.GreaterThanOrEqualTo(layout.HealthBounds.yMax));
                    Assert.That(layout.StatusBounds.xMin, Is.GreaterThanOrEqualTo(0f));
                    Assert.That(layout.StatusBounds.xMax, Is.LessThanOrEqualTo(canvasSize.x));
                    Assert.That(layout.StatusBounds.yMax, Is.LessThanOrEqualTo(canvasSize.y));
                    foreach (BattleHudLayout.SelectedStatusIcon icon in icons)
                    {
                        Assert.That(icon.Rect.xMin, Is.GreaterThanOrEqualTo(0f));
                        Assert.That(icon.Rect.xMax, Is.LessThanOrEqualTo(canvasSize.x));
                        Assert.That(icon.Rect.yMin, Is.GreaterThanOrEqualTo(layout.HealthBounds.yMax));
                        Assert.That(icon.Rect.yMax, Is.LessThanOrEqualTo(canvasSize.y));
                    }
                }
            }
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void EnemyBarrierLifecycleShowsIconWhileActiveRejectsMagicAndHidesOnExpiryOrDeath(string variant)
        {
            BattleSession session = BattleHudTests.Session(variant, gaugeRate: BattleSession.FullGauge, configure: scenario =>
            {
                BattleParticipant first = scenario.Participants.Single(actor => actor.InstanceId == "E");
                first.Statuses.Add(new BattleStatus { Id = (int)BattleState.Barrier, Rounds = 2 });
                first.Statuses.Add(new BattleStatus { Id = (int)BattleState.PoisonWind, Rounds = 5 });

                BattleParticipant second = scenario.Participants.Single(actor => actor.InstanceId == "E2");
                second.Vitals[0] = 1;
                second.Statuses.Add(new BattleStatus { Id = (int)BattleState.AttackIncrease, Rounds = 5 });
            });

            var icons = new List<BattleHudLayout.SelectedStatusIcon>();
            BattleActorSnapshot barrierEnemy = session.Actors.Single(actor => actor.Id == "E");
            BattleHudLayout.LayoutSelectedTarget(new Vector2(320f, 240f), new Vector2(800f, 600f), "100/100", barrierEnemy, icons);
            Assert.That(icons.Select(icon => icon.State).ToArray(), Is.EqualTo(new[] { BattleState.Barrier }),
                "Active Barrier must appear while latent PoisonWind produces no status icon.");

            // Barrier magic immunity algorithm remains unchanged: magic spell 301 must still be rejected.
            Assert.That(session.Submit(new BattleCommand("A", BattleAction.Skill, "E", 301)), Is.True);
            for (int tick = 0; tick < 60 && !session.Events.Any(e => e.Kind == BattleEventKind.Miss && e.Target == "E"); tick++)
            {
                if (session.WaitingActor is { } waiting && waiting != "A")
                    session.Submit(waiting, BattleAction.Defend);
                session.Step();
            }

            Assert.That(session.Events.Any(e =>
                e.Kind == BattleEventKind.Miss &&
                e.Target == "E" &&
                e.Detail == "界 rejects all magic effects"), Is.True,
                "Barrier must continue to reject magic without altering the immunity algorithm.");

            // Advance enemy rounds until Barrier expires naturally.
            for (int tick = 0; tick < 400 && session.Actors.Single(actor => actor.Id == "E").States.Any(s => s.State == BattleState.Barrier); tick++)
            {
                if (session.WaitingActor is { } waiting)
                    session.Submit(waiting, BattleAction.Defend);
                session.Step();
            }

            barrierEnemy = session.Actors.Single(actor => actor.Id == "E");
            Assert.That(barrierEnemy.States.Any(s => s.State == BattleState.Barrier), Is.False, "Barrier must expire after its duration.");
            BattleHudLayout.LayoutSelectedTarget(new Vector2(320f, 240f), new Vector2(800f, 600f), "100/100", barrierEnemy, icons);
            Assert.That(icons, Is.Empty, "Expired Barrier must no longer appear.");

            // Kill E2 and verify its active status icon disappears on death.
            for (int tick = 0; tick < 200 && session.WaitingActor != "A"; tick++)
            {
                if (session.WaitingActor is { } waiting)
                    session.Submit(waiting, BattleAction.Defend);
                session.Step();
            }

            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            Assert.That(session.Submit("A", BattleAction.Attack, "E2"), Is.True);
            for (int tick = 0; tick < 120 && session.Actors.Single(actor => actor.Id == "E2").Alive; tick++)
            {
                if (session.WaitingActor is { } waiting)
                    session.Submit(waiting, BattleAction.Defend);
                session.Step();
            }

            BattleActorSnapshot deadEnemy = session.Actors.Single(actor => actor.Id == "E2");
            Assert.That(deadEnemy.Alive, Is.False);
            BattleHudLayout.LayoutSelectedTarget(new Vector2(320f, 240f), new Vector2(800f, 600f), "0/100", deadEnemy, icons);
            Assert.That(icons, Is.Empty, "Dead enemies must not display persistent status icons.");
        }

        [Test]
        public void SelectedHealthLayoutTracksPointerBobAndPreservesBossConcealment()
        {
            Assert.That(BattleHudLayout.SelectedHealthFontSize, Is.EqualTo(20));
            Assert.That(BattleHudLayout.SelectedHealthHeight, Is.GreaterThanOrEqualTo(24f));

            BattleActorSnapshot ally = SnapshotActor("A", BattleSide.Ally, alive: true, escaped: false);
            BattleActorSnapshot enemy = SnapshotActor(
                "E",
                BattleSide.Enemy,
                alive: true,
                escaped: false,
                SnapshotStatus(BattleState.AttackIncrease),
                SnapshotStatus(BattleState.Barrier));
            BattleActorSnapshot boss = SnapshotActor(
                "B",
                BattleSide.Enemy,
                alive: true,
                escaped: false,
                SnapshotStatus(BattleState.Barrier));

            var canvas = new Vector2(800f, 600f);
            var pointHigh = new Vector2(360f, 180f);
            var pointLow = new Vector2(360f, 192f);
            var iconsHigh = new List<BattleHudLayout.SelectedStatusIcon>();
            var iconsLow = new List<BattleHudLayout.SelectedStatusIcon>();

            BattleHudLayout.SelectedTargetLayout allyHigh = BattleHudLayout.LayoutSelectedTarget(pointHigh, canvas, "100/100", ally, iconsHigh);
            BattleHudLayout.SelectedTargetLayout allyLow = BattleHudLayout.LayoutSelectedTarget(pointLow, canvas, "100/100", ally, iconsLow);
            Assert.That(allyHigh.StatusCount, Is.Zero);
            // Native PAL3 gbunicodefont PrintString uses the projected pointer point as the
            // lower-left origin: glyphs extend RIGHT and UP from pointHigh rather than centering on it.
            Assert.That(allyHigh.HealthBounds.xMin, Is.EqualTo(pointHigh.x).Within(0.001f));
            Assert.That(allyHigh.HealthBounds.center.x, Is.GreaterThan(pointHigh.x));
            Assert.That(allyHigh.HealthBounds.yMax, Is.EqualTo(pointHigh.y).Within(0.001f));
            Assert.That(allyLow.HealthBounds.yMax, Is.EqualTo(pointLow.y).Within(0.001f));
            Assert.That(allyLow.HealthBounds.y - allyHigh.HealthBounds.y, Is.EqualTo(12f).Within(0.001f));

            BattleHudLayout.SelectedTargetLayout enemyHigh = BattleHudLayout.LayoutSelectedTarget(pointHigh, canvas, "100/100", enemy, iconsHigh);
            BattleHudLayout.SelectedTargetLayout enemyLow = BattleHudLayout.LayoutSelectedTarget(pointLow, canvas, "100/100", enemy, iconsLow);
            Assert.That(enemyHigh.StatusCount, Is.EqualTo(2));
            Assert.That(enemyHigh.HealthBounds.xMin, Is.EqualTo(pointHigh.x).Within(0.001f));
            Assert.That(enemyHigh.HealthBounds.yMax, Is.EqualTo(pointHigh.y).Within(0.001f));
            Assert.That(enemyLow.HealthBounds.y - enemyHigh.HealthBounds.y, Is.EqualTo(12f).Within(0.001f));
            Assert.That(enemyLow.StatusBounds.y - enemyHigh.StatusBounds.y, Is.EqualTo(12f).Within(0.001f));
            Assert.That(enemyHigh.StatusBounds.xMin, Is.EqualTo(pointHigh.x).Within(0.001f));
            Assert.That(enemyHigh.StatusBounds.yMin, Is.EqualTo(pointHigh.y + BattleHudLayout.SelectedStatusRowGap).Within(0.001f));

            // Boss concealment thresholds remain unchanged: hidden above 1/4 MaxHp, revealed at/below 1/4 MaxHp,
            // and always concealed when mustFailBoss is active.
            Assert.That(BattleHudView.HealthText(boss, boss: true), Is.EqualTo("???/???"));
            Assert.That(BattleHudView.HealthText(boss, boss: false), Is.EqualTo("100/100"));
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Hp), Members).SetValue(boss, 25);
            Assert.That(BattleHudView.HealthText(boss, boss: true), Is.EqualTo("25/100"));
            Assert.That(BattleHudView.HealthText(boss, boss: true, mustFailBoss: true), Is.EqualTo("???/???"));
        }

        [TestCase(99, 99, "???/???")]
        [TestCase(999, 999, "???/???")]
        [TestCase(1000, 999, "????/????")]
        [TestCase(9999, 9999, "????/????")]
        [TestCase(10000, 9999, "?????/?????")]
        [TestCase(99999, 99999, "?????/?????")]
        [TestCase(100000, 99999, "??????/??????")]
        public void ConcealedHealthKeepsFullHealthWidthOnBothSides(int maximum, int current, string expected)
        {
            BattleActorSnapshot enemy = SnapshotActor("E", BattleSide.Enemy, alive: true, escaped: false);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.MaxHp), Members).SetValue(enemy, maximum);
            typeof(BattleActorSnapshot).GetProperty(nameof(BattleActorSnapshot.Hp), Members).SetValue(enemy, current);
            Assert.That(BattleHudView.HealthText(enemy, boss: true), Is.EqualTo(expected));
            Assert.That(BattleHudView.HealthText(enemy, boss: false, mustFailBoss: true), Is.EqualTo(expected));
            Assert.That(BattleHudView.HealthText(enemy, boss: false), Is.EqualTo($"{current}/{maximum}"));
        }

        private static string ExpectedHiddenHealth(int maximum)
        {
            string mask = new('?', Math.Clamp(maximum.ToString().Length, 3, 6));
            return $"{mask}/{mask}";
        }

        private static string RequireLocalDataRoot()
        {
            string configured = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            string root = configured ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root) && configured == null)
                Assert.Ignore("Original local data unavailable.");
            return root;
        }

        private static void StartLocalEnemyStatusBattle(
            BattleEditorSession editor,
            out BattleParticipant ally,
            out BattleParticipant firstEnemy,
            out BattleParticipant bossEnemy)
        {
            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                Music = "NONE",
            };
            ally = editor.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water);
            scenario.Participants.Add(ally);

            int normalEnemyId = editor.Data.Database.CombatActorInfos.Values
                .Where(info => !string.IsNullOrEmpty(info.ModelId) &&
                    !info.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase) &&
                    BattleAnimationCatalog.IsBasicEnemy(editor.Data, (int)info.Id))
                .Select(info => (int)info.Id)
                .OrderBy(id => id)
                .First();
            int bossEnemyId = editor.Data.Database.CombatActorInfos.Values
                .Where(info => !string.IsNullOrEmpty(info.ModelId) &&
                    info.ModelId.StartsWith("b", StringComparison.OrdinalIgnoreCase) &&
                    BattleAnimationCatalog.IsBasicEnemy(editor.Data, (int)info.Id))
                .Select(info => (int)info.Id)
                .OrderBy(id => id)
                .First();

            firstEnemy = editor.Data.CreateParticipant(normalEnemyId, BattleSide.Enemy, BattleSlot.Water);
            firstEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.AttackIncrease, Rounds = 5 });
            firstEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.SpeedIncrease, Rounds = 5 });
            firstEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.Barrier, Rounds = 4 });

            bossEnemy = editor.Data.CreateParticipant(bossEnemyId, BattleSide.Enemy, BattleSlot.Fire);
            bossEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.Barrier, Rounds = 4 });
            bossEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.PoisonResist, Rounds = short.MaxValue });

            scenario.Participants.Add(firstEnemy);
            scenario.Participants.Add(bossEnemy);
            editor.StartBattle(scenario);
            editor.Preview.Audio.Muted = editor.Preview.Effects.Muted = true;

            Vector3 center = editor.Battle.Actors
                .Select(actor => BattleAnimationCatalog.UnityPosition(actor.Position))
                .Aggregate(Vector3.zero, (sum, value) => sum + value) / editor.Battle.Actors.Count;
            editor.Preview.View.SetCamera(center + new Vector3(10f, 10f, -15f), center + Vector3.up, 50f);
        }

        private static Color32[] ReadRenderTargetPixels(RenderTexture buffer, out int width, out int height)
        {
            Assert.That(buffer, Is.Not.Null);
            width = buffer.width;
            height = buffer.height;
            var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }

        private static void CaptureOptInAfterFrame(RenderTexture buffer, Rect area, Vector2 canvasSize, string suffix)
        {
            string folder = Environment.GetEnvironmentVariable("PAL3_BATTLE_QA_ROOT");
            if (string.IsNullOrWhiteSpace(folder))
                folder = Environment.GetEnvironmentVariable("PAL3_TEST_ARTIFACTS");
            if (string.IsNullOrWhiteSpace(folder))
                return;

            Assert.That(buffer, Is.Not.Null, "Capture the actual GPU-rendered battle preview and HUD.");
            Directory.CreateDirectory(folder);
            Vector2 scale = new(buffer.width / canvasSize.x, buffer.height / canvasSize.y);
            int readX = Mathf.Clamp(Mathf.RoundToInt(area.x * scale.x), 0, Math.Max(0, buffer.width - 1));
            int readWidth = Mathf.Clamp(Mathf.RoundToInt(area.width * scale.x), 1, buffer.width - readX);
            int readHeight = Mathf.Clamp(Mathf.RoundToInt(area.height * scale.y), 1, buffer.height);
            int readY = Mathf.Clamp(buffer.height - Mathf.RoundToInt(area.yMax * scale.y), 0, buffer.height - readHeight);

            var image = new Texture2D(readWidth, readHeight, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = buffer;
                image.ReadPixels(new Rect(readX, readY, readWidth, readHeight), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(folder, $"{BattleData.Variant}-F22-{suffix}.png"), image.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(image);
            }
        }

        [Test, Category("LocalGameData"), Category("OffscreenGraphics")]
        public void SelectedEnemyStatusIconsRenderRealSpritesAcrossTargetsScalingTouchAndCacheResources()
        {
            string root = RequireLocalDataRoot();

            using var editor = new BattleEditorSession();
            editor.Load(root, 936);

            // Verify all 19 native specstate textures resolve and borrow cached Texture2D instances.
            using (var cacheProbe = new ResourceModelPreview(editor.Data.Resources, false))
            {
                foreach (BattleState state in BattleHudLayout.SelectedEnemyStatusOrder)
                {
                    string spritePath = BattleHudView.StateSpritePath(state);
                    Assert.That(spritePath, Is.Not.Null, state.ToString());
                    Assert.That(BattleHudLayout.StatusRect(state).HasValue, Is.True, state.ToString());
                    string originalPath = "basedata.cpk\\ui\\combat\\" + spritePath.Replace('/', '\\') + ".tga";
                    Assert.That(editor.Data.Resources.Find(originalPath), Is.Not.Null, originalPath);
                    Texture2D first = cacheProbe.GetTexture(originalPath);
                    Assert.That(first, Is.Not.SameAs(Texture2D.whiteTexture), originalPath);
                    Assert.That(cacheProbe.GetTexture(originalPath), Is.SameAs(first), originalPath);
                }
            }

            StartLocalEnemyStatusBattle(editor, out _, out BattleParticipant firstEnemy, out BattleParticipant bossEnemy);

            var hud = new BattleHudView();
            var canvasSize = new Vector2(1200f, 760f);
            Rect area = new(30f, 40f, 800f, 600f);
            const double presentationSeconds = 0.25;
            bool touch = false;
            bool restored = false;
            int repaints = 0;

            using var gui = new OffscreenGui(() =>
            {
                editor.Preview.View.SetViewportContext(area);
                hud.PreparePointers(editor.Battle, editor.Data, editor.Preview, presentationSeconds);
                EditorGUI.DrawRect(area, Color.black);
                Matrix4x4 matrix = GUI.matrix;
                Color color = GUI.color;
                hud.Draw(editor.Battle, editor.Data, editor.Preview, area, () => { }, _ => { },
                    interaction: new BattleHudInteractionProfile(touch));
                restored = GUI.matrix == matrix && GUI.color == color;
                if (Event.current.type == EventType.Repaint)
                    repaints++;
            });

            void Paint()
            {
                int before = repaints;
                gui.Paint(canvasSize);
                Assert.That(repaints, Is.GreaterThan(before));
                Assert.That(restored, Is.True, "Enemy status rendering must restore GUI.matrix and GUI.color.");
            }

            int CountLitPixels(Rect canvasRect)
            {
                Color32[] pixels = ReadRenderTargetPixels(gui.RenderTarget, out int width, out int height);
                var viewport = new BattleHudViewport(area, default);
                Vector2 topLeft = viewport.ToViewport(canvasRect.position);
                Vector2 size = canvasRect.size * viewport.Scale;
                Vector2 scale = new(width / canvasSize.x, height / canvasSize.y);
                int minX = Mathf.Max(0, Mathf.FloorToInt(topLeft.x * scale.x));
                int maxX = Mathf.Min(width, Mathf.CeilToInt((topLeft.x + size.x) * scale.x));
                int minY = Mathf.Max(0, Mathf.FloorToInt(topLeft.y * scale.y));
                int maxY = Mathf.Min(height, Mathf.CeilToInt((topLeft.y + size.y) * scale.y));

                int lit = 0;
                for (int y = minY; y < maxY; y++)
                {
                    int row = (height - 1 - y) * width;
                    for (int x = minX; x < maxX; x++)
                    {
                        Color32 pixel = pixels[row + x];
                        if (pixel.r + pixel.g + pixel.b > 45)
                            lit++;
                    }
                }

                return lit;
            }

            BattleHudLayout.SelectedTargetLayout ExpectedLayout(string actorId, List<BattleHudLayout.SelectedStatusIcon> icons)
            {
                var viewport = new BattleHudViewport(area, default);
                BattleActorSnapshot snapshot = editor.Battle.Actors.Single(actor => actor.Id == actorId);
                Assert.That(hud.TrySelectedHealthAnchor(editor.Battle, editor.Preview, area, actorId, out Vector2 screen), Is.True, actorId);
                bool isBoss = editor.Battle.Definitions.Actors[actorId].Boss;
                string health = BattleHudView.HealthText(snapshot, isBoss, editor.Battle.ConcealsHealth(actorId));
                Vector2? measured = BattleHudView.TryGetMeasuredSelectedHealthSize(health, out Vector2 cachedSize) ? cachedSize : null;
                return BattleHudLayout.LayoutSelectedTarget(viewport.ToCanvas(screen), viewport.CanvasSize, health, snapshot, icons, measured);
            }

            var layoutIcons = new List<BattleHudLayout.SelectedStatusIcon>();

            // 1. Single-target normal enemy renders status icons; resource textures and LabelStyle stay cached.
            hud.TakeNavigationInput(editor.Battle);
            Assert.That(hud.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            Assert.That(hud.Presenter.HoverTarget(firstEnemy.InstanceId), Is.True);
            Paint();

            BattleHudLayout.SelectedTargetLayout firstLayout = ExpectedLayout(firstEnemy.InstanceId, layoutIcons);
            Assert.That(firstLayout.StatusCount, Is.GreaterThanOrEqualTo(3));
            Assert.That(layoutIcons.Select(icon => icon.State), Has.Member(BattleState.AttackIncrease)
                .And.Member(BattleState.SpeedIncrease)
                .And.Member(BattleState.Barrier));
            Assert.That(CountLitPixels(firstLayout.StatusBounds), Is.GreaterThan(40),
                "Selected enemy must paint real native specstate sprites below its HP text.");

            var spriteCache = (Dictionary<string, Texture2D>)typeof(BattleHudView).GetField("_spriteTextures", Members).GetValue(hud);
            Texture2D cachedBound = spriteCache["state/specstate/bound"];
            GUIStyle cachedStyle = BattleHudView.SelectedHealthStyle();
            Assert.That(cachedStyle.font, Is.SameAs(BattleGui.GameFont));
            Assert.That(cachedStyle.fontSize, Is.EqualTo(BattleHudLayout.SelectedHealthFontSize));
            Assert.That(cachedStyle.alignment, Is.EqualTo(TextAnchor.LowerLeft));
            Assert.That(cachedStyle.padding.left, Is.Zero);
            Assert.That(cachedStyle.padding.bottom, Is.Zero);
            Assert.That(cachedStyle.normal.textColor, Is.EqualTo(Color.white));
            Assert.That(cachedStyle.normal.background, Is.Null);
            Paint();
            Assert.That(spriteCache["state/specstate/bound"], Is.SameAs(cachedBound),
                "Specstate textures must be cached and reused across frames.");
            Assert.That(BattleHudView.SelectedHealthStyle(), Is.SameAs(cachedStyle),
                "Selected health GUIStyle must be cached and reused across frames.");

            // 2. Switching target to Boss with hidden HP shows Boss status icons and clears previous enemy's icons.
            BattleActorSnapshot boss = editor.Battle.Actors.Single(actor => actor.Id == bossEnemy.InstanceId);
            Assert.That(BattleHudView.HealthText(boss, boss: true), Is.EqualTo(ExpectedHiddenHealth(boss.MaxHp)));
            Assert.That(hud.Presenter.HoverTarget(bossEnemy.InstanceId), Is.True);
            Paint();
            BattleHudLayout.SelectedTargetLayout bossLayout = ExpectedLayout(bossEnemy.InstanceId, layoutIcons);
            Assert.That(bossLayout.StatusCount, Is.GreaterThanOrEqualTo(2));
            Assert.That(layoutIcons.Select(icon => icon.State), Has.Member(BattleState.Barrier)
                .And.Member(BattleState.PoisonResist));
            Assert.That(CountLitPixels(bossLayout.StatusBounds), Is.GreaterThan(40),
                "Selected Boss with hidden HP must still paint its persistent status icons.");
            if (!firstLayout.StatusBounds.Overlaps(bossLayout.StatusBounds) &&
                !firstLayout.StatusBounds.Overlaps(bossLayout.HealthBounds))
            {
                Assert.That(CountLitPixels(firstLayout.StatusBounds), Is.Zero,
                    "Switching targets must clear the previously selected enemy's status icons.");
            }

            // 3. Multi-target OpponentAll spell renders status icons for both enemies simultaneously.
            hud.Presenter.Back();
            hud.Presenter.Open(BattleHudPage.Magic);
            int aoeSkill = editor.Battle.Definitions.Skills.Values
                .Where(ability => ability.IsMagic && ability.Range == BattleTargetRange.OpponentAll &&
                    hud.Presenter.Reason(BattleAction.Skill, ability.Id) == null)
                .Select(ability => ability.Id)
                .First();
            Assert.That(hud.Presenter.ChooseAbility(aoeSkill), Is.True);
            Paint();
            Assert.That(hud.VisiblePointerActors(editor.Battle), Is.EquivalentTo(new[] { firstEnemy.InstanceId, bossEnemy.InstanceId }));
            // Group placement uses the stable pointer peak and can move both status rows.
            var labels = (List<(BattleHudLayout.SelectedTargetLayout Layout, string Text, BattleSlot Slot, int IconStart)>)
                typeof(BattleHudView).GetField("_healthLabels", Members).GetValue(hud);
            AssertGroupLabels();

            void AssertGroupLabels()
            {
                var normal = labels.Single(label => label.Slot == firstEnemy.Slot).Layout;
                var boss = labels.Single(label => label.Slot == bossEnemy.Slot).Layout;
                Assert.That(normal.HealthBounds.Overlaps(boss.HealthBounds), Is.False);
                Assert.That(CountLitPixels(normal.StatusBounds), Is.GreaterThan(20));
                Assert.That(CountLitPixels(boss.StatusBounds), Is.GreaterThan(20));
            }

            // 4. Scaling + touch mode render cleanly and never register hit controls or block target input.
            foreach (Rect scaledArea in new[] { new Rect(30f, 40f, 1050f, 450f), new Rect(30f, 40f, 700f, 700f) })
            {
                area = scaledArea;
                touch = true;
                Paint();
                var hitControls = (List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", Members).GetValue(hud);
                Assert.That(hitControls.Any(control => control.Id.StartsWith("status:", StringComparison.Ordinal)), Is.False);
                AssertGroupLabels();
            }

            // Touch tap on an enemy target still submits cleanly without interference from status icons.
            hud.Presenter.Back();
            hud.Presenter.Back();
            Assert.That(hud.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            area = new Rect(30f, 40f, 800f, 600f);
            touch = true;
            Paint();
            Assert.That(editor.Preview.TryActorSelectionPoint(firstEnemy.InstanceId, area, out Vector2 tapPoint), Is.True);
            string expectedTapTarget = editor.Preview.PickActor(tapPoint, area, editor.Battle.Actors.Select(actor => actor.Id)) ?? firstEnemy.InstanceId;
            int beforeInputs = editor.Battle.Inputs.Count;
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerDown, 5, tapPoint), Is.True);
            Assert.That(hud.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { expectedTapTarget }));
            Paint();
            Assert.That(CountLitPixels(ExpectedLayout(expectedTapTarget, layoutIcons).StatusBounds), Is.GreaterThan(40));
            Assert.That(hud.SendPointer(BattleHudIntentKind.PointerUp, 5, tapPoint), Is.True);
            Assert.That(editor.Battle.Inputs.Count, Is.EqualTo(beforeInputs + 1));
            Assert.That(editor.Battle.Inputs.Last().Target, Is.EqualTo(expectedTapTarget));

            hud.Release();
            LogAssert.NoUnexpectedReceived();
        }

        [Test, Category("LocalGameData"), Category("OffscreenGraphics")]
        public void SelectedHealthFloatsAboveHeadWithNativePointerWithoutBackgroundAndCapturesAfterFrames()
        {
            string root = RequireLocalDataRoot();

            using var editor = new BattleEditorSession();
            editor.Load(root, 936);
            StartLocalEnemyStatusBattle(editor, out BattleParticipant ally, out BattleParticipant firstEnemy, out BattleParticipant bossEnemy);
            editor.Preview.View.LimitToDisplayRefreshRate = false;

            var hud = new BattleHudView();
            var canvasSize = new Vector2(1320f, 760f);
            Rect area = new(20f, 20f, 800f, 600f);
            var oracleBackground = new Color(0.25f, 0.55f, 0.35f, 1f);
            var oracleBgByte = new Color32(
                (byte)Mathf.RoundToInt(oracleBackground.r * 255f),
                (byte)Mathf.RoundToInt(oracleBackground.g * 255f),
                (byte)Mathf.RoundToInt(oracleBackground.b * 255f),
                255);
            double clock = 0.25;
            bool preparePointers = true;
            bool drawWorld = false;
            bool restored = false;
            int repaints = 0;

            using var gui = new OffscreenGui(() =>
            {
                editor.Preview.View.SetViewportContext(area);
                if (Event.current.type != EventType.Repaint)
                    hud.Draw(editor.Battle, editor.Data, editor.Preview, area, () => { }, _ => { });
                if (preparePointers)
                    hud.PreparePointers(editor.Battle, editor.Data, editor.Preview, clock);
                if (drawWorld)
                    editor.Preview.View.Draw(area);
                else
                    EditorGUI.DrawRect(area, oracleBackground);
                if (Event.current.type == EventType.Repaint)
                {
                    Matrix4x4 matrix = GUI.matrix;
                    Color color = GUI.color;
                    hud.Draw(editor.Battle, editor.Data, editor.Preview, area, () => { }, _ => { });
                    restored = GUI.matrix == matrix && GUI.color == color;
                    repaints++;
                }
            });

            void Paint()
            {
                int before = repaints;
                gui.Paint(canvasSize);
                Assert.That(repaints, Is.GreaterThan(before));
                Assert.That(restored, Is.True);
            }

            void FocusHead(string actorId, double timeSeconds)
            {
                // Keep the selected head clear of static command/cards while measuring
                // glyph motion; edge clamping is covered independently by the layout test.
                Assert.That(editor.Preview.TryHudPointerPose(editor.Battle, actorId, out Vector3 head, out _, timeSeconds), Is.True, actorId);
                editor.Preview.View.SetCamera(head + new Vector3(7f, 5f, -12f), head - Vector3.up * .6f, 50f);
            }

            (int Total, int UnchangedBg, int WhiteGlyphs, int Darkened, int MinWhiteX, float WhiteCentroidX, float WhiteCentroidY) InspectHealthRectOnOracle(Rect canvasRect)
            {
                Color32[] pixels = ReadRenderTargetPixels(gui.RenderTarget, out int width, out int height);
                var viewport = new BattleHudViewport(area, default);
                Vector2 topLeft = viewport.ToViewport(canvasRect.position);
                Vector2 size = canvasRect.size * viewport.Scale;
                Vector2 scale = new(width / canvasSize.x, height / canvasSize.y);
                int minX = Mathf.Max(0, Mathf.FloorToInt(topLeft.x * scale.x));
                int maxX = Mathf.Min(width, Mathf.CeilToInt((topLeft.x + size.x) * scale.x));
                int minY = Mathf.Max(0, Mathf.FloorToInt(topLeft.y * scale.y));
                int maxY = Mathf.Min(height, Mathf.CeilToInt((topLeft.y + size.y) * scale.y));

                int total = 0;
                int unchanged = 0;
                int white = 0;
                int darkened = 0;
                int minWhiteX = int.MaxValue;
                double whiteX = 0;
                double whiteY = 0;
                for (int y = minY; y < maxY; y++)
                {
                    int row = (height - 1 - y) * width;
                    for (int x = minX; x < maxX; x++)
                    {
                        Color32 pixel = pixels[row + x];
                        total++;
                        if (Math.Abs(pixel.r - oracleBgByte.r) <= 4 &&
                            Math.Abs(pixel.g - oracleBgByte.g) <= 4 &&
                            Math.Abs(pixel.b - oracleBgByte.b) <= 4)
                        {
                            unchanged++;
                        }
                        else if (pixel.r >= 170 && pixel.g >= 195 && pixel.b >= 175)
                        {
                            white++;
                            if (x < minWhiteX)
                                minWhiteX = x;
                            whiteX += x;
                            whiteY += y;
                        }
                        else if (pixel.r < oracleBgByte.r - 12 ||
                            pixel.g < oracleBgByte.g - 12 ||
                            pixel.b < oracleBgByte.b - 12)
                        {
                            darkened++;
                        }
                    }
                }

                return (total, unchanged, white, darkened, minWhiteX,
                    white > 0 ? (float)(whiteX / white) : -1f,
                    white > 0 ? (float)(whiteY / white) : -1f);
            }

            int CountNonOraclePixels(Rect canvasRect)
            {
                Color32[] pixels = ReadRenderTargetPixels(gui.RenderTarget, out int width, out int height);
                var viewport = new BattleHudViewport(area, default);
                Vector2 topLeft = viewport.ToViewport(canvasRect.position);
                Vector2 size = canvasRect.size * viewport.Scale;
                Vector2 scale = new(width / canvasSize.x, height / canvasSize.y);
                int minX = Mathf.Max(0, Mathf.FloorToInt(topLeft.x * scale.x));
                int maxX = Mathf.Min(width, Mathf.CeilToInt((topLeft.x + size.x) * scale.x));
                int minY = Mathf.Max(0, Mathf.FloorToInt(topLeft.y * scale.y));
                int maxY = Mathf.Min(height, Mathf.CeilToInt((topLeft.y + size.y) * scale.y));

                int changed = 0;
                for (int y = minY; y < maxY; y++)
                {
                    int row = (height - 1 - y) * width;
                    for (int x = minX; x < maxX; x++)
                    {
                        Color32 pixel = pixels[row + x];
                        if (Math.Abs(pixel.r - oracleBgByte.r) +
                            Math.Abs(pixel.g - oracleBgByte.g) +
                            Math.Abs(pixel.b - oracleBgByte.b) > 24)
                        {
                            changed++;
                        }
                    }
                }

                return changed;
            }

            double AssertHeadLockedAtTwoTimes(string actorId, bool expectBossConcealed, int minExpectedStatuses)
            {
                BattleActorSnapshot snapshot = editor.Battle.Actors.Single(actor => actor.Id == actorId);
                double tHigh = (Math.PI * 6.5 - snapshot.NativeIndex) / 10.0;
                double tLow = (Math.PI * 7.5 - snapshot.NativeIndex) / 10.0;

                FocusHead(actorId, tHigh);

                drawWorld = false;
                preparePointers = true;
                clock = tHigh;
                Paint();

                GUIStyle style = BattleHudView.SelectedHealthStyle();
                Assert.That(style.fontSize, Is.EqualTo(BattleHudLayout.SelectedHealthFontSize));
                Assert.That(style.alignment, Is.EqualTo(TextAnchor.LowerLeft));
                Assert.That(style.padding.left, Is.Zero);
                Assert.That(style.padding.right, Is.Zero);
                Assert.That(style.padding.top, Is.Zero);
                Assert.That(style.padding.bottom, Is.Zero);
                Assert.That(style.normal.textColor, Is.EqualTo(Color.white));
                Assert.That(style.normal.background, Is.Null);
                Assert.That(hud.TryGetPreparedPointerSeconds(editor.Battle, editor.Preview, out double preparedHigh), Is.True);
                Assert.That(preparedHigh, Is.EqualTo(tHigh).Within(1e-6));

                Assert.That(hud.TryGetPreparedPointerWorldPosition(actorId, out Vector3 pointerPosHigh), Is.True, actorId);
                Assert.That(editor.Preview.TryHudPointerPose(editor.Battle, actorId, out Vector3 expectedPoseHigh, out _, tHigh), Is.True, actorId);
                Assert.That(Vector3.Distance(pointerPosHigh, expectedPoseHigh), Is.LessThan(0.0001f));
                Assert.That(editor.Preview.View.Project(pointerPosHigh, area, out Vector2 projectedPointerHigh), Is.True);
                Assert.That(hud.TrySelectedHealthAnchor(editor.Battle, editor.Preview, area, actorId, out Vector2 anchorHigh), Is.True);
                Assert.That(Vector2.Distance(anchorHigh, projectedPointerHigh), Is.LessThan(0.01f),
                    "HP anchor must project from the exact prepared native head-pointer pose.");
                Assert.That(editor.Preview.TryActorSelectionPoint(actorId, area, out Vector2 centerPoint), Is.True);
                Assert.That(anchorHigh.y, Is.LessThan(centerPoint.y),
                    "Head-projected HP anchor must float above the actor center.");

                bool isBoss = editor.Battle.Definitions.Actors[actorId].Boss;
                string healthText = BattleHudView.HealthText(snapshot, isBoss, editor.Battle.ConcealsHealth(actorId));
                Assert.That(healthText, Is.EqualTo(expectBossConcealed ? ExpectedHiddenHealth(snapshot.MaxHp) : $"{snapshot.Hp}/{snapshot.MaxHp}"));
                Assert.That(BattleHudView.TryGetMeasuredSelectedHealthSize(healthText, out Vector2 measuredSize), Is.True);

                var viewport = new BattleHudViewport(area, default);
                Vector2 anchorCanvasHigh = viewport.ToCanvas(anchorHigh);
                var iconsHigh = new List<BattleHudLayout.SelectedStatusIcon>();
                BattleHudLayout.SelectedTargetLayout layoutHigh = BattleHudLayout.LayoutSelectedTarget(
                    anchorCanvasHigh, viewport.CanvasSize, healthText, snapshot, iconsHigh, measuredSize);
                Assert.That(layoutHigh.StatusCount, Is.GreaterThanOrEqualTo(minExpectedStatuses));
                Assert.That(layoutHigh.HealthBounds.xMin, Is.EqualTo(anchorCanvasHigh.x).Within(0.01f),
                    "Native lower-left HP anchor must start at the projected pointer X without centering across the pointer.");
                Assert.That(layoutHigh.HealthBounds.center.x, Is.GreaterThan(anchorCanvasHigh.x),
                    "Native HP glyphs must extend right from the projected pointer X.");
                Assert.That(layoutHigh.HealthBounds.yMax, Is.EqualTo(anchorCanvasHigh.y).Within(0.01f),
                    "Native lower-left HP anchor must sit with its bottom at the projected pointer Y.");
                Assert.That(layoutHigh.HealthBounds.xMin, Is.GreaterThanOrEqualTo(0f));
                Assert.That(layoutHigh.HealthBounds.xMax, Is.LessThanOrEqualTo(viewport.CanvasSize.x));
                Assert.That(layoutHigh.HealthBounds.yMin, Is.GreaterThanOrEqualTo(0f));
                Assert.That(layoutHigh.HealthBounds.yMax, Is.LessThanOrEqualTo(viewport.CanvasSize.y));
                if (minExpectedStatuses > 0)
                {
                    Assert.That(layoutHigh.StatusBounds.yMin, Is.GreaterThanOrEqualTo(layoutHigh.HealthBounds.yMax));
                    Assert.That(layoutHigh.StatusBounds.xMin, Is.GreaterThanOrEqualTo(0f));
                    Assert.That(layoutHigh.StatusBounds.xMax, Is.LessThanOrEqualTo(viewport.CanvasSize.x));
                    Assert.That(layoutHigh.StatusBounds.yMax, Is.LessThanOrEqualTo(viewport.CanvasSize.y));
                    Assert.That(CountNonOraclePixels(layoutHigh.StatusBounds), Is.GreaterThan(40),
                        $"Expected visible enemy status icons below head-floating HP for {actorId}.");
                }

                var oracleHigh = InspectHealthRectOnOracle(layoutHigh.HealthBounds);
                Assert.That(oracleHigh.WhiteGlyphs, Is.GreaterThanOrEqualTo(6),
                    $"Expected white HP glyphs inside {layoutHigh.HealthBounds} for {actorId}.");
                Assert.That(oracleHigh.UnchangedBg, Is.GreaterThan(oracleHigh.Total / 2),
                    $"Expected background-free HP text with untouched background inside {layoutHigh.HealthBounds} for {actorId}.");
                float anchorPixelX = anchorHigh.x * (gui.RenderTarget.width / canvasSize.x);
                Assert.That(oracleHigh.MinWhiteX, Is.GreaterThanOrEqualTo(Mathf.FloorToInt(anchorPixelX) - 1),
                    $"Rendered HP glyphs must not extend left across the yellow pointer anchor for {actorId}.");
                Assert.That(oracleHigh.WhiteCentroidX, Is.GreaterThan(anchorPixelX),
                    $"Rendered HP glyph centroid must sit to the right of the yellow pointer anchor for {actorId}.");
                Rect leftOfPointer = new(
                    Mathf.Max(0f, anchorCanvasHigh.x - 24f),
                    layoutHigh.HealthBounds.y,
                    Mathf.Min(22f, anchorCanvasHigh.x),
                    layoutHigh.HealthBounds.height);
                var oracleLeft = InspectHealthRectOnOracle(leftOfPointer);
                Assert.That(oracleLeft.WhiteGlyphs, Is.Zero,
                    $"Native lower-left HP text must not paint white glyphs left of pointer X ({leftOfPointer}) for {actorId}.");
                bool clearOfStaticHud = layoutHigh.HealthBounds.yMin >= 80f &&
                    layoutHigh.HealthBounds.yMax <= 485f &&
                    (hud.Presenter.Page == BattleHudPage.Targets || layoutHigh.HealthBounds.xMin >= 220f || layoutHigh.HealthBounds.yMax <= 300f);
                Assert.That(clearOfStaticHud, Is.True,
                    $"Controlled head framing must keep {layoutHigh.HealthBounds} clear of static HUD for {actorId}.");
                Assert.That(oracleHigh.Darkened, Is.Zero,
                    $"Expected zero darkened background-box pixels inside {layoutHigh.HealthBounds} for {actorId}.");

                // Second deterministic presentation time at trough of native sin(t * 10 + nativeIndex) wave.
                clock = tLow;
                Paint();

                Assert.That(hud.TryGetPreparedPointerSeconds(editor.Battle, editor.Preview, out double preparedLow), Is.True);
                Assert.That(preparedLow, Is.EqualTo(tLow).Within(1e-6));
                Assert.That(hud.TryGetPreparedPointerWorldPosition(actorId, out Vector3 pointerPosLow), Is.True, actorId);
                Assert.That(pointerPosLow.y, Is.LessThan(pointerPosHigh.y),
                    "Native head pointer must bob downward from wave peak to trough.");
                Assert.That(editor.Preview.View.Project(pointerPosLow, area, out Vector2 projectedPointerLow), Is.True);
                Assert.That(hud.TrySelectedHealthAnchor(editor.Battle, editor.Preview, area, actorId, out Vector2 anchorLow), Is.True);
                Assert.That(Vector2.Distance(anchorLow, projectedPointerLow), Is.LessThan(0.01f));
                Assert.That(anchorLow.y, Is.GreaterThan(anchorHigh.y + 1f),
                    "Screen-projected head pointer must move downward between peak and trough.");

                var iconsLow = new List<BattleHudLayout.SelectedStatusIcon>();
                Vector2 anchorCanvasLow = viewport.ToCanvas(anchorLow);
                BattleHudLayout.SelectedTargetLayout layoutLow = BattleHudLayout.LayoutSelectedTarget(
                    anchorCanvasLow, viewport.CanvasSize, healthText, snapshot, iconsLow, measuredSize);
                float expectedDeltaY = anchorCanvasLow.y - anchorCanvasHigh.y;
                if (layoutHigh.HealthBounds.y > 0f && layoutLow.HealthBounds.yMax < viewport.CanvasSize.y)
                {
                    Assert.That(layoutLow.HealthBounds.y - layoutHigh.HealthBounds.y,
                        Is.EqualTo(expectedDeltaY).Within(0.01f),
                        "HP vertical motion must track the yellow pointer in exact lockstep.");
                }

                var oracleLow = InspectHealthRectOnOracle(layoutLow.HealthBounds);
                Assert.That(oracleLow.WhiteGlyphs, Is.GreaterThanOrEqualTo(6));
                Assert.That(oracleLow.UnchangedBg, Is.GreaterThan(oracleLow.Total / 2));
                Assert.That(oracleLow.WhiteCentroidY, Is.GreaterThan(oracleHigh.WhiteCentroidY + 0.5f),
                    "Rendered white HP pixels must move downward together with the native pointer.");

                return tHigh;
            }

            // 1. Selected ally (active controller on Commands page) + real world AFTER capture at 800x600.
            hud.TakeNavigationInput(editor.Battle);
            Assert.That(hud.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { ally.InstanceId }));
            double allyPeak = AssertHeadLockedAtTwoTimes(ally.InstanceId, expectBossConcealed: false, minExpectedStatuses: 0);
            drawWorld = true;
            clock = allyPeak;
            Paint();
            CaptureOptInAfterFrame(gui.RenderTarget, area, canvasSize, "editor-ally-800x600");

            // 2. Selected normal enemy + verify former ally prepared pointer is invalidated + captures at 800x600 and 1280x720.
            Assert.That(hud.Presenter.ChooseAction(BattleAction.Attack), Is.True);
            Assert.That(hud.Presenter.HoverTarget(firstEnemy.InstanceId), Is.True);
            Assert.That(hud.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { firstEnemy.InstanceId }));
            double enemyPeak = AssertHeadLockedAtTwoTimes(firstEnemy.InstanceId, expectBossConcealed: false, minExpectedStatuses: 3);
            Assert.That(hud.TryGetPreparedPointerWorldPosition(ally.InstanceId, out _), Is.False,
                "Switching selection to an enemy must invalidate the previously prepared ally pointer lookup.");

            drawWorld = true;
            clock = enemyPeak;
            Paint();
            Color32[] worldPixels = ReadRenderTargetPixels(gui.RenderTarget, out _, out _);
            Assert.That(worldPixels.Select(c => (c.r, c.g, c.b)).Distinct().Take(65).Count(), Is.GreaterThan(64),
                "Real GPU world + HUD capture must contain the rendered 3D battlefield and HUD.");
            CaptureOptInAfterFrame(gui.RenderTarget, area, canvasSize, "editor-enemy-800x600");

            // Resize to wide 16:9 viewport and verify re-projection + clamping + real GPU AFTER capture.
            area = new Rect(20f, 20f, 1280f, 720f);
            Paint();
            Assert.That(hud.TryGetPreparedPointerWorldPosition(firstEnemy.InstanceId, out Vector3 enemyWidePos), Is.True);
            Assert.That(editor.Preview.View.Project(enemyWidePos, area, out Vector2 enemyWideProjected), Is.True);
            Assert.That(hud.TrySelectedHealthAnchor(editor.Battle, editor.Preview, area, firstEnemy.InstanceId, out Vector2 enemyWideAnchor), Is.True);
            Assert.That(Vector2.Distance(enemyWideAnchor, enemyWideProjected), Is.LessThan(0.01f));
            var wideViewport = new BattleHudViewport(area, default);
            BattleActorSnapshot enemySnapshot = editor.Battle.Actors.Single(actor => actor.Id == firstEnemy.InstanceId);
            string enemyHealth = BattleHudView.HealthText(enemySnapshot, boss: false);
            Vector2? enemyMeasured = BattleHudView.TryGetMeasuredSelectedHealthSize(enemyHealth, out Vector2 cachedEnemySize) ? cachedEnemySize : null;
            BattleHudLayout.SelectedTargetLayout wideLayout = BattleHudLayout.LayoutSelectedTarget(
                wideViewport.ToCanvas(enemyWideAnchor), wideViewport.CanvasSize,
                enemyHealth, enemySnapshot, new List<BattleHudLayout.SelectedStatusIcon>(), enemyMeasured);
            Assert.That(wideLayout.HealthBounds.xMin, Is.GreaterThanOrEqualTo(0f));
            Assert.That(wideLayout.HealthBounds.xMax, Is.LessThanOrEqualTo(wideViewport.CanvasSize.x));
            Assert.That(wideLayout.StatusBounds.xMax, Is.LessThanOrEqualTo(wideViewport.CanvasSize.x));
            CaptureOptInAfterFrame(gui.RenderTarget, area, canvasSize, "editor-enemy-1280x720");

            // 3. Switch target to Boss with concealed HP; former enemy pointer lookup must invalidate.
            area = new Rect(20f, 20f, 800f, 600f);
            Assert.That(hud.Presenter.HoverTarget(bossEnemy.InstanceId), Is.True);
            Assert.That(hud.VisiblePointerActors(editor.Battle), Is.EqualTo(new[] { bossEnemy.InstanceId }));
            double bossPeak = AssertHeadLockedAtTwoTimes(bossEnemy.InstanceId, expectBossConcealed: true, minExpectedStatuses: 2);
            Assert.That(hud.TryGetPreparedPointerWorldPosition(firstEnemy.InstanceId, out _), Is.False,
                "Switching target from normal enemy to boss must invalidate the former enemy pointer lookup.");
            drawWorld = true;
            clock = bossPeak;
            Paint();
            CaptureOptInAfterFrame(gui.RenderTarget, area, canvasSize, "editor-boss-800x600");

            // 4. Empty selection (Formation page) and BindBattle to a different battle must invalidate prepared pointer lookups.
            hud.Presenter.Back();
            Assert.That(hud.Presenter.BeginFormation(), Is.True);
            Assert.That(hud.VisiblePointerActors(editor.Battle), Is.Empty);
            drawWorld = false;
            Paint();
            Assert.That(hud.TryGetPreparedPointerWorldPosition(ally.InstanceId, out _), Is.False);
            Assert.That(hud.TryGetPreparedPointerWorldPosition(firstEnemy.InstanceId, out _), Is.False);
            Assert.That(hud.TryGetPreparedPointerWorldPosition(bossEnemy.InstanceId, out _), Is.False);

            hud.Presenter.Back();
            FocusHead(ally.InstanceId, allyPeak);
            clock = allyPeak;
            Paint();
            Assert.That(hud.TryGetPreparedPointerWorldPosition(ally.InstanceId, out _), Is.True);
            BattleSession otherBattle = BattleHudTests.Session(BattleData.Variant);
            hud.BindBattle(otherBattle, editor.Data, editor.Preview, null, null);
            Assert.That(hud.TryGetPreparedPointerSeconds(editor.Battle, editor.Preview, out _), Is.False);
            Assert.That(hud.TryGetPreparedPointerWorldPosition(ally.InstanceId, out _), Is.False);

            // 5. Release clears prepared pointer clock; drawing with no prepared pointers still anchors cleanly above head.
            hud.Release();
            Assert.That(hud.TryGetPreparedPointerSeconds(editor.Battle, editor.Preview, out _), Is.False);
            Assert.That(hud.TryGetPreparedPointerWorldPosition(ally.InstanceId, out _), Is.False);
            FocusHead(ally.InstanceId, allyPeak);
            preparePointers = false;
            drawWorld = false;
            hud.TakeNavigationInput(editor.Battle);
            Paint();
            Assert.That(hud.TryGetPreparedPointerSeconds(editor.Battle, editor.Preview, out _), Is.False);
            Assert.That(hud.TryGetPreparedPointerWorldPosition(ally.InstanceId, out _), Is.False);
            Assert.That(hud.TrySelectedHealthAnchor(editor.Battle, editor.Preview, area, ally.InstanceId, out Vector2 fallbackAnchor), Is.True);
            Assert.That(editor.Preview.TryActorSelectionPoint(ally.InstanceId, area, out Vector2 allyCenter), Is.True);
            Assert.That(fallbackAnchor.y, Is.LessThan(allyCenter.y));

            hud.Release();
            LogAssert.NoUnexpectedReceived();
        }
    }
}
