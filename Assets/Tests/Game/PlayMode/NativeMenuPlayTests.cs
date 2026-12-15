// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.IO;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Command.SceCommands;
    using Command.Extensions;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using Engine.Services;
    using GameSystems.Team;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Trading;
    using global::Pal3.ResourceBrowser;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Script;
    using Settings;
    using SimpleFileBrowser;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.InputSystem;
    using UnityEngine.InputSystem.LowLevel;
    using UnityEngine.InputSystem.UI;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly List<string> _menuExceptions = new();
        private uint _crtBeforeTest;
        private uint _battleRandomBeforeTest;
        private uint _battleRandomCallsBeforeTest;

        [SetUp]
        public void CollectMenuExceptions()
        {
            InitializeQaAudioProfile();
            _crtBeforeTest = NativeType17Random.State;
            _battleRandomBeforeTest = NativeBattleRandom.State;
            _battleRandomCallsBeforeTest = NativeBattleRandom.CallCount;
            _menuExceptions.Clear();
            Application.logMessageReceived += RecordException;
        }

        [TearDown]
        public void AssertNoMenuExceptions()
        {
            Application.logMessageReceived -= RecordException;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            // Battle entry and original world callbacks mutate process streams.
            // Every menu test restores both, including tests outside CG/type17.
            NativeType17Random.Restore(_crtBeforeTest);
            NativeBattleRandom.Restore(_battleRandomBeforeTest, _battleRandomCallsBeforeTest);
            Assert.That(_menuExceptions, Is.Empty);
        }

        private void RecordException(string message, string stack, LogType type)
        {
            if (type is LogType.Exception or LogType.Error &&
                (stack.Contains("NativeMenu") || stack.Contains("MainMenu.Native") || stack.Contains("UiAtlas")))
                _menuExceptions.Add(message + "\n" + stack);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MenuCapturePreservesSceneColorAndOpaqueTitleHidesIt()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Camera scene = Camera.main;
            Color previousColor = scene.backgroundColor;
            CameraClearFlags previousClear = scene.clearFlags;
            int previousMask = scene.cullingMask;
            try
            {
                scene.backgroundColor = Color.green;
                scene.clearFlags = CameraClearFlags.SolidColor;
                scene.cullingMask = 0;
                View().Begin("Scene capture", null, darkBackdrop: false);
                yield return null;
                Color32 transparent = Capture(View(), "Capture-transparent-scene")[Screen.width * 2 + 2];
                Assert.That(transparent.g, Is.GreaterThan(220));
                Assert.That(transparent.r, Is.LessThan(20));
                Assert.That(transparent.b, Is.LessThan(20));
                View().Begin("Title capture", null, opaqueBackdrop: true);
                yield return null;
                Color32 opaque = Capture(View(), "Capture-opaque-title")[Screen.width * 2 + 2];
                Assert.That(opaque.r + opaque.g + opaque.b, Is.LessThan(10));
            }
            finally
            {
                scene.backgroundColor = previousColor;
                scene.clearFlags = previousClear;
                scene.cullingMask = previousMask;
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator QuantityPickerOnlyAppliesAfterConfirmationAndCancelsWithTouch()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            int committed = -1;
            Action back = () => menu.ShowNativeParty();
            Action<int> confirm = quantity =>
            {
                committed = quantity;
                back();
            };
            Call(menu, "ShowNativeQuantityPicker", "止血草", 3, 99, 12, confirm, back);
            yield return null;
            yield return Activate(ButtonFor("最多"), "pad");
            Assert.That(committed, Is.EqualTo(-1));
            Assert.That(EventSystem.current.currentSelectedGameObject.GetComponent<Selectable>().IsInteractable(), Is.True);
            yield return Activate(ButtonFor("确定"), "pad");
            Assert.That(committed, Is.EqualTo(99));
            committed = -1;
            Call(menu, "ShowNativeQuantityPicker", "止血草", 3, 99, 12, confirm, back);
            yield return null;
            yield return Activate(ButtonFor("最多"), "mouse");
            Capture(View(), "Quantity-picker");
            yield return Activate(ButtonFor("取消"), "touch");
            Assert.That(committed, Is.EqualTo(-1));
            Call(menu, "ShowNativeQuantityPicker", "止血草", 1, 5, 12, confirm, back);
            yield return null;
            Slider slider = View().Selectables.OfType<Slider>().Single();
            var pad = Gamepad.current;
            yield return NavigateTo(slider, pad);
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadRight));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            Assert.That(slider.value, Is.EqualTo(2));
            yield return Activate(ButtonFor("确定"), "pad");
            Assert.That(committed, Is.EqualTo(2));
            Call(menu, "ShowNativeQuantityPicker", "止血草", 3, 99, 12, confirm, back);
            yield return null;
            yield return Activate(ButtonFor("+1"), "mouse");
            yield return Activate(ButtonFor("确定"), "pad");
            Assert.That(committed, Is.EqualTo(4));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GamepadCanScrollDetailsSeparatelyFromTheList()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            var pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                NativeMenuView view = View();
                view.Begin("Scrollable details", null);
                ScrollRect list = view.Scroll("List", new Rect(320f, 90f, 380f, 360f), 730f);
                Button row = view.Button("Row", new Rect(8f, 105f, 300f, 36f), () => { }, parent: list.content);
                ScrollRect detail = view.Scroll("Detail", new Rect(70f, 160f, 220f, 130f), 130f, focusScrollbar: true);
                view.Complete(row);
                yield return null;
                Assert.That(detail.verticalScrollbar.gameObject.activeInHierarchy, Is.False);

                yield return NavigateTo(row, pad);
                view.SetScrollContentHeight(detail, 330f);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(row.gameObject));
                InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.down });
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(list.content.anchoredPosition.y, Is.GreaterThan(0f));
                Assert.That(detail.content.anchoredPosition.y, Is.EqualTo(0f).Within(.1f));

                yield return NavigateTo(detail.verticalScrollbar, pad);
                float listOffset = list.content.anchoredPosition.y;
                InputSystem.QueueStateEvent(pad, new GamepadState { rightStick = Vector2.down });
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(detail.content.anchoredPosition.y, Is.GreaterThan(0f));
                Assert.That(list.content.anchoredPosition.y, Is.EqualTo(listOffset).Within(.1f));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(detail.verticalScrollbar.gameObject));

                view.SetScrollContentHeight(detail, 130f);
                Assert.That(detail.verticalScrollbar.gameObject.activeInHierarchy, Is.False);
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(row.gameObject));
            }
            finally
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LastManualSlotIsReachableAndRoundTripsThroughNativeButtons()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 0);
            InputAction move = EventSystem.current.GetComponent<InputSystemUIInputModule>().move.action;
            int[] rightStick = GetRightStickBindings(move);
            string[] originalPaths = rightStick.Select(index => move.bindings[index].effectivePath).ToArray();
            Assert.That(rightStick, Has.Length.EqualTo(4));
            menu.ShowMenu();
            yield return null;
            Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.All.Empty);
            Assert.That(move.bindings.Any(binding => binding.effectivePath == "<Gamepad>/leftStick/up"), Is.True);
            yield return Activate(ButtonFor("系统"), "mouse");
            yield return Activate(ButtonFor("存档 01–09"), "pad");
#if PAL3
            Assert.That(NativeLabel("Save group count"), Does.Contain("99 个手动存档位"));
#elif PAL3A
            Assert.That(NativeLabel("Save group count"), Does.Contain("98 个手动存档位").And.Contain("98 号为通关档"));
