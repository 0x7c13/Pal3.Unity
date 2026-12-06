// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalStudyUnzoomedCancelClosesWithoutResultOrConsumingOpportunityWhileStartedCancelConsumes()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            var host = Get<MiniGameHost>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            var inventory = Get<InventoryManager>();
            var itemsBefore = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            variables.Set(0xFFFC, 0);
            variables.Set(0xFFFD, 0);

            using (var owner = new AppraisalNativeScriptOwner())
            {
                yield return Wait(() => host.Current is { IsReady: true }, "formal SCE104 opens appraisal in Study");
                MiniGameScreen screen = host.Current;
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                AppraisalState state = AppraisalNativeSession(screen).State;
                AppraisalPresentation view = AppraisalNativeView(screen);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
                Assert.That(state.StudyZoomed, Is.False);
                Assert.That(owner.Runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);

                view.StudyTargets[2].onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
                Assert.That(state.StudyZoomed, Is.True);

                AppraisalNativeButton(screen, "返回").onClick.Invoke();
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(screen.IsOpen, Is.True, "Cancel while zoomed in Study must return to Study overview.");
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
                Assert.That(state.StudyZoomed, Is.False);
                Assert.That(variables.Get(AppraisalNativeScriptOwner.Marker), Is.Zero);

                AppraisalNativeButton(screen, "返回").onClick.Invoke();
                yield return Wait(() => variables.Get(AppraisalNativeScriptOwner.Marker) == 20,
                    "closing from unzoomed Study releases the waiting SCE104 script");
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(host.Current, Is.Null);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study),
                    "Unzoomed Study exit must close directly without entering Result.");
                Assert.That(variables.Get(0xFFFC), Is.Zero, "Study cancel must not mark AppraisalStarted.");
                Assert.That(variables.Get(0xFFFD), Is.Zero, "Study cancel must not write AppraisalResult -1.");
                Assert.That(Get<AppraisalsMiniGame>().GetResult(), Is.False);
                CollectionAssert.AreEquivalent(itemsBefore, inventory.GetAllItems());
            }

            // Re-entry must still be allowed after unzoomed Study exit; also verify controller/Esc Cancel path.
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
            MiniGameScreen second = host.Current;
            Assert.That(second, Is.Not.Null, "Formal appraisal opportunity must remain open after Study cancel.");
            second.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            yield return Pal3MiniGameSoundsReady(second);
            AppraisalState secondState = AppraisalNativeSession(second).State;
            second.Advance(0f, new MiniGameInput { Cancel = true });
            Assert.That(second.IsOpen, Is.False);
            Assert.That(host.Current, Is.Null);
            Assert.That(secondState.Mode, Is.EqualTo(AppraisalMode.Study));
            Assert.That(variables.Get(0xFFFC), Is.Zero);
            Assert.That(variables.Get(0xFFFD), Is.Zero);

            // Once Begin is invoked, Cancel must enter Result, write -1 on Claim, and consume the formal opportunity.
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
            MiniGameScreen started = host.Current;
            Assert.That(started, Is.Not.Null);
            started.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            yield return Pal3MiniGameSoundsReady(started);
            yield return AppraisalNativeStart(started);
            Assert.That(variables.Get(0xFFFC), Is.EqualTo(1));
            yield return Pal3MiniGameSoundsFrame(started, input: new MiniGameInput { Cancel = true });
            Assert.That(started.IsOpen, Is.True);
            Assert.That(AppraisalNativeSession(started).State.Mode, Is.EqualTo(AppraisalMode.Result));
            AppraisalNativeButton(started, "Claim appraisal result").onClick.Invoke();
            Assert.That(started.IsOpen, Is.False);
            Assert.That(host.Current, Is.Null);
            Assert.That(variables.Get(0xFFFC), Is.EqualTo(1));
            Assert.That(variables.Get(0xFFFD), Is.EqualTo(-1));

            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
            Assert.That(host.Current, Is.Null, "Started and canceled formal appraisal must consume the one-time entry.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalTitleReplayUnzoomedStudyCancelReturnsToTitleSelectionWithoutRewards()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var itemsBefore = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Appraisal);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            Call(menu, "ShowNativeTitleReplays");
            yield return Activate(ButtonFor("古董鉴定"), "pad");
            yield return Activate(ButtonFor("开始游戏"), "pad");
            MiniGameRuntimeHost runtime = menu.TitleReplays.Runtime;
            MiniGameScreen screen = runtime.Current;
            yield return Wait(() => screen.IsReady, "title appraisal ready");
            screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            AppraisalState state = AppraisalNativeSession(screen).State;
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
            Assert.That(state.StudyZoomed, Is.False);

            screen.Advance(0f, new MiniGameInput { Cancel = true });
            yield return Wait(() => menu.TitleReplays.Active == null && menu.IsOpen,
                "single unzoomed Study cancel in Title Replay returns to menu");
            Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study));
            Assert.That(View().Title, Is.EqualTo("把臂同游"));
            Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
            CollectionAssert.AreEquivalent(itemsBefore, inventory.GetAllItems());
            AssertQaAudioMuted();
        }
    }
}
#endif
