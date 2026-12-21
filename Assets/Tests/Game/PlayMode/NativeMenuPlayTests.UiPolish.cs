// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.TestTools;
    using UnityEngine.UI;
    using Object = UnityEngine.Object;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SavePointFocusSurvivesServiceEntryAndWarmReopen()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            int group = (int)Field(menu, "_nativeSaveGroup");
            int selected = (int)Field(menu, "_nativeSelectedSaveSlot");
            var pad = CreateTestDevice<Gamepad>();
            try
            {
                // Use the existing hidden view. Opening a party menu changes Gameplay to UI.
                View().Execute(new ActiveInputDeviceChangedNotification(pad));
                menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 4);
                menu.GetType().GetField("_nativeSelectedSaveSlot", Members).SetValue(menu, 42);
                for (int i = 0; i < 2; i++)
                {
                    Assert.That(menu.TryOpenSavingPointMenu(), Is.True);
                    yield return WaitForSaveRows();
                    Assert.That(EventSystem.current.currentSelectedGameObject?.name, Is.EqualTo("SaveSlot_42"));
                    menu.CloseServiceMenu();
                    yield return null;
                }
            }
            finally
            {
                if (menu.IsServiceMenuOpen)
                    menu.CloseServiceMenu();
                InputSystem.RemoveDevice(pad);
                menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, group);
                menu.GetType().GetField("_nativeSelectedSaveSlot", Members).SetValue(menu, selected);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SaveListRapidPageChangesDiscardOldResultsAndArrowsMoveOneRow()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            int group = (int)Field(menu, "_nativeSaveGroup");
            int selected = (int)Field(menu, "_nativeSelectedSaveSlot");
            try
            {
                menu.ShowMenu();
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 0);
                var old = View().Content;
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 3);
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 4);
                var list = View().Content.GetComponentsInChildren<ScrollRect>().Single(scroll => scroll.name == "Save slots");
                Button[] cards = list.content.GetComponentsInChildren<Button>();
                Assert.That(cards.All(button => !button.enabled && !button.interactable), Is.True);
                yield return WaitForSaveRows();
                Assert.That(old == null || !old.gameObject.activeInHierarchy, Is.True);
                Assert.That(cards.Select(button => button.name), Is.EqualTo(Enumerable.Range(40, 10).Select(i => $"SaveSlot_{i}")));
                Assert.That(cards.All(button => button.transform.Find("SlotNumber").GetComponent<TextMeshProUGUI>().text == button.name[9..]), Is.True);
                float height = ((RectTransform)cards[0].transform).rect.height;
                Button down = list.GetComponentsInChildren<Button>().Single(button => button.name == "ScrollDown");
                Button up = list.GetComponentsInChildren<Button>().Single(button => button.name == "ScrollUp");
                using (var sounds = new OperationFeedbackSoundProbe())
                {
                    list.verticalNormalizedPosition = 1f;
                    yield return Activate(down, "touch");
                    sounds.ExpectOnce("wa016");
                    Assert.That(list.content.anchoredPosition.y, Is.EqualTo(height).Within(.5f));
                    yield return Activate(up, "mouse");
                    sounds.ExpectOnce("wa016");
                    Assert.That(list.content.anchoredPosition.y, Is.EqualTo(0f).Within(.5f));
                    yield return Activate(up, "mouse");
                    sounds.ExpectOnce("wa004");
                    list.verticalNormalizedPosition = 0f;
                    yield return Activate(down, "touch");
                    sounds.ExpectOnce("wa004");
                }
                menu.HideMenu();
                menu.ShowInitView();
                yield return null;
                Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 0);
                // Title lookup may replace the whole panel with automatic history.
                yield return WaitForSaveRows();
                if (View().Title == "自动存档")
                {
                    yield return Activate(ButtonFor("读取进度"), "touch");
                    yield return WaitForSaveRows();
                }
#if PAL3
                Rect back = GetStageRect((RectTransform)ButtonFor("返回").transform);
                Rect settings = GetStageRect((RectTransform)ButtonFor("设置").transform);
                Rect import = GetStageRect((RectTransform)ButtonFor("导入存档").transform);
                Assert.That(back.xMin - settings.xMax, Is.EqualTo(8f).Within(.5f));
                Assert.That(settings.xMin - import.xMax, Is.EqualTo(8f).Within(.5f));
#endif
                yield return Activate(ButtonFor("返回"), "touch");
                yield return null;
                Assert.That(View().Content.GetComponentsInChildren<ScrollRect>().Any(scroll => scroll.name == "Save slots"), Is.False);
            }
            finally
            {
                menu.HideMenu();
                menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, group);
                menu.GetType().GetField("_nativeSelectedSaveSlot", Members).SetValue(menu, selected);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator TitleLoadOpensTheNewestSaveGroup()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
#if PAL3
            var maze = LoadMazeWithoutCombatNpcs("m02", "1");
            PositionForSavingPoint(maze, 3f, 4f);
#endif
            var current = Get<Scene.SceneManager>().GetCurrentScene();
            var location = current.GetSceneInfo();
            var savedPosition = current.GetActorGameEntity(0).Transform.Position;
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var slots = (SaveSlotStore)Field(saves, "_slots");
            File.SetLastWriteTimeUtc(slots.GetSlotPath(99), DateTime.UtcNow.AddMinutes(1));
            File.Copy(slots.GetSlotPath(99), slots.GetSlotPath(0));
            File.SetLastWriteTimeUtc(slots.GetSlotPath(0), DateTime.UtcNow.AddMinutes(2));
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && View().Title == "标题", "title menu ready");
            // A modal picker must hold the page, and subsequent manual
            // selection must win even when a newer group has been found.
            ButtonFor("旧的回忆").onClick.Invoke();
            var group = (CanvasGroup)Field(menu, "_mainMenuCanvasGroup");
            var page = View().Content;
            group.interactable = false;
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(View().Content, Is.SameAs(page));
            Assert.That(group.interactable, Is.False);
            group.interactable = true;
            var back = ButtonFor("返回");
            EventSystem.current.SetSelectedGameObject(back.gameObject);
            yield return WaitForSaveRows();
            Assert.That(View().Content, Is.SameAs(page));
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(back.gameObject));
            back.onClick.Invoke();
            yield return Wait(() => View().Title == "标题", "return from save browser");
            yield return Activate(ButtonFor("旧的回忆"), "mouse");
            yield return WaitForSaveRows();
            Assert.That(Field(menu, "_nativeSaveGroup"), Is.EqualTo(9));
            Assert.That(Field(menu, "_nativeSelectedSaveSlot"), Is.EqualTo(99));
            var row = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
            var mouse = CreateTestDevice<Mouse>();
            try
            {
                Vector2 point = ScreenCenter((RectTransform)row.transform);
                // Timestamp the click pair before loading blocks the main thread.
                double time = Time.realtimeSinceStartupAsDouble;
                foreach (ushort buttons in new ushort[] { 0, 1, 0, 1, 0 })
                {
                    InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = buttons }, time);
                    time += .01;
                    yield return null;
                }
                yield return Wait(() => !saves.IsRestoring, "title double-click load");
                yield return new WaitForSecondsRealtime(.5f);
                var restored = Get<Scene.SceneManager>().GetCurrentScene();
                Assert.That(restored.GetSceneInfo().Is(location.CityName, location.SceneName), Is.True);
                Assert.That(Vector3.Distance(restored.GetActorGameEntity(0).Transform.Position, savedPosition), Is.LessThan(.05f));
                Assert.That(menu.IsOpen, Is.False);
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GamepadLoadDoesNotConsumeMouseClickAfterUnrelatedRelease()
        {
            yield return BootAndEnter();
            using var files = new SceneStorageSlotScope(allowMazeSaving: true);
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveGameStateToSlot(99), Is.True);
            var store = (SaveSlotStore)Field(saves, "_slots");
            File.SetLastWriteTimeUtc(store.GetSlotPath(99), DateTime.UtcNow.AddMinutes(1));
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen && View().Title == "标题", "title menu ready");
            var mouse = CreateTestDevice<Mouse>();
            var pad = CreateTestDevice<Gamepad>();
            try
            {
#if PAL3
                ButtonFor("把臂同游").Select();
#elif PAL3A
                ButtonFor("游戏信息").Select();
#endif
                // Releasing the horizontal axis of Up-Left after Submit still means Up.
                var up = new GamepadState { leftStick = new Vector2(-.63f, .75f) };
                InputSystem.QueueStateEvent(pad, up);
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(ButtonFor("旧的回忆").gameObject));
                InputSystem.QueueStateEvent(pad, up.WithButton(GamepadButton.South));
                yield return null;
                up.leftStick = new Vector2(-.4f, .73f);
                InputSystem.QueueStateEvent(pad, up.WithButton(GamepadButton.South));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return WaitForSaveRows();
                Assert.That(EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("SaveSlot_99"));

                Vector2 point = new(5, 5);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                var row = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
                EventSystem.current.SetSelectedGameObject(row.gameObject);
                yield return null;
                double time = Time.realtimeSinceStartupAsDouble;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 0 }, time);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South), time + .001);
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(menu.IsOpen, Is.False);
                var gameplay = Get<GamePlay.PlayerGamePlayManager>();
                Assert.That(gameplay.ConsumeLoadDoubleClick(mouse, point, time + .15), Is.False);
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(pad);
            }
        }

        [TestCase(AttributeImpactType.Absolute, 12, "精+12")]
        [TestCase(AttributeImpactType.Percentage, -10, "精-10%")]
        [TestCase(AttributeImpactType.IncreaseMax, 8, "精上限+8")]
        [TestCase(AttributeImpactType.RecoverToMax, 0, "精全满")]
        public void HealingTargetImpactUnits(AttributeImpactType type, int value, string expected)
        {
            var impact = new AttributeImpact { Type = type, Value = (short)value };
            Assert.That(MainMenu.NativeAttributeImpact("精", impact), Is.EqualTo(expected));
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator HealingTargetServiceDetailsPreservePercentageUnits()
        {
            yield return BootAndEnter();
            Assert.That(Get<InventoryManager>().TryGetItemInfo(6208, out var elixir), Is.True);
            Assert.That(MainMenu.NativeServiceItemDetails(elixir).Stats, Does.Contain("神+100%"));
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator UiPolishSystemSaveLoadLayoutAndAtlasIsolation()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            SaveManager saves = Get<SaveManager>();
            bool previousAutoSave = saves.IsAutoSaveEnabled;
            saves.IsAutoSaveEnabled = false;
            try
            {
                menu.ShowMenu();
                bool canSave = saves.CanSave();
                Call(menu, "ShowNativeSaveSlots", false);
                yield return WaitForSaveRows();
                AssertSystemLayoutInvariants(expectSaveMode: canSave);

                if (canSave)
                {
#if PAL3
                    AssertSelectedTab("存储进度");
#elif PAL3A
                    AssertSelectedTab("储存进度");
#endif
                }
                // Exercise real mouse switch to Load mode and Settings round-trip.
                yield return Activate(ButtonFor("读取进度"), "mouse");
                yield return WaitForSaveRows();
                AssertSystemLayoutInvariants(expectSaveMode: false);
                AssertSelectedTab("读取进度");

                void AssertSelectedTab(string label)
                {
                    var button = ButtonFor(label);
                    Assert.That(button.spriteState.highlightedSprite, Is.SameAs(button.image.sprite));
                    Assert.That(button.spriteState.selectedSprite, Is.SameAs(button.image.sprite));
                }

                yield return Activate(ButtonFor("设置"), "mouse");
                yield return null;
                Assert.That(ButtonFor("关闭设置"), Is.Not.Null);
                yield return Activate(ButtonFor("关闭设置"), "pad");
                yield return WaitForSaveRows();
                AssertSystemLayoutInvariants(expectSaveMode: false);
            }
            finally
            {
                saves.IsAutoSaveEnabled = previousAutoSave;
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiPolishInventoryAndEquipmentListGeometryAndLayering()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            InventoryManager inventory = Get<InventoryManager>();
            PlayerProgressManager progress = Get<PlayerProgressManager>();
            PlayerActorId actor = Get<TeamManager>().GetActorsInTeam().First();

            List<int> healingItems = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(info => info.Type == ItemType.Healing)
                .Select(info => (int)info.Id)
                .Take(3)
                .ToList();
            Assert.That(healingItems.Count, Is.GreaterThanOrEqualTo(2), "Need at least two real healing items.");

            int highCountItem = healingItems[0];
            int secondItem = healingItems[1];
            int beforeHigh = inventory.GetQuantity(highCountItem);
            int beforeSecond = inventory.GetQuantity(secondItem);
            int addedHigh = Math.Max(0, 99 - beforeHigh);
            int addedSecond = beforeSecond > 0 ? 0 : 1;

#if PAL3
            // The selected medicine must be usable for the normal ink check.
            int hp = progress.GetCurrentAttributes((int)actor)[(int)ActorAttributeType.Hp];
#endif
            try
            {
#if PAL3
                progress.Execute(new ActorSetAttributeValueCommand((int)actor, (int)ActorAttributeType.Hp, 1));
#endif
                if (addedHigh > 0)
                {
                    inventory.TryAdd(highCountItem, addedHigh);
                }

                if (addedSecond > 0)
                {
                    inventory.TryAdd(secondItem, addedSecond);
                }

                menu.ShowMenu();
                menu.ShowNativeInventory(category: 0, page: 0, selected: highCountItem);
                yield return null;
                AssertListGeometryInvariants("ItemScroll", "ItemRow ", highCountItem, expectedCount: 99);

                // Select second row via mouse and verify highlight toggles cleanly behind GridArt.
                yield return Activate(NamedRow("ItemRow " + secondItem), "mouse");
                yield return null;
                AssertRowHighlightExclusive("ItemRow ", secondItem);

                // Shared Equipment list consumer must satisfy the same geometry and layering invariants.
                int weapon = Get<GameResourceProvider>().GetGameItemInfos().Values
                    .Select(info => (int)info.Id)
                    .First(id => progress.CanEquip((int)actor, EquipmentSlot.Weapon, id));
                int beforeWeapon = inventory.GetQuantity(weapon);
                int addedWeapon = beforeWeapon > 0 ? 0 : 1;
                try
                {
                    if (addedWeapon > 0)
                    {
                        inventory.TryAdd(weapon, addedWeapon);
                    }

                    menu.ShowNativeEquipment(actor, EquipmentSlot.Weapon, selected: weapon);
                    yield return null;
                    AssertListGeometryInvariants("EquipScroll", "EquipRow ", weapon, expectedCount: inventory.GetQuantity(weapon));
                }
                finally
                {
                    if (addedWeapon > 0)
                    {
                        inventory.TryTake(weapon, addedWeapon);
                    }
                }
            }
            finally
            {
#if PAL3
                progress.Execute(new ActorSetAttributeValueCommand((int)actor, (int)ActorAttributeType.Hp, hp));
#endif
                if (addedHigh > 0)
                {
                    inventory.TryTake(highCountItem, addedHigh);
                }

                if (addedSecond > 0)
                {
                    inventory.TryTake(secondItem, addedSecond);
                }

                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiPolishPartyRightSidebarMedallionAlignmentAndSemantics()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            PlayerProgressManager progress = Get<PlayerProgressManager>();
            PlayerActorId actor = Get<TeamManager>().GetActorsInTeam().First();
            int actorId = (int)actor;

            int[] beforeCur = progress.GetCurrentAttributes(actorId).ToArray();
            int[] max = progress.GetMaximumAttributes(actorId);
            int targetJing = Math.Max(1, Mathf.RoundToInt(max[0] * 0.65f));
            int targetQi = Math.Max(1, Mathf.RoundToInt(max[1] * 0.40f));
            int targetShen = Math.Max(1, Mathf.RoundToInt(max[2] * 0.85f));

            try
            {
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 0, targetJing));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 1, targetQi));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 2, targetShen));

                menu.ShowMenu();
                menu.ShowNativeParty(actorId);
                yield return null;
                AssertPartySidebarInvariants(actorId, targetJing, max[0], targetQi, max[1], targetShen, max[2]);

                menu.ShowNativeInventory();
                yield return null;
                AssertPartySidebarInvariants(actorId, targetJing, max[0], targetQi, max[1], targetShen, max[2]);

                menu.ShowNativeEquipment(actor, EquipmentSlot.Weapon);
                yield return null;
                AssertPartySidebarInvariants(actorId, targetJing, max[0], targetQi, max[1], targetShen, max[2]);

                // Scoped formal-API party swap to verify the 5th character's vertical sidebar nameplate too
                // (PAL3: ChangQing / 长卿; PAL3A: LeiYuanGe / 雷元戈).
                TeamManager teamManager = Get<TeamManager>();
                IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