#endif
            Capture(View(), "Save-groups");
            yield return Activate(ButtonFor("90–99"), "touch");
            Button[] scrollArrows = View().Content.GetComponentsInChildren<Button>()
                .Where(button => button.name is "ScrollUp" or "ScrollDown").ToArray();
            Assert.That(scrollArrows, Is.Not.Empty);
            Assert.That(scrollArrows.All(button => button.navigation.mode == Navigation.Mode.None), Is.True);
            Assert.That(scrollArrows.All(button => !View().Selectables.Contains(button)), Is.True);
            Button last = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
            yield return Activate(last, "pad");
            if (View().Title == "覆盖存档")
                yield return Activate(ButtonFor("覆盖存档"), "touch");
            var saves = Get<SaveManager>();
            Assert.That(saves.SaveSlotExists(99), Is.True);
            int money = Get<InventoryManager>().GetTotalMoney();
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(17));
            yield return Activate(ButtonFor("读取进度"), "pad");
            last = View().Selectables.OfType<Button>().Single(button => button.name == "SaveSlot_99");
            Capture(View(), "Save-slot-99");
            yield return Activate(last, "pad");
            using (var sounds = new OperationFeedbackSoundProbe())
            {
                yield return Activate(ButtonFor("读取此存档"), "touch");
                Assert.That(sounds.Names().Count(name => name == "wa030"), Is.EqualTo(1));
            }

            yield return Wait(() => !saves.IsRestoring, "slot 99 restore");
            Assert.That(Get<InventoryManager>().GetTotalMoney(), Is.EqualTo(money));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.EqualTo(originalPaths));
            menu.GetType().GetField("_nativeSaveGroup", Members).SetValue(menu, 0);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeFramesExcludeTransparentPaddingAndTitleHasAnOpaqueBackdrop()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Sprite frame = View().Art.Get(@"ui\flex\Bar.tga", 10);
            Assert.That(frame.rect.size, Is.EqualTo(new Vector2(96, 30)),
                "Nine-slicing must use the visible frame rather than the 128x32 padded texture");
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen, "title ready");
            Assert.That(View().Root.GetComponent<Image>().color, Is.EqualTo(Color.black),
                "The previous 3D scene must not show through the title artwork");
            Assert.That(View().Content.GetComponentsInChildren<NativeMenuHitTest>()
                .All(hit => hit.GetComponent<NativeMenuControl>()?.FocusVisual == null), Is.True,
                "Native irregular buttons supply their own focus artwork");
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalPagesRenderInsideTheSafeViewportAtFourResolutions()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var items = Get<GameResourceProvider>().GetGameItemInfos();
            foreach (var item in items.Values.GroupBy(item => item.Type).SelectMany(group => group.Take(4)))
                inventory.TryAdd((int)item.Id, 2);
            foreach (int id in items.Keys.Where(id => Get<PlayerProgressManager>().CanEquip(0, EquipmentSlot.Weapon, id)).Take(20))
                inventory.TryAdd(id, 2);
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(100000));
            Assert.That(Get<SaveManager>().SaveGameStateToSlot(1), Is.True);
            Pal3.Instance.Execute(new ActorAddSkillCommand(0, 4101));
            Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var battle = Get<BattleManager>().Progress;
            var recorded = battle.Capture();
            recorded.RecordMonsters(Get<GameResourceProvider>().GetCombatActorInfos().Values
                .Where(actor => actor.Type != 0).Take(20).Select(actor => (int)actor.Id));
            battle.Restore(recorded, recalculateAttributes: false);
            menu.ShowMenu();
            foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                Action restoreSize = SetRenderSize(size);
                try
                {
                    yield return null;
                    yield return null;
                    Assert.That(new Vector2Int(Screen.width, Screen.height), Is.EqualTo(size));
                    foreach (string page in new[] { "Status", "Inventory", "Equipment", "Skills", "Formation", "System", "Settings", "Catalogue", "Crafting", "Hotel",
#if PAL3
                    "Sword", "Investment", "PawnshopPolicy",
#elif PAL3A
                    "Tasks",
#endif
                 })
                    {
                        switch (page)
                        {
                            case "Status":
                                menu.ShowNativeParty();
                                break;
                            case "Inventory":
                                menu.ShowNativeInventory();
                                break;
                            case "Equipment":
                                menu.ShowNativeEquipment((PlayerActorId)0);
                                break;
                            case "Skills":
                                menu.ShowNativeSkills((PlayerActorId)0);
                                break;
                            case "Formation":
                                menu.ShowNativeFormation((PlayerActorId)0);
                                break;
                            case "System":
                                Call(menu, "ShowNativeSystem");
                                break;
                            case "Settings":
                                Call(menu, "ShowNativeSettings");
                                break;
                            case "Catalogue":
                                Call(menu, "ShowNativeSpecial", NativeMenuPage.Catalogue);
                                break;
                            case "Crafting":
                                Call(menu, "ShowNativeSpecial", NativeMenuPage.Crafting);
                                break;
                            case "Sword":
                                Call(menu, "ShowNativeSpecial", NativeMenuPage.Sword);
                                break;
                            case "Hotel":
                                menu.NativeRenderHotelHome("客栈", 200, 100000, "住宿可恢复全队精与神。",
                                    () => { }, () => { }, () => menu.ShowNativeParty());
                                break;
#if PAL3
                            case "Investment":
                                menu.NativeRenderPawnshopInvest(0, 0, 100000, 10000, 100000,
                                    _ => { }, () => menu.ShowNativeParty());
                                break;
                            case "PawnshopPolicy":
                                menu.NativeRenderPawnshopSettings(new[] { "综合", "装备", "药品" }, 0,
                                    1, 1, 1, _ => { }, _ => { }, _ => { }, _ => { }, () => menu.ShowNativeParty());
                                break;
#endif
                            case "Tasks":
                                Call(menu, "ShowNativeSpecial", NativeMenuPage.Tasks);
                                break;
                        }
                        yield return null;
                        Canvas.ForceUpdateCanvases();
                        var view = View();
                        Assert.That(view.IsVisible, Is.True, page);
                        Assert.That(view.Content.GetComponentsInChildren<Image>().Any(image => image.sprite != null), Is.True, page);
                        AssertVisibleControlsFit(view, page);
                        Capture(view, page + "-" + size.x + "x" + size.y);
                    }
                }
                finally
                {
                    restoreSize();
                }
            }
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PartyStatusKeepsFocusOnTheSelectedMember()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var team = Get<TeamManager>().GetActorsInTeam();
            var pad = Gamepad.current;
            if (pad == null || pad.native)
                pad = InputSystem.AddDevice<Gamepad>();
            menu.ShowMenu();
            try
            {
                menu.ShowNativeParty((int)team[0]);
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(pad));
                Assert.That(EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("SidebarRole " + (int)team[0]));
                yield return Activate(NamedRow("SidebarRole " + (int)team[1]), "pad");
                Assert.That(EventSystem.current.currentSelectedGameObject.name, Is.EqualTo("SidebarRole " + (int)team[1]));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MouseTouchAndGamepadEquipOnlyAfterConfirmationAndCanUnequip()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
#if PAL3
            const EquipmentSlot equipmentSlot = EquipmentSlot.Clothing;
            const ItemType equipmentType = ItemType.Cloth;
#elif PAL3A
            const EquipmentSlot equipmentSlot = EquipmentSlot.Weapon;
            const ItemType equipmentType = ItemType.Weapon;
#endif
            int equipment = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == equipmentType)
                .Select(item => (int)item.Id).First(id =>
                {
                    inventory.TryAdd(id, 3);
                    return progress.CanEquip(0, equipmentSlot, id);
                });
            foreach (string input in new[] { "mouse", "touch", "pad" })
            {
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                Assert.That(progress.TryEquip(0, equipmentSlot, 0), Is.True);
                int quantity = inventory.GetQuantity(equipment);
                menu.ShowMenu();
                menu.ShowNativeEquipment((PlayerActorId)0, equipmentSlot, selected: equipment);
                yield return null;
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.Zero, "Preview is read-only");
                Button row = View().Content.GetComponentsInChildren<Button>().Single(button => button.name == "EquipRow " + equipment);
                if (input != "pad")
                    yield return Activate(row, input);
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.Zero, "Preview must not equip");
                Button equipAction = EquipmentActionButton("装备");
                Assert.That(equipAction.interactable, Is.True,
                    $"Selected candidate must enable the equipment action: input={input}, focus={EventSystem.current.currentSelectedGameObject?.name}, detail={NativeLabel("EquipDetailName")}, badge={NativeLabel("EquipDetailBadge")}");
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(Get<GameResourceProvider>().GetGameItemInfos()[equipment].Name));
                yield return Activate(input == "pad" ? row : equipAction, input);
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.EqualTo(equipment), input);
                Assert.That(inventory.GetQuantity(equipment), Is.EqualTo(quantity - 1));
                yield return Activate(ButtonFor("卸下"), input);
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.Zero, input);
                Assert.That(inventory.GetQuantity(equipment), Is.EqualTo(quantity));
            }
            menu.ShowNativeEquipment((PlayerActorId)0, equipmentSlot, selected: equipment);
            yield return null;
            Button doubleClickRow = NamedRow("EquipRow " + equipment);
            var touch = Touchscreen.current ?? InputSystem.AddDevice<Touchscreen>();
            var mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
            ExecuteEvents.Execute(doubleClickRow.gameObject, new ExtendedPointerEventData(EventSystem.current)
            {
                device = touch,
                pointerId = touch.deviceId,
                button = PointerEventData.InputButton.Left,
                clickCount = 2,
            }, ExecuteEvents.pointerClickHandler);
            Assert.That(progress.GetEquipment(0, equipmentSlot), Is.Zero);
            ExecuteEvents.Execute(doubleClickRow.gameObject, new ExtendedPointerEventData(EventSystem.current)
            {
                device = mouse,
                pointerId = mouse.deviceId,
                button = PointerEventData.InputButton.Left,
                clickCount = 2,
            }, ExecuteEvents.pointerClickHandler);
            Assert.That(progress.GetEquipment(0, equipmentSlot), Is.EqualTo(equipment));
            Assert.That(progress.TryEquip(0, equipmentSlot, 0), Is.True);
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator HoverPreviewsAndKeyboardSelectionRespectTheConfirmedAction()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
#if PAL3
            const EquipmentSlot equipmentSlot = EquipmentSlot.Clothing;
            const ItemType equipmentType = ItemType.Cloth;
#elif PAL3A
            const EquipmentSlot equipmentSlot = EquipmentSlot.Weapon;
            const ItemType equipmentType = ItemType.Weapon;
