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
        private static IEnumerator HoldFieldPortrait(bool expectPicker)
        {
            var touch = Touchscreen.current;
            if (touch == null || touch.native)
            {
                touch = InputSystem.AddDevice<Touchscreen>();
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

        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator FieldLeaderPickerUsesTeamAndReturnsToMaze()
        {
            yield return BootAndEnter();
            var size = new Vector2Int(1600, 720);
            var restore = SetRenderSize(size);
            try
            {
                yield return WaitForRenderSize(size);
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
