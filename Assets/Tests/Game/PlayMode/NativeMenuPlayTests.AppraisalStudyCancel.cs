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
    using Core.Command.SceCommands;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Dialogue;
    using GameSystems.MiniGames;
    using MiniGames;
    using NUnit.Framework;
    using Script;
    using Script.Waiter;
    using Settings;
    using State;
    using Scene;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalStudyExitRequiresAnExplicitDecisionWhileStartedCancelStillConsumes()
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
                yield return Pal3MiniGameSoundsFrame(screen);
                Assert.That(screen.IsOpen, Is.True);
                Assert.That(AppraisalNativeButton(screen, "继续观摩").isActiveAndEnabled, Is.True);
                Assert.That(variables.Get(AppraisalNativeScriptOwner.Marker), Is.Zero);
                screen.Advance(0f, new MiniGameInput { Primary = true });
                Assert.That(screen.IsOpen, Is.True, "The default decision continues studying.");
                Assert.That(AppraisalNativeButton(screen, "继续观摩").isActiveAndEnabled, Is.False);
                Assert.That(state.StudyZoomed, Is.False, "Confirming Continue must not also select the model underneath.");
                screen.Advance(0f, new MiniGameInput { Cancel = true });
                screen.Advance(0f, new MiniGameInput { Cancel = true, Primary = true });
                Assert.That(screen.IsOpen, Is.True, "Repeated Cancel dismisses the prompt without leaving appraisal.");
                yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Cancel = true });
                yield return null;
                AppraisalNativeButton(screen, "退出鉴定").onClick.Invoke();
                yield return Wait(() => variables.Get(AppraisalNativeScriptOwner.Marker) == 20,
                    "only explicit exit releases the waiting SCE104 script");
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(host.Current, Is.Null);
                Assert.That(state.Mode, Is.EqualTo(AppraisalMode.Study),
                    "Unzoomed Study exit must close directly without entering Result.");
                Assert.That(variables.Get(0xFFFC), Is.Zero, "Study cancel must not mark AppraisalStarted.");
                Assert.That(variables.Get(0xFFFD), Is.Zero, "Study cancel must not write AppraisalResult -1.");
                Assert.That(Get<AppraisalsMiniGame>().GetResult(), Is.False);
                CollectionAssert.AreEquivalent(itemsBefore, inventory.GetAllItems());
            }

            // This controlled owner verifies result semantics, not natural story re-entry.
            // Once Begin is invoked, confirmed Cancel must enter Result, write -1 on Claim, and consume the formal opportunity.
            Assert.That(Get<GameStateManager>().TryGoToState(GameState.Gameplay), Is.True);
            host.OpenNativeFrame(() => Pal3.Instance.Execute(new MiniGameStartAppraisalsCommand()));
            MiniGameScreen started = host.Current;
            Assert.That(started, Is.Not.Null);
            started.Canvas.GetComponent<MiniGameDriver>().enabled = false;
            yield return Pal3MiniGameSoundsReady(started);
            yield return AppraisalNativeStart(started);
            Assert.That(variables.Get(0xFFFC), Is.EqualTo(1));
            var startedView = AppraisalNativeView(started);
            var startedState = AppraisalNativeSession(started).State;
            startedView.ComparisonTargets[1].onClick.Invoke();
            AppraisalNativeButton(started, "返回").onClick.Invoke();
            Assert.That(startedView.ComparisonTargets[0].gameObject.activeInHierarchy, Is.False);
            Assert.That(AppraisalNativeButton(started, "继续观摩").isActiveAndEnabled, Is.True);
            yield return Pal3MiniGameSoundsFrame(started, 20f, new MiniGameInput { Alternate = true, Buy = true });
            Assert.That(startedState.RemainingSeconds, Is.EqualTo(60));
            Assert.That(startedState.MagnifiersRemaining, Is.EqualTo(3));
            Assert.That(variables.Get(0xFFFD), Is.Zero);
            yield return Pal3MiniGameSoundsFrame(started, input: new MiniGameInput { Primary = true });
            Assert.That(startedView.ComparisonTargets[0].gameObject.activeInHierarchy, Is.True);
            Assert.That(startedState.SelectedSide, Is.EqualTo(1));
            Assert.That(startedState.RemainingSeconds, Is.EqualTo(60));
            Assert.That(startedState.Mode, Is.EqualTo(AppraisalMode.Comparing));
            yield return AppraisalNativeEnd(started);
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
        public IEnumerator AppraisalActualZhaoWenchangStoryWaitsForExplicitStudyExitBeforeAdvancing()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            var scripts = Get<ScriptManager>();
            var variables = Get<IUserVariableStore<ushort, int>>();
            var host = Get<MiniGameHost>();
            variables.Set(32768, 10202);
            variables.Set(0xFFFC, 0);
            variables.Set(0xFFFD, 0);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "yn02"));
            yield return null;
            Call(scripts, "ClearScripts");
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 17, 12));
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("q01", "yn02"), Is.True);
            var file = (Core.DataReader.Sce.SceFile)Field(scripts, "_currentSceFile");
            Assert.That(file.ScriptBlocks[1003].Description, Does.Contain("赵文昌"));
            // Start the shipped NPC script from offset zero, including its camera, pose and dialogue setup.
            Assert.That(scripts.TryAddScript(1003, false, out PalScriptRunner runner), Is.True);
            var dialogue = Get<DialogueManager>();
            string Describe()
            {
                long offset = runner.IsCompleted ? -1 : ((Core.DataReader.SafeBinaryReader)Field(runner, "_scriptDataReader")).Position;
                string waiters = string.Join(",", ((IEnumerable)Field(runner, "_waiters")).Cast<object>().Select(waiter => waiter.GetType().Name));
                int queued = ((ICollection)Field(dialogue, "_dialogueRenderQueue")).Count;
                return $"offset={offset} waiters=[{waiters}] queuedDialogue={queued} global={variables.Get(32768)} state={Get<GameStateManager>().GetCurrentState()}";
            }
            IEnumerator WaitStory(Func<bool> complete, string phase)
            {
                float deadline = Time.realtimeSinceStartup + 45;
                float nextLog = Time.realtimeSinceStartup;
                while (!complete() && Time.realtimeSinceStartup < deadline)
                {
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    if (Time.realtimeSinceStartup >= nextLog)
                    {
                        Debug.Log($"[Appraisal story] {phase}: {Describe()}");
                        nextLog = Time.realtimeSinceStartup + 5;
                    }
                    yield return null;
                }
                Debug.Log($"[Appraisal story] {phase} completed={complete()}: {Describe()}");
                Assert.That(complete(), Is.True, phase + ": " + Describe());
            }
            try
            {
                yield return WaitStory(() => host.Current is { IsReady: true }, "actual Q01/1003 enters appraisal");
                MiniGameScreen screen = host.Current;
                screen.Canvas.GetComponent<MiniGameDriver>().enabled = false;
                Assert.That(runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);
                screen.Advance(0f, new MiniGameInput { Cancel = true });
                yield return null;
                Assert.That(variables.Get(32768), Is.EqualTo(10202));
                Assert.That(runner.IsWaitingFor((IScriptRunnerWaiter)Field(host, "_waiter")), Is.True);
                screen.Advance(0f, new MiniGameInput { Primary = true });
                Assert.That(screen.IsOpen, Is.True);
                Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.False);
                yield return Pal3MiniGameSoundsFrame(screen, input: new MiniGameInput { Cancel = true });
                yield return null;
                screen.Advance(0f, new MiniGameInput { Direction = Vector2.right, Primary = true });
                Assert.That(screen.IsOpen, Is.False);
                yield return WaitStory(() => variables.Get(32768) == 10300, "actual one-time appraisal story continues after explicit exit");
                Assert.That(variables.Get(0xFFFC), Is.Zero);
                Assert.That(variables.Get(0xFFFD), Is.Zero);
                Assert.That(host.Current, Is.Null);
            }
            finally
            {
                host.Current?.Dispose();
                Call(scripts, "ClearScripts");
            }
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator AppraisalExitPointerToKeyboardAndGamepadUsesOnlyTheSessionDecision()
        {
            yield return BootAndEnter();
            using var scope = new Pal3MiniGameSoundScope();
            using var devices = new AppraisalNativeDevices();
            Keyboard keyboard = CreateTestDevice<Keyboard>();
            try
            {
                var variables = Get<IUserVariableStore<ushort, int>>();
                variables.Set(0xFFFC, 0);
                variables.Set(0xFFFD, 0);
                using var owner = new AppraisalNativeScriptOwner();
                var host = Get<MiniGameHost>();
                yield return Wait(() => host.Current is { IsReady: true }, "formal appraisal ready for device handoff");
                MiniGameScreen screen = host.Current;
                Assert.That(screen.Canvas.GetComponent<MiniGameDriver>().enabled, Is.True);
                IEnumerator DragOffExit()
                {
                    yield return AppraisalNativeUiReady();
                    var exit = AppraisalNativeButton(screen, "退出鉴定");
                    Vector2 point = AppraisalNativePoint(exit);
                    var hits = new List<RaycastResult>();
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
                    Assert.That(hits.Count, Is.GreaterThan(0));
                    Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(exit), "Exit must own the actual pointer raycast.");
                    yield return AppraisalNativeMouse(devices.Mouse, point, false);
                    yield return AppraisalNativeMouse(devices.Mouse, point, true);
                    Assert.That((bool)Call(exit, "IsPressed"), Is.True, "The real InputSystem mouse down must reach Exit.");
                    Assert.That(exit.navigation.mode, Is.EqualTo(Navigation.Mode.None));
                    Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null,
                        "Unity Selectable deliberately does not select a Navigation.None button on pointer down.");
                    yield return AppraisalNativeMouse(devices.Mouse, point + Vector2.up * 120, true);
                    yield return AppraisalNativeMouse(devices.Mouse, point + Vector2.up * 120, false);
                    Assert.That(screen.IsOpen, Is.True);
                    Assert.That(AppraisalNativeButton(screen, "继续观摩").isActiveAndEnabled, Is.True);
                }

                screen.Advance(0f, new MiniGameInput { Cancel = true });
                yield return DragOffExit();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
                yield return null;
                yield return null;
                Assert.That(screen.IsOpen, Is.True, "Enter must accept the session's default Continue, not pointer-selected Exit.");
                Assert.That(AppraisalNativeButton(screen, "继续观摩").isActiveAndEnabled, Is.False);
                Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.False);
                Assert.That(variables.Get(AppraisalNativeScriptOwner.Marker), Is.Zero);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;

                screen.Advance(0f, new MiniGameInput { Cancel = true });
                yield return DragOffExit();
                InputSystem.QueueStateEvent(devices.Pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
                yield return null;
                Assert.That(screen.IsOpen, Is.True, "Gamepad A must also accept Continue after pointer handoff.");
                Assert.That(AppraisalNativeButton(screen, "继续观摩").isActiveAndEnabled, Is.False);
                Assert.That(AppraisalNativeSession(screen).State.StudyZoomed, Is.False);
                Assert.That(variables.Get(AppraisalNativeScriptOwner.Marker), Is.Zero);
                InputSystem.QueueStateEvent(devices.Pad, new GamepadState());
                yield return null;

                screen.Advance(0f, new MiniGameInput { Cancel = true });
                yield return AppraisalNativeUiReady();
                Vector2 exitPoint = AppraisalNativePoint(AppraisalNativeButton(screen, "退出鉴定"));
                yield return AppraisalNativeMouse(devices.Mouse, exitPoint, false);
                yield return AppraisalNativeMouse(devices.Mouse, exitPoint, true);
                yield return AppraisalNativeMouse(devices.Mouse, exitPoint, false);
                yield return Wait(() => variables.Get(AppraisalNativeScriptOwner.Marker) == 20,
                    "an intentional pointer click still exits and releases the script owner");
                Assert.That(screen.IsOpen, Is.False);
                Assert.That(host.Current, Is.Null);
                Assert.That(variables.Get(0xFFFC), Is.Zero);
                Assert.That(variables.Get(0xFFFD), Is.Zero);
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
            }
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