#endif
            var resources = Get<GameResourceProvider>();
            PlayerActorId actor = (PlayerActorId)0;
            int[] medicines = resources.GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing && item.TargetRangeType == TargetRangeType.FirstPartySingle)
                .Select(item => (int)item.Id).Where(id => progress.TryGetFieldItem(id, out _)).Take(2).ToArray();
            int[] equipmentCandidates = resources.GetGameItemInfos().Values.Where(item => item.Type == equipmentType)
                .Select(item => (int)item.Id).Where(id => progress.CanEquip(0, equipmentSlot, id)).Take(2).ToArray();
            Assert.That(medicines.Length, Is.EqualTo(2));
            Assert.That(equipmentCandidates.Length, Is.EqualTo(2));
            foreach (int id in medicines.Concat(equipmentCandidates))
                Assert.That(inventory.TryAdd(id, 3), Is.True);

            int fieldSkill = -1;
            int battleSkill = -1;
            foreach (int id in resources.GetSkillInfos().Keys)
            {
                progress.Execute(new ActorAddSkillCommand(0, id));
                if (progress.TryGetFieldSkill(actor, id, out _))
                    fieldSkill = id;
                else
                    battleSkill = id;
                if (fieldSkill >= 0 && battleSkill >= 0)
                    break;
            }
            Assert.That(fieldSkill, Is.GreaterThanOrEqualTo(0));
            Assert.That(battleSkill, Is.GreaterThanOrEqualTo(0));
            menu.ShowMenu();

            foreach (bool pointer in new[] { true, false })
            {
                menu.ShowNativeInventory(selected: medicines[0]);
                yield return null;
                int medicine = medicines[pointer ? 0 : 1];
                if (pointer)
                    SubmitEntry(NamedRow("ItemRow " + medicine), pointer: true);
                Button previewItem = NamedRow("ItemRow " + medicines[1]);
                PreviewEntry(previewItem, pointer);
                Assert.That(NativeLabel("DetailName"), Is.EqualTo(resources.GetGameItemInfos()[medicines[1]].Name));
                if (pointer)
                    EndRowHover(previewItem);
                Assert.That(inventory.GetQuantity(medicines[1]), Is.GreaterThanOrEqualTo(3), "Browsing must not consume items");
                SubmitEntry(ButtonFor("使用"), pointer);
                Assert.That(View().Title, Is.EqualTo(resources.GetGameItemInfos()[medicine].Name));

                Assert.That(progress.TryEquip(0, equipmentSlot, 0), Is.True);
                menu.ShowNativeEquipment(actor, equipmentSlot, selected: equipmentCandidates[0]);
                yield return null;
                int equipment = equipmentCandidates[pointer ? 0 : 1];
                if (pointer)
                    SubmitEntry(NamedRow("EquipRow " + equipment), pointer: true);
                Button previewEquipment = NamedRow("EquipRow " + equipmentCandidates[1]);
                PreviewEntry(previewEquipment, pointer);
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(resources.GetGameItemInfos()[equipmentCandidates[1]].Name));
                if (pointer)
                    EndRowHover(previewEquipment);
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.Zero, "Browsing must not equip items");
                SubmitEntry(ButtonFor("装备"), pointer);
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.EqualTo(equipment));
                int candidate = equipmentCandidates[pointer ? 1 : 0];
                menu.ShowNativeEquipment(actor, equipmentSlot, selected: candidate);
                string candidateBadge = NativeLabel("EquipDetailBadge");
                string candidateDescription = NativeLabel("EquipDetailDesc");
                Button unequip = ButtonFor("卸下");
                PreviewEntry(unequip, pointer);
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("卸下预览"));
                if (pointer)
                {
                    EndRowHover(unequip);
                }
                else
                {
                    Button fillSlots = ButtonFor("填补空装备栏");
                    EventSystem.current.SetSelectedGameObject(fillSlots.gameObject);
                    yield return Wait(() => NativeLabel("EquipDetailBadge") == candidateBadge, "unequip preview restored");
                    Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(fillSlots.gameObject));
                }

                Assert.That(NativeLabel("EquipDetailBadge"), Is.EqualTo(candidateBadge));
                Assert.That(NativeLabel("EquipDetailDesc"), Is.EqualTo(candidateDescription));
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(resources.GetGameItemInfos()[candidate].Name));
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.EqualTo(equipment));
                SubmitEntry(ButtonFor("装备"), pointer);
                Assert.That(progress.GetEquipment(0, equipmentSlot), Is.EqualTo(candidate));

                menu.ShowNativeSkills(actor, selected: battleSkill);
                View().Content.GetComponentsInChildren<Button>().Single(button => button.name == "SkillTabAll").onClick.Invoke();
                menu.ShowNativeSkills(actor, selected: battleSkill);
                yield return null;
                Button fieldRow = NamedRow("SkillRow " + fieldSkill);
                if (pointer)
                {
                    SubmitEntry(fieldRow, pointer: true);
                    Button battleRow = NamedRow("SkillRow " + battleSkill);
                    PreviewEntry(battleRow, pointer: true);
                    Assert.That(ButtonFor("施放").interactable, Is.True);
                    EndRowHover(battleRow);
                }
                else
                {
                    PreviewEntry(fieldRow, pointer: false);
                }
                SubmitEntry(ButtonFor("施放"), pointer);
                Assert.That(progress.TryGetSkillInfo(fieldSkill, out var skill), Is.True);
                Assert.That(View().Title, Is.EqualTo(skill.Name));
            }
            menu.HideMenu();
        }

        private static Button NamedRow(string name) =>
            View().Content.GetComponentsInChildren<Button>().Single(candidate => candidate.name == name);

        private static string NativeLabel(string name) =>
            View().Content.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == name).text;

        private static void EndRowHover(Button button) =>
            ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);

        private static void PreviewEntry(Button button, bool pointer)
        {
            if (pointer)
                ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            else
            {
                EventSystem.current.SetSelectedGameObject(null);
                EventSystem.current.SetSelectedGameObject(button.gameObject);
            }
        }

        private static void SubmitEntry(Button button, bool pointer)
        {
            Assert.That(button.interactable, Is.True);
            if (pointer)
                ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current)
                {
                    pointerId = -1,
                    button = PointerEventData.InputButton.Left,
                }, ExecuteEvents.pointerClickHandler);
            else
            {
                EventSystem.current.SetSelectedGameObject(button.gameObject);
                ExecuteEvents.Execute(button.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PointerSelectionDoesNotMoveThePressedRowAndOldPagesCannotSubmit()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            foreach (int id in Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing).Take(20).Select(item => (int)item.Id))
                inventory.TryAdd(id, 1);
            menu.ShowMenu();
            menu.ShowNativeInventory();
            yield return null;
            var scroll = View().Scrolls.FirstOrDefault(item => item.content.GetComponentsInChildren<Button>().Length > 4);
            Assert.That(scroll, Is.Not.Null);
            var row = scroll.content.GetComponentsInChildren<Button>()[2];
            Vector2 offset = scroll.content.anchoredPosition;
            ExecuteEvents.Execute(row.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.selectHandler);
            Assert.That(scroll.content.anchoredPosition, Is.EqualTo(offset));
            GameObject oldPage = View().Content.gameObject;
            menu.ShowNativeEquipment((PlayerActorId)0);
            Assert.That(oldPage.activeSelf, Is.False, "A deferred destroy cannot leave live click targets");
            Assert.That(row.interactable, Is.False);
            Assert.That(View().ActorRequested, Is.Not.Null);
            Call(menu, "NativeConfirm", "test", "confirm", (Action)(() => menu.ShowNativeParty()), (Action)(() => { }));
            Assert.That(View().ActorRequested, Is.Null, "A modal cannot switch the actor or leave through stale shortcuts");
            Assert.That(View().TabRequested, Is.Null);
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ActualDealerPurchaseAndSaleSettleOnceAndLeaveReturnsToGameplay()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            using var catalog = ResourceCatalog.OpenBattleRuntimeData(resources.DataRoot, resources.Codepage);
            var shop = catalog.Entries.Where(entry => entry.Path.Contains("\\DealScript\\", StringComparison.OrdinalIgnoreCase) && entry.Extension == ".txt")
                .Select(entry => (Path: entry.Path[(entry.Path.IndexOf('\\') + 1)..], Script: ServiceScript.Read(resources, entry.Path[(entry.Path.IndexOf('\\') + 1)..])))
                .First(entry => entry.Script != null && entry.Script.Stock.Any(id => inventory.TryGetItemInfo(id, out var item) && item.Type == ItemType.Healing && item.Price > 0));
            int itemId = shop.Script.Stock.First(id => inventory.TryGetItemInfo(id, out var item) && item.Type == ItemType.Healing && item.Price > 0);
            inventory.TryGetItemInfo(itemId, out var itemInfo);
            Pal3.Instance.Execute(new InventoryAddMoneyCommand(100000));
            int before = inventory.GetQuantity(itemId);
            int money = inventory.GetTotalMoney();
            Pal3.Instance.Execute(new UIShowDealerMenuCommand(shop.Path));
            yield return null;
            yield return null;
            Assert.That(Get<MainMenu>().IsServiceMenuOpen, Is.True);
            yield return Activate(ButtonFor("购买"), "touch");
            yield return Activate(ButtonFor(itemInfo.Name), "touch");
            Capture(View(), "Trade-buy");
            yield return Activate(ButtonFor("确认购买"), "touch");
            Assert.That(inventory.GetQuantity(itemId), Is.EqualTo(before + 1));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - itemInfo.Price));
            yield return Activate(ButtonFor("返回"), "pad");
            yield return Activate(ButtonFor("出售"), "pad");
            yield return Activate(ButtonFor(itemInfo.Name), "pad");
            yield return Activate(ButtonFor("确认出售"), "pad");
            Assert.That(inventory.GetQuantity(itemId), Is.EqualTo(before));
            Assert.That(inventory.GetTotalMoney(), Is.EqualTo(money - itemInfo.Price + itemInfo.Price / 2));
            yield return Activate(ButtonFor("返回"), "pad");
            yield return Activate(ButtonFor("离开"), "pad");
            Assert.That(Get<MainMenu>().IsServiceMenuOpen, Is.False);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        private static int SingleTargetHealingMedicine(PlayerProgressManager progress)
        {
            return Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Healing && item.TargetRangeType == TargetRangeType.FirstPartySingle)
                .Select(item => (int)item.Id).First(id => progress.TryGetFieldItem(id, out var item) &&
                    item.AttributeImpacts.TryGetValue(ActorAttributeType.Hp, out var effect) && effect.Value > 0);
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GamepadMedicineSubmitOpensTargetsAndConsumesOnlyOnConfirmation()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, 0, 1));
            int medicine = SingleTargetHealingMedicine(progress);
            Assert.That(inventory.TryAdd(medicine, 2), Is.True);
            int quantity = inventory.GetQuantity(medicine);
            menu.ShowMenu();
            menu.ShowNativeInventory(selected: medicine);
            yield return null;
            // Use the actual iOS Switch layout. Its B label is the south button.
            var pad = (Gamepad)InputSystem.AddDevice("SwitchProGamepadiOS");
            try
            {
                yield return null;
                EventSystem.current.SetSelectedGameObject(NamedRow("ItemRow " + medicine).gameObject);
                foreach (float value in new[] { 1f, 0f })
                {
                    using (StateEvent.From(pad, out InputEventPtr state))
                    {
                        pad.buttonSouth.WriteValueIntoEvent(value, state);
                        InputSystem.QueueEvent(state);
                    }
                    yield return null;
                }
                yield return null;
            }
            finally
            {
                InputSystem.RemoveDevice(pad);
            }
            Assert.That(View().Title, Is.EqualTo(Get<GameResourceProvider>().GetGameItemInfos()[medicine].Name));
            Assert.That(inventory.GetQuantity(medicine), Is.EqualTo(quantity));
            yield return Activate(ButtonFor(progress.GetName(0)), "pad");
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.GreaterThan(1));
            Assert.That(inventory.GetQuantity(medicine), Is.EqualTo(quantity - 1));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MedicineUsesNativePortraitTargetsAndConsumesOneItem()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            Pal3.Instance.Execute(new ActorSetAttributeValueCommand(0, 0, 1));
            int medicine = SingleTargetHealingMedicine(progress);
            inventory.TryAdd(medicine, 2);
            int quantity = inventory.GetQuantity(medicine);
            menu.ShowMenu();
            menu.ShowNativeInventory(selected: medicine);
            yield return null;
            yield return Activate(ButtonFor("使用"), "touch");
            Capture(View(), "Medicine-targets");
            yield return Activate(ButtonFor(progress.GetName(0)), "touch");
            Assert.That(progress.GetCurrentAttributes(0)[0], Is.GreaterThan(1));
            Assert.That(inventory.GetQuantity(medicine), Is.EqualTo(quantity - 1));
            yield return Activate(ButtonFor("返回"), "pad");
            Assert.That(View().Title, Is.EqualTo("物品"));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator SystemSettingsRemainReachableAndNotesRenderAboveMenus()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowNativeSystem");
            yield return null;
            // A stationary repeated touch must not reuse the last mouse position.
            var module = EventSystem.current.GetComponent<InputSystemUIInputModule>();
            Assert.That(module.pointerBehavior, Is.EqualTo(UIPointerBehavior.AllPointersAsIs));
            yield return Activate(ButtonFor("设置"), "touch");
            Assert.That(View().Title, Is.EqualTo("游戏设置"));
            var canvas = View().Root.GetComponentInParent<Canvas>();
            Pal3.Instance.Execute(new UIDisplayNoteCommand("菜单操作提示"));
            yield return null;
            var native = Field(Get<UI.InformationManager>(), "_nativeInformation");
            var notes = (RectTransform)Field(native, "_note");
            Assert.That(notes.gameObject.activeInHierarchy, Is.True);
            Assert.That(notes.GetComponentInParent<Canvas>().sortingOrder, Is.GreaterThan(canvas.sortingOrder));
            Capture(View(), "Settings-input");
            yield return Activate(ButtonFor("关闭设置"), "pad");
            Assert.That(View().Title, Is.Not.EqualTo("游戏设置"));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ResetClosesOriginalSavePickerAndLeavesTheHiddenMenuInactive()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var canvas = (CanvasGroup)Field(menu, "_mainMenuCanvasGroup");
            menu.ShowMenu();
            Call(menu, "ShowOriginalSavePicker");
            Assert.That(FileBrowser.IsOpen, Is.True);
            try
            {
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(FileBrowser.IsOpen, Is.False);
                Assert.That(menu.IsOpen, Is.False);
                Assert.That(canvas.interactable, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.Not.EqualTo(GameState.UI));
            }
            finally
            {
                if (FileBrowser.IsOpen)
                    FileBrowser.HideDialog();
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScriptSystemMenuReplacesAnOpenPartyMenuAndCanClose()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var saves = Get<SaveManager>();
            var states = Get<GameStateManager>();
            menu.ShowMenu();
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.UI));

            Pal3.Instance.Execute(new UIShowSystemMenuCommand());
            Assert.That(menu.IsOpen, Is.True);
            Assert.That(menu.IsServiceMenuOpen, Is.True);
            Assert.That(saves.NativeSystemSaveEnabled, Is.True);

            menu.CloseServiceMenu();
            Assert.That(menu.IsOpen, Is.False);
            Assert.That(saves.NativeSystemSaveEnabled, Is.False);
            Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }
#endif

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator InvestmentDraggingKeepsThePageAliveAndGamepadConfirmsTheDisplayedAmount()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            int confirmed = 0;
            menu.NativeRenderPawnshopInvest(0, 0, 100000, 10000, 100000,
                amount => confirmed = amount, () => menu.ShowNativeParty());
            yield return null;
            GameObject page = View().Content.gameObject;
            Slider slider = View().Content.GetComponentsInChildren<Slider>().Single();
            var mouse = Mouse.current;
            if (mouse == null || mouse.native)
                mouse = InputSystem.AddDevice<Mouse>();
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)slider.transform;
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 start = (corners[0] + corners[2]) * .5f;
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = start }, hits);
            Assert.That(hits.Count > 0 && (hits[0].gameObject == slider.gameObject || hits[0].gameObject.transform.IsChildOf(slider.transform)), Is.True,
                "Investment slider hit: " + string.Join(" > ", hits.Take(6).Select(hit => hit.gameObject.name)));
            InputSystem.QueueStateEvent(mouse, new MouseState { position = start });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = start }.WithButton(MouseButton.Left));
            yield return null;
            Vector2 end = Vector2.Lerp(corners[0], corners[3] + (corners[2] - corners[3]) * .8f, .9f);
            InputSystem.QueueStateEvent(mouse, new MouseState { position = end }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = end });
            yield return null;
            Assert.That(slider.value, Is.GreaterThan(.5f));
            Assert.That(View().Content.gameObject, Is.SameAs(page), "Dragging must retain slider and pointer capture");
            int expected = Mathf.RoundToInt(1 + slider.value * 99999);
            Button confirm = View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label.StartsWith("确认投资 ")).GetComponent<Button>();
            Capture(View(), "Pawnshop-invest");
            yield return Activate(confirm, "pad");
            Assert.That(confirmed, Is.EqualTo(expected));
            confirmed = 0;
            menu.NativeRenderPawnshopInvest(0, 0, 100000, 10000, 100000,
                amount => confirmed = amount, () => menu.ShowNativeParty());
            yield return null;
            Button maximum = View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label.StartsWith("全部 (")).GetComponent<Button>();
            yield return Activate(maximum, "pad");
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Not.Null,
                "Disabling the selected boundary button must restore gamepad focus");
            yield return Activate(ButtonFor("确认投资 100000 文"), "pad");
            Assert.That(confirmed, Is.EqualTo(100000));
            menu.HideMenu();
        }

#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TitleGalleryPlaysAndSkipsAnInstalledVideoThenCancelsWithoutReopening()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
            yield return Wait(() => menu.IsOpen, "return to title");
            yield return null;
            Capture(View(), "Title");
            Call(menu, "ShowNativeGallery");
            yield return null;
            Capture(View(), "Gallery-videos");
            string video = Directory.EnumerateFiles(Path.Combine(Get<GameResourceProvider>().DataRoot, "movie"), "*.webm", SearchOption.AllDirectories)
                .Select(Path.GetFileNameWithoutExtension).First();
            var progress = Get<Settings.GameSettings>().Progress;
            string progressKey = (string)Field(progress, "_prefix") + (string)Call(progress, "MovieKey", video);
            bool hadProgress = PlayerPrefs.HasKey(progressKey);
            int previousProgress = PlayerPrefs.GetInt(progressKey);
            PlayerPrefs.DeleteKey(progressKey);
            try
            {
                Assert.That(progress.IsMovieUnlocked(video), Is.False);
                Call(menu, "LaunchNativeGalleryVideo", "RecordsUnseen" + Guid.NewGuid().ToString("N"), 0);
                Assert.That((bool)Field(menu, "_nativeGalleryVideoActive"), Is.False);
                menu.HideMenu();
                Pal3.Instance.Execute(new GameStateChangeRequest(GameState.Cutscene));
                Pal3.Instance.Execute(new PlayVideoCommand(video));
                var player = (UnityEngine.Video.VideoPlayer)Field(Get<Video.VideoManager>(), "_videoPlayer");
                yield return Wait(() => player.isPlaying, "story movie starts");
                Assert.That(Get<Settings.GameSettings>().Progress.IsMovieUnlocked(video), Is.True);
                Get<Video.VideoManager>().GetType().GetMethod("StopVideoInternal", Members).Invoke(Get<Video.VideoManager>(), new object[] { player });
                Pal3.Instance.Execute(new ResetGameStateCommand());
                Assert.That(Get<Settings.GameSettings>().Progress.IsMovieUnlocked(video), Is.True, "Resetting game progress must preserve gallery flags");
                Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                yield return Wait(() => menu.IsOpen, "restore title before gallery replay");
                yield return null;
                Call(menu, "ShowNativeGallery");
                Call(menu, "LaunchNativeGalleryVideo", video, 0);
                Assert.That((bool)Field(menu, "_nativeGalleryVideoActive"), Is.True);
                player = (UnityEngine.Video.VideoPlayer)Field(Get<Video.VideoManager>(), "_videoPlayer");
                yield return Wait(() => player.isPlaying, "installed gallery video starts");
                var keyboard = Keyboard.current;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                yield return Wait(() => !(bool)Field(menu, "_nativeGalleryVideoActive"), "skip restores gallery input");
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.UI));
                Assert.That(menu.IsOpen, Is.True);
                Call(menu, "LaunchNativeGalleryVideo", video, 0);
                player = (UnityEngine.Video.VideoPlayer)Field(Get<Video.VideoManager>(), "_videoPlayer");
                yield return Wait(() => player.isPlaying, "second gallery video starts");
                menu.HideMenu();
                Assert.That((bool)Field(menu, "_nativeGalleryVideoActive"), Is.False);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                Assert.That(menu.IsOpen, Is.False, "A stale playback callback cannot reopen a hidden menu");
            }
            finally
            {
                if (hadProgress)
                    PlayerPrefs.SetInt(progressKey, previousProgress);
                else
                    PlayerPrefs.DeleteKey(progressKey);
                PlayerPrefs.Save();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator MusicGalleryNavigatesToPlayAfterTheRememberedTrackBecomesUnavailable()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var settings = Get<GameSettings>();
            bool previous = settings.IsTurnBasedCombatEnabled;
            try
            {
                menu.GetType().GetField("_isInInitView", Members).SetValue(menu, true);
                menu.ShowMenu();
                var tracks = ((IEnumerable)Call(menu, "GetInstalledNativeGalleryMusic")).Cast<object>().ToArray();
                int combatTrack = Array.FindIndex(tracks, track => (bool)Field(track, "IsCombatTrack"));
                Assert.That(combatTrack, Is.GreaterThanOrEqualTo(0));
                Assert.That(tracks.Any(track => !(bool)Field(track, "IsCombatTrack")), Is.True);
                menu.GetType().GetField("_nativeGallerySelectedMusic", Members).SetValue(menu, combatTrack);
                settings.IsTurnBasedCombatEnabled = false;

                Call(menu, "ShowNativeGalleryMusic");
                yield return null;

                int selected = (int)Field(menu, "_nativeGallerySelectedMusic");
                Assert.That((bool)Field(tracks[selected], "IsCombatTrack"), Is.False);
                Assert.That(ButtonFor("播放试听").navigation.mode, Is.EqualTo(Navigation.Mode.Explicit));

                Button blocked = View().Content.GetComponentsInChildren<NativeMenuControl>()
                    .First(control => control.Label.Contains("（战斗已关）")).GetComponent<Button>();
                PreviewEntry(blocked, pointer: true);
                Assert.That((int)Field(menu, "_nativeGallerySelectedMusic"), Is.EqualTo(selected));
                Assert.That(ButtonFor("播放试听").interactable, Is.True);
                EndRowHover(blocked);
            }
            finally
            {
                settings.IsTurnBasedCombatEnabled = previous;
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ClosingWorldMapAndStartingTravelRestoreCutsceneInputWhileScriptsArePending()
        {
            yield return BootAndEnter();
            var map = Get<GameSystems.WorldMap.WorldMapManager>();
            var scripts = Get<ScriptManager>();
            var states = Get<GameStateManager>();
#if PAL3
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            InputAction move = EventSystem.current.GetComponent<InputSystemUIInputModule>().move.action;
            int[] rightStick = GetRightStickBindings(move);
            Assert.That(rightStick, Has.Length.EqualTo(4));
            string[] originalPaths = rightStick.Select(index => move.bindings[index].effectivePath).ToArray();
#endif
            int region = GameSystems.WorldMap.WorldMapDefinition.Regions.First(entry => entry.Texture != null).Id;
            Pal3.Instance.Execute(new WorldMapEnableRegionCommand(region, 2));
            Assert.That(map.TryOpenForPlayer(), Is.True);
            Assert.That(Resources.Load<Shader>("Shaders/Pal3WorldMap"), Is.Not.Null, "The runtime map shader must be packaged as a loadable resource");
            Assert.That(GameTimeProvider.Instance.IsPaused, Is.True);
            try
            {
#if PAL3
                Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.All.Empty);
                Assert.That(move.bindings.Any(binding => binding.effectivePath == "<Gamepad>/leftStick/up"), Is.True);
#endif
                var pad = Gamepad.current ?? InputSystem.AddDevice<Gamepad>();
                EventSystem.current.SetSelectedGameObject(null);
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(pad));
                GameObject selected = EventSystem.current.currentSelectedGameObject;
                Assert.That(selected, Is.Not.Null);
                Assert.That(selected.name, Is.EqualTo(WorldMapConstants.WorldMapRegions[region]));
                Call(map, "SelectRegion", region);
                GameObject confirm = EventSystem.current.currentSelectedGameObject;
                Assert.That(confirm.name, Is.EqualTo("确定"));
                EventSystem.current.SetSelectedGameObject(null);
                Pal3.Instance.Execute(new ActiveInputDeviceChangedNotification(Keyboard.current));
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(confirm));
                Assert.That(((GameSystems.WorldMap.WorldMapView)Field(map, "_view")).DismissDialog(), Is.True);

                Assert.That(scripts.AddScript((uint)(100 + region), true), Is.True);
                Call(map, "CloseForPlayer");
#if PAL3
                Assert.That(rightStick.Select(index => move.bindings[index].effectivePath), Is.EqualTo(originalPaths));
#endif
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene), "Pending scripts must recover their input map");
                Assert.That(map.IsVisible(), Is.False);
                scripts.Execute(new ResetGameStateCommand());
                Assert.That(states.TryGoToState(GameState.Gameplay), Is.True);
                Assert.That(map.TryOpenForPlayer(), Is.True);
                Call(map, "Arrive", region);
                Assert.That(states.GetCurrentState(), Is.EqualTo(GameState.Cutscene));
                Assert.That(scripts.GetNumberOfRunningScripts(), Is.GreaterThan(0));
                Assert.That(map.IsVisible(), Is.False);
            }
            finally
            {
                scripts.Execute(new ResetGameStateCommand());
                map.CloseScriptView();
                states.TryGoToState(GameState.Gameplay);
            }
        }