#if PAL3
                const PlayerActorId fifthActor = PlayerActorId.ChangQing;
#elif PAL3A
                const PlayerActorId fifthActor = PlayerActorId.LeiYuanGe;
#endif
                if (!teamManager.IsActorInTeam(fifthActor) && initialTeam.Count > 1)
                {
                    PlayerActorId swappedOut = initialTeam[initialTeam.Count - 1];
                    var savedSlot = teamManager.GetFormationPosition(swappedOut);
                    try
                    {
                        teamManager.RemoveActor(swappedOut);
                        teamManager.AddActor(fifthActor);
                        Assert.That(teamManager.IsActorInTeam(fifthActor), Is.True,
                            $"Formal TeamManager.AddActor must place 5th actor '{fifthActor}' into party.");
                        menu.ShowNativeParty((int)fifthActor);
                        yield return null;
                        AssertSidebarNameCenteringInvariants(teamManager.GetActorsInTeam());
                    }
                    finally
                    {
                        teamManager.RemoveActor(fifthActor);
                        teamManager.AddActor(swappedOut);
                        teamManager.TrySetFormationPosition(swappedOut, savedSlot);
                    }
                }
            }
            finally
            {
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 0, beforeCur[0]));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 1, beforeCur[1]));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 2, beforeCur[2]));
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator UiPolishCaptureBothResolutionsNormalOverlay()
        {
            Assert.That(Application.isBatchMode, Is.False,
                "Real normal ScreenSpaceOverlay GameView capture requires a visible non-batch QA Unity GameView.");
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            InventoryManager inventory = Get<InventoryManager>();
            PlayerProgressManager progress = Get<PlayerProgressManager>();
            PlayerActorId actor = Get<TeamManager>().GetActorsInTeam().First();
            int actorId = (int)actor;

            List<int> healingItems = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(info => info.Type == ItemType.Healing)
                .Select(info => (int)info.Id)
                .Take(4)
                .ToList();
            Assert.That(healingItems.Count, Is.GreaterThanOrEqualTo(2));

            int firstItem = healingItems[0];
            int beforeFirst = inventory.GetQuantity(firstItem);
            int addedFirst = Math.Max(0, 99 - beforeFirst);
            var extraAdded = new List<(int id, int qty)>();
            int[] beforeCur = progress.GetCurrentAttributes(actorId).ToArray();
            int[] max = progress.GetMaximumAttributes(actorId);
            SaveManager saves = Get<SaveManager>();
            bool canSave = saves.CanSave();

            try
            {
                if (addedFirst > 0)
                {
                    inventory.TryAdd(firstItem, addedFirst);
                }

                for (int i = 1; i < healingItems.Count; i++)
                {
                    int id = healingItems[i];
                    if (inventory.GetQuantity(id) <= 0)
                    {
                        inventory.TryAdd(id, i + 2);
                        extraAdded.Add((id, i + 2));
                    }
                }

                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 0, Math.Max(1, Mathf.RoundToInt(max[0] * 0.72f))));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 1, Math.Max(1, Mathf.RoundToInt(max[1] * 0.45f))));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 2, Math.Max(1, Mathf.RoundToInt(max[2] * 0.88f))));
                menu.ShowMenu();

                Vector2Int[] sizes =
                {
                    new Vector2Int(800, 600),
                    new Vector2Int(1280, 720),
                };

                foreach (Vector2Int size in sizes)
                {
                    Action restoreSize = SetRenderSize(size);
                    try
                    {
                        yield return WaitForRenderSize(size);

                        Call(menu, "ShowNativeSaveSlots", false);
                        yield return null;
                        yield return null;
                        AssertSystemLayoutInvariants(expectSaveMode: canSave);
                        yield return CaptureNormalOverlayFrame(size, "system-save");

                        Call(menu, "ShowNativeSaveSlots", true);
                        yield return null;
                        yield return null;
                        AssertSystemLayoutInvariants(expectSaveMode: false);
                        yield return CaptureNormalOverlayFrame(size, "system-load");

                        menu.ShowNativeInventory(category: 0, page: 0, selected: firstItem);
                        yield return null;
                        yield return null;
                        AssertListGeometryInvariants("ItemScroll", "ItemRow ", firstItem, expectedCount: 99);
                        yield return CaptureNormalOverlayFrame(size, "inventory");

                        menu.ShowNativeParty(actorId);
                        yield return null;
                        yield return null;
                        AssertPartySidebarInvariants(
                            actorId,
                            progress.GetCurrentAttributes(actorId)[0], max[0],
                            progress.GetCurrentAttributes(actorId)[1], max[1],
                            progress.GetCurrentAttributes(actorId)[2], max[2]);
                        yield return CaptureNormalOverlayFrame(size, "party-status");
                    }
                    finally
                    {
                        restoreSize();
                    }
                }
            }
            finally
            {
                if (addedFirst > 0)
                {
                    inventory.TryTake(firstItem, addedFirst);
                }

                foreach ((int id, int qty) in extraAdded)
                {
                    inventory.TryTake(id, qty);
                }

                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 0, beforeCur[0]));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 1, beforeCur[1]));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 2, beforeCur[2]));
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiPolishUnityTmpFontIdentityAndReadabilityFit()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();

            try
            {
                // Removed TFT bitmap template must no longer exist in Resources.
                Assert.That(Resources.Load<Material>("UI/Pal3NativeBitmapFontTemplate"), Is.Null,
                    "Removed TFT bitmap template material must not remain in Resources.");

                TMP_FontAsset configuredMenuFont = GetConfiguredProjectMenuFont(menu);
                Assert.That(configuredMenuFont, Is.Not.Null, "MainMenu must carry the project's configured Unity TMP font.");
                Assert.That(configuredMenuFont.name, Is.EqualTo("LXGWWenKai-Regular SDF"),
                    "Configured project menu font must be the existing project Unity TMP SDF asset.");
                Assert.That(configuredMenuFont.material, Is.Not.Null);
                Assert.That(configuredMenuFont.material.shader, Is.Not.Null);
                Assert.That(configuredMenuFont.material.shader.name, Is.EqualTo("TextMeshPro/Distance Field"),
                    "Configured project menu font must render with Unity TMP SDF shader, not TFT bitmap shader.");

                menu.ShowMenu();
                menu.ShowNativeInventory();
                yield return null;

                NativeMenuView view = View();
                TMP_FontAsset viewFont = (TMP_FontAsset)Field(view, "_font");
                Assert.That(ReferenceEquals(viewFont, configuredMenuFont), Is.True,
                    "NativeMenuView must bind the exact configured project TMP_FontAsset instance.");

                // Verify normal requested font sizes are honored without legacy 12/16/20 bitmap tier snapping.
                foreach (int requestedSize in new[] { 12, 13, 14, 15, 16, 17, 18, 20 })
                {
                    TextMeshProUGUI probe = view.Text(
                        $"UnityTmpSizeProbe_{requestedSize}",
                        "景天 98000 文 · 止血草 99/99",
                        new Rect(16f, 16f, 360f, 36f),
                        requestedSize,
                        Color.white);
                    AssertConfiguredUnityTmpFontActive(probe, expectedFontSize: requestedSize);
                    Assert.That(probe.isTextTruncated, Is.False,
                        $"Unity TMP probe at requested size {requestedSize}pt must render cleanly without truncation.");
                    Assert.That(probe.textInfo.characterCount, Is.GreaterThan(0));
                    Assert.That(probe.mesh, Is.Not.Null);
                    Assert.That(probe.mesh.vertexCount, Is.GreaterThan(0),
                        $"Unity TMP probe at requested size {requestedSize}pt must emit non-empty mesh geometry.");
                }

                // Verify every active visible text label on Inventory uses the configured Unity TMP font (zero Pal3NativeBitmap remnants).
                TextMeshProUGUI[] activeLabels = view.Content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Where(label => label.gameObject.activeInHierarchy && !string.IsNullOrEmpty(label.text))
                    .ToArray();
                Assert.That(activeLabels, Is.Not.Empty);
                foreach (TextMeshProUGUI label in activeLabels)
                {
                    Assert.That(ReferenceEquals(label.font, configuredMenuFont), Is.True,
                        $"Active NativeMenus label '{label.name}' must use the configured project Unity TMP font.");
                    Assert.That(label.font.name, Does.Not.StartWith("Pal3NativeBitmap"));
                    Assert.That(label.font.material.shader.name, Does.Not.Contain("Bitmap"));
                }
            }
            finally
            {
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiPolishDynamicScrollbarThumbAndOverflowInventoryScroll()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            InventoryManager inventory = Get<InventoryManager>();

            List<int> healingItems = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(info => info.Type == ItemType.Healing)
                .Select(info => (int)info.Id)
                .Take(15)
                .ToList();
            Assert.That(healingItems.Count, Is.GreaterThan(12), "Need >12 real healing items to verify inventory scrollbar thumb and scrolling.");

            var addedItems = new List<(int id, int qty)>();
            try
            {
                // Part 1: Dynamic SetScrollContentHeight false -> true -> false on both standard and alwaysShowScrollbarTrack scroll views.
                menu.ShowMenu();
                NativeMenuView view = View();
                view.Begin("Dynamic Scrollbar Verification", null);
                ScrollRect dynamicScroll = view.Scroll("DynamicDesc", new Rect(40f, 80f, 220f, 110f), 110f, focusScrollbar: true);
                ScrollRect fixedTrackScroll = view.Scroll("FixedTrackList", new Rect(300f, 80f, 260f, 180f), 180f, alwaysShowScrollbarTrack: true);
                view.Complete();
                yield return null;

                GameObject dynamicBar = dynamicScroll.verticalScrollbar.transform.parent.gameObject;
                GameObject dynamicHandle = dynamicScroll.verticalScrollbar.handleRect.gameObject;
                GameObject fixedBar = fixedTrackScroll.verticalScrollbar.transform.parent.gameObject;
                GameObject fixedHandle = fixedTrackScroll.verticalScrollbar.handleRect.gameObject;

                Assert.That(dynamicBar.activeInHierarchy, Is.False);
                Assert.That(dynamicHandle.activeSelf, Is.False);
                Assert.That(fixedBar.activeInHierarchy, Is.True, "alwaysShowScrollbarTrack must keep track visible when non-scrollable.");
                Assert.That(fixedHandle.activeInHierarchy, Is.False, "Non-scrollable fixed track must keep thumb hidden.");

                view.SetScrollContentHeight(dynamicScroll, 320f);
                view.SetScrollContentHeight(fixedTrackScroll, 420f);
                yield return null;

                Assert.That(dynamicBar.activeInHierarchy, Is.True);
                Assert.That(dynamicScroll.verticalScrollbar.interactable, Is.True);
                Assert.That(dynamicHandle.activeInHierarchy, Is.True, "Growing dynamic content must activate scroll thumb handle.");
                Assert.That(fixedBar.activeInHierarchy, Is.True);
                Assert.That(fixedTrackScroll.verticalScrollbar.interactable, Is.True);
                Assert.That(fixedHandle.activeInHierarchy, Is.True, "Growing fixed-track content must activate scroll thumb handle.");

                view.SetScrollContentHeight(dynamicScroll, 110f);
                view.SetScrollContentHeight(fixedTrackScroll, 180f);
                yield return null;

                Assert.That(dynamicBar.activeInHierarchy, Is.False);
                Assert.That(dynamicScroll.verticalScrollbar.interactable, Is.False);
                Assert.That(dynamicHandle.activeSelf, Is.False, "Shrinking dynamic content must hide scroll thumb handle again.");
                Assert.That(fixedBar.activeInHierarchy, Is.True, "alwaysShowScrollbarTrack must remain visible after shrinking back.");
                Assert.That(fixedTrackScroll.verticalScrollbar.interactable, Is.False);
                Assert.That(fixedHandle.activeInHierarchy, Is.False, "Shrinking fixed-track content must hide thumb while keeping track.");

                // Part 2: Real NativeDescription growth/shrink via Inventory DetailDesc and real >12 item inventory list scrolling.
                for (int i = 0; i < healingItems.Count; i++)
                {
                    int id = healingItems[i];
                    if (inventory.GetQuantity(id) <= 0)
                    {
                        inventory.TryAdd(id, i + 1);
                        addedItems.Add((id, i + 1));
                    }
                }

                menu.ShowNativeInventory(category: 0, page: 0, selected: healingItems[0]);
                yield return null;

                Transform content = View().Content;
                ScrollRect itemScroll = content.GetComponentsInChildren<ScrollRect>(true)
                    .Single(scroll => scroll.gameObject.name == "ItemScroll");
                Assert.That(itemScroll.verticalScrollbar, Is.Not.Null);
                Assert.That(itemScroll.verticalScrollbar.interactable, Is.True);
                Assert.That(itemScroll.verticalScrollbar.handleRect.gameObject.activeInHierarchy, Is.True,
                    "Inventory with >12 items must display an active draggable scrollbar thumb.");
                Assert.That(itemScroll.viewport.GetComponent<RectMask2D>(), Is.Not.Null,
                    "Inventory viewport must retain RectMask2D clipping for additive selection highlights.");

                var icons = itemScroll.content.GetComponentsInChildren<RawImage>()
                    .Where(image => image.name.StartsWith("Item ", StringComparison.Ordinal)).ToArray();
                Assert.That(icons.Length, Is.GreaterThan(12));
                yield return Wait(() => icons[0].texture != null, "first visible model thumbnail");
                Assert.That(icons.Last().texture, Is.Null, "Off-screen thumbnails should wait for scrolling.");
                itemScroll.verticalNormalizedPosition = 0f;
                yield return Wait(() => icons.Last().texture != null, "last model thumbnail after scrolling");
                itemScroll.verticalNormalizedPosition = 1f;
                yield return null;

                Button scrollDown = itemScroll.transform.Find("Scrollbar/ScrollDown").GetComponent<Button>();
                Button scrollUp = itemScroll.transform.Find("Scrollbar/ScrollUp").GetComponent<Button>();
                Assert.That(scrollDown.interactable, Is.True);
                Assert.That(scrollUp.interactable, Is.True);

                float initialOffset = itemScroll.content.anchoredPosition.y;
                yield return Activate(scrollDown, "mouse");
                yield return null;
                float scrolledOffset = itemScroll.content.anchoredPosition.y;
                Assert.That(scrolledOffset, Is.GreaterThan(initialOffset + 10f),
                    "Clicking ScrollDown on >12 item inventory must advance scroll content.");
                Assert.That(itemScroll.verticalNormalizedPosition, Is.LessThan(0.99f));

                yield return Activate(scrollUp, "mouse");
                yield return null;
                Assert.That(itemScroll.content.anchoredPosition.y, Is.LessThan(scrolledOffset),
                    "Clicking ScrollUp must scroll inventory back upward.");

                // Exercise real DetailDesc dynamic resize transition false -> true -> false.
                ScrollRect descScroll = content.GetComponentsInChildren<ScrollRect>(true)
                    .Single(scroll => scroll.gameObject.name == "DetailDesc scroll");
                TextMeshProUGUI detailDesc = descScroll.content.GetComponentInChildren<TextMeshProUGUI>(true);
                detailDesc.text = "短说明。";
                Call(menu, "ResizeNativeDescription", detailDesc, descScroll);
                yield return null;
                Assert.That(descScroll.verticalScrollbar.handleRect.gameObject.activeInHierarchy, Is.False);

                detailDesc.text = string.Join("\n", Enumerable.Repeat("这是一段较长的物品说明，用于验证动态说明框溢出时滑块正确显示并可滚动。", 8));
                Call(menu, "ResizeNativeDescription", detailDesc, descScroll);
                yield return null;
                Assert.That(descScroll.verticalScrollbar.transform.parent.gameObject.activeInHierarchy, Is.True);
                Assert.That(descScroll.verticalScrollbar.handleRect.gameObject.activeInHierarchy, Is.True,
                    "Overflowing DetailDesc must reveal scrollbar thumb handle.");

                detailDesc.text = "短说明。";
                Call(menu, "ResizeNativeDescription", detailDesc, descScroll);
                yield return null;
                Assert.That(descScroll.verticalScrollbar.handleRect.gameObject.activeSelf, Is.False);
            }
            finally
            {
                foreach ((int id, int qty) in addedItems)
                {
                    inventory.TryTake(id, qty);
                }

                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiPolishStatusElementsAndSkillsFixedBoxes()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            PlayerActorId actor = Get<TeamManager>().GetActorsInTeam().First();
            int actorId = (int)actor;

            try
            {
                menu.ShowMenu();
                menu.ShowNativeParty(actorId);
                yield return null;
                AssertStatusFiveElementInvariants(actorId);

                menu.ShowNativeSkills(actor);
                yield return null;
                Transform content = View().Content;
                TextMeshProUGUI topVitals = content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Single(label => label.gameObject.name == "SkillTopVitals");
                AssertConfiguredUnityTmpFontActive(topVitals, expectedFontSize: 13f, minAutoSize: 11f);
                topVitals.ForceMeshUpdate();
                Assert.That(topVitals.isTextTruncated, Is.False, "SkillTopVitals must not truncate.");
                Assert.That(topVitals.textInfo.lineCount, Is.LessThanOrEqualTo(1));
                Assert.That(topVitals.textBounds.size.x, Is.LessThanOrEqualTo(topVitals.rectTransform.rect.width + 0.5f));

                // Verify common late-game vitals width stays strictly inside SkillTopVitals box without truncation.
                // Note: with enableAutoSizing=true, preferredWidth reports fontSizeMax width; textBounds.size.x reports actual rendered width.
                string previousVitals = topVitals.text;
                topVitals.text = "精 9999/9999   气 100/100   神 999/999";
                topVitals.ForceMeshUpdate();
                Assert.That(topVitals.isTextTruncated, Is.False, "Late-game SkillTopVitals must fit without truncation.");
                Assert.That(topVitals.textInfo.lineCount, Is.LessThanOrEqualTo(1));
                Assert.That(topVitals.textBounds.size.x, Is.LessThanOrEqualTo(topVitals.rectTransform.rect.width + 0.5f));
                Assert.That(topVitals.fontSize, Is.GreaterThanOrEqualTo(11.5f),
                    "Auto-sized late-game SkillTopVitals must stay clearly readable (>= 11.5pt).");
                topVitals.text = previousVitals;

                foreach (string detailName in new[] { "SkillDetailType", "SkillDetailMastery", "SkillDetailCost" })
                {
                    TextMeshProUGUI detail = content.GetComponentsInChildren<TextMeshProUGUI>(true)
                        .Single(label => label.gameObject.name == detailName);
                    AssertConfiguredUnityTmpFontActive(detail, expectedFontSize: 13f);
                    detail.ForceMeshUpdate();
                    Assert.That(detail.isTextTruncated, Is.False, $"Skills fixed box '{detailName}' must not truncate.");
                }
            }
            finally
            {
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator UiPolishCaptureControlledUiCameraRender()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            InventoryManager inventory = Get<InventoryManager>();
            PlayerProgressManager progress = Get<PlayerProgressManager>();
            PlayerActorId actor = Get<TeamManager>().GetActorsInTeam().First();
            int actorId = (int)actor;

            List<int> healingItems = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(info => info.Type == ItemType.Healing)
                .Select(info => (int)info.Id)
                .Take(4)
                .ToList();
            Assert.That(healingItems.Count, Is.GreaterThanOrEqualTo(2));

            int firstItem = healingItems[0];
            int beforeFirst = inventory.GetQuantity(firstItem);
            int addedFirst = Math.Max(0, 99 - beforeFirst);
            var extraAdded = new List<(int id, int qty)>();
            int[] beforeCur = progress.GetCurrentAttributes(actorId).ToArray();
            int[] max = progress.GetMaximumAttributes(actorId);
            SaveManager saves = Get<SaveManager>();
            bool canSave = saves.CanSave();

            try
            {
                if (addedFirst > 0)
                {
                    inventory.TryAdd(firstItem, addedFirst);
                }

                for (int i = 1; i < healingItems.Count; i++)
                {
                    int id = healingItems[i];
                    if (inventory.GetQuantity(id) <= 0)
                    {
                        inventory.TryAdd(id, i + 2);
                        extraAdded.Add((id, i + 2));
                    }
                }

                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 0, Math.Max(1, Mathf.RoundToInt(max[0] * 0.72f))));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 1, Math.Max(1, Mathf.RoundToInt(max[1] * 0.45f))));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 2, Math.Max(1, Mathf.RoundToInt(max[2] * 0.88f))));
                menu.ShowMenu();

                Vector2Int[] sizes =
                {
                    new Vector2Int(800, 600),
                    new Vector2Int(1280, 720),
                };

                foreach (Vector2Int size in sizes)
                {
                    Call(menu, "ShowNativeSaveSlots", false);
                    yield return MovePointerToNeutralStagePoint(new Vector2(2f, 2f));
                    AssertSystemLayoutInvariants(expectSaveMode: canSave);
                    CaptureControlledUiCameraFrame(size, "system-save");

                    Call(menu, "ShowNativeSaveSlots", true);
                    yield return MovePointerToNeutralStagePoint(new Vector2(2f, 2f));
                    AssertSystemLayoutInvariants(expectSaveMode: false);
                    CaptureControlledUiCameraFrame(size, "system-load");

                    menu.ShowNativeInventory(category: 0, page: 0, selected: firstItem);
                    yield return MovePointerToNeutralStagePoint(new Vector2(2f, 2f));
                    AssertListGeometryInvariants("ItemScroll", "ItemRow ", firstItem, expectedCount: 99);
                    CaptureControlledUiCameraFrame(size, "inventory");

                    menu.ShowNativeParty(actorId);
                    yield return MovePointerToNeutralStagePoint(new Vector2(2f, 2f));
                    AssertPartySidebarInvariants(
                        actorId,
                        progress.GetCurrentAttributes(actorId)[0], max[0],
                        progress.GetCurrentAttributes(actorId)[1], max[1],
                        progress.GetCurrentAttributes(actorId)[2], max[2]);
                    AssertStatusFiveElementInvariants(actorId);
                    CaptureControlledUiCameraFrame(size, "party-status");
                }

                // Bounded extra >12-item scrolled inventory capture proving visible thumb handle and additive highlight under scroll clipping.
                List<int> overflowHealingItems = Get<GameResourceProvider>().GetGameItemInfos().Values
                    .Where(info => info.Type == ItemType.Healing)
                    .Select(info => (int)info.Id)
                    .Take(15)
                    .ToList();
                var overflowAdded = new List<(int id, int qty)>();
                try
                {
                    for (int i = 0; i < overflowHealingItems.Count; i++)
                    {
                        int id = overflowHealingItems[i];
                        if (inventory.GetQuantity(id) <= 0)
                        {
                            inventory.TryAdd(id, i + 1);
                            overflowAdded.Add((id, i + 1));
                        }
                    }

                    menu.ShowNativeInventory(category: 0, page: 0, selected: overflowHealingItems[5]);
                    yield return null;
                    ScrollRect overflowScroll = View().Content.GetComponentsInChildren<ScrollRect>(true)
                        .Single(scroll => scroll.gameObject.name == "ItemScroll");
                    Assert.That(overflowScroll.verticalScrollbar.handleRect.gameObject.activeInHierarchy, Is.True);
                    Button scrollDown = overflowScroll.transform.Find("Scrollbar/ScrollDown").GetComponent<Button>();
                    yield return Activate(scrollDown, "mouse");
                    yield return MovePointerToNeutralStagePoint(new Vector2(2f, 2f));
                    Assert.That(overflowScroll.content.anchoredPosition.y, Is.GreaterThan(10f));
                    CaptureControlledUiCameraFrame(new Vector2Int(800, 600), "inventory-scroll-gt12");
                }
                finally
                {
                    foreach ((int id, int qty) in overflowAdded)
                    {
                        inventory.TryTake(id, qty);
                    }
                }

                // Bounded controlled capture showing the 5th character's vertical sidebar nameplate centered in HeadBk.
                TeamManager teamManager = Get<TeamManager>();
                IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
