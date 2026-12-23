// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using BattleEditor;
    using CameraManager = global::Pal3.Game.Camera.CameraManager;
    using System.IO;
    using System.Collections;
    using System.Collections.Generic;
    using GameSystems.Team;
    using GameSystems.Special;
    using GameSystems.Inventory;
    using GameSystems.Trading;
    using Script;
    using UI;
    using UnityEngine.UI;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using BattleHudIntentKind = global::Pal3.Battle.Presentation.BattleHudIntentKind;
    using Finger = UnityEngine.InputSystem.EnhancedTouch.Finger;
    using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
    using Scene.SceneObjects;
    using System.Linq;
    using Actor.Controllers;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.DataReader.Sce;
    using Core.Contract.Enums;
    using Engine.Extensions;
    using Engine.Navigation;
    using Engine.Services;
    using GamePlay;
    using Input;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Scene;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TangjiabaoFlightLeavesPlayerAtLandingUntilTheyApproachXuejian()
        {
            yield return BootAndEnter();
            var variables = Get<IUserVariableStore<ushort, int>>();
            variables.Set(32768, 121200);
            variables.Set(32784, 0);
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(131, isWorldMapScript: true), Is.True);
            yield return Wait(() => Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("q05", "q05") == true &&
                scripts.GetNumberOfRunningScripts() == 0, "Tangjiabao flight and entry scripts finish");

            var scene = Get<SceneManager>().GetCurrentScene();
            var player = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(player.GetTilePosition(), Is.EqualTo(new Vector2Int(61, 307)));
            Assert.That(scene.GetActor(13).IsActive && scene.GetActor(1).IsActive, Is.True);
            Assert.That(variables.Get(32784), Is.Zero);

            // Start just outside object 59 and cross its boundary with a normal tap.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 28, 130));
            yield return null;
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            var destination = scene.GetTilemap().GetWorldPosition(new Vector2Int(28, 127), 0);
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var canvas = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
            try
            {
                Assert.That(player.MoveToTapPoint(new()
                {
                    [0] = (destination, false)
                }, false), Is.True);
                yield return Wait(() => canvas.alpha > .9f, "approaching Tang Heng and Xuejian starts dialogue");
                Assert.That(player.GetTilePosition(), Is.EqualTo(new Vector2Int(29, 132)));
            }
            finally
            {
                Call(scripts, "ClearScripts");
                dialogue.Execute(new ResetGameStateCommand());
            }
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GaoYongKeepsHisScriptedIdleAfterTalking()
        {
            yield return BootAndEnter();
            Get<IUserVariableStore<ushort, int>>().Set(32768, 50300);
            var scene = SceneStorageLoad("q07", "n02");
            var scripts = Get<ScriptManager>();
            Assert.That(scripts.AddScript(1505), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Gao Yong's entry script finishes");

            var entity = scene.GetActorGameEntity(11);
            var action = entity.GetComponent<ActorActionController>();
            Assert.That(scene.GetActor(11).GetScriptId(), Is.EqualTo(1007));
            Assert.That(action.GetCurrentAction(), Is.EqualTo("z1"));
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));

            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            bool finished = false;
            IEnumerator Interact()
            {
                yield return (IEnumerator)Call(Get<PlayerGamePlayManager>(), "InteractWithActorAsync", 11, entity);
                finished = true;
            }

            Pal3.Instance.StartCoroutine(Interact());
            yield return Wait(() =>
            {
                Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                return finished;
            }, "Gao Yong finishes speaking");
            Assert.That(action.GetCurrentAction(), Is.EqualTo("z1"));
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScriptedIdleReplacesThePausedScenePose()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q04", "nn03y");
            var entity = scene.GetActorGameEntity(13);
            var action = entity.GetComponent<ActorActionController>();
            var controller = entity.GetComponent<ActorController>();
            Pal3.Instance.Execute(new ActorActivateCommand(13, 1));
            Assert.That(action.GetCurrentAction(), Is.EqualTo("c12"));
            Pal3.Instance.Execute(new ActorPerformActionCommand(13, "c01", -1));
            Pal3.Instance.Execute(new ActorActivateCommand(13, 0));
            Pal3.Instance.Execute(new ActorActivateCommand(13, 1));
            Assert.That(action.GetCurrentAction(), Is.EqualTo("c01"));
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));

            using var capture = new WaiterCapture();
            Pal3.Instance.Execute(new ActorPerformActionCommand(13, "c01", 1));
            var waiter = capture.LastWaiter;
            Assert.That(waiter, Is.Not.Null);
            yield return Wait(() => !waiter.ShouldWait(), "finite idle finishes");
            Assert.That(controller.GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.None));
            Assert.That(action.GetCurrentAction(), Is.EqualTo("c01"));
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StoryNpcKeepsRunningScriptLoopAcrossVisibilityChangesUntilStopped()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q12", "q12");
            const int id = 12;
            const string pose = "04";
#elif PAL3A
            // M19/2003 and 2005 alternate the beast and Xing Xuan twice during dialogue.
            var scene = SceneStorageLoad("m19", "4");
            const int id = 26;
            const string pose = "j01";
#endif
            var actor = scene.GetActor(id);
            var action = scene.GetActorGameEntity(id).GetComponent<ActorActionController>();
            Pal3.Instance.Execute(new ActorActivateCommand(id, 1));
            Pal3.Instance.Execute(new ActorPerformActionCommand(id, pose, -1));
            Assert.That(action.GetCurrentAction(), Is.EqualTo(pose));
            for (int i = 0; i < 2; i++)
            {
                Pal3.Instance.Execute(new ActorActivateCommand(id, 0));
                Assert.That(action.GetCurrentAction(), Is.Empty);
                Pal3.Instance.Execute(new ActorActivateCommand(id, 0));
                yield return null;
                Pal3.Instance.Execute(new ActorActivateCommand(id, 1));
                Assert.That(action.GetCurrentAction(), Is.EqualTo(pose));
                Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
            }

            Pal3.Instance.Execute(new ActorActivateCommand(id, 0));
            Pal3.Instance.Execute(new ActorStopActionCommand(id));
            Pal3.Instance.Execute(new ActorActivateCommand(id, 1));
            Assert.That(action.GetCurrentAction(), Is.EqualTo(actor.GetIdleAction()).IgnoreCase);

            Pal3.Instance.Execute(new ActorPerformActionCommand(id, pose, -1));
            Pal3.Instance.Execute(new ActorActivateCommand(id, 0));
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(id));
            Pal3.Instance.Execute(new ActorActivateCommand(id, 1));
            Assert.That(action.GetCurrentAction(), Is.EqualTo(actor.GetIdleAction()).IgnoreCase);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StoryNpcFinishesFiniteScriptActionAfterLeavingScenePose()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q17", "q17");
            const string gesture = "c04";
#elif PAL3A
            // Q04/2016, Wang Pengxu apologizes after the night conversation.
            var scene = SceneStorageLoad("q04", "nn03y");
            const string gesture = "c09";
