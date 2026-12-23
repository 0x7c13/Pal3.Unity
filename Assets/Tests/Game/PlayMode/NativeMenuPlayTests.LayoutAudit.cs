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
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Data;
    using Dev;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using NUnit.Framework;
    using Settings;
    using State;
    using TMPro;
    using UI.NativeMenus;
    using UnityEngine;
    using UnityEngine.TestTools;
    using UnityEngine.UI;

    public sealed partial class NativeMenuPlayTests
    {
#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator TaskJournalPictureSurvivesSaveAndLabelsLegacyFallback()
        {
            yield return BootAndEnter();
            var tasks = Get<GameSystems.Task.TaskManager>();
            tasks.RestoreTasks(Array.Empty<string>(), Array.Empty<string>());
            tasks.Execute(new TaskOpenCommand("078"));
            var original = (GameSaveSnapshot)Call(Get<SaveManager>(), "CaptureSnapshot");
            Assert.That(original.TaskPictures, Is.Not.Null);
            Assert.That(SaveScreenshot.IsValid(original.TaskPictures["078"]), Is.True);
            var snapshot = JsonConvert.DeserializeObject<GameSaveSnapshot>(JsonConvert.SerializeObject(original));
            tasks.RestoreTasks(snapshot.OpenedTasks, snapshot.CompletedTasks, snapshot.SelectedTaskId,
                snapshot.NativeTaskSeek, snapshot.TaskOrder, snapshot.CompletedTaskSlots, snapshot.TaskPictures);
            Assert.That(tasks.GetTaskPicture("078"), Is.EqualTo(original.TaskPictures["078"]));
            Get<MainMenu>().ShowMenu();
            void OpenJournal() => Call(Get<GameSystems.Special.CraftingManager>(), "ShowTasks", (Action)(() => { }));
            OpenJournal();
            yield return null;
            var view = View();
            var image = view.Content.GetComponentsInChildren<RawImage>().Single(row => row.name == "Task image");
            Assert.That(image.texture.width, Is.EqualTo(160));
            Assert.That(image.texture.height, Is.EqualTo(120));
            Assert.That(view.Content.Find("Task list backing"), Is.Not.Null);
            Assert.That(view.Content.Find("Task badge").GetComponent<TMP_Text>().text, Does.Not.Contain("当前场景"));
            Assert.That(view.Content.Find("Task badge").GetComponent<TMP_Text>().text, Does.Contain("主线任务"));
            CaptureLayoutScreenshot(view, "Task-journal");
            Get<MainMenu>().ShowNativeParty();
            yield return null;
            OpenJournal();
            yield return null;
            Assert.That(View().Content.Find("Task image"), Is.Not.Null);
            Assert.That(View().Content.Find("Task list backing"), Is.Not.Null);
            tasks.Execute(new TaskOpenCommand("101"));
            Assert.That(tasks.GetTaskPicture("078"), Is.Null);
            tasks.RestoreTasks(snapshot.OpenedTasks, snapshot.CompletedTasks);
            OpenJournal();
            yield return null;
            Assert.That(View().Content.Find("Task badge").GetComponent<TMP_Text>().text, Does.Contain("当前场景"));
            Assert.That(tasks.GetTaskPictures(), Is.Null);
            snapshot.TaskPictures["078"] = new byte[] { 1, 2 };
            tasks.RestoreTasks(snapshot.OpenedTasks, snapshot.CompletedTasks, pictures: snapshot.TaskPictures);
            Assert.That(tasks.GetTaskPictures(), Is.Null);
        }
#endif

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TradeFlagActionsHaveSeparateLargerTouchTargets()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
            try
            {
                var actions = new List<string>();
                menu.NativeRenderTradeHome("唐家堡杂货铺", "客官请随便看看！", 1000, false,
                    () => actions.Add("购买"), () => actions.Add("出售"), () => actions.Add("交谈"), () => actions.Add("离开"));
                yield return null;
                CaptureLayoutScreenshot(View(), "Trade-actions");
                string[] labels = { "购买", "出售", "交谈", "离开" };
                foreach (string label in labels)
                {
                    var button = View().Content.GetComponentsInChildren<NativeMenuControl>()
                        .Single(control => control.Label == label).GetComponent<Button>();
                    Rect rect = ((RectTransform)button.transform).rect;
                    Assert.That(rect.width, Is.GreaterThanOrEqualTo(140));
                    Assert.That(rect.height, Is.GreaterThanOrEqualTo(40));
                    yield return Activate(button, "touch");
                }
                Assert.That(actions, Is.EqualTo(labels));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TradeCardUsesNativeCategoryAndPartyArtForBuyAndSale()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var items = Get<GameResourceProvider>().GetGameItemInfos().Values;
            var weapon = items.First(item => item.Type == ItemType.Weapon && !string.IsNullOrEmpty(item.ModelName));
            var healing = items.First(item => item.Type == ItemType.Healing);
#if PAL3
            const string portrait = @"ui\GameMainUI\Communal\AttFrameHead0.tga";
            var cases = new[] { (weapon, true, "wq_word"), (weapon, false, "Equip_word"), (healing, false, "Resume_word") };
#elif PAL3A
            const string portrait = @"ui\assistant\Communal\RoleHead0.tga";
            var cases = new[] { (weapon, true, "wz_wq"), (weapon, false, "wz_st"), (healing, false, "wz_hf") };
#endif
            menu.ShowMenu();
            try
            {
                foreach (var (item, purchase, word) in cases)
                {
                    menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                    {
                        ShopName = "商铺",
                        Purchase = purchase,
                        Money = 100000,
                        Offers = new[]
                        {
                            new MainMenu.NativeTradeOffer
                            {
                                ItemId = (int)item.Id, Type = item.Type, Name = item.Name,
                                UnitPrice = 100, Owned = 1, MaxQuantity = 1,
                            },
                        },
                        SelectedItemId = (int)item.Id,
                        Quantity = 1,
                        SelectItem = _ => { },
                        SetQuantity = _ => { },
                        Back = menu.HideMenu,
                    });
                    yield return null;
                    var view = View();
                    CaptureLayoutScreenshot(view, "Trade-" + word);
                    Image[] images = view.Content.GetComponentsInChildren<Image>();
                    Sprite head = view.Art.Get(portrait);
                    Assert.That(head, Is.Not.Null, portrait);
                    RectTransform face = images.First(image => image.sprite == head).rectTransform;
                    if (item.Type == ItemType.Healing)
                    {
                        var name = (RectTransform)view.Content.Find("Role name 0");
                        var vitals = (RectTransform)view.Content.Find("Role vitals 0");
                        float top = face.anchoredPosition.y - name.anchoredPosition.y;
                        float bottom = face.rect.height - (face.anchoredPosition.y - vitals.anchoredPosition.y + vitals.rect.height);
                        Assert.That(top, Is.InRange(14f, 22f));
                        Assert.That(bottom, Is.GreaterThanOrEqualTo(0f));
                    }
                    Sprite badge = view.Art.Get($@"ui\GameMainUI\Communal\{word}.tga");
                    Assert.That(badge, Is.Not.Null, word);
                    Image label = images.Single(image => image.name == "Trade category");
                    Assert.That(label.sprite, Is.SameAs(badge));
                    Assert.That(label.raycastTarget, Is.False);
                    Assert.That(label.rectTransform.anchoredPosition.x, Is.InRange(400f, 430f));
                    Assert.That(-label.rectTransform.anchoredPosition.y, Is.InRange(150f, 180f));
                }

                menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                {
                    ShopName = "商铺",
                    Offers = Array.Empty<MainMenu.NativeTradeOffer>(),
                    Back = menu.HideMenu,
                });
                yield return null;
                Assert.That(View().Content.Find("Empty item"), Is.Not.Null);
                Assert.That(View().Content.Find("Trade category"), Is.Null);
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TradeAndHotelHaveOneLeaveActionOnWideScreens()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var size = new Vector2Int(2400, 1080);
            Action restoreSize = SetRenderSize(size);
            try
            {
                yield return WaitForRenderSize(size);
                menu.ShowMenu();
                int exits = 0;
                menu.NativeRenderTradeHome("阿郁", "来看看吧，不买不要紧啦。", 100000, false,
                    () => { }, () => { }, () => { }, () => exits++);
                yield return null;
                CaptureLayoutScreenshot(View(), "Trade-exit-wide");
                yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "离开"), "touch");
                Assert.That(exits, Is.EqualTo(1));

                menu.NativeRenderHotelHome("客栈", 100, 1000, null, () => { }, null, () => exits++);
                yield return null;
                CaptureLayoutScreenshot(View(), "Hotel-exit-wide");
                yield return Activate(View().Selectables.OfType<Button>().Single(button => button.name == "离开"), "mouse");
                Assert.That(exits, Is.EqualTo(2));
            }
            finally
            {
                menu.HideMenu();
                restoreSize();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator TouchSelectingServiceRowsKeepsTheirScrolledPosition()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            menu.ShowMenu();
#if PAL3
            const string listName = "Antique scroll";
            int[] antiques = Get<GameResourceProvider>().GetGameItemInfos().Values.Where(item => item.Type == ItemType.Antique)
                .Select(item => (int)item.Id).Take(22).ToArray();
            void Show(int id) => menu.NativeRenderPawnshopAntiques(antiques, id, Show, menu.HideMenu);
#elif PAL3A
            const string listName = "Task list";
            var tasks = Enumerable.Range(0, 22).Select(i => new Core.DataReader.Txt.Task
            {
                Id = "test" + i,
                Title = "任务" + i,
                Type = "0",
                Description = "任务详情"
            }).ToArray();
            void Show(int index) => menu.NativeRenderTasksView(tasks, index, Show, null, null, menu.HideMenu);
#endif
            try
            {
                Show(0);
                yield return null;
                var scroll = View().Scrolls.Single(list => list.name == listName);
                scroll.content.anchoredPosition = Vector2.up * 305f;
                yield return null;
                yield return Activate(scroll.content.GetComponentsInChildren<Button>()[13], "touch");
                var rebuilt = View().Scrolls.Single(list => list.name == listName);
                Assert.That(rebuilt, Is.Not.SameAs(scroll));
                Assert.That(rebuilt.content.anchoredPosition.y, Is.EqualTo(305f).Within(.5f));
            }
            finally
            {
                menu.HideMenu();
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator CataloguePageTurnsKeepGamepadFocusOnAvailableArrows()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var battle = Get<GameSystems.Battle.BattleManager>().Progress;
            var original = battle.Capture();
            var progress = battle.Capture();
            progress.DefeatedMonsters.Clear();
            var actors = Get<GameResourceProvider>().GetCombatActorInfos().Values;
            progress.RecordMonsters(actors.Where(actor => actor.Type == CombatActorType.Monster).Take(3).Select(actor => (int)actor.Id));
            progress.RecordMonsters(actors.Where(actor => actor.Type == CombatActorType.Human).Take(1).Select(actor => (int)actor.Id));
            battle.Restore(progress, recalculateAttributes: false);
            try
            {
                menu.ShowMenu();
                Call(Get<GameSystems.Special.CraftingManager>(), "ShowCatalogueRace", 3, 0, (Action)menu.HideMenu, 0);
                yield return null;
                foreach (var (arrow, race, page, focus) in new[]
                {
                    ("下一页", "妖", "2 / 3", "下一页"),
                    ("下一页", "妖", "3 / 3", "下一页"),
                    ("下一页", "人", "1 / 1", "下一页"),
                    ("下一页", "魔", null, "上一页"),
                    ("上一页", "人", "1 / 1", "上一页"),
                    ("上一页", "妖", "3 / 3", "上一页"),
                    ("上一页", "妖", "2 / 3", "上一页"),
                    ("上一页", "妖", "1 / 3", "上一页"),
                    ("上一页", "鬼", null, "上一页"),
                    ("上一页", "仙", null, "上一页"),
                    ("上一页", "神", null, "下一页")
                })
                {
                    yield return Activate(ButtonFor(arrow), "pad");
                    Assert.That(View().Content.Find("JB left hdr").GetComponent<TMP_Text>().text, Does.StartWith(race));
                    Assert.That(View().Content.Find("JB page num")?.GetComponent<TMP_Text>().text, Is.EqualTo(page));
                    Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.EqualTo(ButtonFor(focus).gameObject));
                }
            }
            finally
            {
                menu.HideMenu();
                battle.Restore(original, recalculateAttributes: false);
            }
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator StandaloneCatalogueExitUsesTheFullIconAndClosesOnTouch()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            var model = new MainMenu.NativeCatalogueViewModel
            {
                Entries = Array.Empty<MainMenu.NativeCatalogueEntry>(),
                SelectRace = _ => { },
                Back = () => menu.CloseServiceMenu(),
            };
            Assert.That(menu.TryOpenServiceMenu(() => menu.NativeRenderCatalogueView(model), false), Is.True);
            try
            {
                yield return null;
                var view = View();
                Assert.That(view.Selectables.OfType<Button>().Where(button => button.name is "上一页" or "下一页")
                    .Any(button => button.interactable), Is.False);
                var exit = view.Selectables.OfType<Button>().Single(button => button.name == "离开");
                var icon = view.Art.Get(@"ui\Menu\Sub_Exit0.tga");
                Assert.That(icon, Is.Not.Null);
                Assert.That(exit.image.sprite, Is.SameAs(icon));
                var rect = (RectTransform)exit.transform;
                Assert.That(rect.anchoredPosition.x + rect.rect.width, Is.LessThanOrEqualTo(800f));
                Assert.That(-rect.anchoredPosition.y + rect.rect.height, Is.LessThanOrEqualTo(600f));
                CaptureLayoutScreenshot(view, "Standalone-catalogue-exit");
                yield return Activate(exit, "touch");
                Assert.That(menu.IsServiceMenuOpen, Is.False);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Gameplay));
            }
            finally
            {
                if (menu.IsServiceMenuOpen)
                    menu.CloseServiceMenu();
            }
        }

        // BootAndEnter reuses the same menu instance across Play Mode tests.
        private sealed class LayoutTabScope : IDisposable
        {
            private readonly MainMenu _menu;
            private readonly Dictionary<System.Reflection.FieldInfo, object> _previous = new();

            internal LayoutTabScope(MainMenu menu)
            {
                _menu = menu;
                foreach (string name in new[]
                {
                    "_nativeSkillFilter", "_settingsCategory", "_nativeGalleryHelpSection",
#if PAL3A
                    "_nativeArtbookCategoryIndex",
#endif
                })
                {
                    var field = typeof(MainMenu).GetField(name, Members);
                    _previous.Add(field, field.GetValue(menu));
                }
            }

            public void Dispose()
            {
                foreach (var entry in _previous)
                    entry.Key.SetValue(_menu, entry.Value);
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator UiLayoutAuditCapturesEveryMenuStateAndTextGeometry()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var tabs = new LayoutTabScope(menu);
            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            var items = resources.GetGameItemInfos().Values.ToArray();
            var settings = Get<GameSettings>();
            bool showDebugInfo = settings.IsDebugInfoEnabled;
            void PrepareMenu()
            {
                foreach (var item in items)
                    inventory.TryAdd((int)item.Id, 99);
                Pal3.Instance.Execute(new InventoryAddMoneyCommand(9999999));
                foreach (var actor in Get<TeamManager>().GetActorsInMenuOrder())
                    foreach (int skillId in resources.GetSkillInfos().Keys)
                        Pal3.Instance.Execute(new ActorAddSkillCommand((int)actor, skillId));
                Pal3.Instance.Execute(new FeatureEnableJusticeBookCommand(1));
#if PAL3
                Pal3.Instance.Execute(new FeatureEnableSwordPurifyingCommand(1));
#endif
                var battle = Get<GameSystems.Battle.BattleManager>().Progress;
                var progress = battle.Capture();
                progress.RecordMonsters(resources.GetCombatActorInfos().Values
                    .Where(actor => actor.Type != 0).Select(actor => (int)actor.Id));
                battle.Restore(progress, recalculateAttributes: false);
                menu.ShowMenu();
            }

            Action noop = () => { };
            Action<int> noint = _ => { };
            Action<int, int> nopair = (_, _) => { };
            var geometry = new List<object>();
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            var sizes = new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720),
                new Vector2Int(1600, 720), new Vector2Int(720, 1280) };
            if (Environment.GetEnvironmentVariable("PAL3_LAYOUT_QUICK") == "1")
                sizes = sizes.Take(1).ToArray();
            foreach (var size in sizes)
            {
                Action restore = SetRenderSize(size);
                IEnumerator Shot(string key, bool scrollBottom = true)
                {
                    yield return null;
                    Canvas.ForceUpdateCanvases();
                    var view = View();
                    string name = "Audit-" + key + "-" + size.x + "x" + size.y;
                    CaptureLayoutScreenshot(view, name);
                    RecordLayoutGeometry(view, name, geometry);
                    if (scrollBottom && view.Content.GetComponentsInChildren<ScrollRect>().Any(scroll => scroll.content.rect.height > scroll.viewport.rect.height + 1))
                    {
                        foreach (var scroll in view.Content.GetComponentsInChildren<ScrollRect>())
                        {
                            scroll.StopMovement();
                            scroll.verticalNormalizedPosition = 0;
                        }
                        yield return null;
                        CaptureLayoutScreenshot(view, name + "-bottom");
                        RecordLayoutGeometry(view, name + "-bottom", geometry);
                    }
                }
                try
                {
                    yield return WaitForRenderSize(size);
                    settings.IsDebugInfoEnabled = false;
                    PrepareMenu();
                    foreach (var actor in Get<TeamManager>().GetActorsInMenuOrder())
                    {
                        menu.ShowNativeParty((int)actor);
                        yield return Shot("Status-" + actor);
                        foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
                        {
                            menu.ShowNativeEquipment(actor, slot);
                            yield return Shot("Equipment-" + actor + "-" + slot);
                        }
                        var skillFilter = typeof(MainMenu).GetField("_nativeSkillFilter", Members);
                        skillFilter.SetValue(menu, Enum.Parse(skillFilter.FieldType, "All"));
                        menu.ShowNativeSkills(actor);
                        yield return Shot("Skills-" + actor);
                        foreach (string filter in new[] { "特技", "水", "火", "雷", "风", "土", "双" })
                        {
                            menu.ShowNativeSkills(actor);
                            Button tab = View().Content.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == "SkillTab " + filter);
                            Assert.That(tab, Is.Not.Null, "Missing skill tab " + filter);
                            tab.onClick.Invoke();
                            yield return Shot("Skills-" + actor + "-" + filter);
                        }
                        menu.ShowNativeFormation(actor);
                        yield return Shot("Formation-" + actor);
                    }
#if PAL3
                    int categories = 6;
#elif PAL3A
                    int categories = 5;
#endif
                    for (int category = 0; category < categories; category++)
                    {
                        menu.ShowNativeInventory(category);
                        yield return Shot("Inventory-" + category);
                    }
                    foreach (var range in new[] { TargetRangeType.FirstPartySingle, TargetRangeType.FirstPartyAll })
                    {
                        menu.DrawRecoveryTargets("紫菁玉蓉膏", range, noop, _ => true, _ => (true, null, null));
                        yield return Shot("Recovery-targets-" + range);
                    }
                    Call(menu, "ShowNativeSystem");
                    yield return Shot("System");
                    Call(menu, "ShowNativeSaveGroupPicker", MainMenu.NativeSaveMode.Load);
                    yield return Shot("Save-groups");
                    Call(menu, "ChangeNativeSaveGroup", MainMenu.NativeSaveMode.Load, 9);
                    yield return Shot("Load-last-group");
                    Call(menu, "NativeMessage", "提示", "物品不足，无法完成此操作。", noop);
                    yield return Shot("Message");
                    Call(menu, "NativeConfirm", "是否返回主菜单？尚未保存的游戏进度将丢失。", "返回主菜单", noop, noop);
                    yield return Shot("Confirmation");
                    Call(menu, "ShowNativeQuantityPicker", "紫菁玉蓉膏", 99, 99, 9999999, (Action<int>)noint, noop);
                    yield return Shot("Quantity");
                    for (int category = 0; category < 5; category++)
                    {
                        var field = typeof(MainMenu).GetField("_settingsCategory", Members);
                        field.SetValue(menu, Enum.ToObject(field.FieldType, category));
                        Call(menu, "ShowNativeSettings");
                        yield return Shot("Settings-" + category);
                    }
                    Call(menu, "ShowNativeGameDataSettings");
                    yield return Shot("Game-data");
                    menu.NativeRenderTradeHome("唐家堡杂货铺", "客官请随便看看！本店货物齐全，价格公道。", 9999999, false, noop, noop, noop, noop);
                    yield return Shot("Shop-home");
                    foreach (bool buy in new[] { true, false })
                    {
                        var offers = items.Take(35).Select(item => new MainMenu.NativeTradeOffer
                        {
                            ItemId = (int)item.Id,
                            Name = item.Name,
                            Type = item.Type,
                            UnitPrice = 999999,
                            Owned = 99,
                            MaxQuantity = 99,
                            CartQuantity = 99,
                            UsesCart = buy,
                        }).ToArray();
                        menu.NativeRenderTradeBrowser(new MainMenu.NativeTradeBrowseModel
                        {
                            ShopId = "layout-audit",
                            ShopName = "唐家堡杂货铺",
                            Purchase = buy,
                            Money = 9999999,
                            Categories = new[] { "恢复", "攻击", "装备", "其他" },
                            Offers = offers,
                            SelectedItemId = offers[0].ItemId,
                            Quantity = 99,
                            AllowsBargaining = true,
                            CartItemCount = 99,
                            CartSubtotal = 99999999,
                            Feedback = "购买前请确认数量与所需金钱。",
                            SelectCategory = noint,
                            SelectItem = noint,
                            SetQuantity = noint,
                            CommitSingle = nopair,
                            ConfirmSale = noop,
                            UpdateCart = nopair,
                            RemoveFromCart = noint,
                            OpenCheckout = noop,
                            Back = noop,
                        });
                        yield return Shot(buy ? "Shop-buy" : "Shop-sell");
                    }
#if PAL3
                    menu.NativeRenderTradeBargain(new MainMenu.NativeTradeBargainModel
                    {
                        ShopName = "唐家堡杂货铺",
                        Lines = items.Take(16).Select(item => new MainMenu.NativeTradeCartLine
                        {
                            ItemId = (int)item.Id,
                            Name = item.Name,
                            UnitPrice = 99999,
                            Quantity = 99,
                            Capacity = 99
                        }).ToArray(),
                        Subtotal = 99999999,
                        Money = 9999999,
                        CanSettle = true,
                        CanPayFullPrice = true,
                        FirstDiscount = 7,
                        LastDiscount = 9,
                        MinimumFold = 7,
                        Refusals = 2,
                        Patience = 3,
                        Feedback = "客官，这个价格已经很便宜了。",
                        BuyFullPrice = noop,
                        MakeOffer = noint,
                        ClearCart = noop,
                        Back = noop,
                    });
                    yield return Shot("Shop-bargain");
                    menu.NativeRenderTradeResult("唐家堡杂货铺", "交易完成", "多谢惠顾，欢迎下次再来。", noop);
                    yield return Shot("Shop-result");
#endif
                    menu.NativeRenderHotelHome("逍遥客栈", 999999, 9999999, "住一晚可以恢复全队的精与神。客官要住宿吗？", noop, noop, noop);
                    yield return Shot("Hotel");
                    menu.NativeRenderHotelConfirm("逍遥客栈", 999999, 9999999, "是否花费 999999 文住宿休息？", noop, noop);
                    yield return Shot("Hotel-confirm");
                    menu.NativeRenderSmeltingHome(noop, noop, noop);
                    yield return Shot("Smelting-home");
#if PAL3
                    foreach (bool smelt in new[] { false, true })
                    {
                        menu.NativeRenderCraftingView(new MainMenu.NativeCraftingViewModel
                        {
                            IsSmeltingEntry = smelt,
                            Filters = new[] { "全部", "可制作", "未学会" },
                            Entries = items.Take(22).Select((item, index) => new MainMenu.NativeCraftingEntry
                            {
                                Key = index,
                                ProductId = (int)item.Id,
                                ProductName = item.Name,
                                ActorId = index % 2 == 0 ? 0 : 4,
                                ActorName = Get<PlayerProgressManager>().GetName(index % 2 == 0 ? 0 : 4),
                                BlueprintId = 0,
                                IsMedicine = !smelt,
                                CanCraft = true,
                                CanLearn = true,
                                SuccessChance = 75,
                                RequiredFavor = 50,
                                CurrentFavor = 99,
                                Materials = items.Take(3).Select(m => ((int)m.Id, m.Name, 3, 99)).ToArray(),
                                Learn = noop,
                                Craft = noop,
                            }).ToArray(),
                            SelectedIndex = 0,
                            Feedback = "材料充足，可以开始制作。",
                            SelectFilter = noint,
                            SelectEntry = noint,
                            Talk = noop,
                            Back = noop,
                        });
                        yield return Shot(smelt ? "Smelting" : "Crafting");
                    }
#elif PAL3A
                    var story = Get<Script.IUserVariableStore<ushort, int>>();
                    int previousStage = story.Get(Core.Contract.Constants.ScriptConstants.MainStoryVariableId);
                    try
                    {
                        UnlockCrafting();
                        Get<GameSystems.Special.CraftingManager>().ShowCrafting(0, noop);
                        yield return Shot("Crafting");
                    }
                    finally
                    {
                        story.Set(Core.Contract.Constants.ScriptConstants.MainStoryVariableId, previousStage);
                    }
#endif
                    menu.NativeRenderLearnCompose((int)items[0].Id, items[0].Name,
                        Get<TeamManager>().GetActorsInMenuOrder().Select(actor => new MainMenu.NativeLearnComposeMember
                        {
                            Actor = actor,
                            Name = Get<PlayerProgressManager>().GetName((int)actor),
                            CanLearn = true,
                            LearnedCount = 5,
                            Select = noop
                        }).ToArray(), null);
                    yield return Shot("Learn-compose");
                    foreach (NativeMenuPage page in new[] { NativeMenuPage.Catalogue,
#if PAL3
                        NativeMenuPage.Sword,
#elif PAL3A
                        NativeMenuPage.Tasks,
#endif
                    })
                    {
                        Call(menu, "ShowNativeSpecial", page);
                        yield return Shot(page.ToString());
                    }
#if PAL3A
                    var tasks = Enumerable.Range(0, 20).Select(i => new Core.DataReader.Txt.Task
                    {
                        Id = "qa-" + i,
                        Title = "寻找失散的同伴与重要物品",
                        Type = i % 2 == 0 ? "0" : "1",
                        Description = string.Concat(Enumerable.Repeat("前往蜀山与同伴会合，再向掌门询问地脉的消息。", 8)),
                    }).ToArray();
                    menu.NativeRenderTasksView(tasks, 0, noint, noop, noop, noop);
                    yield return Shot("Tasks-populated");
#endif
#if PAL3
                    foreach (bool selected in new[] { false, true })
                    {
                        menu.NativeRenderSwordPurify(new MainMenu.NativeSwordPurifyModel
                        {
                            Face = 0,
                            ElementName = "水",
                            SideName = "阳面",
                            AncientTotal = selected ? 299 : 0,
                            LongjingshiCount = 99,
                            CurrentAttack = 60,
                            CurrentCharge = 10,
                            CurrentSkill = "残影剑",
                            PreviewAttack = 220,
                            PreviewCharge = 100,
                            PreviewSkill = "天地元灵斩",
                            CanConfirm = selected,
                            Feedback = selected ? "选定祭品后，确认净化将消耗龙精石与祭品。" : "",
                            Candidates = items.Take(30).Select((item, index) => new MainMenu.NativeSwordOfferingItem
                            {
                                ItemId = (int)item.Id,
                                Name = item.Name,
                                AncientValue = 34,
                                Owned = 99,
                                Selected = selected && index == 0 ? 9 : 0
                            }).ToArray(),
                            AddOne = noint,
                            RemoveOne = noint,
                            ClearAll = noop,
                            Confirm = noop,
                            Back = noop,
                        });
                        yield return Shot(selected ? "Sword-purify-selected" : "Sword-purify");
                    }
                    menu.NativeRenderPawnshopHome(new MainMenu.NativePawnshopHomeModel
                    {
                        Level = 4,
                        Investment = 500000,
                        ModeName = "综合",
                        Money = 9999999,
                        PeriodLabel = "高",
                        AccrualLabel = "高",
                        UnhockLabel = "高",
                        Invest = noop,
                        Exhibit = noop,
                        BuyStock = noop,
                        SellItems = noop,
                        Settings = noop,
                        Talk = noop,
                        Rest = noop,
                        Leave = noop,
                    });
                    yield return Shot("Pawnshop");
                    menu.NativeRenderPawnshopInvest(4, 500000, 9999999, 999999, 999999, noint, noop);
                    yield return Shot("Pawnshop-invest");
                    menu.NativeRenderPawnshopSettings(new[] { "综合", "装备", "药品" }, 0, 0, 1, 2, noint, noint, noint, noint, noop);
                    yield return Shot("Pawnshop-policy");
                    menu.NativeRenderPawnshopAntiques(items.Where(item => item.Type == ItemType.Antique).Take(20).Select(item => (int)item.Id).ToArray(), null, noint, noop);
                    yield return Shot("Pawnshop-antiques");
#endif
                    // Title and gallery are rendered last because they reset the toolbar session.
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                    yield return null;
                    yield return Shot("Title");
#if PAL3
                    Call(menu, "ShowNativeTitleReplays");
                    yield return Shot("Title-replays");
#endif
                    foreach (string method in new[] { "ShowNativeGalleryVideos", "ShowNativeGalleryMusic", "ShowNativeGalleryArtwork", "ShowNativeGalleryHelp" })
                    {
                        if (method == "ShowNativeGalleryVideos")
                            Call(menu, method, 0);
                        else if (method == "ShowNativeGalleryArtwork")
                            Call(menu, method, false);
                        else
                            Call(menu, method);
                        yield return Shot(method);
                    }
#if PAL3A
                    Call(menu, "ShowNativeGalleryArtbook");
                    yield return Shot("Artbook");
#endif
                    menu.HideMenu();
                    if (size != sizes[sizes.Length - 1])
                        yield return BootAndEnter();
                }
                finally
                {
                    menu.HideMenu();
                    settings.IsDebugInfoEnabled = showDebugInfo;
                    restore();
                }
            }
            if (!string.IsNullOrEmpty(output))
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-geometry.json"), JsonConvert.SerializeObject(geometry, Formatting.Indented));
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator UiLayoutAuditCapturesImportSaveAndGallerySubpages()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var tabs = new LayoutTabScope(menu);
            var records = new List<object>();
            Action noop = () => { };
            var style = typeof(MainMenu).GetField("_originalDocumentUiStyle", Members);
            object previousStyle = style.GetValue(menu);
            try
            {
                foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
                {
                    Action restore = SetRenderSize(size);
                    IEnumerator Shot(string name)
                    {
                        yield return null;
                        var view = View();
                        string key = "Supplement-" + name + "-" + size.x + "x" + size.y;
                        CaptureLayoutScreenshot(view, key);
                        RecordLayoutGeometry(view, key, records);
                        foreach (var scroll in view.Content.GetComponentsInChildren<ScrollRect>())
                            scroll.verticalNormalizedPosition = 0;
                        yield return null;
                        CaptureLayoutScreenshot(view, key + "-bottom");
                        RecordLayoutGeometry(view, key + "-bottom", records);
                    }
                    try
                    {
                        yield return WaitForRenderSize(size);
                        menu.ShowMenu();
                        foreach (MainMenu.NativeSaveMode mode in Enum.GetValues(typeof(MainMenu.NativeSaveMode)))
                        {
                            Call(menu, "ShowNativeSaveSlots", mode);
                            yield return Shot("Save-" + mode);
                        }
                        foreach (string platform in new[] { "Ios", "Android" })
                        {
                            style.SetValue(menu, Enum.Parse(style.FieldType, platform));
                            foreach (var kind in new[] { OriginalDocumentKind.Save, OriginalDocumentKind.Unlocks,
#if PAL3A
                                OriginalDocumentKind.Completion,
#endif
                            })
                            {
                                Call(menu, "ShowOriginalImportSources", kind, noop, noop);
                                yield return Shot("Import-" + platform + "-" + kind);
                            }
                        }
                        Call(menu, "ShowOriginalImportLoadingDialog", "导入存档", "正在读取并导入存档文件夹……", noop);
                        yield return Shot("Import-loading");
#if PAL3
                        menu.RenderWishPoolChoices(noop, new[] { ("我希望景天平安", noop), ("我希望雪见平安", noop), ("离开许愿池", noop) });
                        yield return Shot("Wish-pool");
#endif
#if PAL3A
                        Call(menu, "ShowInheritanceChoice", "是否继承通关档中的部分道具、金钱与记录？\n将使用可读取的备份通关档。", "继承通关进度", "不继承", noop, noop);
                        yield return Shot("Inheritance");
                        Call(menu, "CancelInheritancePrompt");
#endif
                        Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                        yield return null;
#if PAL3
                        Call(menu, "ShowNativeCredits");
                        yield return Shot("Credits");
#endif
                        for (int section = 0; section < 3; section++)
                        {
                            typeof(MainMenu).GetField("_nativeGalleryHelpSection", Members).SetValue(menu, section);
                            Call(menu, "ShowNativeGalleryHelp");
                            yield return Shot("Help-" + section);
                        }
                        Call(menu, "ShowNativeGalleryArtwork", true);
                        yield return Shot("Artwork-fullscreen");
#if PAL3A
                        var categories = (System.Collections.IList)Call(menu, "GetNativeArtbookCategories");
                        for (int category = 0; category < categories.Count; category++)
                        {
                            typeof(MainMenu).GetField("_nativeArtbookCategoryIndex", Members).SetValue(menu, category);
                            Call(menu, "ShowNativeGalleryArtbook");
                            yield return Shot("Artbook-category-" + category);
                        }
#endif
                    }
                    finally
                    {
                        menu.HideMenu();
                        restore();
                    }
                    yield return BootAndEnter();
                }
            }
            finally
            {
                style.SetValue(menu, previousStyle);
                menu.HideMenu();
            }
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(output))
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-supplement-geometry.json"), JsonConvert.SerializeObject(records, Formatting.Indented));
        }

        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator UiLayoutAuditMeasuresEveryOriginalItemAndSkillDescription()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var tabs = new LayoutTabScope(menu);
            var resources = Get<GameResourceProvider>();
            var inventory = Get<InventoryManager>();
            foreach (int id in resources.GetGameItemInfos().Keys)
                inventory.TryAdd(id, 99);
            foreach (var actor in Get<TeamManager>().GetActorsInMenuOrder())
                foreach (int skill in resources.GetSkillInfos().Keys)
                    Pal3.Instance.Execute(new ActorAddSkillCommand((int)actor, skill));
            var geometry = new List<object>();
            menu.ShowMenu();
