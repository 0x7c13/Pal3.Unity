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
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Data;
    using Dev;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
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
#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator StoryReadyPoseUsesEquippedSocketsAndRefreshesOnReplacement()
        {
            using var poses = new GhostEntryProcessIsolation();
            yield return BootAndEnter();
            using var slots = new SceneStorageSlotScope();
            using var compatibility = new LegacyCompatibilityScope();
            using var world = new LegacyCheckpointWorldScope();
            using var paused = new Native17PausedWorld();
            var scene = ObjectMovementLoad("q02", "qn01y");
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            var savedProgress = progress.CaptureProgress();
            var savedItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int savedMoney = inventory.GetTotalMoney();
            try
            {
                Check(PlayerActorId.WenHui, 82209, (false, true), 82201, (true, true));
                Check(PlayerActorId.WangPengXu, 82301, (true, false), 82308, (true, true));
                Check(PlayerActorId.XingXuan, 82402, (false, true), 82409, (true, false));

                scene = LoadMazeWithoutCombatNpcs("m19", "4");
                Check(PlayerActorId.XingXuan, 82414, (true, false), 82405, (false, true), standIn: 23);
            }
            finally
            {
                progress.RestoreProgress(savedProgress);
                inventory.RestoreInventory(savedMoney, savedItems);
            }

            void Check(PlayerActorId actor, int first, (bool Left, bool Right) original, int second, (bool Left, bool Right) replacement,
                int? standIn = null)
            {
                int id = standIn ?? (int)actor;
                Pal3.Instance.Execute(new Core.Command.SceCommands.ActorActivateCommand(id, 1));
                var entity = scene.GetActorGameEntity(id);
                var action = entity.GetComponent<Actor.Controllers.VertexAnimationActorActionController>();
                Assert.That(inventory.TryAdd(first, 1), Is.True);
                Assert.That(inventory.TryAdd(second, 1), Is.True);
                Assert.That(progress.TryEquip((int)actor, EquipmentSlot.Weapon, first), Is.True);
                action.PerformAction("z03", overwrite: true);
                AssertSockets(id, original);
                Assert.That(progress.TryEquip((int)actor, EquipmentSlot.Weapon, second), Is.True);
                Assert.That(scene.GetActor(id).GetWeaponPresentation(), Is.EqualTo(scene.GetActor((int)actor).GetWeaponPresentation()));
                AssertSockets(id, replacement);
                Assert.That(progress.TryEquip((int)actor, EquipmentSlot.Weapon, first), Is.True);
                AssertSockets(id, original);
            }

            void AssertSockets(int id, (bool Left, bool Right) expected)
            {
                var entity = scene.GetActorGameEntity(id);
                var model = Get<GameResourceProvider>().GetGameResourceFile<Core.DataReader.Mv3.Mv3File>(
                    scene.GetActor(id).GetActionFilePath("z03"));
                var renderer = entity.GetComponent<Rendering.Renderer.Mv3ModelRenderer>();
                var nodes = (Engine.Core.Abstraction.IGameEntity[])Field(renderer, "_tagNodes");
                bool Visible(string name)
                {
                    int index = Array.FindIndex(model.TagNodes, tag => tag.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                    Assert.That(index, Is.GreaterThanOrEqualTo(0));
                    return nodes[index]?.NativeObject is GameObject root &&
                        root.GetComponentsInChildren<MeshRenderer>().Any(mesh => mesh.enabled);
                }
                Assert.That(Visible("tag_weapon2"), Is.EqualTo(expected.Left), id.ToString());
                Assert.That(Visible("tag_weapon1"), Is.EqualTo(expected.Right), id.ToString());
            }
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GamepadEquipmentSlotsLinkBothDirectionsAfterNavigationRefresh()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            menu.ShowMenu();
            menu.ShowNativeEquipment((PlayerActorId)0, EquipmentSlot.Clothing, inspectEquipped: true);
            yield return null;
            foreach (var pair in new[] { ("武器", "鞋子"), ("头部", "饰品一"), ("衣服", "饰品二") })
            {
                var left = NamedRow("EquipSlot " + pair.Item1);
                var right = NamedRow("EquipSlot " + pair.Item2);
                Assert.That(left.navigation.selectOnRight, Is.SameAs(right), pair.Item1);
                Assert.That(right.navigation.selectOnLeft, Is.SameAs(left), pair.Item2);
                View().RefreshNavigation();
                Assert.That(left.navigation.selectOnRight, Is.SameAs(right));
                Assert.That(right.navigation.selectOnLeft, Is.SameAs(left));
            }

            var pad = CreateTestDevice<Gamepad>();
            try
            {
                InputSystem.QueueStateEvent(pad, new GamepadState());
                yield return null;
                EventSystem.current.SetSelectedGameObject(NamedRow("EquipSlot 衣服").gameObject);
                foreach (var key in new[] { GamepadButton.DpadRight, GamepadButton.DpadLeft })
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState().WithButton(key));
                    yield return null;
                    InputSystem.QueueStateEvent(pad, new GamepadState());
                    yield return null;
                    string slot = key == GamepadButton.DpadRight ? "饰品二" : "衣服";
                    Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(NamedRow("EquipSlot " + slot).gameObject));
                }
            }
            finally
            {
                InputSystem.RemoveDevice(pad);
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentDescriptionSeparatesWornBonusesFromReplacementChanges()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            var items = Get<GameResourceProvider>().GetGameItemInfos();
#if PAL3
            const int charm = 8127;
            const int pendant = 8123;
#elif PAL3A
            const int charm = 8125;
            const int pendant = 8121;
#endif
            Assert.That(inventory.TryAdd(charm, 1), Is.True);
            Assert.That(inventory.TryAdd(pendant, 1), Is.True);
            Assert.That(progress.TryEquip(0, EquipmentSlot.Accessory2, charm), Is.True);
            menu.ShowMenu();
            menu.ShowNativeEquipment((PlayerActorId)0, EquipmentSlot.Accessory2, selected: pendant);
            yield return null;
            Assert.That(NativeLabel("EquipDetailDesc"), Is.EqualTo(items[pendant].Description.Trim().Replace('$', '\n')));
            Assert.That(NativeLabel("TopWu"), Does.Contain("(-10)"));
            Assert.That(NativeLabel("TopSu"), Does.Contain("(-1)"));

            yield return Activate(NamedRow("EquipSlot 饰品二"), "mouse");
            Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(items[charm].Name));
            Assert.That(NativeLabel("EquipDetailDesc"), Is.EqualTo(items[charm].Description.Trim().Replace('$', '\n')));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentDescriptionShowsMissingEffectsAndActualWeaponStats()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            var items = Get<GameResourceProvider>().GetGameItemInfos();
