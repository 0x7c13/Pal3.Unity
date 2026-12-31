// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using UI;
    using Input;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    public sealed partial class MenuPlayTests : PlayTestBase
    {
        private IEnumerator EnterLeaderPickerMaze()
        {
            yield return BootAndEnter();
#if PAL3
            LoadMazeWithoutCombatNpcs("m02", "1");
#elif PAL3A
            LoadMazeWithoutCombatNpcs("m12", "1");
#endif
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MazeTriggersSwitchLeadersOncePerPressAndShouldersKeepTheLeader()
        {
            yield return EnterLeaderPickerMaze();
            Get<GameSystems.Team.TeamManager>().RestoreFormation(new()
            {
                [0] = 2,
                [1] = 0,
                [2] = 4
            });
            var player = Get<GamePlay.PlayerActorManager>();
            var pad = CreateTestDevice<Gamepad>();
            try
            {
                foreach (var (state, leader) in new[]
                {
                    (new GamepadState().WithButton(GamepadButton.LeftShoulder), 0),
                    (new GamepadState().WithButton(GamepadButton.RightShoulder), 0),
                    (new GamepadState { rightTrigger = 1f }, 1),
                    (new GamepadState { leftTrigger = 1f }, 0),
                    (new GamepadState { leftTrigger = 1f }, 2),
                })
                {
                    InputSystem.QueueStateEvent(pad, state);
                    yield return null;
                    yield return null;
                    Assert.That(player.GetPlayerActorId(), Is.EqualTo(leader));
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                }
            }
            finally
            {
                InputSystem.RemoveDevice(pad);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PortraitHoldTransfersOnlyTheOpeningDragToTheLeaderPicker()
        {
            yield return EnterLeaderPickerMaze();
            var mouse = CreateTestDevice<Mouse>();
            var keyboard = NaturalOpeningKeyboard();
            var pad = CreateTestDevice<Gamepad>();
            var touch = CreateTestDevice<Touchscreen>();
            var player = Get<GamePlay.PlayerActorManager>();
            var menu = Get<MainMenu>();
            var portrait = ((FieldControlView)Field(Get<TouchControlUIManager>(), "_view")).MenuButton;
            yield return null;
            yield return null;

            foreach (string gesture in new[] { "stationary", "mouse", "device change", "moving", "stick", "cancel", "touch" })
            {
                bool finger = gesture is "touch" or "cancel";
                if (gesture == "moving")
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.UpArrow));
                    yield return null;
                }
                else if (gesture == "stick")
                {
                    // About .52 after the dead zone. The digital direction is
                    // down even though the raw axis is below the menu threshold.
                    InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = new Vector2(.58f, 0f) });
                    yield return null;
                    Assert.That(pad.leftStick.right.isPressed, Is.True);
                }
                int before = player.GetPlayerActorId();
                var point = portrait.Bounds.center;
                if (finger)
                    SendContact(touch, 19, point, TouchPhase.Began);
                else
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                if (gesture == "device change")
                {
                    yield return Wait(() => portrait.Pressed, "portrait pressed");
                    CreateTestDevice<Mouse>().MakeCurrent();
                    Assert.That(Mouse.current, Is.Not.SameAs(mouse));
                }
                yield return Wait(() => Field(menu, "_leaderPicker") != null, "leader picker opens");
                yield return null;
                yield return null;
                var picker = (MonoBehaviour)Field(menu, "_leaderPicker");
                var cards = (UnityEngine.UIElements.VisualElement[])Field(picker, "_cards");
                int next = 1 - before;
                var center = cards[next].worldBound.center;
                if (gesture != "stationary")
                {
                    point = new Vector2(center.x, Screen.height - center.y);
                    if (finger)
                        SendContact(touch, 19, point, TouchPhase.Moved);
                    else
                        InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                    yield return null;
                    Assert.That(player.GetPlayerActorId(), Is.EqualTo(before));
                }
                if (finger)
                    SendContact(touch, 19, point, gesture == "cancel" ? TouchPhase.Canceled : TouchPhase.Ended);
                else
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                yield return null;
                if (gesture == "moving")
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                else if (gesture == "stick")
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                if (gesture is "stationary" or "cancel")
                {
                    Assert.That(menu.IsOpen, Is.True);
                    Assert.That(player.GetPlayerActorId(), Is.EqualTo(before));
                    yield return NaturalOpeningKey(Key.Escape);
                }
                else
                    Assert.That(player.GetPlayerActorId(), Is.EqualTo(next), gesture);
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(Get<State.GameStateManager>().GetCurrentState(), Is.EqualTo(State.GameState.Gameplay));
                Assert.That(portrait.Pressed, Is.False);
                yield return null;
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeaderPickerAcceptsFreshNavigationOnPortraitRelease()
        {
            yield return EnterLeaderPickerMaze();
            var mouse = CreateTestDevice<Mouse>();
            var keyboard = NaturalOpeningKeyboard();
            var player = Get<GamePlay.PlayerActorManager>();
            var menu = Get<MainMenu>();
            var portrait = ((FieldControlView)Field(Get<TouchControlUIManager>(), "_view")).MenuButton;
            yield return null;
            yield return null;

            int before = player.GetPlayerActorId();
            var point = portrait.Bounds.center;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
            yield return Wait(() => Field(menu, "_leaderPicker") != null, "leader picker opens");
            yield return null;
            yield return null;

            // From the first selectable teammate, Left wraps to Cancel.
            // The opening press must not swallow a new direction on release.
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftArrow));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Enter));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(player.GetPlayerActorId(), Is.EqualTo(before), "Cancel keeps the original leader");

            // A new gamepad direction also takes priority over an unfinished drag.
            var pad = CreateTestDevice<Gamepad>();
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
            yield return Wait(() => Field(menu, "_leaderPicker") != null, "reopen leader picker");
            yield return null;
            yield return null;
            var picker = (MonoBehaviour)Field(menu, "_leaderPicker");
            var cards = (UnityEngine.UIElements.VisualElement[])Field(picker, "_cards");
            var teammate = cards[(int)Field(picker, "_focus")].worldBound.center;
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadLeft));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(teammate.x, Screen.height - teammate.y) });
            yield return null;
            yield return null;
            Assert.That(menu.IsOpen, Is.True);
            Assert.That((int)Field(picker, "_focus"), Is.EqualTo(cards.Length - 1));
            yield return NaturalOpeningKey(Key.Escape);
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(player.GetPlayerActorId(), Is.EqualTo(before));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CanceledFieldPortraitDoesNotOpenMenu()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var touch = CreateTestDevice<Touchscreen>();
            try
            {
                var controls = Get<UI.TouchControlUIManager>();
                controls.Update();
                var portrait = ((UI.FieldControlView)Field(controls, "_view")).MenuButton;
                Canvas.ForceUpdateCanvases();
                int holds = 0;
                void CountHold(PointerFrame _) => holds++;
                portrait.Held += CountHold;
                try
                {
                    yield return MoveTouchAndReturn(touch, portrait.Bounds.center, 18, holdSeconds: .6f);
                    Assert.That(holds, Is.Zero);
                    Assert.That(menu.IsOpen, Is.False, "A swipe within the portrait is not a menu tap.");
                }
                finally
                {
                    portrait.Held -= CountHold;
                }
                yield return CancelMenuTap(touch, portrait.Bounds.center);
                Assert.That(menu.IsOpen, Is.False);
                yield return ActivatePoint(portrait.Bounds.center, "touch");
                Assert.That(menu.IsOpen, Is.True);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CancelingTheRightHalfTapDoesNotRequestAnInteraction()
        {
            yield return BootAndEnter();
            var touch = CreateTestDevice<Touchscreen>();
            var area = ((UI.FieldControlView)Field(Get<UI.TouchControlUIManager>(), "_view")).InteractionArea;
            int requests = 0;
            void Count() => requests++;
            area.Clicked += Count;
            try
            {
                yield return CancelMenuTap(touch, new Vector2(Screen.width * .2f, Screen.height * .4f));
                Vector2 point = new(Screen.width * .75f, Screen.height * .4f);
                Assert.That(area.isActiveAndEnabled, Is.True);
                yield return CancelMenuTap(touch, point);
                Assert.That(requests, Is.Zero);
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 18, phase = TouchPhase.Began, position = point });
                yield return null;
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 18, phase = TouchPhase.Ended, position = point });
                yield return null;
                Assert.That(requests, Is.EqualTo(1));
            }
            finally
            {
                area.Clicked -= Count;
            }
        }
    }
}