#if PAL3
                const PlayerActorId fifthActor = PlayerActorId.ChangQing;
#elif PAL3A
                const PlayerActorId fifthActor = PlayerActorId.LeiYuanGe;
#endif
                if (!teamManager.IsActorInTeam(fifthActor) && initialTeam.Count > 1)
                {
                    PlayerActorId swappedOut = initialTeam[initialTeam.Count - 1];
                    var savedSlot = teamManager.GetFormationPosition(swappedOut);
                    try
                    {
                        teamManager.RemoveActor(swappedOut);
                        teamManager.AddActor(fifthActor);
                        menu.ShowNativeParty((int)fifthActor);
                        yield return MovePointerToNeutralStagePoint(new Vector2(2f, 2f));
                        AssertSidebarNameCenteringInvariants(teamManager.GetActorsInTeam());
                        CaptureControlledUiCameraFrame(new Vector2Int(800, 600), "party-status-fifth-actor");
                    }
                    finally
                    {
                        teamManager.RemoveActor(fifthActor);
                        teamManager.AddActor(swappedOut);
                        teamManager.TrySetFormationPosition(swappedOut, savedSlot);
                    }
                }
            }
            finally
            {
                if (addedFirst > 0)
                {
                    inventory.TryTake(firstItem, addedFirst);
                }

                foreach ((int id, int qty) in extraAdded)
                {
                    inventory.TryTake(id, qty);
                }

                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 0, beforeCur[0]));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 1, beforeCur[1]));
                Pal3.Instance.Execute(new ActorSetAttributeValueCommand(actorId, 2, beforeCur[2]));
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }

            AssertQaAudioMuted();
        }

        private static void CaptureControlledUiCameraFrame(Vector2Int size, string screenName)
        {
            if (!PlayModeTestArtifacts.TryGetOptionalDirectory(out string folder, "UiPolishControlled"))
            {
                return;
            }

            NativeMenuView view = View();
            RectTransform viewport = view.Viewport;
            Canvas canvas = viewport.GetComponentInParent<Canvas>();
            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            RenderMode previousMode = canvas.renderMode;
            Camera previousCamera = canvas.worldCamera;
            float previousPlaneDistance = canvas.planeDistance;
            CanvasScaler.ScaleMode previousScaleMode = scaler != null ? scaler.uiScaleMode : default;
            float previousScaleFactor = scaler != null ? scaler.scaleFactor : 1f;
            Vector3 previousViewportLocalScale = viewport.localScale;
            Vector2 previousViewportAnchoredPosition = viewport.anchoredPosition;
            (Transform Transform, int Layer)[] layers = canvas.GetComponentsInChildren<Transform>(true)
                .Select(transform => (transform, transform.gameObject.layer))
                .ToArray();

            var cameraObject = new GameObject("UiPolish Controlled Capture Camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            var target = new RenderTexture(size.x, size.y, 24);
            RenderTexture previousActive = RenderTexture.active;

            try
            {
                camera.enabled = false;
                camera.targetTexture = target;
                camera.rect = new Rect(0f, 0f, 1f, 1f);
                camera.aspect = (float)target.width / target.height;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.06f, 0.08f, 0.10f, 1f);
                camera.cullingMask = 1 << 30;
                foreach ((Transform transform, int _) in layers)
                {
                    transform.gameObject.layer = 30;
                }

                Rect expectedViewport = NativeMenuView.FitViewport(new Rect(0f, 0f, target.width, target.height));
                float targetScale = Mathf.Max(0.01f, expectedViewport.width / NativeMenuView.LogicalWidth);
                Vector2 targetCenter = new Vector2(target.width * 0.5f, target.height * 0.5f);
                if (scaler != null)
                {
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
                    scaler.scaleFactor = targetScale;
                    viewport.localScale = Vector3.one;
                    viewport.anchoredPosition = (expectedViewport.center - targetCenter) / targetScale;
                }
                else
                {
                    viewport.localScale = new Vector3(targetScale, targetScale, 1f);
                    viewport.anchoredPosition = expectedViewport.center - targetCenter;
                }

                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + 0.1f);
                Canvas.ForceUpdateCanvases();

                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(
                    camera,
                    new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });

                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                try
                {
                    image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                    image.Apply();

#if PAL3
                    const string variant = "PAL3";
#elif PAL3A
                    const string variant = "PAL3A";
#endif
                    string aspect = size.x == 800 && size.y == 600 ? "4x3" : "16x9";
                    string stem = $"{variant}-{aspect}-{size.x}x{size.y}-{screenName}";
                    File.WriteAllBytes(Path.Combine(folder, stem + ".png"), image.EncodeToPNG());

                    Vector3[] corners = new Vector3[4];
                    viewport.GetWorldCorners(corners);
                    float minPxX = float.MaxValue;
                    float minPxY = float.MaxValue;
                    float maxPxX = float.MinValue;
                    float maxPxY = float.MinValue;
                    for (int c = 0; c < 4; c++)
                    {
                        Vector3 vp = camera.WorldToViewportPoint(corners[c]);
                        float px = vp.x * target.width;
                        float py = (1f - vp.y) * target.height;
                        minPxX = Math.Min(minPxX, px);
                        minPxY = Math.Min(minPxY, py);
                        maxPxX = Math.Max(maxPxX, px);
                        maxPxY = Math.Max(maxPxY, py);
                    }

                    float renderedWidthPx = Mathf.Round((maxPxX - minPxX) * 100f) / 100f;
                    float renderedHeightPx = Mathf.Round((maxPxY - minPxY) * 100f) / 100f;
                    float effectiveCanvasScale = Mathf.Round(renderedWidthPx / 800f * 1000f) / 1000f;
                    float expectedScale = Mathf.Round(expectedViewport.width / NativeMenuView.LogicalWidth * 1000f) / 1000f;
                    bool nativeAudioDisabled = GetNativeAudioDisabledState();
                    GameObject selectedObj = EventSystem.current?.currentSelectedGameObject;
                    NativeMenuControl selectedControl = selectedObj != null ? selectedObj.GetComponent<NativeMenuControl>() : null;
                    Vector2? pointerPos = Mouse.current != null
                        ? Mouse.current.position.ReadValue()
                        : null;
                    string hoveredSelectableName = null;
                    if (pointerPos.HasValue && EventSystem.current != null)
                    {
                        var hits = new List<RaycastResult>();
                        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = pointerPos.Value }, hits);
                        Selectable hovered = hits
                            .Select(hit => hit.gameObject != null ? hit.gameObject.GetComponentInParent<Selectable>() : null)
                            .FirstOrDefault(selectable => selectable != null);
                        hoveredSelectableName = hovered != null ? hovered.gameObject.name : null;
                    }

                    TMP_FontAsset configuredMenuFont = GetConfiguredProjectMenuFont(Get<MainMenu>());
                    TextMeshProUGUI sampleLabel = view.Content.GetComponentsInChildren<TextMeshProUGUI>(true)
                        .FirstOrDefault(label => label.gameObject.activeInHierarchy && label.font != null && !string.IsNullOrEmpty(label.text));
                    bool matchesConfiguredMenuFont = sampleLabel != null && ReferenceEquals(sampleLabel.font, configuredMenuFont);
                    var meta = new
                    {
                        variant,
                        screen = screenName,
                        aspect,
                        requestedSize = new[] { size.x, size.y },
                        renderTextureDimensions = new[] { target.width, target.height },
                        actualScreenWidth = Screen.width,
                        actualScreenHeight = Screen.height,
                        isBatchMode = Application.isBatchMode,
                        captureMode = "ControlledUiCameraRenderTexture_NotNormalOverlay",
                        normalOverlayCrossCheckStillRequired = true,
                        nativeViewportRect = new[]
                        {
                            viewport.rect.x,
                            viewport.rect.y,
                            viewport.rect.width,
                            viewport.rect.height,
                        },
                        localTransformScale = new[]
                        {
                            viewport.localScale.x,
                            viewport.localScale.y,
                            viewport.localScale.z,
                        },
                        effectiveCanvasScale,
                        actualViewportPixelBounds = new[]
                        {
                            Mathf.Round(minPxX * 100f) / 100f,
                            Mathf.Round(minPxY * 100f) / 100f,
                            renderedWidthPx,
                            renderedHeightPx,
                        },
                        fontBackend = matchesConfiguredMenuFont
                            ? "ProjectConfiguredUnityTMP"
                            : "UnexpectedFont",
                        configuredMenuFontAsset = configuredMenuFont?.name,
                        sampleFontAsset = sampleLabel?.font?.name,
                        sampleFontMatchesConfiguredMenuFont = matchesConfiguredMenuFont,
                        sampleFontShader = sampleLabel?.font?.material?.shader?.name,
                        sampleLabelName = sampleLabel?.gameObject?.name,
                        sampleRequestedFontSize = sampleLabel?.fontSize,
                        selectedControlName = selectedObj != null ? selectedObj.name : null,
                        selectedControlLabel = selectedControl != null ? selectedControl.Label : null,
                        focusVisualActive = selectedControl != null && selectedControl.FocusVisual != null && selectedControl.FocusVisual.activeInHierarchy,
                        mousePointerPosition = pointerPos.HasValue ? new[] { pointerPos.Value.x, pointerPos.Value.y } : null,
                        hoveredSelectableName,
                        neutralPointerBaseline = hoveredSelectableName == null,
                        cursorVisible = Cursor.visible,
                        noControlsHiddenOrRepositioned = true,
                        nativeAudioDisabled,
                        audioListenerPause = AudioListener.pause,
                        requestedListenerVolume = 0f,
                        actualListenerVolumeReadback = AudioListener.volume,
                        audioIsolationBasis = "AudioManager.asset(m_DisableAudio=1,m_Volume=0) + -noaudio + VideoPlayerAudioOutputMode.None + AudioListener.pause=true",
                        qaAudioSafeEligible = nativeAudioDisabled && AudioListener.pause,
                    };
                    File.WriteAllText(Path.Combine(folder, stem + ".json"),
                        JsonConvert.SerializeObject(meta, Formatting.Indented));

                    Assert.That(minPxX, Is.EqualTo(expectedViewport.xMin).Within(1f),
                        $"Controlled UI camera capture must project NativeMenuViewport xMin to target {target.width}x{target.height}.");
                    Assert.That(minPxY, Is.EqualTo(expectedViewport.yMin).Within(1f),
                        $"Controlled UI camera capture must project NativeMenuViewport yMin to target {target.width}x{target.height}.");
                    Assert.That(renderedWidthPx, Is.EqualTo(expectedViewport.width).Within(1f),
                        $"Controlled UI camera capture must project NativeMenuViewport width to target {target.width}x{target.height}.");
                    Assert.That(renderedHeightPx, Is.EqualTo(expectedViewport.height).Within(1f),
                        $"Controlled UI camera capture must project NativeMenuViewport height to target {target.width}x{target.height}.");
                    Assert.That(effectiveCanvasScale, Is.EqualTo(expectedScale).Within(0.005f),
                        $"Controlled UI camera capture must project NativeMenuViewport scale to {expectedScale} for target {target.width}x{target.height}.");

