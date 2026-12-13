// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Battle;
    using Battle.Presentation;
    using Core.Contract.Enums;
    using NUnit.Framework;
    using UnityEngine;
    using Pal3.Tests.EditorSupport;

    public sealed class BattleGameplayFeedbackTests
    {
        private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Instance;

        [Test, Combinatorial]
        public void SelectionFeedbackUsesTheSameInputOwnershipForEveryOverlay(
            [Values("PAL3", "PAL3A")] string variant, [Values] bool touch,
            [Values] bool navigation, [Values] bool pointing)
        {
            BattleSession session = MovieSession(variant, new FeedbackMovie());
            var view = new BattleHudView();
            view.BindBattle(session, null, null, null, null);
            Assert.That(view.VisiblePointerActors(session), Does.Contain("A"),
                "The command page retains the acting character indicator.");
            BattleHudPresenter presenter = view.Presenter;
            presenter.Open(BattleHudPage.Magic);
            Assert.That(presenter.ChooseAbility(302), Is.True);
            Assert.That(presenter.HoverTarget("E2"), Is.True);
            typeof(BattleHudView).GetField("_touchPointer", Members).SetValue(view, touch);
            typeof(BattleHudView).GetField("_navigationInput", Members).SetValue(view, navigation);
            typeof(BattleHudView).GetField(touch ? "_touchWorldPreview" : "_pointerTarget", Members)
                .SetValue(view, pointing ? "E2" : null);
            Assert.That(BattleHudView.PointerActors(session, presenter), Is.Not.Empty,
                "The pending default target exists even before a pointer owns its preview.");
            if (navigation || pointing || touch)
                Assert.That(view.VisiblePointerActors(session), Is.EquivalentTo(BattleHudView.PointerActors(session, presenter)));
            else
                Assert.That(view.VisiblePointerActors(session), Is.Empty,
                    "Target portraits and health labels must wait for the same ownership as world pointers.");
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void TouchRevivalNeedsAnExplicitAllyPreview(string variant)
        {
            BattleSession session = BattleHudTests.Session(variant);
            var view = new BattleHudView();
            view.BindBattle(session, null, null, null, null);
            view.Presenter.Open(BattleHudPage.Items);
            Assert.That(view.Presenter.ChooseAbility(6201), Is.True);
            Assert.That(view.Presenter.Target, Is.EqualTo("B"));
            typeof(BattleHudView).GetField("_touchPointer", Members).SetValue(view, true);
            Assert.That(view.VisiblePointerActors(session), Is.Empty);
            typeof(BattleHudView).GetField("_touchWorldPreview", Members).SetValue(view, "B");
            Assert.That(view.VisiblePointerActors(session), Is.EqualTo(new[] { "B" }));
        }

        private sealed class MovieCatalog : IBattleCatalog, IBattleAbilityTimings
        {
            public AttackTiming Attack(string source, string target) => new(0, 5, new[] { 2 });

            public AttackTiming Ability(string actor, BattleAbilityDefinition ability) => new(0, 5, new[] { 2 });

            public int GuardEntry(string actor) => 1;

            public int Hurt(string actor) => 0;

            public int SpImpact(string actor) => 0;

            public int Priority(string actor) => 0;

            public int DamageDivisor(string actor) => 1;
        }

        private sealed class FeedbackMovie : IBattleEffectDirector, IBattleModalEffects
        {
            private bool _start;
            private int _frames;

            public bool BlocksBattleTime
            {
                get; private set;
            }

            internal void QueueMovie()
            {
                _start = true;
                _frames = 2;
            }

            public void Advance(long frame, float scaledSeconds, float unscaledSeconds)
            {
                if (_start)
                {
                    _start = false;
                    BlocksBattleTime = true;
                }
                else if (BlocksBattleTime && --_frames == 0)
                    BlocksBattleTime = false;
            }

            public bool SkipModalPresentation()
            {
                if (!BlocksBattleTime)
                    return false;
                BlocksBattleTime = false;
                return true;
            }

            public long Start(BattleEffectRequest request) => 1;

            public bool IsRunning(long handle) => false;

            public void Stop(long handle) => BlocksBattleTime = false;
        }

        private static BattleSession MovieSession(string variant, FeedbackMovie movie)
        {
            BattleSession template = BattleHudTests.Session(variant);
            var scenario = new BattleScenario
            {
                Variant = variant,
                Scene = "hud",
                DataFingerprint = "hud",
                Encounter = BattleEncounter.AllyAmbush,
                Participants = template.Actors.Select(actor => template.CaptureParticipant(actor.Id)).ToList()
            };
            var session = new BattleSession(new BattleSetup(scenario), new MovieCatalog(),
                definitions: template.Definitions, effects: movie);
            session.SetAutomatic(BattleSide.Enemy, false);
            session.Step();
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            return session;
        }

        [Test, Combinatorial]
        public void BattleMoviesPreserveThePendingMagicSelectionWithoutAcceptingCommands(
            [Values("PAL3", "PAL3A")] string variant, [Values] bool skip, [Values] bool selectingTarget)
        {
            var movie = new FeedbackMovie();
            BattleSession session = MovieSession(variant, movie);
            var view = new BattleHudView();
            view.BindBattle(session, null, null, null, null);
            BattleHudPresenter presenter = view.Presenter;
            presenter.Open(BattleHudPage.Magic);
            presenter.SetCategory(1);
            if (selectingTarget)
            {
                Assert.That(presenter.ChooseAbility(302), Is.True);
                Assert.That(presenter.HoverTarget("E2"), Is.True);
            }
            BattleHudPage page = presenter.Page;
            string target = presenter.Target;
            int inputs = session.Inputs.Count;

            void CheckSuspendedSelection()
            {
                view.BindBattle(session, null, null, null, null);
                Assert.That(presenter.Controller, Is.EqualTo("A"));
                Assert.That(presenter.Page, Is.EqualTo(page));
                Assert.That(presenter.Category, Is.EqualTo(1));
                Assert.That(presenter.Target, Is.EqualTo(target));
                Assert.That(session.PendingInputActor, Is.EqualTo("A"));
                Assert.That(session.IsInputPending("A"), Is.True);
                Assert.That(session.WaitingActor, Is.Null);
                Assert.That(session.CanSubmit("A", BattleAction.Attack, "E"), Does.Contain("movie"));
                Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.False);
                Assert.That(presenter.Submit(), Is.False);
                Assert.That(session.Inputs.Count, Is.EqualTo(inputs));
            }

            movie.QueueMovie();
            session.Step();
            Assert.That(session.IsModalPresentation, Is.True);
            CheckSuspendedSelection();
            if (skip)
            {
                Assert.That(session.SkipModalPresentation(), Is.True);
                inputs++;
                Assert.That(session.IsModalPresentation, Is.False);
                CheckSuspendedSelection(); // The blocked frame must still resume before accepting input.
            }
            else
            {
                session.Step();
                Assert.That(session.IsModalPresentation, Is.True);
                CheckSuspendedSelection();
            }
            session.Step();
            Assert.That(session.IsModalPresentation, Is.False);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            view.BindBattle(session, null, null, null, null);
            Assert.That(presenter.Page, Is.EqualTo(page));
            Assert.That(presenter.Category, Is.EqualTo(1));
            Assert.That(presenter.Target, Is.EqualTo(target));
            if (!selectingTarget)
                Assert.That(presenter.ChooseAbility(302), Is.True);
            Assert.That(presenter.SelectTarget("E"), Is.True);
            view.Release();
        }

        [TestCase("death")]
        [TestCase("AI")]
        [TestCase("end")]
        public void PendingMenusStillClearWhenTheControllerActuallyBecomesUnavailable(string reason)
        {
            BattleSession session = BattleHudTests.Session();
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Magic);
            if (reason == "death")
            {
                object actor = ((IDictionary)typeof(BattleSession).GetField("_byId", Members).GetValue(session))["A"];
                actor.GetType().GetField("Alive").SetValue(actor, false);
                actor.GetType().GetField("Hp").SetValue(actor, 0);
            }
            else if (reason == "AI")
                session.SetAiProfile("A", 63);
            else
                session.Abort();
            Assert.That(session.IsInputPending("A"), Is.False);
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.Not.EqualTo("A"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Commands));
        }

        [Test]
        public void NativeAutomaticButtonReceivesMousePressAndReleaseOutsideHudOwnership()
        {
            var view = new BattleHudView { AcceptGuiPointer = false };
            bool clicked = false;
            var area = new Rect(0, 0, 800, 600);
            var button = new Rect(600, 100, 150, 40);
            using var gui = new OffscreenGui(() =>
            {
                view.CompleteGuiInput(Event.current, area);
                if (GUI.Button(button, "Automatic"))
                    clicked = true;
            });
            gui.Paint(area.size);
            gui.SendEvent(new Event { type = EventType.MouseDown, button = 0, mousePosition = button.center }, area.size);
            gui.SendEvent(new Event { type = EventType.MouseUp, button = 0, mousePosition = button.center }, area.size);
            Assert.That(clicked, Is.True, "The fallback HUD pointer sink must leave native controls their press and release.");
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void TakingAHitKeepsTheActiveMagicPageAndAcceptsOneCommand(string variant)
        {
            BattleSession session = BattleHudTests.Session(variant);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            presenter.Open(BattleHudPage.Magic);
            presenter.SetCategory(1);
            object actor = ((IDictionary)typeof(BattleSession).GetField("_byId", Members).GetValue(session))["A"];
            actor.GetType().GetField("HurtUntil").SetValue(actor, (int)session.SimulationTick + 10);
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("A"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Magic));
            Assert.That(presenter.Category, Is.EqualTo(1));
            Assert.That(presenter.ChooseAbility(302), Is.True);
            Assert.That(presenter.SelectTarget("E"), Is.True);
            Assert.That(presenter.SelectTarget("E"), Is.False);
            Assert.That(session.Inputs.Count(input => input.Kind == BattleInputKind.Command), Is.EqualTo(1));
        }

        [Test]
        public void SimultaneousHitsKeepTheCurrentLaterActorsMenuUntilSomeoneCanActuallyAct()
        {
            BattleSession session = BattleHudTests.Session(configure: scenario =>
                scenario.Participants.First(actor => actor.InstanceId == "B").Vitals[0] = 100);
            session.SetAutomatic(BattleSide.Enemy, true);
            var actors = (IDictionary)typeof(BattleSession).GetField("_byId", Members).GetValue(session);
            object first = actors["A"], second = actors["B"];
            void Hurt(object actor, int until) => actor.GetType().GetField("HurtUntil").SetValue(actor, until);
            Hurt(first, 20);
            // Session() has already assigned A. Model the hit before manual
            // selection so this fixture can start with the later actor B.
            typeof(BattleSession).GetField("_manualController", Members).SetValue(session, null);
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("B"));
            presenter.Open(BattleHudPage.Magic);
            Hurt(second, 10);
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("B"));
            Assert.That(presenter.Page, Is.EqualTo(BattleHudPage.Magic));
            Hurt(second, 0);
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("B"));
            Assert.That(session.Submit("B", BattleAction.Defend), Is.True);
            Hurt(first, 0);
            presenter.Synchronize(session);
            Assert.That(presenter.Controller, Is.EqualTo("A"), "A recovered earlier actor must still be able to receive a command.");
        }

        [Test]
        public void NewBattleRestoresTheLastMagicTabForEachController()
        {
            var first = new BattleHudPresenter();
            first.Synchronize(BattleHudTests.Session());
            first.Open(BattleHudPage.Magic);
            first.SetCategory(1);
            var memory = first.CaptureMagicCategories();
            var second = new BattleHudPresenter();
            second.Synchronize(BattleHudTests.Session());
            second.RestoreMagicCategories(memory);
            second.Open(BattleHudPage.Magic);
            Assert.That(second.Category, Is.EqualTo(1));
            second.SetCategory(0);
            Assert.That(memory["A"], Is.EqualTo(1), "The previous battle snapshot is not shared mutable state.");
        }

        [TestCase("PAL3")]
        [TestCase("PAL3A")]
        public void NewBattleRestoresMagicAndSkillRowsWithoutCarryingItems(string variant)
        {
            BattleSession CreateSession() => BattleHudTests.Session(variant);

            var first = new BattleHudPresenter();
            first.Synchronize(CreateSession());
            first.Open(BattleHudPage.Magic);
            first.SetCategory(1);
            Assert.That(first.ChooseAbility(302), Is.True);
            first.Back();
            first.Back();

            first.Open(BattleHudPage.Skills);
            Assert.That(first.ChooseAbility(401), Is.True);
            first.Back();
            first.Back();

            first.Open(BattleHudPage.Items);
            Assert.That(first.ChooseAbility(6201), Is.True);
            first.Back();
            first.Back();

            BattleHudMenuMemory snapshot = first.CaptureMenuMemory();
            Assert.That(snapshot.MagicCategories["A"], Is.EqualTo(1));
            Assert.That(snapshot.AbilityRows[new BattleHudAbilityMemoryKey("A", BattleHudPage.Magic, 1)], Is.EqualTo(302));
            Assert.That(snapshot.AbilityRows[new BattleHudAbilityMemoryKey("A", BattleHudPage.Skills, 0)], Is.EqualTo(401));
            Assert.That(snapshot.AbilityRows.Keys.Any(key => key.Page == BattleHudPage.Items), Is.False,
                "Items cursor memory must stay scoped to the current battle.");

            // Even if an Items key is manually injected into a BattleHudMenuMemory, RestoreMenuMemory must ignore it.
            snapshot.AbilityRows[new BattleHudAbilityMemoryKey("A", BattleHudPage.Items, 0)] = 6201;

            var second = new BattleHudPresenter();
            second.Synchronize(CreateSession());
            second.RestoreMenuMemory(snapshot);

            second.Open(BattleHudPage.Magic);
            Assert.That(second.Category, Is.EqualTo(1));
            Assert.That(second.FocusedId, Is.EqualTo("ability:302"));
            second.Back();

            second.Open(BattleHudPage.Skills);
            Assert.That(second.FocusedId, Is.EqualTo("ability:401"));
            second.Back();

            second.Open(BattleHudPage.Items);
            Assert.That(second.Category, Is.EqualTo(0));
            BattleHudMenuMemory secondSnapshot = second.CaptureMenuMemory();
            Assert.That(secondSnapshot.AbilityRows.Keys.Any(key => key.Page == BattleHudPage.Items), Is.False);
            second.Back();

            second.Open(BattleHudPage.Magic);
            second.SetCategory(0);
            Assert.That(snapshot.MagicCategories["A"], Is.EqualTo(1),
                "Restored cross-battle menu memory must not share mutable state with the captured snapshot.");
        }

        [TestCase(false, 100, "100/100")]
        [TestCase(true, 100, "???/???")]
        [TestCase(true, 26, "???/???")]
        [TestCase(true, 25, "25/100")]
        [TestCase(true, 1, "1/100")]
        public void TargetHealthUsesTheNativeQuarterHealthBossBoundary(bool boss, int hp, string text)
        {
            var session = BattleHudTests.Session(configure: scenario => scenario.Participants.First(actor => actor.InstanceId == "E").Vitals[0] = hp);
            Assert.That(BattleHudView.HealthText(session.Actors.First(actor => actor.Id == "E"), boss), Is.EqualTo(text));
        }

        [Test]
        public void RKeyRepeatsTheCurrentActorsPreviousAttack()
        {
            var session = BattleHudTests.Session(gaugeRate: BattleSession.FullGauge);
            Assert.That(session.Submit("A", BattleAction.Attack, "E"), Is.True);
            for (int tick = 0; tick < 2000 && session.WaitingActor != "A"; tick++)
            {
                if (session.WaitingActor is { } other)
                    session.Submit(other, BattleAction.Defend);
                session.Step();
            }
            Assert.That(session.WaitingActor, Is.EqualTo("A"));
            var presenter = new BattleHudPresenter();
            presenter.Synchronize(session);
            Assert.That(presenter.Handle(BattleHudView.KeyboardIntent(KeyCode.R).Value), Is.True);
            Assert.That(session.Inputs.Any(input => input.Kind == BattleInputKind.AiRepeat && input.Actor == "A"), Is.True);
            Assert.That(session.Inputs.Last().Action, Is.EqualTo(BattleAction.Attack));
            Assert.That(session.Inputs.Last().Actor, Is.EqualTo("A"));
        }

        [Test, Category("LocalGameData")]
        public void ActualRuntimeEnemyAiCanSelectItsAuthoredOffensiveSpell()
        {
            using var data = BattleData.OpenRuntime(Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT"), 936);
            bool selected = false;
            foreach (var original in data.Database.CombatActorInfos.Values.Where(actor => actor.Type != CombatActorType.MainActor &&
                actor.SkillIds.Any(id => data.Database.SkillInfos.TryGetValue((int)id, out var skill) && (int)skill.Type == 2)))
            {
                if (!BattleAnimationCatalog.IsBasicEnemy(data, (int)original.Id))
                    continue;
                var scenario = new BattleScenario { Variant = BattleData.Variant, Scene = data.Scenes.First(), DataFingerprint = data.Fingerprint };
                var ally = data.CreateParticipant(101, BattleSide.Ally, BattleSlot.Water);
                ally.InstanceId = "A";
                var enemy = data.CreateParticipant((int)original.Id, BattleSide.Enemy, BattleSlot.Water);
                enemy.InstanceId = "E";
                foreach (var skill in enemy.Skills)
                    skill.Mastered = false; // NPCs never use player proficiency, including imported presets.
                scenario.Participants.Add(ally);
                scenario.Participants.Add(enemy);
                var setup = data.Capture(scenario, forBattle: true);
                var definitions = BattleDefinitionCompiler.Build(data, setup);
                var catalog = new BattleAnimationCatalog(data, setup, definitions);
                using var preview = new BattlePreview(data, setup);
                var session = new BattleSession(setup, catalog, definitions: definitions, effects: preview.Effects);
                preview.BindBattle(session, catalog);
                var ai = (BattleAi)typeof(BattleSession).GetField("_ai", Members).GetValue(session);
                int spell = ai.SelectMagic(5, true, false, 100);
                if (spell == 0)
                    spell = ai.SelectMagic(5, true, true, 100);
                if (spell == 0)
                    continue;
                Assert.That(original.SkillIds, Does.Contain((uint)spell));
                selected = true;
                break;
            }
            Assert.That(selected, Is.True, "At least one actual enemy must have a usable offensive spell through the production AI adapter.");
        }

        [Test, Category("LocalGameData")]
        public void RuntimeEnemySkillsAreAvailableToTheOriginalAiWithoutPlayerProficiency()
        {
            string root = Environment.GetEnvironmentVariable(BattleData.Variant + "_TEST_DATA_ROOT");
            Assert.That(Directory.Exists(root), Is.True);
            using var data = BattleData.OpenRuntime(root, 936);
            int count = 0;
            foreach (var original in data.Database.CombatActorInfos.Values.Where(actor => actor.Type != CombatActorType.MainActor))
            {
                var enemy = data.CreateParticipant((int)original.Id, BattleSide.Enemy, BattleSlot.Water);
                foreach (var skill in enemy.Skills)
                {
                    Assert.That(skill.Mastered, Is.True, $"Enemy {original.Id}, skill {skill.Id}");
                    count++;
                }
            }
            Assert.That(count, Is.GreaterThan(0));
        }
    }
}
