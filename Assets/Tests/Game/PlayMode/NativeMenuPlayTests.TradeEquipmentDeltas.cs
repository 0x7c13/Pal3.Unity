// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using NUnit.Framework;
    using TMPro;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData"), Timeout(180000)]
        public IEnumerator TradeEquipmentShowsSignedPreviewDeltasWithoutChangingEquipmentOrInventory()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var progress = Get<PlayerProgressManager>();
            var inventory = Get<InventoryManager>();
            var team = Get<TeamManager>();
            var formation = team.GetActorsInTeam().ToDictionary(actor => (int)actor, actor => (int)team.GetFormationPosition(actor));
            var actors = progress.CaptureProgress();
            var items = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
            int money = inventory.GetTotalMoney();
            var clothes = Get<GameResourceProvider>().GetGameItemInfos().Values
                .Where(item => item.Type == ItemType.Cloth && progress.CanEquip(0, EquipmentSlot.Clothing, (int)item.Id))
                .OrderBy(item => progress.PreviewEquipmentAttributes(0, EquipmentSlot.Clothing, (int)item.Id)[(int)ActorAttributeType.Defense])
                .ToArray();
            Assert.That(clothes.Length, Is.GreaterThan(1));
            int weaker = (int)clothes.First().Id, stronger = (int)clothes.Last().Id;
            void Render(int selected)
            {
                menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                {
                    ShopName = "商铺",
                    Purchase = true,
                    Money = money,
                    Offers = clothes.Select(item => new MainMenu.NativeTradeOffer
                    {
                        ItemId = (int)item.Id,
                        Name = item.Name,
                        Type = item.Type,
                        UnitPrice = Math.Max(1, (int)item.Price),
                        Owned = inventory.GetQuantity((int)item.Id),
                        MaxQuantity = 99,
                    }).ToArray(),
                    SelectedItemId = selected,
                    Quantity = 1,
                    SelectItem = _ => { },
                    SetQuantity = _ => { },
                    Back = menu.HideMenu,
                });
            }

            Action restoreSize = null;
            try
            {
                for (int actor = 0; actor < 5; actor++)
                    if (!team.IsActorInTeam((PlayerActorId)actor))
                        team.AddActor((PlayerActorId)actor);
                foreach (int id in new[] { weaker, stronger })
                    if (inventory.GetQuantity(id) == 0)
                        Assert.That(inventory.TryAdd(id, 1), Is.True);
                Assert.That(progress.TryEquip(0, EquipmentSlot.Clothing, weaker), Is.True);
                menu.ShowMenu();
                foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1600, 900) })
                {
                    restoreSize = SetRenderSize(size);
                    yield return WaitForRenderSize(size);
                    foreach (int selected in new[] { stronger, weaker })
                    {
                        var beforeItems = inventory.GetAllItems().ToDictionary(pair => pair.Key, pair => pair.Value);
                        int[] beforeAttributes = progress.GetCurrentAttributes(0).ToArray();
                        Render(selected);
                        yield return null;
                        Canvas.ForceUpdateCanvases();
                        var labels = View().Content.GetComponentsInChildren<TextMeshProUGUI>();
                        if (selected == stronger)
                        {
                            var armor = clothes.Last();
                            string defense = $"防+{armor.AttributeImpacts[ActorAttributeType.Defense].Value}";
                            Assert.That(labels.Single(label => label.name == "Item desc").text, Does.Contain(defense));
                            string stats = labels.SingleOrDefault(label => label.name == "Item stats")?.text ?? string.Empty;
                            Assert.That(stats, Is.EqualTo(armor.AncientValue > 0 ? $"古值{armor.AncientValue}" : string.Empty));

                            int expected = progress.PreviewEquipmentAttributes(0, EquipmentSlot.Clothing, selected)[(int)ActorAttributeType.Defense]
                                - beforeAttributes[(int)ActorAttributeType.Defense];
                            Assert.That(expected, Is.GreaterThan(0));
                            Assert.That(labels.Single(label => label.name == "Equip delta 0 F").text, Is.EqualTo("+" + expected));
                        }
                        else
                            Assert.That(labels.Single(label => label.name == "Equip unchanged 0").text, Is.Not.Empty);
                        foreach (TextMeshProUGUI label in labels.Where(label => label.name.StartsWith("Equip delta ", StringComparison.Ordinal)))
                        {
                            label.ForceMeshUpdate();
                            Assert.That(label.isTextOverflowing, Is.False, label.name);
                        }
                        Assert.That(progress.GetEquipment(0, EquipmentSlot.Clothing), Is.EqualTo(weaker));
                        CollectionAssert.AreEqual(beforeAttributes, progress.GetCurrentAttributes(0));
                        CollectionAssert.AreEquivalent(beforeItems, inventory.GetAllItems());
                        yield return CaptureSettingsNativeFrame(size, $"Trade-deltas-{selected}-{size.x}x{size.y}");
                    }
                    restoreSize();
                    restoreSize = null;
                }
                Assert.That(progress.TryEquip(0, EquipmentSlot.Clothing, stronger), Is.True);
                Render(weaker);
                var down = View().Content.GetComponentsInChildren<TextMeshProUGUI>().Last(label => label.name == "Equip delta 0 F");
                int negative = progress.PreviewEquipmentAttributes(0, EquipmentSlot.Clothing, weaker)[(int)ActorAttributeType.Defense]
                    - progress.GetCurrentAttributes(0)[(int)ActorAttributeType.Defense];
                Assert.That(negative, Is.LessThan(0));
                Assert.That(down.text, Is.EqualTo(negative.ToString()));
            }
            finally
            {
                menu.HideMenu();
                restoreSize?.Invoke();
                progress.RestoreProgress(actors);
                inventory.RestoreInventory(money, items);
                team.RestoreFormation(formation);
            }
        }
    }
}