#if PAL3
                    if (screenName == "inventory" && size.x == 800 && size.y == 600)
                    {
                        // Real GPU shader proof: Pal3/UIAdditive brightens selected row 0 (y=213) into soft cyan glow
                        // relative to unselected row 1 (y=236), while keeping the dark List_Grid vertical divider (x=488) crisp.
                        Color32 selectedBg = image.GetPixel(420, target.height - 1 - 213);
                        Color32 unselectedBg = image.GetPixel(420, target.height - 1 - 236);
                        Color32 dividerPx = image.GetPixel(488, target.height - 1 - 213);
                        Assert.That(selectedBg.g - unselectedBg.g, Is.GreaterThanOrEqualTo(20),
                            $"PAL3 additive selected row must glow brighter than unselected row (sel={selectedBg}, unsel={unselectedBg}).");
                        Assert.That(selectedBg.b - unselectedBg.b, Is.GreaterThanOrEqualTo(20),
                            $"PAL3 additive selected row must add cyan-blue glow (sel={selectedBg}, unsel={unselectedBg}).");
                        Assert.That(dividerPx.g, Is.LessThan(selectedBg.g - 60),
                            $"PAL3 List_Grid vertical divider at x=488 must remain clearly visible over additive glow (div={dividerPx}, sel={selectedBg}).");
                    }