#if PAL3
        [UnityTest, Category("LocalGameData")]
        public IEnumerator SwordFlightRemainsVisibleButDisabledInsideAMaze()
        {
            yield return BootAndEnter();
            Pal3.Instance.Execute(new SceneLoadCommand("m01", "1"));
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "maze setup");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().SceneType, Is.EqualTo(SceneType.Maze));
            Pal3.Instance.Execute(new FeatureEnableSwordSkillCommand(1));
            Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            Call(menu, "ShowNativeSpecial", NativeMenuPage.Sword);
            yield return null;
            var flight = View().Content.GetComponentsInChildren<NativeMenuControl>()
                .Single(control => control.Label == "御剑飞行").GetComponent<Button>();
            Assert.That(flight.interactable, Is.False);
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.Not.EqualTo(flight.gameObject));
            using var sounds = new OperationFeedbackSoundProbe();
            yield return ActivatePointer((RectTransform)flight.transform, "touch");
            sounds.ExpectOnce("wa003");
            Assert.That(flight.interactable, Is.False);
            menu.HideMenu();
        }
#elif PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator ToggleSwitchRestoresItsPersistedAnimationPoseAfterAnEvenToggleCount()
        {
            yield return BootAndEnter();
            var resources = Get<GameResourceProvider>();
            var states = Get<SceneStateManager>();
            var scene = resources.GetGameResourceFile<Core.DataReader.Scn.ScnFile>(FileConstants.GetScnFileVirtualPath("m11", "4"));
            var info = scene.ObjectInfos.First(entry => entry.Id == 9);
            Assert.That(info.Type, Is.EqualTo(SceneObjectType.ToggleSwitch));
            info.SwitchState = 0;
            states.Execute(new SceneSaveGlobalObjectAnimationCompletedCommand(scene.SceneInfo.CityName, scene.SceneInfo.SceneName, info.Id, true));
            var toggle = new Scene.SceneObjects.ToggleSwitchObject(info, scene.SceneInfo);
            try
            {
                toggle.Activate(resources, Core.Primitives.Color.White);
                var renderer = (Rendering.Renderer.CvdModelRenderer)Call(toggle, "GetCvdModelRenderer");
                Assert.That(renderer.GetDefaultAnimationDuration(), Is.GreaterThan(0));
                Assert.That(renderer.GetCurrentAnimationTime(), Is.EqualTo(renderer.GetDefaultAnimationDuration()).Within(.001f));
            }
            finally
            {
                toggle.Deactivate();
                states.Execute(new ResetGameStateCommand());
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator PlayTimePausesInMenusAndReturnsWithAnActualSavedGame()
        {
            yield return BootAndEnter();
            var saves = Get<SaveManager>();
            var menu = Get<MainMenu>();
            double worldTime = GameTimeProvider.Instance.TimeSinceStartup;
            saves.TickPlayTime(3723.25f, isActivePlay: true);
            menu.ShowMenu();
            double elapsed = saves.PlayTimeSeconds;
            yield return null;
            yield return null;
            Assert.That(saves.PlayTimeSeconds, Is.EqualTo(elapsed), "Opening a menu pauses cumulative playtime");
            var shownTime = View().Content.GetComponentsInChildren<TextMeshProUGUI>().Single(label => label.name == "Play time");
            Assert.That(shownTime.text, Is.EqualTo(PlayTimeTracker.Format(elapsed)));
            Assert.That(saves.SaveGameStateToSlot(2), Is.True);
            menu.HideMenu();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(saves.PlayTimeSeconds, Is.Zero);
            Assert.That(saves.TryLoadSlot(2, saves.GetSlotPreview(2).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "restore cumulative time from the actual save slot");
            Assert.That(saves.PlayTimeSeconds, Is.InRange(elapsed, elapsed + 1d));
            Assert.That(GameTimeProvider.Instance.TimeSinceStartup, Is.GreaterThanOrEqualTo(worldTime));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator OriginalWeatherTransitionsAndSaveLoadPreserveWeatherState()
        {
#if PAL3A
            using var poses = new GhostEntryProcessIsolation();
#endif
            using var random = new Native17ProcessScope();
            yield return BootAndEnter();
            using var compatibility = new LegacyCompatibilityScope();
            using var progressAndFiles = new WeatherCheckpointIsolation();
            using var world = new LegacyCheckpointWorldScope();
            using var clockIsolation = new ScreenEffectClockIsolation();
            var effects = Get<Effect.PostProcessing.PostProcessManager>();
            var scripts = Get<ScriptManager>();
#if PAL3
            Pal3.Instance.Execute(new SceneLoadCommand("q15", "q15"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Snow Ridge setup");
            Assert.That(effects.IsSnowActive, Is.False, "The released Snow Ridge town script does not enable snowfall");
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, 236, 23));
            yield return null;
            ScreenEffectsPlayTests.CaptureCamera(UnityEngine.Camera.main, "snow-ridge-town");
            Assert.That(scripts.AddScript(2051), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "original Snow Ridge to Icewind Valley transition");
            Assert.That(Get<SceneManager>().GetCurrentScene().GetSceneInfo().Is("m22", "1"), Is.True);
            Assert.That(effects.IsSnowActive, Is.True, "Original exit script 2051 enables snow after loading Icewind Valley");
            var pCamera = UnityEngine.Camera.main;
            var nativeSnow = pCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow;
            Assert.That(nativeSnow, Is.Not.Null);
            yield return Wait(() => nativeSnow.AliveCount > 100, "actual enabled Icewind world callbacks emit original snow particles");
            Func<bool> pause = GameTimeProvider.Instance.PauseRequested;
            try
            {
                GameTimeProvider.Instance.PauseRequested = () => true;
                Color32[] snowPixels = null, clearPixels = null;
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(pCamera, "icewind-valley-native-snow", pixels => snowPixels = pixels);
                Assert.That(((Material)Field(nativeSnow, "_material")).mainTexture.name.ToLowerInvariant(), Does.EndWith("effect\\snow.dds"));
                Pal3.Instance.Execute(new EffectShowSnowCommand(0));
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(pCamera, "icewind-valley-clear", pixels => clearPixels = pixels);
                Assert.That(snowPixels.Where((pixel, i) => pixel.r > clearPixels[i].r + 10).Count(), Is.GreaterThan(100),
                    "Original script2051 enables the real textured owner; the negative is a distinct normal render frame.");
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = pause;
            }
            Pal3.Instance.Execute(new EffectShowSnowCommand(1));
            Pal3.Instance.Execute(new SceneLoadCommand("m22", "4"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "Icewind Valley setup");
            Assert.That(scripts.AddScript(105), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "original indoor transition");
            Assert.That(effects.IsSnowActive, Is.False);
            Assert.That(scripts.AddScript(106), Is.True);
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "original outdoor transition");
            Assert.That(effects.IsSnowActive, Is.True);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "b"));
#elif PAL3A
            Pal3.Instance.Execute(new SceneLoadCommand("q02", "hs"));
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "snowy Mount Shu setup");
            var camera = UnityEngine.Camera.main;
            Assert.That(camera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.True);
            yield return null;
            var snowPixels = ScreenEffectsPlayTests.CaptureCamera(camera, "mount-shu-snow");
            Pal3.Instance.Execute(new EffectShowSnowCommand(0));
            var clearPixels = ScreenEffectsPlayTests.CaptureCamera(camera, "mount-shu-clear");
            Assert.That(snowPixels.Where((pixel, i) => pixel.r > clearPixels[i].r + 10).Count(), Is.GreaterThan(100));
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "n04"));
#endif
            yield return Wait(() => scripts.GetNumberOfRunningScripts() == 0, "clear-weather setup");
            var activeCamera = UnityEngine.Camera.main;
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.False);
            Pal3.Instance.Execute(new EffectShowSnowCommand(1));
            Pal3.Instance.Execute(new SceneEnableRainCommand(1));
            Pal3.Instance.Execute(new EffectSetScreenEffectCommand(1));
            var saves = Get<SaveManager>();
            var layer = Get<SceneManager>().GetCurrentScene().GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.IsWalkable());
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            Assert.That(saves.SaveGameStateToSlot(3), Is.True);
            Assert.That(saves.TryLoadSlot(3, saves.GetSlotPreview(3).Revision, () => { }, out bool changed), Is.True);
            Assert.That(changed, Is.False);
            yield return Wait(() => !saves.IsRestoring, "restore weather from the actual save slot");
            Assert.That(effects.IsRainActive, Is.True);