#if PAL3
            const int pearl = 8152;
            const int weapon = 82206;
            const string weaponStats = "火 武+60";
#elif PAL3A
            const int pearl = 8158;
            const int weapon = 82312;
            const string weaponStats = "火 武+125";
#endif
            var actor = items[weapon].ApplicableActors.Single();
            var team = Get<TeamManager>();
            if (!team.IsActorInTeam(actor))
            {
                team.AddActor(actor);
            }

            Assert.That(inventory.TryAdd(pearl, 1), Is.True);
            Assert.That(inventory.TryAdd(weapon, 1), Is.True);
            menu.ShowMenu();
            menu.ShowNativeEquipment(actor, EquipmentSlot.Accessory2, selected: pearl);
            yield return null;
            string pearlText = NativeLabel("EquipDetailDesc");
            Assert.That(pearlText, Does.Contain("暴击伤害+10%").And.Contain("特技成功率+10%"));
            Assert.That(pearlText.IndexOf("避毒", StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0));
            Assert.That(pearlText.LastIndexOf("避毒", StringComparison.Ordinal), Is.EqualTo(pearlText.IndexOf("避毒", StringComparison.Ordinal)));
            Assert.That(progress.TryEquip((int)actor, EquipmentSlot.Accessory2, pearl), Is.True);
            menu.ShowNativeEquipment(actor, EquipmentSlot.Accessory2, inspectEquipped: true);
            yield return null;
            Assert.That(NativeLabel("EquipDetailDesc"), Does.Contain("暴击伤害+10%"));

            menu.ShowNativeEquipment(actor, EquipmentSlot.Weapon, selected: weapon);
            yield return null;
            Assert.That(NativeLabel("EquipDetailDesc"), Does.Contain(weaponStats).And.Contain("连击×2"));

#if PAL3
            const int crossbow = 82104;
            team.AddActor(PlayerActorId.LongKui);
            Assert.That(inventory.TryAdd(crossbow, 1), Is.True);
            menu.ShowNativeEquipment(PlayerActorId.LongKui, EquipmentSlot.Weapon, selected: crossbow);
            yield return null;
            Assert.That(NativeLabel("EquipDetailDesc"), Is.EqualTo(items[crossbow].Description.Trim().Replace('$', '\n')));

            const int sword = 6603;
            progress.SetMagicSwordCultivation(new global::Pal3.Battle.BattleMagicSword { AttackBonus = 73 }.Capture());
            Assert.That(inventory.TryAdd(sword, 1), Is.True);
            menu.ShowNativeEquipment(PlayerActorId.JingTian, EquipmentSlot.Weapon, selected: sword);
            yield return null;
            Assert.That(NativeLabel("EquipDetailDesc"), Does.Contain("武+73"));
#elif PAL3A
            Assert.That(inventory.TryAdd(8159, 1), Is.True);
            menu.ShowNativeEquipment(actor, EquipmentSlot.Accessory2, selected: 8159);
            yield return null;
            Assert.That(NativeLabel("EquipDetailDesc"), Does.Contain("暴击伤害+20%").And.Contain("每回合气、神恢复5%").And.Contain("经验+5%"));