#if PAL3
            int categories = 6;
#elif PAL3A
            int categories = 5;
#endif
            for (int category = 0; category < categories; category++)
            {
                menu.ShowNativeInventory(category);
                yield return null;
                var rows = View().Content.GetComponentsInChildren<Button>().Where(button => button.name.StartsWith("ItemRow ", StringComparison.Ordinal)).ToArray();
                Assert.That(rows, Is.Not.Empty, "Inventory category " + category);
                foreach (var row in rows)
                {
                    row.onClick.Invoke();
                    Canvas.ForceUpdateCanvases();
                    RecordLayoutGeometry(View(), "Item-" + row.name, geometry, detailOnly: true);
                }
            }
            foreach (var actor in Get<TeamManager>().GetActorsInMenuOrder())
            {
                var skillFilter = typeof(MainMenu).GetField("_nativeSkillFilter", Members);
                skillFilter.SetValue(menu, Enum.Parse(skillFilter.FieldType, "All"));
                menu.ShowNativeSkills(actor);
                yield return null;
                var rows = View().Content.GetComponentsInChildren<Button>().Where(button => button.name.StartsWith("SkillRow ", StringComparison.Ordinal)).ToArray();
                Assert.That(rows, Is.Not.Empty, "Skill list for " + actor);
                foreach (var row in rows)
                {
                    row.onClick.Invoke();
                    Canvas.ForceUpdateCanvases();
                    RecordLayoutGeometry(View(), "Skill-" + actor + "-" + row.name, geometry, detailOnly: true);
                }
            }
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-all-descriptions.json"), JsonConvert.SerializeObject(geometry, Formatting.Indented));
            }
            inventory.RestoreInventory(0, new Dictionary<int, int>());
            for (int category = 0; category < categories; category++)
            {
                menu.ShowNativeInventory(category);
                yield return null;
                CaptureLayoutScreenshot(View(), "Audit-Inventory-empty-" + category);
            }
            menu.HideMenu();
        }

        [UnityTest, Category("LocalGameData"), Timeout(600000)]
        public IEnumerator UiLayoutAuditMeasuresEveryCatalogueEntryAndCapturesReserveActor()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var tabs = new LayoutTabScope(menu);
            var resources = Get<GameResourceProvider>();
            var team = Get<TeamManager>();
            var records = new List<object>();
            var catalogueRecords = new List<object>();
            var party = team.GetActorsInMenuOrder();
            if (party.Count >= 4)
                team.RemoveActor(party.Last());
            PlayerActorId reserve = (PlayerActorId)4;
            team.AddActor(reserve);
            foreach (int id in resources.GetGameItemInfos().Keys)
                Get<InventoryManager>().TryAdd(id, 99);
            foreach (int id in resources.GetSkillInfos().Keys)
                Pal3.Instance.Execute(new ActorAddSkillCommand(4, id));
            foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                Action restore = SetRenderSize(size);
                IEnumerator Shot(string key)
                {
                    yield return null;
                    string name = "Audit-" + key + "-" + size.x + "x" + size.y;
                    CaptureLayoutScreenshot(View(), name);
                    RecordLayoutGeometry(View(), name, records);
                    foreach (ScrollRect scroll in View().Content.GetComponentsInChildren<ScrollRect>())
                        scroll.verticalNormalizedPosition = 0;
                    yield return null;
                    CaptureLayoutScreenshot(View(), name + "-bottom");
                    RecordLayoutGeometry(View(), name + "-bottom", records);
                }
                try
                {
                    yield return WaitForRenderSize(size);
                    menu.ShowMenu();
                    menu.ShowNativeParty(4);
                    yield return Shot("Status-" + reserve);
                    foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
                    {
                        menu.ShowNativeEquipment(reserve, slot);
                        yield return Shot("Equipment-" + reserve + "-" + slot);
                    }
                    var skillFilter = typeof(MainMenu).GetField("_nativeSkillFilter", Members);
                    skillFilter.SetValue(menu, Enum.Parse(skillFilter.FieldType, "All"));
                    menu.ShowNativeSkills(reserve);
                    yield return Shot("Skills-" + reserve);
                    foreach (string filter in new[] { "特技", "水", "火", "雷", "风", "土", "双" })
                    {
                        menu.ShowNativeSkills(reserve);
                        Button tab = View().Content.GetComponentsInChildren<Button>().FirstOrDefault(button => button.name == "SkillTab " + filter);
                        Assert.That(tab, Is.Not.Null, "Missing skill tab " + filter);
                        tab.onClick.Invoke();
                        yield return Shot("Skills-" + reserve + "-" + filter);
                    }
                    menu.ShowNativeFormation(reserve);
                    yield return Shot("Formation-" + reserve);
                    for (int category = 0; category < 5; category++)
                    {
                        var field = typeof(MainMenu).GetField("_settingsCategory", Members);
                        field.SetValue(menu, Enum.ToObject(field.FieldType, category));
                        Call(menu, "ShowNativeSettings");
                        yield return Shot("Settings-" + category);
                    }
                }
                finally { restore(); }
            }
            var battle = Get<GameSystems.Battle.BattleManager>().Progress;
            var progress = battle.Capture();
            var monsters = resources.GetCombatActorInfos().Values.Where(actor => actor.Type != 0).ToArray();
            progress.RecordMonsters(monsters.Select(actor => (int)actor.Id));
            battle.Restore(progress, recalculateAttributes: false);
            CombatActorType[] races = { CombatActorType.God, CombatActorType.Fairy, CombatActorType.Ghost,
                CombatActorType.Monster, CombatActorType.Human, CombatActorType.Demon };
            Action restoreCatalogue = SetRenderSize(new Vector2Int(800, 600));
            try
            {
                yield return WaitForRenderSize(new Vector2Int(800, 600));
                for (int race = 0; race < races.Length; race++)
                {
                    var entries = monsters.Where(actor => actor.Type == races[race]).OrderBy(actor => actor.Id).ToArray();
                    for (int entry = 0; entry < Math.Max(1, entries.Length); entry++)
                    {
                        Call(Get<GameSystems.Special.CraftingManager>(), "ShowCatalogueRace", race, entry, (Action)(() => { }), 0);
                        yield return null;
                        string name = "Catalogue-entry-" + race + "-" + (entries.Length > 0 ? entries[entry].Id.ToString() : "empty");
                        CaptureLayoutScreenshot(View(), name);
                        RecordLayoutGeometry(View(), name, catalogueRecords);
                    }
                }
            }
            finally
            {
                restoreCatalogue();
                menu.HideMenu();
            }
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(output))
            {
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-reserve-settings-geometry.json"), JsonConvert.SerializeObject(records, Formatting.Indented));
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-catalogue-geometry.json"), JsonConvert.SerializeObject(catalogueRecords, Formatting.Indented));
            }
        }

        [UnityTest, Category("LocalGameData"), Timeout(300000)]
        public IEnumerator UiLayoutAuditCapturesUnlockedVideoGalleryAtFourRatios()
        {
            yield return BootAndEnter();
            var menu = Get<MainMenu>();
            using var tabs = new LayoutTabScope(menu);
            using var preferences = new UnlockPreferences();
            var slots = (Array)typeof(MainMenu).GetField("NativeGalleryMovieSlots",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetValue(null);
            foreach (object slot in slots)
                Get<GameSettings>().Progress.MarkMovie((string)slot.GetType().GetField("Key").GetValue(slot));
            var records = new List<object>();
            foreach (var size in new[] { new Vector2Int(800, 600), new Vector2Int(1280, 720), new Vector2Int(1600, 720), new Vector2Int(720, 1280) })
            {
                Action restore = SetRenderSize(size);
                try
                {
                    yield return WaitForRenderSize(size);
                    Pal3.Instance.Execute(new GameSwitchToMainMenuCommand());
                    yield return null;
                    Call(menu, "ShowNativeGalleryVideos", 0);
                    yield return null;
                    Assert.That(View().Content.GetComponentsInChildren<TextMeshProUGUI>().Any(label =>
                        label.name == "EmptyVideosTitle"), Is.False, "installed movies were unlocked for this fixture");
                    string name = "Audit-Gallery-videos-unlocked-" + size.x + "x" + size.y;
                    CaptureLayoutScreenshot(View(), name);
                    RecordLayoutGeometry(View(), name, records);
                }
                finally { restore(); }
            }
            menu.HideMenu();
            string output = Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES");
            if (!string.IsNullOrEmpty(output))
                File.WriteAllText(Path.Combine(output, Constants.GameConstants.AppName + "-gallery-unlocked-geometry.json"), JsonConvert.SerializeObject(records, Formatting.Indented));
        }

        private static void CaptureLayoutScreenshot(NativeMenuView view, string name)
        {
            Canvas.ForceUpdateCanvases();
            Capture(view, name);
        }

        private static void RecordLayoutGeometry(NativeMenuView view, string page, List<object> records, bool detailOnly = false)
        {
            bool export = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PAL3_NATIVE_MENU_CAPTURES"));
            foreach (var label in view.Content.GetComponentsInChildren<TextMeshProUGUI>())
            {
                if (detailOnly && !label.name.StartsWith("Detail", StringComparison.Ordinal) && !label.name.StartsWith("SkillDetail", StringComparison.Ordinal))
                    continue;
                label.ForceMeshUpdate();
                var scroll = label.GetComponentInParent<ScrollRect>();
                Assert.That(label.isTextOverflowing, Is.False, page + " / " + label.name + ": " + label.text);
                if (label.name is "Status" or "Recipe maker" or "Item meta" or "Line total" ||
                    label.name.StartsWith("Offer count ", StringComparison.Ordinal) ||
                    label.name.StartsWith("Line total ", StringComparison.Ordinal))
                    Assert.That(label.isTextTruncated, Is.False, page + " / " + label.name + ": " + label.text);
                if (scroll != null && label.transform.IsChildOf(scroll.content))
                {
                    Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.content, label.rectTransform);
                    Assert.That(bounds.min.x, Is.GreaterThanOrEqualTo(scroll.content.rect.xMin - .5f), page + " / " + label.name);
                    Assert.That(bounds.max.x, Is.LessThanOrEqualTo(scroll.content.rect.xMax + .5f), page + " / " + label.name);
                }
                if (!export)
                    continue;

                records.Add(new
                {
                    page,
                    name = label.name,
                    text = label.text,
                    width = label.rectTransform.rect.width,
                    height = label.rectTransform.rect.height,
                    preferredHeight = label.GetPreferredValues(label.text, label.rectTransform.rect.width, float.PositiveInfinity).y,
                    font = label.fontSize,
                    overflow = label.isTextOverflowing,
                    mode = label.overflowMode.ToString(),
                    x = label.rectTransform.anchoredPosition.x,
                    y = -label.rectTransform.anchoredPosition.y,
                    parent = label.transform.parent.name,
                    scroll = scroll != null ? scroll.name : null,
                    contentWidth = scroll != null ? scroll.content.rect.width : 0,
                    contentHeight = scroll != null ? scroll.content.rect.height : 0,
                });
            }
        }
    }
}