#if PAL3
            Assert.That(effects.IsSnowActive, Is.True);
#endif
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(1));
#if PAL3
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.True);
#elif PAL3A
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.True,
                "The new known Snow1 checkpoint overrides A q01/n04's non-snow fallback.");
#endif
#if PAL3
            var restoredSnow = activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow;
            Assert.That(restoredSnow, Is.Not.Null);
            yield return Wait(() => restoredSnow.AliveCount > 100, "cross-city and saved-weather restore keeps a live textured snow owner");
            Func<bool> restoredPause = GameTimeProvider.Instance.PauseRequested;
            try
            {
                GameTimeProvider.Instance.PauseRequested = () => true;
                // Filter and rain are intentionally removed only after their
                // preserved restore assertions, to isolate actual snow pixels.
                Pal3.Instance.Execute(new SceneEnableRainCommand(0));
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(-1));
                Color32[] restoredPixels = null, restoredClear = null;
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(activeCamera, "restored-city-native-snow", pixels => restoredPixels = pixels);
                Assert.That(((Material)Field(restoredSnow, "_material")).mainTexture.name.ToLowerInvariant(), Does.EndWith("effect\\snow.dds"));
                Pal3.Instance.Execute(new EffectShowSnowCommand(0));
                yield return ScreenEffectsPlayTests.CaptureCameraAfterFrames(activeCamera, "restored-city-snow-clear", pixels => restoredClear = pixels);
                Assert.That(restoredPixels.Where((pixel, i) => pixel.r > restoredClear[i].r + 10).Count(), Is.GreaterThan(100));
                Pal3.Instance.Execute(new EffectShowSnowCommand(1));
                Pal3.Instance.Execute(new SceneEnableRainCommand(1));
                Pal3.Instance.Execute(new EffectSetScreenEffectCommand(1));
            }
            finally
            {
                GameTimeProvider.Instance.PauseRequested = restoredPause;
            }
#endif
            Pal3.Instance.Execute(new ResetGameStateCommand());
            Assert.That(effects.IsRainActive, Is.False);
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().Snow, Is.False);
            Assert.That(effects.GetCurrentAppliedEffectMode(), Is.EqualTo(-1));
#if PAL3
            Assert.That(activeCamera.GetComponent<Rendering.ScreenEffects.Pal3ScreenEffects>().ParticleSnow.AliveCount, Is.Zero);
#endif
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ScreenFadesAndShakeRespondToTheirScriptCommands()
        {
            yield return BootAndEnter();
            var camera = Get<global::Pal3.Game.Camera.CameraManager>();
            var curtain = (Image)Field(camera, "_curtainImage");
            foreach (bool white in new[] { false, true })
            {
                if (white)
                    Pal3.Instance.Execute(new CameraFadeOutWhiteCommand());
                else
                    Pal3.Instance.Execute(new CameraFadeOutCommand());
                yield return Wait(() => curtain.color.a > .99f, "fade out");
                Assert.That(curtain.color.r, Is.EqualTo(white ? 1f : 0f));
                if (white)
                    Pal3.Instance.Execute(new CameraFadeInWhiteCommand());
                else
                    Pal3.Instance.Execute(new CameraFadeInCommand());
                yield return Wait(() => curtain.color.a < .01f, "fade in");
            }
            Vector3 before = camera.GetCameraTransform().Position;
            Pal3.Instance.Execute(new CameraShakeEffectCommand(.2f, 20f));
            bool moved = false;
            float deadline = Time.realtimeSinceStartup + .5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                moved |= (camera.GetCameraTransform().Position - before).sqrMagnitude > .00001f;
                yield return null;
            }
            Assert.That(moved, Is.True, "Shake command changes the camera position during its duration");
            Assert.That(Field(camera, "_cameraPositionBeforeShake"), Is.Null, "Shake completes without retaining a displacement");
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator LongDialogueChoicesScrollToGamepadFocusAndAcceptTouch()
        {
            yield return BootAndEnter();
            var pad = Gamepad.current ?? InputSystem.AddDevice<Gamepad>();
            InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadDown));
            yield return null;
            InputSystem.QueueStateEvent(pad, new GamepadState());
            yield return null;
            object[] choices = Enumerable.Range(0, 10).Select(index => (object)$"选项 {index + 1}：继续前往目的地，途中留意同伴和任务线索。这条长选项需要自动换行。").ToArray();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(choices));
            yield return null;
            yield return null;
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            var buttons = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).ToArray();
            var scroll = (ScrollRect)Field(dialogue, "_choiceScroll");
            Assert.That(scroll.content.rect.height, Is.GreaterThan(scroll.viewport.rect.height));
            Bounds firstRow = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, buttons[0].transform);
            Bounds secondRow = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, buttons[1].transform);
            Vector3 gap = new(0, (firstRow.min.y + secondRow.max.y) / 2);
            Assert.That(scroll.viewport.rect.Contains((Vector2)gap), Is.True);
            var pointer = new PointerEventData(EventSystem.current)
            {
                position = RectTransformUtility.WorldToScreenPoint(null, scroll.viewport.TransformPoint(gap)),
                scrollDelta = Vector2.down,
            };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer, hits);
            Assert.That(hits.FirstOrDefault().gameObject, Is.EqualTo(scroll.viewport.gameObject));
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, pointer, ExecuteEvents.scrollHandler);
            Assert.That(scroll.verticalNormalizedPosition, Is.LessThan(1));
            scroll.verticalNormalizedPosition = 1;

            Button first = buttons[0].GetComponentInChildren<Button>();
            EventSystem.current.SetSelectedGameObject(null);
            Vector2 partialRow = new(0, firstRow.size.y / 2);
            scroll.content.anchoredPosition = partialRow;
            pointer.button = PointerEventData.InputButton.Left;
            ExecuteEvents.Execute(first.gameObject, pointer, ExecuteEvents.pointerEnterHandler);
            Assert.That(scroll.content.anchoredPosition, Is.EqualTo(partialRow), "Hover must keep the partially visible option in place");
            ExecuteEvents.Execute(first.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            Assert.That(scroll.content.anchoredPosition, Is.EqualTo(partialRow), "Pointer selection must not move the hit target");
            scroll.verticalNormalizedPosition = 1;
            EventSystem.current.SetSelectedGameObject(first.gameObject);

            for (int index = 1; index < buttons.Length; index++)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.DpadDown));
                yield return null;
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
            }
            Button last = buttons.Last().GetComponentInChildren<Button>();
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(last.gameObject));
            Bounds visible = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, buttons.Last().transform);
            Assert.That(visible.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1));
            Assert.That(visible.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1));
            yield return Activate(last, "touch");
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.EqualTo(9));
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator ChainedDialogueChoicesKeepTheFirstNewOptionInsideTheViewport()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            object[] oldChoices = Enumerable.Range(0, 10).Select(index => (object)$"旧选项 {index + 1}").ToArray();
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(oldChoices));
            yield return null;
            ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).Last().GetComponentInChildren<Button>().onClick.Invoke();
            // A script can immediately open the next choice before Unity destroys the old rows.
            Pal3.Instance.Execute(new DialogueAddSelectionsCommand(new object[] { "接下来的第一项", "接下来的第二项" }));
            var first = ((IEnumerable<GameObject>)Field(dialogue, "_selectionButtons")).First().GetComponentInChildren<Button>();
            first.Select();
            var scroll = (ScrollRect)Field(dialogue, "_choiceScroll");
            Bounds visible = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, first.transform);
            Assert.That(visible.min.y, Is.GreaterThanOrEqualTo(scroll.viewport.rect.yMin - 1));
            Assert.That(visible.max.y, Is.LessThanOrEqualTo(scroll.viewport.rect.yMax + 1));
            first.onClick.Invoke();
            Assert.That(dialogue.GetDialogueSelectionButtonIndex(), Is.Zero);
            Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TimedDialogueKeepsItsFlashingFeedbackAndResetRestoresOpacity()
        {
            yield return BootAndEnter();
            var dialogue = Get<GameSystems.Dialogue.DialogueManager>();
            Pal3.Instance.Execute(new DialogueRenderTextWithTimeLimitCommand("请及时选择。"));
            yield return new WaitForSeconds(.2f);
            var background = (CanvasGroup)Field(dialogue, "_nativeDialogueBackground");
            float minimum = 1, maximum = 0;
            for (int sample = 0; sample < 8; sample++)
            {
                yield return new WaitForSeconds(.08f);
                minimum = Mathf.Min(minimum, background.alpha);
                maximum = Mathf.Max(maximum, background.alpha);
            }
            Assert.That(maximum - minimum, Is.GreaterThan(.1f));
            dialogue.Execute(new ResetGameStateCommand());
            Assert.That(background.alpha, Is.EqualTo(1));
        }

        private const string MutedMusicProfile = "music-binding-muted-v1";
        private const string MutedMusicCompany = "Pal3 Native Menus QA Video Music Binding 20261130 v5 game-only";

        private static bool UsesMutedMusicBindingProfile()
        {
            string profile = Environment.GetEnvironmentVariable("PAL3_QA_AUDIO_PROFILE");
            if (string.IsNullOrEmpty(profile))
                return false;
            Assert.That(profile, Is.EqualTo(MutedMusicProfile), "Unknown audio profiles must fail closed.");
            Assert.That(Application.companyName, Is.EqualTo(MutedMusicCompany));
            Assert.That(new[]
            {
                nameof(ExplicitBattleMusicRestoresSceneAfterReplacingScriptAndRespectsLaterOverrides),
                nameof(MenuClickAudioNewStoryBindsAcrossReset),
                nameof(OperationFeedbackAudioSaveUiFeedbackSurvivesImmediateTitleResetColdAndWarmAndCleansUp),
                nameof(World3DAnd2DLoopSfxMuteAcrossCombatGameOverAndVideoPreserveUserMute),
                nameof(TradeMusicFollowsTheDealerSessionAndRespectsLaterCommands),
                nameof(VideoMusicRealMovieRestartsSceneAndScriptSourcesAndPreservesLease),
                nameof(VideoMusicNewCueNoneAndResetSupersedeTheOldMovieSnapshot),
                nameof(VideoReentrancyOldExitCannotRetireTheSecondMovieOrConsumeItsMusicSnapshot),
#if PAL3
                nameof(SceneCompletionMiniGameAudioReleasesLoopsAndPreservesNewMusicCommands),
                nameof(PcmFiniteSoundReusesExpiredSilentSlotButKeepsPausedDspVoice),
                nameof(EncampAudioFiveRealRecoveriesShareOneDecodeAndStealOnlyTheOldestOfFourSlots),
                nameof(EncampAudioCanceledLoadsAndStaleLoopLeasesCannotRetireTheReplacementOwner),
#elif PAL3A
                nameof(PcmStopInvalidatesColdLoopAndAllowsImmediateWarmReplay),
#endif
            }.Contains(TestContext.CurrentContext.Test.MethodName), Is.True,
                "Native audio initialization is restricted to the named silent resource-binding tests.");
            return true;
        }

        private static void InitializeQaAudioProfile()
        {
            if (!UsesMutedMusicBindingProfile())
                return;
            // The QA-only editor bootstrap establishes these before Game loads.
            // Read first: a drifting live mixer must not be hidden by this guard.
            Assert.That(AudioListener.pause, Is.True);
            Assert.That(AudioListener.volume, Is.Zero);
            Assert.That(PlayerPrefs.GetFloat(nameof(GameSettings.MusicVolume), -1f), Is.Zero);
            Assert.That(PlayerPrefs.GetFloat(nameof(GameSettings.SfxVolume), -1f), Is.Zero);
            AssertQaAudioMuted();
        }

        private static void AssertMutedMusicBindingOutputs()
        {
            foreach (AudioSource source in Resources.FindObjectsOfTypeAll<AudioSource>())
            {
                Assert.That(source.ignoreListenerPause, Is.False, source.name);
                Assert.That(source.ignoreListenerVolume, Is.False, source.name);
            }
            foreach (var video in Resources.FindObjectsOfTypeAll<UnityEngine.Video.VideoPlayer>())
                Assert.That(video.audioOutputMode, Is.EqualTo(UnityEngine.Video.VideoAudioOutputMode.None), video.name);
            var locator = UnityEngine.Object.FindAnyObjectByType<ServiceLocator>();
            if (locator == null)
                return;
            var services = locator.GetAllRegisteredServices().ToArray();
            var settings = services.OfType<GameSettings>().FirstOrDefault();
            if (settings != null)
            {
                Assert.That(settings.MusicVolume, Is.Zero);
                Assert.That(settings.SfxVolume, Is.Zero);
            }
            var audio = services.OfType<Audio.AudioManager>().FirstOrDefault();
            if (audio != null)
            {
                Assert.That((float)Field(audio, "_musicVolume"), Is.Zero);
                Assert.That((float)Field(audio, "_sfxVolume"), Is.Zero);
                Assert.That(((AudioSource)Field(audio, "_musicPlayer")).volume, Is.Zero);
            }
        }

        private static bool _recordedQaAudioState;

        private static void AssertQaAudioMuted()
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"));
            bool bindingProfile = UsesMutedMusicBindingProfile();
            if (!bindingProfile)
            {
                AudioListener.pause = true;
                AudioListener.volume = 0f;
            }
            var nativeDisabled = typeof(AudioSettings).GetProperty("unityAudioDisabled",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(nativeDisabled, Is.Not.Null, "The installed Unity version must expose its native audio-disabled state.");
            bool disabled = (bool)nativeDisabled.GetValue(null);
            if (!_recordedQaAudioState)
            {
                Debug.Log($"QA audio guard: nativeDisabled={disabled}, paused={AudioListener.pause}, requestedVolume=0, immediateReadback={AudioListener.volume}.");
                _recordedQaAudioState = true;
            }
            if (bindingProfile)
            {
                Assert.That(disabled, Is.False, "The dedicated silent binding profile must create real native clips.");
                Assert.That(AudioListener.volume, Is.Zero, "A live mixer must report actual zero gain.");
                AssertMutedMusicBindingOutputs();
            }
            else
            {
                Assert.That(disabled, Is.True, "Ordinary QA requires the native Unity audio engine to be disabled.");
            }
            Assert.That(AudioListener.pause, Is.True);
        }

        private static IEnumerator BootAndEnter()
        {
            Assert.That(Application.companyName, Does.StartWith("Pal3 Native Menus QA"), "Run only in the isolated QA project");
            if (UsesMutedMusicBindingProfile())
                AssertQaAudioMuted();
            LogAssert.ignoreFailingMessages = true;
            Time.timeScale = 1;
            AudioListener.pause = true;
            AudioListener.volume = 0f;
            Application.runInBackground = true;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            if (Keyboard.current == null || Keyboard.current.native)
                InputSystem.AddDevice<Keyboard>();
            PlayerPrefs.SetString("GameDataFolderPath", Environment.GetEnvironmentVariable(Constants.GameConstants.AppName + "_TEST_DATA_ROOT"));
            if (UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices().OfType<SceneManager>().FirstOrDefault() == null)
            {
                UnityEngine.SceneManagement.SceneManager.LoadScene("Game");
                yield return Wait(() => UnityEngine.Object.FindAnyObjectByType<ServiceLocator>()?.GetAllRegisteredServices()
                    .OfType<MainMenu>().FirstOrDefault()?.IsOpen == true, "title setup");
            }
            foreach (var video in UnityEngine.Resources.FindObjectsOfTypeAll<UnityEngine.Video.VideoPlayer>())
                video.audioOutputMode = UnityEngine.Video.VideoAudioOutputMode.None;
            typeof(EventSystem).GetMethod("OnApplicationFocus", Members)?.Invoke(EventSystem.current, new object[] { true });
            // Verify the native engine state after boot, independently of a
            // listener-volume readback from an engine with no active mixer.
            AssertQaAudioMuted();
            Get<GameSettings>().MusicVolume = 0f;
            Get<GameSettings>().SfxVolume = 0f;
            var menu = Get<MainMenu>();
            menu.HideMenu();
            Pal3.Instance.Execute(new ResetGameStateCommand());
            for (int actor = 0; actor < 4; actor++)
                Get<TeamManager>().AddActor((PlayerActorId)actor);
#if PAL3
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 100000);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "b"));
#elif PAL3A
            Get<IUserVariableStore<ushort, int>>().Set(ScriptConstants.MainStoryVariableId, 40100);
            Pal3.Instance.Execute(new SceneLoadCommand("q01", "n04"));
