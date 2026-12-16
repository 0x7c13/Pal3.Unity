// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Dev;
    using GameSystems.Dialogue;
    using NUnit.Framework;
    using Script.Waiter;
    using Settings;
    using State;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeMenuButtonsHonorIgnoreParentOverrideWhileBlockingDebugAndDisabledParent()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            GameStateManager states = Get<GameStateManager>();
            CanvasGroup parentCanvas = (CanvasGroup)Field(menu, "_mainMenuCanvasGroup");
            object originalFactory = Field(menu, "_openOriginalDocuments");
            PendingDocumentRequest pending = new();
            int normalClicks = 0;
            int iconClicks = 0;
            int cancelClicks = 0;

            try
            {
                menu.ShowMenu();
                NativeMenuView view = View();
                view.Begin("Control ownership check", null);
                Button normalButton = view.Button("Normal action", new Rect(140f, 200f, 180f, 40f), () => normalClicks++);
                Button iconButton = view.IconButton("Icon action", new Rect(140f, 260f, 180f, 40f), () => iconClicks++, null);
                Button cancelButton = view.Button("Cancel override", new Rect(360f, 200f, 180f, 40f), () => cancelClicks++);
                CanvasGroup cancelGroup = cancelButton.gameObject.AddComponent<CanvasGroup>();
                cancelGroup.ignoreParentGroups = true;
                view.Complete(normalButton);
                yield return null;

                states.EnterDebugState();
                yield return Activate(normalButton, "mouse");
                yield return Activate(iconButton, "mouse");
                yield return Activate(cancelButton, "touch");
                normalButton.onClick.Invoke();
                iconButton.onClick.Invoke();
                cancelButton.onClick.Invoke();
                Assert.That(normalClicks, Is.Zero, "Normal native button must stay blocked while debug owns input.");
                Assert.That(iconClicks, Is.Zero, "Native icon button must stay blocked while debug owns input.");
                Assert.That(cancelClicks, Is.Zero, "Nested ignoreParentGroups override must still yield to debug ownership.");

                states.LeaveDebugState();
                parentCanvas.interactable = false;
                Assert.That(normalButton.IsInteractable(), Is.False);
                Assert.That(iconButton.IsInteractable(), Is.False);
                Assert.That(cancelButton.IsInteractable(), Is.True);

                normalButton.onClick.Invoke();
                iconButton.onClick.Invoke();
                Assert.That(normalClicks, Is.Zero, "Disabled parent must keep ordinary buttons blocked.");
                Assert.That(iconClicks, Is.Zero, "Disabled parent must keep ordinary icon buttons blocked.");

                yield return Activate(cancelButton, "touch");
                Assert.That(cancelClicks, Is.EqualTo(1), "Cancel button with ignoreParentGroups must stay clickable while parent is disabled.");

                states.EnterDebugState();
                yield return Activate(cancelButton, "touch");
                cancelButton.onClick.Invoke();
                Assert.That(cancelClicks, Is.EqualTo(1), "Debug ownership must still block ignoreParentGroups cancel while parent is disabled.");

                states.LeaveDebugState();
                yield return Activate(cancelButton, "mouse");
                Assert.That(cancelClicks, Is.EqualTo(2));

                cancelGroup.ignoreParentGroups = false;
                Assert.That(cancelButton.IsInteractable(), Is.False);
                cancelButton.onClick.Invoke();
                Assert.That(cancelClicks, Is.EqualTo(2), "Without ignoreParentGroups, disabled parent must block the button.");

                parentCanvas.interactable = true;
                yield return Activate(normalButton, "mouse");
                yield return Activate(iconButton, "mouse");
                Assert.That(normalClicks, Is.EqualTo(1));
                Assert.That(iconClicks, Is.EqualTo(1));

                typeof(MainMenu)
                    .GetField("_openOriginalDocuments", Members)
                    .SetValue(menu, (Func<OriginalDocumentKind, IOriginalDocumentRequest>)(_ => pending));
                menu.ShowInitView();
                Call(menu, "ShowNativeGallery");
                Call(menu, "ShowOriginalUnlockRecordPicker");
                yield return null;

                yield return Activate(ButtonFor("文件 App"), "mouse");
                yield return Wait(
                    () => Field(menu, "_releaseOriginalSaveReadMenu") != null,
                    "mocked external document request entered waiting state");
                Assert.That(parentCanvas.interactable, Is.False);
                Assert.That(ButtonFor("返回").IsInteractable(), Is.True);
                Assert.That(ButtonFor("游戏目录").IsInteractable(), Is.False);

                states.EnterDebugState();
                yield return Activate(ButtonFor("返回"), "touch");
                ButtonFor("返回").onClick.Invoke();
                Assert.That(pending.Disposals, Is.Zero, "Debug state must block cancelling the pending picker.");
                Assert.That(Field(menu, "_releaseOriginalSaveReadMenu"), Is.Not.Null);
                Assert.That(View().Title, Is.EqualTo("导入解锁记录"));

                states.LeaveDebugState();
                yield return Activate(ButtonFor("返回"), "touch");
                yield return Wait(
                    () => pending.Disposals == 1 && Field(menu, "_releaseOriginalSaveReadMenu") == null,
                    "touch Back cancels pending external document picker");
#if PAL3
                Assert.That(View().Title, Is.EqualTo("前尘忆梦"));
#elif PAL3A
                Assert.That(View().Title, Is.EqualTo("前尘听梦"));
#endif
                Assert.That(parentCanvas.interactable, Is.True);
            }
            finally
            {
                typeof(MainMenu).GetField("_openOriginalDocuments", Members).SetValue(menu, originalFactory);
                states.LeaveDebugState();
                parentCanvas.interactable = true;
                menu.HideMenu();
                Pal3.Instance.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeMenuSliderBlocksDebugAndNonInteractiveInputWithVisualRollbackAndRecovery()
        {
            yield return BootAndEnter();
            CreateTestDevice<Mouse>();
            MainMenu menu = Get<MainMenu>();
            GameSettings settings = Get<GameSettings>();
            GameStateManager states = Get<GameStateManager>();
            CanvasGroup parentCanvas = (CanvasGroup)Field(menu, "_mainMenuCanvasGroup");
            float previousSpeed = settings.CameraRotationSpeed;

            try
            {
                settings.CameraRotationSpeed = 1f;
                menu.ShowMenu();
                Call(menu, "ShowNativeSettings");
                yield return null;

                yield return Activate(ButtonFor("操作"), "mouse");
                Slider speed = View().Selectables.OfType<Slider>().Single(slider => slider.name == "视角转动速度");
                float initialSpeed = speed.value;
                float initialHandleX = speed.handleRect.anchorMin.x;
                float initialFillX = speed.fillRect.anchorMax.x;
                Assert.That(initialSpeed, Is.EqualTo(1f).Within(0.001f));

                states.EnterDebugState();
                yield return DragSliderHorizontal(speed, 0.9f);
                Assert.That(speed.value, Is.EqualTo(initialSpeed).Within(0.001f), "Pointer drag cannot alter a slider during debug.");
                Assert.That(settings.CameraRotationSpeed, Is.EqualTo(initialSpeed).Within(0.001f));
                Assert.That(speed.handleRect.anchorMin.x, Is.EqualTo(initialHandleX).Within(0.001f));
                Assert.That(speed.fillRect.anchorMax.x, Is.EqualTo(initialFillX).Within(0.001f));

                speed.value = 2f;
                Assert.That(speed.value, Is.EqualTo(initialSpeed).Within(0.001f), "Blocked value mutation must roll back to accepted value.");
                Assert.That(settings.CameraRotationSpeed, Is.EqualTo(initialSpeed).Within(0.001f));
                Assert.That(speed.handleRect.anchorMin.x, Is.EqualTo(initialHandleX).Within(0.001f));
                Assert.That(speed.fillRect.anchorMax.x, Is.EqualTo(initialFillX).Within(0.001f));

                states.LeaveDebugState();
                yield return DragSliderHorizontal(speed, 0.9f);
                float acceptedSpeed = speed.value;
                float acceptedHandleX = speed.handleRect.anchorMin.x;
                float acceptedFillX = speed.fillRect.anchorMax.x;
                Assert.That(acceptedSpeed, Is.GreaterThan(1.4f), "Slider drag must resume after leaving debug.");
                Assert.That(settings.CameraRotationSpeed, Is.EqualTo(acceptedSpeed).Within(0.001f));
                Assert.That(acceptedHandleX, Is.EqualTo(speed.normalizedValue).Within(0.001f));
                Assert.That(acceptedFillX, Is.EqualTo(speed.normalizedValue).Within(0.001f));

                states.EnterDebugState();
                speed.value = 0.5f;
                Assert.That(speed.value, Is.EqualTo(acceptedSpeed).Within(0.001f), "Rollback must use the latest accepted slider value.");
                Assert.That(settings.CameraRotationSpeed, Is.EqualTo(acceptedSpeed).Within(0.001f));
                Assert.That(speed.handleRect.anchorMin.x, Is.EqualTo(acceptedHandleX).Within(0.001f));
                Assert.That(speed.fillRect.anchorMax.x, Is.EqualTo(acceptedFillX).Within(0.001f));
                states.LeaveDebugState();

                int committed = -1;
                Action back = () => menu.ShowNativeParty();
                Action<int> confirm = quantity =>
                {
                    committed = quantity;
                    back();
                };
                Call(menu, "ShowNativeQuantityPicker", "止血草", 3, 10, 12, confirm, back);
                yield return null;

                Slider quantitySlider = View().Selectables.OfType<Slider>().Single();
                yield return Activate(ButtonFor("+1"), "mouse");
                Assert.That(quantitySlider.value, Is.EqualTo(4f));
                float quantityHandleX = quantitySlider.handleRect.anchorMin.x;

                parentCanvas.interactable = false;
                Assert.That(quantitySlider.IsInteractable(), Is.False);
                quantitySlider.value = 9f;
                Assert.That(quantitySlider.value, Is.EqualTo(4f), "Disabled parent must roll back to the SetValueWithoutNotify baseline.");
                Assert.That(quantitySlider.handleRect.anchorMin.x, Is.EqualTo(quantityHandleX).Within(0.001f));

                parentCanvas.interactable = true;
                states.EnterDebugState();
                quantitySlider.value = 10f;
                Assert.That(quantitySlider.value, Is.EqualTo(4f));
                Assert.That(quantitySlider.handleRect.anchorMin.x, Is.EqualTo(quantityHandleX).Within(0.001f));

                states.LeaveDebugState();
                quantitySlider.value = 8f;
                Assert.That(quantitySlider.value, Is.EqualTo(8f));
                Assert.That(quantitySlider.handleRect.anchorMin.x, Is.EqualTo(quantitySlider.normalizedValue).Within(0.001f));
                yield return Activate(ButtonFor("确定"), "mouse");
                Assert.That(committed, Is.EqualTo(8));
            }
            finally
            {
                settings.CameraRotationSpeed = previousSpeed;
                parentCanvas.interactable = true;
                states.LeaveDebugState();
                menu.HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceDropsPressAcrossDebug() => HoldDialogueThroughDebug(head: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FloatingHeadDialogueDropsPressAcrossDebug() => HoldDialogueThroughDebug(head: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FloatingHeadDialogueDropsUndispatchedPressOnDebugExit() =>
            HoldDialogueThroughDebug(head: true, beforeDispatch: true);

        private IEnumerator HoldDialogueThroughDebug(bool head, bool beforeDispatch = false)
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            var dialogue = Get<DialogueManager>();
            var states = Get<GameStateManager>();
            using WaiterCapture capture = new();
            try
            {
                if (head)
                    Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(0, "头顶对白"));
                else
                    Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "第一项", "第二项" }));
                yield return null;
                yield return null;
                var waiter = capture.LastWaiter;
                Button button = head
                    ? ((GameObject)Field(dialogue, "_headCanvas")).GetComponentInChildren<Button>()
                    : ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).Last().GetComponentInChildren<Button>();
                var point = MenuButtonCenter(button);
                Assert.That(UI.PointerEventExtensions.HitAt(point).GetComponentInParent<Button>(), Is.SameAs(button));
                if (beforeDispatch)
                {
                    states.EnterDebugState();
                    yield return null;
                    // Leave debug after the first Down is recorded but before
                    // the event system dispatches it to this new bubble.
                    InputSystem.onAfterUpdate += states.LeaveDebugState;
                    try
                    {
                        SendContact(touch, 7, point, UnityEngine.InputSystem.TouchPhase.Began);
                        yield return null;
                    }
                    finally
                    {
                        InputSystem.onAfterUpdate -= states.LeaveDebugState;
                    }
                    Assert.That(states.IsDebugging, Is.False);
                }
                else
                {
                    SendContact(touch, 7, point, UnityEngine.InputSystem.TouchPhase.Began);
                    yield return null;
                    states.EnterDebugState();
                    yield return null;
                    states.LeaveDebugState();
                    yield return null;
                }
                SendContact(touch, 7, point, UnityEngine.InputSystem.TouchPhase.Ended);
                yield return null;
                Assert.That(waiter.ShouldWait(), Is.True, "Releasing a pre-debug press must not answer the dialogue.");
                yield return Activate(button, "touch");
                Assert.That(waiter.ShouldWait(), Is.False);
            }
            finally
            {
                states.LeaveDebugState();
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueSelectionButtonsBlockDuringDebugAndResumeBranchWaiterAfterRecovery()
        {
            yield return BootAndEnter();
            DialogueManager dialogue = Get<DialogueManager>();
            GameStateManager states = Get<GameStateManager>();
            using WaiterCapture capture = new();

            try
            {
                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "基准一", "基准二" }));
                yield return null;
                Button baseline = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons"))
                    .First()
                    .GetComponentInChildren<Button>();
                yield return Activate(baseline, "mouse");
                Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.Zero);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));

                Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "分支一", "分支二", "分支三" }));
                yield return null;
                IScriptRunnerWaiter waiter = capture.LastWaiter;
                Assert.That(waiter, Is.Not.Null);
                Assert.That(waiter.ShouldWait(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));

                Button[] buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons"))
                    .Select(item => item.GetComponentInChildren<Button>())
                    .ToArray();
                Assert.That(buttons.Length, Is.EqualTo(3));

                states.EnterDebugState();
                yield return Activate(buttons[2], "mouse");
                ExecuteEvents.Execute(
                    buttons[2].gameObject,
                    new BaseEventData(EventSystem.current),
                    ExecuteEvents.submitHandler);
                buttons[2].onClick.Invoke();

                Assert.That(waiter.ShouldWait(), Is.True, "Debug state must keep the selection waiter blocked.");
                Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.Zero, "Blocked click must not change the selected branch index.");
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled, Is.True);
                Assert.That(((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).Count(), Is.EqualTo(3));

                states.LeaveDebugState();
                yield return Activate(buttons[2], "touch");

                Assert.That(waiter.ShouldWait(), Is.False, "Leaving debug must allow committing the branch and releasing its waiter.");
                Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(2));
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(((Canvas)Field(dialogue, "_dialogueSelectionButtonsCanvas")).enabled, Is.False);
                Assert.That(((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).Count(), Is.Zero);
            }
            finally
            {
                states.LeaveDebugState();
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CanceledHeadTouchDoesNotAlsoSubmitOnGamepadContinue()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            using WaiterCapture capture = new();
            var touch = CreateTestDevice<Touchscreen>();
            var pad = CreateTestDevice<Gamepad>();
            try
            {
                Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(0, "第一个气泡"));
                yield return null;
                IScriptRunnerWaiter first = capture.LastWaiter;
                var canvas = (GameObject)Field(dialogue, "_headCanvas");
                Button button = canvas.GetComponentInChildren<Button>();
                yield return CancelMenuTap(touch, MenuButtonCenter(button));
                Assert.That(first.ShouldWait(), Is.True);
                Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(1, "第二个气泡"));
                yield return null;
                IScriptRunnerWaiter second = capture.LastWaiter;
                Assert.That(second.ShouldWait(), Is.True);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(second.ShouldWait(), Is.False);
                Assert.That(first.ShouldWait(), Is.True);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.Not.SameAs(button.gameObject));
            }
            finally
            {
                dialogue.Execute(new ResetGameStateCommand());
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FloatingHeadDialogueButtonBlocksDuringDebugAndNonOwnerStateThenClosesAndReleasesWaiter()
        {
            yield return BootAndEnter();
            CreateTestDevice<Mouse>();
            DialogueManager dialogue = Get<DialogueManager>();
            GameStateManager states = Get<GameStateManager>();
            using WaiterCapture capture = new();

            try
            {
                Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(0, "头顶对白调试测试"));
                yield return null;

                IScriptRunnerWaiter firstWaiter = capture.LastWaiter;
                Assert.That(firstWaiter, Is.Not.Null);
                Assert.That(firstWaiter.ShouldWait(), Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));

                GameObject headCanvas = (GameObject)Field(dialogue, "_headCanvas");
                Assert.That(headCanvas, Is.Not.Null);
                Button firstButton = headCanvas.GetComponentInChildren<Button>(includeInactive: true);
                Assert.That(firstButton != null && firstButton.gameObject.activeInHierarchy, Is.True);
                IDictionary heads = (IDictionary)Field(dialogue, "_heads");
                var touch = CreateTestDevice<Touchscreen>();
                yield return CancelMenuTap(touch, MenuButtonCenter(firstButton));
                Assert.That(firstWaiter.ShouldWait(), Is.True);
                Assert.That(heads.Contains(0), Is.True);

                states.EnterDebugState();
                yield return Activate(firstButton, "mouse");
                ExecuteEvents.Execute(
                    firstButton.gameObject,
                    new BaseEventData(EventSystem.current),
                    ExecuteEvents.submitHandler);
                firstButton.onClick.Invoke();
                Assert.That(firstWaiter.ShouldWait(), Is.True, "Debug state must block closing a floating head dialogue.");
                Assert.That(heads.Contains(0), Is.True);
                Assert.That(firstButton != null && firstButton.gameObject.activeInHierarchy, Is.True);

                states.LeaveDebugState();
                Assert.That(states.TryGoToState(GameState.UI), Is.True);
                yield return Activate(firstButton, "mouse");
                firstButton.onClick.Invoke();
                Assert.That(firstWaiter.ShouldWait(), Is.True, "Head dialogue cannot close while UI owns input.");
                Assert.That(heads.Contains(0), Is.True);

                Assert.That(states.TryGoToState(GameState.Cutscene), Is.True);
                Pal3.Instance.Execute(new DialogueRenderHeadTextCommand(0, "新的头顶对白"));
                IScriptRunnerWaiter secondWaiter = capture.LastWaiter;
                Assert.That(firstWaiter.ShouldWait(), Is.False);
                Assert.That(secondWaiter, Is.Not.Null);
                Assert.That(secondWaiter.ShouldWait(), Is.True);

                firstButton.onClick.Invoke();
                ExecuteEvents.Execute(
                    firstButton.gameObject,
                    new PointerEventData(EventSystem.current)
                    {
                        pointerId = -1,
                        button = PointerEventData.InputButton.Left,
                    },
                    ExecuteEvents.pointerClickHandler);
                Assert.That(secondWaiter.ShouldWait(), Is.True, "Replaced head-dialogue button must not close the active slot owner.");
                Assert.That(heads.Contains(0), Is.True);

                yield return null;
                Button activeButton = headCanvas.GetComponentInChildren<Button>(includeInactive: false);
                Assert.That(activeButton, Is.Not.Null);
                Assert.That(activeButton.IsInteractable(), Is.True);

                yield return Activate(activeButton, "mouse");
                Assert.That(secondWaiter.ShouldWait(), Is.False, "Active head dialogue must close and release its waiter once Cutscene owns input.");
                Assert.That(heads.Contains(0), Is.False);
            }
            finally
            {
                states.LeaveDebugState();
                dialogue.Execute(new ResetGameStateCommand());
                states.TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        private static IEnumerator DragSliderHorizontal(Slider slider, float targetNormalized)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
            {
                mouse = CreateTestDevice<Mouse>();
            }

            Canvas.ForceUpdateCanvases();
            RectTransform rect = (RectTransform)slider.transform;
            Vector3[] corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 start = Vector2.Lerp(corners[0], corners[2], 0.5f);
            List<RaycastResult> hits = new();
            EventSystem.current.RaycastAll(
                new PointerEventData(EventSystem.current)
                {
                    position = start,
                },
                hits);
            Assert.That(
                hits.Count > 0 &&
                (hits[0].gameObject == slider.gameObject || hits[0].gameObject.transform.IsChildOf(slider.transform)),
                Is.True,
                "Expected draggable slider target: " + slider.name);

            Vector2 leftMid = (corners[0] + corners[1]) * 0.5f;
            Vector2 rightMid = (corners[2] + corners[3]) * 0.5f;
            Vector2 end = Vector2.Lerp(leftMid, rightMid, targetNormalized);

            InputSystem.QueueStateEvent(
                mouse,
                new MouseState
                {
                    position = start + Vector2.one * 2f,
                });
            yield return null;
            InputSystem.QueueStateEvent(
                mouse,
                new MouseState
                {
                    position = start,
                }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(
                mouse,
                new MouseState
                {
                    position = end,
                }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(
                mouse,
                new MouseState
                {
                    position = end,
                });
            yield return null;
        }

        private sealed class PendingDocumentRequest : IOriginalDocumentRequest
        {
            private int _disposals;

            internal int Disposals => Volatile.Read(ref _disposals);

            public OriginalDocumentSelection Poll()
            {
                return new OriginalDocumentSelection(OriginalDocumentStatus.Pending);
            }

            public void Dispose()
            {
                Interlocked.Increment(ref _disposals);
            }
        }

        private sealed class WaiterCapture : IDisposable, ICommandExecutor<ScriptRunnerAddWaiterRequest>
        {
            internal IScriptRunnerWaiter LastWaiter
            {
                get;
                private set;
            }

            internal WaiterCapture()
            {
                CommandExecutorRegistry<ICommand>.Instance.Register(this);
            }

            public void Execute(ScriptRunnerAddWaiterRequest command)
            {
                LastWaiter = command.Waiter;
            }

            public void Dispose()
            {
                CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
            }
        }
    }
}