#endif
            const int id = 13;
            var npc = scene.GetActorGameEntity(id);
            var controller = npc.GetComponent<ActorController>();
            var action = npc.GetComponent<ActorActionController>();
            Pal3.Instance.Execute(new ActorActivateCommand(id, 1));
            Assert.That(controller.GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.Hold));
            using var capture = new WaiterCapture();
            Pal3.Instance.Execute(new ActorPerformActionCommand(id, gesture, 1));
            Assert.That(action.GetCurrentAction(), Is.EqualTo(gesture));
            var waiter = capture.LastWaiter;
            Assert.That(waiter, Is.Not.Null);
            yield return Wait(() => !waiter.ShouldWait(), "NPC finishes scripted gesture");
            Assert.That(action.IsCurrentActionIdleAction(), Is.True, action.GetCurrentAction());
            Assert.That(controller.GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.None));

            Pal3.Instance.Execute(new ActorAutoStandCommand(id, 0));
            Pal3.Instance.Execute(new ActorPerformActionCommand(id, gesture, 1));
            var frozen = capture.LastWaiter;
            Assert.That(frozen, Is.Not.SameAs(waiter));
            yield return Wait(() => !frozen.ShouldWait(), "explicitly held final frame");
            Assert.That(action.GetCurrentAction(), Is.EqualTo(gesture));
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(id));
            Assert.That(action.CurrentActionLoopCount, Is.EqualTo(-1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StandReleasesScenePoseAcrossNpcReactivation()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q17", "n04");
#elif PAL3A
            var scene = SceneStorageLoad("q01", "n07a");
#endif
            var npc = scene.GetActorGameEntity(11);
            var controller = npc.GetComponent<ActorController>();
            var action = npc.GetComponent<ActorActionController>();
            Assert.That(controller.GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.Hold));
            Pal3.Instance.Execute(new ActorActivateCommand(11, 1));
            Assert.That(action.GetCurrentAction(), Is.EqualTo(controller.GetActor().GetInitAction()).IgnoreCase);
            Pal3.Instance.Execute(new ActorStopActionAndStandCommand(11));
            Assert.That(action.IsCurrentActionIdleAction(), Is.True);
            Pal3.Instance.Execute(new ActorActivateCommand(11, 0));
            Pal3.Instance.Execute(new ActorActivateCommand(11, 1));
            Assert.That(controller.GetCurrentBehaviour(), Is.EqualTo(ActorBehaviourType.None));
            Assert.That(action.IsCurrentActionIdleAction(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator HiddenMainActorDefersPosesWithoutWaitingOrRendering()
        {
            yield return BootAndEnter();
            int id = Get<PlayerActorManager>().GetPlayerActorId();
            var scene = Get<SceneManager>().GetCurrentScene();
            var entity = scene.GetActorGameEntity(id);
            var actor = entity.GetComponent<ActorController>();
            var action = entity.GetComponent<ActorActionController>();
            string pose = scene.GetActor(id).GetMovementAction(MovementMode.Walk);
            foreach (int count in new[] { 1, 0, -1, -2 })
            {
                actor.IsActive = false;
                action.Execute(new ActorPerformActionCommand(id, pose, count));
                Assert.That(action.GetCurrentAction(), Is.Empty, $"Hidden action {count}");
                Assert.That(typeof(ActorActionController).GetField("_currentActionWaiter", Members).GetValue(action), Is.Null);
                actor.IsActive = true;
                Assert.That(action.GetCurrentAction(), Is.EqualTo(count < 0 ? pose : scene.GetActor(id).GetIdleAction()).IgnoreCase);
                Assert.That(action.CurrentActionLoopCount, Is.EqualTo(count == -2 ? -2 : -1));
                Assert.That(typeof(ActorActionController).GetField("_currentActionWaiter", Members).GetValue(action), Is.Null);
            }
            // A new one-shot supersedes the old loop even when neither can render.
            actor.IsActive = false;
            action.Execute(new ActorPerformActionCommand(id, pose, -1));
            action.Execute(new ActorPerformActionCommand(id, pose, 1));
            actor.IsActive = true;
            Assert.That(action.IsCurrentActionIdleAction(), Is.True);

            actor.IsActive = false;
            action.Execute(new ActorPerformActionCommand(id, pose, -1));
            Pal3.Instance.Execute(new ActorStopActionCommand(id));
            actor.IsActive = true;
            Assert.That(action.IsCurrentActionIdleAction(), Is.True);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator HiddenNpcWithMainActorModelDoesNotQueueAPose()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = SceneStorageLoad("q08", "qn10");
            const int id = 12;
#elif PAL3A
            var scene = SceneStorageLoad("m19", "4");
            const int id = 23;
#endif
            var entity = scene.GetActorGameEntity(id);
            var action = entity.GetComponent<ActorActionController>();
            var npc = scene.GetActor(id);
            Assert.That(npc.Info.Type, Is.EqualTo(ActorType.StoryNpc));
            Assert.That(npc.IsMainActor(), Is.True, "The NPC uses a protagonist model.");
            entity.GetComponent<ActorController>().IsActive = false;
            string pose = npc.GetMovementAction(MovementMode.Walk);
            foreach (int count in new[] { 1, -1, -2 })
            {
                action.Execute(new ActorPerformActionCommand(id, pose, count));
                Assert.That(action.GetCurrentAction(), Is.Empty);
                Assert.That(typeof(ActorActionController).GetField("_pendingPose", Members).GetValue(action), Is.Null);
                Assert.That(typeof(ActorActionController).GetField("_currentActionWaiter", Members).GetValue(action), Is.Null);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator HiddenActorFadesOwnIndependentWaiters()
        {
            yield return BootAndEnter();
            int id = Get<PlayerActorManager>().GetPlayerActorId();
            var entity = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(id);
            var actor = entity.GetComponent<ActorController>();
            var action = entity.GetComponent<ActorActionController>();
            var field = typeof(ActorActionController).GetField("_fadeWaiter", Members);
            actor.IsActive = false;
            action.Execute(new ActorFadeOutCommand(id));
            var first = (Script.Waiter.WaitUntilCanceled)field.GetValue(action);
            Assert.That(first, Is.Not.Null);
            action.Execute(new ActorFadeInCommand(id));
            var second = (Script.Waiter.WaitUntilCanceled)field.GetValue(action);
            Assert.That(first.ShouldWait(), Is.False);
            Assert.That(second.ShouldWait(), Is.True);
            Assert.That(action.GetCurrentAction(), Is.Empty);
            Assert.That(actor.IsActive, Is.False);
            GameTimeProvider clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            double start = clock.TimeSinceStartup;
            try
            {
                clock.PauseRequested = () => true;
                yield return new WaitForSecondsRealtime(.2f);
                Assert.That(clock.TimeSinceStartup, Is.EqualTo(start));
                Assert.That(second.ShouldWait(), Is.True);
            }
            finally
            {
                clock.PauseRequested = previousPause;
            }

            yield return Wait(() => !second.ShouldWait(), "hidden fade finishes in game time");
            Assert.That(clock.TimeSinceStartup - start, Is.GreaterThanOrEqualTo(5d));
            Assert.That(actor.IsActive, Is.False);
            action.Execute(new ActorFadeOutCommand(id));
            var third = (Script.Waiter.WaitUntilCanceled)field.GetValue(action);
            Assert.That(third.ShouldWait(), Is.True);
            actor.IsActive = false;
            Assert.That(third.ShouldWait(), Is.False);
            actor.IsActive = true;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceRestoresGamepadFocusAfterInputChange()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            var input = Get<InputManager>();
            var touch = CreateTestDevice<Touchscreen>();
            var pad = CreateTestDevice<Gamepad>();
            using var capture = new WaiterCapture();
            try
            {
                input.RecordActiveDevice(touch);
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "确定", "返回" }));
                var waiter = capture.LastWaiter;
                EventSystem.current.SetSelectedGameObject(null);
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                input.RecordActiveDevice(pad);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                dialogue.Update(0f);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                var first = rows.First().GetComponentInChildren<Button>();
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(first.gameObject));
                Assert.That(waiter.ShouldWait(), Is.True);

                var second = rows.Last().GetComponentInChildren<Button>();
                second.Select();
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                dialogue.Update(0f);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(second.gameObject));
                yield return null;
                ExecuteEvents.Execute(second.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                Assert.That(waiter.ShouldWait(), Is.False);
                Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(1));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceIgnoresClicksWhileWorldIsPaused() =>
            CheckPausedDialogueButton(head: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FloatingHeadDialogueIgnoresClicksWhileWorldIsPaused() =>
            CheckPausedDialogueButton(head: true);

        private IEnumerator CheckPausedDialogueButton(bool head)
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            using var capture = new WaiterCapture();
            try
            {
                if (head)
                    Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(0, "气泡"));
                else
                    Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续" }));
                yield return null;
                var waiter = capture.LastWaiter;
                var target = head ? (GameObject)Field(dialogue, "_headCanvas") :
                    ((List<GameObject>)Field(dialogue, "_selectionButtons")).Single();
                var button = target.GetComponentInChildren<Button>();
                clock.PauseRequested = () => true;
                button.onClick.Invoke();
                Assert.That(waiter.ShouldWait(), Is.True, "Paused button must not release the script.");
                clock.PauseRequested = previousPause;
                button.onClick.Invoke();
                Assert.That(waiter.ShouldWait(), Is.False);
            }
            finally
            {
                clock.PauseRequested = previousPause;
                dialogue.Execute(new ResetGameStateCommand());
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceQueuedTextDoesNotTakeInputFromPausedUi()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            var clock = GameTimeProvider.Instance;
            Func<bool> previousPause = clock.PauseRequested;
            try
            {
                Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("等待菜单关闭"));
                clock.PauseRequested = () => true;
                Assert.That(states.TryGoToState(GameState.UI), Is.True);
                dialogue.Update(0f);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                clock.PauseRequested = previousPause;
                dialogue.Update(0f);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
            }
            finally
            {
                clock.PauseRequested = previousPause;
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FloatingHeadDialogueProtectsExternalCutsceneUntilClosed() =>
            ProtectExternalCutsceneWithBubble(fromUi: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FloatingHeadDialoguePreservesExternalCutsceneThroughUi() =>
            ProtectExternalCutsceneWithBubble(fromUi: true);

        private IEnumerator ProtectExternalCutsceneWithBubble(bool fromUi)
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            try
            {
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                if (fromUi)
                    Assert.That(states.TryGoToState(GameState.UI), Is.True);
                Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(0, "气泡"));
                states.Execute(new ScriptFinishedRunningNotification(60965, default));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                var canvas = (GameObject)Field(dialogue, "_headCanvas");
                canvas.GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceArrivingDuringFadeDoesNotRestoreOutgoingText() =>
            OpenChoiceDuringFade(closeImmediately: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceClosedDuringFadeReleasesOutgoingWaiterImmediately() =>
            OpenChoiceDuringFade(closeImmediately: true);

        private IEnumerator OpenChoiceDuringFade(bool closeImmediately)
        {
            yield return BootAndEnter();
            using var capture = new WaiterCapture();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            try
            {
                var background = (Image)Field(dialogue, "_dialogueBackgroundImage");
                Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("即将关闭"));
                var outgoing = capture.LastWaiter;
                yield return Wait(() => (bool)Field(dialogue, "_trackingReactionTime"), "timed dialogue starts");
                dialogue.Update(5f);
                while ((bool)Field(dialogue, "_trackingReactionTime"))
                    yield return null;
                Assert.That(background.enabled, Is.True, "The choice must arrive during the closing animation.");
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续" }));
                Assert.That(background.enabled, Is.False);
                var panel = (RectTransform)((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).transform;
                Vector2 position = panel.anchoredPosition;
                if (!closeImmediately)
                    yield return null;
                Assert.That(panel.anchoredPosition, Is.EqualTo(position));
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                rows.Single().GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(outgoing.ShouldWait(), Is.False);
                Assert.That(((CanvasGroup)Field(dialogue, "_dialogueCanvasGroup")).alpha, Is.Zero);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceDoesNotEndAnExternalCutscene()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            try
            {
                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续" }));
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                rows.Single().GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(rows, Is.Empty);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceWaitsForAnOverlappingHeadBubble() =>
            FinishChoiceAndBubble(GameState.Gameplay);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceAndBubblePreserveExternalCutscene() =>
            FinishChoiceAndBubble(GameState.Cutscene);

        private IEnumerator FinishChoiceAndBubble(GameState initialState)
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            using var capture = new WaiterCapture();
            try
            {
                Assert.That(states.TryGoToState(initialState), Is.True);
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续" }));
                Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(0, "气泡"));
                var bubble = capture.LastWaiter;
                yield return null;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                rows.Single().GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(bubble.ShouldWait(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                var canvas = (GameObject)Field(dialogue, "_headCanvas");
                canvas.GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(bubble.ShouldWait(), Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(initialState));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StandaloneDialogueStartedFromUiProtectsItsCutscene()
        {
            yield return BootAndEnter();
            var states = Get<GameStateManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            try
            {
                Assert.That(states.TryGoToState(GameState.UI), Is.True);
                Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("独立对白"));
                yield return Wait(() => (bool)Field(dialogue, "_trackingReactionTime"), "timed dialogue starts");
                states.Execute(new ScriptFinishedRunningNotification(60965, default));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                dialogue.Update(5f);
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay, "dialogue returns control");
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceSurvivesConcurrentPlayerInputCommands()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            var scripts = Get<ScriptManager>();
            var file = (SceFile)Field(scripts, "_currentSceFile");
            const uint id = 60965;
            file.ScriptBlocks.Add(id, DialogueCommandBlock(id, 65));
            try
            {
                Assert.That(scripts.TryAddScript(id, false, out var runner), Is.True);
                scripts.Update(0f);
                Assert.That(Field(dialogue, "_selectionOwner"), Is.SameAs(runner));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                yield return null;
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                rows.Single().GetComponentInChildren<Button>().onClick.Invoke();
                yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "choice script resumes");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            finally
            {
                file.ScriptBlocks.Remove(id);
                Call(scripts, "ClearScripts");
                dialogue.Execute(new ResetGameStateCommand());
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelingStandaloneDialogueReturnsControlWithoutAChoice() =>
            CancelStandaloneDialogue(false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelingStandaloneDialogueBeforeItsFirstFrameReleasesTheCutscene() =>
            CancelStandaloneDialogue(true);

        private IEnumerator CancelStandaloneDialogue(bool beforeFirstFrame)
        {
            yield return BootAndEnter();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var file = (SceFile)Field(scripts, "_currentSceFile");
            const uint id = 60966;
            using var capture = new WaiterCapture();
            file.ScriptBlocks.Add(id, DialogueCommandBlock(id, 62));
            try
            {
                Assert.That(scripts.TryAddScript(id, false, out _), Is.True);
                if (beforeFirstFrame)
                    Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                scripts.Update(0f);
                if (!beforeFirstFrame)
                    dialogue.Update(0f);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                scripts.CancelScriptsWaitingFor(capture.LastWaiter);
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            finally
            {
                file.ScriptBlocks.Remove(id);
                Call(scripts, "ClearScripts");
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MultiPageDialogueHoldsScriptThroughLastConfirmation()
        {
            yield return BootAndEnter();
            var scripts = Get<ScriptManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            var file = (SceFile)Field(scripts, "_currentSceFile");
            const uint id = 60977;
            var block = DialogueCommandBlock(id, 62);
            var bytes = System.Text.Encoding.ASCII.GetBytes(@"Hero:\nA\nB\nC\nD\nE" + "\0");
            block.ScriptData = new byte[] { 62, 0, 0, 0, (byte)bytes.Length, 0 }.Concat(bytes).ToArray();
            file.ScriptBlocks.Add(id, block);
            try
            {
                Assert.That(scripts.TryAddScript(id, false, out var runner), Is.True);
                foreach (string page in new[] { "Hero:\nA\nB", "Hero:\nC\nD", "Hero:\nE" })
                {
                    yield return Wait(() => (string)Field(dialogue, "_pageText") == page &&
                        (bool)Field(dialogue, "_isDialogueRenderingAnimationInProgress"), "typing " + page);
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                    yield return Wait(() => (string)Field(dialogue, "_visibleDialogueText") == page, "complete page");
                    Assert.That(runner.IsCompleted, Is.False);
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                }
                yield return Wait(() => runner.IsCompleted && states.GetCurrentState() == GameState.Gameplay, "last page releases script");
            }
            finally
            {
                file.ScriptBlocks.Remove(id);
                Call(scripts, "ClearScripts");
                dialogue.Execute(new ResetGameStateCommand());
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StandaloneDialogueKeepsControlWhenAnotherScriptFinishes()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            try
            {
                Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("独立对白"));
                yield return Wait(() => (bool)Field(dialogue, "_trackingReactionTime"), "timed dialogue starts");
                states.Execute(new ScriptFinishedRunningNotification(60965, default));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                dialogue.Update(5f);
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay, "timed dialogue returns control");
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceAndStarForestSceneLeaveCanFinishInEitherOrder()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            try
            {
                foreach (bool leaveFirst in new[] { true, false })
                {
                    Assert.That(dialogue.TryQueueStarForestDialogue("星森"), Is.True);
                    states.Execute(new ScriptFinishedRunningNotification(60965, default));
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    dialogue.Update(0f);
                    Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续" }));
                    var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                    if (leaveFirst)
                    {
                        dialogue.Execute(new SceneLeavingCurrentSceneNotification());
                        Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                    }

                    rows.Single().GetComponentInChildren<Button>().onClick.Invoke();
                    if (!leaveFirst)
                    {
                        Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                        dialogue.Execute(new SceneLeavingCurrentSceneNotification());
                    }
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                    Assert.That(dialogue.HasStarForestDialogue, Is.False);
                    Assert.That(rows, Is.Empty);
                }
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CanceledDialogueChoiceReturnsControlToGameplay()
        {
            yield return CancelDialogueChoice(GameState.Gameplay);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CanceledDialogueChoiceAfterCutsceneReturnsControlToGameplay()
        {
            yield return CancelDialogueChoice(GameState.Cutscene);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelingDialogueChoiceThenItsSeparateTextScriptReleasesControl()
        {
            yield return CancelDialogueChoice(GameState.Gameplay, withText: true);
        }

        private static SceScriptBlock DialogueCommandBlock(uint id, byte opcode) => new()
        {
            Id = id,
            Description = "Single dialogue command",
            // Text takes a single string. Choices use a list with one typed string.
            ScriptData = opcode == 62
                ? new byte[] { 62, 0, 0, 0, 2, 0, 65, 0 }
                : new byte[] { 65, 0, 0, 0, 1, 0, 3, 2, 0, 65, 0 },
            UserVariables = Array.Empty<SceUserVarInfo>(),
        };

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelingDialogueChoiceBeforeItsQueuedTextReleasesControl()
        {
            yield return CancelDialogueChoice(GameState.Gameplay, queueText: true);
        }

        private IEnumerator CancelDialogueChoice(GameState initialState, bool withText = false, bool queueText = false)
        {
            yield return BootAndEnter();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
            var file = (SceFile)Field(scripts, "_currentSceFile");
            const uint id = 60965;
            const uint textId = 60966;
            using var capture = new WaiterCapture();
            file.ScriptBlocks.Add(id, DialogueCommandBlock(id, 65));
            try
            {
                Assert.That(states.TryGoToState(initialState), Is.True);
                Script.Waiter.IScriptRunnerWaiter textWaiter = null;
                if (withText)
                {
                    file.ScriptBlocks.Add(textId, DialogueCommandBlock(textId, 62));
                    Assert.That(scripts.TryAddScript(textId, false, out _), Is.True);
                    scripts.Update(0f);
                    textWaiter = capture.LastWaiter;
                    dialogue.Update(0f);
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                }
                Assert.That(scripts.TryAddScript(id, false, out var runner), Is.True);
                scripts.Update(0f);
                var waiter = capture.LastWaiter;
                Assert.That(Field(dialogue, "_selectionOwner"), Is.SameAs(runner));
                Assert.That(waiter.ShouldWait(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                if (queueText)
                {
                    file.ScriptBlocks.Add(textId, DialogueCommandBlock(textId, 62));
                    Assert.That(scripts.TryAddScript(textId, false, out _), Is.True);
                    scripts.Update(0f);
                    textWaiter = capture.LastWaiter;
                    Assert.That(textWaiter, Is.Not.SameAs(waiter));
                }
                if (withText)
                    states.Execute(new PlayerEnableInputCommand(0));
                scripts.CancelScriptsWaitingFor(waiter);
                if (textWaiter != null)
                {
                    Assert.That(textWaiter.ShouldWait(), Is.True);
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    scripts.CancelScriptsWaitingFor(textWaiter);
                }
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.Zero);
                Assert.That(waiter.ShouldWait(), Is.False);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That((List<GameObject>)Field(dialogue, "_selectionButtons"), Is.Empty);
            }
            finally
            {
                file.ScriptBlocks.Remove(id);
                if (withText || queueText)
                    file.ScriptBlocks.Remove(textId);
                Call(scripts, "ClearScripts");
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceReplacementSurvivesOriginalScriptCompletion()
        {
            yield return FinishChoiceScript(true);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceScriptCannotReleaseControlDuringIndependentText()
        {
            yield return FinishChoiceScript(false);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceReplacementAfterInputChangeReturnsControl()
        {
            yield return FinishChoiceScript(true, disableInput: true);
        }

        private IEnumerator FinishChoiceScript(bool replace, bool disableInput = false)
        {
            yield return BootAndEnter();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var file = (SceFile)Field(scripts, "_currentSceFile");
            const uint id = 60965;
            file.ScriptBlocks.Add(id, DialogueCommandBlock(id, 65));
            try
            {
                if (!replace)
                {
                    Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("独立对白"));
                    yield return Wait(() => (bool)Field(dialogue, "_trackingReactionTime"), "timed dialogue starts");
                }

                Assert.That(scripts.TryAddScript(id, false, out var runner), Is.True);
                scripts.Update(0f);
                Assert.That(Field(dialogue, "_selectionOwner"), Is.SameAs(runner));
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                if (disableInput)
                {
                    Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                }
                if (replace)
                    Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续" }));
                else
                    rows.Single().GetComponentInChildren<Button>().onClick.Invoke();

                yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "first choice script completes");
                Assert.That(states.GetCurrentState(), Is.EqualTo(replace ? GameState.UI : GameState.Cutscene));
                if (replace)
                    rows.Single().GetComponentInChildren<Button>().onClick.Invoke();
                else
                    dialogue.Update(5f);
                yield return Wait(() => states.GetCurrentState() == GameState.Gameplay, "choice and text released control");
                Assert.That(rows, Is.Empty);
            }
            finally
            {
                file.ScriptBlocks.Remove(id);
                Call(scripts, "ClearScripts");
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceClosedBeforeTimeoutKeepsControlUntilTheTextFinishes()
        {
            yield return CloseChoiceDuringDialogue(false);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceWaitsForQueuedTextBeforeRestoringGameplay()
        {
            yield return CloseChoiceDuringDialogue(true);
        }

        private IEnumerator CloseChoiceDuringDialogue(bool queueAnother)
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            GameState previous = states.GetCurrentState();
            try
            {
                Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("限时对白"));
                yield return Wait(() => (bool)Field(dialogue, "_trackingReactionTime"), "timed dialogue starts");
                if (queueAnother)
                    Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("下一段对白"));
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续" }));
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                rows.Single().GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                dialogue.Update(5f);
                if (queueAnother)
                {
                    yield return Wait(() => (bool)Field(dialogue, "_trackingReactionTime") &&
                        (double)Field(dialogue, "_reactionElapsed") < 5, "next dialogue starts");
                    Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                    dialogue.Update(5f);
                }
                var background = (Image)Field(dialogue, "_dialogueBackgroundImage");
                yield return Wait(() => !background.enabled, "last timed dialogue closes");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(previous);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueClosingKeepsPendingChoicesVisible()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            GameState previous = states.GetCurrentState();
            try
            {
                var group = (CanvasGroup)Field(dialogue, "_dialogueCanvasGroup");
                var background = (Image)Field(dialogue, "_dialogueBackgroundImage");
                Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("限时对白"));
                yield return Wait(() => (bool)Field(dialogue, "_trackingReactionTime"), "timed dialogue starts");
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "继续", "返回" }));
                var waiter = (Script.Waiter.WaitUntilCanceled)Field(dialogue, "_selectionWaiter");
                Vector3 position = group.transform.localPosition;
                dialogue.Update(5f);
                yield return Wait(() =>
                {
                    Assert.That(group.alpha, Is.EqualTo(1f), "The outgoing dialogue must not fade pending choices.");
                    Assert.That(group.transform.localPosition, Is.EqualTo(position));
                    return !background.enabled;
                }, "timed dialogue finishes");
                Assert.That(waiter.ShouldWait(), Is.True);
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                rows.Last().GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(waiter.ShouldWait(), Is.False);
                Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(1));
                Assert.That(group.alpha, Is.Zero);
                Assert.That(states.GetCurrentState(), Is.EqualTo(previous));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(previous);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EmojiSizeStaysFixedAndSweatSitsLowerWhenZooming()
        {
            yield return BootAndEnter();
            int id = Get<PlayerActorManager>().GetPlayerActorId();
            var actor = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(id).GetComponent<ActorActionController>();
            var overlay = Get<CameraManager>().SceneOverlay;
            var camera = UnityEngine.Camera.main;
            float fov = camera.fieldOfView;
            try
            {
                actor.PerformAction("c01", overwrite: true);
                actor.Execute(new ActorShowEmojiCommand(id, 2));
                Canvas.ForceUpdateCanvases();
                var shock = overlay.Find("Emoji_Shock").GetComponent<Image>();
                var bounds = actor.GetComponent<Rendering.Renderer.Mv3ModelRenderer>().NativeBounds;
                Vector3 head = actor.transform.TransformPoint(Vector3.up * bounds.size.y);
#if PAL3A
                head.y += .05f;
#endif
                Vector2 size = new Vector2(25f, 57f) * Mathf.Min(overlay.rect.width / 800f, overlay.rect.height / 600f);
                Assert.That(shock.rectTransform.rect.size, Is.EqualTo(size));
                Assert.That(shock.raycastTarget, Is.False);

                camera.fieldOfView = fov * 1.5f;
                Canvas.ForceUpdateCanvases();
                Assert.That(shock.rectTransform.rect.size, Is.EqualTo(size));
                Assert.That(Vector2.Distance(shock.transform.position, camera.WorldToScreenPoint(head)), Is.LessThan(1f));

                actor.Execute(new ActorShowEmojiCommand(id, 7));
                Canvas.ForceUpdateCanvases();
                var sweat = overlay.Find("Emoji_Sweat");
                Assert.That(Vector2.Distance(sweat.position, camera.WorldToScreenPoint(head - Vector3.up)), Is.LessThan(1f));
            }
            finally
            {
                camera.fieldOfView = fov;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ReplacingOrDisablingAnEmojiReleasesOnlyItsOwnWaiter()
        {
            yield return BootAndEnter();
            int id = Get<PlayerActorManager>().GetPlayerActorId();
            var controller = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(id).GetComponent<ActorActionController>();
            var overlay = Get<CameraManager>().SceneOverlay;
            var field = typeof(ActorActionController).GetField("_emojiWaiter", Members);
            bool enabled = controller.enabled;
            try
            {
                controller.Execute(new ActorShowEmojiCommand(id, 2));
                Assert.That(overlay.Find("Emoji_Shock"), Is.Not.Null);
                var first = (Script.Waiter.WaitUntilCanceled)field.GetValue(controller);
                Assert.That(first.ShouldWait(), Is.True);
                controller.Execute(new ActorShowEmojiCommand(id, 3));
                var second = (Script.Waiter.WaitUntilCanceled)field.GetValue(controller);
                Assert.That(first.ShouldWait(), Is.False);
                yield return null;
                Assert.That(second.ShouldWait(), Is.True);
                Assert.That(overlay.Find("Emoji_Shock"), Is.Null);
                Assert.That(overlay.Find("Emoji_Doubt"), Is.Not.Null);
                controller.enabled = false;
                Assert.That(second.ShouldWait(), Is.False);
                yield return null;
                Assert.That(overlay.Find("Emoji_Doubt"), Is.Null);
            }
            finally
            {
                controller.enabled = false;
                controller.enabled = enabled;
                if (enabled)
                    controller.GetComponent<ActorController>().IsActive = true;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ReplacingOpenChoicesReleasesWaiterAndRetainsOriginalReturnState()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var states = Get<GameStateManager>();
            GameState previous = states.GetCurrentState();
            try
            {
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "旧" }));
                var old = (Script.Waiter.WaitUntilCanceled)Field(dialogue, "_selectionWaiter");
                var rows = (List<GameObject>)Field(dialogue, "_selectionButtons");
                var stale = rows.Single().GetComponentInChildren<Button>();
                dialogue.Execute(new DialogueAddSelectionsCommand(Array.Empty<object>()));
                Assert.That(old.ShouldWait(), Is.True, "An empty request must not replace a live choice.");
                Assert.That(rows.Single().GetComponentInChildren<Button>(), Is.SameAs(stale));
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "甲", "乙" }));
                var current = (Script.Waiter.WaitUntilCanceled)Field(dialogue, "_selectionWaiter");
                Assert.That(rows.Count, Is.EqualTo(2));
                Assert.That(old.ShouldWait(), Is.False);
                stale.onClick.Invoke();
                Assert.That(current.ShouldWait(), Is.True);
                yield return null;
                rows.Last().GetComponentInChildren<Button>().onClick.Invoke();
                Assert.That(current.ShouldWait(), Is.False);
                Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(1));
                Assert.That(states.GetCurrentState(), Is.EqualTo(previous));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(previous);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator StationaryTrapWaitsForPlayerControlAndDoesNotRequireAnotherStep()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m06", "2");
            var tile = new Vector2Int(213, 36);
            const string destination = "3";
#elif PAL3A
            var scene = ObjectMovementLoad("m16", "1");
            var tile = new Vector2Int(80, 11);
            const string destination = "2";
#endif
            Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile.x, tile.y));
            yield return null;
            yield return null;
            var scenes = Get<SceneManager>();
            Assert.That(scenes.GetCurrentScene(), Is.SameAs(scene));
            var player = scene.GetActorGameEntity(0);
            Assert.That(Get<PlayerActorManager>().IsPlayerInputEnabled(), Is.False);
            Assert.That(Get<PlayerActorManager>().LastKnownTilePosition, Is.EqualTo(tile));
            Assert.That(scene.FindTrap(0, tile, player.Transform.Position), Is.Not.Null);
            Assert.That(player.GetComponent<Rigidbody>().useGravity, Is.False);

            var city = scene.GetSceneInfo().CityName;
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
#if PAL3
            Assert.That(Call(Get<PlayerGamePlayManager>(), "CanJumpFromCurrentTile"), Is.False);
#endif
            yield return Wait(() => scenes.GetCurrentScene()?.GetSceneInfo().Is(city, destination) == true,
                "standing on a trap when control returns");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TrapContactUsesNativeEdgesAndLeavesASafeJumpLanding()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m06", "2");
            var map = scene.GetTilemap();
            // Jump area 52 was written after traps 10–13. It owns their shared tiles.
            var takeoff = new Vector2Int(198, 36);
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, takeoff.x, takeoff.y));
            Assert.That(scene.FindTrap(0, takeoff, map.GetWorldPosition(takeoff, 0)), Is.Null);
            Assert.That(Call(Get<PlayerGamePlayManager>(), "CanJumpFromCurrentTile"), Is.True);
            yield return null;
            Assert.That(Call(Get<PlayerGamePlayManager>(), "CanJumpFromCurrentTile"), Is.True);
            var edge = new Vector2Int(207, 36);
            Assert.That(scene.FindTrap(0, edge, map.GetWorldPosition(edge, 0)), Is.Null);
            var next = new Vector2Int(208, 36);
            Assert.That(scene.FindTrap(0, next, map.GetWorldPosition(next, 0)), Is.SameAs(scene.GetSceneObject(10)));
            var corner = new Vector2Int(213, 39);
            Vector3 point = map.GetWorldPosition(corner, 0);
            var outward = new Vector3(-.25f, 0f, .25f);
            Assert.That(scene.FindTrap(0, corner, point + outward), Is.Null);
            Assert.That(scene.FindTrap(0, corner, point - outward), Is.SameAs(scene.GetSceneObject(10)));
            var start = map.GetWorldPosition(new Vector2Int(200, 36), 0);
            var landing = PlayerGamePlayManager.FindJumpLanding(scene, 0, start, Vector3.right);
            Assert.That(landing.layer, Is.Zero);
            Assert.That(map.GetTilePosition(landing.position, 0), Is.EqualTo(takeoff));
#elif PAL3A
            var scene = ObjectMovementLoad("m16", "1");
            var corner = new Vector2Int(295, 26);
            Vector3 point = scene.GetTilemap().GetWorldPosition(corner, 0);
            Assert.That(scene.FindTrap(0, corner, point), Is.SameAs(scene.GetSceneObject(3)));
            Assert.That(scene.FindTrap(0, corner, point - Vector3.up * 7f.ToUnityDistance()), Is.Null);
            Assert.That(scene.FindTrap(1, corner, point), Is.Null);
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator AnimatedBillboardCanInitializeInactiveAndResumeWithCameraPitch()
        {
            yield return BootAndEnter();
            var host = new GameObject("Inactive billboard");
            try
            {
                host.SetActive(false);
                var billboard = host.AddComponent<Engine.Renderer.AnimatedBillboardRenderer>();
                billboard.Init(Get<Data.GameResourceProvider>().GetJumpIndicatorSprites(), 4f, followCameraPitch: true);
                for (int i = 0; i < 2; i++)
                {
                    host.SetActive(true);
                    billboard.StartAnimation();
                    yield return null;
                    yield return null;
                    Assert.That(host.GetComponent<SpriteRenderer>().sprite, Is.Not.Null);
                    Assert.That(Vector3.Dot(host.transform.forward, UnityEngine.Camera.main.transform.forward), Is.GreaterThan(.99f));
                    host.SetActive(false);
                    yield return null;
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
            }
        }

        private static InteractionContext MechanismContact(GameScene scene, int id, bool direct = false) => new()
        {
            CurrentScene = scene,
            InitObjectId = id,
            StartedByPlayer = direct,
            PlayerActorGameEntity = scene.GetActorGameEntity(0),
        };

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator AnningInnTransformationLightsTheFloorWithoutBlowingOutTheImage()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("q07", "n07a");
            var resources = Get<Data.GameResourceProvider>();
            if (!resources.GetMaterialManager().UsesToonRendering)
                Assert.Ignore("Requires toon lighting.");
            var restore = Get<CameraManager>().BeginManualView(38f);
            Effect.Runtime.EffectPlayer player = null;
            try
            {
                Pal3.Instance.Execute(new PlayerEnableInputCommand(0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 11, 8));
                Pal3.Instance.Execute(new ActorActivateCommand(2, 1));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(2, 10, 10));
                Pal3.Instance.Execute(new LongKuiSwitchModeCommand(1));
                Pal3.Instance.Execute(new ActorLookAtActorCommand(2, 11));
                yield return null;
                yield return null;

                var camera = UnityEngine.Camera.main;
                var target = scene.GetActorGameEntity(2).Transform.Position + Vector3.up * 1.35f;
                camera.transform.position = target + new Vector3(-6f, 4f, 9f);
                camera.transform.LookAt(target);
                Pal3.Instance.Execute(new EffectAttachToActorCommand(2));
                Pal3.Instance.Execute(new EffectPlayCommand(255));
                player = GameObject.Find("Effect 255").GetComponent<Effect.Runtime.EffectPlayer>();
                player.AutoAdvance = false;
                for (int frame = 1; frame <= 100; frame++)
                {
                    player.AdvanceFrame(1f / 60);
                    if (frame == 30)
                        Pal3.Instance.Execute(new LongKuiSwitchModeCommand(0));
                }
                player.Render(camera);
                yield return null;
                var pixels = ScreenEffectsPlayTests.CaptureCamera(camera, "inn-transformation");
                // Keep the same blue costume and pose in both captures. The
                // costume change alone would otherwise count as blue light.
                player.gameObject.SetActive(false);
                var baseline = ScreenEffectsPlayTests.CaptureCamera(camera, "inn-baseline");
                static bool White(Color32 p) => p.r >= 250 && p.g >= 250 && p.b >= 250;
                int clipped = 0, glow = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    Color32 p = pixels[i];
                    if (White(p) && !White(baseline[i]))
                        clipped++;
                    if (p.b > baseline[i].b + 40 && p.b > p.r + 15)
                        glow++;
                }
                Assert.That(clipped, Is.LessThan(pixels.Length / 200));
                Assert.That(glow, Is.GreaterThan(1000));
            }
            finally
            {
                if (player != null)
                {
                    player.gameObject.SetActive(true);
                    player.AutoAdvance = true;
                }
                restore();
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MechanismSpecialClearPersistsNativeUseAndIgnoresReplacedModels()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var scene = ObjectMovementLoad("m01", "2");
            var target = scene.GetSceneObject(4);
            var pending = target.InteractAsync(MechanismContact(scene, 4, true));
            Assert.That(pending.MoveNext(), Is.True);
            scene.DeactivateSceneObject(4);
            scene.ActivateSceneObject(4);
            Assert.That(pending.MoveNext(), Is.False);
            Assert.That(target.IsActivated, Is.True);
            Assert.That(target.ObjectInfo.Times, Is.EqualTo(1));
            yield return target.InteractAsync(MechanismContact(scene, 4, true));
            Assert.That(target.IsActivated, Is.False);
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            var state = snapshot.World.Single(x => x.City == "m01" && x.Scene == "2" && x.Id == 4).State;
            Assert.That(state.TimesCount, Is.Zero);
            Assert.That(state.ScriptActivated ?? 0, Is.Zero);
            Assert.That(slots.Write(99, snapshot, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "special switch restore");
            scene = Get<SceneManager>().GetCurrentScene();
            target = scene.GetSceneObject(4);
            Assert.That(target.IsActivated, Is.False);
            Assert.That(target.ObjectInfo.InitActive, Is.Zero);
            Assert.That(target.ObjectInfo.ScriptActivated, Is.Zero);
            Assert.That(target.ObjectInfo.Times, Is.Zero);
            scene.ActivateSceneObject(4);
            Assert.That(target.IsDirectlyInteractable(0f), Is.False);
            Assert.That(target.InteractAsync(MechanismContact(scene, 4, true)).MoveNext(), Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismDrainDisposalOpensTheCurrentRoomAndPreservesNativeTimes()
        {
            yield return BootAndEnter();
            foreach (var (city, room, id, source) in new[] { ("m01", "1", 22, 8), ("m09", "2", 33, 15) })
            {
                var scene = ObjectMovementLoad(city, room);
                var water = scene.GetSceneObject(id);
                byte uses = water.ObjectInfo.Times;
                var drain = water.InteractAsync(MechanismContact(scene, source));
                Assert.That(drain.MoveNext(), Is.True);
                ((IDisposable)drain).Dispose();
                Assert.That(water.IsActivated, Is.False);
                Assert.That(water.ObjectInfo.Times, Is.EqualTo(uses));
                Assert.That(water.ObjectInfo.ScriptActivated, Is.Zero);
                scene = ObjectMovementLoad(city, room);
                water = scene.GetSceneObject(id);
                Assert.That(water.IsActivated, Is.False);
                Assert.That(water.ObjectInfo.InitActive, Is.Zero);
                Assert.That(water.ObjectInfo.Times, Is.EqualTo(uses));
                Assert.That(water.ObjectInfo.ScriptActivated, Is.Zero);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismGateDisposalReleasesUnspentHandleAndOpensSpentGate()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m15", "2");
            var handle = scene.GetSceneObject(7);
            var pending = handle.InteractAsync(MechanismContact(scene, 7, true));
            Assert.That(pending.MoveNext(), Is.True);
            ((IDisposable)pending).Dispose();
            Assert.That(handle.IsDirectlyInteractable(0f), Is.True);
            Assert.That(handle.ObjectInfo.Times, Is.EqualTo(1));

            var gate = scene.GetSceneObject(6);
            var run = PlayerGamePlayManager.RunInteractionAsync(
                handle.InteractAsync(MechanismContact(scene, 7, true)), () => false);
            while (gate.ObjectInfo.Times != 0 && run.MoveNext())
                yield return run.Current;
            ((IDisposable)run).Dispose();
            yield return null;
            Assert.That(handle.ObjectInfo.Times, Is.Zero);
            Assert.That(gate.ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(gate.GetGameEntity().GetComponent<Scene.SceneObjects.Common.SceneObjectMeshCollider>() == null, Is.True);
            Assert.That((bool)Field(Get<CameraManager>(), "_cameraFollowPlayer"), Is.True);
            scene = ObjectMovementLoad("m15", "2");
            Assert.That(scene.GetSceneObject(7).ObjectInfo.Times, Is.Zero);
            Assert.That(scene.GetSceneObject(6).ObjectInfo.SwitchState, Is.EqualTo(1));
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismElementSpentEffectsKeepNativeActivationAcrossReload()
        {
            yield return BootAndEnter();
            foreach (var (city, room, sourceId, effectId) in new[] { ("m05", "1", 20, 245), ("m06", "2", 35, 93) })
            {
                var scene = ObjectMovementLoad(city, room);
                var source = scene.GetSceneObject(sourceId);
                Assert.That(source.ObjectInfo.EffectModelType, Is.EqualTo(effectId));
                Assert.That(scene.GetSceneObject(effectId).IsActivated, Is.True);
                var routine = source.InteractAsync(MechanismContact(scene, sourceId, true));
                yield return SuccessfulMechanismRoll(routine);
                var run = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
                if (source.ObjectInfo.Times != 0)
                    yield return routine.Current;
                while (source.ObjectInfo.Times != 0 && run.MoveNext())
                    yield return run.Current;
                ((IDisposable)run).Dispose();
                ((IDisposable)routine).Dispose();
                Assert.That(source.ObjectInfo.Times, Is.Zero);
                var effect = scene.GetSceneObject(effectId);
                Assert.That(effect.IsActivated, Is.False);
                Assert.That(effect.ObjectInfo.ScriptActivated, Is.Zero);
                var snapshot = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
                Get<SceneStateManager>().RestoreOverrides(snapshot.World);
                effect = ObjectMovementLoad(city, room).GetSceneObject(effectId);
                Assert.That(effect.IsActivated, Is.False);
                Assert.That(effect.ObjectInfo.InitActive, Is.Zero);
                Assert.That(effect.ObjectInfo.ScriptActivated, Is.Zero);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismElementScriptRetryFinishesSpentDoorWithoutClosingOpenDoor()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m20", "1");
            var first = (DoorObject)scene.GetSceneObject(3);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            Assert.That(first.ObjectInfo.Times, Is.Zero);
            Assert.That(first.NativeDoorCompleted, Is.False);
            scene = ObjectMovementLoad("m20", "1");
            first = (DoorObject)scene.GetSceneObject(3);
            var last = (DoorObject)scene.GetSceneObject(1);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            yield return Wait(() => first.NativeDoorCompleted && !first.HasNativeDoorAction, "resume interrupted door");
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(1));
            yield return Wait(() => last.NativeDoorCompleted && !last.HasNativeDoorAction, "last door");
            Assert.That(last.RuntimeNonBlocking, Is.True);

            // The 1301 runner may have outlived its canceled switch waiter.
            // Reissuing both 124 commands must leave both passages open.
            var routine = scene.GetSceneObject(2).InteractAsync(MechanismContact(scene, 2, true));
            yield return SuccessfulMechanismRoll(routine);
            yield return routine.Current;
            yield return routine;
            Assert.That(scene.GetSceneObject(2).ObjectInfo.Times, Is.Zero);
            Assert.That(first.RuntimeNonBlocking, Is.True);
            Assert.That(last.RuntimeNonBlocking, Is.True);
            Assert.That(last.HasNativeDoorAction, Is.False);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismElementScriptOnlySwitchRetriesWithoutKeepingHalfATurn()
        {
            yield return BootAndEnter();
            foreach (var (city, room, id) in new[] { ("m20", "1", 2), ("m12", "2", 7) })
            {
                var scene = ObjectMovementLoad(city, room);
                var source = scene.GetSceneObject(id);
                var rotation = source.GetGameEntity().Transform.Rotation;
                var routine = source.InteractAsync(MechanismContact(scene, id, true));
                yield return SuccessfulMechanismRoll(routine);
                var run = PlayerGamePlayManager.RunInteractionAsync((IEnumerator)routine.Current, () => false);
                for (int frame = 0; frame < 3; frame++)
                {
                    Assert.That(run.MoveNext(), Is.True);
                    yield return run.Current;
                }
                ((IDisposable)run).Dispose();
                ((IDisposable)routine).Dispose();
                Assert.That(source.IsDirectlyInteractable(0f), Is.True);
                Assert.That(Quaternion.Angle(source.GetGameEntity().Transform.Rotation, rotation), Is.LessThan(.1f));
                Assert.That(ObjectMovementSaved(scene, id).TimesCount ?? byte.MaxValue, Is.EqualTo(byte.MaxValue));
            }

            var maze = ObjectMovementLoad("m12", "2");
            var retry = maze.GetSceneObject(7).InteractAsync(MechanismContact(maze, 7, true));
            yield return SuccessfulMechanismRoll(retry);
            yield return retry.Current;
            yield return retry;
            maze = ObjectMovementLoad("m12", "2");
            Assert.That(maze.GetSceneObject(7).ObjectInfo.Times, Is.Zero);
            Assert.That(maze.GetSceneObject(6).IsActivated, Is.True);
            Assert.That(ObjectMovementSaved(maze, 7).GameBoxYRotation, Is.EqualTo(450f).Within(.001f));
            Assert.That(maze.GetSceneObject(7).ObjectInfo.GameBoxYRotation, Is.EqualTo(450f).Within(.001f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismElementDoorCanceledBeforeExitScriptCanRetryAfterReload()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m13", "5");
            var source = scene.GetSceneObject(9);
            var door = (DoorObject)scene.GetSceneObject(8);
            int experience = Get<PlayerProgressManager>().GetExperience(0);
            var routine = source.InteractAsync(MechanismContact(scene, 9, true));
            yield return SuccessfulMechanismRoll(routine);
            var opening = PlayerGamePlayManager.RunInteractionAsync((IEnumerator)routine.Current, () => false);
            while (!door.NativeDoorCompleted && opening.MoveNext())
                yield return opening.Current;
            ((IDisposable)opening).Dispose();
            ((IDisposable)routine).Dispose();
            Assert.That(door.NativeDoorCompleted, Is.True);
            Assert.That(scene.GetSceneObject(10).IsActivated, Is.False);
            Assert.That(Get<PlayerProgressManager>().GetExperience(0), Is.EqualTo(experience));
            Assert.That(source.IsDirectlyInteractable(0f), Is.True);
            var snapshot = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            Get<SceneStateManager>().RestoreOverrides(snapshot.World);
            scene = ObjectMovementLoad("m13", "5");
            source = scene.GetSceneObject(9);
            door = (DoorObject)scene.GetSceneObject(8);
            Assert.That(source.ObjectInfo.Times, Is.EqualTo(byte.MaxValue));
            Assert.That(door.ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(door.RuntimeNonBlocking, Is.True);

            routine = source.InteractAsync(MechanismContact(scene, 9, true));
            yield return SuccessfulMechanismRoll(routine);
            yield return routine.Current;
            yield return routine;
            Assert.That(scene.GetSceneObject(10).IsActivated, Is.True);
            Assert.That(door.RuntimeNonBlocking, Is.True);
            Assert.That(door.ObjectInfo.Times, Is.Zero);
            Assert.That(source.ObjectInfo.Times, Is.Zero);
            scene = ObjectMovementLoad("m13", "5");
            Assert.That(scene.GetSceneObject(10).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(9).ObjectInfo.Times, Is.Zero);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismElementBusyDoorRejectsAnotherRollBeforeRecordingTheAttempt()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m19", "2");
            var source = scene.GetSceneObject(30);
            var door = (DoorObject)scene.GetSceneObject(12);
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(12));
            Assert.That(door.HasNativeDoorAction, Is.True);
            Assert.That(source.InteractAsync(MechanismContact(scene, 30, true)).MoveNext(), Is.False);
            Get<SceneStateManager>().TryGetSceneObjectStateOverride("m19", "2", 30, out var saved);
            Assert.That(saved?.InteractionCount ?? 0, Is.Zero);
            Assert.That(source.ObjectInfo.Times, Is.EqualTo(byte.MaxValue));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MechanismElementDoorRetainsNativeAndScriptActivationSeparately()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m04", "1");
            var routine = scene.GetSceneObject(64).InteractAsync(MechanismContact(scene, 64, true));
            yield return SuccessfulMechanismRoll(routine);
            yield return routine.Current;
            yield return routine;
            scene = ObjectMovementLoad("m04", "1");
            Assert.That(scene.GetSceneObject(64).ObjectInfo.Times, Is.Zero);
            foreach (int id in new[] { 55, 56, 57 })
            {
                Assert.That(scene.GetSceneObject(id).IsActivated, Is.False);
                Assert.That(scene.GetSceneObject(id).ObjectInfo.ScriptActivated, Is.EqualTo(id == 55 ? 0 : 1));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismElementLadderReturnsCameraWhileDialogueIsStillOpen()
        {
            yield return BootAndEnter();
            var camera = Get<CameraManager>();
            var scene = ObjectMovementLoad("m01", "2");
            var source = scene.GetSceneObject(12);
            var ladder = scene.GetSceneObject(13);
            var routine = source.InteractAsync(MechanismContact(scene, 12, true));
            yield return SuccessfulMechanismRoll(routine);
            yield return routine.Current;
            var run = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
            try
            {
                while (!ladder.IsActivated && run.MoveNext())
                    yield return run.Current;
                Assert.That(ladder.IsActivated, Is.True);
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(ladder.ObjectInfo.GameBoxPosition.ToUnityPosition()));
                double start = Engine.Services.GameTimeProvider.Instance.TimeSinceStartup;
                while (Field(camera, "_fixedLookAtPoint") != null &&
                    Engine.Services.GameTimeProvider.Instance.TimeSinceStartup - start < 3 && run.MoveNext())
                    yield return run.Current;
                Assert.That(Engine.Services.GameTimeProvider.Instance.TimeSinceStartup - start, Is.InRange(1.35d, 2.3d));
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
                Assert.That(run.MoveNext(), Is.True, "The dialogue still owns input");
                Assert.That(source.ObjectInfo.Times, Is.Zero);
            }
            finally
            {
                ((IDisposable)run).Dispose();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismElementRetrySpendsRewardWithTheLadderAndSurvivesSlotLoad()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var progress = Get<PlayerProgressManager>();
            var scene = ObjectMovementLoad("m01", "2");
            var source = scene.GetSceneObject(15);
            int experience = progress.GetExperience(0);
            var routine = source.InteractAsync(MechanismContact(scene, 15, true));
            yield return SuccessfulMechanismRoll(routine);
            Assert.That(source.InteractAsync(MechanismContact(scene, 15, true)).MoveNext(), Is.False);
            var animation = PlayerGamePlayManager.RunInteractionAsync((IEnumerator)routine.Current, () => false);
            Assert.That(animation.MoveNext(), Is.True);
            yield return animation.Current;
            ((IDisposable)animation).Dispose();
            ((IDisposable)routine).Dispose();
            Assert.That(source.GetCvdModelRenderer().GetCurrentAnimationTime(), Is.EqualTo(0f).Within(.001f));
            Assert.That(progress.GetExperience(0), Is.EqualTo(experience));
            Assert.That(source.IsDirectlyInteractable(0f), Is.True);
            scene = ObjectMovementLoad("m01", "2");
            source = scene.GetSceneObject(15);
            Assert.That(scene.GetSceneObject(14).IsActivated, Is.False);
            Assert.That(source.ObjectInfo.Times, Is.EqualTo(byte.MaxValue));
            Assert.That(ObjectMovementSaved(scene, 15).InteractionCount, Is.EqualTo(1));

            routine = source.InteractAsync(MechanismContact(scene, 15, true));
            yield return SuccessfulMechanismRoll(routine);
            yield return routine.Current;
            yield return routine;
            Assert.That(scene.GetSceneObject(14).IsActivated, Is.True);
            Assert.That(source.ObjectInfo.Times, Is.Zero);
            var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            Assert.That(slots.Write(99, snapshot, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "element switch restore");
            scene = Get<SceneManager>().GetCurrentScene();
            var ladder = scene.GetSceneObject(14);
            Assert.That(ladder.IsActivated, Is.True);
            Assert.That(ladder.ObjectInfo.InitActive, Is.EqualTo(1));
            Assert.That(ladder.ObjectInfo.ScriptActivated, Is.Zero);
            var state = ObjectMovementSaved(scene, 15);
            Assert.That(state.TimesCount, Is.Zero);
            Assert.That(state.SwitchState, Is.Zero, "Two attempts have even parity.");
            Assert.That(state.InteractionCount, Is.EqualTo(2));
            Assert.That(state.InteractionAnimationCompleted, Is.True);

            state.InteractionAnimationCompleted = null;
            var legacy = ObjectMovementLoad("m01", "2").GetSceneObject(15).GetCvdModelRenderer();
            Assert.That(legacy.GetCurrentAnimationTime(), Is.EqualTo(legacy.GetDefaultAnimationDuration()).Within(.001f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismElementLastLightRevealsLadderWithoutPanningToTheTrigger()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m05", "1");
            foreach (int id in new[] { 24, 26, 27, 28 })
                scene.SetNativeMechanismActivation(scene.GetSceneObject(id), true);
            Assert.That(scene.GetSceneObject(2).IsActivated, Is.False);
            var source = scene.GetSceneObject(20);
            var routine = source.InteractAsync(MechanismContact(scene, 20, true));
            yield return SuccessfulMechanismRoll(routine);
            var run = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
            yield return routine.Current;
            var camera = Get<CameraManager>();
            while (Field(camera, "_fixedLookAtPoint") == null && run.MoveNext())
                yield return run.Current;
            Assert.That(scene.GetSceneObject(2).IsActivated, Is.True);
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(scene.GetSceneObject(2).ObjectInfo.GameBoxPosition.ToUnityPosition()));
            ((IDisposable)run).Dispose();
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
            Assert.That((bool)Field(camera, "_cameraFollowPlayer"), Is.True);
            Assert.That(source.ObjectInfo.Times, Is.Zero);
            scene = ObjectMovementLoad("m05", "1");
            foreach (int id in new[] { 2, 24, 25, 26, 27, 28 })
            {
                Assert.That(scene.GetSceneObject(id).IsActivated, Is.True);
                Assert.That(scene.GetSceneObject(id).ObjectInfo.ScriptActivated, Is.Zero);
            }
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MechanismLinkedBoxRetriesAfterEitherModelIsReplaced()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m21", "1");
            var box = scene.GetSceneObject(5);
            var door = scene.GetSceneObject(4);
            var transform = box.GetGameEntity().Transform;
            var origin = transform.Position;
            var closed = door.GetGameEntity().Transform.Position;
            var player = scene.GetActorGameEntity(0);
            var size = box.GetPolyModelRenderer().GetMeshBounds().size;
            var holding = origin - transform.Forward * ((size.x + size.z) * .4f);
            var manager = Get<SceneStateManager>();
            foreach (int id in new[] { 4, 5 })
            {
                player.Transform.Position = holding;
                Call(box, "OnPlayerActorEntered", null, player);
                yield return Wait(() => door.GetGameEntity().Transform.Position.y < closed.y - .1f, "door lowering");
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
                Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
                yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "interrupted door");
                Assert.That(box.GetGameEntity().Transform.Position, Is.EqualTo(origin));
                Assert.That(door.GetGameEntity().Transform.Position, Is.EqualTo(closed));
                manager.TryGetSceneObjectStateOverride("m21", "1", 5, out var canceled);
                Assert.That(canceled?.BidirectionalPushableObjectState ?? 0, Is.Zero);
                Assert.That(door.ObjectInfo.SwitchState, Is.Zero);
            }

            player.Transform.Position = holding;
            Call(box, "OnPlayerActorEntered", null, player);
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "retry door");
            var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            manager.RestoreOverrides(save.World);
            scene = LoadMazeWithoutCombatNpcs("m21", "1");
            Assert.That(manager.TryGetSceneObjectStateOverride("m21", "1", 5, out var pushed), Is.True);
            Assert.That(pushed.BidirectionalPushableObjectState, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(4).ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(Vector3.Distance(scene.GetSceneObject(5).GetGameEntity().Transform.Position, origin), Is.GreaterThan(2f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismLinkedElevatorKeepsItsFloorWhenHiddenDuringTravel()
        {
            yield return BootAndEnter();
            var scene = LoadMazeMechanismScene("m15", "c");
            var pedal = scene.GetSceneObject(3);
            var start = pedal.GetGameEntity().Transform.Position;
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 1));
            scene.GetActorGameEntity(0).Transform.Position = start;
            Physics.SyncTransforms();
            Pal3.Instance.Execute(new PlayerInteractWithObjectCommand(3));
            yield return Wait(() => Mathf.Abs(pedal.GetGameEntity().Transform.Position.y - start.y) > .1f, "lift moving");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(3, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(3, 1));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "lift stopped");
            Assert.That(pedal.ObjectInfo.LayerIndex, Is.EqualTo(1));
            Assert.That(pedal.ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(Vector3.Distance(pedal.GetGameEntity().Transform.Position, start), Is.LessThan(.01f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismLinkedSuspensionBridgeKeepsPlayerViewAndIsWalkableAfterCancellation()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m01", "1");
            var bridge = scene.GetSceneObject(11);
            var run = PlayerGamePlayManager.RunInteractionAsync(bridge.InteractAsync(MechanismContact(scene, 10)), () => false);
            Assert.That(run.MoveNext(), Is.True);
            Assert.That(bridge.ObjectInfo.Times, Is.Zero);
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            Assert.That(Field(camera, "_cameraFollowPlayer"), Is.True);
            Assert.That(Field(camera, "_lookAtGameEntity"), Is.Null);
            ((IDisposable)run).Dispose();
            Assert.That(bridge.GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>() != null, Is.True);
            Assert.That(ObjectMovementLoad("m01", "1").GetSceneObject(11).ObjectInfo.Times, Is.Zero);
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator OuterShushanBridgeDecksMeetTheWalkableBanks()
        {
            yield return BootAndEnter();
            CheckBank("wb", 7, new Vector2Int(100, 156));
            CheckBank("wn", 25, new Vector2Int(234, 128));
            CheckBank("wn", 18, new Vector2Int(309, 258));
            CheckBank("n", 10, new Vector2Int(152, 129));
            CheckBank("ny", 10, new Vector2Int(152, 129));
            CheckBank("1", 1, new Vector2Int(153, 129), "m19");

            static void CheckBank(string room, int id, Vector2Int tile, string city = "q04")
            {
                var scene = SceneStorageLoad(city, room);
                var bridge = scene.GetSceneObject(id);
                Vector3 bank = scene.GetTilemap().GetWorldPosition(tile, 0);
                var ray = new Ray(bank + Vector3.up * 3f, Vector3.down);
                float top = float.NegativeInfinity;
                // Measure the actual POL triangles, independently of the rotation
                // converter and of the interaction collider's bounding box.
                foreach (var filter in bridge.GetGameEntity().GetComponentsInChildren<MeshFilter>())
                {
                    var surface = filter.gameObject.AddComponent<MeshCollider>();
                    try
                    {
                        surface.sharedMesh = filter.sharedMesh;
                        if (surface.Raycast(ray, out RaycastHit hit, 6f))
                            top = Mathf.Max(top, hit.point.y);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(surface);
                    }
                }
                Assert.That(top, Is.EqualTo(bank.y).Within(0.1f), $"{city}/{room} bridge {id} at {tile}");
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator LishushanCrossingKeepsTheMarkerOnTheApproachWhenTheDeckChanges()
        {
            yield return BootAndEnter();
            var globals = Get<IUserVariableStore<ushort, int>>();
            var scripts = Get<ScriptManager>();
            globals.Set(32768, 80700);
            var scene = SceneStorageLoad("q04", "wn");
            Assert.That(scripts.AddScript(6002), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "closed crossing");
            Assert.That(scene.GetSceneObject(19).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(18).IsActivated, Is.False);
            Assert.That(scene.GetSceneObject(68).IsActivated, Is.False);

            globals.Set(32768, 161100);
            Assert.That(scripts.AddScript(6002), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "open crossing");
            Assert.That(scene.GetSceneObject(19).IsActivated, Is.False);
            var deck = scene.GetSceneObject(18);
            var marker = scene.GetSceneObject(68);
            Assert.That(deck.IsActivated && marker.IsActivated, Is.True);
            var bank = scene.GetTilemap().GetWorldPosition(new Vector2Int(309, 258), 0);
            var approach = (bank - deck.GetGameEntity().Transform.Position).normalized;
            Vector3 anchor = marker.GetGameEntity().Transform.Position;
            Assert.That(Vector3.Dot(anchor - bank, approach), Is.InRange(5f, 7f));
            var tile = scene.GetTilemap().GetTilePosition(anchor, 0);
            Assert.That(scene.GetTilemap().TryGetTile(tile, 0, out var ground) && ground.IsWalkable(), Is.True);
            Assert.That(scene.GetSceneObject(20).ObjectInfo.ScriptId, Is.EqualTo(1046));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(68, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(68, 1));
            Assert.That(marker.GetGameEntity().Transform.Position, Is.EqualTo(anchor));
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MoonCityIceSwitchesBlockTheirBasesAndStayReachable()
        {
            yield return BootAndEnter();
            var scene = LoadMazeWithoutCombatNpcs("m15", "2");
            var tiles = scene.GetTilemap();
            var movement = scene.GetActorGameEntity(0).GetComponent<ActorMovementController>();
            foreach (var (id, x, y) in new[] { (13, 40, 206), (22, 215, 80), (23, 82, 94), (24, 27, 82) })
            {
                var ice = scene.GetSceneObject(id);
                var box = ice.GetGameEntity().GetComponent<BoxCollider>();
                Vector3 target = ice.GetGameEntity().Transform.Position;
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, x, y));
                Physics.SyncTransforms();
                yield return new WaitForFixedUpdate();
                var foot = target + Vector3.up;
                Assert.That(box.ClosestPoint(foot), Is.EqualTo(foot), id.ToString());
                Assert.That(tiles.TryGetTile(new Vector2Int(x, y), 0, out var start) && start.IsWalkable(), Is.True, id.ToString());
                for (int i = 0; i < 32; i++)
                {
                    movement.MoveTowards(target, MovementMode.Walk, false, .2f, 1f);
                    Physics.SyncTransforms();
                    yield return new WaitForFixedUpdate();
                }
                var player = movement.GetWorldPosition() + Vector3.up;
                Assert.That(Vector3.Distance(player, foot), Is.GreaterThan(1.3f), id.ToString());
                Assert.That(ice.IsDirectlyInteractable(Vector3.Distance(player, ice.GetRendererBounds().ClosestPoint(player))), Is.True, id.ToString());
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator MechanismLinkedTeapotCanRetryAfterReplacementAndRestoresItsRoute()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m07", "1");
            var plate = scene.GetSceneObject(4);
            var pot = scene.GetSceneObject(3);
            var player = scene.GetActorGameEntity(0);
            var origin = plate.GetGameEntity().Transform.Position;
            var routeStart = scene.GetSceneObject(6).ObjectInfo.GameBoxPosition;
            var rotation = pot.GetGameEntity().Transform.Rotation;
            player.Transform.Position = origin + Vector3.up;
            Call(plate, "OnPlayerActorEntered", null, player);
            yield return Wait(() => Quaternion.Angle(pot.GetGameEntity().Transform.Rotation, rotation) > .2f, "pot tilt");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(3, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(3, 1));
            yield return Wait(() => Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "interrupted tilt");
            Assert.That(plate.ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(plate.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(plate.GetGameEntity().Transform.Position, Is.EqualTo(origin));
            Assert.That(Quaternion.Angle(pot.GetGameEntity().Transform.Rotation, rotation), Is.LessThan(.1f));
            Assert.That(pot.ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(5).IsActivated, Is.False);

            Call(plate, "OnPlayerActorEntered", null, player);
            yield return Wait(() => plate.ObjectInfo.Times == 0 &&
                Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "retry and open water route");
            var tilted = pot.GetGameEntity().Transform.Rotation;
            Assert.That(Quaternion.Angle(tilted, rotation * Quaternion.Euler(0f, 0f, -7f)), Is.LessThan(.1f));
            var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            Get<SceneStateManager>().RestoreOverrides(save.World);
            scene = ObjectMovementLoad("m07", "1");
            Assert.That(Quaternion.Angle(scene.GetSceneObject(3).GetGameEntity().Transform.Rotation, tilted), Is.LessThan(.1f));
            Assert.That(scene.GetSceneObject(4).ObjectInfo.SwitchState, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(4).ObjectInfo.Times, Is.Zero);
            Assert.That(scene.GetSceneObject(4).GetGameEntity().Transform.Position.y, Is.EqualTo(origin.y - .25f).Within(.01f));
            Assert.That(scene.GetSceneObject(3).ObjectInfo.GameBoxZRotation, Is.EqualTo(7f));
            Assert.That(scene.GetSceneObject(3).ObjectInfo.Times, Is.Zero);
            Assert.That(ObjectMovementSaved(scene, 3).InteractionCount, Is.EqualTo(1));
            Assert.That(scene.GetSceneObject(5).IsActivated, Is.True);
            Assert.That(scene.GetSceneObject(46).IsActivated, Is.True);
            // Script 1301 shows both objects and moves platform 6. The
            // movement queue itself is not part of the save format.
            Assert.That(ObjectMovementSaved(scene, 5).ScriptActivated, Is.EqualTo(1u));
            Assert.That(ObjectMovementSaved(scene, 46).ScriptActivated, Is.EqualTo(1u));
            var route = scene.GetSceneObject(6);
            Assert.That(route.ScriptMovementSpecialState, Is.EqualTo(2));
            Assert.That(route.ObjectInfo.GameBoxPosition.X, Is.EqualTo(routeStart.X + 625f).Within(.01f));
            Assert.That(route.ObjectInfo.GameBoxPosition.Z, Is.EqualTo(routeStart.Z + 8.3f).Within(.01f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismLinkedSectorBridgeKeepsBothSpansAfterOneShotCancellation()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m15", "2");
            var source = scene.GetSceneObject(24);
            var routine = source.InteractAsync(MechanismContact(scene, 24, true));
            yield return SuccessfulMechanismRoll(routine);
            var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            ((IDisposable)routine).Dispose();
            foreach (int id in new[] { 20, 21 })
                Assert.That(((SectorBridgeObject)scene.GetSceneObject(id)).RuntimeNonBlocking, Is.True);
            Get<SceneStateManager>().RestoreOverrides(save.World);
            scene = ObjectMovementLoad("m15", "2");
            Assert.That(scene.GetSceneObject(24).ObjectInfo.Times, Is.Zero);
            foreach (int id in new[] { 20, 21 })
            {
                var bridge = (SectorBridgeObject)scene.GetSceneObject(id);
                Assert.That(bridge.RuntimeNonBlocking, Is.True);
                Assert.That(ObjectMovementSaved(scene, id).InteractionCount, Is.EqualTo(1));
                Assert.That(ObjectMovementSaved(scene, id).InteractionAnimationCompleted, Is.True);
                yield return bridge.InteractAsync(MechanismContact(scene, 24));
                Assert.That(ObjectMovementSaved(scene, id).InteractionCount, Is.EqualTo(1));
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismInterruptedFlowerReturnsControlWithoutSpendingAUse()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m10", "1");
            const int id = 32;
#elif PAL3A
            var scene = ObjectMovementLoad("m08", "1");
            const int id = 47;
#endif
            var flower = scene.GetSceneObject(id);
            var info = flower.ObjectInfo;
            info.Times = 1;
            flower.ObjectInfo = info;
            var ctx = MechanismContact(scene, id);
            var player = ctx.PlayerActorGameEntity.GetComponent<ActorController>();
            var run = PlayerGamePlayManager.RunInteractionAsync(flower.InteractAsync(ctx), () => false);
            Assert.That(run.MoveNext(), Is.True);
            Assert.That(player.IsActive, Is.False);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
            ((IDisposable)run).Dispose();
            Assert.That(player.IsActive, Is.True);
            Assert.That(flower.ObjectInfo.Times, Is.EqualTo(1));
            var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            var record = save.World.Single(x => x.City == flower.SceneInfo.CityName.ToLowerInvariant() &&
                x.Scene == "1" && x.Id == id).State;
            Assert.That(record.TimesCount, Is.Null);
#if PAL3A
            Assert.That(record.InteractionCount, Is.Zero);
            Assert.That(record.InteractionAnimationCompleted, Is.Not.True);
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismInterruptedTrapReleasesThePlayerAndRejectsReentry()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m06", "2");
            const int id = 10;
#elif PAL3A
            var scene = ObjectMovementLoad("m16", "1");
            const int id = 2;
#endif
            var trap = scene.GetSceneObject(id);
            var ctx = MechanismContact(scene, id);
            var body = ctx.PlayerActorGameEntity.GetComponent<Rigidbody>();
            Physics.SyncTransforms();
            var initial = (body.useGravity, body.isKinematic, body.constraints, body.position);
            var run = PlayerGamePlayManager.RunInteractionAsync(trap.InteractAsync(ctx), () => false);
            Assert.That(run.MoveNext(), Is.True);
            Assert.That(body.useGravity, Is.True);
            Assert.That(trap.InteractAsync(ctx).MoveNext(), Is.False);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 0));
            // Command 85 must restore gravity immediately. A subsequent
            // teleport in the same script must survive delayed disposal.
            Assert.That((body.useGravity, body.isKinematic, body.constraints), Is.EqualTo(
                (initial.useGravity, initial.isKinematic, initial.constraints)));
            Assert.That(Vector3.Distance(body.position, initial.position), Is.LessThan(0.01f));
            var destination = initial.position + Vector3.forward;
            ctx.PlayerActorGameEntity.Transform.Position = destination;
            ((IDisposable)run).Dispose();
            Assert.That(ctx.PlayerActorGameEntity.Transform.Position, Is.EqualTo(destination));
#if PAL3A
            Assert.That(Get<SceneStateManager>().TryGetSceneObjectStateOverride("m16", "1", id, out var saved), Is.True);
            Assert.That(saved.InteractionCount, Is.Zero);
#endif
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismInterruptedPairRestoresBothRocksBeforeRetry()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m18", "2");
            var first = scene.GetSceneObject(35);
            var second = scene.GetSceneObject(36);
            var a = first.GetGameEntity().Transform.Position;
            var b = second.GetGameEntity().Transform.Position;
            var run = first.InteractAsync(MechanismContact(scene, 35));
            for (int frame = 0; frame < 4; frame++)
            {
                Assert.That(run.MoveNext(), Is.True);
                yield return null;
            }
            Assert.That(first.GetGameEntity().Transform.Position.y, Is.LessThan(a.y));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(36, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(36, 1));
            Assert.That(run.MoveNext(), Is.False);
            Assert.That(first.GetGameEntity().Transform.Position, Is.EqualTo(a));
            Assert.That(second.GetGameEntity().Transform.Position, Is.EqualTo(b));
            Assert.That(first.ObjectInfo.Times, Is.EqualTo(1));
            Assert.That(second.ObjectInfo.Times, Is.EqualTo(1));
            yield return second.InteractAsync(MechanismContact(scene, 36));
            Assert.That(first.ObjectInfo.GameBoxPosition.Y, Is.LessThan(0f));
            Assert.That(second.ObjectInfo.GameBoxPosition.Y, Is.LessThan(0f));
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismTowerEmptyTripDoesNotCarryAnExistingTriggerContact()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m11", "5");
            var source = scene.GetSceneObject(7);
            var carrier = (MovableCarrierObject)scene.GetSceneObject(source.ObjectInfo.LinkedObjectId);
            var deck = carrier.GetGameEntity().GetComponent<Scene.SceneObjects.Common.StandingPlatformController>();
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            Assert.That(carrier.CanBoard(), Is.False);
            var start = deck.GetCollider().bounds.center;
            start.y = deck.GetPlatformHeight();
            movement.SetNavLayer(deck.LayerIndex);
            player.Transform.Position = start;
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.That(movement.IsRidingPlatform(deck), Is.True, "The locked deck must overlap the player before departure.");
            var position = player.Transform.Position;
            Assert.That(carrier.TryEnableLinkedCarrier(scene), Is.True);
            Assert.That(movement.IsRidingPlatform(deck), Is.False);
            carrier.TickEmptyTrip(.2f);
            yield return null;
            Assert.That(movement.IsRidingPlatform(deck), Is.False);
            Assert.That(Vector2.Distance(new Vector2(player.Transform.Position.x, player.Transform.Position.z),
                new Vector2(position.x, position.z)), Is.LessThan(.01f));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismTowerEmptyCarriersMoveWithoutBoardingOrHoldingTheCameraUntilArrival()
        {
            yield return BootAndEnter();
            var camera = Get<CameraManager>();
            foreach (int id in new[] { 7, 8, 10 })
            {
                var scene = ObjectMovementLoad("m11", "5");
                var source = scene.GetSceneObject(id);
                int targetId = source.ObjectInfo.LinkedObjectId;
                var carrier = (MovableCarrierObject)scene.GetSceneObject(targetId);
                var deck = carrier.GetGameEntity().Transform;
                var start = deck.Position;
                var path = carrier.ObjectInfo.Path;
                var end = path.GameBoxWaypoints[path.NumberOfWaypoints - 1].ToUnityPosition();
                var routine = source.InteractAsync(MechanismContact(scene, id, true));
                yield return SuccessfulMechanismRoll(routine);
                var run = PlayerGamePlayManager.RunInteractionAsync((IEnumerator)routine.Current, () => false);
                while (!carrier.HasPendingMotion && run.MoveNext())
                    yield return run.Current;
                Assert.That(carrier.HasPendingMotion, Is.True);
                Assert.That(carrier.CanBoard(), Is.False);
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(start));
                yield return new WaitForSeconds(.5f);
                Assert.That(Vector3.Distance(deck.Position, start), Is.InRange(.5f, 6f));
                Assert.That(Vector3.Distance(deck.Position, end), Is.GreaterThan(1f));
                while (run.MoveNext())
                    yield return run.Current;
                yield return routine;
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
                Assert.That(carrier.CanBoard(), Is.False);
                if (id == 7)
                {
                    yield return Wait(() => carrier.CanBoard(), "empty carrier reached its stop");
                    Assert.That(Vector3.Distance(deck.Position, end), Is.LessThan(.01f));
                }
                scene = ObjectMovementLoad("m11", "5");
                var restored = (MovableCarrierObject)scene.GetSceneObject(targetId);
                Assert.That(restored.CanBoard(), Is.True);
                Assert.That(Vector3.Distance(restored.GetGameEntity().Transform.Position, end), Is.LessThan(.01f));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismPlatformSwitchCanRetryAfterCameraPanIsCancelled()
        {
            yield return BootAndEnter();
            var camera = Get<CameraManager>();
            foreach (var (city, room, id) in new[] { ("m11", "5", 7), ("m14", "3", 6) })
            {
                var scene = ObjectMovementLoad(city, room);
                var source = scene.GetSceneObject(id);
                int targetId = source.ObjectInfo.LinkedObjectId;
                var target = scene.GetSceneObject(targetId);
                var start = target.GetGameEntity().Transform.Position;
                if (target is MovableCarrierObject carrier)
                    Assert.That(carrier.CanBoard(), Is.False);
                var routine = source.InteractAsync(MechanismContact(scene, id, true));
                yield return SuccessfulMechanismRoll(routine);
                var run = PlayerGamePlayManager.RunInteractionAsync((IEnumerator)routine.Current, () => false);
                while (Field(camera, "_fixedLookAtPoint") == null && run.MoveNext())
                    yield return run.Current;
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(start));
                ((IDisposable)run).Dispose();
                ((IDisposable)routine).Dispose();
                Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
                Assert.That(source.ObjectInfo.Times, Is.GreaterThan(0));

                scene = ObjectMovementLoad(city, room);
                source = scene.GetSceneObject(id);
                Assert.That(source.ObjectInfo.SwitchState, Is.Zero);
                Assert.That(scene.GetSceneObject(targetId).GetGameEntity().Transform.Position, Is.EqualTo(start));
                var retry = source.InteractAsync(MechanismContact(scene, id, true));
                yield return SuccessfulMechanismRoll(retry);
                yield return retry.Current;
                yield return retry;
                Assert.That(source.ObjectInfo.Times, Is.Zero);
                Assert.That(source.ObjectInfo.SwitchState, Is.EqualTo(1));
                scene = ObjectMovementLoad(city, room);
                target = scene.GetSceneObject(targetId);
                Assert.That(Vector3.Distance(start, target.GetGameEntity().Transform.Position), Is.GreaterThan(.1f));
                if (target is MovableCarrierObject moved)
                {
                    Assert.That(moved.ObjectInfo.SwitchState, Is.EqualTo(1));
                    Assert.That(moved.CanBoard(), Is.True);
                    // Legacy saves only set the source switch.
                    moved.FlipAndSaveSwitchState();
                    scene = ObjectMovementLoad(city, room);
                    Assert.That(((MovableCarrierObject)scene.GetSceneObject(targetId)).CanBoard(), Is.True);
                    Assert.That(((MovableCarrierObject)scene.GetSceneObject(4)).CanBoard(), Is.True);
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismBlockerOneShotCommitsWithTheSwitchBeforeTheCameraPan()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m10", "2");
            var source = scene.GetSceneObject(9);
            var blocker = scene.GetSceneObject(3);
            var start = blocker.GetGameEntity().Transform.Position;
            var routine = source.InteractAsync(MechanismContact(scene, 9, true));
            yield return SuccessfulMechanismRoll(routine);
            Assert.That(source.ObjectInfo.Times, Is.Zero);
            var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            var parent = save.World.Single(x => x.City == "m10" && x.Scene == "2" && x.Id == 9).State;
            var child = save.World.Single(x => x.City == "m10" && x.Scene == "2" && x.Id == 3).State;
            Assert.That(parent.InteractionAnimationCompleted, Is.True);
            Assert.That(child.InteractionCount, Is.EqualTo(1));
            Assert.That(child.GameBoxPosition, Is.Not.Null);
            var camera = Get<CameraManager>();
            camera.GetCameraTransform().Position += new Vector3(7f, 1f, 3f);
            var run = PlayerGamePlayManager.RunInteractionAsync(routine, () => false);
            yield return routine.Current;
            while (Field(camera, "_fixedLookAtPoint") == null && run.MoveNext())
                yield return run.Current;
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.EqualTo(start));
            yield return new WaitForSeconds(1.5f);
            Assert.That(Vector3.Distance((Vector3)Field(camera, "_actualLookAtPoint"), start), Is.LessThan(.1f));
            ((IDisposable)run).Dispose();
            ((IDisposable)routine).Dispose();
            Assert.That(Field(camera, "_fixedLookAtPoint"), Is.Null);
            var end = blocker.GetGameEntity().Transform.Position;
            Assert.That(Vector3.Distance(start, end), Is.GreaterThan(1f));
            Get<SceneStateManager>().RestoreOverrides(save.World);
            scene = ObjectMovementLoad("m10", "2");
            blocker = scene.GetSceneObject(3);
            Assert.That(scene.GetSceneObject(9).ObjectInfo.Times, Is.Zero);
            Assert.That(Vector3.Distance(blocker.GetGameEntity().Transform.Position, end), Is.LessThan(.01f));
            Assert.That(GameSystems.Minimap.NativeMinimapObjectMap.ResolveRuntimeNonBlocking(blocker), Is.True);
        }

        private static IEnumerator SuccessfulMechanismRoll(IEnumerator routine)
        {
            Assert.That(routine.MoveNext(), Is.True);
            var attempt = (IEnumerator)routine.Current;
            Assert.That(attempt.MoveNext(), Is.True);
            yield return attempt.Current;
            // Exercise a successful roll without changing gameplay random state.
            var previous = UnityEngine.Random.state;
            try
            {
                int seed = 0;
                do
                {
                    UnityEngine.Random.InitState(++seed);
                }
                while (UnityEngine.Random.Range(0, 1024) >= 200);
                UnityEngine.Random.InitState(seed);
                Assert.That(attempt.MoveNext(), Is.False);
            }
            finally
            {
                UnityEngine.Random.state = previous;
            }
            Assert.That(routine.MoveNext(), Is.True);
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismBlockerRestoresCollisionAndReversesOnSecondTrip()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m10", "2");
            var blocker = scene.GetSceneObject(3);
            var start = blocker.GetGameEntity().Transform.Position;
            for (int trip = 0; trip <= 2; trip++)
            {
                bool open = trip == 1;
                Assert.That(GameSystems.Minimap.NativeMinimapObjectMap.ResolveRuntimeNonBlocking(blocker), Is.EqualTo(open));
                Assert.That(blocker.GetGameEntity().GetComponent<Scene.SceneObjects.Common.SceneObjectMeshCollider>() == null,
                    Is.EqualTo(open));
                if (trip == 2)
                    break;
                yield return blocker.InteractAsync(MechanismContact(scene, 3));
                Assert.That(GameSystems.Minimap.NativeMinimapObjectMap.ResolveRuntimeNonBlocking(blocker), Is.EqualTo(!open));
                var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
                var state = save.World.Single(x => x.City == "m10" && x.Scene == "2" && x.Id == 3).State;
                Assert.That(state.InteractionCount, Is.EqualTo(trip + 1));
                Assert.That(state.GameBoxPosition, Is.EqualTo(blocker.ObjectInfo.GameBoxPosition));
                Get<SceneStateManager>().RestoreOverrides(save.World);
                scene = ObjectMovementLoad("m10", "2");
                blocker = scene.GetSceneObject(3);
            }
            Assert.That(Vector3.Distance(blocker.GetGameEntity().Transform.Position, start), Is.LessThan(0.01f));
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismMushroomRestoresNativeEndpointsAndLegacySwitchOnce()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
            var scene = ObjectMovementLoad("m15", "1");
            var ids = new[] { 12, 19 };
            var starts = ids.Select(id => scene.GetSceneObject(id).GetGameEntity().Transform.Position).ToArray();
            foreach (int id in ids)
                yield return scene.GetSceneObject(id).InteractAsync(MechanismContact(scene, id));
            var save = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            foreach (int id in ids)
            {
                var state = save.World.Single(x => x.City == "m15" && x.Scene == "1" && x.Id == id).State;
                Assert.That(state.SwitchState ?? 0, Is.Zero);
                Assert.That(state.GameBoxYRotation, Is.EqualTo(id == 12 ? 361f : 179f));
                Assert.That(state.GameBoxPosition.Value.X, Is.EqualTo(id == 12 ? 45.867f : -1285.133f).Within(0.01f));
                Assert.That(state.GameBoxPosition.Value.Z, Is.EqualTo(id == 12 ? -172.384f : 558.616f).Within(0.01f));
            }
            Assert.That(slots.Write(99, save, s => (bool)Call(saves, "ValidateSnapshot", s)), Is.True);
            Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
            yield return Wait(() => !saves.IsRestoring, "mushroom restore");
            scene = Get<SceneManager>().GetCurrentScene();
            for (int i = 0; i < ids.Length; i++)
            {
                var bridge = scene.GetSceneObject(ids[i]);
                yield return bridge.InteractAsync(MechanismContact(scene, ids[i]));
                Assert.That(Vector3.Distance(bridge.GetGameEntity().Transform.Position, starts[i]), Is.LessThan(0.01f));
                Assert.That(bridge.ObjectInfo.GameBoxYRotation, Is.EqualTo(i == 0 ? 271f : 269f));
            }

            // A legacy slot has no endpoint or yaw. Hide/show must not
            // rotate it again before the return trip.
            Get<SceneStateManager>().RestoreOverrides(Array.Empty<SavedSceneObject>());
            Pal3.Instance.Execute(new SceneSaveGlobalObjectSwitchStateCommand("m15", "1", 12, 1));
            scene = ObjectMovementLoad("m15", "1");
            var legacy = scene.GetSceneObject(12);
            var turned = legacy.GetGameEntity().Transform.Position;
            Assert.That(Vector3.Distance(turned, starts[0]), Is.GreaterThan(1f));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(12, 0));
            Pal3.Instance.Execute(new SceneActivateObjectCommand(12, 1));
            Assert.That(Vector3.Distance(legacy.GetGameEntity().Transform.Position, turned), Is.LessThan(0.01f));
            yield return legacy.InteractAsync(MechanismContact(scene, 12));
            Assert.That(Vector3.Distance(legacy.GetGameEntity().Transform.Position, starts[0]), Is.LessThan(0.01f));
            Assert.That(legacy.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(legacy.ObjectInfo.GameBoxYRotation, Is.EqualTo(271f));
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismRotationPreservesSignedTurnsAcrossTwoSlotLoads()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var saves = Get<SaveManager>();
            var slots = (SaveSlotStore)Field(saves, "_slots");
#if PAL3
            const string city = "m19", room = "3";
            const int id = 2;
            const float initial = 630f, expected = 720f;
#elif PAL3A
            const string city = "m09", room = "1";
            const int id = 37;
            const float initial = -858f, expected = -948f;
#endif
            Get<SceneStateManager>().Execute(new SceneSaveGlobalObjectYRotationCommand(city, room, id, initial));
            var scene = ObjectMovementLoad(city, room);
            var target = scene.GetSceneObject(id);
            Assert.That(target.ObjectInfo.GameBoxYRotation, Is.EqualTo(initial));
            yield return target.InteractAsync(MechanismContact(scene, id));
            for (int pass = 0; pass < 2; pass++)
            {
                Assert.That(target.ObjectInfo.GameBoxYRotation, Is.EqualTo(expected));
                var snapshot = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                var state = snapshot.World.Single(x => x.City == city && x.Scene == room && x.Id == id).State;
                Assert.That(state.GameBoxYRotation, Is.EqualTo(expected));
#if PAL3A
                Assert.That(state.InteractionCount, Is.EqualTo(1));
#endif
                Assert.That(slots.Write(99, snapshot, save => (bool)Call(saves, "ValidateSnapshot", save)), Is.True);
                Assert.That(saves.TryLoadSlot(99, saves.GetSlotCardData(99).Revision, () => { }, out _), Is.True);
                yield return Wait(() => !saves.IsRestoring, "rotation restore");
                target = Get<SceneManager>().GetCurrentScene().GetSceneObject(id);
                Assert.That(target.ObjectInfo.GameBoxYRotation, Is.EqualTo(expected));
                Assert.That(Quaternion.Angle(target.GetGameEntity().Transform.Rotation,
                    Quaternion.Euler(0f, -expected, 0f)), Is.LessThan(.1f));
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismInvestigationRequiresDirectContactAndPreservesNativeFields()
        {
            yield return BootAndEnter();
#if PAL3
            var scene = ObjectMovementLoad("m24", "1");
            const int id = 52;
#elif PAL3A
            var scene = ObjectMovementLoad("q03", "n02");
            const int id = 3;
#endif
            var box = (InvestigationTriggerObject)scene.GetSceneObject(id);
            var initial = box.ObjectInfo;
            Assert.That(box.InteractAsync(MechanismContact(scene, id)).MoveNext(), Is.False);
            Assert.That(box.ObjectInfo.Times, Is.EqualTo(initial.Times));
            Assert.That(box.ObjectInfo.SwitchState, Is.EqualTo(initial.SwitchState));
            // Stop at the first yield, before the authored story script starts.
            Assert.That(box.InteractAsync(MechanismContact(scene, id, true)).MoveNext(), Is.True);
#if PAL3
            Assert.That(box.ObjectInfo.Times, Is.Zero);
            Assert.That(box.ObjectInfo.SwitchState, Is.Zero);
            Assert.That(box.IsDirectlyInteractable(0f), Is.False);
#elif PAL3A
            var states = Get<SceneStateManager>();
            Assert.That(states.TryGetSceneObjectStateOverride("q03", "n02", id, out var saved), Is.True);
            Assert.That(saved.InteractionCount, Is.EqualTo(1));
            Assert.That(saved.SwitchState, Is.EqualTo(1));
            // Some original records have an even count and switch 1.
            saved.InteractionCount = 4;
            scene = ObjectMovementLoad("q03", "n02");
            Assert.That(scene.GetSceneObject(id).InteractAsync(MechanismContact(scene, id, true)).MoveNext(), Is.True);
            Assert.That(saved.SwitchState, Is.Zero);
            Assert.That(saved.InteractionCount, Is.EqualTo(5));

            scene = ObjectMovementLoad("q01", "q01");
            Pal3.Instance.Execute(new SceneActivateObjectCommand(30, 1));
            var prop = scene.GetSceneObject(30);
            Assert.That(prop.InteractAsync(MechanismContact(scene, 30, true)).MoveNext(), Is.True);
            Assert.That(prop.ObjectInfo.Times, Is.EqualTo(1));
#endif
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismPairedRocksCommitBothDropsAndDoNotFallAgain()
        {
            yield return BootAndEnter();
            var scene = ObjectMovementLoad("m18", "2");
            var rock = scene.GetSceneObject(35);
            yield return rock.InteractAsync(MechanismContact(scene, 35));
            var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            Get<SceneStateManager>().RestoreOverrides(save.World);
            scene = ObjectMovementLoad("m18", "2");
            foreach (int id in new[] { 35, 36 })
            {
                var record = save.World.Single(x => x.City == "m18" && x.Scene == "2" && x.Id == id).State;
                Assert.That(record.TimesCount, Is.Zero);
                Assert.That(record.GameBoxPosition.Value.Y, Is.LessThan(0f));
                var restored = scene.GetSceneObject(id);
                Assert.That(restored.ObjectInfo.GameBoxPosition, Is.EqualTo(record.GameBoxPosition.Value));
                Assert.That(restored.InteractAsync(MechanismContact(scene, id)).MoveNext(), Is.False);
            }
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator MechanismFlowerRestoresTheHiddenReturnRouteWithoutScriptActivation()
        {
            yield return BootAndEnter();
            var states = Get<SceneStateManager>();
            states.Execute(new SceneSaveGlobalObjectActivationStateCommand("m08", "1", 2, false));
            foreach (int source in new[] { 47, 2 })
            {
                int other = source == 47 ? 2 : 47;
                var scene = ObjectMovementLoad("m08", "1");
                Assert.That(scene.GetSceneObject(other).IsActivated, Is.False);
                yield return scene.GetSceneObject(source).InteractAsync(MechanismContact(scene, source));
                Assert.That(scene.GetSceneObject(other).IsActivated, Is.True);
                Assert.That(scene.GetSceneObject(source).IsActivated, Is.False);
                Assert.That(scene.GetSceneObject(1).IsActivated, Is.True);
                var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
                var state = save.World.Single(x => x.City == "m08" && x.Scene == "1" && x.Id == source).State;
                Assert.That(state.InteractionCount, Is.EqualTo(1));
                Assert.That(state.InteractionAnimationCompleted, Is.True);
                Assert.That(state.ScriptActivated, Is.Null);
                Assert.That(state.IsActivated, Is.False);
                states.RestoreOverrides(save.World);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator MechanismHiddenTrapRetainsFloorContactAfterReload()
        {
            yield return BootAndEnter();
            var states = Get<SceneStateManager>();
            for (int pass = 0; pass < 2; pass++)
            {
                var scene = ObjectMovementLoad("m16", "1");
                var trap = scene.GetSceneObject(2);
                Assert.That(trap.IsActivated, Is.EqualTo(pass == 0));
                Assert.That(trap.ObjectInfo.InitActive, Is.EqualTo(pass == 0 ? 1 : 0));
                Pal3.Instance.Execute(new PlayerActorTilePositionUpdatedNotification(80, 11, 0, true));
                Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                var game = Get<GameStateManager>();
                var holdsCombat = game.HoldsCombatState;
                try
                {
                    if (pass == 1)
                    {
                        game.HoldsCombatState = () => true;
                        Assert.That(game.TryGoToState(GameState.Combat), Is.True);
                    }
                    Pal3.Instance.Execute(new PlayerActorTilePositionUpdatedNotification(80, 11, 0, false));
                    if (pass == 1)
                    {
                        yield return null;
                        Assert.That(Get<SceneManager>().GetCurrentScene(), Is.SameAs(scene));
                    }
                }
                finally
                {
                    game.HoldsCombatState = holdsCombat;
                    if (pass == 1)
                        game.TryGoToState(GameState.Gameplay);
                }
                yield return Wait(() => Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("m16", "2") == true &&
                    Get<GameStateManager>().GetCurrentState() == GameState.Gameplay, "trap exits to M16/2");
                var save = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
                var state = save.World.Single(x => x.City == "m16" && x.Scene == "1" && x.Id == 2).State;
                Assert.That(state.IsActivated, Is.False);
                Assert.That(state.ScriptActivated, Is.Null);
                Assert.That(state.InteractionCount, Is.EqualTo(pass + 1));
                states.RestoreOverrides(save.World);
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator GroundTapStopsAtContactAndCanRetreat()
        {
            yield return BootAndEnter();
#if PAL3
            // Actor 21 stands between the player and the floor beside prop 53.
            yield return CheckGroundTapRetreat(ObjectMovementLoad("q02", "q02"), new Vector2Int(46, 128), 53);
            // The low static prop comes into contact below the centre probe.
            yield return CheckGroundTapRetreat(ObjectMovementLoad("q16", "n04"), new Vector2Int(20, 23), 5);
            // A stopped hammer blocks the path well before the tapped waypoint.
            yield return CheckGroundTapRetreat(ObjectMovementLoad("m24", "2"), new Vector2Int(84, 9), 5);
#elif PAL3A
            var scene = ObjectMovementLoad("q03", "n01");
            // Isolate the solid prop from the ghost cat event in the same room.
            var trigger = scene.GetSceneObjects().Single(x =>
                x.ObjectInfo.Type == SceneObjectType.AutoTrigger && x.ObjectInfo.ScriptId == 4004);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(trigger.ObjectInfo.Id, 0));
            yield return CheckGroundTapRetreat(scene, new Vector2Int(20, 8), 3);
#endif
        }

        private static IEnumerator CheckGroundTapRetreat(GameScene scene, Vector2Int tile, int objectId)
        {
            var start = scene.GetTilemap().GetWorldPosition(tile, 0);
            var prop = scene.GetSceneObject(objectId);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            player.Transform.Position = start;
            yield return new WaitForFixedUpdate();
            Vector3 center = prop.GetGameEntity().GetComponent<BoxCollider>().bounds.center;
            center.y = start.y;
            if (prop is CollidableObject)
            {
                yield return prop.InteractAsync(MechanismContact(scene, objectId));
                yield return new WaitForFixedUpdate();
            }

            IEnumerator Tap(Vector3 point)
            {
                Assert.That(movement.MoveToTapPoint(new Dictionary<int, (Vector3, bool)> { [0] = (point, false) }, true), Is.True);
                for (int i = 0; i < 120 && movement.IsMovementInProgress(); i++)
                    yield return new WaitForFixedUpdate();
                Assert.That(movement.IsMovementInProgress(), Is.False);
            }

            yield return Tap(center);
            Assert.That(Vector3.Distance(center, player.Transform.Position), Is.LessThan(Vector3.Distance(center, start)),
                "The player must approach the obstacle before stopping.");
            yield return Tap(start);
            Assert.That(Vector3.Distance(start, player.Transform.Position), Is.LessThan(.25f));
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GroundTapStopsAtNpcWithOffsetWalkingCapsule()
        {
            yield return BootAndEnter();
            Get<TeamManager>().AddActor(PlayerActorId.ChangQing);
            var scene = ObjectMovementLoad("q02", "q02");
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand((int)PlayerActorId.ChangQing));
            var player = scene.GetActorGameEntity((int)PlayerActorId.ChangQing);
            var movement = player.GetComponent<ActorMovementController>();
            var npc = scene.GetActorGameEntity(16).GetComponent<ActorActionController>().GetCollider();
            Vector3 center = npc.bounds.center;
            center.y = scene.GetTilemap().GetWorldPosition(new Vector2Int(81, 150), 0).y;
            Vector3 start = center - Vector3.forward * 2f;
            var tick = new WaitForFixedUpdate();
            float previous = Time.captureDeltaTime;
            try
            {
                // At 120 Hz the walking capsule touches the NPC before the forward probe does.
                Time.captureDeltaTime = 1f / 120f;
                player.Transform.Rotation = Quaternion.identity;
                player.Transform.Position = start;
                Physics.SyncTransforms();
                yield return tick;
                yield return tick;

                IEnumerator Walk(Vector3 target)
                {
                    var points = new Dictionary<int, (Vector3, bool)> { [0] = (target, false) };
                    Assert.That(movement.MoveToTapPoint(points, false), Is.True);
                    for (int i = 0; i < 100 && movement.IsMovementInProgress(); i++)
                        yield return tick;
                    Assert.That(movement.IsMovementInProgress(), Is.False);
                }

                yield return Walk(center + Vector3.forward * 1.9f);
                Assert.That(player.Transform.Position.z, Is.InRange(start.z + .2f, center.z));
                yield return Walk(start);
                Assert.That(Vector3.Distance(start, player.Transform.Position), Is.LessThan(.25f));
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }
#endif

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator CollisionEffectsRespectNativeLifetimeAcrossSaveAndReentry()
        {
            yield return BootAndEnter();
            var states = Get<SceneStateManager>();
            var saves = Get<SaveManager>();
#if PAL3
            var samples = new[] { ("q09", "cn10", 5), ("q01", "b", 75) };
#elif PAL3A
            var samples = new[] { ("q03", "n01", 3) };
#endif
            foreach (var (city, room, id) in samples)
            {
                var scene = ObjectMovementLoad(city, room);
                var target = (CollidableObject)scene.GetSceneObject(id);
                var renderer = target.GetCvdModelRenderer();
                Assert.That(renderer.GetDefaultAnimationDuration(), Is.Positive);
                Assert.That(renderer.GetCurrentAnimationTime(), Is.Zero);
                InteractionContext Contact() => new()
                {
                    CurrentScene = scene,
                    InitObjectId = id,
                    PlayerActorGameEntity = scene.GetActorGameEntity(0),
                };
                Assert.That(target.ShouldGoToCutsceneWhenInteractionStarted(), Is.False);
                var collider = target.GetGameEntity().GetComponent<BoxCollider>();
                var upright = new Bounds(collider.center, collider.size);
                yield return target.InteractAsync(Contact());
                Assert.That(target.GetGameEntity().GetComponent<BoxCollider>(), Is.SameAs(collider));
                Assert.That(collider.isTrigger, Is.False);
                if (collider.enabled)
                {
                    var settled = new Bounds(collider.center, collider.size);
                    Assert.That(upright.SqrDistance(settled.min), Is.LessThan(.000001f));
                    Assert.That(upright.SqrDistance(settled.max), Is.LessThan(.000001f));
                }
                Assert.That(target.ObjectInfo.SwitchState, Is.Zero);
                var save = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
                var record = save.World.SingleOrDefault(x => x.City == city && x.Scene == room && x.Id == id);
#if PAL3
                bool falls = target.ObjectInfo.Type == SceneObjectType.Collidable;
                Assert.That(renderer.GetCurrentAnimationTime(),
                    Is.EqualTo(falls ? renderer.GetDefaultAnimationDuration() : 0f).Within(.001f));
                Assert.That(record?.State.SwitchState, Is.Null);
                if (!falls)
                {
                    Assert.That(collider.enabled, Is.True);
                    var repeat = target.InteractAsync(Contact());
                    Assert.That(repeat.MoveNext(), Is.True);
                    var animation = (IEnumerator)repeat.Current;
                    Assert.That(animation.MoveNext(), Is.True, "A second contact should start another shake.");
                    yield return animation.Current;
                    yield return animation;
                    yield return repeat;
                    Assert.That(renderer.GetCurrentAnimationTime(), Is.Zero);
                    Assert.That(collider.isTrigger, Is.False);
                }

                // Reproduce the stale permanent switch in a pre-fix remake slot.
                states.Execute(new SceneSaveGlobalObjectSwitchStateCommand(city, room, id, 1));
                scene = ObjectMovementLoad(city, room);
                target = (CollidableObject)scene.GetSceneObject(id);
                renderer = target.GetCvdModelRenderer();
                Assert.That(renderer.GetCurrentAnimationTime(), Is.Zero);
                yield return target.InteractAsync(Contact());
                Assert.That(renderer.GetCurrentAnimationTime(),
                    Is.EqualTo(falls ? renderer.GetDefaultAnimationDuration() : 0f).Within(.001f));
#elif PAL3A
                Assert.That(record.State.TimesCount, Is.EqualTo(9));
                Assert.That(record.State.ScriptMovementSpecialState, Is.EqualTo(1));
                Assert.That(record.State.InteractionAnimationCompleted, Is.True);
                Assert.That((bool)Call(saves, "ValidateSnapshot", save), Is.True);
                // Test the completed pose in an older slot, then a native
                // contact captured before its independent animation callback.
                foreach (bool completed in new[] { true, false })
                {
                    record.State.ScriptMovementSpecialState = completed ? null : (byte)1;
                    record.State.InteractionAnimationCompleted = completed;
                    states.RestoreOverrides(save.World);
                    scene = ObjectMovementLoad(city, room);
                    target = (CollidableObject)scene.GetSceneObject(id);
                    renderer = target.GetCvdModelRenderer();
                    Assert.That(renderer.GetCurrentAnimationTime(),
                        Is.EqualTo(completed ? renderer.GetDefaultAnimationDuration() : 0f).Within(.001f));
                    if (!completed)
                    {
                        var restored = target.GetGameEntity().GetComponent<BoxCollider>();
                        Assert.That(restored.size, Is.EqualTo(upright.size), "Loading mid-animation must keep the original clearance.");
                    }
                    yield return target.InteractAsync(Contact());
                    Assert.That(target.ObjectInfo.Times, Is.EqualTo(9));
                    Assert.That(states.TryGetSceneObjectStateOverride(city, room, id, out var saved), Is.True);
                    Assert.That(saved.InteractionCount, Is.EqualTo(1));
                    Assert.That(saved.InteractionAnimationCompleted, Is.EqualTo(completed));
                }
#endif
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator PickupRewardSurvivesReactivationAndSave()
        {
            yield return BootAndEnter();
            var inventory = Get<InventoryManager>();
            var saves = Get<SaveManager>();
#if PAL3
            var scene = ObjectMovementLoad("m22", "3");
            int id = 12;
            int item = 6408;
#elif PAL3A
            var globals = Get<IUserVariableStore<ushort, int>>();
            globals.Set(0x800F, 1);
            var scene = ObjectMovementLoad("q09", "sn01c");
            int id = 3;
            int item = 6649;
#endif
            var target = (CollectableObject)scene.GetSceneObject(id);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            int count = inventory.GetQuantity(item);
            byte times = target.ObjectInfo.Times;
            InteractionContext Investigate(GameScene current, int objectId) => new()
            {
                CurrentScene = current,
                InitObjectId = objectId,
                StartedByPlayer = true,
                PlayerActorGameEntity = current.GetActorGameEntity(0),
            };
            yield return target.InteractAsync(default);
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(count));
            Assert.That(target.RewardCollected, Is.False);
            yield return target.InteractAsync(Investigate(scene, id));
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(count + 1));
            Assert.That(target.ObjectInfo.Times, Is.EqualTo(times));
            Assert.That(target.IsActivated, Is.False);
            var save = (GameSaveSnapshot)Call(saves, "CaptureSnapshot");
            var record = save.World.Single(o => o.City == save.City && o.Scene == save.Scene && o.Id == id);
            Assert.That(record.State.RewardCollected, Is.True);
            Get<SceneStateManager>().RestoreOverrides(save.World);
            scene = ObjectMovementLoad(save.City, save.Scene);
            target = (CollectableObject)scene.GetSceneObject(id);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(id, 1));
            Assert.That(target.IsDirectlyInteractable(0), Is.False);
            yield return target.InteractAsync(Investigate(scene, id));
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(count + 1));

#if PAL3
            var chest = (ChestObject)ObjectMovementLoad("m05", "2").GetSceneObject(5);
            int money = inventory.GetTotalMoney();
            chest.CollectSmallChest();
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money + 230));
            chest = (ChestObject)ObjectMovementLoad("m05", "2").GetSceneObject(5);
            Pal3.Instance.Execute(new SceneActivateObjectCommand(5, 1));
            Assert.That(chest.IsDirectlyInteractable(0), Is.False);
            chest.CollectSmallChest();
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money + 230));
#elif PAL3A
            Assert.That(save.Variables[0x800F], Is.EqualTo(2));
            Assert.That(globals.Get(0x800F), Is.EqualTo(2));
            scene = ObjectMovementLoad("q09", "bn01a");
            var both = (CollectableObject)scene.GetSceneObject(2);
            int money = inventory.GetTotalMoney();
            int quantity = inventory.GetQuantity(6341);
            yield return both.InteractAsync(Investigate(scene, 2));
            Assert.That(inventory.GetQuantity(6341), Is.EqualTo(quantity + 1));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money + 22));

            // Simulate a pre-fix slot. Only the stalled stage may advance.
            record.State.RewardCollected = false;
            record.State.TimesCount = 0;
            foreach (int stage in new[] { 1, 7 })
            {
                save.Variables[0x800F] = stage;
                Call(saves, "RestoreProgressStateCore", save, false);
                Assert.That(globals.Get(0x800F), Is.EqualTo(stage == 1 ? 2 : stage));
                Assert.That(save.Variables[0x800F], Is.EqualTo(stage));
            }
            save.Variables[0x800F] = 1;
            save.Items.Remove(6649);
            Call(saves, "RestoreProgressStateCore", save, false);
            Assert.That(globals.Get(0x800F), Is.EqualTo(1));
#endif
        }

        private static IEnumerator GameplayFeedbackFocusGameView()
        {
#if UNITY_EDITOR
            Type type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            var view = UnityEditor.EditorWindow.GetWindow(type);
            view.Show();
            view.Focus();
#endif
            yield return null;
            yield return Wait(() => Application.isFocused, "QA Game view focus");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GroundTapStopsAtAnOccupiedCornerOrEndpoint()
        {
            yield return BootAndEnter();
            var scene = LoadSavingPointScene();
            var enemy = scene.GetAllActors().Values.First(actor => actor.FieldMonsterId != 0);
            Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
            var entity = scene.GetActorGameEntity(enemy.Id);
            var player = scene.GetActorGameEntity(0);
            var movement = player.GetComponent<ActorMovementController>();
            movement.SetNavLayer(entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex());
            var animation = player.GetComponent<ActorActionController>();
            var bounds = entity.GetComponent<Collider>().bounds;
            float offset = animation.GetRendererBounds().center.y - player.Transform.Position.y;
            var contact = bounds.center + Vector3.left * (bounds.extents.x + animation.GetCollider().radius) - Vector3.up * offset;
            player.Transform.Position = contact;
            var end = contact + Vector3.right * .04f;
            Call(movement, "OnCollisionEnterGameEntity", entity);
            try
            {
                foreach (var route in new[] { new[] { end }, new[] { end, contact + Vector3.forward * .2f } })
                {
                    movement.SetupPath(route, MovementMode.Walk, EndOfPathActionType.Idle, false, tapPortal: -1);
                    Physics.SyncTransforms();
                    Assert.That(Call(movement, "FindBlockingEntity", contact, end), Is.SameAs(entity));
                    Call(movement, "OnUpdateGameEntity", .05f);
                    Assert.That(movement.IsMovementInProgress(), Is.False);
                    Assert.That(player.Transform.Position, Is.EqualTo(contact));
                }
            }
            finally
            {
                Call(movement, "OnCollisionExitGameEntity", entity);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MonsterContactRequiresSimilarGroundHeightAndRetriesWhileTouching()
        {
            yield return BootAndEnter();
            var scene = LoadSavingPointScene();
            var monster = scene.GetAllActors().Values.First(actor => actor.FieldMonsterId != 0);
            Pal3.Instance.Execute(new ActorActivateCommand(monster.Id, 1));
            var enemy = scene.GetActorGameEntity(monster.Id);
            var player = scene.GetActorGameEntity(0);
            var settings = Get<GameSettings>();
            bool previous = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var simulation = Physics.simulationMode;
            try
            {
                settings.IsAutomaticCombatEnabled = false;
                settings.IsTurnBasedCombatEnabled = false;
                Physics.simulationMode = SimulationMode.Script;
                // Keep real capsules touching as the player descends an adjacent stair.
                var feet = enemy.Transform.Position;
                player.Transform.Position = feet + Vector3.up * 1.3f + Vector3.left * .3f;
                Physics.SyncTransforms();
                var a = enemy.GetComponent<Collider>();
                var b = player.GetComponent<Collider>();
                Assert.That(Physics.ComputePenetration(a, a.transform.position, a.transform.rotation,
                    b, b.transform.position, b.transform.rotation, out _, out _), Is.True);
                Physics.Simulate(Time.fixedDeltaTime);
                Assert.That(monster.IsActive, Is.True, "A capsule extending past the ledge must not start an encounter.");
                Assert.That(player.GetComponent<ActorMovementController>().IsDuringCollision(), Is.True);

                player.Transform.Position = feet + Vector3.left * .3f;
                Physics.SyncTransforms();
                Physics.Simulate(Time.fixedDeltaTime);
                Assert.That(monster.IsActive, Is.False, "Returning to the same height must trigger the existing contact.");
            }
            finally
            {
                Physics.simulationMode = simulation;
                settings.IsTurnBasedCombatEnabled = previous;
                settings.IsAutomaticCombatEnabled = automatic;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackSkippedEncounterRetiresBlockingContactBeforeTheNextPhysicsTick()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var enemy = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.Info.MonsterIds[0] != 0);
            var settings = Get<GameSettings>();
            bool previous = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var coordinator = Get<BattleCoordinator>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            var player = scene.GetActorGameEntity(playerId);
            var movement = player.GetComponent<ActorMovementController>();
            try
            {
                settings.IsAutomaticCombatEnabled = false;
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                var entity = scene.GetActorGameEntity(enemy.Id);
                var collider = entity.GetComponent<Collider>();
                Assert.That(collider.enabled, Is.True);
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(playerId, entity.GetComponent<ActorMovementController>().GetCurrentLayerIndex()));
                Vector3 center = collider.bounds.center;
                float playerCenterOffset = player.GetComponent<ActorActionController>().GetRendererBounds().center.y - player.Transform.Position.y;
                player.Transform.Position = new Vector3(center.x, center.y - playerCenterOffset, center.z);
                Vector3 destination = player.Transform.Position;
                Call(movement, "OnCollisionEnterGameEntity", entity);
                Assert.That(Call(movement, "FindBlockingEntity", player.Transform.Position, destination), Is.SameAs(entity));
                settings.IsTurnBasedCombatEnabled = false;
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(enemy.IsActive, Is.False);
                Assert.That(collider.enabled, Is.False);
                Assert.That(Call(movement, "FindBlockingEntity", player.Transform.Position, destination), Is.Null);
                settings.IsTurnBasedCombatEnabled = true;
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(Get<PlayerActorManager>().IsPlayerActorControlEnabled(), Is.True);
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(Get<BattleManager>().Session, Is.Not.Null);
                Assert.That(coordinator.HasActiveBattle, Is.True);
                var manager = Get<BattleManager>();
                var allies = manager.Session.Actors.Where(actor => actor.Side == global::Pal3.Battle.BattleSide.Ally && actor.Alive).ToArray();
                Assert.That(allies.Length, Is.GreaterThan(1));
                manager.Session.SetAiProfile(allies[1].Id, 63);
                Assert.That(manager.AutomaticBattleEnabled, Is.False, "One AI ally does not turn the whole party automatic.");
                var overlayForMixed = (BattleGameOverlay)Field(manager, "_overlay");
                Call(overlayForMixed, "OnGamepad", new BattleEditorGamepadIntent(BattleEditorGamepadIntentKind.Cancel));
                Assert.That(manager.Session.GetAiProfile(allies[1].Id), Is.EqualTo(63), "Manual navigation does not clear another ally's AI profile.");
                var stored = manager.Progress.Capture();
                stored.AiProfiles[0] = 63;
                manager.Progress.Restore(stored);
                manager.SetAutomaticBattle(false);
                Assert.That(manager.Progress.Capture().AiProfiles[0], Is.EqualTo(31), "An explicit off setting also clears stored AI enable flags.");
                manager.SetAutomaticBattle(true);
                Assert.That(manager.AutomaticBattleEnabled, Is.True);
                manager.Progress.StoreAiProfiles(manager.Session, globalAutomaticBattle: true);
                var savedAutomatic = manager.Progress.Capture();
                Assert.That(savedAutomatic.AiProfiles.Values.All(profile => (profile & 32) == 0), Is.True,
                    "A global override must not reenable itself after loading a save with the setting off.");
                manager.SetAutomaticBattle(false);
                manager.Progress.Restore(savedAutomatic);
                manager.Progress.ApplyAiProfiles(manager.Session);
                Assert.That(manager.AutomaticBattleEnabled, Is.False);
                var profiles = manager.Session.Actors.Where(actor => actor.Side == global::Pal3.Battle.BattleSide.Ally)
                    .ToDictionary(actor => actor.Id, actor => manager.Session.GetAiProfile(actor.Id) & 31);
                manager.SetAutomaticBattle(true);
                var overlayForFocus = (BattleGameOverlay)Field(manager, "_overlay");
                typeof(BattleGameOverlay).GetField("_automaticToggleFinger", Members).SetValue(overlayForFocus, (int?)0);
                Call(overlayForFocus, "OnApplicationFocus", false);
                Assert.That(Field(overlayForFocus, "_automaticToggleFinger"), Is.Null);
                Call(overlayForFocus, "OnApplicationFocus", true);
                manager.SetAutomaticBattle(false);
                Assert.That(manager.AutomaticBattleEnabled, Is.False);
                foreach (var profile in profiles)
                    Assert.That(manager.Session.GetAiProfile(profile.Key), Is.EqualTo(profile.Value), "Turning off AI retains capability choices.");
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                settings.IsTurnBasedCombatEnabled = previous;
                settings.IsAutomaticCombatEnabled = automatic;
                settings.SaveSettings();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackAutomaticBattleTouchStopsGlobalAndMixedParties()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope();
            var scene = LoadSavingPointScene();
            // The fixture skips the entrance script. Place the leader on the
            // map before returning from battle can trigger an automatic save.
            PositionForSavingPoint(scene);
            var enemy = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.Info.MonsterIds[0] != 0);
            var settings = Get<GameSettings>();
            bool previous = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                int playerId = Get<PlayerActorManager>().GetPlayerActorId();
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(manager.Session, Is.Not.Null);
                var allies = manager.Session.Actors.Where(actor => actor.Side == global::Pal3.Battle.BattleSide.Ally && actor.Alive).ToArray();
                Assert.That(allies.Length, Is.GreaterThan(1));
                manager.SetAutomaticBattle(false);
                MuteRuntimeBattleAudio(manager);
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var touch = CreateTestDevice<Touchscreen>();
                var contacts = (global::Pal3.Game.Input.PointerContacts)Field(overlay, "_touchPointers");
                var pressedAfterEdge = new List<bool>();
                int backgroundEdges = 0;
                bool capturedWhileUnfocused = false;

                void ObserveContact(Finger finger, BattleHudIntentKind phase)
                {
                    if (finger.screen != touch)
                        return;

                    var key = (touch.deviceId, finger.index);
                    // The overlay subscribes first and owns focused input. Check
                    // focus on every edge, even within a single tap.
                    if (!Application.isFocused)
                    {
                        // Verify SendTouch ignored the press before exercising the
                        // routing layer directly on this virtual screen.
                        if (phase == BattleHudIntentKind.PointerDown && contacts.Current(key) != 0)
                            capturedWhileUnfocused = true;
                        backgroundEdges++;
                        overlay.RouteTouch(finger, phase);
                    }
                    // Observe the release before Update or another Down can clear a stale contact.
                    pressedAfterEdge.Add(contacts.Current(key) != 0);
                }

                void ObserveDown(Finger finger) => ObserveContact(finger, BattleHudIntentKind.PointerDown);

                void ObserveUp(Finger finger) => ObserveContact(finger, BattleHudIntentKind.PointerUp);

                try
                {
                    Touch.onFingerDown += ObserveDown;
                    Touch.onFingerUp += ObserveUp;
                    Rect toggle = (Rect)typeof(BattleGameOverlay).GetMethod("AutomaticToggleRect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Invoke(null, null);
                    Vector2 point = new(toggle.center.x, Screen.height - toggle.center.y);
                    SendContact(touch, 210, point, UnityEngine.InputSystem.TouchPhase.Began);
                    yield return null;
                    Assert.That(manager.AutomaticBattleEnabled, Is.False, "The hidden automatic battle button must not enable AI.");
                    SendContact(touch, 210, point, UnityEngine.InputSystem.TouchPhase.Ended);
                    yield return null;
                    manager.SetAutomaticBattle(true);
                    SendContact(touch, 211, point, UnityEngine.InputSystem.TouchPhase.Began);
                    yield return null;
                    Assert.That(manager.AutomaticBattleEnabled, Is.False, "The visible stop button must turn off automatic battle.");
                    SendContact(touch, 211, point, UnityEngine.InputSystem.TouchPhase.Ended);
                    yield return null;
                    manager.Session.SetAiProfile(allies[1].Id, 47);
                    Assert.That(manager.AutomaticBattleEnabled, Is.False);
                    SendContact(touch, 212, point, UnityEngine.InputSystem.TouchPhase.Began);
                    yield return null;
                    Assert.That(manager.Session.HasAutomaticAlly, Is.False, "Touch must stop a mixed party too.");
                    SendContact(touch, 212, point, UnityEngine.InputSystem.TouchPhase.Ended);
                    yield return null;
                    Assert.That(pressedAfterEdge, Is.EqualTo(new[] { true, false, true, false, true, false }));
                    Assert.That(capturedWhileUnfocused, Is.False, "The live overlay must ignore unfocused touches.");
                    TestContext.WriteLine($"EnhancedTouch observed while focused: {pressedAfterEdge.Count - backgroundEdges}, direct background routing: {backgroundEdges}");
                }
                finally
                {
                    Touch.onFingerDown -= ObserveDown;
                    Touch.onFingerUp -= ObserveUp;
                    InputSystem.RemoveDevice(touch);
                    manager.SetAutomaticBattle(false);
                }
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                settings.IsTurnBasedCombatEnabled = previous;
                settings.IsAutomaticCombatEnabled = automatic;
                settings.SaveSettings();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackFieldHealthAndMagicFollowCurrentActorVitals()
        {
            yield return BootAndEnter();
            var progress = Get<PlayerProgressManager>();
            var controls = Get<TouchControlUIManager>();
            var view = (FieldControlView)Field(controls, "_view");
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            int[] maximum = progress.GetMaximumAttributes(actor);
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Hp, maximum[0] / 2));
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Mp, maximum[2] / 4));
            controls.Update();
            var health = (Image)Field(view, "_health");
            var magic = (Image)Field(view, "_magic");
            Assert.That(health.sprite, Is.Not.Null);
            Assert.That(magic.sprite, Is.Not.Null);
            Assert.That(health.raycastTarget || magic.raycastTarget, Is.False);
            Assert.That(health.fillAmount, Is.EqualTo((maximum[0] / 2) / (float)maximum[0]).Within(.001));
            Assert.That(magic.fillAmount, Is.EqualTo((maximum[2] / 4) / (float)maximum[2]).Within(.001));
            Canvas canvas = (Canvas)Field(view, "_roleCanvas");
            Camera camera = Camera.main;
            Assert.That(canvas.enabled, Is.True);
            int previousMask = camera.cullingMask;
            float previousPlane = canvas.planeDistance;
            RenderMode previousMode = canvas.renderMode;
            Camera previousCamera = canvas.worldCamera;
            try
            {
                camera.cullingMask |= 1 << canvas.gameObject.layer;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = camera.nearClipPlane + 1;
                Canvas.ForceUpdateCanvases();
                var target = new RenderTexture(Screen.width, Screen.height, 24);
                try
                {
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    ScreenEffectsPlayTests.Read(target, "Field-native-vitals");
                    Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Hp, maximum[0]));
                    Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actor, (int)ActorAttributeType.Mp, maximum[2]));
                    controls.Update();
                    Canvas.ForceUpdateCanvases();
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                    ScreenEffectsPlayTests.Read(target, "Field-native-vitals-full");
                }
                finally
                {
                    UnityEngine.Object.Destroy(target);
                }
            }
            finally
            {
                canvas.renderMode = previousMode;
                canvas.worldCamera = previousCamera;
                canvas.planeDistance = previousPlane;
                camera.cullingMask = previousMask;
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackPatrolCanDetectAndResumeWithoutOffscreenAnimationReset()
        {
            yield return BootAndEnter();
#if PAL3
            GameScene scene = SceneStorageLoad("m02", "1");
#elif PAL3A
            GameScene scene = SceneStorageLoad("m12", "1");
#endif
            var gameplay = Get<PlayerGamePlayManager>();
            var enemy = scene.GetAllActors().Values.First(actor => actor.IsActive && actor.Info.Type == ActorType.CombatNpc &&
                actor.Info.InitBehaviour == ActorBehaviourType.PathFollow && actor.Info.Path.NumberOfWaypoints > 0);
            var entity = scene.GetActorGameEntity(enemy.Id);
            var movement = entity.GetComponent<ActorMovementController>();
            var animation = entity.GetComponent<ActorActionController>();
            var player = scene.GetActorGameEntity(0);
            Vector3 oldPlayer = player.Transform.Position;
            int oldLayer = player.GetComponent<ActorMovementController>().GetCurrentLayerIndex();
            Camera camera = Camera.main;
            Vector3 oldCamera = camera.transform.position;
            Quaternion oldRotation = camera.transform.rotation;
            var pursuits = (IDictionary)Field(gameplay, "_pursuingMonsters");
            var returns = (IDictionary)Field(gameplay, "_returningMonsters");
            try
            {
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Vector3 home = entity.Transform.Position;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, movement.GetCurrentLayerIndex()));
                player.Transform.Position = home + Vector3.right * 200;
                camera.transform.position = home + new Vector3(0, 15, 15);
                camera.transform.LookAt(home);
                camera.transform.Rotate(0, 180, 0);
                string walking = animation.GetCurrentAction();
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(animation.GetCurrentAction(), Is.EqualTo(walking), "Off-screen authored patrol animation is preserved.");
                camera.transform.Rotate(0, 180, 0);
                Call(movement, "ReachingToEndOfPath", true);
                Assert.That(movement.IsWaitingToResumePath, Is.True);
                Assert.That(movement.IsMovementInProgress(), Is.False);
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsWaitingToResumePath, Is.True);
                Assert.That(movement.IsMovementInProgress(), Is.False, "The endpoint pause must not restart from the first waypoint.");
                player.Transform.Position = home + Vector3.right;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(pursuits.Contains(enemy.Id), Is.True, "An in-flight authored patrol must still detect the nearby player.");
                Assert.That(movement.IsMovementInProgress(), Is.False);
                Assert.That(movement.IsWaitingToResumePath, Is.False, "Pursuit cancels the deferred reverse route too.");
                pursuits.Clear();
                returns.Clear();
                player.Transform.Position = home + Vector3.right * 200;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsMovementInProgress(), Is.True, "The original authored route resumes after field ownership ends.");

                // A temporary movement can replace the patrol without a script waiter.
                movement.CancelMovement();
                movement.SetupPath(new[] { home + Vector3.forward }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: true);
                player.Transform.Position = home + Vector3.right;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(pursuits.Contains(enemy.Id), Is.False);
                Assert.That(movement.IsMovementInProgress(), Is.True);
                Assert.That(movement.IsFollowingAuthoredPatrol, Is.False);

                Call(movement, "BeginScriptedMovement");
                Assert.That(movement.HasScriptedMovement, Is.True);
                entity.GetComponent<ActorController>().ResumeAuthoredPatrol();
                Assert.That(movement.IsMovementInProgress(), Is.False, "An active script waiter keeps ownership before its path starts.");
                movement.SetupPath(new[] { home }, MovementMode.Walk, EndOfPathActionType.Idle, ignoreObstacle: true);
                player.Transform.Position = home + Vector3.right;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(pursuits.Contains(enemy.Id), Is.False, "Field pursuit must not replace an active scripted route.");
                Call(movement, "ReachingToEndOfPath", true);
                Assert.That(Field(movement, "_movementWaiter"), Is.Not.Null);
                Assert.That(movement.HasScriptedMovement, Is.False, "Arrival releases script ownership even while the completed waiter remains allocated.");
                player.Transform.Position = home + Vector3.right * 200;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsMovementInProgress(), Is.True, "A completed scripted route permits authored patrol to resume.");
                player.Transform.Position = home + Vector3.right;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(pursuits.Contains(enemy.Id), Is.True, "Resumed patrol can detect the player after a completed script movement.");

                pursuits.Clear();
                returns.Clear();
                Call(movement, "BeginScriptedMovement");
                Assert.That(movement.HasScriptedMovement, Is.True);
                Call(movement, "CompletePathSearch", EndOfPathActionType.Idle, false);
                Assert.That(Field(movement, "_movementWaiter"), Is.Not.Null);
                Assert.That(movement.HasScriptedMovement, Is.False, "An unsuccessful path search releases script ownership too.");
                player.Transform.Position = home + Vector3.right * 200;
                Call(gameplay, "UpdateFieldMonsters", 1f / 60);
                Assert.That(movement.IsMovementInProgress(), Is.True, "An unsuccessful script search permits authored patrol to resume.");
            }
            finally
            {
                pursuits.Clear();
                returns.Clear();
                player.Transform.Position = oldPlayer;
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, oldLayer));
                camera.transform.position = oldCamera;
                camera.transform.rotation = oldRotation;
            }
            yield return null;
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackHiddenAntiqueAndWishPoolRespectTheirFieldGates()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var treasure = scene.GetAllSceneObjects().Values.OfType<CollectableObject>().First(item => item.ObjectInfo.Parameters[1] == 1);
            Assert.That(treasure.IsActivated, Is.True);
            Assert.That(treasure.GetCvdModelRenderer(), Is.Null);
            Assert.That(treasure.GetPolyModelRenderer(), Is.Null);
            Assert.That(treasure.IsDirectlyInteractable(0), Is.True);
            byte attempts = treasure.ObjectInfo.Times;
            var updatedInfo = treasure.ObjectInfo;
            updatedInfo.Times = 1;
            treasure.ObjectInfo = updatedInfo;
            Assert.That(treasure.IsAvailableHiddenTreasure, Is.True);
            Assert.That(treasure.IsAvailableHiddenTreasure, Is.True);
            Assert.That(treasure.ObjectInfo.Times, Is.EqualTo(1), "Seeking eligibility must never consume a pickup attempt.");
            var updatedInfo2 = treasure.ObjectInfo;
            updatedInfo2.Times = attempts;
            treasure.ObjectInfo = updatedInfo2;
            Pal3.Instance.Execute(new InventoryAddItemCommand(treasure.ObjectInfo.Parameters[0], 1));
            Assert.That(treasure.IsDirectlyInteractable(0), Is.False);
            Assert.That(treasure.IsAvailableHiddenTreasure, Is.False, "Seeking Mouse must not point at an antique already owned.");
            scene = SceneStorageLoad("q02", "n05");
            var pool = scene.GetAllSceneObjects().Values.OfType<WishPoolObject>().Single();
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, pool.ObjectInfo.LayerIndex));
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(0));
            Get<IUserVariableStore<ushort, int>>().Set(0x8009, 0);
            Assert.That(pool.IsDirectlyInteractable(0), Is.False);
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            Assert.That(pool.IsDirectlyInteractable(0), Is.False, "Flight must not unlock the Binhua side quest.");
            Get<IUserVariableStore<ushort, int>>().Set(0x8009, 1);
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(0));
            Assert.That(pool.IsDirectlyInteractable(0), Is.True);
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackRareChestRetriesAwardReducedExperienceAndDestroyedChestsGiveNothing()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("m02", "1");
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            var states = Get<SceneStateManager>();
            var chest = scene.GetAllSceneObjects().Values.OfType<RareChestObject>().First();
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            int before = progress.GetExperience(actor);
            for (int attempt = 0; attempt < 2; attempt++)
                yield return GameplayFeedbackChestAttempt(chest, scene, 99);
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before));
            Assert.That(states.TryGetSceneObjectStateOverride(scene.GetSceneInfo().CityName, scene.GetSceneInfo().SceneName, chest.ObjectInfo.Id, out var state), Is.True);
            Assert.That(state.RareChestFailures, Is.EqualTo(2));
            int chestId = chest.ObjectInfo.Id;
            scene = SceneStorageLoad("m02", "1");
            chest = (RareChestObject)scene.GetSceneObject(chestId);
            int item = chest.ObjectInfo.Parameters.First(value => value != 0);
            int items = inventory.GetQuantity(item);
            int count = chest.ObjectInfo.Parameters.Count(value => value == item);
            yield return GameplayFeedbackChestAttempt(chest, scene, 0);
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before + 11));
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(items + count));
            var rewardView = Field(Get<UI.InformationManager>(), "_nativeInformation");
            var rewardRoot = (RectTransform)Field(rewardView, "_root");
            var rewardMessages = rewardRoot.GetComponentsInChildren<TMPro.TextMeshProUGUI>()
                .Where(text => text.name == "Head message").Select(text => text.text).ToArray();
            Assert.That(rewardMessages, Does.Contain("得到" + Get<Data.GameResourceProvider>().GetGameItemInfos()[item].Name),
                "The experience notification must preserve the chest's visible item reward messages.");
            Assert.That(rewardMessages, Does.Contain("获得经验 11"));
            AssertCompletedPal3Chest(chest, broken: false);
            yield return chest.InteractAsync(new InteractionContext { CurrentScene = scene, PlayerActorGameEntity = scene.GetActorGameEntity(actor), StartedByPlayer = true });
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before + 11));
            scene = SceneStorageLoad("m02", "2");
            chest = scene.GetAllSceneObjects().Values.OfType<RareChestObject>().First();
            before = progress.GetExperience(actor);
            item = chest.ObjectInfo.Parameters.First(value => value != 0);
            items = inventory.GetQuantity(item);
            for (int attempt = 0; attempt < 3; attempt++)
                yield return GameplayFeedbackChestAttempt(chest, scene, 99);
            AssertCompletedPal3Chest(chest, broken: true);
            Assert.That(progress.GetExperience(actor), Is.EqualTo(before));
            Assert.That(inventory.GetQuantity(item), Is.EqualTo(items));
        }

        private static void AssertCompletedPal3Chest(RareChestObject chest, bool broken)
        {
            Assert.That(chest.IsActivated, Is.True);
            Assert.That(chest.Pal3ChestCompleted, Is.True);
            Assert.That(chest.IsDirectlyInteractable(0), Is.False);
            Assert.That(chest.ModelFileVirtualPath.Contains("wz20_", StringComparison.OrdinalIgnoreCase), Is.EqualTo(broken));
            var model = chest.GetCvdModelRenderer();
            Assert.That(model.GetCurrentAnimationTime(), Is.EqualTo(model.GetDefaultAnimationDuration()).Within(.001f));
        }

        private static IEnumerator GameplayFeedbackChestAttempt(RareChestObject chest, GameScene scene, int roll)
        {
            int actor = Get<PlayerActorManager>().GetPlayerActorId();
            var context = new InteractionContext
            {
                CurrentScene = scene,
                InitObjectId = chest.ObjectInfo.Id,
                PlayerActorGameEntity = scene.GetActorGameEntity(actor),
                StartedByPlayer = true
            };
            // Walk the real production iterators to seed CRT immediately after the approach/check
            // animation, so unrelated animated props cannot consume the controlled draw.
            IEnumerator outer = chest.InteractAsync(context);
            Assert.That(outer.MoveNext(), Is.True);
            IEnumerator body = (IEnumerator)outer.Current;
            try
            {
                Assert.That(body.MoveNext(), Is.True);
                yield return body.Current;
                uint seed = 1;
                while (((unchecked(seed * 214013u + 2531011u) >> 16) & 32767u) % 100 != roll)
                    seed++;
                NativeType17Random.Seed(seed);
                while (body.MoveNext())
                    yield return body.Current;
            }
            finally
            {
                (body as IDisposable)?.Dispose();
                (outer as IDisposable)?.Dispose();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackEmptySaleConfirmationClearsMerchantRefusalWithoutSellingItems()
        {
            yield return BootAndEnter();
            var resources = Get<Data.GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var trading = Get<TradingManager>();
            using var catalog = global::Pal3.ResourceBrowser.ResourceCatalog.OpenBattleRuntimeData(resources.DataRoot, resources.Codepage);
            string path = catalog.Entries.Where(entry => entry.Path.Contains("\\DealScript\\", StringComparison.OrdinalIgnoreCase) && entry.Extension == ".txt")
                .Select(entry => entry.Path[(entry.Path.IndexOf('\\') + 1)..])
                .First(path => ServiceScript.Read(resources, path) is { Stock: { Count: > 0 } });
            var refusal = typeof(TradingManager).GetField("_refusingDealer", Members);
            refusal.SetValue(trading, path);
            var items = inventory.GetAllItems().ToArray();
            int money = inventory.GetTotalMoney();
            Pal3.Instance.Execute(new UIShowDealerMenuCommand(path));
            yield return null;
            yield return Activate(ButtonFor("出售"), "touch");
            yield return Activate(ButtonFor("确定"), "touch");
            Assert.That(refusal.GetValue(trading), Is.Null);
            Assert.That(inventory.GetAllItems(), Is.EqualTo(items));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money));
            Get<Dev.MainMenu>().CloseServiceMenu();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackSaleConfirmationRemainsSeparateFromExitAndItsRightEdgeReceivesClicks()
        {
            yield return BootAndEnter();
            var menu = Get<Dev.MainMenu>();
            int confirmed = 0;
            int exited = 0;
            try
            {
                Assert.That(menu.TryOpenServiceMenu(() => menu.NativeRenderTradeBrowser(new Dev.MainMenu.NativeTradeBrowseModel
                {
                    ShopName = "商铺",
                    Purchase = false,
                    Money = 1000,
                    Offers = Array.Empty<Dev.MainMenu.NativeTradeOffer>(),
                    ConfirmSale = () => confirmed++,
                    Back = () => exited++,
                }), waitForScript: false), Is.True);
                yield return null;
                Canvas.ForceUpdateCanvases();
                Button confirm = ButtonFor("确定");
                RectTransform confirmTransform = (RectTransform)confirm.transform;
                Assert.That(View().Selectables.OfType<Button>().Any(button => button.name == "离开"), Is.False);

                // The former placement let Exit cover the confirmation's right edge.
                Vector2 point = RectTransformUtility.WorldToScreenPoint(null, confirmTransform.TransformPoint(
                    new Vector2(Mathf.Lerp(confirmTransform.rect.xMin, confirmTransform.rect.xMax, .95f), confirmTransform.rect.center.y)));
                var pointer = new PointerEventData(EventSystem.current)
                {
                    position = point,
                    button = PointerEventData.InputButton.Left,
                };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(pointer, hits);
                Assert.That(hits, Is.Not.Empty);
                Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(confirm),
                    "A tap near the confirmation's right edge must reach Confirm, rather than Exit.");
                ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer, ExecuteEvents.pointerClickHandler);
                Assert.That(confirmed, Is.EqualTo(1));
                Assert.That(exited, Is.Zero);
                yield return Activate(ButtonFor("返回"), "touch");
                Assert.That(exited, Is.EqualTo(1));
                Assert.That(confirmed, Is.EqualTo(1));
            }
            finally
            {
                menu.CloseServiceMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GameplayFeedbackBattleMenuMemoryCarriesAcrossBattlesAndClearsOnReset()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var enemy = scene.GetAllActors().Values.First(actor => actor.Info.Type == ActorType.CombatNpc && actor.Info.MonsterIds[0] != 0);
            var settings = Get<GameSettings>();
            bool previousCombat = settings.IsTurnBasedCombatEnabled;
            float previousMusic = settings.MusicVolume;
            float previousSfx = settings.SfxVolume;
            var coordinator = Get<BattleCoordinator>();
            var manager = Get<BattleManager>();
            var resources = Get<Data.GameResourceProvider>();
            int playerId = Get<PlayerActorManager>().GetPlayerActorId();
            string expectedController = $"party:{playerId}";

            // Ensure the active player actor has at least two skills, two spells in a magic category, and two healing items.
            var skillInfos = resources.GetSkillInfos().Values
                .Where(skill => skill.Id > 0 && (int)skill.Type is >= 0 and <= 3 &&
                    skill.ApplicableActors != null && skill.ApplicableActors.Contains((PlayerActorId)playerId))
                .OrderBy(skill => skill.Id)
                .ToArray();
            var nonMagicSkills = skillInfos
                .Where(skill => (int)skill.Type == 0)
                .Take(3)
                .ToArray();
            var magicSkills = skillInfos
                .Where(skill => (int)skill.Type is 1 or 2 or 3)
                .Take(12)
                .ToArray();
            var healingItems = resources.GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing)
                .OrderBy(item => item.Id)
                .Take(3)
                .ToArray();
            foreach (var skill in nonMagicSkills.Concat(magicSkills))
                Pal3.Instance.Execute(new ActorAddSkillCommand(playerId, checked((int)skill.Id)));
            foreach (var item in healingItems)
                Pal3.Instance.Execute(new InventoryAddItemCommand(checked((int)item.Id), 5));

            void AdvanceUntilPlayerWaiting(global::Pal3.Battle.BattleSession session, global::Pal3.Battle.Presentation.BattleHudPresenter presenter)
            {
                session.SetAutomatic(global::Pal3.Battle.BattleSide.Ally, false);
                session.SetAutomatic(global::Pal3.Battle.BattleSide.Enemy, false);
                for (int tick = 0; tick < 3000; tick++)
                {
                    presenter.Synchronize(session);
                    if (session.WaitingActor == expectedController && presenter.Controller == expectedController)
                        return;
                    if (session.WaitingActor is { } other && other != expectedController)
                        session.Submit(other, global::Pal3.Battle.BattleAction.Defend);
                    session.Step();
                }

                presenter.Synchronize(session);
                Assert.That(presenter.Controller, Is.EqualTo(expectedController));
            }

            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.MusicVolume = 0f;
                settings.SfxVolume = 0f;
                manager.ClearMenuMemory();

                // Battle 1: select concrete Magic category + spell, concrete Skill, and concrete Item.
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(manager.Session, Is.Not.Null);

                var overlay1 = (BattleGameOverlay)Field(manager, "_overlay");
                var hud1 = (BattleHudView)Field(overlay1, "_hud");
                var presenter1 = hud1.Presenter;
                AdvanceUntilPlayerWaiting(manager.Session, presenter1);

                int chosenMagicCategory = -1;
                string chosenMagicControl = null;
                presenter1.Open(global::Pal3.Battle.Presentation.BattleHudPage.Magic);
                for (int cat = 5; cat >= 0; cat--)
                {
                    presenter1.SetCategory(cat);
                    var rows = presenter1.Abilities();
                    if (rows.Count >= 2 || rows.Count == 1 && chosenMagicControl == null)
                    {
                        chosenMagicCategory = presenter1.Category;
                        chosenMagicControl = rows[rows.Count - 1].ControlId;
                        if (rows.Count >= 2)
                            break;
                    }
                }
                Assert.That(chosenMagicControl, Is.Not.Null, "Expected at least one mastered magic spell for the active player.");
                presenter1.SetCategory(chosenMagicCategory);
                var chosenMagicRows = presenter1.Abilities();
                for (int step = 0; step < chosenMagicRows.Count; step++)
                {
                    Assert.That(presenter1.Handle(new global::Pal3.Battle.Presentation.BattleHudIntent(
                        global::Pal3.Battle.Presentation.BattleHudIntentKind.Navigate,
                        direction: global::Pal3.Battle.Presentation.BattleHudDirection.Down)), Is.True);
                    if (presenter1.FocusedId == chosenMagicControl)
                        break;
                }
                Assert.That(presenter1.FocusedId, Is.EqualTo(chosenMagicControl));
                presenter1.Back();

                presenter1.Open(global::Pal3.Battle.Presentation.BattleHudPage.Skills);
                var skillRows1 = presenter1.Abilities();
                Assert.That(skillRows1.Count, Is.GreaterThanOrEqualTo(1));
                string chosenSkillControl = skillRows1[skillRows1.Count - 1].ControlId;
                for (int step = 0; step < skillRows1.Count; step++)
                {
                    Assert.That(presenter1.Handle(new global::Pal3.Battle.Presentation.BattleHudIntent(
                        global::Pal3.Battle.Presentation.BattleHudIntentKind.Navigate,
                        direction: global::Pal3.Battle.Presentation.BattleHudDirection.Down)), Is.True);
                    if (presenter1.FocusedId == chosenSkillControl)
                        break;
                }
                Assert.That(presenter1.FocusedId, Is.EqualTo(chosenSkillControl));
                presenter1.Back();

                presenter1.Open(global::Pal3.Battle.Presentation.BattleHudPage.Items);
                var itemRows1 = presenter1.Abilities();
                Assert.That(itemRows1.Count, Is.GreaterThanOrEqualTo(2));
                string initialItemFocus = presenter1.FocusedId;
                string otherItemControl = itemRows1.First(row => row.ControlId != initialItemFocus).ControlId;
                for (int step = 0; step < itemRows1.Count; step++)
                {
                    Assert.That(presenter1.Handle(new global::Pal3.Battle.Presentation.BattleHudIntent(
                        global::Pal3.Battle.Presentation.BattleHudIntentKind.Navigate,
                        direction: global::Pal3.Battle.Presentation.BattleHudDirection.Down)), Is.True);
                    if (presenter1.FocusedId == otherItemControl)
                        break;
                }
                Assert.That(presenter1.FocusedId, Is.EqualTo(otherItemControl));
                presenter1.Back();

                // Exit Battle 1: BattleManager captures cross-battle memory (Magic + Skills only, never Items).
                Call(coordinator, "CancelActiveBattle", true, false);
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                Assert.That(manager.MagicCategories[expectedController], Is.EqualTo(chosenMagicCategory));
                Assert.That(manager.MenuMemory.AbilityRows.Keys.Any(key => key.Page == global::Pal3.Battle.Presentation.BattleHudPage.Items), Is.False);
                Assert.That(manager.MenuMemory.AbilityRows[new global::Pal3.Battle.Presentation.BattleHudAbilityMemoryKey(
                    expectedController, global::Pal3.Battle.Presentation.BattleHudPage.Magic, chosenMagicCategory)],
                    Is.EqualTo(int.Parse(chosenMagicControl[8..])));
                Assert.That(manager.MenuMemory.AbilityRows[new global::Pal3.Battle.Presentation.BattleHudAbilityMemoryKey(
                    expectedController, global::Pal3.Battle.Presentation.BattleHudPage.Skills, 0)],
                    Is.EqualTo(int.Parse(chosenSkillControl[8..])));

                // Battle 2: BattleGameOverlay.Bind restores Magic category + Magic/Skill rows, and resets Items.
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id, playerId));
                Assert.That(coordinator.HasActiveBattle, Is.True);

                var overlay2 = (BattleGameOverlay)Field(manager, "_overlay");
                var hud2 = (BattleHudView)Field(overlay2, "_hud");
                var presenter2 = hud2.Presenter;
                AdvanceUntilPlayerWaiting(manager.Session, presenter2);

                presenter2.Open(global::Pal3.Battle.Presentation.BattleHudPage.Magic);
                Assert.That(presenter2.Category, Is.EqualTo(chosenMagicCategory));
                Assert.That(presenter2.FocusedId, Is.EqualTo(chosenMagicControl));
                presenter2.Back();

                presenter2.Open(global::Pal3.Battle.Presentation.BattleHudPage.Skills);
                Assert.That(presenter2.FocusedId, Is.EqualTo(chosenSkillControl));
                presenter2.Back();

                presenter2.Open(global::Pal3.Battle.Presentation.BattleHudPage.Items);
                Assert.That(presenter2.Category, Is.EqualTo(0));
                Assert.That(presenter2.FocusedId, Is.EqualTo(initialItemFocus),
                    "Next battle must not carry over the previous battle's Items cursor.");
                presenter2.Back();

                // ResetGameStateCommand must clear both MagicCategories and AbilityRows via BattleManager.ClearMenuMemory().
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(manager.MagicCategories, Is.Empty);
                Assert.That(manager.MenuMemory.MagicCategories, Is.Empty);
                Assert.That(manager.MenuMemory.AbilityRows, Is.Empty);
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                settings.IsTurnBasedCombatEnabled = previousCombat;
                settings.MusicVolume = previousMusic;
                settings.SfxVolume = previousSfx;
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            yield return null;
        }
    }
}