#endif

            menu.HideMenu();
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentDescriptionShowsBothSpCapacityAndRecovery()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var progress = Get<PlayerProgressManager>();
            var items = Get<GameResourceProvider>().GetGameItemInfos();
            var team = Get<TeamManager>();
            menu.ShowMenu();
            foreach (var (id, slot, bonus) in new[]
            {
                (80005, EquipmentSlot.Hat, 2),
                (83009, EquipmentSlot.Shoes, 4),
                (84024, EquipmentSlot.Clothing, 4),
                (84122, EquipmentSlot.Clothing, 4)
            })
            {
                var wearer = items[id].ApplicableActors.First();
                if (!team.IsActorInTeam(wearer))
                {
                    team.AddActor(wearer);
                }

                int actor = (int)wearer;
                Assert.That(progress.TryEquip(actor, slot, 0), Is.True);
                int before = progress.GetMaximumAttributes(actor)[1];
                Assert.That(inventory.TryAdd(id, 1), Is.True);
                Assert.That(progress.TryEquip(actor, slot, id), Is.True);
                Assert.That(progress.GetMaximumAttributes(actor)[1], Is.EqualTo(before + bonus));
                menu.ShowNativeEquipment(wearer, slot, inspectEquipped: true);
                yield return null;
                string description = NativeLabel("EquipDetailDesc");
                Assert.That(description, Does.Contain($"气上限+{bonus}").And.Contain($"气恢复{bonus}%"), items[id].Name);

                PreviewEntry(EquipmentActionButton("卸下"), pointer: true);
                Assert.That(NativeLabel("EquipDetailDesc"), Does.EndWith($"卸下上限变化：气-{bonus}"), items[id].Name);
                Assert.That(progress.GetMaximumAttributes(actor)[1], Is.EqualTo(before + bonus));

                Assert.That(progress.TryEquip(actor, slot, 0), Is.True);
                menu.ShowNativeEquipment(wearer, slot, selected: id);
                yield return null;
                Assert.That(NativeLabel("EquipDetailDesc"), Is.EqualTo(description), items[id].Name);
            }

            menu.HideMenu();
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentDescriptionOnlyListsActiveBattleEffects()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var inventory = Get<InventoryManager>();
            var items = Get<GameResourceProvider>().GetGameItemInfos();
            var team = Get<TeamManager>();
            menu.ShowMenu();
            foreach (var (id, stats) in new[]
            {
#if PAL3
                (8110, "4%概率反弹"),
                (8114, "10%概率隐身"),
                (8130, "5%概率尝试偷窃"),
                (8133, "使用药品恢复量+10%"),
                (8134, "经验+15%\n战后金钱+5% 战斗中使用药品恢复量+10%"),
                (82001, "水 武+10"),
                (82007, "风 武+80 风毒"),
                (82213, "土 武+120\n连击×2"),
#elif PAL3A
                (8108, "4%概率反弹"),
                (8114, "爆击+10%"),
                (8128, "5%概率尝试偷窃"),
                (8131, "使用药品恢复量+10%"),
                (8132, "经验+15%\n战后金钱+5% 战斗中使用药品恢复量+10%"),
                (8146, "雷 防+5"),
                (8148, "水 武+5 防+15"),
                (82102, "水 武+10\n连击×2"),
                (82104, "火 武+60\n连击×2"),
                (82211, "风 武+105 风毒"),
                (82213, "土 武+160"),
                (82311, "土 武+95\n连击×2"),
                (82510, "雷 武+105"),
#endif
            })
            {
                var item = items[id];
                var wearer = item.ApplicableActors.First();
                if (!team.IsActorInTeam(wearer))
                {
                    team.AddActor(wearer);
                }

                Assert.That(inventory.TryAdd(id, 1), Is.True);
                var slot = item.Type == ItemType.Weapon ? EquipmentSlot.Weapon : EquipmentSlot.Accessory2;
                menu.ShowNativeEquipment(wearer, slot, selected: id);
                yield return null;
                Assert.That(NativeLabel("EquipDetailDesc"), Does.EndWith(stats), item.Name);
            }

            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquippedSlotInspectionShowsWornItemWithoutSelectingOrConsumingCandidates()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            PlayerProgressManager progress = Get<PlayerProgressManager>();
            InventoryManager inventory = Get<InventoryManager>();
            IDictionary<int, GameItemInfo> infos = Get<GameResourceProvider>().GetGameItemInfos();
            int[] weapons = infos.Values.Where(item => item.Type == ItemType.Weapon &&
                progress.CanEquip(0, EquipmentSlot.Weapon, (int)item.Id)).Select(item => (int)item.Id).Take(2).ToArray();
            Assert.That(weapons.Length, Is.EqualTo(2));
            int worn = weapons[0];
            int candidate = weapons[1];
            int originalWeapon = progress.GetEquipment(0, EquipmentSlot.Weapon);
            int originalAccessory = progress.GetEquipment(0, EquipmentSlot.Accessory2);
            int[] affected = new[] { worn, candidate, originalWeapon, originalAccessory }.Where(id => id > 0).Distinct().ToArray();
            var quantities = affected.ToDictionary(id => id, inventory.GetQuantity);

            void SetQuantity(int id, int quantity)
            {
                int current = inventory.GetQuantity(id);
                if (current > 0)
                    Assert.That(inventory.TryTake(id, current), Is.True);
                if (quantity > 0)
                    Assert.That(inventory.TryAdd(id, quantity), Is.True);
            }

            try
            {
                Assert.That(progress.TryEquip(0, EquipmentSlot.Weapon, 0), Is.True);
                Assert.That(progress.TryEquip(0, EquipmentSlot.Accessory2, 0), Is.True);
                foreach (bool spareCopy in new[] { false, true })
                {
                    Assert.That(progress.TryEquip(0, EquipmentSlot.Weapon, 0), Is.True);
                    SetQuantity(worn, spareCopy ? 2 : 1);
                    SetQuantity(candidate, 1);
                    Assert.That(progress.TryEquip(0, EquipmentSlot.Weapon, worn), Is.True);
                    foreach (string input in new[] { "mouse", "touch", "pad" })
                    {
                        menu.HideMenu();
                        Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                        menu.ShowMenu();
                        menu.ShowNativeEquipment((PlayerActorId)0, EquipmentSlot.Weapon, selected: candidate);
                        yield return null;
                        Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(infos[candidate].Name));
                        yield return Activate(NamedRow("EquipSlot 武器"), input);
                        Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(infos[worn].Name), input);
                        Assert.That(NativeLabel("EquipDetailBadge"), Is.EqualTo("当前已装备 · 武器"));
                        Assert.That(NativeLabel("EquipDetailDesc"), Is.Not.Empty);
                        Assert.That(EquipmentActionButton("装备").interactable, Is.False, "Inspecting worn gear must not select a candidate.");
                        Assert.That(EquipmentActionButton("卸下").interactable, Is.False, "Weapons cannot be manually removed.");
                        PreviewEntry(EquipmentActionButton("卸下"), pointer: true);
                        Assert.That(NativeLabel("EquipDetailBadge"), Does.Not.Contain("卸下预览"));
                        Assert.That(NamedRow("EquipSlot 武器").transform.Find("EquippedHighlight").GetComponent<Image>().enabled, Is.True);
                        Assert.That(View().Content.GetComponentsInChildren<Button>().Any(button => button.name == "EquipRow " + worn), Is.EqualTo(spareCopy),
                            "Inspection must not insert the worn copy into the bag list.");
                        Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(worn));
                        Assert.That(inventory.GetQuantity(worn), Is.EqualTo(spareCopy ? 1 : 0));
                        Assert.That(inventory.GetQuantity(candidate), Is.EqualTo(1));

                        Button candidateRow = NamedRow("EquipRow " + candidate);
                        PreviewEntry(candidateRow, pointer: true);
                        Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(infos[candidate].Name));
                        EndRowHover(candidateRow);
                        Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(infos[worn].Name), "Hover exit must restore worn inspection.");
                        if (input == "pad")
                            yield return NavigateTo(candidateRow, Gamepad.current);
                        else
                            yield return Activate(candidateRow, input);
                        Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(infos[candidate].Name));
                        Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("候选装备"));
                        Assert.That(EquipmentActionButton("装备").interactable, Is.True);
                        Assert.That(NamedRow("EquipSlot 武器").transform.Find("EquippedHighlight").GetComponent<Image>().enabled, Is.False);
                        Assert.That(progress.GetEquipment(0, EquipmentSlot.Weapon), Is.EqualTo(worn));
                        Assert.That(inventory.GetQuantity(candidate), Is.EqualTo(1), "Selecting a candidate remains read-only.");

                        yield return Activate(NamedRow("EquipSlot 饰品二"), input);
                        Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo("饰品二：空"));
                        Assert.That(NativeLabel("EquipDetailBadge"), Is.EqualTo("当前未穿戴装备"));
                        Assert.That(EquipmentActionButton("装备").interactable, Is.False);
                        Assert.That(EquipmentActionButton("卸下").interactable, Is.False);
                        Assert.That(NamedRow("EquipSlot 饰品二").transform.Find("EquippedHighlight").GetComponent<Image>().enabled, Is.True);
                    }
                }
            }
            finally
            {
                menu.HideMenu();
                progress.TryEquip(0, EquipmentSlot.Weapon, 0);
                if (originalWeapon > 0)
                {
                    if (inventory.GetQuantity(originalWeapon) == 0)
                        inventory.TryAdd(originalWeapon, 1);
                    progress.TryEquip(0, EquipmentSlot.Weapon, originalWeapon);
                }
                if (originalAccessory > 0)
                {
                    if (inventory.GetQuantity(originalAccessory) == 0)
                        inventory.TryAdd(originalAccessory, 1);
                    progress.TryEquip(0, EquipmentSlot.Accessory2, originalAccessory);
                }
                foreach (int id in affected)
                    SetQuantity(id, quantities[id]);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator UnwearableEquipmentIsVisibleGreyedOutAndBlockedAcrossInputs()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            PlayerProgressManager progress = Get<PlayerProgressManager>();
            InventoryManager inventory = Get<InventoryManager>();
            TeamManager teamManager = Get<TeamManager>();
            IDictionary<int, GameItemInfo> itemInfos = Get<GameResourceProvider>().GetGameItemInfos();

#if PAL3
            const PlayerActorId primaryActor = PlayerActorId.JingTian;
            const int unwearableAccessoryId = 8102; // 香袋 (Wearable: 雪见/龙葵/紫萱)
            const int unwearableShoesId = 83102; // 鹿皮短靴 (Shoes: 雪见)
            const int inventoryCategoryCount = 6;
#elif PAL3A
            const PlayerActorId primaryActor = PlayerActorId.NanGongHuang;
            const int unwearableAccessoryId = 8102; // 香袋 (Wearable: 温慧/王蓬絮)
            int unwearableShoesId = itemInfos.Values
                .Where(info => info.Type == ItemType.Shoes &&
                    !progress.CanEquip((int)primaryActor, EquipmentSlot.Shoes, (int)info.Id))
                .Select(info => (int)info.Id)
                .OrderBy(id => id)
                .First();
            const int inventoryCategoryCount = 5;
#endif
            int primaryActorId = (int)primaryActor;
            int wearableShoesId = itemInfos.Values
                .Where(info => info.Type == ItemType.Shoes &&
                    progress.CanEquip(primaryActorId, EquipmentSlot.Shoes, (int)info.Id))
                .Select(info => (int)info.Id)
                .OrderBy(id => id)
                .First();

            Assert.That(progress.CanEquip(primaryActorId, EquipmentSlot.Accessory1, unwearableAccessoryId), Is.False);
            Assert.That(progress.CanEquip(primaryActorId, EquipmentSlot.Shoes, unwearableShoesId), Is.False);
            Assert.That(progress.CanEquip(primaryActorId, EquipmentSlot.Shoes, wearableShoesId), Is.True);

            IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
            var savedPositions = initialTeam.ToDictionary(actor => actor, actor => teamManager.GetFormationPosition(actor));
            int originalAccessory1 = progress.GetEquipment(primaryActorId, EquipmentSlot.Accessory1);
            int originalAccessory2 = progress.GetEquipment(primaryActorId, EquipmentSlot.Accessory2);
            int originalShoes = progress.GetEquipment(primaryActorId, EquipmentSlot.Shoes);
            int beforeAccessoryQty = inventory.GetQuantity(unwearableAccessoryId);
            int beforeUnwearableShoesQty = inventory.GetQuantity(unwearableShoesId);
            int beforeWearableShoesQty = inventory.GetQuantity(wearableShoesId);

            try
            {
                // Make primary actor solo to reproduce the PAL3 JingTian solo scenario (and PAL3A actor 0 solo).
                if (!teamManager.IsActorInTeam(primaryActor))
                {
                    teamManager.AddActor(primaryActor);
                }

                foreach (PlayerActorId member in teamManager.GetActorsInTeam().ToList())
                {
                    if (member != primaryActor)
                    {
                        teamManager.RemoveActor(member);
                    }
                }

                Assert.That(teamManager.GetActorsInTeam(), Is.EqualTo(new[] { primaryActor }));
                Assert.That(progress.TryEquip(primaryActorId, EquipmentSlot.Accessory1, 0), Is.True);
                Assert.That(progress.TryEquip(primaryActorId, EquipmentSlot.Accessory2, 0), Is.True);
                Assert.That(progress.TryEquip(primaryActorId, EquipmentSlot.Shoes, 0), Is.True);

                Assert.That(inventory.TryAdd(unwearableAccessoryId, 1), Is.True);
                Assert.That(inventory.TryAdd(unwearableShoesId, 1), Is.True);
                Assert.That(inventory.TryAdd(wearableShoesId, 1), Is.True);

                int expectedAccessoryQty = inventory.GetQuantity(unwearableAccessoryId);
                int expectedUnwearableShoesQty = inventory.GetQuantity(unwearableShoesId);
                int expectedWearableShoesQty = inventory.GetQuantity(wearableShoesId);

                menu.ShowMenu();

                // 1. Regular inventory keeps original classification and excludes equipment categories.
                for (int category = 0; category < inventoryCategoryCount; category++)
                {
                    menu.ShowNativeInventory(category);
                    yield return null;
                    string[] rowNames = View().Content.GetComponentsInChildren<Button>(true)
                        .Select(button => button.name)
                        .ToArray();
                    Assert.That(rowNames, Does.Not.Contain("ItemRow " + unwearableAccessoryId),
                        $"Equipment {unwearableAccessoryId} must stay out of regular inventory tab {category}.");
                    Assert.That(rowNames, Does.Not.Contain("ItemRow " + unwearableShoesId),
                        $"Equipment {unwearableShoesId} must stay out of regular inventory tab {category}.");
                }

                // 2. Accessory1 (佩戴): 香袋 is visible, greyed out, inspectable, non-discardable, and non-equippable.
                menu.ShowNativeEquipment(primaryActor, EquipmentSlot.Accessory1, selected: unwearableAccessoryId);
                yield return null;

                Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Any(label => label.text.Contains("丢弃", StringComparison.Ordinal)), Is.False,
                    "Equipment candidate list must not expose direct discard.");

                Button accessoryRow = NamedRow("EquipRow " + unwearableAccessoryId);
                Assert.That(accessoryRow.interactable, Is.True, "Greyed-out row must remain focusable/inspectable.");
                TextMeshProUGUI accessoryName = accessoryRow.transform.Find("Name").GetComponent<TextMeshProUGUI>();
                TextMeshProUGUI accessoryQty = accessoryRow.transform.Find("Qty").GetComponent<TextMeshProUGUI>();
                Assert.That(accessoryName.text, Is.EqualTo(itemInfos[unwearableAccessoryId].Name));
                Assert.That(accessoryQty.text, Is.EqualTo(expectedAccessoryQty.ToString()));
                Assert.That((Color32)accessoryName.color, Is.EqualTo((Color32)MainMenu.NativeDisabledRowInk));
                Assert.That((Color32)accessoryQty.color, Is.EqualTo((Color32)MainMenu.NativeDisabledRowInk));

                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(itemInfos[unwearableAccessoryId].Name));
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("不可装备"));
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain(expectedAccessoryQty.ToString()));
                Assert.That(NativeLabel("EquipDetailDesc"), Does.Contain("不可装备此物品"));
                AssertTopAttributesShowRawBaseColor();
                Assert.That(EquipmentActionButton("装备").interactable, Is.False);
                Assert.That(EquipmentActionButton("卸下").interactable, Is.False);

                Capture(View(), "C02-equip-unwearable-accessory");

                // Switching to Accessory2 via top slot button keeps 香袋 visible and greyed out.
                yield return Activate(NamedRow("EquipSlot 饰品二"), "mouse");
                Button accessory2Row = NamedRow("EquipRow " + unwearableAccessoryId);
                Assert.That((Color32)accessory2Row.transform.Find("Name").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeDisabledRowInk));
                yield return Activate(accessory2Row, "mouse");
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(itemInfos[unwearableAccessoryId].Name));
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("不可装备"));
                Assert.That(EquipmentActionButton("装备").interactable, Is.False);

                // 3. Shoes (足履): switch via tab and select 鹿皮短靴 so the mouse pointer is on the target row
                //    rather than left parked over Row 0 (e.g. 草鞋) from the preceding Accessory2 row click.
                yield return Activate(NamedRow("EquipTab 足履"), "mouse");
                Button unwearableShoeRow = NamedRow("EquipRow " + unwearableShoesId);
                Button wearableShoeRow = NamedRow("EquipRow " + wearableShoesId);
                yield return Activate(unwearableShoeRow, "mouse");
                Assert.That((Color32)unwearableShoeRow.transform.Find("Name").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeDisabledRowInk));
                Assert.That((Color32)unwearableShoeRow.transform.Find("Qty").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeDisabledRowInk));
                Assert.That((Color32)wearableShoeRow.transform.Find("Name").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeInk));
                Assert.That((Color32)wearableShoeRow.transform.Find("Qty").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeInk));
                Assert.That(unwearableShoeRow.transform.Find("Name").GetComponent<TextMeshProUGUI>().text,
                    Is.EqualTo(itemInfos[unwearableShoesId].Name));
                Assert.That(unwearableShoeRow.transform.Find("Qty").GetComponent<TextMeshProUGUI>().text,
                    Is.EqualTo(expectedUnwearableShoesQty.ToString()));
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(itemInfos[unwearableShoesId].Name));
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("不可装备"));
                Assert.That(NativeLabel("EquipDetailDesc"), Does.Contain("不可装备此物品"));
                Assert.That(EquipmentActionButton("装备").interactable, Is.False);

                Capture(View(), "C02-equip-mixed-shoes-unwearable-selected");

                // 4. Verify mouse, touch, gamepad, double-click, and forced submit cannot bypass eligibility.
                foreach (string input in new[] { "mouse", "touch", "pad" })
                {
                    yield return Activate(NamedRow("EquipRow " + unwearableShoesId), input);
                    Assert.That(progress.GetEquipment(primaryActorId, EquipmentSlot.Shoes), Is.Zero,
                        $"Selecting unwearable row via {input} must not equip.");
                    Assert.That(inventory.GetQuantity(unwearableShoesId), Is.EqualTo(expectedUnwearableShoesQty));
                    Assert.That(EquipmentActionButton("装备").interactable, Is.False,
                        $"Equip button must stay disabled after {input} selection of unwearable row.");
                }

                Mouse mouse = Mouse.current ?? CreateTestDevice<Mouse>();
                Touchscreen touch = Touchscreen.current ?? CreateTestDevice<Touchscreen>();
                Button blockedRow = NamedRow("EquipRow " + unwearableShoesId);

                ExecuteEvents.Execute(blockedRow.gameObject, new ExtendedPointerEventData(EventSystem.current)
                {
                    device = mouse,
                    pointerId = mouse.deviceId,
                    button = PointerEventData.InputButton.Left,
                    clickCount = 2,
                }, ExecuteEvents.pointerClickHandler);
                Assert.That(progress.GetEquipment(primaryActorId, EquipmentSlot.Shoes), Is.Zero,
                    "Mouse double-click on unwearable equipment must not bypass CanEquip.");
                Assert.That(inventory.GetQuantity(unwearableShoesId), Is.EqualTo(expectedUnwearableShoesQty));

                ExecuteEvents.Execute(blockedRow.gameObject, new ExtendedPointerEventData(EventSystem.current)
                {
                    device = touch,
                    pointerId = touch.deviceId,
                    button = PointerEventData.InputButton.Left,
                    clickCount = 2,
                }, ExecuteEvents.pointerClickHandler);
                Assert.That(progress.GetEquipment(primaryActorId, EquipmentSlot.Shoes), Is.Zero,
                    "Touch double-tap on unwearable equipment must not bypass CanEquip.");
                Assert.That(inventory.GetQuantity(unwearableShoesId), Is.EqualTo(expectedUnwearableShoesQty));

                Button disabledEquipButton = EquipmentActionButton("装备");
                Assert.That(disabledEquipButton.interactable, Is.False);
                ExecuteEvents.Execute(disabledEquipButton.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                disabledEquipButton.onClick.Invoke();
                Assert.That(progress.GetEquipment(primaryActorId, EquipmentSlot.Shoes), Is.Zero,
                    "Forced submit or click on disabled Equip button must not bypass CanEquip.");
                Assert.That(inventory.GetQuantity(unwearableShoesId), Is.EqualTo(expectedUnwearableShoesQty));

                // 5. Hovering wearable previews wearable stats; leaving restores unwearable preview and disabled Equip.
                PreviewEntry(NamedRow("EquipRow " + wearableShoesId), pointer: true);
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(itemInfos[wearableShoesId].Name));
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("候选装备"));
                Assert.That(EquipmentActionButton("装备").interactable, Is.False,
                    "Hovering wearable without locking selection must keep Equip disabled for locked unwearable row.");
                EndRowHover(NamedRow("EquipRow " + wearableShoesId));
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(itemInfos[unwearableShoesId].Name));
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("不可装备"));

                // 6. Selecting wearable enables Equip; equipped item can still be unequipped while unwearable row is selected.
                yield return Activate(NamedRow("EquipRow " + wearableShoesId), "mouse");
                Assert.That(EquipmentActionButton("装备").interactable, Is.True);
                yield return Activate(EquipmentActionButton("装备"), "mouse");
                Assert.That(progress.GetEquipment(primaryActorId, EquipmentSlot.Shoes), Is.EqualTo(wearableShoesId));
                Assert.That(inventory.GetQuantity(wearableShoesId), Is.EqualTo(expectedWearableShoesQty - 1));

                yield return Activate(NamedRow("EquipRow " + unwearableShoesId), "mouse");
                Assert.That(EquipmentActionButton("装备").interactable, Is.False);
                Assert.That(EquipmentActionButton("卸下").interactable, Is.True,
                    "Unequip must stay enabled for currently equipped item even when an unwearable candidate is selected.");

                yield return Activate(EquipmentActionButton("卸下"), "mouse");
                Assert.That(progress.GetEquipment(primaryActorId, EquipmentSlot.Shoes), Is.Zero);
                Assert.That(inventory.GetQuantity(wearableShoesId), Is.EqualTo(expectedWearableShoesQty));
                Assert.That(EquipmentActionButton("卸下").interactable, Is.False);
                Assert.That(NamedRow("EquipRow " + wearableShoesId), Is.Not.Null);
                Assert.That(NamedRow("EquipRow " + unwearableShoesId), Is.Not.Null);

                // 7. Attribute sort ranks wearable items above unwearable items without dropping unwearable rows.
                yield return Activate(NamedRow("EquipSort 属性排序"), "mouse");
                string[] sortedRowNames = View().Content.GetComponentsInChildren<Button>(true)
                    .Where(button => button.name.StartsWith("EquipRow ", StringComparison.Ordinal))
                    .Select(button => button.name)
                    .ToArray();
                int wearableIndex = Array.IndexOf(sortedRowNames, "EquipRow " + wearableShoesId);
                int unwearableIndex = Array.IndexOf(sortedRowNames, "EquipRow " + unwearableShoesId);
                Assert.That(wearableIndex, Is.GreaterThanOrEqualTo(0));
                Assert.That(unwearableIndex, Is.GreaterThan(wearableIndex),
                    "Attribute sort must place wearable equipment ahead of unwearable equipment.");
                yield return Activate(NamedRow("EquipSort 默认排序"), "mouse");

                // 8. Empty slot with no matching category equipment preserves empty-slot UI semantics.
                if (progress.GetEquipment(primaryActorId, EquipmentSlot.Clothing) == 0 &&
                    !inventory.GetAllItems().Any(pair => pair.Value > 0 &&
                        itemInfos.TryGetValue(pair.Key, out GameItemInfo clothInfo) &&
                        clothInfo.Type == ItemType.Cloth))
                {
                    menu.ShowNativeEquipment(primaryActor, EquipmentSlot.Clothing);
                    yield return null;
                    Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo("衣服：空"));
                    Assert.That(NativeLabel("EquipDetailBadge"), Is.EqualTo("当前未穿戴装备"));
                    Assert.That(NativeLabel("EmptyEquipList"), Is.EqualTo("背包里没有此部位的物品"));
                    Assert.That(EquipmentActionButton("装备").interactable, Is.False);
                    Assert.That(EquipmentActionButton("卸下").interactable, Is.False);
                }
            }
            finally
            {
                RestoreEquipmentQuantity(progress, inventory, primaryActorId, EquipmentSlot.Accessory1, originalAccessory1, unwearableAccessoryId, beforeAccessoryQty);
                RestoreEquipmentQuantity(progress, inventory, primaryActorId, EquipmentSlot.Accessory2, originalAccessory2, unwearableAccessoryId, beforeAccessoryQty);
                RestoreEquipmentQuantity(progress, inventory, primaryActorId, EquipmentSlot.Shoes, originalShoes, unwearableShoesId, beforeUnwearableShoesQty);
                RestoreInventoryQuantity(inventory, wearableShoesId, beforeWearableShoesQty);
                RestoreTeamState(teamManager, initialTeam, savedPositions);
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator EquipmentEligibilityRefreshesWhenSwitchingCharactersAndSlots()
        {
            yield return BootAndEnter();
            MainMenu menu = Get<MainMenu>();
            PlayerProgressManager progress = Get<PlayerProgressManager>();
            InventoryManager inventory = Get<InventoryManager>();
            TeamManager teamManager = Get<TeamManager>();
            IDictionary<int, GameItemInfo> itemInfos = Get<GameResourceProvider>().GetGameItemInfos();

#if PAL3
            const PlayerActorId actorA = PlayerActorId.JingTian;
            const PlayerActorId actorB = PlayerActorId.XueJian;
            const int sharedAccessoryId = 8102; // 香袋 (Wearable: 雪见可装备，景天不可装备)
            const EquipmentSlot secondSlot = EquipmentSlot.Shoes;
            const int secondSlotItemId = 83102; // 鹿皮短靴 (Shoes: 雪见可装备，景天不可装备)
            const string secondSlotTabName = "EquipTab 足履";
#elif PAL3A
            const PlayerActorId actorA = PlayerActorId.NanGongHuang;
            const PlayerActorId actorB = PlayerActorId.WenHui;
            const int sharedAccessoryId = 8102; // 香袋 (Wearable: 温慧可装备，南宫煌不可装备)
            const EquipmentSlot secondSlot = EquipmentSlot.Clothing;
            int secondSlotItemId = itemInfos.Values
                .Where(info => info.Type == ItemType.Cloth &&
                    !progress.CanEquip((int)actorA, EquipmentSlot.Clothing, (int)info.Id) &&
                    progress.CanEquip((int)actorB, EquipmentSlot.Clothing, (int)info.Id))
                .Select(info => (int)info.Id)
                .OrderBy(id => id)
                .First();
            const string secondSlotTabName = "EquipTab 防具";
#endif
            int actorAId = (int)actorA;
            int actorBId = (int)actorB;

            Assert.That(progress.CanEquip(actorAId, EquipmentSlot.Accessory1, sharedAccessoryId), Is.False);
            Assert.That(progress.CanEquip(actorBId, EquipmentSlot.Accessory1, sharedAccessoryId), Is.True);
            Assert.That(progress.CanEquip(actorAId, secondSlot, secondSlotItemId), Is.False);
            Assert.That(progress.CanEquip(actorBId, secondSlot, secondSlotItemId), Is.True);

            IReadOnlyList<PlayerActorId> initialTeam = teamManager.GetActorsInTeam().ToList();
            var savedPositions = initialTeam.ToDictionary(actor => actor, actor => teamManager.GetFormationPosition(actor));
            int originalActorBAccessory = progress.GetEquipment(actorBId, EquipmentSlot.Accessory1);
            int originalActorBSecond = progress.GetEquipment(actorBId, secondSlot);
            int beforeAccessoryQty = inventory.GetQuantity(sharedAccessoryId);
            int beforeSecondQty = inventory.GetQuantity(secondSlotItemId);

            try
            {
                if (!teamManager.IsActorInTeam(actorA))
                {
                    teamManager.AddActor(actorA);
                }

                if (!teamManager.IsActorInTeam(actorB))
                {
                    teamManager.AddActor(actorB);
                }

                Assert.That(progress.TryEquip(actorBId, EquipmentSlot.Accessory1, 0), Is.True);
                Assert.That(progress.TryEquip(actorBId, secondSlot, 0), Is.True);
                Assert.That(inventory.TryAdd(sharedAccessoryId, 1), Is.True);
                Assert.That(inventory.TryAdd(secondSlotItemId, 1), Is.True);

                int accessoryQty = inventory.GetQuantity(sharedAccessoryId);
                int secondQty = inventory.GetQuantity(secondSlotItemId);

                menu.ShowMenu();
                menu.ShowNativeEquipment(actorA, EquipmentSlot.Accessory1, selected: sharedAccessoryId);
                yield return null;

                // On Actor A: 香袋 is greyed out and Equip is disabled.
                Assert.That((Color32)NamedRow("EquipRow " + sharedAccessoryId).transform.Find("Name").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeDisabledRowInk));
                Assert.That(EquipmentActionButton("装备").interactable, Is.False);

                // Switch to Actor B via party sidebar: same Accessory1 slot refreshes and 香袋 becomes wearable.
                yield return Activate(NamedRow("SidebarRole " + actorBId), "mouse");
                Button actorBAccessoryRow = NamedRow("EquipRow " + sharedAccessoryId);
                Assert.That((Color32)actorBAccessoryRow.transform.Find("Name").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeInk));
                yield return Activate(actorBAccessoryRow, "mouse");
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("候选装备"));
                Assert.That(EquipmentActionButton("装备").interactable, Is.True);

                Capture(View(), "C02-equip-actor-switch-eligible");

                // Equip 香袋 on Actor B and confirm inventory decrements.
                yield return Activate(EquipmentActionButton("装备"), "mouse");
                Assert.That(progress.GetEquipment(actorBId, EquipmentSlot.Accessory1), Is.EqualTo(sharedAccessoryId));
                Assert.That(inventory.GetQuantity(sharedAccessoryId), Is.EqualTo(accessoryQty - 1));

                // Switch to second slot tab: Actor B can wear secondSlotItemId (normal ink, Equip enabled).
                yield return Activate(NamedRow(secondSlotTabName), "mouse");
                Button actorBSecondRow = NamedRow("EquipRow " + secondSlotItemId);
                Assert.That((Color32)actorBSecondRow.transform.Find("Name").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeInk));
                yield return Activate(actorBSecondRow, "mouse");
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("候选装备"));
                Assert.That(EquipmentActionButton("装备").interactable, Is.True);

                // Switch back to Actor A on the same slot: refreshes back to greyed-out and Equip disabled.
                yield return Activate(NamedRow("SidebarRole " + actorAId), "mouse");
                Button actorASecondRow = NamedRow("EquipRow " + secondSlotItemId);
                Assert.That((Color32)actorASecondRow.transform.Find("Name").GetComponent<TextMeshProUGUI>().color,
                    Is.EqualTo((Color32)MainMenu.NativeDisabledRowInk));
                yield return Activate(actorASecondRow, "mouse");
                Assert.That(NativeLabel("EquipDetailName"), Is.EqualTo(itemInfos[secondSlotItemId].Name));
                Assert.That(NativeLabel("EquipDetailBadge"), Does.Contain("不可装备"));
                Assert.That(EquipmentActionButton("装备").interactable, Is.False);
                Assert.That(inventory.GetQuantity(secondSlotItemId), Is.EqualTo(secondQty));
            }
            finally
            {
                RestoreEquipmentQuantity(progress, inventory, actorBId, EquipmentSlot.Accessory1, originalActorBAccessory, sharedAccessoryId, beforeAccessoryQty);
                RestoreEquipmentQuantity(progress, inventory, actorBId, secondSlot, originalActorBSecond, secondSlotItemId, beforeSecondQty);
                RestoreTeamState(teamManager, initialTeam, savedPositions);
                menu.HideMenu();
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
            }
        }

        private static Button EquipmentActionButton(string label)
        {
            // Distinguish left detail-panel action buttons ("装备" / "卸下") from the bottom navigation
            // toolbar tab that also carries NativeMenuControl.Label == "装备" (bottom toolbar sits at
            // y >= 546 and uses explicit art without a "Label" text child).
            Button[] matches = View().Content.GetComponentsInChildren<NativeMenuControl>(true)
                .Where(control => control.Label == label)
                .Select(control => control.GetComponent<Button>())
                .Where(button => button != null &&
                    button.transform is RectTransform rect &&
                    -rect.anchoredPosition.y < 530f &&
                    button.transform.Find("Label")?.GetComponent<TextMeshProUGUI>()?.text == label)
                .ToArray();
            Assert.That(matches, Has.Length.EqualTo(1),
                $"Expected exactly one equipment detail-panel action button labeled '{label}'.");
            return matches[0];
        }

        private static void AssertTopAttributesShowRawBaseColor()
        {
            string[] statKeys = { "TopWu", "TopFang", "TopSu", "TopYun", "TopShui", "TopHuo", "TopLei", "TopFeng", "TopTu" };
            foreach (string key in statKeys)
            {
                TextMeshProUGUI label = View().Content.GetComponentsInChildren<TextMeshProUGUI>(true)
                    .Single(candidate => candidate.name == key);
                Assert.That((Color32)label.color, Is.EqualTo((Color32)MainMenu.NativeInk),
                    $"Top stat '{key}' must display raw base color when previewing an unwearable item.");
                Assert.That(label.text, Does.Not.Contain("("),
                    $"Top stat '{key}' must not display a live delta when previewing an unwearable item.");
            }
        }

        private static void RestoreEquipmentQuantity(
            PlayerProgressManager progress,
            InventoryManager inventory,
            int actorId,
            EquipmentSlot slot,
            int originalEquippedId,
            int trackedItemId,
            int targetInventoryQty)
        {
            if (progress.GetEquipment(actorId, slot) != originalEquippedId)
            {
                progress.TryEquip(actorId, slot, 0);
                if (originalEquippedId != 0)
                {
                    if (inventory.GetQuantity(originalEquippedId) == 0)
                    {
                        inventory.TryAdd(originalEquippedId, 1);
                    }

                    progress.TryEquip(actorId, slot, originalEquippedId);
                }
            }

            RestoreInventoryQuantity(inventory, trackedItemId, targetInventoryQty);
        }

        private static void RestoreInventoryQuantity(InventoryManager inventory, int itemId, int targetQuantity)
        {
            int current = inventory.GetQuantity(itemId);
            if (current > targetQuantity)
            {
                inventory.TryTake(itemId, current - targetQuantity);
            }
            else if (current < targetQuantity)
            {
                inventory.TryAdd(itemId, targetQuantity - current);
            }
        }

        private static void RestoreTeamState(
            TeamManager teamManager,
            IReadOnlyList<PlayerActorId> initialTeam,
            Dictionary<PlayerActorId, ElementPosition> savedPositions)
        {
            foreach (PlayerActorId actor in initialTeam)
            {
                if (!teamManager.IsActorInTeam(actor))
                {
                    teamManager.AddActor(actor);
                }
            }

            foreach (PlayerActorId current in teamManager.GetActorsInTeam().ToList())
            {
                if (!initialTeam.Contains(current))
                {
                    teamManager.RemoveActor(current);
                }
            }

            foreach (KeyValuePair<PlayerActorId, ElementPosition> pair in savedPositions)
            {
                teamManager.TrySetFormationPosition(pair.Key, pair.Value);
            }
        }
    }
}