#endif
            yield return Wait(() => Get<ScriptManager>().GetNumberOfRunningScripts() == 0, "scene scripts");
            Pal3.Instance.Execute(new ActorActivateCommand(0, 1));
            var layer = Get<SceneManager>().GetCurrentScene().GetTilemap().GetLayer(0);
            int spawn = Array.FindIndex(layer.Tiles, tile => tile.IsWalkable());
            Assert.That(spawn, Is.GreaterThanOrEqualTo(0));
            Pal3.Instance.Execute(new ActorSetNavLayerCommand(0, 0));
            Pal3.Instance.Execute(new ActorSetTilePositionCommand(0, spawn % layer.Width, spawn / layer.Width));
            Pal3.Instance.Execute(new ActorEnablePlayerControlCommand(0));
            Pal3.Instance.Execute(new PlayerEnableInputCommand(1));
            Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            yield return Get<global::Pal3.Game.Camera.CameraManager>().FadeForRest(fadeIn: true, out _);
            yield return null;
            AssertQaAudioMuted();
        }

        private static void AssertVisibleControlsFit(NativeMenuView view, string page)
        {
            var viewport = new Vector3[4];
            view.Viewport.GetWorldCorners(viewport);
            foreach (Selectable control in view.Selectables.Where(control => control != null && control.gameObject.activeInHierarchy))
            {
                if (control.GetComponentInParent<ScrollRect>() != null)
                    continue;
                var corners = new Vector3[4];
                ((RectTransform)control.transform).GetWorldCorners(corners);
                Assert.That(corners[0].x, Is.GreaterThanOrEqualTo(viewport[0].x - 3), page + ": " + control.name);
                Assert.That(corners[0].y, Is.GreaterThanOrEqualTo(viewport[0].y - 3), page + ": " + control.name);
                Assert.That(corners[2].x, Is.LessThanOrEqualTo(viewport[2].x + 3), page + ": " + control.name);
                Assert.That(corners[2].y, Is.LessThanOrEqualTo(viewport[2].y + 3), page + ": " + control.name);
            }
        }

        private static IEnumerator WaitForSaveRows()
        {
            Button[] rows = View().Selectables.OfType<Button>()
                .Where(button => button.name.StartsWith("SaveSlot_", StringComparison.Ordinal)).ToArray();
            Assert.That(rows.Length, Is.GreaterThanOrEqualTo(5));
            yield return Wait(() => rows.All(button => button != null && button.transform.Find("SlotNumber") != null),
                "asynchronous save cards");
        }

        private static IEnumerator Activate(Button button, string input)
        {
            if (button != null && button.name.StartsWith("SaveSlot_", StringComparison.Ordinal))
                yield return WaitForSaveRows();
            Assert.That(button != null && button.interactable, Is.True);
            if (input == "pad")
            {
                Canvas.ForceUpdateCanvases();
                var pad = Gamepad.current;
                if (pad == null || pad.native)
                {
                    pad = InputSystem.AddDevice<Gamepad>();
                    // Let the UI module bind the new device before its first submit.
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                }
                yield return NavigateTo(button, pad);
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(GamepadButton.South));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
            }
            else
            {
                yield return ActivatePointer((RectTransform)button.transform, input);
                yield break;
            }
            yield return null;
            yield return null;
        }

        private static IEnumerator ActivatePointer(RectTransform target, string input)
        {
            Canvas.ForceUpdateCanvases();
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, target.TransformPoint(target.rect.center));
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Debug.Log($"Native menu probe {input} {target.name} at {point}: " + string.Join(" > ", hits.Take(6).Select(hit => hit.gameObject.name)));
            Assert.That(hits.Count > 0 && (hits[0].gameObject == target.gameObject || hits[0].gameObject.transform.IsChildOf(target)), Is.True,
                "Expected clickable target: " + target.name);
            if (input == "touch")
            {
                var touch = Touchscreen.current;
                if (touch == null || touch.native)
                {
                    touch = InputSystem.AddDevice<Touchscreen>();
                    // Device changes recheck existing pointer bindings before the first touch press.
                    yield return null;
                }
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = point });
                yield return null;
                InputSystem.QueueStateEvent(touch, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Ended, position = point });
            }
            else
            {
                var mouse = Mouse.current;
                if (mouse == null || mouse.native)
                    mouse = InputSystem.AddDevice<Mouse>();
                // A preceding touch can retire the mouse pointer. Send an actual
                // move before pressing, even when its stored position matches.
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point + Vector2.one * 2f });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point, buttons = 1 });
                yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            }
            yield return null;
            yield return null;
        }

        private static IEnumerator NavigateTo(Selectable target, Gamepad pad)
        {
            if (View()?.DeferInitialSelection == true)
                yield return Wait(() => !View().DeferInitialSelection, "save page initial focus");
            if (EventSystem.current.currentSelectedGameObject == null)
            {
                EventSystem.current.SetSelectedGameObject(EventSystem.current.firstSelectedGameObject);
            }

            Selectable initialOrigin = EventSystem.current.currentSelectedGameObject?.GetComponent<Selectable>();
            ScrollRect initialScroll = initialOrigin != null ? initialOrigin.GetComponentInParent<ScrollRect>() : null;
            ScrollRect targetScroll = target.GetComponentInParent<ScrollRect>();
            Transform lockedScrollContent = initialScroll != null &&
                initialScroll.content != null &&
                targetScroll != initialScroll &&
                initialOrigin.transform.IsChildOf(initialScroll.content)
                ? initialScroll.content
                : null;

            for (int step = 0; step < 64 && EventSystem.current.currentSelectedGameObject != target.gameObject; step++)
            {
                Selectable origin = EventSystem.current.currentSelectedGameObject?.GetComponent<Selectable>();
                Assert.That(origin, Is.Not.Null, "Gamepad requires an initial menu focus");
                Dictionary<Selectable, (Selectable Node, GamepadButton Key)> previous = lockedScrollContent != null
                    ? FindGamepadPath(origin, target, avoidScrollContent: lockedScrollContent)
                    : null;
                if (previous == null || !previous.ContainsKey(target))
                {
                    previous = FindGamepadPath(origin, target, avoidScrollContent: null);
                }

                Assert.That(previous.ContainsKey(target), Is.True,
                    $"Unreachable gamepad action: {target.name} (step={step}, origin={origin.name}, targetInteractable={target.IsInteractable()}, visited={previous.Count})");
                Selectable next = target;
                while (previous[next].Node != origin)
                {
                    next = previous[next].Node;
                }

                GamepadButton key = previous[next].Key;
                InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(key));
                yield return null;
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(next.gameObject),
                    $"Single D-pad step {key} from {origin.name}");
                // Selecting a row can scroll it and rebuild navigation. Compute
                // the next edge from that current graph rather than replaying
                // an entire route calculated before the first scroll.
            }

            Assert.That(EventSystem.current.currentSelectedGameObject, Is.EqualTo(target.gameObject));
        }

        private static Dictionary<Selectable, (Selectable Node, GamepadButton Key)> FindGamepadPath(
            Selectable origin,
            Selectable target,
            Transform avoidScrollContent)
        {
            var previous = new Dictionary<Selectable, (Selectable Node, GamepadButton Key)>();
            var queue = new Queue<Selectable>();
            queue.Enqueue(origin);
            previous[origin] = (null, default);
            while (queue.Count > 0 && !previous.ContainsKey(target))
            {
                Selectable node = queue.Dequeue();
                Navigation nav = node.navigation;
                foreach (var edge in new[]
                {
                    (Node: nav.selectOnUp, Key: GamepadButton.DpadUp),
                    (Node: nav.selectOnDown, Key: GamepadButton.DpadDown),
                    (Node: nav.selectOnLeft, Key: GamepadButton.DpadLeft),
                    (Node: nav.selectOnRight, Key: GamepadButton.DpadRight),
                })
                {
                    if (edge.Node == null || !edge.Node.IsInteractable() || previous.ContainsKey(edge.Node))
                    {
                        continue;
                    }

                    if (avoidScrollContent != null &&
                        edge.Node != target &&
                        edge.Node.transform.IsChildOf(avoidScrollContent))
                    {
                        continue;
                    }

                    previous[edge.Node] = (node, edge.Key);
                    queue.Enqueue(edge.Node);
                }
            }

            return previous;
        }

        private static Button ButtonFor(string label) => View().Content.GetComponentsInChildren<NativeMenuControl>()
            .Where(control => control.Label == label).Select(control => control.GetComponent<Button>()).Last(button => button != null && button.interactable);

        private static int[] GetRightStickBindings(InputAction move) => Enumerable.Range(0, move.bindings.Count)
            .Where(index => move.bindings[index].effectivePath?.StartsWith("<Gamepad>/rightStick/", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();

        private static NativeMenuView View() => (NativeMenuView)Field(Get<MainMenu>(), "_nativeView");

        private static object Field(object target, string name) => target.GetType().GetField(name, Members).GetValue(target);

        private static object Call(object target, string name, params object[] args)
        {
            try
            {
                return target.GetType().GetMethods(Members)
                    .Single(method => method.Name == name && method.GetParameters().Length == args.Length &&
                        method.GetParameters().Select((parameter, index) => args[index] == null ||
                            parameter.ParameterType.IsInstanceOfType(args[index])).All(matches => matches)).Invoke(target, args);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        private static T Get<T>() => ServiceLocator.Instance.Get<T>();

        private static IEnumerator Wait(Func<bool> predicate, string message)
        {
            float deadline = Time.realtimeSinceStartup + 45;
            while (!predicate() && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(predicate(), Is.True, message);
        }

        private static Action SetRenderSize(Vector2Int size)
        {
#if UNITY_EDITOR
            var assembly = typeof(UnityEditor.Editor).Assembly;
            if (Application.isBatchMode)
            {
                // The batch runner has no GameView window. Unity 6000.6 exposes
                // its native size setter on GUIView; an undisplayed instance
                // supplies the native handle without opening an editor window.
                var previousSize = new Vector2(Screen.width, Screen.height);
                var batchView = ScriptableObject.CreateInstance(assembly.GetType("UnityEditor.GUIView"));
                batchView.hideFlags = HideFlags.HideAndDontSave;
                MethodInfo setSize = batchView.GetType().GetMethod(
                    "SetMainPlayModeViewSize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("UnityEditor.GUIView.SetMainPlayModeViewSize");
                MethodInfo setDisplay = batchView.GetType().GetMethod(
                    "SetDisplayViewSize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?? throw new MissingMethodException("UnityEditor.GUIView.SetDisplayViewSize");
                try
                {
                    setSize.Invoke(batchView, new object[] { new Vector2(size.x, size.y) });
                    setDisplay.Invoke(batchView, new object[] { 0, new Vector2(size.x, size.y) });
                }
                catch
                {
                    UnityEngine.Object.DestroyImmediate(batchView);
                    throw;
                }
                return () =>
                {
                    try
                    {
                        setSize.Invoke(batchView, new object[] { previousSize });
                        setDisplay.Invoke(batchView, new object[] { 0, previousSize });
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(batchView);
                    }
                };
            }
            Type viewType = assembly.GetType("UnityEditor.GameView");
            var view = Resources.FindObjectsOfTypeAll(viewType).OfType<UnityEditor.EditorWindow>().FirstOrDefault()
                ?? throw new InvalidOperationException("Render QA requires an existing Game view and never opens an editor window.");
            PropertyInfo selected = viewType.GetProperty("selectedSizeIndex", Members);
            object previous = selected.GetValue(view);
            Type sizes = assembly.GetType("UnityEditor.GameViewSizes");
            object singleton = sizes.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.FlattenHierarchy).GetValue(null);
            // Game view presets belong to the active build target (for example iOS), not always Standalone.
            object groupType = sizes.GetProperty("currentGroupType", Members).GetValue(singleton);
            object group = sizes.GetMethod("GetGroup").Invoke(singleton, new[] { groupType });
            int custom = (int)Call(group, "GetCustomCount");
            previous = (int)previous < (int)Call(group, "GetBuiltinCount") + custom ? previous : 0;
            int index = (int)Call(group, "GetBuiltinCount") + custom;
            object entry = Activator.CreateInstance(assembly.GetType("UnityEditor.GameViewSize"),
                new[] { Enum.Parse(assembly.GetType("UnityEditor.GameViewSizeType"), "FixedResolution"), (object)size.x, size.y, "Native menu QA" });
            Call(group, "AddCustomSize", entry);
            selected.SetValue(view, index);
            view.Repaint();
            return () =>
            {
                selected.SetValue(view, previous);
                Call(group, "RemoveCustomSize", index);
            };
#else
            var previous = new Vector2Int(Screen.width, Screen.height);
            Screen.SetResolution(size.x, size.y, FullScreenMode.Windowed);
            return () => Screen.SetResolution(previous.x, previous.y, FullScreenMode.Windowed);
#endif
        }

        private static Color32[] Capture(NativeMenuView view, string name, bool overlayOnly = false)
        {
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(output))
                Directory.CreateDirectory(output);
            Canvas canvas = view.Viewport.GetComponentInParent<Canvas>();
            RenderMode mode = canvas.renderMode;
            Camera previousCamera = canvas.worldCamera;
            float previousPlaneDistance = canvas.planeDistance;
            var layers = canvas.GetComponentsInChildren<Transform>(true).Select(transform => (Transform: transform, transform.gameObject.layer)).ToArray();
            var cameraObject = new GameObject("Menu QA camera");
            var fallbackCamera = cameraObject.AddComponent<Camera>();
            Camera sceneCamera = Camera.main;
            Camera camera = !overlayOnly && sceneCamera != null && sceneCamera.enabled ? sceneCamera : fallbackCamera;
            int previousMask = camera.cullingMask;
            var target = new RenderTexture(Screen.width, Screen.height, 24);
            RenderTexture active = RenderTexture.active;
            try
            {
                fallbackCamera.enabled = false;
                fallbackCamera.cameraType = overlayOnly ? CameraType.Preview : CameraType.Game;
                if (camera == fallbackCamera)
                {
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                    camera.cullingMask = 1 << 30;
                }
                else
                {
                    camera.cullingMask |= 1 << 30;
                }
                foreach (var entry in layers)
                    entry.Transform.gameObject.layer = 30;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = Mathf.Max(1, camera.nearClipPlane + .1f);
                Canvas.ForceUpdateCanvases();
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                    new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest { destination = target });
                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                Color32[] pixels = image.GetPixels32();
                if (!string.IsNullOrEmpty(output))
                    File.WriteAllBytes(Path.Combine(output, Constants.GameConstants.AppName + "-" + name + ".png"), image.EncodeToPNG());
                UnityEngine.Object.Destroy(image);
                return pixels;
            }
            finally
            {
                RenderTexture.active = active;
                camera.cullingMask = previousMask;
                canvas.renderMode = mode;
                canvas.worldCamera = previousCamera;
                canvas.planeDistance = previousPlaneDistance;
                foreach (var entry in layers)
                    entry.Transform.gameObject.layer = entry.layer;
                UnityEngine.Object.Destroy(cameraObject);
                target.Release();
                UnityEngine.Object.Destroy(target);
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