#endif
                }
                finally
                {
                    Object.Destroy(image);
                }
            }
            finally
            {
                RenderTexture.active = previousActive;
                camera.targetTexture = null;
                canvas.renderMode = previousMode;
                canvas.worldCamera = previousCamera;
                canvas.planeDistance = previousPlaneDistance;
                if (scaler != null)
                {
                    scaler.uiScaleMode = previousScaleMode;
                    scaler.scaleFactor = previousScaleFactor;
                }

                viewport.localScale = previousViewportLocalScale;
                viewport.anchoredPosition = previousViewportAnchoredPosition;
                foreach ((Transform transform, int layer) in layers)
                {
                    transform.gameObject.layer = layer;
                }

                Object.Destroy(cameraObject);
                target.Release();
                Object.Destroy(target);
                Canvas.ForceUpdateCanvases();
            }
        }

        private static IEnumerator WaitForRenderSize(Vector2Int size)
        {
            for (int frame = 0; frame < 12; frame++)
            {
                if (Screen.width == size.x && Screen.height == size.y)
                {
                    yield return null;
                    yield break;
                }

                yield return null;
            }

            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size),
                "GameView must settle to the exact requested native render size before capture.");
        }

        private static IEnumerator CaptureNormalOverlayFrame(Vector2Int size, string screenName)
        {
            NativeMenuView view = View();
            Canvas canvas = view.Root.GetComponentInParent<Canvas>();
            Assert.That(canvas, Is.Not.Null);
            Assert.That(canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));

            yield return new WaitForEndOfFrame();

            Texture2D texture = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                Assert.That(texture, Is.Not.Null);
                Assert.That(new Vector2Int(texture.width, texture.height), Is.EqualTo(size),
                    "Captured PNG dimensions must exactly match the live Screen.width/height with zero resampling.");

                if (!PlayModeTestArtifacts.TryGetOptionalDirectory(out string folder, "UiPolish"))
                {
                    yield break;
                }

#if PAL3
                const string variant = "PAL3";
#elif PAL3A
                const string variant = "PAL3A";
