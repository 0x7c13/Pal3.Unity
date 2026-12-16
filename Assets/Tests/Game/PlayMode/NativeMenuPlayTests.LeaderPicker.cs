// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Dev;
    using GamePlay;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using State;
    using TMPro;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using TouchPhase = UnityEngine.InputSystem.TouchPhase;

    public sealed partial class NativeMenuPlayTests
    {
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
                void CountHold() => holds++;
                portrait.Held += CountHold;
                try
                {
                    yield return MoveTouchAndReturn(touch, MenuButtonCenter(portrait), 18, holdSeconds: .6f);
                    Assert.That(holds, Is.Zero);
                    Assert.That(menu.IsOpen, Is.False, "A swipe within the portrait is not a menu tap.");
                }
                finally
                {
                    portrait.Held -= CountHold;
                }
                yield return CancelMenuTap(touch, MenuButtonCenter(portrait));
                Assert.That(menu.IsOpen, Is.False);
                yield return Activate(portrait, "touch");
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

        private static IEnumerator HoldFieldPortrait(bool expectPicker)
        {
            var touch = Touchscreen.current;
            if (touch == null || touch.native)
            {
                touch = CreateTestDevice<Touchscreen>();
                yield return null;
            }
            var controls = Get<UI.TouchControlUIManager>();
            controls.Update();
            var portrait = ((UI.FieldControlView)Field(controls, "_view")).MenuButton;
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)portrait.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = TouchPhase.Began, position = point });
            yield return null;
            yield return new WaitForSecondsRealtime(.7f);
            bool openedWhileHeld = Get<MainMenu>().IsOpen;
            InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = TouchPhase.Ended, position = point });
            yield return null;
            yield return null;
            Assert.That(openedWhileHeld, Is.EqualTo(expectPicker));
            if (expectPicker)
                Assert.That(View().Title, Is.EqualTo("切换领队"));
        }

        private static IEnumerator EnterLeaderPickerMaze()
        {
            var scene = LoadMazeWithoutCombatNpcs("m01", "1");
            foreach (var trigger in scene.GetAllSceneObjects().Values.OfType<AutoTriggerObject>().Where(value => value.IsActivated))
                Pal3.Instance.Execute(new SceneActivateObjectCommand(trigger.ObjectInfo.Id, 0));
            var layer = scene.GetTilemap().GetLayer(0);
            int tile = Enumerable.Range(0, layer.Tiles.Length)
                .Where(i => layer.Tiles[i].IsWalkable() && layer.Tiles[i].DistanceToNearestObstacle > 1)
                .OrderBy(i => new Vector2(i % layer.Width - layer.Width / 2, i / layer.Width - layer.Height / 2).sqrMagnitude)
                .First();
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile % layer.Width, tile / layer.Width));
            Pal3.Instance.Execute(new CameraSetDefaultTransformCommand(0));
            yield return null;
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeaderBackdropRejectsPressFromPanelInterior()
        {
            yield return BootAndEnter();
            var mouse = CreateTestDevice<Mouse>();
            _activeFieldInput.AddDevice<Touchscreen>();
            yield return EnterLeaderPickerMaze();
            var menu = Get<MainMenu>();
            try
            {
                yield return HoldFieldPortrait(true);
                var panel = (RectTransform)View().Content.Find("Leader picker");
                var interior = new Vector2(panel.rect.xMin + 8f, panel.rect.center.y);
                Vector2 start = RectTransformUtility.WorldToScreenPoint(null, panel.TransformPoint(interior));
                var outside = new Vector2(50, 150);
                Assert.That(UI.PointerEventExtensions.HitAt(start), Is.EqualTo(panel.gameObject));
                Assert.That(UI.PointerEventExtensions.HitAt(outside), Is.EqualTo(View().Root));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = start }.WithButton(MouseButton.Left));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = outside });
                yield return null;
                Assert.That(menu.IsOpen, Is.True);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = outside }.WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = outside });
                yield return null;
                Assert.That(menu.IsOpen, Is.False);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeaderBackdropWaitsForSecondFingerToRelease() => CheckOpeningPress(secondScreen: false);

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeaderBackdropWaitsForPressOnAnotherScreen() => CheckOpeningPress(secondScreen: true);

        private IEnumerator CheckOpeningPress(bool secondScreen)
        {
            yield return BootAndEnter();
            var screen = _activeFieldInput.AddDevice<Touchscreen>();
            var other = secondScreen ? _activeFieldInput.AddDevice<Touchscreen>() : screen;
            yield return EnterLeaderPickerMaze();
            var menu = Get<MainMenu>();
            try
            {
                var controls = Get<UI.TouchControlUIManager>();
                controls.Update();
                Canvas.ForceUpdateCanvases();
                var portrait = ((UI.FieldControlView)Field(controls, "_view")).MenuButton;
                Vector2 point = MenuButtonCenter(portrait);
                var left = new Vector2(Screen.width * .25f, Screen.height * .4f);
                SendContact(other, 1, left, TouchPhase.Began);
                yield return null;
                SendContact(screen, 2, point, TouchPhase.Began);
                yield return null;
                SendContact(other, 1, left, TouchPhase.Ended);
                yield return new WaitForSecondsRealtime(.7f);
                Assert.That(menu.IsOpen, Is.True);
                var driver = View().Root.GetComponent<UI.NativeMenus.NativeMenuViewDriver>();
                Assert.That(Field(driver, "_backdropArmed"), Is.False);
                SendContact(screen, 2, point, TouchPhase.Ended);
                yield return null;
                yield return null;
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(Field(driver, "_backdropArmed"), Is.True);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LeaderBackdropTakesOverBeforePortraitRelease()
        {
            yield return BootAndEnter();
            var screen = _activeFieldInput.AddDevice<Touchscreen>();
            yield return EnterLeaderPickerMaze();
            var menu = Get<MainMenu>();
            var player = Get<PlayerActorManager>();
            int before = player.GetPlayerActorId();
            try
            {
                foreach (bool sameFrame in new[] { true, false })
                {
                    yield return HoldFieldPortrait(true);
                    var choice = View().Selectables.OfType<Button>().First(b => b.name.StartsWith("Leader ") && b.IsInteractable());
                    Vector2 point = MenuButtonCenter(choice);
                    var outside = new Vector2(50, 150);
                    SendContact(screen, 2, point, TouchPhase.Began);
                    yield return null;
                    SendContact(screen, 3, outside, TouchPhase.Began);
                    if (!sameFrame)
                        yield return null;
                    SendContact(screen, 2, point, TouchPhase.Ended);
                    yield return null;
                    Assert.That(player.GetPlayerActorId(), Is.EqualTo(before));
                    Assert.That(menu.IsOpen, Is.True);
                    SendContact(screen, 3, outside, TouchPhase.Ended);
                    yield return null;
                    Assert.That(menu.IsOpen, Is.False);
                    Assert.That(player.GetPlayerActorId(), Is.EqualTo(before));
                }
            }
            finally
            {
                if (menu.IsOpen)
                    menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator FieldLeaderPickerUsesTeamAndReturnsToMaze()
        {
            yield return BootAndEnter();
            var size = new Vector2Int(1600, 720);
            var restore = SetRenderSize(size);
            try
            {
                yield return WaitForRenderSize(size);
                yield return EnterLeaderPickerMaze();
                var menu = Get<MainMenu>();
                var player = Get<PlayerActorManager>();
                var team = Get<TeamManager>().GetActorsInMenuOrder();
                Assert.That(team.Count, Is.GreaterThan(1));
                yield return HoldFieldPortrait(true);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
                Button Choice(PlayerActorId actor) => View().Selectables.OfType<Button>().Single(b => b.name == "Leader " + (int)actor);
                foreach (var actor in team)
                {
                    var button = Choice(actor);
                    Assert.That(button.interactable, Is.EqualTo((int)actor != player.GetPlayerActorId()));
                    Assert.That(button.GetComponentInChildren<TextMeshProUGUI>().text, Is.EqualTo(Get<PlayerProgressManager>().GetName((int)actor)));
                }
                AssertVisibleControlsFit(View(), "Leader picker");
                Capture(View(), "LeaderPicker");
                yield return ActivatePointer((RectTransform)Choice(team[0]).transform, "touch");
                Assert.That(menu.IsOpen, Is.True);
                yield return Activate(Choice(team[1]), "touch");
                Assert.That(player.GetPlayerActorId(), Is.EqualTo((int)team[1]));
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
                Assert.That(player.IsPlayerActorControlEnabled() && player.IsPlayerInputEnabled(), Is.True);
                yield return HoldFieldPortrait(true);
                Assert.That(Choice(team[1]).interactable, Is.False);
                Capture(View(), "LeaderPicker-Switched");
                yield return Activate(ButtonFor("取消"), "touch");
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(player.GetPlayerActorId(), Is.EqualTo((int)team[1]));
                yield return HoldFieldPortrait(true);
                var outside = new Vector2(50, 150);
                yield return MoveTouchAndReturn(Touchscreen.current, outside, 100);
                Assert.That(menu.IsOpen, Is.True, "Sliding across the backdrop must leave the picker open.");
                yield return BlockAndRestoreDuringTap(Touchscreen.current, outside);
                Assert.That(menu.IsOpen, Is.True, "A press cannot survive temporary loss of input.");
                yield return CancelMenuTap(Touchscreen.current, outside);
                Assert.That(menu.IsOpen, Is.True, "A canceled backdrop tap must leave the picker open.");
                InputSystem.QueueStateEvent(Touchscreen.current, new TouchState { touchId = 1, phase = TouchPhase.Began, position = outside });
                yield return null;
                InputSystem.QueueStateEvent(Touchscreen.current, new TouchState { touchId = 1, phase = TouchPhase.Ended, position = outside });
                yield return null;
                yield return null;
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(player.GetPlayerActorId(), Is.EqualTo((int)team[1]));
                foreach (var member in team.Where(actor => actor != team[1]))
                    Get<TeamManager>().RemoveActor(member);
                yield return HoldFieldPortrait(false);
                Assert.That(View().Title, Is.EqualTo("状态"));
                menu.HideMenu();
                AssertQaAudioMuted();
            }
            finally
            {
                restore();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FieldLeaderPickerDoesNotOpenInTown()
        {
            yield return BootAndEnter();
            yield return HoldFieldPortrait(false);
            Assert.That(View().Title, Is.EqualTo("状态"));
            Get<MainMenu>().HideMenu();
        }
    }
}
