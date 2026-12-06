// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using System.Collections;
    using Command;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Dev;
    using GameSystems.MiniGames;
    using NUnit.Framework;
    using Script;
    using Settings;
    using State;
    using UI;
    using UnityEngine;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleReplayWolfHidesFieldMenuWhileKeepingTouchControlsAndRestoresAfterReplay()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            var menu = Get<MainMenu>();
            var touch = Get<TouchControlUIManager>();
            var view = (FieldControlView)Field(touch, "_view");
            var roleCanvas = (Canvas)Field(view, "_roleCanvas");
            var roleRaycaster = (GraphicRaycaster)Field(view, "_roleRaycaster");

            Canvas.ForceUpdateCanvases();
            RectTransform menuRect = (RectTransform)view.MenuButton.transform;
            Vector2 menuCenter = RectTransformUtility.WorldToScreenPoint(null, menuRect.TransformPoint(menuRect.rect.center));
            Assert.That(roleCanvas.enabled, Is.True);
            Assert.That(roleRaycaster.enabled, Is.True);
            Assert.That(view.MenuButton.interactable, Is.True);
            Assert.That(touch.AllowsCameraDrag(menuCenter), Is.False);

            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Wolf);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;

            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen == null || touchscreen.native)
            {
                touchscreen = InputSystem.AddDevice<Touchscreen>();
                yield return null;
            }

            Vector2 stickOrigin = new(Screen.width * 0.25f, Screen.height * 0.5f);
            try
            {
                Call(menu, "ShowNativeTitleReplays");
                Call(menu, "ShowNativeReplayStart", TitleMiniGame.Wolf);
                Call(menu, "StartTitleReplay", TitleMiniGame.Wolf);
                yield return Wait(
                    () => Get<Scene.SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("m18", "_b") == true &&
                        Get<ScriptManager>().GetNumberOfRunningScripts() == 0 &&
                        Get<GameStateManager>().GetCurrentState() == GameState.Gameplay,
                    "wolf cave initialized");
                yield return null;

                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(touchscreen));
                yield return null;

                Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.True);
                Assert.That(roleCanvas.enabled, Is.False, "Field menu canvas must be hidden during title Wolf replay.");
                Assert.That(roleRaycaster.enabled, Is.False, "Field menu raycaster must be disabled during title Wolf replay.");
                Assert.That(view.MenuButton.interactable, Is.False, "Field menu button must be disabled during title Wolf replay.");
                Assert.That(view.TouchVisible, Is.True, "Mobile touch canvas must remain active during title Wolf replay.");
                Assert.That((bool)Field(view.Joystick, "_inputEnabled"), Is.True,
                    "Mobile floating joystick input must remain enabled during title Wolf replay.");
                Assert.That(view.InteractionArea.gameObject.activeSelf, Is.True);
                menuCenter = RectTransformUtility.WorldToScreenPoint(null, menuRect.TransformPoint(menuRect.rect.center));
                Assert.That(touch.AllowsCameraDrag(menuCenter), Is.True,
                    "Hidden menu area must not block right-half camera drag during title replay.");

                Call(touch, "OpenMenu");
                yield return null;
                Assert.That(menu.IsOpen, Is.False, "Menu trigger must stay suppressed during title Wolf replay.");

                var protagonist = Get<Scene.SceneManager>().GetCurrentScene().GetActorGameEntity(0);
                Vector3 before = protagonist.Transform.Position;
                foreach (Vector2 direction in new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left })
                {
                    Vector2 dragged = stickOrigin + direction * 60f;
                    InputSystem.QueueStateEvent(
                        touchscreen,
                        new TouchState
                        {
                            touchId = 1,
                            phase = UnityEngine.InputSystem.TouchPhase.Began,
                            position = stickOrigin,
                        });
                    yield return null;
                    for (int frame = 0; frame < 8; frame++)
                    {
                        InputSystem.QueueStateEvent(
                            touchscreen,
                            new TouchState
                            {
                                touchId = 1,
                                phase = UnityEngine.InputSystem.TouchPhase.Moved,
                                position = dragged,
                            });
                        yield return null;
                    }

                    InputSystem.QueueStateEvent(
                        touchscreen,
                        new TouchState
                        {
                            touchId = 1,
                            phase = UnityEngine.InputSystem.TouchPhase.Ended,
                            position = dragged,
                        });
                    yield return null;
                    if (Vector3.Distance(before, protagonist.Transform.Position) > 0.01f)
                    {
                        break;
                    }
                }

                Assert.That(Vector3.Distance(before, protagonist.Transform.Position), Is.GreaterThan(0.01f),
                    "Mobile floating joystick must still move the protagonist during title Wolf replay.");

                menu.TitleReplays.Cancel();
                yield return Wait(() => menu.TitleReplays.Active == null && menu.IsOpen, "title Wolf replay ends");
                Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
            }
            finally
            {
                InputSystem.QueueStateEvent(
                    touchscreen,
                    new TouchState
                    {
                        touchId = 1,
                        phase = UnityEngine.InputSystem.TouchPhase.Ended,
                        position = stickOrigin,
                    });
                menu.TitleReplays?.Cancel(returnToMenu: false);
            }

            yield return BootAndEnter();
            yield return null;
            Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);
            Assert.That(roleCanvas.enabled, Is.True, "Field menu canvas must restore after title replay ends.");
            Assert.That(roleRaycaster.enabled, Is.True);
            Assert.That(view.MenuButton.interactable, Is.True);
            menuCenter = RectTransformUtility.WorldToScreenPoint(null, menuRect.TransformPoint(menuRect.rect.center));
            Assert.That(touch.AllowsCameraDrag(menuCenter), Is.False);
            Call(touch, "OpenMenu");
            yield return null;
            Assert.That(menu.IsOpen, Is.True, "Field menu button must open MainMenu again after replay ends.");
            menu.HideMenu();
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
        }
    }
}
#endif
