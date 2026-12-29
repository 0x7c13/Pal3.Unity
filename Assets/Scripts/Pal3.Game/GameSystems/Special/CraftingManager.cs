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
    using Engine.Services;
    using Favor;
    using Inventory;
    using Team;
    using UI;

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

        internal IReadOnlyCollection<int> CraftedBlueprints => _state.CraftedBlueprints;

        // Native seed entries are filled in gift order, regardless of seed id.
        internal int ReceivedFlowerSeedCount => _state.KnownBlueprints.Count(id => id is >= 6311 and <= 6320);
#endif

        internal SpecialGameplayState Capture() => _state.Copy();

        internal void Restore(SpecialGameplayState state)
        {
#if PAL3
            _menu?.Invoke()?.CancelMedicineForStateChange();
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

        // Story commands and saves only touch the per-game flag, even while access is forced.
        internal bool JusticeBookEnabled => _state.JusticeBookEnabled || ServiceLocator.Instance.Get<Settings.GameSettings>().AlwaysEnableJusticeBook;

#if PAL3
        internal bool SwordPurifyingEnabled => _state.SwordPurifyingEnabled;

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
            ShowLearnCompose(command.ObjectId);
#endif
        }

#if PAL3
        private bool CanLearnMedicine(int actor, int product, out int learnedCount, out bool alreadyKnows)
        {
            _state.Compose.TryGetValue(actor, out var learned);
            learnedCount = learned?.Count ?? 0;
            alreadyKnows = learned?.ContainsKey(product) == true;
            return alreadyKnows || learnedCount < 6;
        }

        private bool LearnMedicine(int actor, int product)
        {
            if (!_state.Compose.TryGetValue(actor, out var recipes))
                _state.Compose[actor] = recipes = new Dictionary<int, int>();
            return recipes.TryAdd(product, 0);
        }
#elif PAL3A
        private bool TryDonateBlueprint(CraftingRecipe recipe)
        {
            if (!CraftingUnlocked || _state.KnownBlueprints.Contains(recipe.Blueprint) ||
                !_team.IsActorInTeam((PlayerActorId)recipe.Actor) || !_inventory.HaveItem(recipe.Blueprint))
                return false;

            _state.KnownBlueprints.Add(recipe.Blueprint);
            if (_favor != null && _favor.GetAllActorFavorInfo().ContainsKey(recipe.Actor))
                _favor.Execute(new FavorAddCommand(recipe.Actor, _donateFavor[recipe.Actor]));
            return true;
        }
#endif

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
#endif

        internal static IEnumerable<CombatActorInfo> CatalogueEntries(IEnumerable<int> ids, IDictionary<int, CombatActorInfo> actors)
        {
            foreach (int id in ids)
                if (actors.TryGetValue(id, out var actor) && actor.Type != CombatActorType.MainActor)
                    yield return actor;
        }

        // Count final battle slots reachable via scenes, scripts and reinforcements.
        // Keep extra entries already recorded in imported or modded saves.
        private static bool InCatalogue(int id)
        {
#if PAL3
            // Unused rows and the first form of Chong Lou (replaced in place by 739).
            return id != 703 && id != 738 && (id < 7415 || id > 7424);
#elif PAL3A
            // The four minigame ghosts do not participate in battles.
            return id < 7814 || id > 7817;
#endif
        }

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

#if PAL3
        private float NextMedicineRate(CraftingRecipe recipe) =>
            Math.Min(1f, _state.MedicineRate(recipe.Actor, recipe.Product) + 0.01f);
#endif

        internal bool TryCraftForEntry(CraftingRecipe recipe, bool isSmeltingEntry,
            Func<int> rollPercent, out bool succeeded, out string feedback)
        {
            var menu = _menu?.Invoke();
            string T(string zh, string tw) => menu?.T(zh, tw) ?? zh;

            succeeded = false;
            feedback = isSmeltingEntry
                ? T("冶炼未完成：请核对材料和持有数量。", "冶煉未完成：請核對材料和持有數量。")
                : T("制作未完成：请核对材料、队友和持有数量。", "製作未完成：請核對材料、隊友和持有數量。");
            if (!CheckCraftingRequirements(recipe, isSmeltingEntry, out bool full))
            {
                if (full)
                    feedback = T("该物品持有数量已达上限。", "該物品持有數量已達上限。");
                return false;
            }

#if PAL3
            bool medicine = recipe.Blueprint == 0 && recipe.Actor >= 0;
            int currentPractice = 0;
            if (medicine && (!_state.Compose.TryGetValue(recipe.Actor, out Dictionary<int, int> learned) ||
                !learned.TryGetValue(recipe.Product, out currentPractice)))
            {
                return false;
            }

            // MagicUI::ComboFinal increments the saved float before truncating it for the roll.
            float nextRate = medicine ? NextMedicineRate(recipe) : 1f;
            int currentChance = (int)(nextRate * 100f);
#elif PAL3A
            const int currentChance = 100;
#endif
            int roll = rollPercent != null ? rollPercent() : UnityEngine.Random.Range(0, 100);
            bool success = roll < currentChance;
            if (!CraftingRules.TryCraft(_inventory, recipe, success))
                return false;

#if PAL3
            if (medicine)
            {
                _state.Compose[recipe.Actor][recipe.Product] = Math.Min(100, currentPractice + 1);
                _state.SetMedicineRate(recipe.Actor, recipe.Product, nextRate);
            }
#elif PAL3A
            if (recipe.Blueprint != 0)
            {
                _state.CraftedBlueprints.Add(recipe.Blueprint);
                if (_favor != null && _favor.GetAllActorFavorInfo().ContainsKey(recipe.Actor))
                    _favor.Execute(new FavorAddCommand(recipe.Actor, _composeFavor[recipe.Actor]));
            }
#endif

            succeeded = success;
            string prefix = isSmeltingEntry ? T("冶炼成功：获得", "冶煉成功：獲得") : T("制作成功：获得", "製作成功：獲得");
            feedback = success
                ? $"{prefix} {_items[recipe.Product].Name} × 1"
                : T("合成失败：材料已消耗，熟练度有所提升。", "合成失敗：材料已消耗，熟練度有所提升。");
            return true;
        }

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
