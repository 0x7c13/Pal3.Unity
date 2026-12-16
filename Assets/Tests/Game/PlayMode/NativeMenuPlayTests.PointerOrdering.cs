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
    using BattleEditor;
    using BattleHudIntentKind = global::Pal3.Battle.Presentation.BattleHudIntentKind;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Settings;
    using State;
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using Input;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.EnhancedTouch;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    public sealed partial class NativeMenuPlayTests
    {
        private static void SendContact(Touchscreen screen, int id, Vector2 position, TouchPhase phase)
        {
            InputSystem.QueueStateEvent(screen, new TouchState { touchId = id, phase = phase, position = position });
        }

        private sealed class QuantityInput
        {
            internal readonly List<int> Submitted = new();
            internal readonly Mouse Mouse = CreateTestDevice<Mouse>();
            internal readonly Touchscreen Screen = CreateTestDevice<Touchscreen>();
            internal readonly Vector2 Blank = new(12f, 12f);

            internal Vector2 Confirm => MenuButtonCenter(ButtonFor("确定"));
            internal Slider Slider => View().Selectables.OfType<Slider>().Single();

            internal Vector2 Point(float x = 0)
            {
                var rect = (RectTransform)Slider.transform;
                return RectTransformUtility.WorldToScreenPoint(null,
                    rect.TransformPoint(rect.rect.center + Vector2.right * (rect.rect.width * x)));
            }

            internal void Down(int id, Vector2 position) => SendContact(Screen, id, position, TouchPhase.Began);

            internal void Move(int id, Vector2 position) => SendContact(Screen, id, position, TouchPhase.Moved);

            internal void Up(int id, Vector2 position) => SendContact(Screen, id, position, TouchPhase.Ended);
        }

        private IEnumerator WithQuantityInput(Func<QuantityInput, IEnumerator> run)
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var picker = new QuantityInput();
            bool previousMerging = InputSystem.settings.disableRedundantEventsMerging;
            try
            {
                menu.ShowMenu();
                Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.True);
                Call(menu, "ShowNativeQuantityPicker", "止血草", 1, 5, 12,
                    (Action<int>)picker.Submitted.Add, (Action)(() => menu.ShowNativeParty()));
                yield return null;
                yield return run(picker);
            }
            finally
            {
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
            Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.EqualTo(previousMerging));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsIgnoreEarlierDisabledScrollArrow() => CheckDisabledScrollControl(rowFirst: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsPreserveReleaseBeforeDisabledArrow() => CheckDisabledScrollControl(rowFirst: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsIgnoreDisabledTrack() => CheckDisabledScrollControl(rowFirst: true, track: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsIgnoreSwipeFromDisabledArrow() =>
            CheckDisabledScrollControl(rowFirst: true, swipe: true);

        private IEnumerator CheckDisabledScrollControl(bool rowFirst, bool track = false, bool swipe = false)
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var row = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                var scroll = row.GetComponentInParent<ScrollRect>();
                Selectable control = track ? scroll.verticalScrollbar :
                    scroll.transform.Find("Scrollbar/ScrollUp").GetComponent<Button>();
                int clicks = 0;
                row.onClick = new Button.ButtonClickedEvent();
                row.onClick.AddListener(() => clicks++);
                Vector2 blank = new(12, 12);
                SendContact(touch, 1, blank, TouchPhase.Began);
                if (rowFirst)
                    SendContact(touch, 2, MenuButtonCenter(row), TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, blank, TouchPhase.Ended);
                yield return null;
                var point = ScreenCenter((RectTransform)control.transform);
                control.interactable = false;
                if (rowFirst)
                {
                    SendContact(touch, 2, MenuButtonCenter(row), TouchPhase.Ended);
                    SendContact(touch, 3, point, TouchPhase.Began);
                    yield return null;
                    SendContact(touch, 3, point, TouchPhase.Ended);
                }
                else
                {
                    SendContact(touch, 2, point, TouchPhase.Began);
                    SendContact(touch, 3, MenuButtonCenter(row), TouchPhase.Began);
                    yield return null;
                    SendContact(touch, 3, MenuButtonCenter(row), TouchPhase.Ended);
                    SendContact(touch, 2, point, TouchPhase.Ended);
                }
                yield return null;
                Assert.That(clicks, Is.EqualTo(1));

                // Even its parent scroll rect should leave a held row alone.
                SendContact(touch, 4, MenuButtonCenter(row), TouchPhase.Began);
                yield return null;
                control.interactable = false;
                SendContact(touch, 5, point, TouchPhase.Began);
                if (swipe)
                {
                    point = MenuButtonCenter(row);
                    SendContact(touch, 5, point, TouchPhase.Moved);
                }
                yield return null;
                SendContact(touch, 5, point, TouchPhase.Ended);
                SendContact(touch, 4, MenuButtonCenter(row), TouchPhase.Ended);
                yield return null;
                Assert.That(clicks, Is.EqualTo(2));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderPreservesBothTapsBeforeSlider() =>
            WithQuantityInput(picker => CheckReversedTaps(picker, held: false));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderPreservesReleaseAndTapBeforeSlider() =>
            WithQuantityInput(picker => CheckReversedTaps(picker, held: true));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderHidingSliderKeepsEarlierTap() =>
            WithQuantityInput(picker => CheckReversedTaps(picker, held: false, hideSlider: true));

        private static IEnumerator CheckReversedTaps(QuantityInput picker, bool held, bool hideSlider = false)
        {
            // uGUI moves the last two pointers into the slots freed by the
            // blank touches. It can process Slider, Confirm, Max in that order.
            Vector2 max = MenuButtonCenter(ButtonFor("最多"));
            Vector2 midpoint = picker.Point();
            if (hideSlider)
                ButtonFor("最多").onClick.AddListener(() => picker.Slider.gameObject.SetActive(false));
            picker.Down(1, picker.Blank);
            picker.Down(2, picker.Blank * 2);
            if (held)
                picker.Down(3, max);
            yield return null;
            picker.Up(1, picker.Blank);
            picker.Up(2, picker.Blank * 2);
            yield return null;
            if (!held)
                picker.Down(3, max);
            picker.Up(3, max);
            picker.Down(4, picker.Confirm);
            picker.Up(4, picker.Confirm);
            picker.Down(5, midpoint);
            yield return null;
            picker.Up(5, midpoint);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));
            if (!hideSlider)
                Assert.That(picker.Slider.value, Is.EqualTo(3));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderEarlierSliderCannotStealButtonFocus() =>
            WithQuantityInput(CheckEarlierSliderFocus);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderBlankSlideCannotClearButtonFocus() =>
            WithQuantityInput(CheckBlankSlideFocus);

        private static IEnumerator CheckBlankSlideFocus(QuantityInput picker)
        {
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Down(2, picker.Blank);
            picker.Move(2, picker.Point());
            picker.Down(3, picker.Confirm);
            yield return null;
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("确定").gameObject));
            picker.Up(2, picker.Point());
            picker.Up(3, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 1 }));
        }

        private static IEnumerator CheckEarlierSliderFocus(QuantityInput picker)
        {
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Down(2, picker.Point());
            picker.Up(2, picker.Point());
            picker.Down(3, picker.Confirm);
            yield return null;
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("确定").gameObject));
            picker.Up(3, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 3 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderHoverKeepsInputBeforeTakeover() =>
            WithQuantityInput(CheckHoverDuringHandoff);

        private static IEnumerator CheckHoverDuringHandoff(QuantityInput picker)
        {
            var max = MenuButtonCenter(ButtonFor("最多"));
            picker.Down(1, picker.Blank);
            picker.Down(2, max);
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Blank });
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;

            // uGUI moves the slider into the free slot. Its value must be applied
            // after the older tap, even if hover retires the slider before flush.
            picker.Up(2, max);
            picker.Down(3, picker.Point());
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            picker.Move(3, picker.Point(-.4f));
            yield return null;
            picker.Up(3, picker.Point(-.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            Assert.That(picker.Submitted, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RenderPreviewKeepsEarlierCommitOnSameSlider() => CheckRenderPreview(reuse: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RenderPreviewReusedTouchCommitsAndCancels() => CheckRenderPreview(reuse: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator RenderPreviewCommitsOrdinaryReleaseBeforeReuse() =>
            CheckRenderPreview(reuse: true, ordinaryFirst: true);

        private IEnumerator CheckRenderPreview(bool reuse, bool ordinaryFirst = false)
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            var previous = (settings.Upscaling, settings.UpscalingQuality, settings.ResolutionScale);
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                settings.Upscaling = UpscalingMethod.Basic;
                settings.UpscalingQuality = UpscalingQuality.Custom;
                settings.ResolutionScale = 1;
                menu.ShowMenu();
                Call(menu, "ShowNativeDisplaySettings");
                yield return null;
                var slider = View().Selectables.OfType<Slider>().Single(s => s.name == "渲染比例");
                var rect = (RectTransform)slider.transform;
                Vector2 Point(float x) => RectTransformUtility.WorldToScreenPoint(null,
                    rect.TransformPoint(rect.rect.center + Vector2.right * (rect.rect.width * x)));

                var blank = new Vector2(12, 12);
                if (!ordinaryFirst)
                {
                    SendContact(touch, 1, blank, TouchPhase.Began);
                    yield return null;
                    SendContact(touch, 1, blank, TouchPhase.Ended);
                }
                if (reuse)
                {
                    // The driver settles reused touches in LateUpdate, after test coroutines.
                    SendContact(touch, 1, Point(0), TouchPhase.Began);
                    yield return null;
                    yield return null;
                    Assert.That(slider.value, Is.LessThan(1f));
                    Assert.That(settings.ResolutionScale, Is.EqualTo(1f));
                    SendContact(touch, 1, Point(0), TouchPhase.Ended);
                    SendContact(touch, 1, Point(-.35f), TouchPhase.Began);
                }
                else
                {
                    yield return null;
                    // The second press is delivered first after the old slot is freed.
                    SendContact(touch, 2, Point(0), TouchPhase.Began);
                    SendContact(touch, 2, Point(0), TouchPhase.Ended);
                    SendContact(touch, 3, Point(-.35f), TouchPhase.Began);
                }
                yield return null;
                if (reuse)
                    yield return null;
                float committed = settings.ResolutionScale;
                Assert.That(committed, Is.LessThan(1f));
                Assert.That(slider.value, Is.LessThan(committed));
                SendContact(touch, reuse ? 1 : 3, Point(-.35f), TouchPhase.Canceled);
                yield return null;
                if (reuse)
                    yield return null;
                Assert.That(slider.value, Is.EqualTo(committed).Within(.01f));
                Assert.That(settings.ResolutionScale, Is.EqualTo(committed));
                if (reuse)
                {
                    SendContact(touch, 1, blank, TouchPhase.Began);
                    yield return null;
                    SendContact(touch, 1, blank, TouchPhase.Ended);
                    SendContact(touch, 1, Point(-.35f), TouchPhase.Began);
                    yield return null;
                    yield return null;
                    Assert.That(slider.value, Is.LessThan(committed));
                    InputSystem.RemoveDevice(touch);
                    Assert.That(View().Highlights.Presses.PressedControl, Is.Null);
                    Assert.That(slider.value, Is.EqualTo(committed).Within(.01f));
                    Assert.That(settings.ResolutionScale, Is.EqualTo(committed));
                }
            }
            finally
            {
                menu.HideMenu();
                settings.ResolutionScale = previous.ResolutionScale;
                settings.UpscalingQuality = previous.UpscalingQuality;
                settings.Upscaling = previous.Upscaling;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderMouseRepressKeepsCompletedTap() =>
            WithQuantityInput(CheckReleaseAndRepress);

        private static IEnumerator CheckReleaseAndRepress(QuantityInput picker)
        {
            var click = new MouseState { position = picker.Confirm }.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(picker.Mouse, click);
            yield return null;
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            InputSystem.QueueStateEvent(picker.Mouse, click);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 1 }));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 1 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReplaysMouseRepressDrag() =>
            WithQuantityInput(CheckMouseRepressDrag);

        private static IEnumerator CheckMouseRepressDrag(QuantityInput picker)
        {
            void MouseAt(Vector2 point, bool down)
            {
                var state = new MouseState { position = point };
                InputSystem.QueueStateEvent(picker.Mouse, down ? state.WithButton(MouseButton.Left) : state);
            }

            MouseAt(picker.Blank, true);
            yield return null;
            MouseAt(picker.Blank, false);
            MouseAt(picker.Point(), true);
            yield return null;
            // The driver replays missed presses in LateUpdate, after the coroutine.
            yield return null;
            Assert.That(View().Highlights.Presses.PressedControl, Is.SameAs(picker.Slider));
            MouseAt(picker.Point(.4f), true);
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            MouseAt(picker.Point(.4f), false);
            yield return null;
            yield return null;
            Assert.That(View().Highlights.Presses.PressedControl, Is.Null);
            Assert.That(picker.Submitted, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderUsesReleasePosition() =>
            WithQuantityInput(CheckSliderReleasePosition);

        private static IEnumerator CheckSliderReleasePosition(QuantityInput picker)
        {
            foreach (bool reuse in new[] { false, true })
            {
                if (reuse)
                {
                    picker.Down(1, picker.Blank);
                    yield return null;
                    picker.Up(1, picker.Blank);
                }
                picker.Down(1, picker.Point());
                if (reuse)
                    picker.Move(1, picker.Point(-.4f));
                else
                    yield return null;
                // The final sample may arrive only with the release.
                picker.Up(1, picker.Point(.4f));
                picker.Down(2, picker.Confirm);
                yield return null;
                Assert.That(picker.Submitted, Is.Empty);
                picker.Up(2, picker.Confirm);
                yield return null;
                Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));
                picker.Submitted.Clear();
                yield return null;
            }

            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point(), buttons = 1 });
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point(.4f) });
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            Assert.That(picker.Submitted, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderMouseRepressCannotSubmitBlankOrigin() =>
            WithQuantityInput(CheckMouseRepress);

        private static IEnumerator CheckMouseRepress(QuantityInput picker)
        {
            Vector2 add = MenuButtonCenter(ButtonFor("+1"));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = add }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = add });
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Blank }.WithButton(MouseButton.Left));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm }.WithButton(MouseButton.Left));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsPreserveEarlierCompletedTapWhenAnotherRowIsPressed()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var first = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                var second = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_02");
                int clicks = 0;
                first.onClick.RemoveAllListeners();
                first.onClick.AddListener(() => clicks++);
                Vector2 blank = new(12, 12);
                SendContact(touch, 1, blank, TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, blank, TouchPhase.Ended);
                yield return null;
                SendContact(touch, 2, MenuButtonCenter(first), TouchPhase.Began);
                SendContact(touch, 2, MenuButtonCenter(first), TouchPhase.Ended);
                SendContact(touch, 3, MenuButtonCenter(second), TouchPhase.Began);
                yield return null;
                yield return null;
                Assert.That(clicks, Is.EqualTo(1));
                SendContact(touch, 3, MenuButtonCenter(second), TouchPhase.Canceled);
                yield return null;
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderSlideCannotEnablePendingConfirmation() =>
            WithQuantityInput(CheckDisabledPress);

        private static IEnumerator CheckDisabledPress(QuantityInput picker)
        {
            var confirm = ButtonFor("确定");
            var point = MenuButtonCenter(confirm);
            confirm.interactable = false;
            picker.Down(1, point);
            yield return null;
            confirm.interactable = true;
            picker.Down(2, picker.Blank);
            picker.Move(2, picker.Confirm);
            yield return null;
            picker.Up(1, picker.Confirm);
            yield return null;
            picker.Up(2, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Down(3, picker.Confirm);
            yield return null;
            picker.Up(3, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 1 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueRemembersCompetingTouchAfterItMovesAway()
        {
            yield return BootAndEnter();
            var screen = _activeFieldInput.AddDevice<Touchscreen>();
            var dialogue = Get<DialogueManager>();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "第一项", "第二项" }));
            yield return null;
            yield return null;
            var buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons"))
                .Select(item => item.GetComponentInChildren<Button>()).ToArray();
            yield return CheckCompetingTouch(screen, buttons[0], MenuButtonCenter(buttons[0]),
                MenuButtonCenter(buttons[1]), new Vector2(12, 12));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapRemembersCompetingTouchAfterItMovesAway()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            yield return WorldMapNativeReady();
            Call(fixture.Map, "SelectRegion", fixture.Current);
            yield return WorldMapNativeReady();
            var yes = WorldMapNativeButton(fixture.View, "确定");
            var no = WorldMapNativeButton(fixture.View, "取消");
            var blank = WorldMapNativePoint((RectTransform)Field(fixture.View, "_viewport"), new Vector2(600, 520));
            yield return CheckCompetingTouch(fixture.Touch, yes, WorldMapNativeFindPoint(yes), WorldMapNativeFindPoint(no), blank);
        }

        private static IEnumerator CheckCompetingTouch(Touchscreen screen, Button first, Vector2 start,
            Vector2 other, Vector2 blank)
        {
            int clicks = 0;
            first.onClick.RemoveAllListeners();
            first.onClick.AddListener(() => clicks++);
            SendContact(screen, 1, start, TouchPhase.Began);
            yield return null;
            SendContact(screen, 2, other, TouchPhase.Began);
            SendContact(screen, 2, blank, TouchPhase.Moved);
            yield return null;
            SendContact(screen, 1, start, TouchPhase.Ended);
            yield return null;
            SendContact(screen, 2, blank, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks, Is.Zero);
            SendContact(screen, 3, start, TouchPhase.Began);
            yield return null;
            SendContact(screen, 3, start, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderMouseCrossingCannotReviveConfirmation() =>
            WithQuantityInput(CheckMouseCrossing);

        private static IEnumerator CheckMouseCrossing(QuantityInput picker)
        {
            var cancel = new MouseState { position = MenuButtonCenter(ButtonFor("取消")) };
            var blank = new MouseState { position = picker.Blank };
            foreach (bool returnToCancel in new[] { false, true })
            {
                InputSystem.QueueStateEvent(picker.Mouse, returnToCancel ? cancel : blank);
                yield return null;
                picker.Down(1, picker.Confirm);
                yield return null;
                InputSystem.QueueStateEvent(picker.Mouse, returnToCancel ? blank : cancel);
                InputSystem.QueueStateEvent(picker.Mouse, returnToCancel ? cancel : blank);
                picker.Up(1, picker.Confirm);
                yield return null;
                Assert.That(picker.Submitted, Is.Empty);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReplaysReusedSliderBeforeConfirm() =>
            WithQuantityInput(CheckReusedSlider);

        private static IEnumerator CheckReusedSlider(QuantityInput picker)
        {
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            picker.Down(1, picker.Point());
            picker.Down(2, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Up(2, picker.Confirm);
            picker.Up(1, picker.Point());
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 3 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReusedTouchDragsBeforeLaterConfirmation() =>
            WithQuantityInput(picker => CheckReusedDrag(picker, secondFinger: false));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReusedTouchKeepsTheFirstDrag() =>
            WithQuantityInput(picker => CheckReusedDrag(picker, secondFinger: true));

        private static IEnumerator CheckReusedDrag(QuantityInput picker, bool secondFinger)
        {
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            picker.Down(1, picker.Point());
            if (secondFinger)
                picker.Down(2, picker.Point(-.4f));
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            Assert.That(View().Highlights.Presses.PressedControl, Is.SameAs(picker.Slider));
            if (secondFinger)
                picker.Up(2, picker.Point(-.4f));
            picker.Move(1, picker.Point(.4f));
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            picker.Down(3, picker.Confirm);
            picker.Move(1, picker.Point(-.4f));
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Up(1, picker.Point(-.4f));
            picker.Up(3, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReusedTouchSettlesWithoutAnotherPress() =>
            WithQuantityInput(CheckReusedRelease);

        private static IEnumerator CheckReusedRelease(QuantityInput picker)
        {
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            picker.Down(1, picker.Point());
            picker.Move(1, picker.Point(.4f));
            picker.Up(1, picker.Point(.4f));
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            Assert.That(View().Highlights.Presses.PressedControl, Is.Null);
            picker.Down(2, picker.Point(-.4f));
            yield return null;
            picker.Up(2, picker.Point(-.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(1));
            Assert.That(picker.Submitted, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderCapturesSliderBeforeLeavingTrack() =>
            WithQuantityInput(CheckSliderOrigin);

        private static IEnumerator CheckSliderOrigin(QuantityInput picker)
        {
            foreach (bool reuse in new[] { false, true })
            {
                if (reuse)
                {
                    picker.Down(1, picker.Blank);
                    yield return null;
                    picker.Up(1, picker.Blank);
                }
                picker.Down(1, picker.Point());
                picker.Move(1, picker.Blank);
                yield return null;
                yield return null;
                Assert.That(View().Highlights.Presses.PressedControl, Is.SameAs(picker.Slider), $"reuse={reuse}");
                picker.Move(1, picker.Point(.4f));
                yield return null;
                picker.Up(1, picker.Point(.4f));
                yield return null;
                yield return null;
                Assert.That(picker.Slider.value, Is.EqualTo(5));
                Assert.That(View().Highlights.Presses.PressedControl, Is.Null);
                Assert.That(picker.Submitted, Is.Empty);
                picker.Down(2, picker.Confirm);
                yield return null;
                picker.Up(2, picker.Confirm);
                yield return null;
                Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));
                picker.Submitted.Clear();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderSameFrameCancelRespectsTakeover() =>
            WithQuantityInput(CheckSameFrameCancel);

        private static IEnumerator CheckSameFrameCancel(QuantityInput picker)
        {
            foreach (bool reuse in new[] { false, true })
            {
                foreach (bool cancelFirst in new[] { true, false })
                {
                    picker.Down(3, picker.Point(-.4f));
                    yield return null;
                    picker.Up(3, picker.Point(-.4f));
                    yield return null;
                    Assert.That(picker.Slider.value, Is.EqualTo(1));
                    if (reuse)
                    {
                        picker.Down(1, picker.Blank);
                        yield return null;
                        picker.Up(1, picker.Blank);
                    }
                    picker.Down(1, picker.Point());
                    picker.Move(1, picker.Point(.4f));
                    if (cancelFirst)
                        SendContact(picker.Screen, 1, picker.Point(.4f), TouchPhase.Canceled);
                    picker.Down(2, picker.Confirm);
                    if (!cancelFirst)
                        SendContact(picker.Screen, 1, picker.Point(.4f), TouchPhase.Canceled);
                    yield return null;
                    Assert.That(picker.Submitted, Is.Empty);
                    picker.Up(2, picker.Confirm);
                    yield return null;
                    yield return null;
                    Assert.That(picker.Submitted, Is.EqualTo(new[] { cancelFirst ? 1 : 5 }),
                        $"reuse={reuse}, cancelFirst={cancelFirst}");
                    picker.Submitted.Clear();
                }
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderCancelAfterConfirmationPreservesMovement() =>
            WithQuantityInput(CheckCancelAfterConfirmation);

        private static IEnumerator CheckCancelAfterConfirmation(QuantityInput picker)
        {
            foreach (bool compact in new[] { false, true })
            {
                // Free an older slot so uGUI can also dispatch the confirmation first.
                if (compact)
                    picker.Down(3, picker.Blank);
                picker.Down(1, picker.Point());
                yield return null;
                if (compact)
                {
                    picker.Up(3, picker.Blank);
                    yield return null;
                }
                picker.Move(1, picker.Point(.4f));
                picker.Down(2, picker.Confirm);
                SendContact(picker.Screen, 1, picker.Point(-.4f), TouchPhase.Canceled);
                yield return null;
                Assert.That(picker.Submitted, Is.Empty);
                picker.Up(2, picker.Confirm);
                yield return null;
                Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }), $"compact={compact}");
                picker.Submitted.Clear();
                yield return null;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReusedTouchHonorsCancellationBoundary() =>
            WithQuantityInput(CheckCancellationBoundary);

        private static IEnumerator CheckCancellationBoundary(QuantityInput picker)
        {
            foreach (bool cancelFirst in new[] { false, true })
            {
                picker.Down(1, picker.Blank);
                picker.Down(2, picker.Blank);
                yield return null;
                picker.Up(1, picker.Blank);
                picker.Down(1, picker.Point());
                yield return null;
                yield return null;
                Assert.That(View().Highlights.Presses.PressedControl, Is.SameAs(picker.Slider));
                if (cancelFirst)
                    SendContact(picker.Screen, 1, picker.Point(), TouchPhase.Canceled);
                picker.Up(2, picker.Blank);
                picker.Down(2, picker.Point(.4f));
                if (!cancelFirst)
                    SendContact(picker.Screen, 1, picker.Point(), TouchPhase.Canceled);
                yield return null;
                yield return null;
                Assert.That(picker.Slider.value, Is.EqualTo(cancelFirst ? 5 : 3));
                Assert.That(View().Highlights.Presses.PressedControl, Is.SameAs(cancelFirst ? picker.Slider : null));
                picker.Up(2, picker.Point(.4f));
                yield return null;
                yield return null;
                Assert.That(picker.Submitted, Is.Empty);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapPanStopsBeforeLaterMoveOnRegionPress() => CheckWorldMapPanTakeover(blank: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapPanStopsBeforeLaterMoveOnBlankPress() => CheckWorldMapPanTakeover(blank: true);

        private IEnumerator CheckWorldMapPanTakeover(bool blank)
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            var view = fixture.View;
            view.FocusRegion(fixture.Current, reveal: true);
            yield return WorldMapNativeReady();
            var viewport = (RectTransform)Field(view, "_viewport");
            var region = ((Dictionary<int, Button>)Field(view, "_buttons"))[fixture.Current];
            Vector2 start = WorldMapNativePoint(viewport, new Vector2(600, 520));
            Vector2 Offset() => (Vector2)Field(view, "_offset");
            Vector2 initial = Offset();
            Vector2 direction = Vector2.right * (initial.x > 300 ? 1 : -1);
            Vector2 drag = start + direction * 24;
            Vector2 end = drag + direction * 50;
            SendContact(fixture.Touch, 1, start, TouchPhase.Began);
            yield return null;
            SendContact(fixture.Touch, 1, drag, TouchPhase.Moved);
            yield return null;
            Vector2 before = Offset();
            var surface = viewport.GetComponent<GameSystems.WorldMap.WorldMapPanSurface>();
            Assert.That(surface.Highlights.Presses.HasActivePress(surface), Is.True);
#if PAL3
            // Only PAL3's map is larger than its viewport.
            Assert.That(before, Is.Not.EqualTo(initial));
#endif
            Vector2 hit = blank ? start : WorldMapNativeFindPoint(region);
            if (blank)
                Assert.That(UI.PointerEventExtensions.HitAt(hit), Is.SameAs(viewport.gameObject));
            SendContact(fixture.Touch, 2, hit, TouchPhase.Began);
            SendContact(fixture.Touch, 1, end, TouchPhase.Moved);
            yield return null;
            Assert.That(Offset(), Is.EqualTo(before));
            Assert.That(surface.Highlights.Presses.HasActivePress(surface), Is.False);
            Assert.That(WorldMapNativeHit(hit), Is.SameAs(blank ? null : region));
            SendContact(fixture.Touch, 1, end, TouchPhase.Ended);
            SendContact(fixture.Touch, 2, hit, TouchPhase.Ended);
            yield return null;
            Assert.That(view.HasDialog, Is.EqualTo(!blank));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator VolumeSliderReusedTouchSettlesPreviousDrag() => CheckVolumeHandoff(hover: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator VolumeSliderReusedTouchPreservesLaterHover() => CheckVolumeHandoff(hover: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator VolumeSliderOrdinaryTouchPreservesLaterHover() => CheckVolumeHandoff(hover: true, reuse: false);

        private IEnumerator CheckVolumeHandoff(bool hover, bool reuse = true)
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            var previous = (settings.MusicVolume, settings.SfxVolume);
            var mouse = CreateTestDevice<Mouse>();
            var pad = CreateTestDevice<Gamepad>();
            var screen = CreateTestDevice<Touchscreen>();
            try
            {
                settings.MusicVolume = settings.SfxVolume = 0;
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                Slider music = View().Selectables.OfType<Slider>().Single(s => s.name == "音乐");
                Slider sfx = View().Selectables.OfType<Slider>().Single(s => s.name == "音效");
                Vector2 Point(Slider slider, float fraction)
                {
                    var area = (RectTransform)slider.handleRect.parent;
                    float y = slider.direction == Slider.Direction.BottomToTop ? fraction : 1 - fraction;
                    return RectTransformUtility.WorldToScreenPoint(null, area.TransformPoint(
                        area.rect.center + Vector2.up * ((y - .5f) * area.rect.height)));
                }

                var blank = new Vector2(12, 12);
                Vector2 sound = Point(sfx, .5f);
                if (hover)
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = blank });
                    yield return null;
                    if (reuse)
                    {
                        SendContact(screen, 2, blank, TouchPhase.Began);
                        SendContact(screen, 2, blank, TouchPhase.Ended);
                    }
                    SendContact(screen, 2, Point(music, .3f), TouchPhase.Began);
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = sound });
                    yield return null;
                    yield return null;
                    Assert.That(music.value, Is.EqualTo(.3f).Within(.02f));
                    Assert.That(View().Highlights.Presses.PressedControl, Is.Null);
                    Get<InputManager>().RecordActiveDevice(pad);
                    Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(sfx.gameObject));
                    SendContact(screen, 2, Point(music, .3f), TouchPhase.Ended);
                    yield return null;
                }
                else
                {
                    SendContact(screen, 1, Point(music, .3f), TouchPhase.Began);
                    SendContact(screen, 2, blank, TouchPhase.Began);
                    yield return null;
                    Assert.That(music.value, Is.EqualTo(.3f).Within(.02f));
                    SendContact(screen, 1, Point(music, .6f), TouchPhase.Moved);
                    SendContact(screen, 2, blank, TouchPhase.Ended);
                    SendContact(screen, 2, sound, TouchPhase.Began);
                    SendContact(screen, 1, Point(music, .9f), TouchPhase.Moved);
                    yield return null;
                    yield return null;
                    Assert.That(sfx.value, Is.EqualTo(.5f).Within(.02f));
                    Assert.That(music.value, Is.EqualTo(.6f).Within(.02f));
                    SendContact(screen, 1, Point(music, .9f), TouchPhase.Ended);
                    SendContact(screen, 2, sound, TouchPhase.Ended);
                    yield return null;
                    yield return null;
                    Assert.That(settings.MusicVolume, Is.EqualTo(.6f).Within(.02f));
                }
            }
            finally
            {
                menu.HideMenu();
                settings.MusicVolume = previous.MusicVolume;
                settings.SfxVolume = previous.SfxVolume;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapBlankPressRetiresHeldExitBeforeRelease()
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            yield return WorldMapNativeReady();
            var exit = (Button)Field(fixture.View, "_exit");
            Vector2 close = WorldMapNativeFindPoint(exit);
            var viewport = (RectTransform)Field(fixture.View, "_viewport");
            Vector2 blank = WorldMapNativePoint(viewport, new Vector2(600, 520));
            Assert.That(WorldMapNativeHit(blank), Is.Null);
            Assert.That(UI.PointerEventExtensions.HitAt(blank), Is.SameAs(viewport.gameObject));
            foreach (bool sameFrame in new[] { true, false })
            {
                SendContact(fixture.Touch, 1, close, TouchPhase.Began);
                yield return null;
                SendContact(fixture.Touch, 2, blank, TouchPhase.Began);
                if (!sameFrame)
                    yield return null;
                SendContact(fixture.Touch, 1, close, TouchPhase.Ended);
                yield return null;
                SendContact(fixture.Touch, 2, blank, TouchPhase.Ended);
                yield return null;
                Assert.That(fixture.Map.IsVisible(), Is.True);
            }
        }

        private static Vector2 ScreenCenter(RectTransform rect) =>
            RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveViewportStopsBeforeLaterMoveOnBlankPress()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var row = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                var scroll = row.GetComponentInParent<ScrollRect>();
                scroll.inertia = false;
                scroll.content.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
                Vector2 center = ScreenCenter(scroll.viewport);
                Vector2 step = Vector2.up * 28;
                Vector2 other = center + Vector2.right * 20;
                float initial = scroll.content.anchoredPosition.y;
                SendContact(touch, 1, center - step, TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, center, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 1, center + step, TouchPhase.Moved);
                yield return null;
                float before = scroll.content.anchoredPosition.y;
                Assert.That(before, Is.GreaterThan(initial));
                SendContact(touch, 2, other, TouchPhase.Began);
                SendContact(touch, 1, center + step * 2, TouchPhase.Moved);
                yield return null;
                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(before).Within(.01f));
                SendContact(touch, 1, center + step * 2, TouchPhase.Ended);
                SendContact(touch, 2, other + step, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 2, other + step * 2, TouchPhase.Moved);
                yield return null;
                Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(before));
                SendContact(touch, 2, other + step * 2, TouchPhase.Ended);
                yield return null;
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveThumbKeepsFirstFingerOnSameTrack() => CheckScrollTakeover(thumb: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveViewportDropsPendingDragAfterMissedButtonPress() => CheckScrollTakeover(thumb: false);

        private IEnumerator CheckScrollTakeover(bool thumb)
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var row = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                var scroll = row.GetComponentInParent<ScrollRect>();
                var bar = scroll.verticalScrollbar;
                if (!thumb)
                {
                    // Expose the bare viewport, as in a scrollable text panel.
                    scroll.content.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
                }
                Vector2 start = ScreenCenter(thumb ? bar.handleRect : scroll.viewport);
                Vector2 other = thumb ? ScreenCenter((RectTransform)bar.transform) :
                    MenuButtonCenter(scroll.transform.Find("Scrollbar/ScrollDown").GetComponent<Button>());
                Vector2 step = (thumb ? Vector2.down : Vector2.up) * 35;
                float before = scroll.content.anchoredPosition.y;
                SendContact(touch, 1, start, TouchPhase.Began);
                yield return null;
                SendContact(touch, 2, other, TouchPhase.Began);
                if (!thumb)
                {
                    other = new Vector2(12, 12);
                    SendContact(touch, 2, other, TouchPhase.Moved);
                }
                yield return null;
                SendContact(touch, 1, start + step, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 1, start + step * 2, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 1, start + step * 2, TouchPhase.Ended);
                SendContact(touch, 2, other, TouchPhase.Ended);
                yield return null;
                if (thumb)
                    Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(before + 1f));
                else
                    Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(before).Within(.5f));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsCannotReuseAnEarlierDragCandidate()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var row = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                var scroll = row.GetComponentInParent<ScrollRect>();
                Vector2 point = MenuButtonCenter(row);
                SendContact(touch, 1, point, TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, point, TouchPhase.Canceled);
                yield return null;
                yield return null;
                float before = scroll.content.anchoredPosition.y;
                SendContact(touch, 1, new Vector2(12, 12), TouchPhase.Began);
                SendContact(touch, 1, point, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 1, point + Vector2.up * 35, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 1, point + Vector2.up * 70, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 1, point + Vector2.up * 70, TouchPhase.Ended);
                yield return null;
                Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(before).Within(.5f));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffAcceptsFreshJoystickDrag() => CheckFieldHandoff(joystick: true, portrait: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffAcceptsFreshInteraction() => CheckFieldHandoff(joystick: false, portrait: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffAcceptsFreshPortraitTap() => CheckFieldHandoff(joystick: false, portrait: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffPreservesBothCompletedInteractionTaps() =>
            CheckFieldHandoff(joystick: false, portrait: false, completeFirst: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffPreservesBothCompletedPortraitTaps() =>
            CheckFieldHandoff(joystick: false, portrait: true, completeFirst: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffRejectsOverlappingInteractionTap() =>
            CheckFieldHandoff(joystick: false, portrait: false, overlap: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffAcceptsEarlierInteractionInSameFrame() =>
            CheckFieldHandoff(joystick: false, portrait: false, completeFirst: true, sameFrame: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffAcceptsEarlierPortraitInSameFrame() =>
            CheckFieldHandoff(joystick: false, portrait: true, completeFirst: true, sameFrame: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffPreservesQueuedInteractionTaps() => CheckQueuedFieldTaps(portrait: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffPreservesQueuedPortraitTaps() => CheckQueuedFieldTaps(portrait: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffPreservesThreeIndependentInteractionTaps() =>
            CheckQueuedFieldTaps(portrait: false, interleaveMouse: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffPreservesThreeIndependentPortraitTaps() =>
            CheckQueuedFieldTaps(portrait: true, interleaveMouse: true);

        private sealed class FieldTapCounter : IDisposable
        {
            private readonly UI.FieldControlView _view;
            private readonly Button.ButtonClickedEvent _original;

            public FieldTapCounter(UI.FieldControlView view, bool portrait)
            {
                _view = view;
                if (portrait)
                {
                    // BootAndEnter can reuse this button in the next test.
                    _original = view.MenuButton.onClick;
                    view.MenuButton.onClick = new Button.ButtonClickedEvent();
                    view.MenuButton.onClick.AddListener(Record);
                }
                else
                {
                    view.InteractionArea.Clicked += Record;
                }
            }

            public int Count
            {
                get;
                private set;
            }

            private void Record() => Count++;

            public void Dispose()
            {
                if (_original != null)
                    _view.MenuButton.onClick = _original;
                else
                    _view.InteractionArea.Clicked -= Record;
            }
        }

        private IEnumerator CheckQueuedFieldTaps(bool portrait, bool interleaveMouse = false)
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            Vector2 left = new(Screen.width * .25f, Screen.height * .4f);
            Vector2 point = portrait ? MenuButtonCenter(view.MenuButton) : new Vector2(Screen.width * .65f, Screen.height * .4f);
            using var clicks = new FieldTapCounter(view, portrait);
            if (interleaveMouse)
            {
                // Free the slot after the mouse so the two touch taps arrive in reverse order.
                var mouse = CreateTestDevice<Mouse>();
                var hover = new MouseState { position = point };
                InputSystem.QueueStateEvent(mouse, hover);
                SendContact(touch, 1, left, TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, left, TouchPhase.Canceled);
                yield return null;
                SendContact(touch, 2, point, TouchPhase.Began);
                SendContact(touch, 2, point, TouchPhase.Ended);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point }.WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(mouse, hover);
                SendContact(touch, 3, point, TouchPhase.Began);
                SendContact(touch, 3, point, TouchPhase.Ended);
                yield return null;
                Assert.That(clicks.Count, Is.EqualTo(3));
                yield break;
            }

            SendContact(touch, 1, left, TouchPhase.Began);
            SendContact(touch, 2, left, TouchPhase.Began);
            SendContact(touch, 3, point, TouchPhase.Began);
            yield return null;
            SendContact(touch, 1, left, TouchPhase.Canceled);
            SendContact(touch, 2, left, TouchPhase.Canceled);
            yield return null;
            SendContact(touch, 3, point, TouchPhase.Ended);
            SendContact(touch, 4, point, TouchPhase.Began);
            SendContact(touch, 4, point, TouchPhase.Ended);
            SendContact(touch, 5, point, TouchPhase.Began);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(2));
            SendContact(touch, 5, point, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(3));

        }

        private IEnumerator CheckFieldHandoff(bool joystick, bool portrait, bool completeFirst = false,
            bool overlap = false, bool sameFrame = false)
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            Vector2 left = new(Screen.width * .25f, Screen.height * .4f);
            Vector2 right = new(Screen.width * .65f, Screen.height * .4f);
            Vector2 spare = joystick ? right : left;
            Vector2 point = portrait ? MenuButtonCenter(view.MenuButton) : joystick ? left : right;
            using var clicks = new FieldTapCounter(view, portrait);
            SendContact(touch, 1, spare, TouchPhase.Began);
            if (!sameFrame)
                SendContact(touch, 2, point, TouchPhase.Began);
            yield return null;
            SendContact(touch, 1, spare, TouchPhase.Canceled);
            yield return null;
            if (sameFrame)
                SendContact(touch, 2, point, TouchPhase.Began);
            if (overlap)
                SendContact(touch, 3, point, TouchPhase.Began);
            SendContact(touch, 2, point, completeFirst ? TouchPhase.Ended : TouchPhase.Canceled);
            if (!overlap)
                SendContact(touch, 3, point, TouchPhase.Began);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(completeFirst ? 1 : 0));
            if (joystick)
            {
                point += Vector2.right * 36;
                SendContact(touch, 3, point, TouchPhase.Moved);
                yield return null;
                Assert.That(((RectTransform)Field(view.Joystick, "_handle")).anchoredPosition.x, Is.GreaterThan(0));
            }
            SendContact(touch, 3, point, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(joystick || overlap ? 0 : completeFirst ? 2 : 1));

        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReplaysOnlyTheFirstOverlappingDrag() =>
            WithQuantityInput(CheckPendingDrags);

        private static IEnumerator CheckPendingDrags(QuantityInput picker)
        {
            // Removing the first slot can send Confirm before both slider Downs.
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Down(2, picker.Point());
            picker.Down(3, picker.Point(.4f));
            picker.Down(4, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Up(4, picker.Confirm);
            picker.Up(3, picker.Point(.4f));
            picker.Up(2, picker.Point());
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 3 }));
            Assert.That(picker.Slider.value, Is.EqualTo(3));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderReplaysDragAfterRelease() =>
            WithQuantityInput(picker => CheckReplacementDrag(picker, releaseFirst: true));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderDoesNotReplayRejectedDrag() =>
            WithQuantityInput(picker => CheckReplacementDrag(picker, releaseFirst: false));

        private static IEnumerator CheckReplacementDrag(QuantityInput picker, bool releaseFirst)
        {
            picker.Down(1, picker.Blank);
            picker.Down(2, picker.Point());
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            if (releaseFirst)
                picker.Up(2, picker.Point());
            picker.Down(3, picker.Point(.4f));
            if (!releaseFirst)
                picker.Up(2, picker.Point());
            picker.Down(4, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Up(4, picker.Confirm);
            picker.Up(3, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { releaseFirst ? 5 : 3 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderRejectedFingerCannotBlockNextDrag() =>
            WithQuantityInput(CheckRejectedFinger);

        private static IEnumerator CheckRejectedFinger(QuantityInput picker)
        {
            picker.Down(1, picker.Point());
            yield return null;
            picker.Down(2, picker.Point(-.4f));
            picker.Up(1, picker.Point());
            picker.Down(3, picker.Point(.4f));
            yield return null;
            picker.Up(2, picker.Point(-.4f));
            picker.Up(3, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            Assert.That(picker.Submitted, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderAcceptsMousePressWithPositionChange() => WithQuantityInput(CheckMousePress);

        private static IEnumerator CheckMousePress(QuantityInput picker)
        {
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point() + Vector2.one * 2 });
            yield return null;
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point() }.WithButton(MouseButton.Left));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point(.4f) }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point(.4f) });
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderRetiredSliderStaysFrozenAcrossReusedId() => WithQuantityInput(CheckRetiredSlider);

        private static IEnumerator CheckRetiredSlider(QuantityInput picker)
        {
            picker.Down(1, picker.Point());
            yield return null;
            picker.Down(2, picker.Confirm);
            yield return null;
            picker.Move(1, picker.Point(-.4f));
            yield return null;
            SendContact(picker.Screen, 2, picker.Confirm, TouchPhase.Canceled);
            picker.Down(2, picker.Blank);
            picker.Up(2, picker.Confirm);
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            picker.Up(1, picker.Point());
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            picker.Down(4, picker.Confirm);
            yield return null;
            picker.Up(4, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 3 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueRejectedSlidePreservesAlreadySelectedChoice()
        {
            yield return BootAndEnter();
            var screen = _activeFieldInput.AddDevice<Touchscreen>();
            var dialogue = Get<DialogueManager>();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "第一项", "第二项" }));
            yield return null;
            yield return null;
            var buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons"))
                .Select(item => item.GetComponentInChildren<Button>()).ToArray();
            // A hover event can still refer to the pressed object from the
            // previous page. Deselect must not inspect the destroyed object.
            var oldPage = new GameObject("Old page");
            var stale = new RaycastResult { gameObject = oldPage };
            UnityEngine.Object.Destroy(oldPage);
            yield return null;
            buttons[0].Select();
            var hover = new PointerEventData(EventSystem.current)
            {
                pointerPressRaycast = stale,
                pointerCurrentRaycast = stale,
                eligibleForClick = true,
            };
            EventSystem.current.SetSelectedGameObject(null, hover);
            Assert.That(buttons[0].transform.Find("Selected rim").GetComponent<Image>().enabled, Is.False);

            buttons[0].Select();
            for (int index = 0; index < 2; index++)
            {
                int id = index + 1;
                var point = MenuButtonCenter(buttons[index]);
                SendContact(screen, id, new Vector2(12, 12), TouchPhase.Began);
                SendContact(screen, id, point, TouchPhase.Moved);
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(buttons[0].gameObject), $"Target {index}");
                SendContact(screen, id, point, TouchPhase.Ended);
                yield return null;
                Assert.That(buttons[0].transform.Find("Selected rim").GetComponent<Image>().enabled, Is.True);
                Assert.That(buttons[1].transform.Find("Selected rim").GetComponent<Image>().enabled, Is.False);
            }
            yield return Activate(buttons[1], "touch");
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsFirstFingerUntilPhysicalRelease() =>
            WithQuantityInput(picker => CheckOverlappingSliderPress(picker, compact: false));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsFirstFingerAfterCompaction() =>
            WithQuantityInput(picker => CheckOverlappingSliderPress(picker, compact: true));

        private static IEnumerator CheckOverlappingSliderPress(QuantityInput picker, bool compact)
        {
            if (compact)
            {
                picker.Down(1, picker.Blank);
                yield return null;
                picker.Up(1, picker.Blank);
                yield return null;
            }
            picker.Down(2, picker.Point());
            if (!compact)
                yield return null;
            picker.Down(3, picker.Point(.4f));
            if (compact)
                yield return null;
            picker.Up(2, picker.Point());
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            picker.Move(3, picker.Point(-.4f));
            yield return null;
            picker.Up(3, picker.Point(-.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            picker.Down(4, picker.Point(.4f));
            yield return null;
            picker.Up(4, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5), "A fresh press must still work.");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderCanRestartAfterCanceledSlider() => WithQuantityInput(CheckCanceledDrag);

        private static IEnumerator CheckCanceledDrag(QuantityInput picker)
        {
            picker.Down(1, picker.Blank);
            picker.Down(2, picker.Point());
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            SendContact(picker.Screen, 2, picker.Point(), TouchPhase.Canceled);
            picker.Down(3, picker.Point(.4f));
            yield return null;
            picker.Up(3, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderHonorsMouseReleaseOutsideButton() => WithQuantityInput(CheckMouseRelease);

        private static IEnumerator CheckMouseRelease(QuantityInput picker)
        {
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Blank });
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsTouchCompletedBeforeMousePress() => WithQuantityInput(CheckEarlierTouch);

        private static IEnumerator CheckEarlierTouch(QuantityInput picker)
        {
            Vector2 max = MenuButtonCenter(ButtonFor("最多"));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Blank });
            picker.Down(1, max);
            yield return null;
            picker.Up(1, max);
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsMovesBeforeMouseTakeover() => WithQuantityInput(CheckMouseDragOrder);

        private static IEnumerator CheckMouseDragOrder(QuantityInput picker)
        {
            foreach (bool moveFirst in new[] { true, false })
            {
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Blank });
                picker.Down(1, picker.Point());
                yield return null;
                if (moveFirst)
                    picker.Move(1, picker.Point(.4f));
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm }.WithButton(MouseButton.Left));
                if (!moveFirst)
                    picker.Move(1, picker.Point(.4f));
                yield return null;
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
                yield return null;
                Assert.That(picker.Submitted, Is.EqualTo(new[] { moveFirst ? 5 : 3 }), $"moveFirst={moveFirst}");
                picker.Up(1, picker.Point(.4f));
                yield return null;
                picker.Submitted.Clear();
                yield return null;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderRejectsOverlapBeforeHover() => WithQuantityInput(CheckOverlapThenHover);

        private static IEnumerator CheckOverlapThenHover(QuantityInput picker)
        {
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Blank });
            picker.Down(1, picker.Point());
            yield return null;
            picker.Down(2, picker.Point(.4f));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            picker.Up(1, picker.Point());
            picker.Up(2, picker.Point(.4f));
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderAllowsNewDragAfterInterveningButton() => WithQuantityInput(CheckInterveningButton);

        private static IEnumerator CheckInterveningButton(QuantityInput picker)
        {
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Down(2, picker.Point());
            picker.Down(3, picker.Confirm);
            picker.Down(4, picker.Point(.4f));
            yield return null;
            picker.Up(3, picker.Confirm);
            picker.Up(2, picker.Point());
            picker.Up(4, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            Assert.That(picker.Slider.value, Is.EqualTo(5));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderRespectsMoveBeforeHover() => WithQuantityInput(CheckMoveBeforeHover);

        private static IEnumerator CheckMoveBeforeHover(QuantityInput picker)
        {
            picker.Down(1, picker.Point());
            yield return null;
            picker.Move(1, picker.Point(.4f));
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
            picker.Move(1, picker.Point(-.4f));
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            picker.Up(1, picker.Point(-.4f));
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderFreezesOnlyMovesAfterConfirmationDown() =>
            WithQuantityInput(CheckQuantityDragOrder);

        private static IEnumerator CheckQuantityDragOrder(QuantityInput picker)
        {
            foreach (bool moveFirst in new[] { false, true })
            {
                picker.Down(1, picker.Point());
                yield return null;
                Assert.That(picker.Slider.value, Is.EqualTo(3));
                if (moveFirst)
                    picker.Move(1, picker.Point(.4f));
                picker.Down(2, picker.Confirm);
                picker.Move(1, picker.Point(-.4f));
                yield return null;
                int expected = moveFirst ? 5 : 3;
                Assert.That(picker.Slider.value, Is.EqualTo(expected));
                Assert.That(picker.Submitted, Is.Empty);
                picker.Up(1, picker.Point(-.4f));
                yield return null;
                Assert.That(picker.Submitted, Is.Empty, "Only the confirming finger can submit.");
                picker.Up(2, picker.Confirm);
                yield return null;
                Assert.That(picker.Submitted, Is.EqualTo(new[] { expected }));
                picker.Submitted.Clear();
                yield return null;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderSurvivesPointerRemoval() => WithQuantityInput(CheckPointerRemoval);

        private static IEnumerator CheckPointerRemoval(QuantityInput picker)
        {
            // uGUI removes the old pointer one frame late and replaces it with
            // the last pointer in its array, reversing dispatch order.
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Down(2, picker.Confirm);
            picker.Down(3, picker.Point());
            yield return null;
            picker.Up(2, picker.Confirm);
            yield return null;
            Assert.That(picker.Screen.touches.Any(t => t.press.isPressed), Is.True);
            Assert.That(picker.Submitted, Is.Empty);
            picker.Up(3, picker.Point());
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));

            picker.Down(1, picker.Blank);
            picker.Down(2, picker.Confirm);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Up(2, picker.Confirm);
            picker.Down(3, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 3 }), "The release preceded the new slider press.");
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            picker.Up(3, picker.Point(.4f));
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsEarlierSliderInput() => WithQuantityInput(CheckEarlierSliderInput);

        private static IEnumerator CheckEarlierSliderInput(QuantityInput picker)
        {
            foreach (bool held in new[] { false, true })
            {
                picker.Down(1, picker.Blank);
                if (held)
                    picker.Down(2, picker.Point());
                yield return null;
                picker.Up(1, picker.Blank);
                yield return null;
                if (held)
                    picker.Move(2, picker.Point(.4f));
                else
                    picker.Down(2, picker.Point());
                picker.Down(3, picker.Confirm);
                yield return null;
                picker.Up(3, picker.Confirm);
                picker.Up(2, picker.Point());
                yield return null;
                Assert.That(picker.Submitted, Is.EqualTo(new[] { held ? 5 : 3 }), $"held={held}");
                picker.Submitted.Clear();
                yield return null;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderRemembersTakeoverAfterLeavingTheSlider() => WithQuantityInput(CheckMissedDown);

        private static IEnumerator CheckMissedDown(QuantityInput picker)
        {
            picker.Down(1, picker.Confirm);
            yield return null;
            picker.Down(2, picker.Point());
            picker.Move(2, picker.Blank);
            yield return null;
            picker.Up(1, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Up(2, picker.Blank);
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderPreservesTwoCompletedTaps() => WithQuantityInput(CheckTwoTaps);

        private static IEnumerator CheckTwoTaps(QuantityInput picker)
        {
            picker.Down(1, picker.Blank);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Down(2, picker.Confirm);
            picker.Up(2, picker.Confirm);
            picker.Down(3, picker.Point());
            picker.Up(3, picker.Point());
            yield return null;
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 1 }));
            Assert.That(picker.Slider.value, Is.EqualTo(3));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderAppliesMaxBeforeTheFollowingTap() => WithQuantityInput(CheckMaxAndConfirm);

        private static IEnumerator CheckMaxAndConfirm(QuantityInput picker)
        {
            Vector2 max = MenuButtonCenter(ButtonFor("最多"));
            picker.Down(1, picker.Blank);
            picker.Down(2, max);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Up(2, max);
            picker.Down(3, picker.Confirm);
            picker.Up(3, picker.Confirm);
            yield return null;
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));

            picker.Down(1, picker.Blank);
            picker.Down(2, picker.Point());
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
            picker.Up(2, picker.Point());
            picker.Down(3, picker.Point(.4f));
            yield return null;
            picker.Up(3, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));

            // A later Cancel changes pages. It must not swallow an
            // earlier confirmation that is still awaiting UI dispatch.
            yield return null;
            Vector2 cancel = MenuButtonCenter(ButtonFor("取消"));
            picker.Down(1, picker.Blank);
            picker.Down(2, picker.Confirm);
            yield return null;
            picker.Up(1, picker.Blank);
            yield return null;
            picker.Up(2, picker.Confirm);
            picker.Down(3, cancel);
            picker.Up(3, cancel);
            yield return null;
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 5, 5 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderAppliesInterveningTouchSlider() =>
            WithQuantityInput(picker => CheckThreeControls(picker, mouse: false));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderAppliesInterveningMouseSlider() =>
            WithQuantityInput(picker => CheckThreeControls(picker, mouse: true));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsMouseSliderReleasedOnTheConfirmFrame() =>
            WithQuantityInput(picker => CheckThreeControls(picker, mouse: true, releaseImmediately: true));

        private static IEnumerator CheckThreeControls(QuantityInput picker, bool mouse, bool releaseImmediately = false)
        {
            Vector2 max = MenuButtonCenter(ButtonFor("最多"));
            if (mouse)
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point() });
            else
                picker.Down(1, picker.Blank);
            picker.Down(2, max);
            yield return null;
            if (!mouse)
            {
                picker.Up(1, picker.Blank);
                yield return null;
            }
            picker.Up(2, max);
            if (mouse)
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point() }.WithButton(MouseButton.Left));
            else
                picker.Down(3, picker.Point());
            picker.Down(4, picker.Confirm);
            if (!mouse)
                picker.Up(4, picker.Confirm);
            else if (releaseImmediately)
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point() });
            yield return null;
            if (mouse)
            {
                picker.Up(4, picker.Confirm);
                if (!releaseImmediately)
                    InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point() });
            }
            else
                picker.Up(3, picker.Point());
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 3 }));
            Assert.That(picker.Slider.value, Is.EqualTo(3));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderPreservesOriginAndExcursions() => WithQuantityInput(CheckTouchPath);

        private static IEnumerator CheckTouchPath(QuantityInput picker)
        {
            picker.Down(1, picker.Point());
            picker.Move(1, picker.Confirm);
            yield return null;
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Not.EqualTo(ButtonFor("确定").gameObject),
                "Sliding in cannot focus the confirmation button.");
            picker.Up(1, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);

            picker.Down(2, picker.Confirm);
            yield return null;
            picker.Move(2, picker.Blank);
            picker.Up(2, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Down(3, picker.Confirm);
            picker.Move(3, picker.Blank);
            picker.Up(3, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);

            float before = picker.Slider.value;
            picker.Down(4, picker.Blank);
            picker.Up(4, picker.Point(.4f));
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(before));
            yield return Activate(ButtonFor("确定"), "touch");
            Assert.That(picker.Submitted, Is.EqualTo(new[] { (int)before }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderTracksReusedIdAcrossSlots() => WithQuantityInput(CheckReusedSlot);

        private static IEnumerator CheckReusedSlot(QuantityInput picker)
        {
            foreach (bool reset in new[] { true, false })
            {
                picker.Down(1, picker.Blank);
                picker.Down(2, picker.Blank * 2);
                yield return null;
                picker.Up(1, picker.Blank);
                picker.Up(2, picker.Blank * 2);
                yield return null;
                picker.Down(2, picker.Confirm);
                yield return null;
                Assert.That(picker.Screen.touches[0].touchId.ReadValue(), Is.EqualTo(2));
                Assert.That(picker.Screen.touches[1].touchId.ReadValue(), Is.EqualTo(2));
                if (reset)
                {
                    InputSystem.ResetDevice(picker.Mouse);
                    yield return null;
                    Assert.That(picker.Screen.touches[0].press.isPressed, Is.True);
                    Assert.That(picker.Submitted, Is.Empty);
                }
                picker.Up(2, picker.Confirm);
                yield return null;
                Assert.That(picker.Submitted.Count, Is.EqualTo(reset ? 0 : 1));
                yield return null;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderAcrossMouseAndTouch() => WithQuantityInput(CheckMouseTakeover);

        private static IEnumerator CheckMouseTakeover(QuantityInput picker)
        {
            var manager = Get<InputManager>();
            picker.Down(1, picker.Point());
            yield return null;
            var position = new MouseState { position = picker.Confirm };
            InputSystem.QueueStateEvent(picker.Mouse, position);
            yield return null;
            Assert.That(manager.GetLastActiveInputDevice(), Is.SameAs(picker.Mouse));
            picker.Up(1, picker.Point());
            yield return null;
            Assert.That(manager.GetLastActiveInputDevice(), Is.SameAs(picker.Mouse));

            foreach (bool touchFirst in new[] { true, false })
            {
                InputSystem.QueueStateEvent(picker.Mouse, position.WithButton(MouseButton.Left));
                yield return null;
                if (touchFirst)
                    picker.Down(2, picker.Point(.4f));
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Confirm });
                if (!touchFirst)
                    picker.Down(2, picker.Point());
                yield return null;
                Assert.That(picker.Submitted.Count, Is.EqualTo(touchFirst ? 0 : 1));
                picker.Up(2, touchFirst ? picker.Point(.4f) : picker.Point());
                yield return null;
                yield return null;
            }
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsSliderFocusAfterRetiredConfirm() =>
            WithQuantityInput(picker => CheckRetiredPressFocus(picker, blank: false));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsSliderFocusAfterRetiredBackdrop() =>
            WithQuantityInput(picker => CheckRetiredPressFocus(picker, blank: true));

        private IEnumerator CheckRetiredPressFocus(QuantityInput picker, bool blank)
        {
            var pad = CreateTestDevice<Gamepad>();
            var right = new GamepadState().WithButton(GamepadButton.DpadRight);
            var point = blank ? picker.Blank : picker.Confirm;
            picker.Slider.Select();
            picker.Down(7, point);
            InputSystem.QueueStateEvent(pad, right);
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            picker.Up(7, point);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            Assert.That(picker.Slider.value, Is.EqualTo(2));
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(picker.Slider.gameObject));

            InputSystem.QueueStateEvent(pad, right);
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(3));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderRecoversMouseDragOutsideTrack() =>
            WithQuantityInput(picker => CheckMissedMouseSlider(picker, afterNavigation: false));

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderRecoversNewDragAfterNavigation() =>
            WithQuantityInput(picker => CheckMissedMouseSlider(picker, afterNavigation: true));

        private IEnumerator CheckMissedMouseSlider(QuantityInput picker, bool afterNavigation)
        {
            void Move(Vector2 position) => InputSystem.QueueStateEvent(picker.Mouse,
                new MouseState { position = position, buttons = 1 });

            if (afterNavigation)
            {
                var pad = CreateTestDevice<Gamepad>();
                InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Blank });
                yield return null;
                ButtonFor("确定").Select();
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadRight));
            }
            Move(picker.Point());
            Move(picker.Blank);
            yield return null;
            yield return null;
            Assert.That(View().Highlights.Presses.PressedControl, Is.SameAs(picker.Slider));
            Move(picker.Point(.4f));
            yield return null;
            InputSystem.QueueStateEvent(picker.Mouse, new MouseState { position = picker.Point(.4f) });
            yield return null;
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(5));
            Assert.That(View().Highlights.Presses.PressedControl, Is.Null);
            Assert.That(picker.Submitted, Is.Empty);
            picker.Down(1, picker.Confirm);
            yield return null;
            picker.Up(1, picker.Confirm);
            yield return null;
            Assert.That(picker.Submitted, Is.EqualTo(new[] { 5 }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityContactOrderKeepsMousePressOrigin() => WithQuantityInput(CheckMouseOrigin);

        private static IEnumerator CheckMouseOrigin(QuantityInput picker)
        {
            void MouseAt(Vector2 position, bool down)
            {
                var state = new MouseState { position = position };
                InputSystem.QueueStateEvent(picker.Mouse, down ? state.WithButton(MouseButton.Left) : state);
            }

            MouseAt(picker.Point(), true);
            MouseAt(picker.Confirm, true);
            yield return null;
            MouseAt(picker.Confirm, false);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            float value = picker.Slider.value;
            MouseAt(picker.Blank, true);
            MouseAt(picker.Point(.4f), false);
            yield return null;
            Assert.That(picker.Slider.value, Is.EqualTo(value));

            MouseAt(picker.Blank, true);
            yield return null;
            MouseAt(picker.Blank, false);
            MouseAt(picker.Confirm, true);
            picker.Down(1, picker.Point());
            MouseAt(picker.Confirm, false);
            yield return null;
            Assert.That(picker.Submitted, Is.Empty);
            picker.Up(1, picker.Point());
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsPreserveLatestPressWhenAnOldPointerIsRemoved()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var rows = View().Selectables.OfType<Button>().Where(b => b.name.StartsWith("SaveSlot_")).ToArray();
                var clicks = new List<Button>();
                foreach (var row in rows)
                {
                    row.onClick.RemoveAllListeners();
                    row.onClick.AddListener(() => clicks.Add(row));
                }
                var older = rows.Single(r => r.name == "SaveSlot_01");
                var newer = rows.Single(r => r.name == "SaveSlot_02");
                var blank = new Vector2(12, 12);
                SendContact(touch, 1, blank, TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, blank, TouchPhase.Ended);
                yield return null;
                SendContact(touch, 2, MenuButtonCenter(older), TouchPhase.Began);
                SendContact(touch, 3, MenuButtonCenter(newer), TouchPhase.Began);
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(newer.gameObject),
                    "A rejected pointer must not change the selected save slot.");
                SendContact(touch, 3, MenuButtonCenter(newer), TouchPhase.Ended);
                yield return null;
                SendContact(touch, 2, MenuButtonCenter(older), TouchPhase.Ended);
                yield return null;
                Assert.That(clicks, Is.EqualTo(new[] { newer }));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveRowsIgnoreASecondDragThatStartedOutsideTheList()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var row = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                int clicks = 0;
                row.onClick.RemoveAllListeners();
                row.onClick.AddListener(() => clicks++);
                Vector2 point = MenuButtonCenter(row);
                SendContact(touch, 1, point, TouchPhase.Began);
                yield return null;
                SendContact(touch, 2, new Vector2(12, 12), TouchPhase.Began);
                SendContact(touch, 2, point, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 1, point, TouchPhase.Ended);
                yield return null;
                SendContact(touch, 2, point, TouchPhase.Ended);
                yield return null;
                Assert.That(clicks, Is.EqualTo(1));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveThumbStopsOldTrackRepeatOnSameFrameHandoff()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var row = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                var bar = row.GetComponentInParent<ScrollRect>().verticalScrollbar;
                var track = (RectTransform)bar.handleRect.parent;
                Vector2 Point(float y) => RectTransformUtility.WorldToScreenPoint(null,
                    track.TransformPoint(track.rect.center + Vector2.up * (track.rect.height * y)));
                var low = Point(-.35f);
                var high = Point(.35f);
                SendContact(touch, 1, low, TouchPhase.Began);
                yield return null;
                float bottom = bar.value;
                SendContact(touch, 1, low, TouchPhase.Ended);
                SendContact(touch, 2, high, TouchPhase.Began);
                yield return null;
                float top = bar.value;
                Assert.That(Mathf.Abs(top - bottom), Is.GreaterThan(.3f));
                var values = new List<float>();
                bar.onValueChanged.AddListener(values.Add);
                yield return null;
                yield return null;
                yield return null;
                SendContact(touch, 2, high, TouchPhase.Ended);
                yield return null;
                Assert.That(values.Any(value => Mathf.Abs(value - top) > .1f), Is.False,
                    "The old track repeat must not move the content back under the new finger.");
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveThumbAcceptsNewFingerAfterRealRelease()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Save, 0);
                yield return WaitForSaveRows();
                var row = View().Selectables.OfType<Button>().Single(b => b.name == "SaveSlot_01");
                var scroll = row.GetComponentInParent<ScrollRect>();
                var thumb = scroll.verticalScrollbar.handleRect;
                Vector2 start = RectTransformUtility.WorldToScreenPoint(null, thumb.TransformPoint(thumb.rect.center));
                var blank = new Vector2(12, 12);
                float before = scroll.content.anchoredPosition.y;
                SendContact(touch, 1, blank, TouchPhase.Began);
                SendContact(touch, 2, start, TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, blank, TouchPhase.Ended);
                yield return null;
                SendContact(touch, 2, start, TouchPhase.Ended);
                SendContact(touch, 3, start, TouchPhase.Began);
                yield return null;
                SendContact(touch, 3, start + Vector2.down * 35, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 3, start + Vector2.down * 70, TouchPhase.Moved);
                yield return null;
                SendContact(touch, 3, start + Vector2.down * 70, TouchPhase.Ended);
                yield return null;
                Assert.That(scroll.content.anchoredPosition.y, Is.GreaterThan(before + 1f));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        private static IEnumerator ReleaseBeforeMouseClick(Touchscreen touch, Mouse mouse, Vector2 first, Vector2 second,
            bool doubleClick = false, bool hold = false)
        {
            // The mouse has the earlier uGUI slot, but the touch completed
            // first and must decide which page opens.
            InputSystem.QueueStateEvent(mouse, new MouseState { position = second });
            yield return null;
            if (doubleClick)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = second, buttons = 1 });
                InputSystem.QueueStateEvent(mouse, new MouseState { position = second });
            }
            SendContact(touch, 1, first, TouchPhase.Began);
            yield return null;
            SendContact(touch, 1, first, TouchPhase.Ended);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = second, buttons = 1 });
            if (hold)
                yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = second });
            yield return null;
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapConfirmWaitsForEarlierCancel() => CheckMapAnswerOrder(confirmFirst: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator WorldMapCancelWaitsForEarlierConfirm() => CheckMapAnswerOrder(confirmFirst: true);

        private IEnumerator CheckMapAnswerOrder(bool confirmFirst)
        {
            yield return BootAndEnter();
            using var fixture = new WorldMapNativeFixture();
            fixture.Open(2);
            yield return WorldMapNativeReady();
            Call(fixture.Map, "SelectRegion", fixture.Current);
            yield return WorldMapNativeReady();
            Button yes = WorldMapNativeButton(fixture.View, "确定");
            Button no = WorldMapNativeButton(fixture.View, "取消");
            var answers = new List<bool>();
            yes.onClick.AddListener(() => answers.Add(true));
            no.onClick.AddListener(() => answers.Add(false));
            Vector2 confirm = WorldMapNativeFindPoint(yes);
            Vector2 cancel = WorldMapNativeFindPoint(no);
            yield return ReleaseBeforeMouseClick(fixture.Touch, fixture.Mouse,
                confirmFirst ? confirm : cancel, confirmFirst ? cancel : confirm);
            Assert.That(answers, Is.EqualTo(new[] { confirmFirst }));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueChoiceWaitsForEarlierAnswer()
        {
            yield return BootAndEnter();
            var mouse = _activeFieldInput.AddDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            var dialogue = Get<DialogueManager>();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "第一项", "第二项" }));
            yield return null;
            yield return null;
            var buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons"))
                .Select(item => item.GetComponentInChildren<Button>()).ToArray();
            yield return ReleaseBeforeMouseClick(touch, mouse, MenuButtonCenter(buttons[1]), MenuButtonCenter(buttons[0]));
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TradeDisabledFeedbackFollowsOrderedQuantitySteps() => CheckTradeSteps(hold: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TradeHeldArrowFollowsOrderedQuantitySteps() => CheckTradeSteps(hold: true);

        private IEnumerator CheckTradeSteps(bool hold)
        {
            yield return BootAndEnter();
            var mouse = _activeFieldInput.AddDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            using var sounds = new OperationFeedbackSoundProbe();
            var menu = Get<MainMenu>();
            var item = Get<GameResourceProvider>().GetGameItemInfos().Values.First(info => info.Id > 0);
            var offer = new MainMenu.NativeTradeOffer
            {
                ItemId = (int)item.Id,
                Name = item.Name,
                Type = item.Type,
                UnitPrice = 1,
                MaxQuantity = 3,
            };
            var steps = new List<int>();
            try
            {
                menu.ShowMenu();
                menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                {
                    ShopId = "quantity-order",
                    ShopName = "商铺",
                    Purchase = true,
                    Money = 100,
                    Categories = new[] { "全部" },
                    Offers = new[] { offer },
                    SelectedItemId = offer.ItemId,
                    Quantity = 1,
                    QuantityStepped = steps.Add,
                });
                yield return null;
                Button decrease = View().Content.GetComponentsInChildren<Button>().Single(button => button.name == "减少 1");
                Assert.That(decrease.interactable, Is.False);
                sounds.Commands.Clear();
                yield return ReleaseBeforeMouseClick(touch, mouse, MenuButtonCenter(ButtonFor("增加 1")),
                    MenuButtonCenter(decrease), hold: hold);
                Assert.That(steps, Is.EqualTo(new[] { 2, 1 }));
                Assert.That(sounds.Names(), Is.EqualTo(new[] { "wa005", "wa005" }));
                sounds.Commands.Clear();
                SendContact(touch, 2, MenuButtonCenter(decrease), TouchPhase.Began);
                yield return null;
                SendContact(touch, 2, MenuButtonCenter(decrease), TouchPhase.Ended);
                yield return null;
                sounds.ExpectOnce("wa004");
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentDoubleClickWaitsForEarlierTabChange() => CheckEquipmentClicks(changeTab: true);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentDoubleClickRequiresTwoAcceptedClicks() => CheckEquipmentClicks(changeTab: false);

        private IEnumerator CheckEquipmentClicks(bool changeTab)
        {
            yield return BootAndEnter();
            var mouse = _activeFieldInput.AddDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            int original = progress.GetEquipment(0, EquipmentSlot.Weapon);
            int weapon = Get<GameResourceProvider>().GetGameItemInfos().Values.Select(info => (int)info.Id)
                .First(id => id != original && progress.CanEquip(0, EquipmentSlot.Weapon, id));
            Get<InventoryManager>().TryAdd(weapon, 1);
            try
            {
                menu.ShowMenu();
                menu.ShowNativeEquipment((PlayerActorId)0, EquipmentSlot.Weapon, 0, weapon);
                yield return null;
                var buttons = View().Selectables.OfType<Button>().ToArray();
                var row = buttons.Single(button => button.name == "EquipRow " + weapon);
                Vector2 point = MenuButtonCenter(row);
                if (changeTab)
                {
                    var tab = buttons.Single(button => button.name == "EquipTab 防具");
                    yield return ReleaseBeforeMouseClick(touch, mouse, MenuButtonCenter(tab), point, doubleClick: true);
                    Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(original));
                    Assert.That(row == null || !row.gameObject.activeInHierarchy, Is.True);
                    yield break;
                }

                Vector2 blank = new(12, 12);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = blank });
                yield return null;
                // uGUI sees the first press on the row even though the mouse
                // actually started outside it. Only accepted clicks count.
                int clicks = 0;
                row.onClick.AddListener(() => clicks++);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = blank, buttons = 1 });
                for (int i = 0; i <= 2; i++)
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                    yield return null;
                    Assert.That(clicks, Is.EqualTo(i));
                    Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(i < 2 ? original : weapon));
                }
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleLogoWaitsForEarlierExitClick() => CheckTitleClickOrder(logoFirst: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleExitWaitsForEarlierLogoClick() => CheckTitleClickOrder(logoFirst: true);

        private IEnumerator CheckTitleClickOrder(bool logoFirst)
        {
            yield return BootAndEnter();
            var mouse = _activeFieldInput.AddDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            yield return TapLogo("mouse", 12);
            var logo = TitleLogo();
            Assert.That(Field(logo.GetComponent<UI.NativeMenus.NativeTitleSaveEditor>(), "_taps"), Is.EqualTo(12));
            Vector2 emblem = ScreenCenter(logo);
            Vector2 exit = MenuButtonCenter(ButtonFor("离开游戏"));
            Vector2 first = logoFirst ? emblem : exit;
            Vector2 second = logoFirst ? exit : emblem;
            yield return ReleaseBeforeMouseClick(touch, mouse, first, second);
            Assert.That(View().Title, Is.EqualTo(logoFirst ? "逆天改命" : "离开游戏"));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleLogoRetiresHeldExitButton() => CheckTitleTakeover(logoFirst: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleExitButtonRetiresHeldLogo() => CheckTitleTakeover(logoFirst: true);

        private IEnumerator CheckTitleTakeover(bool logoFirst)
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;
            var logo = TitleLogo();
            var gesture = logo.GetComponent<UI.NativeMenus.NativeTitleSaveEditor>();
            Vector2 emblem = ScreenCenter(logo);
            Vector2 exit = MenuButtonCenter(ButtonFor("离开游戏"));
            Vector2 first = logoFirst ? emblem : exit;
            Vector2 second = logoFirst ? exit : emblem;
            SendContact(touch, 1, first, TouchPhase.Began);
            yield return null;
            SendContact(touch, 2, second, TouchPhase.Began);
            SendContact(touch, 1, first, TouchPhase.Ended);
            yield return null;
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(Field(gesture, "_taps"), Is.Zero);
            SendContact(touch, 2, second, TouchPhase.Canceled);
            yield return null;
            Assert.That(View().Title, Is.EqualTo("标题"));
            Assert.That(Field(gesture, "_taps"), Is.Zero);
            yield return TapLogo("touch", 1);
            Assert.That(Field(gesture, "_taps"), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldJoystickFollowsFirstFrameCrossingWithoutTriggeringInteraction() =>
            CheckFirstFrameJoystickCrossing(portrait: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldJoystickFollowsFirstFrameCrossingOntoPortrait() =>
            CheckFirstFrameJoystickCrossing(portrait: true);

        private IEnumerator CheckFirstFrameJoystickCrossing(bool portrait)
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            var joystick = view.Joystick;
            var stick = (InputControl<Vector2>)joystick.control;
            using var taps = new FieldTapCounter(view, portrait);
            Vector2 At(float x) => new(Screen.width * x, Screen.height * .4f);
            Vector2 end = portrait ? MenuButtonCenter(view.MenuButton) : At(.55f);
            foreach (bool cancel in new[] { false, true })
            {
                SendContact(touch, 1, At(.48f), TouchPhase.Began);
                SendContact(touch, 1, end, TouchPhase.Moved);
                yield return null;
                Assert.That(joystick.HasCapture, Is.True);
                Assert.That(stick.ReadValue().x, Is.Positive);
                Assert.That(view.InteractionArea.HasCapture, Is.False);
                SendContact(touch, 2, At(.2f), TouchPhase.Began);
                SendContact(touch, 1, At(.35f), TouchPhase.Moved);
                yield return null;
                Assert.That(stick.ReadValue().x, Is.Negative);
                SendContact(touch, 2, At(.2f), TouchPhase.Ended);
                yield return null;
                Assert.That(joystick.HasCapture, Is.True);
                SendContact(touch, 1, end, cancel ? TouchPhase.Canceled : TouchPhase.Ended);
                yield return null;
                Assert.That(joystick.HasCapture, Is.False);
                Assert.That(stick.ReadValue(), Is.EqualTo(Vector2.zero));
                Assert.That(taps.Count, Is.Zero);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldJoystickFirstDragAfterMouseKeepsTheDownPosition()
        {
            yield return BootAndEnter();
            _activeFieldInput.AddDevice<Mouse>();
            var touch = CreateTestDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            var joystick = view.Joystick;
            Assert.That(view.TouchVisible, Is.False);
            var stick = (InputControl<Vector2>)joystick.control;
            Assert.That(stick, Is.Not.Null, "The first touch must not need to register a virtual device.");
            Vector2 At(float x) => new(Screen.width * x, Screen.height * .4f);
            SendContact(touch, 1, At(.25f), TouchPhase.Began);
            yield return null;
            Assert.That(joystick.HasCapture, Is.True);
            SendContact(touch, 1, At(.38f), TouchPhase.Moved);
            yield return null;
            Assert.That(stick.ReadValue().x, Is.Positive);
            yield return null;
            Assert.That(stick.ReadValue().x, Is.Positive, "Holding the first drag still must keep moving the player.");
            SendContact(touch, 1, At(.38f), TouchPhase.Ended);
            yield return null;
            Assert.That(joystick.HasCapture, Is.False);
            Assert.That(stick.ReadValue(), Is.EqualTo(Vector2.zero));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldJoystickUsesThePhysicalOriginWithinTheFirstFrame()
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            var joystick = view.Joystick;
            var handle = (RectTransform)Field(joystick, "_handle");
            Vector2 At(float x) => new(Screen.width * x, Screen.height * .4f);
            SendContact(touch, 1, At(.55f), TouchPhase.Began);
            SendContact(touch, 1, At(.45f), TouchPhase.Moved);
            yield return null;
            Assert.That(joystick.HasCapture, Is.False);
            SendContact(touch, 1, At(.3f), TouchPhase.Moved);
            yield return null;
            Assert.That(handle.anchoredPosition, Is.EqualTo(Vector2.zero));
            SendContact(touch, 1, At(.3f), TouchPhase.Ended);
            yield return null;
            SendContact(touch, 2, At(.25f), TouchPhase.Began);
            SendContact(touch, 2, At(.35f), TouchPhase.Moved);
            yield return null;
            Assert.That(handle.anchoredPosition.x, Is.GreaterThan(0f));
            SendContact(touch, 2, At(.35f), TouchPhase.Ended);
            yield return null;
            Assert.That(handle.anchoredPosition, Is.EqualTo(Vector2.zero));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldSwipeInOneFrameCannotActivateInteraction()
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            var area = view.InteractionArea;
            int clicks = 0;
            void Count() => clicks++;
            Vector2 At(float x) => new(Screen.width * x, Screen.height * .4f);
            area.Clicked += Count;
            try
            {
                SendContact(touch, 1, At(.62f), TouchPhase.Began);
                SendContact(touch, 1, At(.85f), TouchPhase.Ended);
                yield return null;
                Assert.That(clicks, Is.Zero);
                SendContact(touch, 2, At(.85f), TouchPhase.Began);
                SendContact(touch, 2, At(.85f), TouchPhase.Ended);
                yield return null;
                Assert.That(clicks, Is.EqualTo(1));
                var mouse = CreateTestDevice<Mouse>();
                InputSystem.QueueStateEvent(mouse, new MouseState { position = At(.2f) }.WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = At(.85f) }.WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = At(.85f) });
                yield return null;
                Assert.That(clicks, Is.EqualTo(1), "A held move from the left side cannot interact.");
                InputSystem.QueueStateEvent(mouse, new MouseState { position = At(.62f) }.WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = At(.85f) });
                yield return null;
                Assert.That(clicks, Is.EqualTo(1));
            }
            finally
            {
                area.Clicked -= Count;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldTouchExcursionCannotInteractAfterReturningInOneFrame()
        {
            yield return BootAndEnter();
            bool previousMerging = InputSystem.settings.disableRedundantEventsMerging;
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            int clicks = 0;
            void Count() => clicks++;
            var origin = new Vector2(Screen.width * .62f, Screen.height * .4f);
            var away = new Vector2(Screen.width * .85f, origin.y);
            view.InteractionArea.Clicked += Count;
            try
            {
                SendContact(touch, 1, origin, TouchPhase.Began);
                yield return null;
                Assert.That(view.InteractionArea.HasCapture, Is.True);
                SendContact(touch, 1, away, TouchPhase.Moved);
                SendContact(touch, 1, origin, TouchPhase.Moved);
                SendContact(touch, 1, origin, TouchPhase.Ended);
                yield return null;
                Assert.That(clicks, Is.Zero);
            }
            finally
            {
                view.InteractionArea.Clicked -= Count;
            }
            InputSystem.RemoveDevice(touch);
            Assert.That(InputSystem.settings.disableRedundantEventsMerging, Is.EqualTo(previousMerging));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldPortraitExcursionCannotBecomeAHold()
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var portrait = ((UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view")).MenuButton;
            int holds = 0;
            void Count() => holds++;
            Vector2 origin = MenuButtonCenter(portrait);
            portrait.Held += Count;
            try
            {
                foreach (bool sameFrame in new[] { true, false })
                {
                    SendContact(touch, 1, origin, TouchPhase.Began);
                    if (!sameFrame)
                        yield return null;
                    SendContact(touch, 1, origin + Vector2.left * 18, TouchPhase.Moved);
                    if (!sameFrame)
                        SendContact(touch, 1, origin, TouchPhase.Moved);
                    yield return new WaitForSecondsRealtime(.65f);
                    SendContact(touch, 1, origin, TouchPhase.Ended);
                    yield return null;
                    Assert.That(holds, Is.Zero, $"sameFrame={sameFrame}");
                    Assert.That(Get<MainMenu>().IsOpen, Is.False);
                    yield return null;
                }
            }
            finally
            {
                portrait.Held -= Count;
                Get<MainMenu>().HideMenu();
            }
        }

        private static IEnumerator CrossDebugOverlay()
        {
            var states = Get<GameStateManager>();
            states.EnterDebugState();
            try
            {
                yield return null;
            }
            finally
            {
                states.LeaveDebugState();
            }
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MiniGameButtonDropsPressAcrossDebug()
        {
            yield return BootAndEnter();
            var touch = CreateTestDevice<Touchscreen>();
            var host = (GameSystems.MiniGames.MiniGameHost)Field(Pal3.Instance, "_miniGameHost");
            using var screen = host.Runtime.Open("Button test");
            int clicks = 0;
            var accept = screen.Button("确定", Vector2.zero, () => clicks++);
            yield return null;
            yield return null;
            yield return null;
            var point = MenuButtonCenter(accept);
            SendContact(touch, 1, point, TouchPhase.Began);
            yield return null;
            yield return CrossDebugOverlay();
            SendContact(touch, 1, point, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks, Is.Zero);
            SendContact(touch, 2, point, TouchPhase.Began);
            yield return null;
            SendContact(touch, 2, point, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MiniGameDirectionBelongsToTheLatestFinger()
        {
            yield return BootAndEnter();
            var touch = CreateTestDevice<Touchscreen>();
            var host = (GameSystems.MiniGames.MiniGameHost)Field(Pal3.Instance, "_miniGameHost");
            using var screen = host.Runtime.Open("Direction test");
            int clicks = 0;
            var accept = (MiniGames.MiniGameButton)screen.Button("确定", Vector2.zero, () => clicks++);
            accept.PressOnPointerDown = () => true;
            var left = screen.DirectionButton("左", new Vector2(-140, -190), Vector2.left);
            var right = screen.DirectionButton("右", new Vector2(140, -190), Vector2.right);
            yield return null;
            yield return null;
            yield return null;
            SendContact(touch, 3, new Vector2(12, 12), TouchPhase.Began);
            SendContact(touch, 3, MenuButtonCenter(accept), TouchPhase.Ended);
            yield return null;
            Assert.That(clicks, Is.Zero);
            SendContact(touch, 3, MenuButtonCenter(accept), TouchPhase.Began);
            yield return null;
            Assert.That(clicks, Is.EqualTo(1));
            // A replayed Down on a held finger must not skip the next panel.
            var capture = (UI.PointerCapture)Field(accept.Highlights.Presses, "_capture");
            var replay = new UnityEngine.InputSystem.UI.ExtendedPointerEventData(EventSystem.current)
            {
                device = touch,
                pointerType = UnityEngine.InputSystem.UI.UIPointerType.Touch,
                pointerId = capture.Owner.Value.Id,
                touchId = 3,
                position = MenuButtonCenter(accept),
            };
            ExecuteEvents.Execute(accept.gameObject, replay, ExecuteEvents.pointerDownHandler);
            Assert.That(clicks, Is.EqualTo(1));
            yield return null;
            ExecuteEvents.Execute(accept.gameObject, replay, ExecuteEvents.pointerDownHandler);
            Assert.That(clicks, Is.EqualTo(1));
            SendContact(touch, 3, MenuButtonCenter(accept), TouchPhase.Ended);
            yield return null;
            Assert.That(clicks, Is.EqualTo(1));
            accept.PressOnPointerDown = () => false;
            SendContact(touch, 3, MenuButtonCenter(accept), TouchPhase.Began);
            yield return null;
            replay.pointerId = capture.Owner.Value.Id;
            ExecuteEvents.Execute(accept.gameObject, replay, ExecuteEvents.pointerDownHandler);
            Assert.That(clicks, Is.EqualTo(1));
            yield return null;
            ExecuteEvents.Execute(accept.gameObject, replay, ExecuteEvents.pointerDownHandler);
            Assert.That(clicks, Is.EqualTo(1));
            SendContact(touch, 3, MenuButtonCenter(accept), TouchPhase.Ended);
            yield return null;
            Assert.That(clicks, Is.EqualTo(2));
            SendContact(touch, 1, MenuButtonCenter(left), TouchPhase.Began);
            yield return null;
            Assert.That(screen.Direction, Is.EqualTo(Vector2.left));
            SendContact(touch, 2, MenuButtonCenter(right), TouchPhase.Began);
            yield return null;
            Assert.That(screen.Direction, Is.EqualTo(Vector2.right));
            SendContact(touch, 1, MenuButtonCenter(left), TouchPhase.Ended);
            yield return null;
            yield return null;
            Assert.That(screen.Direction, Is.EqualTo(Vector2.right));
            SendContact(touch, 2, MenuButtonCenter(right), TouchPhase.Ended);
            yield return null;
            Assert.That(screen.Direction, Is.EqualTo(Vector2.zero));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator BattleHudSeparatesMatchingFingerSlotsAcrossScreens()
        {
            yield return BootAndEnter();
            var first = CreateTestDevice<Touchscreen>();
            var second = CreateTestDevice<Touchscreen>();
            var pointers = new PointerContacts();
            var presses = new List<int>();
            var releases = new List<int>();
            void Down(Finger finger)
            {
                if (finger.screen == first || finger.screen == second)
                    presses.Add(pointers.Begin((finger.screen.deviceId, finger.index)));
            }

            void Up(Finger finger)
            {
                if (finger.screen == first || finger.screen == second)
                    releases.Add(pointers.End((finger.screen.deviceId, finger.index)));
            }

            EnhancedTouchSupport.Enable();
            Touch.onFingerDown += Down;
            Touch.onFingerUp += Up;
            try
            {
                var point = new Vector2(30, 30);
                SendContact(first, 7, point, TouchPhase.Began);
                SendContact(second, 7, point, TouchPhase.Began);
                yield return null;
                Assert.That(presses.Count, Is.EqualTo(2));
                Assert.That(presses, Is.Unique);
                Assert.That(presses, Is.All.GreaterThan(0));
                Assert.That(pointers.ForDevice(first.deviceId).Select(pointers.Current), Is.EqualTo(new[] { presses[0] }));
                SendContact(second, 7, point, TouchPhase.Ended);
                SendContact(first, 7, point, TouchPhase.Ended);
                yield return null;
                Assert.That(releases, Is.EqualTo(new[] { presses[1], presses[0] }));
                Assert.That(pointers.ForDevice(first.deviceId), Is.Empty);
                SendContact(first, 7, point, TouchPhase.Began);
                yield return null;
                Assert.That(presses.Count, Is.EqualTo(3));
                Assert.That(presses, Is.Unique);
                SendContact(first, 7, point, TouchPhase.Ended);
                yield return null;
                Assert.That(releases[2], Is.EqualTo(presses[2]));
            }
            finally
            {
                Touch.onFingerDown -= Down;
                Touch.onFingerUp -= Up;
                EnhancedTouchSupport.Disable();
            }
        }

#if UNITY_EDITOR
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator BattleHudSeparatesLiveTouchCaptureAcrossScreens()
        {
            yield return BootAndEnter();
            var first = CreateTestDevice<Touchscreen>();
            var second = CreateTestDevice<Touchscreen>();
            var manager = Get<BattleManager>();
            var settings = Get<GameSettings>();
            var states = Get<GameStateManager>();
            bool combat = settings.IsTurnBasedCombatEnabled;
            bool automatic = settings.IsAutomaticCombatEnabled;
            var original = manager.Progress.Capture();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.IsAutomaticCombatEnabled = false;
                uint enemy = PrepareRuntimeBattleField(states);
                Pal3.Instance.Execute(new CombatEnterBossFightCommand(enemy, 0, 0, 0, 0, 0));
                MuteRuntimeBattleAudio(manager);
                var overlay = (BattleGameOverlay)Field(manager, "_overlay");
                var session = manager.Session;
                for (int i = 0; i < 5000 && session.WaitingActor == null; i++)
                {
                    session.Step();
                }
                Assert.That(session.WaitingActor, Is.Not.Null);
                manager.Update(0f);
                Call(overlay, "LateUpdate");
                using var gui = new RuntimePersistentGuiHarness(() => Call(overlay, "OnGUI"));
                gui.Paint(new Vector2(Screen.width, Screen.height));
                var hud = (BattleHudView)Field(overlay, "_hud");
                hud.SetInputFocus(true);
                var viewport = (BattleHudViewport)Field(hud, "_viewport");
                var controls = (List<(string Id, Rect Rect)>)Field(hud, "_hitControls");
                Vector2 attack = viewport.ToViewport(controls.First(c => c.Id == "attack").Rect.center);
                attack.y = Screen.height - attack.y;
                // Batch mode has no focused game window. Inject the real fingers
                // immediately after the focus guard in that environment.
                void RouteDown(Finger finger) => overlay.RouteTouch(finger, BattleHudIntentKind.PointerDown);

                void RouteMove(Finger finger) => overlay.RouteTouch(finger, BattleHudIntentKind.PointerMove);

                void RouteUp(Finger finger) => overlay.RouteTouch(finger, BattleHudIntentKind.PointerUp);

                try
                {
                    if (!Application.isFocused)
                    {
                        Touch.onFingerDown += RouteDown;
                        Touch.onFingerMove += RouteMove;
                        Touch.onFingerUp += RouteUp;
                    }
                    SendContact(first, 7, attack, TouchPhase.Began);
                    InputSystem.Update();
                    int? owner = hud.Presenter.CapturedPointerId;
                    Assert.That(owner, Is.Not.Null);
                    Assert.That(owner.Value, Is.Positive);
                    SendContact(second, 7, attack, TouchPhase.Began);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(owner));
                    // A new Down on the same hardware slot is all the HUD
                    // sees if the preceding Up was missed. Another screen is
                    // still held, so the all-fingers-up fallback cannot help.
                    var finger = Touch.activeFingers.Single(f => f.screen == first);
                    RouteDown(finger);
                    int? replacement = hud.Presenter.CapturedPointerId;
                    Assert.That(replacement, Is.Not.Null.And.Not.EqualTo(owner));
                    owner = replacement;
                    Assert.That(hud.Presenter.Page, Is.EqualTo(global::Pal3.Battle.Presentation.BattleHudPage.Commands));
                    SendContact(second, 7, attack, TouchPhase.Ended);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(owner));
                    InputSystem.RemoveDevice(second);
                    Assert.That(hud.Presenter.CapturedPointerId, Is.EqualTo(owner));
                    InputSystem.RemoveDevice(first);
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
                    var third = CreateTestDevice<Touchscreen>();
                    SendContact(third, 8, attack, TouchPhase.Began);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Not.Null);
                    SendContact(third, 8, attack + Vector2.right * 60, TouchPhase.Moved);
                    SendContact(third, 8, attack, TouchPhase.Moved);
                    SendContact(third, 8, attack, TouchPhase.Ended);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
                    Assert.That(hud.Presenter.Page, Is.EqualTo(global::Pal3.Battle.Presentation.BattleHudPage.Commands));

                    SendContact(third, 11, attack, TouchPhase.Began);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Not.Null);
                    Call(overlay, "OnApplicationPause", true);
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
                    var retired = (HashSet<int>)Field(hud, "_retiredPointers");
                    Assert.That(retired.Any(id => id > 0), Is.False, "Paused touches no longer have a release route.");
                    Call(overlay, "OnApplicationPause", false);
                    SendContact(third, 11, attack, TouchPhase.Ended);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.Page, Is.EqualTo(global::Pal3.Battle.Presentation.BattleHudPage.Commands));

                    // A released attack must not remain captured behind the
                    // result screen while a second finger is still present.
                    SendContact(third, 9, attack, TouchPhase.Began);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Not.Null);
                    SendContact(third, 10, attack, TouchPhase.Began);
                    InputSystem.Update();
                    DefeatAllBattleAllies(session);
                    manager.Update(1f / 30f);
                    Assert.That(manager.Results, Is.Not.Null);
                    SendContact(third, 9, attack, TouchPhase.Ended);
                    InputSystem.Update();
                    Assert.That(hud.Presenter.CapturedPointerId, Is.Null);
                    Assert.That(retired.Any(id => id > 0), Is.False, "The modal must release both fingers.");
                    SendContact(third, 10, attack, TouchPhase.Ended);
                    InputSystem.Update();
                }
                finally
                {
                    Touch.onFingerDown -= RouteDown;
                    Touch.onFingerMove -= RouteMove;
                    Touch.onFingerUp -= RouteUp;
                }
            }
            finally
            {
                Call(Get<BattleCoordinator>(), "CancelActiveBattle", true, false);
                manager.ExitBattle();
                manager.Progress.Restore(original);
                settings.IsTurnBasedCombatEnabled = combat;
                settings.IsAutomaticCombatEnabled = automatic;
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }
#endif
    }
}