#endif
                string aspect = size.x == 800 && size.y == 600 ? "4x3" : "16x9";
                string stem = $"{variant}-{aspect}-{size.x}x{size.y}-{screenName}";
                string pngPath = Path.Combine(folder, stem + ".png");
                File.WriteAllBytes(pngPath, texture.EncodeToPNG());

                RectTransform viewport = view.Viewport;
                Vector3[] corners = new Vector3[4];
                viewport.GetWorldCorners(corners);
                float minPxX = float.MaxValue;
                float minPxY = float.MaxValue;
                float maxPxX = float.MinValue;
                float maxPxY = float.MinValue;
                for (int c = 0; c < 4; c++)
                {
                    float px = corners[c].x;
                    float py = Screen.height - corners[c].y;
                    minPxX = Math.Min(minPxX, px);
                    minPxY = Math.Min(minPxY, py);
                    maxPxX = Math.Max(maxPxX, px);
                    maxPxY = Math.Max(maxPxY, py);
                }

                float renderedWidthPx = Mathf.Round((maxPxX - minPxX) * 100f) / 100f;
                float renderedHeightPx = Mathf.Round((maxPxY - minPxY) * 100f) / 100f;
                float effectiveCanvasScale = Mathf.Round(renderedWidthPx / 800f * 1000f) / 1000f;
                bool nativeAudioDisabled = GetNativeAudioDisabledState();
                GameObject selectedObj = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
                NativeMenuControl selectedControl = selectedObj != null ? selectedObj.GetComponent<NativeMenuControl>() : null;
                Vector2? pointerPos = UnityEngine.InputSystem.Mouse.current != null
                    ? UnityEngine.InputSystem.Mouse.current.position.ReadValue()
                    : null;

                TMP_FontAsset configuredMenuFont = GetConfiguredProjectMenuFont(Get<MainMenu>());
                TextMeshProUGUI sampleLabel = view.Content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .FirstOrDefault(label => label.gameObject.activeInHierarchy && label.font != null && !string.IsNullOrEmpty(label.text));
                bool matchesConfiguredMenuFont = sampleLabel != null && ReferenceEquals(sampleLabel.font, configuredMenuFont);
                var meta = new
                {
                    variant,
                    screen = screenName,
                    aspect,
                    requestedSize = new[] { size.x, size.y },
                    actualScreenWidth = Screen.width,
                    actualScreenHeight = Screen.height,
                    gameViewDimensions = new[] { Screen.width, Screen.height },
                    textureWidth = texture.width,
                    textureHeight = texture.height,
                    canvasRenderMode = canvas.renderMode.ToString(),
                    nativeViewportRect = new[]
                    {
                        viewport.rect.x,
                        viewport.rect.y,
                        viewport.rect.width,
                        viewport.rect.height,
                    },
                    localTransformScale = new[]
                    {
                        viewport.localScale.x,
                        viewport.localScale.y,
                        viewport.localScale.z,
                    },
                    effectiveCanvasScale,
                    actualViewportPixelBounds = new[]
                    {
                        Mathf.Round(minPxX * 100f) / 100f,
                        Mathf.Round(minPxY * 100f) / 100f,
                        renderedWidthPx,
                        renderedHeightPx,
                    },
                    fontBackend = matchesConfiguredMenuFont
                        ? "ProjectConfiguredUnityTMP"
                        : "UnexpectedFont",
                    configuredMenuFontAsset = configuredMenuFont?.name,
                    sampleFontAsset = sampleLabel?.font?.name,
                    sampleFontMatchesConfiguredMenuFont = matchesConfiguredMenuFont,
                    sampleFontShader = sampleLabel?.font?.material?.shader?.name,
                    sampleLabelName = sampleLabel?.gameObject?.name,
                    sampleRequestedFontSize = sampleLabel?.fontSize,
                    selectedControlName = selectedObj != null ? selectedObj.name : null,
                    selectedControlLabel = selectedControl != null ? selectedControl.Label : null,
                    focusVisualActive = selectedControl != null && selectedControl.FocusVisual != null && selectedControl.FocusVisual.activeInHierarchy,
                    mousePointerPosition = pointerPos.HasValue ? new[] { pointerPos.Value.x, pointerPos.Value.y } : null,
                    cursorVisible = Cursor.visible,
                    captureMode = "NormalScreenSpaceOverlayGameView",
                    noControlsHiddenOrRepositioned = true,
                    nativeAudioDisabled,
                    audioListenerPause = AudioListener.pause,
                    requestedListenerVolume = 0f,
                    actualListenerVolumeReadback = AudioListener.volume,
                    audioIsolationBasis = "AudioManager.asset(m_DisableAudio=1,m_Volume=0) + -noaudio + VideoPlayerAudioOutputMode.None + AudioListener.pause=true",
                    qaAudioSafeEligible = nativeAudioDisabled && AudioListener.pause,
                };
                File.WriteAllText(Path.Combine(folder, stem + ".json"),
                    JsonConvert.SerializeObject(meta, Formatting.Indented));
            }
            finally
            {
                if (texture != null)
                {
                    Object.Destroy(texture);
                }
            }
        }

        private static void AssertSystemLayoutInvariants(bool expectSaveMode)
        {
            Transform content = View().Content;
            ScrollRect list = content.GetComponentsInChildren<ScrollRect>(true)
                .Single(scroll => scroll.gameObject.name == "Save slots");
            Button[] slotRows = list.content.GetComponentsInChildren<Button>(true)
                .Where(button => button.gameObject.name.StartsWith("SaveSlot_", StringComparison.Ordinal))
                .ToArray();
            Assert.That(slotRows.Length, Is.GreaterThanOrEqualTo(5));

            float rowHeight = ((RectTransform)slotRows[0].transform).rect.height;
            float viewportHeight = list.viewport.rect.height;

#if PAL3
            // Steering v6 Decision 1: preserve ALL FIVE full unclipped native save rows (5 x 92 = 460).
            Assert.That(viewportHeight, Is.EqualTo(5f * rowHeight).Within(1f),
                "PAL3 must preserve all five full unclipped native save rows.");
            Rect settings = GetStageRect((RectTransform)ButtonFor("设置").transform);
            Assert.That(settings.xMax, Is.EqualTo(610f).Within(.5f));
            if (!expectSaveMode)
            {
                Rect import = GetStageRect((RectTransform)ButtonFor("导入存档").transform);
                Assert.That(settings.xMin - import.xMax, Is.EqualTo(8f).Within(.5f));
            }
            string rightFrameName = "Frame";
            string musicBarName = "MusicBar";
            string[] uniformRowLabels = expectSaveMode
                ? new[] { "上一组", "下一组", "设置" }
                : new[] { "上一组", "下一组", "导入存档", "设置" };
#elif PAL3A
            Assert.That(rowHeight, Is.EqualTo(89f).Within(0.1f));
            Assert.That(viewportHeight, Is.EqualTo(5f * rowHeight).Within(1f),
                "PAL3A save viewport must display five unclipped save rows.");
            string rightFrameName = "frame1";
            string musicBarName = "musicbar";
            string[] uniformRowLabels = expectSaveMode
                ? new[] { "上一组", "下一组", "设置" }
                : new[] { "上一组", "下一组", "导入存档", "设置" };
#endif

            Assert.That(content.GetComponentsInChildren<NativeMenuControl>(true).Any(c => c.Label == "返回"), Is.False);
            Assert.That(ButtonFor("返回游戏").interactable, Is.True);
            Image rightFrame = content.GetComponentsInChildren<Image>(true)
                .First(image => image.gameObject.name.Equals(rightFrameName, StringComparison.OrdinalIgnoreCase));
            Rect rightFrameRect = GetStageRect(rightFrame.rectTransform);

            // Verify ZERO left-column System control crosses the right panel seam, ZERO pairwise overlap, ZERO truncation.
            Button[] topLevelButtons = content.GetComponentsInChildren<Button>(true)
                .Where(button => button.gameObject.activeInHierarchy && !button.transform.IsChildOf(list.transform))
                .ToArray();
            var buttonRects = new List<(Button button, Rect rect)>();
            foreach (Button button in topLevelButtons)
            {
                Rect rect = GetStageRect((RectTransform)button.transform);
                // Exclude bottom StpCtl navigation toolbar buttons (y >= 534).
                if (rect.y >= 534f)
                {
                    continue;
                }

                buttonRects.Add((button, rect));

                NativeMenuControl control = button.GetComponent<NativeMenuControl>();
                string label = control != null ? control.Label : button.gameObject.name;
                if (!string.Equals(label, "离开游戏", StringComparison.Ordinal))
                {
                    Assert.That(rect.xMax, Is.LessThan(rightFrameRect.xMin),
                        $"Left-side control '{label}' ({rect.xMax}) must stay strictly left of right panel '{rightFrameName}' ({rightFrameRect.xMin}).");
                }

                TextMeshProUGUI text = button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (text != null && text.gameObject.activeInHierarchy && !string.IsNullOrEmpty(text.text))
                {
                    text.ForceMeshUpdate();
                    Assert.That(text.isTextTruncated, Is.False, $"Button '{label}' label must not be truncated.");
                    Assert.That(text.textInfo.lineCount, Is.LessThanOrEqualTo(1),
                        $"Compact button '{label}' label must remain single-line.");
                }
            }

            for (int i = 0; i < buttonRects.Count; i++)
            {
                for (int j = i + 1; j < buttonRects.Count; j++)
                {
                    Assert.That(RectsOverlap(buttonRects[i].rect, buttonRects[j].rect, 0.5f), Is.False,
                        $"System buttons '{buttonRects[i].button.name}' and '{buttonRects[j].button.name}' must not overlap.");
                }
            }

            // Uniform baseline and height across utility strip buttons (including disabled pagination buttons).
            Rect[] rowRects = uniformRowLabels
                .Select(label => GetStageRect((RectTransform)content.GetComponentsInChildren<NativeMenuControl>(true)
                    .First(control => control.gameObject.activeInHierarchy && control.Label == label).transform))
                .ToArray();
            for (int i = 1; i < rowRects.Length; i++)
            {
                Assert.That(rowRects[i].y, Is.EqualTo(rowRects[0].y).Within(0.5f),
                    "Utility strip buttons must share an identical baseline.");
                Assert.That(rowRects[i].height, Is.EqualTo(rowRects[0].height).Within(0.5f),
                    "Utility strip buttons must share an identical height.");
            }

            // SYS-05: Verify PAL3A musicbar.tga is isolated into its own clamped Texture2D away from portrait0.tga.
            Image musicBar = content.GetComponentsInChildren<Image>(true)
                .First(image => image.gameObject.name.Equals(musicBarName, StringComparison.OrdinalIgnoreCase));
            Assert.That(musicBar.sprite, Is.Not.Null);
            Assert.That(musicBar.sprite.texture.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
#if PAL3A
            Assert.That(musicBar.sprite.texture.width, Is.EqualTo((int)musicBar.sprite.rect.width),
                "PAL3A musicbar.tga must be isolated from shared atlas 2.tga to prevent portrait0 bilinear bleed.");
            Assert.That(musicBar.sprite.texture.height, Is.EqualTo((int)musicBar.sprite.rect.height));
#endif
        }

        private static void AssertListGeometryInvariants(
            string scrollName,
            string rowPrefix,
            int selectedItemId,
            int expectedCount)
        {
            Transform content = View().Content;
            ScrollRect scroll = content.GetComponentsInChildren<ScrollRect>(true)
                .Single(candidate => candidate.gameObject.name == scrollName);

            // Fixed native scrollbar gutter must remain visibly active even when list does not overflow.
            Transform scrollbar = scroll.transform.Find("Scrollbar");
            Assert.That(scrollbar, Is.Not.Null);
            Assert.That(scrollbar.gameObject.activeInHierarchy, Is.True,
                "Inventory/Equipment fixed native scrollbar gutter must remain visible.");

            Button row = NamedRow(rowPrefix + selectedItemId);
            Transform selectTransform = row.transform.Find("SelectHighlight");
            Transform gridTransform = row.transform.Find("GridArt");
            Assert.That(selectTransform, Is.Not.Null);
            Assert.That(gridTransform, Is.Not.Null);
            Assert.That(selectTransform.GetSiblingIndex(), Is.LessThan(gridTransform.GetSiblingIndex()),
                "Selection highlight must render strictly BEHIND List_Grid.tga so grid dividers stay crisp.");

            Image highlight = selectTransform.GetComponent<Image>();
            Image grid = gridTransform.GetComponent<Image>();
            Assert.That(highlight.enabled, Is.True);
            Assert.That(highlight.sprite, Is.Not.Null, "Selection highlight must use native ListBoxSelPic artwork.");
            Assert.That(grid.sprite, Is.Not.Null);

            // Measure actual alpha-opaque horizontal rule span and actual vertical divider pixel from List_Grid.tga.
            (int opaqueMinX, int opaqueMaxX, int dividerX) = MeasureListGridPixels(grid.sprite);
            Rect rowStage = GetStageRect((RectTransform)row.transform);
            Rect highlightStage = GetStageRect(highlight.rectTransform);
            float highlightLocalMinX = highlightStage.xMin - rowStage.xMin;
            float highlightLocalMaxX = highlightStage.xMax - rowStage.xMin;
            Assert.That(highlightLocalMinX, Is.GreaterThanOrEqualTo(opaqueMinX - 1f),
                "Selection highlight left edge must stay within List_Grid.tga's visible rule span.");
            Assert.That(highlightLocalMaxX, Is.LessThanOrEqualTo(opaqueMaxX + 1f),
                "Selection highlight right edge must NOT overhang past List_Grid.tga's right fade.");

            NativeMenuControl rowControl = row.GetComponent<NativeMenuControl>();
            if (rowControl != null && rowControl.FocusVisual != null)
            {
                Rect focusStage = GetStageRect((RectTransform)rowControl.FocusVisual.transform);
                Assert.That(focusStage.xMax - rowStage.xMin, Is.LessThanOrEqualTo(opaqueMaxX + 1f),
                    "Keyboard/gamepad FocusFrame must stay within List_Grid.tga's visible rule span.");
            }

            TextMeshProUGUI nameText = row.transform.Find("Name").GetComponent<TextMeshProUGUI>();
            TextMeshProUGUI qtyText = row.transform.Find("Qty").GetComponent<TextMeshProUGUI>();
            Rect nameStage = GetStageRect(nameText.rectTransform);
            Rect qtyStage = GetStageRect(qtyText.rectTransform);
            Assert.That(nameStage.xMax - rowStage.xMin, Is.LessThanOrEqualTo(dividerX),
                "Name column must end cleanly left of List_Grid.tga's measured vertical divider.");
            Assert.That(qtyStage.xMin - rowStage.xMin, Is.GreaterThanOrEqualTo(dividerX),
                "Quantity column must start cleanly right of List_Grid.tga's measured vertical divider.");

            Assert.That(qtyText.text, Is.EqualTo(expectedCount.ToString()),
                "Quantity must display plain integer matching native PAL3/PAL3A format.");
            qtyText.ForceMeshUpdate();
            Assert.That(qtyText.isTextTruncated, Is.False, "Quantity text must never truncate even at 99.");
            Assert.That(nameText.overflowMode, Is.EqualTo(TextOverflowModes.Ellipsis));
            AssertConfiguredUnityTmpFontActive(nameText, expectedFontSize: 16f);
            AssertConfiguredUnityTmpFontActive(qtyText, expectedFontSize: 16f);
#if PAL3
            Assert.That(highlight.material, Is.Not.Null, "PAL3 ListBoxSelPic.tga selection highlight must bind additive UI material.");
            Assert.That(highlight.material.shader, Is.Not.Null);
            Assert.That(highlight.material.shader.name, Is.EqualTo("Pal3/UIAdditive"),
                "PAL3 ListBoxSelPic.tga must render via Pal3/UIAdditive (SrcAlpha One) matching original gfxscript/ui_tex_color.gbf.");
            Assert.That((Color32)highlight.color, Is.EqualTo(new Color32(168, 168, 168, 200)),
                "PAL3 selection tint must match original UIListBox m_seltexcolor (168, 168, 168, 200).");
            Assert.That(nameText.color.r, Is.LessThan(0.4f),
                "PAL3 selected list row text must retain dark NativeInk over additive soft cyan glow.");
            Assert.That(qtyText.color.r, Is.LessThan(0.4f),
                "PAL3 selected list row quantity must retain dark NativeInk over additive soft cyan glow.");
#elif PAL3A
            Assert.That(highlight.material == null || highlight.material.shader == null ||
                highlight.material.shader.name != "Pal3/UIAdditive", Is.True,
                "PAL3A ListBoxSelPic2.tga must preserve its standard alpha texture contract.");
            Assert.That(nameText.color.r, Is.LessThan(0.4f),
                "PAL3A selected list row text keeps dark ink over light ListBoxSelPic2.tga.");
#endif

            if (scrollName == "ItemScroll")
            {
                TextMeshProUGUI detailMeta = content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Single(label => label.gameObject.name == "DetailMeta");
                Rect metaStage = GetStageRect(detailMeta.rectTransform);
                detailMeta.ForceMeshUpdate();
                Assert.That(detailMeta.isTextTruncated, Is.False, "Inventory DetailMeta must not truncate.");
                Assert.That(detailMeta.textInfo.lineCount, Is.LessThanOrEqualTo(1));
                Assert.That(detailMeta.preferredWidth, Is.LessThanOrEqualTo(metaStage.width + 0.5f),
                    "Inventory DetailMeta preferred width must stay strictly inside its cavity rect.");

                string originalMeta = detailMeta.text;
#if PAL3
                AssertConfiguredUnityTmpFontActive(detailMeta, expectedFontSize: 13f);
                Assert.That(metaStage.xMin, Is.GreaterThanOrEqualTo(36f),
                    "PAL3 DetailMeta must stay strictly inside Info.tga dark preview cavity left edge (x=36).");
                Assert.That(metaStage.xMax, Is.LessThanOrEqualTo(211f),
                    "PAL3 DetailMeta must stay strictly inside Info.tga dark preview cavity right edge (x=211).");
                string[] maxPriceSamples =
                {
                    "持有 99  ·  价值 98000 文",
                    "持有 99  ·  价值 999999 文",
                };
#elif PAL3A
                AssertConfiguredUnityTmpFontActive(detailMeta, expectedFontSize: 14f);
                const float detailMetaStageEpsilon = 0.001f;
                Assert.That(metaStage.xMin, Is.GreaterThanOrEqualTo(21f - detailMetaStageEpsilon),
                    "PAL3A DetailMeta must stay strictly inside Info.tga dark preview cavity left edge (x=21).");
                Assert.That(metaStage.xMax, Is.LessThanOrEqualTo(239f + detailMetaStageEpsilon),
                    "PAL3A DetailMeta must stay strictly inside Info.tga dark preview cavity right edge (x=239).");
                string[] maxPriceSamples =
                {
                    "持有 99  ·  价值 62000 文",
                    "持有 99  ·  价值 99999 文",
                };
#endif
                foreach (string sample in maxPriceSamples)
                {
                    detailMeta.text = sample;
                    detailMeta.ForceMeshUpdate();
                    Assert.That(detailMeta.isTextTruncated, Is.False,
                        $"Inventory DetailMeta '{sample}' must fit inside preview cavity without truncation.");
                    Assert.That(detailMeta.preferredWidth, Is.LessThanOrEqualTo(metaStage.width + 0.5f),
                        $"Inventory DetailMeta '{sample}' must not spill past preview cavity bounds.");
                }

                detailMeta.text = originalMeta;
                detailMeta.ForceMeshUpdate();
            }

            // Total visible rows (item rows + EmptyGridRow background rows) must fill at least 12 native grid rows.
            int itemRows = scroll.content.GetComponentsInChildren<Button>(true)
                .Count(button => button.gameObject.name.StartsWith(rowPrefix, StringComparison.Ordinal));
            int emptyRows = scroll.content.GetComponentsInChildren<Image>(true)
                .Count(image => image.gameObject.name.StartsWith("EmptyGridRow ", StringComparison.Ordinal));
            Assert.That(itemRows + emptyRows, Is.GreaterThanOrEqualTo(12),
                "Grid must populate at least 12 visible native grid rows including empty slots.");
        }

        private static void AssertRowHighlightExclusive(string rowPrefix, int expectedSelectedItemId)
        {
            Button[] rows = View().Content.GetComponentsInChildren<Button>(true)
                .Where(button => button.gameObject.name.StartsWith(rowPrefix, StringComparison.Ordinal))
                .ToArray();
            foreach (Button row in rows)
            {
                Image highlight = row.transform.Find("SelectHighlight").GetComponent<Image>();
                bool expected = row.gameObject.name == rowPrefix + expectedSelectedItemId;
                Assert.That(highlight.enabled, Is.EqualTo(expected),
                    $"Row '{row.gameObject.name}' highlight state mismatch.");
                TextMeshProUGUI nameText = row.transform.Find("Name").GetComponent<TextMeshProUGUI>();
                TextMeshProUGUI qtyText = row.transform.Find("Qty").GetComponent<TextMeshProUGUI>();
                Assert.That(nameText.color.r, Is.LessThan(0.4f),
                    "Both PAL3 (additive glow) and PAL3A (translucent highlight) keep dark NativeInk on selected and unselected rows.");
                Assert.That(qtyText.color.r, Is.LessThan(0.4f));
            }
        }

        private static void AssertStatusFiveElementInvariants(int actorId)
        {
            Transform content = View().Content;
#if PAL3
            (string prefix, float minY, float maxY)[] expectedElements =
            {
                ("Water ", 342f, 365f),
                ("Earth ", 375f, 400f),
                ("Fire ", 375f, 400f),
                ("Wind ", 430f, 445.5f),
                ("Thunder ", 430f, 445.5f),
            };
#elif PAL3A
            (string prefix, float minY, float maxY)[] expectedElements =
            {
                ("Water ", 372f, 395f),
                ("Earth ", 405f, 430f),
                ("Fire ", 405f, 430f),
                ("Wind ", 459f, 475f),
                ("Thunder ", 459f, 475f),
            };
#endif
            foreach ((string prefix, float minY, float maxY) in expectedElements)
            {
                TextMeshProUGUI label = content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Single(text => text.gameObject.name == prefix + actorId);
                AssertConfiguredUnityTmpFontActive(label, expectedFontSize: 12f);
                Rect stage = GetStageRect(label.rectTransform);
                Assert.That(stage.yMin, Is.GreaterThanOrEqualTo(minY),
                    $"Status element '{label.name}' top ({stage.yMin}) must clear baked-in element label bottom ({minY}).");
                Assert.That(stage.yMax, Is.LessThanOrEqualTo(maxY),
                    $"Status element '{label.name}' bottom ({stage.yMax}) must stay above lower panel divider ({maxY}).");
                label.ForceMeshUpdate();
                Assert.That(label.isTextTruncated, Is.False, $"Status element '{label.name}' must not truncate.");
                Assert.That(label.textInfo.lineCount, Is.LessThanOrEqualTo(1));

                string original = label.text;
                label.text = "99";
                label.ForceMeshUpdate();
                Assert.That(label.isTextTruncated, Is.False, $"Status element '{label.name}' must fit multi-digit value '99'.");
                label.text = original;
                label.ForceMeshUpdate();
            }
        }

        private static IEnumerator MovePointerToNeutralStagePoint(Vector2 stagePoint)
        {
            yield return null;
            RectTransform viewport = View().Viewport;
            Vector3 local = new(
                stagePoint.x - viewport.rect.width * viewport.pivot.x,
                viewport.rect.height * (1f - viewport.pivot.y) - stagePoint.y,
                0f);
            Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(null, viewport.TransformPoint(local));
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.native)
            {
                mouse = CreateTestDevice<Mouse>();
            }

            InputSystem.QueueStateEvent(mouse, new MouseState { position = screenPoint + new Vector2(1f, 0f) });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screenPoint });
            yield return null;
            yield return null;
        }

        private static void AssertPartySidebarInvariants(
            int actorId,
            int curJing,
            int maxJing,
            int curQi,
            int maxQi,
            int curShen,
            int maxShen)
        {
            Transform content = View().Content;

            // Zero permanent NeedArrow on default Status / Inventory / Equipment sidebar.
            Image[] arrows = content.GetComponentsInChildren<Image>(true)
                .Where(image => image.gameObject.activeInHierarchy &&
                    image.sprite != null &&
                    image.sprite.name.IndexOf("NeedArrow", StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
            Assert.That(arrows, Is.Empty, "NeedArrow must NOT be permanently visible on default sidebar.");

            Image headBk = content.GetComponentsInChildren<Image>(true)
                .Single(image => image.gameObject.name == "HeadBk " + actorId);
            Image jingBar = content.GetComponentsInChildren<Image>(true)
                .Single(image => image.gameObject.name == "Jing " + actorId + "Bar");
            Image qiBar = content.GetComponentsInChildren<Image>(true)
                .Single(image => image.gameObject.name == "Qi " + actorId + "Bar");
            Image shenBar = content.GetComponentsInChildren<Image>(true)
                .Single(image => image.gameObject.name == "Shen " + actorId + "Bar");
            Image jingFill = content.GetComponentsInChildren<Image>(true)
                .Single(image => image.gameObject.name == "Jing " + actorId + "Fill");
            Image qiFill = content.GetComponentsInChildren<Image>(true)
                .Single(image => image.gameObject.name == "Qi " + actorId + "Fill");
            Image shenFill = content.GetComponentsInChildren<Image>(true)
                .Single(image => image.gameObject.name == "Shen " + actorId + "Fill");

            // Bars must draw BEFORE HeadBk so they socket cleanly behind circular medallions.
            int headIndex = headBk.transform.GetSiblingIndex();
            Assert.That(jingBar.transform.GetSiblingIndex(), Is.LessThan(headIndex));
            Assert.That(qiBar.transform.GetSiblingIndex(), Is.LessThan(headIndex));
            Assert.That(shenBar.transform.GetSiblingIndex(), Is.LessThan(headIndex));

            Rect headRect = GetStageRect(headBk.rectTransform);
            Rect jingBarRect = GetStageRect(jingBar.rectTransform);
            Rect qiBarRect = GetStageRect(qiBar.rectTransform);
            Rect shenBarRect = GetStageRect(shenBar.rectTransform);
            Rect jingFillRect = GetStageRect(jingFill.rectTransform);
            Rect qiFillRect = GetStageRect(qiFill.rectTransform);
            Rect shenFillRect = GetStageRect(shenFill.rectTransform);

            // Native -8px leftward Qi arc stagger.
            Assert.That(qiBarRect.x, Is.LessThan(jingBarRect.x - 6f), "Qi bar must stagger leftward along medallion arc.");
            Assert.That(qiBarRect.x, Is.LessThan(shenBarRect.x - 6f), "Qi bar must stagger leftward relative to Shen bar.");

            // Measure actual circular medallion vertical centers from loaded HeadBk.tga pixels.
            float[] medallionCenters = MeasureHeadBkMedallionCenters(headBk.sprite, headRect);
            Assert.That(medallionCenters.Length, Is.EqualTo(3));

#if PAL3
            // Literal C++ stateui.cpp (+21, +49, +77) matches live Win11 captures (Jing/Qi <= 1px, Shen preserves +1.5px step).
            Assert.That(Mathf.Abs(jingFillRect.center.y - medallionCenters[0]), Is.LessThanOrEqualTo(1.0f));
            Assert.That(Mathf.Abs(qiFillRect.center.y - medallionCenters[1]), Is.LessThanOrEqualTo(1.0f));
            Assert.That(Mathf.Abs(shenFillRect.center.y - medallionCenters[2]), Is.LessThanOrEqualTo(1.6f));
#elif PAL3A
            // STATIC-ASSET-DERIVED LAYOUT CORRECTION aligns all 3 bar troughs within 1.0px of HeadBk bezel centers.
            Assert.That(Mathf.Abs(jingFillRect.center.y - medallionCenters[0]), Is.LessThanOrEqualTo(1.0f));
            Assert.That(Mathf.Abs(qiFillRect.center.y - medallionCenters[1]), Is.LessThanOrEqualTo(1.0f));
            Assert.That(Mathf.Abs(shenFillRect.center.y - medallionCenters[2]), Is.LessThanOrEqualTo(1.0f));
#endif

            // Authoritative stat semantic bindings (BOTH variants: TOP=Jing, MID=Qi, BOT=Shen).
            TextMeshProUGUI jingVal = content.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.gameObject.name == "Jing " + actorId + "Val");
            TextMeshProUGUI qiVal = content.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.gameObject.name == "Qi " + actorId + "Val");
            TextMeshProUGUI shenVal = content.GetComponentsInChildren<TextMeshProUGUI>(true)
                .Single(text => text.gameObject.name == "Shen " + actorId + "Val");

            Assert.That(jingVal.text, Is.EqualTo($"{curJing}/{maxJing}"));
            Assert.That(qiVal.text, Is.EqualTo($"{curQi}/{maxQi}"));
            Assert.That(shenVal.text, Is.EqualTo($"{curShen}/{maxShen}"));
            AssertConfiguredUnityTmpFontActive(jingVal, expectedFontSize: 14f);
            AssertConfiguredUnityTmpFontActive(qiVal, expectedFontSize: 14f);
            AssertConfiguredUnityTmpFontActive(shenVal, expectedFontSize: 14f);
            foreach (TextMeshProUGUI vitalLabel in new[] { jingVal, qiVal, shenVal })
            {
                vitalLabel.ForceMeshUpdate();
                Assert.That(vitalLabel.isTextTruncated, Is.False, $"Sidebar vital '{vitalLabel.name}' must not truncate.");
                string prev = vitalLabel.text;
                vitalLabel.text = "9999/9999";
                vitalLabel.ForceMeshUpdate();
                Assert.That(vitalLabel.isTextTruncated, Is.False, $"Sidebar vital '{vitalLabel.name}' must fit late-game '9999/9999' without truncation.");
                vitalLabel.text = prev;
                vitalLabel.ForceMeshUpdate();
            }
            Assert.That(jingFill.fillAmount, Is.EqualTo((float)curJing / maxJing).Within(0.01f));
            Assert.That(qiFill.fillAmount, Is.EqualTo((float)curQi / maxQi).Within(0.01f));
            Assert.That(shenFill.fillAmount, Is.EqualTo((float)curShen / maxShen).Within(0.01f));

            // Keep Jing orange, Qi blue and Shen purple in both games, matching the battle HUD.
            Color jingRgb = SampleCenterColor(jingFill.sprite);
            Color qiRgb = SampleCenterColor(qiFill.sprite);
            Color shenRgb = SampleCenterColor(shenFill.sprite);
            Assert.That(qiRgb.b, Is.GreaterThan(0.65f));
            Assert.That(qiRgb.g, Is.GreaterThan(0.55f));
            Assert.That(jingRgb.r > 0.70f && jingRgb.b < 0.65f, Is.True, "Jing must be orange.");
            Assert.That(shenRgb.r > 0.55f && shenRgb.b > 0.70f, Is.True, "Shen must be purple.");

            // Numeric labels must not overlap progress bars.
            Rect jingValRect = GetStageRect(jingVal.rectTransform);
            Rect qiValRect = GetStageRect(qiVal.rectTransform);
            Rect shenValRect = GetStageRect(shenVal.rectTransform);
            Assert.That(jingValRect.yMax, Is.LessThanOrEqualTo(jingBarRect.yMin + 0.5f));
            Assert.That(qiValRect.yMax, Is.LessThanOrEqualTo(qiBarRect.yMin + 0.5f));
            Assert.That(shenValRect.yMax, Is.LessThanOrEqualTo(shenBarRect.yMin + 0.5f));

            // Sidebar vertical baked character names must be centered horizontally & vertically inside each HeadBk inner nameplate cavity.
            AssertSidebarNameCenteringInvariants(Get<TeamManager>().GetActorsInTeam());
        }

        private static void AssertSidebarNameCenteringInvariants(IReadOnlyList<PlayerActorId> team)
        {
            Transform content = View().Content;
            int visibleCount = Math.Min(4, team.Count);
            Assert.That(visibleCount, Is.GreaterThan(0));

#if PAL3
            string[] expectedRoleNameKeys = { "jt_name", "xj_name", "lk_name", "zx_name", "cq_name" };
#elif PAL3A
            string[] expectedRoleNameKeys = { "wz_ngh", "wz_wh", "wz_px", "wz_xx", "wz_lyg" };
#endif
            Image[] allImages = content.GetComponentsInChildren<Image>(true);

            for (int i = 0; i < visibleCount; i++)
            {
                int actorId = (int)team[i];
                Assert.That(actorId, Is.InRange(0, expectedRoleNameKeys.Length - 1));
                string expectedKey = expectedRoleNameKeys[actorId];

                Image headBk = allImages.Single(image => image.gameObject.name == "HeadBk " + actorId);
                Rect headRect = GetStageRect(headBk.rectTransform);
                Rect cavityStageRect = MeasureHeadBkNameplateInnerCavity(headBk.sprite, headRect);

                // Select the sidebar nameplate image (excluding PAL3A Status-column name plaque at x < 600).
                Image nameImage = allImages.Single(image =>
                    image.gameObject.activeInHierarchy &&
                    image.sprite != null &&
                    image.gameObject.name.Equals(expectedKey, StringComparison.OrdinalIgnoreCase) &&
                    GetStageRect(image.rectTransform).xMin >= headRect.xMin);

                Assert.That(nameImage.preserveAspect, Is.True,
                    $"Sidebar name '{expectedKey}' must preserve aspect ratio.");
                Assert.That(nameImage.rectTransform.pivot, Is.EqualTo(new Vector2(0.5f, 0.5f)),
                    $"Sidebar name '{expectedKey}' must use center pivot (0.5, 0.5) so uGUI preserveAspect centers ink.");

                Rect inkStageRect = MeasureRenderedSpriteOpaqueInkStageRect(nameImage);
                float dx = inkStageRect.center.x - cavityStageRect.center.x;
                float dy = inkStageRect.center.y - cavityStageRect.center.y;

                Debug.Log(
                    $"[SidebarNameCentering] actor={actorId} sprite={nameImage.sprite.name} " +
                    $"cavity=[{cavityStageRect.xMin:F1}..{cavityStageRect.xMax:F1}, {cavityStageRect.yMin:F1}..{cavityStageRect.yMax:F1}] " +
                    $"ink=[{inkStageRect.xMin:F1}..{inkStageRect.xMax:F1}, {inkStageRect.yMin:F1}..{inkStageRect.yMax:F1}] " +
                    $"dx={dx:+0.00;-0.00;0.00} dy={dy:+0.00;-0.00;0.00}");

                Assert.That(inkStageRect.xMin, Is.GreaterThanOrEqualTo(cavityStageRect.xMin - 0.5f),
                    $"Sidebar name '{expectedKey}' opaque ink must stay inside left inner cavity edge.");
                Assert.That(inkStageRect.xMax, Is.LessThanOrEqualTo(cavityStageRect.xMax + 0.5f),
                    $"Sidebar name '{expectedKey}' opaque ink must stay inside right inner cavity edge.");
                Assert.That(inkStageRect.yMin, Is.GreaterThanOrEqualTo(cavityStageRect.yMin - 0.5f),
                    $"Sidebar name '{expectedKey}' opaque ink must stay inside top inner cavity edge.");
                Assert.That(inkStageRect.yMax, Is.LessThanOrEqualTo(cavityStageRect.yMax + 0.5f),
                    $"Sidebar name '{expectedKey}' opaque ink must stay inside bottom inner cavity edge.");

                Assert.That(Mathf.Abs(dx), Is.LessThanOrEqualTo(1.25f),
                    $"Sidebar name '{expectedKey}' opaque ink horizontal center ({inkStageRect.center.x:F2}) must match HeadBk nameplate inner cavity center ({cavityStageRect.center.x:F2}), dx={dx:+0.00;-0.00;0.00}.");
                Assert.That(Mathf.Abs(dy), Is.LessThanOrEqualTo(1.25f),
                    $"Sidebar name '{expectedKey}' opaque ink vertical center ({inkStageRect.center.y:F2}) must match HeadBk nameplate inner cavity center ({cavityStageRect.center.y:F2}), dy={dy:+0.00;-0.00;0.00}.");

#if PAL3A
                Image portraitImage = allImages.Single(image => image.gameObject.name == "SidebarRole " + actorId);
                Rect portraitStageRect = GetStageRect(portraitImage.rectTransform);
                Rect portraitInkRect = MeasureRenderedSpriteOpaqueInkStageRect(portraitImage);
                float nameplateGap = cavityStageRect.xMin - portraitInkRect.xMax;
                Assert.That(portraitStageRect.width, Is.EqualTo(portraitImage.sprite.rect.width).Within(0.5f),
                    $"PAL3A sidebar portrait for actor {actorId} must preserve intrinsic width.");
                Assert.That(portraitStageRect.height, Is.EqualTo(portraitImage.sprite.rect.height).Within(0.5f),
                    $"PAL3A sidebar portrait for actor {actorId} must preserve intrinsic height.");
                Assert.That(nameplateGap, Is.InRange(-0.5f, 3.0f),
                    $"PAL3A sidebar portrait right hair edge ({portraitInkRect.xMax:F1}) must sit flush against HeadBk nameplate cavity ({cavityStageRect.xMin:F1}) without a visible gap or cavity overlap.");
                Assert.That(portraitInkRect.yMin, Is.GreaterThanOrEqualTo(headRect.yMin + 1f),
                    $"PAL3A sidebar portrait for actor {actorId} must remain inside HeadBk top bezel.");
                Assert.That(portraitInkRect.yMax, Is.LessThanOrEqualTo(headRect.yMax - 1f),
                    $"PAL3A sidebar portrait for actor {actorId} must remain inside HeadBk bottom bezel.");
#endif
            }
        }

        private static Rect MeasureHeadBkNameplateInnerCavity(Sprite sprite, Rect renderedRect)
        {
            Rect r = sprite.rect;
            int w = (int)r.width;
            int h = (int)r.height;
            Color[] pixels = sprite.texture.GetPixels((int)r.x, (int)r.y, w, h);

            float Luminance(int x, int topY)
            {
                int texY = h - 1 - topY;
                Color c = pixels[texY * w + x];
                if (c.a < 0.8f)
                {
                    return 0f;
                }

                return c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
            }

            // Locate the bright vertical nameplate interior on the right side of HeadBk.tga,
            // strictly bounded by dark inner border strokes (excluding outer decorative tips).
            int midY = h / 2;
            int searchStartX = Math.Max(0, w - 36);
            int bestStart = -1;
            int bestEnd = -1;
            int curStart = -1;
            for (int x = searchStartX; x < w; x++)
            {
                bool bright = Luminance(x, midY) >= 0.50f;
                if (bright && curStart < 0)
                {
                    curStart = x;
                }
                else if (!bright && curStart >= 0)
                {
                    int runLen = x - curStart;
                    if (runLen >= 12 && runLen <= 24)
                    {
                        bestStart = curStart;
                        bestEnd = x;
                    }

                    curStart = -1;
                }
            }

            Assert.That(bestStart, Is.GreaterThanOrEqualTo(0),
                "Must locate bright nameplate inner cavity horizontal span inside HeadBk.tga.");
            int cavMinX = bestStart;
            int cavMaxX = bestEnd;
            int innerLeft = cavMinX + 4;
            int innerRight = cavMaxX - 4;

            float RowAvgLum(int topY)
            {
                float sum = 0f;
                int count = 0;
                for (int x = innerLeft; x < innerRight; x++)
                {
                    sum += Luminance(x, topY);
                    count++;
                }

                return count > 0 ? sum / count : 0f;
            }

            int cavMinY = midY;
            while (cavMinY > 0 && RowAvgLum(cavMinY - 1) >= 0.42f)
            {
                cavMinY--;
            }

            int cavMaxY = midY + 1;
            while (cavMaxY < h && RowAvgLum(cavMaxY) >= 0.42f)
            {
                cavMaxY++;
            }

            int cavW = cavMaxX - cavMinX;
            int cavH = cavMaxY - cavMinY;
            Assert.That(cavW, Is.InRange(14, 22), $"Measured HeadBk inner cavity width ({cavW}) out of expected range.");
            Assert.That(cavH, Is.InRange(32, 56), $"Measured HeadBk inner cavity height ({cavH}) out of expected range.");

            float scaleX = renderedRect.width / w;
            float scaleY = renderedRect.height / h;
            return Rect.MinMaxRect(
                renderedRect.x + cavMinX * scaleX,
                renderedRect.y + cavMinY * scaleY,
                renderedRect.x + cavMaxX * scaleX,
                renderedRect.y + cavMaxY * scaleY);
        }

        private static Rect MeasureRenderedSpriteOpaqueInkStageRect(Image image)
        {
            Sprite sprite = image.sprite;
            Rect r = sprite.rect;
            int w = (int)r.width;
            int h = (int)r.height;
            Color[] pixels = sprite.texture.GetPixels((int)r.x, (int)r.y, w, h);

            int minX = w;
            int maxX = -1;
            int minTexY = h;
            int maxTexY = -1;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (pixels[y * w + x].a >= 0.20f)
                    {
                        minX = Math.Min(minX, x);
                        maxX = Math.Max(maxX, x);
                        minTexY = Math.Min(minTexY, y);
                        maxTexY = Math.Max(maxTexY, y);
                    }
                }
            }

            Assert.That(maxX, Is.GreaterThanOrEqualTo(minX),
                $"Name sprite '{sprite.name}' must contain visible opaque ink pixels.");

            float normMinX = (float)minX / w;
            float normMaxX = (float)(maxX + 1) / w;
            float normMinTopY = 1f - (float)(maxTexY + 1) / h;
            float normMaxTopY = 1f - (float)minTexY / h;

            Rect stageRect = GetStageRect(image.rectTransform);
            Vector2 pivot = image.rectTransform.pivot;
            float drawnW = stageRect.width;
            float drawnH = stageRect.height;
            if (image.preserveAspect && w > 0 && h > 0)
            {
                float spriteRatio = (float)w / h;
                float rectRatio = stageRect.width / stageRect.height;
                if (rectRatio > spriteRatio)
                {
                    drawnW = stageRect.height * spriteRatio;
                }
                else
                {
                    drawnH = stageRect.width / spriteRatio;
                }
            }

            float drawnMinX = stageRect.xMin + (stageRect.width - drawnW) * pivot.x;
            float drawnMinY = stageRect.yMin + (stageRect.height - drawnH) * (1f - pivot.y);
            return Rect.MinMaxRect(
                drawnMinX + normMinX * drawnW,
                drawnMinY + normMinTopY * drawnH,
                drawnMinX + normMaxX * drawnW,
                drawnMinY + normMaxTopY * drawnH);
        }

        private static (int opaqueMinX, int opaqueMaxX, int dividerX) MeasureListGridPixels(Sprite sprite)
        {
            Rect r = sprite.rect;
            int w = (int)r.width;
            int h = (int)r.height;
            Color[] pixels = sprite.texture.GetPixels((int)r.x, (int)r.y, w, h);

            int opaqueMin = w;
            int opaqueMax = 0;
            for (int x = 0; x < w; x++)
            {
                float maxAlpha = 0f;
                for (int y = 0; y < h; y++)
                {
                    maxAlpha = Math.Max(maxAlpha, pixels[y * w + x].a);
                }

                if (maxAlpha >= 0.5f)
                {
                    opaqueMin = Math.Min(opaqueMin, x);
                    opaqueMax = Math.Max(opaqueMax, x);
                }
            }

            // Locate vertical column divider inside the right half of List_Grid.tga (highest vertical alpha coverage).
            int bestDividerX = w * 3 / 4;
            int bestCoverage = -1;
            for (int x = w / 2; x < w - 16; x++)
            {
                int coverage = 0;
                for (int y = 2; y < h - 2; y++)
                {
                    if (pixels[y * w + x].a >= 0.45f)
                    {
                        coverage++;
                    }
                }

                if (coverage > bestCoverage)
                {
                    bestCoverage = coverage;
                    bestDividerX = x;
                }
            }

            return (opaqueMin, opaqueMax, bestDividerX);
        }

        private static float[] MeasureHeadBkMedallionCenters(Sprite sprite, Rect renderedRect)
        {
            Rect r = sprite.rect;
            int w = (int)r.width;
            int h = (int)r.height;
            Color[] pixels = sprite.texture.GetPixels((int)r.x, (int)r.y, w, h);

            // Compute leftmost opaque silhouette x for each top-down row.
            int[] leftX = new int[h];
            int activeTop = -1;
            int activeBottom = -1;
            for (int topY = 0; topY < h; topY++)
            {
                int texY = h - 1 - topY;
                int found = -1;
                for (int x = 0; x < w; x++)
                {
                    if (pixels[texY * w + x].a >= 0.5f)
                    {
                        found = x;
                        break;
                    }
                }

                leftX[topY] = found;
                if (found >= 0 && found <= 24)
                {
                    if (activeTop < 0)
                    {
                        activeTop = topY;
                    }

                    activeBottom = topY;
                }
            }

            // Each circular medallion creates a distinct leftmost rim bulge in its vertical third;
            // the midpoint of rows within +2px of that rim minimum is the exact circle vertical center.
            float span = (activeBottom - activeTop + 1) / 3f;
            float[] centers = new float[3];
            for (int band = 0; band < 3; band++)
            {
                int yStart = Math.Max(0, Mathf.FloorToInt(activeTop + band * span));
                int yEnd = Math.Min(h - 1, Mathf.FloorToInt(activeTop + (band + 1) * span));
                int minX = w;
                for (int topY = yStart; topY <= yEnd; topY++)
                {
                    if (leftX[topY] >= 0)
                    {
                        minX = Math.Min(minX, leftX[topY]);
                    }
                }

                int rimMinY = h;
                int rimMaxY = -1;
                for (int topY = yStart; topY <= yEnd; topY++)
                {
                    if (leftX[topY] >= 0 && leftX[topY] <= minX + 2)
                    {
                        rimMinY = Math.Min(rimMinY, topY);
                        rimMaxY = Math.Max(rimMaxY, topY);
                    }
                }

                float localCenterY = rimMaxY >= rimMinY ? (rimMinY + rimMaxY) * 0.5f + 0.5f : (yStart + yEnd) * 0.5f;
                centers[band] = renderedRect.y + localCenterY * (renderedRect.height / h);
            }

            return centers;
        }

        private static TMP_FontAsset GetConfiguredProjectMenuFont(MainMenu menu)
        {
            return (TMP_FontAsset)Field(menu, "_menuFont");
        }

        private static void AssertConfiguredUnityTmpFontActive(
            TextMeshProUGUI label,
            float expectedFontSize,
            float minAutoSize = 0f)
        {
            Assert.That(label, Is.Not.Null);
            Assert.That(label.font, Is.Not.Null);
            TMP_FontAsset configuredMenuFont = GetConfiguredProjectMenuFont(Get<MainMenu>());
            Assert.That(configuredMenuFont, Is.Not.Null);
            Assert.That(ReferenceEquals(label.font, configuredMenuFont), Is.True,
                $"NativeMenus label '{label.name}' must bind the exact configured project Unity TMP_FontAsset instance.");
            Assert.That(label.font.name, Is.EqualTo("LXGWWenKai-Regular SDF"),
                $"NativeMenus label '{label.name}' must use the existing project Unity TMP font asset.");
            Assert.That(label.font.name, Does.Not.StartWith("Pal3NativeBitmap"));
            Assert.That(label.font.material, Is.Not.Null);
            Assert.That(label.font.material.shader, Is.Not.Null);
            Assert.That(label.font.material.shader.name, Is.EqualTo("TextMeshPro/Distance Field"),
                $"NativeMenus label '{label.name}' must use Unity TMP SDF shader, not TFT bitmap shader.");
            Assert.That(label.font.material.shader.name, Does.Not.Contain("Bitmap"));
            label.ForceMeshUpdate(ignoreActiveState: true, forceTextReparsing: true);
            if (label.enableAutoSizing)
            {
                Assert.That(label.fontSizeMax, Is.EqualTo(expectedFontSize).Within(0.01f),
                    $"Auto-sized label '{label.name}' max font size must match requested {expectedFontSize}pt.");
                if (minAutoSize > 0f)
                {
                    Assert.That(label.fontSize, Is.GreaterThanOrEqualTo(minAutoSize - 0.01f),
                        $"Auto-sized label '{label.name}' rendered size must stay readable (>= {minAutoSize}pt).");
                }
            }
            else
            {
                Assert.That(label.fontSize, Is.EqualTo(expectedFontSize).Within(0.01f),
                    $"Label '{label.name}' must preserve exact requested Unity TMP size {expectedFontSize}pt.");
            }
        }

        private static Color SampleCenterColor(Sprite sprite)
        {
            Rect r = sprite.rect;
            int cx = (int)r.x + (int)(r.width * 0.5f);
            int cy = (int)r.y + (int)(r.height * 0.5f);
            return sprite.texture.GetPixel(cx, cy);
        }

        private static Rect GetStageRect(RectTransform rectTransform)
        {
            RectTransform viewport = View().Viewport;
            var corners = new Vector3[4];
            rectTransform.GetWorldCorners(corners);
            Vector2 min = new(float.MaxValue, float.MaxValue);
            Vector2 max = new(float.MinValue, float.MinValue);
            foreach (Vector3 world in corners)
            {
                Vector3 local = viewport.InverseTransformPoint(world);
                // Convert viewport center/top-left local coordinates into 0..800, 0..600 top-down stage coordinates.
                float x = local.x + viewport.rect.width * viewport.pivot.x;
                float y = viewport.rect.height * (1f - viewport.pivot.y) - local.y;
                min.x = Math.Min(min.x, x);
                min.y = Math.Min(min.y, y);
                max.x = Math.Max(max.x, x);
                max.y = Math.Max(max.y, y);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static bool GetNativeAudioDisabledState()
        {
            System.Reflection.PropertyInfo nativeDisabled = typeof(AudioSettings).GetProperty(
                "unityAudioDisabled",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(nativeDisabled, Is.Not.Null, "Unity AudioSettings.unityAudioDisabled property must be readable.");
            return (bool)nativeDisabled.GetValue(null);
        }

        private static bool RectsOverlap(Rect a, Rect b, float tolerance)
        {
            return a.xMin + tolerance < b.xMax &&
                b.xMin + tolerance < a.xMax &&
                a.yMin + tolerance < b.yMax &&
                b.yMin + tolerance < a.yMax;
        }
    }
}
