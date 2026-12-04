// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using global::Pal3.Game.MiniGames;
    using global::Pal3.MiniGames;
    using NUnit.Framework;
    using Script;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private sealed class Pal3MiniGameSoundScope : IDisposable
        {
            private readonly MiniGameHost _host = Get<MiniGameHost>();
            private readonly InventoryManager _inventory = Get<InventoryManager>();
            private readonly UserVariableManager _variables = (UserVariableManager)Get<IUserVariableStore<ushort, int>>();
            private readonly ReplayPreferences _preferences = new();
            private readonly Dictionary<int, int> _items;
            private readonly Dictionary<ushort, int> _globals;
            private readonly int _money;
            private readonly Action<string> _sound;
            private readonly MiniGameRandom _random;
            private readonly FieldInfo[] _optionFields;
            private readonly object[] _optionValues;
            private readonly int _skiCallback;
            private readonly GameState _state;
            internal readonly List<string> Sounds = new();

            internal Pal3MiniGameSoundScope()
            {
                Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
                Assert.That(_host.Current, Is.Null);
                _items = _inventory.GetAllItems().ToDictionary(item => item.Key, item => item.Value);
                _globals = _variables.ToDictionary(item => item.Key, item => item.Value);
                _money = _inventory.GetTotalMoney();
                MiniGameContext context = _host.Runtime.Context;
                _sound = context.PlaySound;
                _random = _host.Runtime.Random;
                _optionFields = typeof(MiniGameOptions).GetFields(BindingFlags.Instance | BindingFlags.Public);
                _optionValues = _optionFields.Select(field => field.GetValue(context.Options)).ToArray();
                _skiCallback = (int)Field(Get<SkiMiniGame>(), "_lastCallback");
                _state = Get<GameStateManager>().GetCurrentState();
                context.Options.UseFixedSeed = true;
                context.Options.AppraisalSeconds = 600f;
                context.Options.SkiBallDelay = 100f;
                context.PlaySound = Sounds.Add; // Observe dispatch only. Never forward to the audio service.
            }

            public void Dispose()
            {
                try
                {
                    _host.Current?.Dispose();
                }
                finally
                {
                    MiniGameContext context = _host.Runtime.Context;
                    context.PlaySound = _sound;
                    _host.Runtime.Random = _random;
                    for (int index = 0; index < _optionFields.Length; index++)
                        _optionFields[index].SetValue(context.Options, _optionValues[index]);
                    _inventory.RestoreInventory(_money, _items);
                    _variables.RestoreGlobals(_globals);
                    Get<SkiMiniGame>().GetType().GetField("_lastCallback", Members).SetValue(Get<SkiMiniGame>(), _skiCallback);
                    _preferences.Dispose();
                    Get<GameStateManager>().TryGoToState(_state);
                    Assert.That(context.PlaySound, Is.SameAs(_sound));
                }
            }
        }

        private static MiniGameScreen Pal3MiniGameSoundsOpen(bool ski, int seed)
        {
            var host = Get<MiniGameHost>();
            Assert.That(host.Current, Is.Null);
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            host.Runtime.Context.Options.Seed = seed;
            if (ski)
                host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartSkiCommand(0)));
            else
            {
                // Controlled repeatable story eligibility; all subsequent results use the actual integration callbacks.
                var variables = Get<IUserVariableStore<ushort, int>>();
                variables.Set(0xFFFC, 0);
                variables.Set(0xFFFD, 0);
                host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
            }
            MiniGameScreen screen = host.Current;
            Assert.That(screen, Is.Not.Null);
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            return screen;
        }

        private static IEnumerator Pal3MiniGameSoundsFrame(MiniGameScreen screen, float delta = 0f, MiniGameInput input = default)
        {
            yield return null;
            Assert.That(screen.IsOpen, Is.True);
            screen.Advance(delta, input);
        }

        private static IEnumerator Pal3MiniGameSoundsReady(MiniGameScreen screen)
        {
            yield return Pal3MiniGameSoundsFrame(screen);
            yield return Pal3MiniGameSoundsFrame(screen);
            Assert.That(screen.IsReady, Is.True);
        }

        private static Button Pal3MiniGameSoundsButton(MiniGameScreen screen, string name) =>
            screen.Canvas.GetComponentsInChildren<Button>(true).Single(button => button.name == name);

        private static void Pal3MiniGameSoundsSetQuantity(int itemId, int quantity)
        {
            var inventory = Get<InventoryManager>();
            Assert.That(inventory.TryApplyInventoryChanges(new Dictionary<int, long>
            {
                [itemId] = (long)quantity - inventory.GetQuantity(itemId)
            }), Is.True);
        }

        private static void Pal3MiniGameSoundsSetSkiPosition(MiniGameScreen screen, float distance)
        {
            // This fixture controls route position only. It never writes collected/finished/won or calls a sound/collect helper.
            object closure = screen.Tick.Target;
            FieldInfo field = closure.GetType().GetField("_distance", Members);
            Assert.That(field, Is.Not.Null);
            field.SetValue(closure, distance);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3MiniGameSoundsFiveAnswersWaitForFinalAcknowledgementAndOverflowClaimNeverReplaysSuccess()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            foreach (int itemId in Enumerable.Range(6301, 5))
                Pal3MiniGameSoundsSetQuantity(itemId, itemId == 6301 ? int.MaxValue : 0);
            const int seed = 913;
            var answers = new System.Random(seed);
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, seed);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return AppraisalNativeStart(screen);
            CollectionAssert.AreEqual(new[] { "wa001", "wa001" }, scope.Sounds, "Study selection and first Begin are separate accepted native actions.");
            AppraisalState state = AppraisalNativeSession(screen).State;
            for (int question = 0; question < 5; question++)
            {
                yield return AppraisalNativeAnswer(screen, answers.Next(0, 2));
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
                Assert.That(state.CompletedMask, Is.EqualTo((1 << question) - 1), "Confirm does not prematurely commit the current item.");
                CollectionAssert.AreEqual(Enumerable.Repeat("wa001", 2 + (question + 1) * 2).ToArray(), scope.Sounds,
                    "The ordinary held-side+Primary shortcut dispatches one selection and one Yes confirmation.");
                yield return AppraisalNativeAck(screen);
                if (question < 4)
                    Assert.That(scope.Sounds.Count, Is.EqualTo(2 + (question + 1) * 2), "Acknowledgement moves to the next unfinished item without replaying Begin or whole-round success.");
            }
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Result));
            Assert.That(state.Success, Is.True);
            Assert.That(state.Score, Is.EqualTo(3200));
            Assert.That(screen.Status.text, Does.Contain("鉴定成功：5").And.Contain("总分数：3200"));
            string[] expected = Enumerable.Repeat("wa001", 12).Concat(new[] { "wa036" }).ToArray();
            CollectionAssert.AreEqual(expected, scope.Sounds);
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            Assert.That(screen.IsOpen, Is.True);
            Assert.That(AppraisalNativeButton(screen, "放弃奖励并继续").gameObject.activeSelf, Is.True);
            Assert.That(Get<InventoryManager>().GetQuantity(6302), Is.Zero, "Failed reward delivery is atomic.");
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            CollectionAssert.AreEqual(expected, scope.Sounds);
            Pal3MiniGameSoundsSetQuantity(6301, int.MaxValue - 1);
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<InventoryManager>().GetQuantity(6301), Is.EqualTo(int.MaxValue));
            foreach (int itemId in Enumerable.Range(6302, 4))
                Assert.That(Get<InventoryManager>().GetQuantity(itemId), Is.EqualTo(1));
            Assert.That(Get<IUserVariableStore<ushort, int>>().Get(0xFFFD), Is.EqualTo(1));
            screen.Advance(0, new MiniGameInput { Primary = true });
            CollectionAssert.AreEqual(expected, scope.Sounds);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3MiniGameSoundsSelectionConfirmsOnceAndWrongAnswerReportsFailureBeforeConfirmation()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            const int seed = 77;
            var answers = new System.Random(seed);
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, seed);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return AppraisalNativeStart(screen);
            AppraisalState state = AppraisalNativeSession(screen).State;
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Previous = true });
            Assert.That(state.SelectedSide, Is.Zero);
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Next = true });
            Assert.That(state.SelectedSide, Is.EqualTo(1));
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Next = true });
            Assert.That(state.SelectedSide, Is.EqualTo(-1));
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
            int correct = answers.Next(0, 2);
            AppraisalNativeButton(screen, "Answer " + correct).onClick.Invoke();
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing), "The native result button selects rather than directly answering.");
            Assert.That(state.CompletedMask, Is.Zero);
            Assert.That(AppraisalNativeButton(screen, "Confirm appraisal").gameObject.activeSelf, Is.True);
            AppraisalNativeButton(screen, "Confirm appraisal").onClick.Invoke();
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.CorrectAcknowledgement));
            CollectionAssert.AreEqual(Enumerable.Repeat("wa001", 7).ToArray(), scope.Sounds);
            yield return AppraisalNativeAck(screen);
            yield return AppraisalNativeAnswer(screen, 1 - answers.Next(0, 2));
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.FailedAcknowledgement));
            string[] expected = Enumerable.Repeat("wa001", 8).Concat(new[] { "wa034", "wa001" }).ToArray();
            CollectionAssert.AreEqual(expected, scope.Sounds, "The actual wrong judgement reports failure before the confirming Yes sound.");
            yield return AppraisalNativeAck(screen);
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Result));
            Assert.That(state.Success, Is.False);
            Assert.That(state.SuccessfulMask, Is.EqualTo(1));
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            Assert.That(screen.IsOpen, Is.False);
            CollectionAssert.AreEqual(expected, scope.Sounds);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3MiniGameSoundsTimeoutAndCancelDoNotInventWrongAnswerOrSuccessSounds()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            Get<MiniGameHost>().Runtime.Context.Options.AppraisalSeconds = 1f;
            foreach (bool cancel in new[] { false, true })
            {
                scope.Sounds.Clear();
                MiniGameScreen screen = Pal3MiniGameSoundsOpen(false, 82);
                yield return Pal3MiniGameSoundsReady(screen);
                yield return AppraisalNativeStart(screen);
                AppraisalState state = AppraisalNativeSession(screen).State;
                if (cancel)
                    yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Cancel = true });
                else
                {
                    // Dev nominal1 scales clock by60; each binary1/16 callback exceeds a native second.
                    // Re-arm between accepted callbacks: no private clock writes or one-delta shortcut.
                    for (int accepted = 1; accepted <= 61; accepted++)
                    {
                        yield return Pal3MiniGameSoundsFrame(screen, .0625f);
                        if (accepted <= 60)
                        {
                            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Comparing));
                            Assert.That(state.RemainingSeconds, Is.EqualTo(60 - accepted));
                            yield return Pal3MiniGameSoundsFrame(screen);
                        }
                    }
                }
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Result));
                Assert.That(state.Success, Is.False);
                CollectionAssert.AreEqual(new[] { "wa001", "wa001" }, scope.Sounds, "Study/Begin only; neither timeout nor Cancel is a judged wrong answer.");
                yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(Get<IUserVariableStore<ushort, int>>().Get(0xFFFD), Is.EqualTo(-1));
                CollectionAssert.AreEqual(new[] { "wa001", "wa001" }, scope.Sounds);
                AssertQaAudioMuted();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator Pal3MiniGameSoundsSkiActualOverlapCollectsOnceAndSettlementDoesNotRepeatPickup()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            Get<MiniGameHost>().Runtime.Context.Options.SkiSpeedScale = .01f; // Controlled contact/feedback clock fixture, not a natural speed claim.
            Pal3MiniGameSoundsSetQuantity(6019, 0);
            MiniGameScreen screen = Pal3MiniGameSoundsOpen(true, 412);
            yield return Pal3MiniGameSoundsReady(screen);
            yield return SkiNativeBegin(screen);
            SkiSession session = SkiNativeSession(screen);
            var models = (GameObject[])Field(session, "_treasureModels");
            Assert.That(models[0].GetComponentsInChildren<MeshFilter>(true).Any(filter => filter.sharedMesh != null), Is.True);
            Assert.That(session.State.Collected, Is.Empty);
            yield return SkiNativeCollectFirstByRealOverlap(screen);
            CollectionAssert.AreEqual(new[] { 6019 }, session.State.Collected);
            CollectionAssert.AreEqual(new[] { "wa006" }, scope.Sounds);
            SkiNativeAssertPickupVisible(screen, 6019);
            Assert.That(session.State.CollectionAlpha(0), Is.EqualTo(1));
            yield return Pal3MiniGameSoundsFrame(screen, 1.75f);
            float faded = session.State.CollectionAlpha(0);
            Assert.That(faded, Is.GreaterThan(0).And.LessThan(1));
            SkiNativeAssertPickupVisible(screen, 6019);
            // Re-show the same installed item and restore actual contact. Never write collected/finished/won.
            MiniGameModelStage.SetVisible(models[0], true);
            Pal3MiniGameSoundsSetSkiPosition(screen, 0);
            Bounds item = SkiMotionFirstTreasureLocal(screen);
            Assert.That(SkiMotionActorWorld(screen).Intersects(new Bounds(item.center + models[0].transform.position, item.size)), Is.True);
            yield return Pal3MiniGameSoundsFrame(screen, .001f);
            Assert.That(SkiMotionActorWorld(screen).Intersects(new Bounds(item.center + models[0].transform.position, item.size)), Is.True,
                "Duplicate silence must exercise actual current-action header collision against the same real POL.");
            CollectionAssert.AreEqual(new[] { 6019 }, session.State.Collected);
            CollectionAssert.AreEqual(new[] { "wa006" }, scope.Sounds);
            Assert.That(session.State.CollectionAlpha(0), Is.LessThanOrEqualTo(faded), "Repeated contact must not restart the visible native pickup feedback.");
            SkiNativeAssertPickupVisible(screen, 6019);
            yield return SkiNativeReachControlledFinish(screen);
            yield return SkiNativeShowResult(screen);
            Assert.That(screen.Status.text, Does.StartWith(SkiNativeText(screen, 246) + SkiNativeText(screen, 188)));
            CollectionAssert.AreEqual(new[] { "wa006" }, scope.Sounds);
            yield return SkiNativeResultReady(screen);
            yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Primary = true });
            Assert.That(screen.IsOpen, Is.False);
            Assert.That(Get<MiniGameHost>().Current, Is.Null);
            Assert.That(Get<InventoryManager>().GetQuantity(6019), Is.EqualTo(1));
            screen.Advance(0f, new MiniGameInput { Primary = true });
            Assert.That(Get<InventoryManager>().GetQuantity(6019), Is.EqualTo(1));
            CollectionAssert.AreEqual(new[] { "wa006" }, scope.Sounds);
            AssertQaAudioMuted();
        }

    }
}
#endif
