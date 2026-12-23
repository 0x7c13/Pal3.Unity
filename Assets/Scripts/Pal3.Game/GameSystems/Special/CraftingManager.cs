// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
#if PAL3A
    using Core.Contract.Constants;
    using Script;
#endif
    using Core.DataReader.Gdb;
    using Data;
    using Dev;
    using Engine.Services;
    using Favor;
    using Inventory;
    using Team;
    using UI.NativeMenus;

    internal sealed partial class CraftingManager : IDisposable,
        ICommandExecutor<PlayerLearnComposeCommand>,
        ICommandExecutor<UIShowSmeltingMenuCommand>,
        ICommandExecutor<FeatureEnableJusticeBookCommand>,
        ICommandExecutor<ResetGameStateCommand>
#if PAL3A
        , ICommandExecutor<GameCompleteCommand>
#endif
        , ICommandExecutor<FeatureEnableSwordPurifyingCommand>, ICommandExecutor<FeatureEnableSwordSkillCommand>
    {
        private readonly IDictionary<int, GameItemInfo> _items;
        private readonly IDictionary<int, SkillInfo> _skills;
        private readonly GameResourceProvider _resources;
        private readonly InventoryManager _inventory;
        private readonly PlayerProgressManager _actors;
        private readonly TeamManager _team;
        private readonly FavorManager _favor;
        private readonly Func<MainMenu> _menu;
        private SpecialGameplayState _state = new();
#if PAL3A
        private readonly Dictionary<(int Actor, string Key), string> _craftingLines = new();
        private readonly IUserVariableStore<ushort, int> _variables;
        private readonly int[] _donateFavor = new int[5];
        private readonly int[] _composeFavor = new int[5];
#endif

        internal CraftingManager(GameResourceProvider resources, InventoryManager inventory, PlayerProgressManager actors,
            TeamManager team, FavorManager favor,
#if PAL3A
            IUserVariableStore<ushort, int> variables,
#endif
            Func<MainMenu> menu)
        {
            _resources = resources;
            _items = resources.GetGameItemInfos();
            _skills = resources.GetSkillInfos();
            _inventory = inventory;
            _actors = actors;
            _team = team;
            _favor = favor;
            _menu = menu;
#if PAL3A
            _variables = variables;
            int actor = 0;
            foreach (string raw in resources.ReadBaseDataText(@"datascript\CompDonate.txt").Split('\n'))
            {
                string line = raw.Split(';')[0].Trim();
                int start = line.IndexOf('$');
                if (System.Text.RegularExpressions.Regex.Match(line, @"^(?:Begin,\s*)?sec([1-4])$") is { Success: true } section)
                    actor = int.Parse(section.Groups[1].Value);
                else if (actor != 0 && start > 0 && line.EndsWith("&", StringComparison.Ordinal))
                {
                    string key = line[..start].Trim();
                    string content = line[(start + 1)..^1].Trim();
                    _craftingLines[(actor, key)] = content;
                    if (key == "ADDINTIMACY_DONATE" && int.TryParse(content, out int donation))
                        _donateFavor[actor] = donation;
                    if (key == "ADDINTIMACY_COMPOSE" && int.TryParse(content, out int composition))
                        _composeFavor[actor] = composition;
                }
            }
#endif
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        internal CraftingManager(IDictionary<int, GameItemInfo> items, InventoryManager inventory, PlayerProgressManager actors,
            TeamManager team, FavorManager favor,
#if PAL3A
            IUserVariableStore<ushort, int> variables,
#endif
            Func<MainMenu> menu = null)
        {
#if PAL3A
            _variables = variables;
#endif
            _items = items;
            _skills = new Dictionary<int, SkillInfo>();
            _inventory = inventory;
            _actors = actors;
            _team = team;
            _favor = favor;
            _menu = menu;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
#if PAL3
            ClearWishPresentation();
#endif
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

#if PAL3A
        // Q05/2004 announces donation and crafting just before advancing the story.
        internal const int CraftingUnlockStage = 60100;

        internal static bool IsCraftingUnlocked(IUserVariableStore<ushort, int> variables) =>
            variables.Get(ScriptConstants.MainStoryVariableId) >= CraftingUnlockStage;

        private bool CraftingUnlocked => IsCraftingUnlocked(_variables);

        // Native seed entries are filled in gift order, regardless of seed id.
        internal int ReceivedFlowerSeedCount => _state.KnownBlueprints.Count(id => id is >= 6311 and <= 6320);
#endif

        internal SpecialGameplayState Capture() => _state.Copy();

        internal void Restore(SpecialGameplayState state)
        {
#if PAL3
            _menu?.Invoke()?.CancelNativeMedicineForStateChange();
#endif
            _state = state?.Copy() ?? new SpecialGameplayState();
        }

        public void Execute(ResetGameStateCommand command)
        {
            _state = new SpecialGameplayState();
#if PAL3
            _smeltingTalkScript = 0;
            _smeltingServiceActive = false;
            _smeltingSessionId++;
            ClearWishPresentation();
#endif
        }

        public void Execute(FeatureEnableJusticeBookCommand command) => _state.JusticeBookEnabled = command.Enable != 0;

        internal void OpenCatalogue(bool waitForScript) =>
            _menu().TryOpenServiceMenu(() => ShowCatalogue(0, () => _menu().CloseServiceMenu()),
                waitForScript, page: NativeMenuPage.Catalogue);

        internal void ShowNativeMenu(NativeMenuPage page, Action back)
        {
            switch (page)
            {
#if PAL3
                case NativeMenuPage.Sword:
                    if (_state.SwordPurifyingEnabled)
                        ShowSword(back);
                    else
                        back?.Invoke();
                    break;
#endif
                case NativeMenuPage.Catalogue:
                    if (_state.JusticeBookEnabled)
                        ShowCatalogue(0, back);
                    else
                        back?.Invoke();
                    break;
#if PAL3A
                case NativeMenuPage.Tasks:
                    ShowTasks(back);
                    break;
#endif
                case NativeMenuPage.Crafting:
                    ShowCrafting(0, back);
                    break;
                default:
                    ShowHome(back);
                    break;
            }
        }

#if PAL3A
        public void Execute(GameCompleteCommand command)
        {
            var menu = _menu();
            ServiceLocator.Instance.Get<Audio.AudioManager>().Execute(new ResetGameStateCommand());
            if (!menu.TryOpenCompletionMenu())
            {
                throw new InvalidOperationException("Unable to display the game completion screen.");
            }
        }
#endif

#if PAL3
        internal bool SwordSkillEnabled => _state.SwordSkillEnabled;

#endif

        public void Execute(FeatureEnableSwordPurifyingCommand command) => _state.SwordPurifyingEnabled = command.Enable != 0;

        public void Execute(FeatureEnableSwordSkillCommand command)
        {
#if PAL3
            _state.SwordSkillEnabled = command.Enable != 0;
#endif
        }

        public void Execute(PlayerLearnComposeCommand command)
        {
#if PAL3
            if (CraftingRules.Medicine(command.ObjectId) == null)
                return;
            MainMenu menu = _menu();
            string productName = _items[command.ObjectId].Name;
            void Choose()
            {
                var members = new List<MainMenu.NativeLearnComposeMember>();
                foreach (var member in _team.GetActorsInMenuOrder())
                {
                    int actor = (int)member;
                    string actorName = _actors.GetName(actor);
                    bool hasDict = _state.Compose.TryGetValue(actor, out var learned);
                    int learnedCount = hasDict ? learned.Count : 0;
                    bool alreadyKnows = hasDict && learned.ContainsKey(command.ObjectId);
                    bool canLearn = !hasDict || alreadyKnows || learnedCount < 6;
                    members.Add(new MainMenu.NativeLearnComposeMember
                    {
                        Actor = member,
                        Name = actorName,
                        LearnedCount = learnedCount,
                        AlreadyKnows = alreadyKnows,
                        CanLearn = canLearn,
                        Select = canLearn
                            ? () =>
                            {
                                if (!_state.Compose.TryGetValue(actor, out var recipes))
                                    _state.Compose[actor] = recipes = new Dictionary<int, int>();
                                bool added = recipes.TryAdd(command.ObjectId, 0);
                                menu.CloseServiceMenu();
                                if (added)
                                {
                                    _actors.NotifySkillLearned(actorName, productName);
                                }
                            }
                        : null,
                    });
                }

                Action noneConfirm = members.All(member => !member.CanLearn) ? () => menu.CloseServiceMenu() : null;
                menu.NativeRenderLearnCompose(command.ObjectId, productName, members, noneConfirm);
            }

            menu.TryOpenServiceMenu(Choose, waitForScript: true, page: NativeMenuPage.Crafting);
#endif
        }

        public void Execute(UIShowSmeltingMenuCommand command)
        {
#if PAL3
            _smeltingTalkScript = Math.Max(0, command.SmeltingScriptId);
            OpenSmelting(waitForScript: true);
#endif
        }

#if PAL3
        private int _smeltingTalkScript;
        private bool _smeltingServiceActive;
        private int _smeltingSessionId;

        internal void OpenNativeSmeltingView() => OpenSmelting(waitForScript: false);

        private void OpenSmelting(bool waitForScript)
        {
            MainMenu menu = _menu();
            int sessionId = ++_smeltingSessionId;
            void Home()
            {
                if (!_smeltingServiceActive || _smeltingSessionId != sessionId)
                    return;
                Action talk = _smeltingTalkScript > 0 ? () => menu.TalkToServiceNpc((uint)_smeltingTalkScript) : null;
                menu.NativeRenderSmeltingHome(
                    () =>
                    {
                        if (!_smeltingServiceActive || _smeltingSessionId != sessionId)
                            return;
                        ShowCraftingView(filter: 0, selectedIndex: 0, feedback: null, isSmeltingEntry: true, talk: talk, back: Home);
                    },
                    talk,
                    () => menu.CloseServiceMenu());
            }

            if (menu.TryOpenServiceMenu(() =>
                {
                    _smeltingServiceActive = true;
                    Home();
                }, waitForScript, page: NativeMenuPage.Crafting, onClosed: () =>
                {
                    if (_smeltingSessionId == sessionId)
                        _smeltingServiceActive = false;
                }))
            {
                return;
            }

            if (_smeltingSessionId == sessionId)
                _smeltingServiceActive = false;
        }
#endif

        internal void ShowHome(Action back)
        {
#if PAL3
            var rows = new List<(string, Action)> { ("药品合成", () => ShowCrafting(0, () => ShowHome(back))) };
            if (_state.SwordPurifyingEnabled)
                rows.Add(("魔剑养成", () => ShowSword(() => ShowHome(back))));
            if (_state.SwordSkillEnabled)
                rows.Add(("御剑飞行", () => _menu().OpenSwordTravel()));
#elif PAL3A
            var rows = new List<(string, Action)>();
            if (CraftingUnlocked)
                rows.Add(("合成与制作", () => ShowCrafting(0, () => ShowHome(back))));
            rows.Add(("任务", () => ShowTasks(() => ShowHome(back))));
#endif
            if (_state.JusticeBookEnabled)
                rows.Add(("降妖谱", () => ShowCatalogue(0, () => ShowHome(back))));
            _menu().RenderServicePage("专属玩法", null, back, rows);
        }

#if PAL3A
        private void ShowTasks(Action back) => ShowTaskPage(back, null);

        private void ShowTaskPage(Action back, byte[] currentScene)
        {
            var manager = ServiceLocator.Instance.Get<Task.TaskManager>();
            var tasks = manager.GetMenuTasks();
            int index = manager.GetSelectedIndex(tasks);
            byte[] picture = tasks.Length == 0 ? null : manager.GetTaskPicture(tasks[index].Id);
            // A legacy save has no historical picture. Share one labelled preview while browsing.
            if (tasks.Length > 0 && picture == null)
                currentScene ??= State.SaveScreenshot.CaptureTaskPicture(UnityEngine.Camera.main);
            _menu().NativeRenderTasksView(
                tasks,
                index,
                next =>
                {
                    if ((uint)next < (uint)tasks.Length)
                        manager.SelectTask(tasks[next].Id);
                    ShowTaskPage(back, currentScene);
                },
                CraftingUnlocked ? () => ShowCrafting(0, () => ShowTasks(back)) : null,
                _state.JusticeBookEnabled ? () => ShowCatalogue(0, () => ShowTasks(back)) : null,
                back, manager.IsCompleted, picture ?? currentScene, picture == null);
        }
#endif

        private CombatActorInfo[] GetCatalogueEntries()
        {
            var progress = ServiceLocator.Instance.Get<Battle.BattleManager>().Progress;
            return CatalogueEntries(progress.RecordedMonsters, _resources.GetCombatActorInfos()).ToArray();
        }

        internal static IEnumerable<CombatActorInfo> CatalogueEntries(IEnumerable<int> ids, IDictionary<int, CombatActorInfo> actors)
        {
            foreach (int id in ids)
                if (actors.TryGetValue(id, out var actor) && actor.Type != CombatActorType.MainActor)
                    yield return actor;
        }

        private void ShowCatalogue(int page, Action back)
        {
            var allRecorded = GetCatalogueEntries();

            CombatActorType[] raceOrder =
            {
                CombatActorType.God,
                CombatActorType.Fairy,
                CombatActorType.Ghost,
                CombatActorType.Monster,
                CombatActorType.Human,
                CombatActorType.Demon,
            };

            int initialRace = 0;
            for (int i = 0; i < raceOrder.Length; i++)
            {
                if (allRecorded.Any(actor => actor.Type == raceOrder[i]))
                {
                    initialRace = i;
                    break;
                }
            }

            ShowCatalogueRace(initialRace, Math.Max(0, page), back);
        }

        private void ShowCatalogueRace(int raceIndex, int entryIndex, Action back, int pageDirection = 0)
        {
            var allRecorded = GetCatalogueEntries();

            CombatActorType[] raceOrder =
            {
                CombatActorType.God,
                CombatActorType.Fairy,
                CombatActorType.Ghost,
                CombatActorType.Monster,
                CombatActorType.Human,
                CombatActorType.Demon,
            };

            raceIndex = Math.Clamp(raceIndex, 0, raceOrder.Length - 1);
            int[] raceCounts = raceOrder
                .Select(race => allRecorded.Count(actor => actor.Type == race))
                .ToArray();

            var entries = allRecorded
                .Where(actor => actor.Type == raceOrder[raceIndex])
                .Select(actor => new MainMenu.NativeCatalogueEntry
                {
                    Actor = actor,
                    SkillNames = actor.SkillIds == null
                        ? Array.Empty<string>()
                        : actor.SkillIds
                            .Where(id => id != 0 && _skills.TryGetValue((int)id, out _))
                            .Select(id => _skills[(int)id].Name)
                            .Distinct()
                            .ToArray(),
                    LootSummary = FormatMonsterLoot(actor),
                })
                .ToArray();

            ShowEntry(Math.Clamp(entryIndex, 0, Math.Max(0, entries.Length - 1)), pageDirection);

            void TurnPage(int index, int direction)
            {
                int next = index + direction;
                if (next >= 0 && next < entries.Length)
                {
                    ShowEntry(next, direction);
                    return;
                }

                // Empty bookmarks have a page of their own in the original book.
                int race = raceIndex + direction;
                if (race < 0 || race >= raceCounts.Length)
                    return;

                int page = direction < 0 ? Math.Max(0, raceCounts[race] - 1) : 0;
                ShowCatalogueRace(race, page, back, direction);
            }

            void ShowEntry(int index, int direction)
            {
                _menu().NativeRenderCatalogueView(new MainMenu.NativeCatalogueViewModel
                {
                    SelectedRaceIndex = raceIndex,
                    SelectedEntryIndex = index,
                    PageDirection = direction,
                    RaceCounts = raceCounts,
                    Entries = entries,
                    SelectRace = nextRace => ShowCatalogueRace(nextRace, 0, back),
                    TurnPage = step => TurnPage(index, step),
                    Back = back,
                });
            }
        }

        private string FormatMonsterLoot(CombatActorInfo actor)
        {
            var parts = new List<string>();
            if (actor.NormalLoot != 0 && _items.TryGetValue((int)actor.NormalLoot, out GameItemInfo loot))
                parts.Add($"战利品：{loot.Name}");
            if (actor.StealableItemId != 0 && _items.TryGetValue((int)actor.StealableItemId, out GameItemInfo steal))
                parts.Add($"可偷：{steal.Name}");
            if (actor.CorpseId != 0 && _items.TryGetValue((int)actor.CorpseId, out GameItemInfo corpse))
                parts.Add($"尸块：{corpse.Name}");
            return string.Join(" · ", parts);
        }

        internal void ShowCrafting(int page, Action back) =>
            ShowCraftingView(filter: 0, selectedIndex: Math.Max(0, page), feedback: null, isSmeltingEntry: false, talk: null, back: back);

        internal CraftingRecipe[] GetRecipesForEntry(bool isSmeltingEntry)
        {
#if PAL3
            if (isSmeltingEntry)
            {
                if (_menu != null && !_smeltingServiceActive)
                    return Array.Empty<CraftingRecipe>();
                return CraftingRules.ReadRecipes(_items)
                    .OrderBy(recipe => recipe.Id)
                    .ToArray();
            }

            return _state.Compose
                .SelectMany(actor => actor.Value.Keys
                    .Select(product =>
                    {
                        CraftingRecipe recipe = CraftingRules.Medicine(product);
                        if (recipe == null)
                            return null;
                        recipe.Actor = actor.Key;
                        return recipe;
                    })
                    .Where(recipe => recipe != null))
                .OrderBy(recipe => recipe.Id)
                .ThenBy(recipe => recipe.Actor)
                .ToArray();
#elif PAL3A
            if (isSmeltingEntry)
                return Array.Empty<CraftingRecipe>();

            return CraftingRules.ReadRecipes(_items)
                .OrderBy(recipe => recipe.Id)
                .ThenBy(recipe => recipe.Actor)
                .ToArray();
#endif
        }

        internal bool IsRecipeAllowedForEntry(CraftingRecipe recipe, bool isSmeltingEntry)
        {
            if (recipe == null || recipe.Materials == null)
                return false;
#if PAL3
            if (isSmeltingEntry)
            {
                if (_menu != null && !_smeltingServiceActive)
                    return false;
                return recipe.Blueprint == 0 && recipe.Actor < 0 &&
                    _items.TryGetValue(recipe.Id, out GameItemInfo source) &&
                    source.Type == ItemType.Corpse &&
                    source.OreId != 0 &&
                    source.ProductId != 0 &&
                    checked((int)source.ProductId) == recipe.Product &&
                    recipe.Materials.Count == 2 &&
                    recipe.Materials.GetValueOrDefault(recipe.Id) == 1 &&
                    recipe.Materials.GetValueOrDefault(checked((int)source.OreId)) == 1;
            }

            return recipe.Blueprint == 0 && recipe.Actor >= 0 &&
                CraftingRules.Medicine(recipe.Product) is { } canonical &&
                recipe.Id == canonical.Id &&
                recipe.Materials.Count == canonical.Materials.Count &&
                canonical.Materials.All(pair => recipe.Materials.GetValueOrDefault(pair.Key) == pair.Value) &&
                _state.Compose.TryGetValue(recipe.Actor, out Dictionary<int, int> learned) &&
                learned.ContainsKey(recipe.Product);
#elif PAL3A
            return CraftingUnlocked && !isSmeltingEntry && recipe.Blueprint != 0 && recipe.Actor is >= 1 and <= 4;
#endif
        }

        internal bool TryCraftForEntry(CraftingRecipe recipe, bool isSmeltingEntry,
            Func<int> rollPercent, out bool succeeded, out string feedback)
        {
            succeeded = false;
            if (!CheckCraftingRequirements(recipe, isSmeltingEntry, out bool full))
            {
                feedback = full ? "该物品持有数量已达上限。" : isSmeltingEntry
                    ? "冶炼未完成：请核对材料和持有数量。"
                    : "制作未完成：请核对材料、队友和持有数量。";
                return false;
            }

#if PAL3
            bool medicine = recipe.Blueprint == 0 && recipe.Actor >= 0;
            int currentPractice = 0;
            if (medicine && (!_state.Compose.TryGetValue(recipe.Actor, out Dictionary<int, int> learned) ||
                !learned.TryGetValue(recipe.Product, out currentPractice)))
            {
                feedback = "制作未完成：请核对材料、队友和持有数量。";
                return false;
            }

            // MagicUI::ComboFinal increments the saved float before truncating it for the roll.
            float nextRate = medicine ? Math.Min(1f, _state.MedicineRate(recipe.Actor, recipe.Product) + 0.01f) : 1f;
            int currentChance = (int)(nextRate * 100f);
#elif PAL3A
            const int currentChance = 100;
#endif
            int roll = rollPercent != null ? rollPercent() : UnityEngine.Random.Range(0, 100);
            bool success = roll < currentChance;
            bool committed = CraftingRules.TryCraft(_inventory, recipe, success);
#if PAL3
            if (committed && medicine)
            {
                _state.Compose[recipe.Actor][recipe.Product] = Math.Min(100, currentPractice + 1);
                _state.SetMedicineRate(recipe.Actor, recipe.Product, nextRate);
            }
#elif PAL3A
            if (committed && recipe.Blueprint != 0)
            {
                _state.CraftedBlueprints.Add(recipe.Blueprint);
                if (_favor != null && _favor.GetAllActorFavorInfo().ContainsKey(recipe.Actor))
                    _favor.Execute(new FavorAddCommand(recipe.Actor, _composeFavor[recipe.Actor]));
            }
#endif
            succeeded = committed && success;
            feedback = committed
                ? success
                    ? isSmeltingEntry
                        ? $"冶炼成功：获得 {_items[recipe.Product].Name} × 1"
                        : $"制作成功：获得 {_items[recipe.Product].Name} × 1"
                    : "合成失败：材料已消耗，熟练度有所提升。"
                : isSmeltingEntry
                    ? "冶炼未完成：请核对材料和持有数量。"
                    : "制作未完成：请核对材料、队友和持有数量。";
            return committed;
        }

        private void ShowCraftingView(int filter, int selectedIndex, string feedback, bool isSmeltingEntry, Action talk, Action back)
        {
#if PAL3
            if (isSmeltingEntry && _menu != null && !_smeltingServiceActive)
                return;
#elif PAL3A
            if (!CraftingUnlocked)
            {
                back?.Invoke();
                return;
            }
#endif
            CraftingRecipe[] allRecipes = GetRecipesForEntry(isSmeltingEntry);

#if PAL3
            string[] filters = isSmeltingEntry
                ? new[] { "全部", "可冶炼" }
                : new[] { "全部", "可制药" };
            filter = Math.Clamp(filter, 0, filters.Length - 1);
            CraftingRecipe[] filtered = filter == 1
                ? allRecipes.Where(recipe => CanCraft(recipe, isSmeltingEntry)).ToArray()
                : allRecipes;
#elif PAL3A
            string[] filters = { "全部", "待赠送", "可制作", "未收集" };
            filter = Math.Clamp(filter, 0, filters.Length - 1);
            CraftingRecipe[] filtered = filter switch
            {
                1 => allRecipes.Where(recipe => !_state.KnownBlueprints.Contains(recipe.Blueprint) &&
                    _inventory.HaveItem(recipe.Blueprint)).ToArray(),
                2 => allRecipes.Where(recipe => CanCraft(recipe, isSmeltingEntry)).ToArray(),
                3 => allRecipes.Where(recipe => !_state.KnownBlueprints.Contains(recipe.Blueprint) &&
                    !_inventory.HaveItem(recipe.Blueprint)).ToArray(),
                _ => allRecipes,
            };
#endif

            var entries = new List<MainMenu.NativeCraftingEntry>(filtered.Length);
            for (int i = 0; i < filtered.Length; i++)
            {
                CraftingRecipe recipe = filtered[i];
                int entryIndex = i;
                bool medicine = recipe.Blueprint == 0 && recipe.Actor >= 0;
#if PAL3
                int chance = medicine ? (int)(_state.MedicineRate(recipe.Actor, recipe.Product) * 100f) : 100;
                bool needsLearning = false;
                bool alreadyCrafted = false;
                bool canLearn = false;
#elif PAL3A
                const int chance = 100;
                bool needsLearning = !_state.KnownBlueprints.Contains(recipe.Blueprint);
                bool alreadyCrafted = recipe.Actor < 3 && _state.CraftedBlueprints.Contains(recipe.Blueprint);
                bool missingBlueprint = needsLearning && !_inventory.HaveItem(recipe.Blueprint);
                bool canLearn = needsLearning && !missingBlueprint && _team.IsActorInTeam((PlayerActorId)recipe.Actor);
#endif
                bool canCraft = CheckCraftingRequirements(recipe, isSmeltingEntry, out bool full);
                var materials = recipe.Materials
                    .Select(item => (item.Key, _items[item.Key].Name, item.Value, _inventory.GetQuantity(item.Key)))
                    .ToArray();

                Action learnAction = null;
#if PAL3A
                if (needsLearning)
                {
                    learnAction = () =>
                    {
                        string nextFeedback = null;
                        if (CraftingUnlocked && !_state.KnownBlueprints.Contains(recipe.Blueprint) &&
                            _team.IsActorInTeam((PlayerActorId)recipe.Actor) &&
                            _inventory.HaveItem(recipe.Blueprint))
                        {
                            _state.KnownBlueprints.Add(recipe.Blueprint);
                            nextFeedback = $"已赠予{_items[recipe.Blueprint].Name}";
                            if (_favor != null && _favor.GetAllActorFavorInfo().ContainsKey(recipe.Actor))
                            {
                                _favor.Execute(new FavorAddCommand(recipe.Actor, _donateFavor[recipe.Actor]));
                                nextFeedback += $"，{_actors.GetName(recipe.Actor)}好感 +{_donateFavor[recipe.Actor]}";
                            }
                        }
                        else
                        {
                            nextFeedback = "无法赠送，请核对队友是否在队及物品数量。";
                        }

                        ShowCraftingView(filter, entryIndex, nextFeedback, isSmeltingEntry, talk, back);
                    };
                }
#endif

                Action craftAction = () =>
                {
#if PAL3
                    if (isSmeltingEntry && _menu != null && !_smeltingServiceActive)
                        return;
#endif
#if PAL3
                    if (!isSmeltingEntry && medicine)
                    {
                        _menu().PresentNativeMedicine(() =>
                        {
                            bool committed = TryCraftForEntry(recipe, false, null, out bool success, out string result);
                            return (committed, success, result);
                        }, () => ShowCraftingView(filter, entryIndex, null, false, talk, back));
                        return;
                    }
#endif
                    TryCraftForEntry(recipe, isSmeltingEntry, null, out bool succeeded, out string nextFeedback);
#if PAL3
                    if (isSmeltingEntry)
                    {
                        // The combined action starts smelting immediately. Play the operation cue once.
                        Pal3.Instance.Execute(new PlaySfxCommand(succeeded ? "wa026" : "wa004", 1));
                    }
#endif
#if PAL3A
                    if (succeeded && _favor != null && _favor.GetAllActorFavorInfo().ContainsKey(recipe.Actor))
                        nextFeedback += $"　{_actors.GetName(recipe.Actor)}好感 +{_composeFavor[recipe.Actor]}";
#endif
                    ShowCraftingView(filter, entryIndex, nextFeedback, isSmeltingEntry, talk, back);
                };

                entries.Add(new MainMenu.NativeCraftingEntry
                {
                    Key = recipe.Id,
                    ProductId = recipe.Product,
                    ProductName = _items[recipe.Product].Name,
                    ActorId = recipe.Actor,
                    ActorName = recipe.Actor >= 0 ? _actors.GetName(recipe.Actor) : string.Empty,
                    BlueprintId = recipe.Blueprint,
#if PAL3A
                    BlueprintName = _items[recipe.Blueprint].Name,
                    MissingBlueprint = missingBlueprint,
#endif
                    IsMedicine = medicine,
                    NeedsLearning = needsLearning,
                    AlreadyCrafted = alreadyCrafted,
                    CanLearn = canLearn,
                    CanCraft = canCraft,
                    ProductFull = full,
                    SuccessChance = chance,
                    RequiredFavor = recipe.Favor,
                    CurrentFavor = recipe.Actor >= 0 ? _favor.GetFavorByActor(recipe.Actor) : 0,
                    Materials = materials,
                    Learn = learnAction,
                    Craft = craftAction,
                });
            }

#if PAL3A
            if (entries.Count > 0)
            {
                var selected = entries[Math.Clamp(selectedIndex, 0, entries.Count - 1)];
                SetCraftingDialogue(selected);
            }
#endif
            _menu().NativeRenderCraftingView(new MainMenu.NativeCraftingViewModel
            {
                IsSmeltingEntry = isSmeltingEntry,
                FilterIndex = filter,
                Filters = filters,
                Entries = entries,
                SelectedIndex = selectedIndex,
                Feedback = feedback,
                SelectFilter = nextFilter => ShowCraftingView(nextFilter, 0, null, isSmeltingEntry, talk, back),
                SelectEntry = nextIdx => ShowCraftingView(filter, nextIdx, null, isSmeltingEntry, talk, back),
                Talk = talk,
                Back = back,
            });
        }

#if PAL3A
        private void SetCraftingDialogue(MainMenu.NativeCraftingEntry entry)
        {
            if (!_team.IsActorInTeam((PlayerActorId)entry.ActorId))
            {
                entry.Speech = $"{entry.ActorName}不在队中。";
                return;
            }

            string Line(string key) => _craftingLines.GetValueOrDefault((entry.ActorId, key), string.Empty);
            string state = entry.MissingBlueprint ? "NONE" :
                entry.NeedsLearning ? "HASKEY" :
                entry.AlreadyCrafted ? "COMPOSED" :
                entry.Materials.Any(m => m.Owned < m.Required) ? "NOSOURCE" :
                entry.CanCraft || entry.ProductFull ? "CANCOMPOSE" : "NOINTIMACY";
            entry.Portrait = Line(state + "_PIC");
            entry.Speech = entry.ProductFull
                ? $"{entry.ProductName}持有数量已达上限。"
                : FormatCraftingLine(Line(state), entry);
            entry.Accept = Dialogue.DialogueTextProcessor.GetSelectionDisplayText(Line(state + "_YES"));
            entry.Decline = Dialogue.DialogueTextProcessor.GetSelectionDisplayText(Line(state + "_NO"));
            entry.Chat = () => FormatCraftingLine(Line("LANG" + UnityEngine.Random.Range(1, 5)), entry);
        }

        private static string FormatCraftingLine(string line, MainMenu.NativeCraftingEntry entry) =>
            line.Replace(@"\k", entry.BlueprintName).Replace(@"\c", entry.ProductName)
                .Replace(@"\m", string.Join("、", entry.Materials.Select(m => m.Name)))
                .Replace(@"\n", "\n").Replace(@"\i", "").Replace(@"\r", "");
#endif

        internal bool CanCraft(CraftingRecipe recipe, bool isSmeltingEntry) =>
            CheckCraftingRequirements(recipe, isSmeltingEntry, out _);

        private bool CheckCraftingRequirements(CraftingRecipe recipe, bool isSmeltingEntry, out bool full)
        {
            full = false;
            if (!IsRecipeAllowedForEntry(recipe, isSmeltingEntry))
                return false;
#if PAL3
            full = !isSmeltingEntry && _inventory.GetGrantCapacity(recipe.Product) == 0;
#elif PAL3A
            if (!_state.KnownBlueprints.Contains(recipe.Blueprint) ||
                (recipe.Actor < 3 && _state.CraftedBlueprints.Contains(recipe.Blueprint)))
                return false;
#endif
            if (full || (recipe.Actor >= 0 && !_team.IsActorInTeam((PlayerActorId)recipe.Actor)) ||
                !CraftingRules.HasMaterials(_inventory, recipe) ||
                (recipe.Favor > 0 && (_favor == null || _favor.GetFavorByActor(recipe.Actor) < recipe.Favor)))
                return false;
#if PAL3A
            // Keep the maker's dialogue state until capacity is the only blocker.
            full = _inventory.GetGrantCapacity(recipe.Product) == 0 && !recipe.Materials.ContainsKey(recipe.Product);
#endif
            return !full;
        }
    }
}
