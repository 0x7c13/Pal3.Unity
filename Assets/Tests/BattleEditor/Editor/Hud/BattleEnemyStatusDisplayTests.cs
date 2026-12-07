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
            Assert.That(icons[3].Rect, Is.EqualTo(new Rect(baseX + 72f, baseY, 19f, 17f)));
            Assert.That(icons[4].Rect, Is.EqualTo(new Rect(baseX + 92f, baseY, 37f, 17f)));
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
                        "?",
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

        [Test, Category("LocalGameData"), Category("OffscreenGraphics")]
        public void SelectedEnemyStatusIconsRenderRealSpritesAcrossTargetsScalingTouchAndCacheResources()
        {
            string configured = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            string root = configured ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../Game Data", BattleData.Variant));
            if (!Directory.Exists(root) && configured == null)
                Assert.Ignore("Original local data unavailable.");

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

            var scenario = new BattleScenario
            {
                Variant = BattleData.Variant,
                Scene = editor.Data.Scenes.First(),
                DataFingerprint = editor.Data.Fingerprint,
                Encounter = BattleEncounter.AllyAmbush,
                Music = "NONE",
            };
            scenario.Participants.Add(editor.Data.CreateTestParticipant(101, BattleSide.Ally, BattleSlot.Water));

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

            BattleParticipant firstEnemy = editor.Data.CreateParticipant(normalEnemyId, BattleSide.Enemy, BattleSlot.Water);
            firstEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.AttackIncrease, Rounds = 5 });
            firstEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.SpeedIncrease, Rounds = 5 });
            firstEnemy.Statuses.Add(new BattleStatus { Id = (int)BattleState.Barrier, Rounds = 4 });

            BattleParticipant bossEnemy = editor.Data.CreateParticipant(bossEnemyId, BattleSide.Enemy, BattleSlot.Fire);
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

            var hud = new BattleHudView();
            var canvasSize = new Vector2(1200f, 760f);
            Rect area = new(30f, 40f, 800f, 600f);
            bool touch = false;
            bool restored = false;
            int repaints = 0;

            using var gui = new OffscreenGui(() =>
            {
                editor.Preview.View.SetViewportContext(area);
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
                RenderTexture buffer = gui.RenderTarget;
                Assert.That(buffer, Is.Not.Null);
                var viewport = new BattleHudViewport(area, default);
                Vector2 topLeft = viewport.ToViewport(canvasRect.position);
                Vector2 size = canvasRect.size * viewport.Scale;
                Vector2 scale = new(buffer.width / canvasSize.x, buffer.height / canvasSize.y);
                int minX = Mathf.Max(0, Mathf.FloorToInt(topLeft.x * scale.x));
                int maxX = Mathf.Min(buffer.width, Mathf.CeilToInt((topLeft.x + size.x) * scale.x));
                int minY = Mathf.Max(0, Mathf.FloorToInt(topLeft.y * scale.y));
                int maxY = Mathf.Min(buffer.height, Mathf.CeilToInt((topLeft.y + size.y) * scale.y));

                var image = new Texture2D(buffer.width, buffer.height, TextureFormat.RGBA32, false);
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = buffer;
                    image.ReadPixels(new Rect(0, 0, buffer.width, buffer.height), 0, 0);
                    image.Apply();
                    Color32[] pixels = image.GetPixels32();
                    int lit = 0;
                    for (int y = minY; y < maxY; y++)
                    {
                        int row = (buffer.height - 1 - y) * buffer.width;
                        for (int x = minX; x < maxX; x++)
                        {
                            Color32 pixel = pixels[row + x];
                            if (pixel.r + pixel.g + pixel.b > 45)
                                lit++;
                        }
                    }

                    return lit;
                }
                finally
                {
                    RenderTexture.active = previous;
                    Object.DestroyImmediate(image);
                }
            }

            BattleHudLayout.SelectedTargetLayout ExpectedLayout(string actorId, List<BattleHudLayout.SelectedStatusIcon> icons)
            {
                var viewport = new BattleHudViewport(area, default);
                BattleActorSnapshot snapshot = editor.Battle.Actors.Single(actor => actor.Id == actorId);
                Assert.That(editor.Preview.TryActorSelectionPoint(actorId, area, out Vector2 screen), Is.True, actorId);
                bool isBoss = editor.Battle.Definitions.Actors[actorId].Boss;
                string health = BattleHudView.HealthText(snapshot, isBoss, editor.Battle.ConcealsHealth(actorId));
                return BattleHudLayout.LayoutSelectedTarget(viewport.ToCanvas(screen), viewport.CanvasSize, health, snapshot, icons);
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
                "Selected enemy must paint real native specstate sprites below its HP box.");

            var spriteCache = (Dictionary<string, Texture2D>)typeof(BattleHudView).GetField("_spriteTextures", Members).GetValue(hud);
            Texture2D cachedBound = spriteCache["state/specstate/bound"];
            GUIStyle cachedStyle = BattleHudCanvas.LabelStyle(16, Color.white, alignment: TextAnchor.MiddleCenter);
            Paint();
            Assert.That(spriteCache["state/specstate/bound"], Is.SameAs(cachedBound),
                "Specstate textures must be cached and reused across frames.");
            Assert.That(BattleHudCanvas.LabelStyle(16, Color.white, alignment: TextAnchor.MiddleCenter), Is.SameAs(cachedStyle),
                "Selected health GUIStyle must be cached and reused across frames.");

            // 2. Switching target to Boss with hidden HP ("?") shows Boss status icons and clears previous enemy's icons.
            Assert.That(BattleHudView.HealthText(editor.Battle.Actors.Single(actor => actor.Id == bossEnemy.InstanceId), boss: true), Is.EqualTo("?"));
            Assert.That(hud.Presenter.HoverTarget(bossEnemy.InstanceId), Is.True);
            Paint();
            BattleHudLayout.SelectedTargetLayout bossLayout = ExpectedLayout(bossEnemy.InstanceId, layoutIcons);
            Assert.That(bossLayout.StatusCount, Is.GreaterThanOrEqualTo(2));
            Assert.That(layoutIcons.Select(icon => icon.State), Has.Member(BattleState.Barrier)
                .And.Member(BattleState.PoisonResist));
            Assert.That(CountLitPixels(bossLayout.StatusBounds), Is.GreaterThan(40),
                "Selected Boss with hidden '?' HP must still paint its persistent status icons.");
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
            Assert.That(CountLitPixels(ExpectedLayout(firstEnemy.InstanceId, layoutIcons).StatusBounds), Is.GreaterThan(40));
            Assert.That(CountLitPixels(ExpectedLayout(bossEnemy.InstanceId, layoutIcons).StatusBounds), Is.GreaterThan(40));

            // 4. Scaling + touch mode render cleanly and never register hit controls or block target input.
            foreach (Rect scaledArea in new[] { new Rect(30f, 40f, 1050f, 450f), new Rect(30f, 40f, 700f, 700f) })
            {
                area = scaledArea;
                touch = true;
                Paint();
                var hitControls = (List<(string Id, Rect Rect)>)typeof(BattleHudView).GetField("_hitControls", Members).GetValue(hud);
                Assert.That(hitControls.Any(control => control.Id.StartsWith("status:", StringComparison.Ordinal)), Is.False);
                Assert.That(CountLitPixels(ExpectedLayout(firstEnemy.InstanceId, layoutIcons).StatusBounds), Is.GreaterThan(20));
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
    }
}
