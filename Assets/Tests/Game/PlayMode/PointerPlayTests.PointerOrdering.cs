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
    using UI;
    using Settings;
    using State;
    using GameSystems.Battle;
    using Input;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.EnhancedTouch;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    public sealed partial class PointerPlayTests : PlayTestBase
    {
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

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffLatePortraitReleaseDoesNotEndTheReplacementPress()
        {
            yield return BootAndEnter();
            var screen = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (FieldControlView)Field(Get<TouchControlUIManager>(), "_view");
            using var taps = new FieldTapCounter(view, true);
            var portrait = view.MenuButton;
            var point = portrait.Bounds.center;
            SendContact(screen, 1, point, TouchPhase.Began);
            yield return null;
            yield return null;
            Assert.That(portrait.Pressed, Is.True);

            // Physical Up(A), Down(B) on slot zero. Deliver the Toolkit
            // callbacks in reverse order, before releasing B.
            var timeline = Get<InputManager>().Pointers;
            timeline.Record(Time.frameCount, (screen.deviceId, 1), PointerPhase.Ended, point, touchSlot: 0);
            InputState.Change(screen.touches[0].touchId, 2);
            timeline.Record(Time.frameCount, (screen.deviceId, 2), PointerPhase.Began, point);
            var finger = new UnityEngine.Touch { fingerId = 0, position = point, phase = UnityEngine.TouchPhase.Began };
            using var down = UnityEngine.UIElements.PointerDownEvent.GetPooled(finger, EventModifiers.None);
            finger.phase = UnityEngine.TouchPhase.Ended;
            using var up = UnityEngine.UIElements.PointerUpEvent.GetPooled(finger, EventModifiers.None);
            Call(portrait, "Down", down);
            Assert.That(taps.Count, Is.EqualTo(1));
            Call(portrait, "Up", up);
            Assert.That(taps.Count, Is.EqualTo(1), "the previous release is already settled");
            Assert.That(portrait.Pressed, Is.True);

            timeline.Record(Time.frameCount, (screen.deviceId, 2), PointerPhase.Ended, point, touchSlot: 0);
            Call(portrait, "Up", up);
            Assert.That(taps.Count, Is.EqualTo(2));
            Assert.That(portrait.Pressed, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffRoutesTheNextPressAfterASwipe()
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            using var menus = new FieldTapCounter(view, true);
            Vector2 right = new(Screen.width * .65f, Screen.height * .4f);
            Vector2 end = right + Vector2.right * 60;
            Vector2 left = new(Screen.width * .25f, Screen.height * .4f);
            foreach (var target in new[] { left, view.MenuButton.Bounds.center })
            {
                SendContact(touch, 1, right, TouchPhase.Began);
                yield return null;
                SendContact(touch, 1, end, TouchPhase.Moved);
                SendContact(touch, 1, end, TouchPhase.Ended);
                SendContact(touch, 2, target, TouchPhase.Began);
                yield return null;
                Assert.That(view.InteractionArea.HasCapture, Is.False);
                Assert.That(view.Joystick.HasCapture, Is.EqualTo(target == left));
                SendContact(touch, 2, target, TouchPhase.Ended);
                yield return null;
            }
            Assert.That(menus.Count, Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldHandoffCountsEachTapOnceWhileSteering()
        {
            yield return BootAndEnter();
            var touch = _activeFieldInput.AddDevice<Touchscreen>();
            yield return null;
            var view = (UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view");
            using var clicks = new FieldTapCounter(view, false);
            Vector2 left = new(Screen.width * .25f, Screen.height * .4f);
            Vector2 right = new(Screen.width * .65f, Screen.height * .4f);
            Vector2 next = right + Vector2.right * 60;
            SendContact(touch, 1, left, TouchPhase.Began);
            SendContact(touch, 2, right, TouchPhase.Began);
            yield return null;
            SendContact(touch, 2, right, TouchPhase.Ended);
            SendContact(touch, 1, left + Vector2.right * 36, TouchPhase.Moved);
            SendContact(touch, 3, next, TouchPhase.Began);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(1));
            SendContact(touch, 3, next, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(2));

            // Three contacts reuse one slot during a slow frame. Only the last two are taps.
            SendContact(touch, 4, right, TouchPhase.Began);
            SendContact(touch, 4, next, TouchPhase.Ended);
            SendContact(touch, 5, right, TouchPhase.Began);
            SendContact(touch, 5, right, TouchPhase.Ended);
            SendContact(touch, 6, right, TouchPhase.Began);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(3));
            SendContact(touch, 6, right, TouchPhase.Ended);
            SendContact(touch, 1, left, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(4));
        }

        private sealed class FieldTapCounter : IDisposable
        {
            private readonly UI.FieldControlView _view;
            private readonly System.Action _original;

            public FieldTapCounter(UI.FieldControlView view, bool portrait)
            {
                _view = view;
                if (portrait)
                {
                    // BootAndEnter can reuse this button in the next test.
                    _original = view.MenuButton.Clicked;
                    view.MenuButton.Clicked = Record;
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
                    _view.MenuButton.Clicked = _original;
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
            Vector2 point = portrait ? view.MenuButton.Bounds.center : new Vector2(Screen.width * .65f, Screen.height * .4f);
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
            Vector2 point = portrait ? view.MenuButton.Bounds.center : joystick ? left : right;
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
                Assert.That(((Vector2)Field(view.Hud, "_displacement")).x, Is.GreaterThan(0));
            }
            SendContact(touch, 3, point, TouchPhase.Ended);
            yield return null;
            Assert.That(clicks.Count, Is.EqualTo(joystick || overlap ? 0 : completeFirst ? 2 : 1));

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
            Vector2 end = portrait ? view.MenuButton.Bounds.center : At(.55f);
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
            var handle = (UnityEngine.InputSystem.InputControl<Vector2>)joystick.control;
            Vector2 At(float x) => new(Screen.width * x, Screen.height * .4f);
            SendContact(touch, 1, At(.55f), TouchPhase.Began);
            SendContact(touch, 1, At(.45f), TouchPhase.Moved);
            yield return null;
            Assert.That(joystick.HasCapture, Is.False);
            SendContact(touch, 1, At(.3f), TouchPhase.Moved);
            yield return null;
            Assert.That(handle.ReadValue(), Is.EqualTo(Vector2.zero));
            SendContact(touch, 1, At(.3f), TouchPhase.Ended);
            yield return null;
            SendContact(touch, 2, At(.25f), TouchPhase.Began);
            SendContact(touch, 2, At(.35f), TouchPhase.Moved);
            yield return null;
            Assert.That(handle.ReadValue().x, Is.GreaterThan(0f));
            SendContact(touch, 2, At(.35f), TouchPhase.Ended);
            yield return null;
            Assert.That(handle.ReadValue(), Is.EqualTo(Vector2.zero));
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
            void Count(PointerFrame _) => holds++;
            Vector2 origin = portrait.Bounds.center;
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
            var original = manager.Progress.Capture();
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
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
                Get<MainMenu>().HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }
#endif
    }
}
