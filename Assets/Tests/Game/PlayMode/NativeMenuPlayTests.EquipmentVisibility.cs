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
    using UI;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;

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
        public IEnumerator UnwearableEquipmentIsListedAndCannotBeEquipped()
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

                for (int category = 0; category < inventoryCategoryCount; category++)
                {
                    menu.ShowInventory(category);
                    var bag = (List<UI.Party.BagItem>)Field(Field(menu, "_party"), "_items");
                    Assert.That(bag.Select(item => item.Id), Has.No.Member(unwearableAccessoryId));
                    Assert.That(bag.Select(item => item.Id), Has.No.Member(wearableShoesId));
                }

                foreach (var (slot, id) in new[] { (EquipmentSlot.Accessory1, unwearableAccessoryId), (EquipmentSlot.Shoes, unwearableShoesId) })
                {
                    menu.ShowEquipment(primaryActor, slot, selected: id);
                    yield return null;
                    var screen = Field(menu, "_party");
                    var options = (UI.Party.EquipmentOptions)Field(screen, "_options");
                    Assert.That(options.Candidates.Single(item => item.Id == id).Unavailable, Is.True);
                    Call(screen, "HandleCommand", UI.Toolkit.MenuCommand.Confirm, null);
                    Assert.That(progress.GetEquipment(primaryActorId, slot), Is.Zero);
                }
                Assert.That(inventory.GetQuantity(unwearableAccessoryId), Is.EqualTo(expectedAccessoryQty));
                Assert.That(inventory.GetQuantity(unwearableShoesId), Is.EqualTo(expectedUnwearableShoesQty));
                Assert.That(inventory.GetQuantity(wearableShoesId), Is.EqualTo(expectedWearableShoesQty));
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
                foreach (var (slot, id) in new[] { (EquipmentSlot.Accessory1, sharedAccessoryId), (secondSlot, secondSlotItemId) })
                {
                    foreach (var actor in new[] { actorA, actorB, actorA })
                    {
                        menu.ShowEquipment(actor, slot, selected: id);
                        yield return null;
                        var options = (UI.Party.EquipmentOptions)Field(Field(menu, "_party"), "_options");
                        Assert.That(options.Candidates.Single(item => item.Id == id).Unavailable, Is.EqualTo(actor == actorA));
                    }
                }
                Assert.That(inventory.GetQuantity(sharedAccessoryId), Is.EqualTo(accessoryQty));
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
