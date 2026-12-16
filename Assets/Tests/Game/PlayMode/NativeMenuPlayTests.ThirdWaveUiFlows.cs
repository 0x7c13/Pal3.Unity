// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
#if PAL3
    using System;
    using Actor.Controllers;
    using Command;
    using Command.Extensions;
#endif
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
#if PAL3
    using GamePlay;
#endif
    using GameSystems.Battle;
    using GameSystems.Dialogue;
    using GameSystems.Inventory;
#if PAL3
    using GameSystems.MiniGames;
#endif
    using GameSystems.Team;
#if PAL3
    using MiniGames;
#endif
    using NUnit.Framework;
#if PAL3
    using Scene;
    using Script;
    using Settings;
#endif
    using State;
    using TMPro;
#if PAL3
    using UI;
#endif
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleReplayWolfReturnButtonBeatsTouchCanvasAndExitsByActualTouch()
        {
            yield return BootAndEnter();
            using var preferences = new ReplayPreferences();
            var menu = Get<MainMenu>();
            var touch = Get<TouchControlUIManager>();
            var view = (FieldControlView)Field(touch, "_view");
            var touchCanvas = (Canvas)Field(view, "_touchCanvas");

            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Wolf);
            Get<GameSettings>().Progress.UnlockMiniGame(TitleMiniGame.Appraisal);
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return null;

            Touchscreen touchscreen = Touchscreen.current;
            if (touchscreen == null || touchscreen.native)
            {
                touchscreen = CreateTestDevice<Touchscreen>();
                yield return null;
            }

            Vector2 stickOrigin = new(Screen.width * 0.25f, Screen.height * 0.5f);
            Vector2 lastTouchPoint = stickOrigin;
            try
            {
                Call(menu, "ShowNativeTitleReplays");
                Call(menu, "ShowNativeReplayStart", TitleMiniGame.Wolf);
                Call(menu, "StartTitleReplay", TitleMiniGame.Wolf);
                yield return Wait(
                    () => Get<SceneManager>().GetCurrentScene()?.GetSceneInfo().Is("m18", "_b") == true &&
                        Get<ScriptManager>().GetNumberOfRunningScripts() == 0 &&
                        Get<GameStateManager>().GetCurrentState() == GameState.Gameplay,
                    "wolf cave initialized");
                yield return null;

                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(touchscreen));
                yield return null;
                Canvas.ForceUpdateCanvases();

                MiniGameScreen wolfScreen = menu.TitleReplays.Runtime?.Current;
                Assert.That(wolfScreen, Is.Not.Null);
                Assert.That(view.TouchVisible, Is.True, "Field touch controls must stay visible during Wolf replay.");
                Assert.That((bool)Field(view.Joystick, "_inputEnabled"), Is.True);
                Assert.That(view.InteractionArea.isActiveAndEnabled, Is.True);
                Assert.That(wolfScreen.Canvas.sortingOrder, Is.GreaterThan(touchCanvas.sortingOrder),
                    "Wolf replay overlay must sort above TouchControlCanvas so its return button is not occluded.");

                // Right-half space outside the return button must still hit FieldTouchInteractionArea and allow camera drag.
                Vector2 rightFieldPoint = new(Screen.width * 0.75f, Screen.height * 0.75f);
                var fieldHits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current)
                {
                    position = rightFieldPoint,
                }, fieldHits);
                Assert.That(fieldHits.Count, Is.GreaterThan(0));
                Assert.That(fieldHits[0].gameObject, Is.SameAs(view.InteractionArea.gameObject),
                    "Wolf overlay must remain raycast-transparent outside its return button.");
                Assert.That(touch.AllowsCameraDrag(rightFieldPoint), Is.True,
                    "Right-half camera drag must remain usable during Wolf replay.");

                // Floating touch joystick on the left half must still move the protagonist.
                var protagonist = Get<SceneManager>().GetCurrentScene().GetActorGameEntity(0);
                Vector3 beforeMove = protagonist.Transform.Position;
                foreach (Vector2 direction in new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left })
                {
                    Vector2 dragged = stickOrigin + direction * 60f;
                    lastTouchPoint = dragged;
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
                    if (Vector3.Distance(beforeMove, protagonist.Transform.Position) > 0.01f)
                    {
                        break;
                    }
                }

                Assert.That(Vector3.Distance(beforeMove, protagonist.Transform.Position), Is.GreaterThan(0.01f),
                    "Left-half touch joystick must still move the protagonist during Wolf replay.");

                // Raycast and actual touch tap on the real return-to-title button must exit Wolf replay.
                Button returnButton = wolfScreen.Root.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "返回标题");
                RectTransform returnRect = (RectTransform)returnButton.transform;
                Vector2 returnPoint = RectTransformUtility.WorldToScreenPoint(null, returnRect.TransformPoint(returnRect.rect.center));
                lastTouchPoint = returnPoint;

                var buttonHits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current)
                {
                    position = returnPoint,
                }, buttonHits);
                Assert.That(buttonHits.Count, Is.GreaterThan(0));
                Assert.That(
                    buttonHits[0].gameObject == returnButton.gameObject ||
                    buttonHits[0].gameObject.transform.IsChildOf(returnButton.transform),
                    Is.True,
                    "Return-to-title button must be the topmost raycast target instead of FieldTouchInteractionArea.");

                yield return CancelMenuTap(touchscreen, returnPoint);
                Assert.That(menu.TitleReplays.Active, Is.Not.Null);
                InputSystem.QueueStateEvent(
                    touchscreen,
                    new TouchState
                    {
                        touchId = 2,
                        phase = UnityEngine.InputSystem.TouchPhase.Began,
                        position = returnPoint,
                    });
                yield return null;
                InputSystem.QueueStateEvent(
                    touchscreen,
                    new TouchState
                    {
                        touchId = 2,
                        phase = UnityEngine.InputSystem.TouchPhase.Ended,
                        position = returnPoint,
                    });
                yield return null;

                yield return Wait(() => menu.TitleReplays.Active == null && menu.IsOpen,
                    "actual touch on Wolf return button exits back to title");
                Assert.That(Get<SaveManager>().IsTitleReplayActive, Is.False);

                // Non-Wolf minigame canvases must retain their default sorting order (100).
                Call(menu, "ShowNativeTitleReplays");
                Call(menu, "ShowNativeReplayStart", TitleMiniGame.Appraisal);
                Call(menu, "StartTitleReplay", TitleMiniGame.Appraisal);
                yield return null;
                MiniGameScreen appraisalScreen = menu.TitleReplays.Runtime?.Current;
                Assert.That(appraisalScreen, Is.Not.Null);
                Assert.That(appraisalScreen.Canvas.sortingOrder, Is.EqualTo(100),
                    "Only Wolf replay should raise its MiniGameScreen sorting order.");
                menu.TitleReplays.Cancel(returnToMenu: false);
                yield return null;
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
                InputSystem.QueueStateEvent(
                    touchscreen,
                    new TouchState
                    {
                        touchId = 2,
                        phase = UnityEngine.InputSystem.TouchPhase.Ended,
                        position = lastTouchPoint,
                    });
                menu.TitleReplays?.Cancel(returnToMenu: false);
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator DialogueTouchCrossingAnotherChoiceDoesNotAddASecondRim()
        {
            yield return BootAndEnter();
            var dialogue = Get<DialogueManager>();
            var input = Get<global::Pal3.Game.Input.InputManager>();
            input.RecordActiveDevice(null);
            EventSystem.current.SetSelectedGameObject(null);
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "第一项", "第二项" }));
            var buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons"))
                .Select(item => item.GetComponentInChildren<Button>()).ToArray();
            Image first = buttons[0].transform.Find("Selected rim").GetComponent<Image>();
            Image second = buttons[1].transform.Find("Selected rim").GetComponent<Image>();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null);
            _activeFieldInput.AddDevice<Gamepad>();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(buttons[0].gameObject));
            Assert.That(first.enabled, Is.True);
            var touch = new ExtendedPointerEventData(EventSystem.current)
            {
                device = CreateTestDevice<Touchscreen>(),
                pointerId = 1,
            };
            ExecuteEvents.Execute(buttons[1].gameObject, touch, ExecuteEvents.pointerEnterHandler);
            Assert.That(second.enabled, Is.False);
            Assert.That(buttons[1].colors.highlightedColor, Is.EqualTo(buttons[1].colors.normalColor));
            Assert.That(first.enabled, Is.True);
            ExecuteEvents.Execute(buttons[1].gameObject, touch, ExecuteEvents.pointerExitHandler);
            EventSystem.current.SetSelectedGameObject(null);
            var mouse = new ExtendedPointerEventData(EventSystem.current)
            {
                pointerType = UIPointerType.MouseOrPen,
                device = CreateTestDevice<Mouse>(),
                pointerId = 12,
            };
            input.RecordActiveDevice(mouse.device);
            ExecuteEvents.Execute(buttons[1].gameObject, mouse, ExecuteEvents.pointerEnterHandler);
            Assert.That(second.enabled, Is.True);
            input.RecordActiveDevice(touch.device);
            ExecuteEvents.Execute(buttons[0].gameObject, touch, ExecuteEvents.pointerDownHandler);
            Assert.That(first.enabled, Is.True);
            Assert.That(second.enabled, Is.False, "Touch must retire the parked mouse even without MouseExit.");
            ExecuteEvents.Execute(buttons[0].gameObject, touch, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(buttons[1].gameObject, mouse, ExecuteEvents.pointerEnterHandler);
            Assert.That(second.enabled, Is.False, "A stationary pointer must not steal selection when the list moves.");
            input.RecordActiveDevice(mouse.device);
            mouse.delta = Vector2.one;
            ExecuteEvents.Execute(buttons[1].gameObject, mouse, ExecuteEvents.pointerMoveHandler);
            Assert.That(second.enabled, Is.True);
            Assert.That(first.enabled, Is.False);
            _activeFieldInput.AddDevice<Keyboard>();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(buttons[1].gameObject));
            Assert.That(first.enabled, Is.False);
            Assert.That(second.enabled, Is.True);
            ExecuteEvents.Execute(buttons[1].gameObject, mouse, ExecuteEvents.pointerExitHandler);
            ExecuteEvents.Execute(buttons[0].gameObject, mouse, ExecuteEvents.pointerEnterHandler);
            ExecuteEvents.Execute(buttons[0].gameObject, mouse, ExecuteEvents.pointerMoveHandler);
            Assert.That(first.enabled, Is.False, "Older queued motion must not reclaim the keyboard selection.");
            Assert.That(second.enabled, Is.True);

            // Let the newly enabled choice canvas and touch bindings reach the UI module.
            yield return null;
            yield return null;
            yield return Activate(buttons[1], "touch");
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(1));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeMenuRowHookDoubleClickRespectsDebugCanvasGroupAndSelectableWhilePreservingHoverCleanup()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var states = Get<GameStateManager>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            var itemInfos = Get<GameResourceProvider>().GetGameItemInfos();

            int originalWeapon = progress.GetEquipment(0, EquipmentSlot.Weapon);
            int[] candidates = itemInfos.Values
                .Where(info => (int)info.Id != originalWeapon &&
                    progress.CanEquip(0, EquipmentSlot.Weapon, (int)info.Id))
                .GroupBy(info => info.Name)
                .Select(group => (int)group.First().Id)
                .Take(2)
                .ToArray();
            Assert.That(candidates, Has.Length.EqualTo(2), "Expected two distinct equippable weapons in local game data.");

            int weaponA = candidates[0];
            int weaponB = candidates[1];
            string weaponAName = itemInfos[weaponA].Name;
            string weaponBName = itemInfos[weaponB].Name;
            inventory.TryAdd(weaponA, 1);
            inventory.TryAdd(weaponB, 1);

            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
            {
                mouse = CreateTestDevice<Mouse>();
                yield return null;
            }

            // Park the virtual mouse outside the menu so a preceding test's pointer position
            // (e.g. over the Unequip button) does not trigger a spurious hover preview on open.
            InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(-100f, -100f) });
            yield return null;

            var mainMenuCanvasGroup = (CanvasGroup)Field(menu, "_mainMenuCanvasGroup");
            CanvasGroup intermediateGroup = null;
            try
            {
                menu.ShowMenu();
                menu.ShowNativeEquipment((PlayerActorId)0, EquipmentSlot.Weapon, 0, weaponA);
                yield return null;

                Button rowB = View().Selectables.OfType<Button>().Single(button => button.name == "EquipRow " + weaponB);
                TextMeshProUGUI detailName = View().Content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Single(label => label.name == "EquipDetailName");
                Assert.That(detailName.text, Is.EqualTo(weaponAName));

                PointerEventData pointer = new(EventSystem.current);
                ExtendedPointerEventData doubleClick = new(EventSystem.current)
                {
                    device = mouse,
                    button = PointerEventData.InputButton.Left,
                    clickCount = 2,
                };

                var touch = new ExtendedPointerEventData(EventSystem.current)
                {
                    pointerType = UIPointerType.Touch,
                    pointerId = 1
                };
                ExecuteEvents.Execute(rowB.gameObject, touch, ExecuteEvents.pointerEnterHandler);
                Assert.That(detailName.text, Is.EqualTo(weaponAName), "Dragging across a row must not preview it.");
                ExecuteEvents.Execute(rowB.gameObject, touch, ExecuteEvents.pointerExitHandler);

                // Hover updates preview; entering debug console must block double-click while keeping hover-exit cleanup.
                ExecuteEvents.Execute(rowB.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                Assert.That(detailName.text, Is.EqualTo(weaponBName));

                Button equip = EquipmentActionButton("装备");
                ExecuteEvents.Execute(equip.gameObject, touch, ExecuteEvents.pointerDownHandler);
                Assert.That(detailName.text, Is.EqualTo(weaponAName), "Press must preview the actual equip candidate.");
                ExecuteEvents.Execute(equip.gameObject, touch, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(rowB.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                states.EnterDebugState();
                ExecuteEvents.Execute(rowB.gameObject, doubleClick, ExecuteEvents.pointerClickHandler);
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(originalWeapon),
                    "Double-click on a menu row must be blocked while the debug console owns input.");
                ExecuteEvents.Execute(rowB.gameObject, pointer, ExecuteEvents.pointerExitHandler);
                Assert.That(detailName.text, Is.EqualTo(weaponAName),
                    "Hover-exit cleanup must still restore the selected preview while debugging.");
                states.LeaveDebugState();

                // Non-interactable parent CanvasGroup must block double-click while preserving hover-exit cleanup.
                ExecuteEvents.Execute(rowB.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
                Assert.That(detailName.text, Is.EqualTo(weaponBName));

                mainMenuCanvasGroup.interactable = false;
                ExecuteEvents.Execute(rowB.gameObject, doubleClick, ExecuteEvents.pointerClickHandler);
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(originalWeapon),
                    "Double-click must be blocked when MainMenu CanvasGroup is not interactable.");
                ExecuteEvents.Execute(rowB.gameObject, pointer, ExecuteEvents.pointerExitHandler);
                Assert.That(detailName.text, Is.EqualTo(weaponAName),
                    "Hover-exit cleanup must still run when MainMenu CanvasGroup is not interactable.");
                mainMenuCanvasGroup.interactable = true;

                // Non-interactable intermediate CanvasGroup must also block double-click.
                intermediateGroup = rowB.transform.parent.gameObject.AddComponent<CanvasGroup>();
                intermediateGroup.interactable = false;
                ExecuteEvents.Execute(rowB.gameObject, doubleClick, ExecuteEvents.pointerClickHandler);
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(originalWeapon),
                    "Double-click must be blocked when an intermediate ancestor CanvasGroup is not interactable.");
                intermediateGroup.interactable = true;
                UnityEngine.Object.Destroy(intermediateGroup);
                intermediateGroup = null;

                // Non-interactable Selectable must block double-click.
                rowB.interactable = false;
                ExecuteEvents.Execute(rowB.gameObject, doubleClick, ExecuteEvents.pointerClickHandler);
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(originalWeapon),
                    "Double-click must be blocked when the row Selectable is not interactable.");
                rowB.interactable = true;

                // Normal interactive double-click recovers and equips the candidate weapon.
                ExecuteEvents.Execute(rowB.gameObject, doubleClick, ExecuteEvents.pointerClickHandler);
                Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(weaponB),
                    "Ordinary mouse double-click must resume equipping when interactive.");
            }
            finally
            {
                if (intermediateGroup != null)
                {
                    intermediateGroup.interactable = true;
                    UnityEngine.Object.Destroy(intermediateGroup);
                }

                if (states.IsDebugging)
                {
                    states.LeaveDebugState();
                }

                mainMenuCanvasGroup.interactable = true;
                menu.HideMenu();
                states.TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator InheritancePointerChoicePreservesSlot98OverPrevGroupForEnterAndCancelReturn()
        {
            yield return BootAndEnter();
            using var scope = new InheritanceMenuScope(this);
            SeedRemakeInheritance();
            var menu = Get<MainMenu>();

            menu.ShowInitView();
            yield return null;
            yield return Activate(ButtonFor("新的故事"), "mouse");
            yield return ReadyInheritanceChoice();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("继承通关进度").gameObject));

            // Pointer click on "继承通关进度" must keep firstSelected = SaveSlot_98 and preserve pointer null selection.
            yield return Activate(ButtonFor("继承通关进度"), "mouse");
            yield return ReadyInheritanceChoice();
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            Assert.That((int)Field(menu, "_nativeSaveGroup"), Is.EqualTo(9));
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98));
            Button slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
            Button prevGroup = ButtonFor("上一组");
            Assert.That(EventSystem.current.firstSelectedGameObject, Is.SameAs(slot98.gameObject),
                "Preferred completion slot 98 must stay as firstSelectedGameObject after pointer choice.");
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null,
                "Pointer entry to inheritance files must preserve pointer initial selection policy instead of selecting PrevGroup.");
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Not.SameAs(prevGroup.gameObject));

            // Pressing Enter immediately after pointer choice must confirm slot 98 rather than triggering PrevGroup.
            yield return InheritanceKey(Key.Enter);
            Assert.That(View().Title, Is.EqualTo("继承并开始"),
                "Enter after pointer entry must open slot 98 confirmation instead of paging PrevGroup.");
            Assert.That((int)Field(menu, "_nativeSaveGroup"), Is.EqualTo(9));
            yield return ReadyInheritanceChoice();

            // Pointer Cancel back to file selection must also preserve firstSelected = SaveSlot_98 and null selection.
            yield return Activate(ButtonFor("取消"), "mouse");
            yield return ReadyInheritanceChoice();
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            Assert.That((int)Field(menu, "_nativeSaveGroup"), Is.EqualTo(9));
            Assert.That((int)Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(98));
            slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
            Assert.That(EventSystem.current.firstSelectedGameObject, Is.SameAs(slot98.gameObject));
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null,
                "Mouse Cancel back to inheritance files must preserve pointer initial selection policy.");

            yield return InheritanceKey(Key.Enter);
            Assert.That(View().Title, Is.EqualTo("继承并开始"),
                "Enter after mouse Cancel must open slot 98 confirmation instead of paging PrevGroup.");
            yield return ReadyInheritanceChoice();

            // Touch Cancel back to file selection must behave identically.
            yield return Activate(ButtonFor("取消"), "touch");
            yield return ReadyInheritanceChoice();
            Assert.That(View().Title, Is.EqualTo("继承通关进度"));
            slot98 = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_98");
            Assert.That(EventSystem.current.firstSelectedGameObject, Is.SameAs(slot98.gameObject));
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Null,
                "Touch Cancel back to inheritance files must preserve pointer initial selection policy.");

            yield return InheritanceKey(Key.Enter);
            Assert.That(View().Title, Is.EqualTo("继承并开始"),
                "Enter after touch Cancel must open slot 98 confirmation instead of paging PrevGroup.");
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData"), Timeout(120000)]
        public IEnumerator XueJianBedUsesOriginalRestScriptFromTheBedside()
        {
            yield return BootAndEnter();
            var scene = SceneStorageLoad("q05", "n09");
            var progress = Get<PlayerProgressManager>();
            var scripts = Get<ScriptManager>();
            var dialogue = Get<DialogueManager>();
            progress.Execute(new ActorSetAttributeValueCommand(0, 0, 1));
            progress.Execute(new ActorSetAttributeValueCommand(0, 2, 1));
            int qi = progress.GetCurrentAttributes(0)[1];
            var bed = scene.GetSceneObject(3);
            Assert.That(bed.ObjectInfo.ScriptId, Is.EqualTo(1405));
            Assert.That(bed.IsDirectlyInteractable(Mathf.Sqrt(bed.GetRendererBounds().SqrDistance(
                bed.GetGameEntity().Transform.Position))), Is.False, "The misplaced origin is not the bed.");
            var running = (List<PalScriptRunner>)Field(scripts, "_runningScripts");

            // The stool next to the flower table used to activate the bed across the room.
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 12, 23));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 6));
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            for (int i = 0; i < 30; i++)
            {
                yield return null;
                Assert.That(running.Any(r => r.ScriptId == 1405), Is.False, "Rest started at the table.");
            }

            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 22, 12));
            Pal3.Instance.Execute(new ActorSetFacingDirectionCommand(0, 4));
            yield return null;
            Pal3.Instance.Execute(new PlayerInteractionRequest());
            for (int i = 0; i < 30 && !running.Any(r => r.ScriptId == 1405); i++)
                yield return null;
            Assert.That(running.Any(r => r.ScriptId == 1405), Is.True);
            for (int i = 0; i < 1800 && running.Any(r => r.ScriptId == 1405); i++)
            {
                Call(dialogue, "SkipDialoguePerformed", default(InputAction.CallbackContext));
                yield return null;
            }
            Assert.That(running.Any(r => r.ScriptId == 1405), Is.False);
            int[] max = progress.GetMaximumAttributes(0);
            int[] cur = progress.GetCurrentAttributes(0);
            Assert.That(cur[0], Is.EqualTo(max[0]));
            Assert.That(cur[2], Is.EqualTo(max[2]));
            Assert.That(cur[1], Is.EqualTo(qi));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LongMazeLocationKeepsTheBackupMarkerOnOneLine()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new ToggleMainMenuRequest());
            yield return null;
            var card = SaveManager.BuildSlotCardData(7, new SaveSlotStore.SlotRevision("primary", "backup"),
                new GameSaveSnapshot { City = "M19", Scene = "4" }, DateTime.Today,
                recoveredBackup: true, defaultLevelResolver: _ => 1);
            Button row = View().Rect("Test save row", new Rect(0, 0, 609, 92)).gameObject.AddComponent<Button>();
            Call(Get<MainMenu>(), "PopulateNativeSaveRow", row, MainMenu.NativeSaveMode.Load, card, true);
            var label = row.GetComponentsInChildren<TextMeshProUGUI>().Single(text => text.name == "Location");
            Canvas.ForceUpdateCanvases();
            label.ForceMeshUpdate();
            Assert.That(label.text, Is.EqualTo("灵山仙人洞水幕厅 [备份]"));
            Assert.That(label.textInfo.lineCount, Is.EqualTo(1));
            Assert.That(label.isTextTruncated || label.isTextOverflowing, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator FormationPortraitUsesTheFramedInventoryLayout()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new ToggleMainMenuRequest());
            yield return null;
            Get<MainMenu>().ShowNativeFormation(PlayerActorId.JingTian);
            yield return null;
            CaptureLayoutScreenshot(View(), "formation-portrait");
            Image[] pictures = View().Content.GetComponentsInChildren<Image>();
            var frame = pictures.Single(image => image.name == "HeadBk");
            Assert.That(pictures.Any(image => image.name == "jt_name"), Is.True);
            var face = pictures.Single(image => image.name.StartsWith("RoleHead", StringComparison.Ordinal));
            Assert.That(face.rectTransform.anchoredPosition - frame.rectTransform.anchoredPosition,
                Is.EqualTo(new Vector2(25, -10)));
            Assert.That(frame.rectTransform.sizeDelta, Is.EqualTo(new Vector2(115, 100)));
            Assert.That(face.rectTransform.sizeDelta, Is.EqualTo(new Vector2(65, 86)));
            Assert.That(frame.transform.GetSiblingIndex(), Is.LessThan(face.transform.GetSiblingIndex()));
            Assert.That(face.raycastTarget || frame.raycastTarget, Is.False);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SailingFormationBlocksLeaderChangeWhilePreservingReorderingAndOrdinaryMazeLeaderChange()
        {
            yield return BootAndEnter();
            var sailing = Get<SailingMiniGame>();
            var scripts = Get<ScriptManager>();
            var menu = Get<MainMenu>();
            var player = Get<PlayerActorManager>();
            var team = Get<TeamManager>();
            var scenes = Get<SceneManager>();
            var states = Get<GameStateManager>();

            try
            {
                // Blocked path: PAL3 river sailing scene (m04/1) is SceneType.Maze,
                // menu is intentionally openable, reordering works, but leader switch must be blocked.
                sailing.Execute(new MiniGameStartSailingCommand(0, 0));
                Call(scripts, "ClearScripts");
                sailing.Update(0f);
                yield return Wait(() => sailing.CanOpenMenu, "sailing ready for menu");

                GameScene sailingScene = scenes.GetCurrentScene();
                Assert.That(sailingScene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
                Assert.That(sailing.IsRunning, Is.True);
                Assert.That(player.GetPlayerActorId(), Is.EqualTo(0));
                Assert.That(sailingScene.GetActorGameEntity(1).GetComponent<ActorController>().IsActive, Is.False);

                Pal3.Instance.Execute(new ToggleMainMenuRequest());
                yield return null;
                Assert.That(menu.IsOpen, Is.True);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(sailing.CanOpenMenu, Is.False, "CanOpenMenu is false in GameState.UI; guard must rely on IsRunning.");
                Assert.That(sailing.IsRunning, Is.True);

                menu.ShowNativeFormation((PlayerActorId)1);
                yield return null;

                Button sailingLeaderButton = View().Content.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "LineupLeaderButton");
                Assert.That(sailingLeaderButton.interactable, Is.False,
                    "Leader switch must be disabled while sailing.");
                sailingLeaderButton.onClick.Invoke();
                yield return null;
                Assert.That(player.GetPlayerActorId(), Is.EqualTo(0),
                    "Leader must remain actor 0 during sailing even if callback is invoked.");
                Assert.That(sailingScene.GetActorGameEntity(1).GetComponent<ActorController>().IsActive, Is.False,
                    "Teammate model must stay inactive and not spawn outside the boat during sailing.");

                // Reordering formation slots must stay available while sailing.
                ElementPosition sailingBefore = team.GetFormationPosition((PlayerActorId)1);
                ElementPosition sailingTarget = sailingBefore == ElementPosition.AllyWater
                    ? ElementPosition.AllyFire
                    : ElementPosition.AllyWater;
                string sailingSlotName = sailingTarget == ElementPosition.AllyWater ? "FormationSlot 水" : "FormationSlot 火";
                Button sailingSlot = View().Content.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == sailingSlotName);
                yield return Activate(sailingSlot, "mouse");
                Assert.That(team.GetFormationPosition((PlayerActorId)1), Is.EqualTo(sailingTarget),
                    "Formation slot reordering must stay usable during sailing.");

                menu.HideMenu();
                states.TryGoToState(GameState.Gameplay);
                yield return null;
                Assert.That(sailingScene.GetActorGameEntity(1).GetComponent<ActorController>().IsActive, Is.False);
                Call(sailing, "Stop");
                Assert.That(sailing.IsRunning, Is.False);

                // Normal path: ordinary PAL3 maze (m09/1) preserves both leader change and formation reordering.
                GameScene mazeScene = scenes.LoadScene("m09", "1");
                Call(scripts, "ClearScripts");
                Assert.That(mazeScene.GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
                Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
                var nav = mazeScene.GetTilemap().GetLayer(0);
                int tile = Array.FindIndex(nav.Tiles, item => item.IsWalkable());
                Assert.That(tile, Is.GreaterThanOrEqualTo(0));
                Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
                Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, tile % nav.Width, tile / nav.Width));
                Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
                states.TryGoToState(GameState.Gameplay);
                yield return null;

                menu.ShowMenu();
                menu.ShowNativeFormation((PlayerActorId)1);
                yield return null;

                Button mazeLeaderButton = View().Content.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == "LineupLeaderButton");
                Assert.That(mazeLeaderButton.interactable, Is.True,
                    "Ordinary maze formation must still allow changing the leader.");
                yield return Activate(mazeLeaderButton, "mouse");
                Assert.That(player.GetPlayerActorId(), Is.EqualTo(1),
                    "Ordinary maze leader switch must transfer control to the selected teammate.");
                Assert.That(mazeScene.GetActorGameEntity(1).GetComponent<ActorController>().IsActive, Is.True);

                ElementPosition mazeBefore = team.GetFormationPosition((PlayerActorId)1);
                ElementPosition mazeTarget = mazeBefore == ElementPosition.AllyThunder
                    ? ElementPosition.AllyEarth
                    : ElementPosition.AllyThunder;
                string mazeSlotName = mazeTarget == ElementPosition.AllyThunder ? "FormationSlot 雷" : "FormationSlot 土";
                Button mazeSlot = View().Content.GetComponentsInChildren<Button>(true)
                    .Single(button => button.name == mazeSlotName);
                yield return Activate(mazeSlot, "mouse");
                Assert.That(team.GetFormationPosition((PlayerActorId)1), Is.EqualTo(mazeTarget),
                    "Ordinary maze formation slot reordering must keep working after leader switch.");
            }
            finally
            {
                menu.HideMenu();
                Call(sailing, "Stop");
                Call(scripts, "ClearScripts");
                if (scenes.GetCurrentScene() != null)
                {
                    Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
                }

                states.TryGoToState(GameState.Gameplay);
            }
        }
#endif
    }
}
