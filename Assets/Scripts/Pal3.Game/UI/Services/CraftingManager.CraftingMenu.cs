// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
#if PAL3
    using Core.Command.SceCommands;
#elif PAL3A
    using Core.Contract.Enums;
#endif
    using UI;
    using UI.Services;

    internal sealed partial class CraftingManager
    {
#if PAL3
        private void ShowLearnCompose(int product)
        {
            MainMenu menu = _menu();
            string productName = _items[product].Name;
            void Choose()
            {
                var members = new List<LearnComposeMember>();
                foreach (var member in _team.GetActorsInMenuOrder())
                {
                    int actor = (int)member;
                    string actorName = _actors.GetName(actor);
                    bool canLearn = CanLearnMedicine(actor, product, out int learnedCount, out bool alreadyKnows);
                    members.Add(new LearnComposeMember
                    {
                        Actor = member,
                        Name = actorName,
                        LearnedCount = learnedCount,
                        AlreadyKnows = alreadyKnows,
                        CanLearn = canLearn,
                        Select = canLearn
                            ? () =>
                            {
                                bool added = LearnMedicine(actor, product);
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
                menu.ShowLearnCompose(product, productName, members, noneConfirm);
            }

            menu.TryOpenServiceMenu(Choose, waitForScript: true, page: MenuSection.Crafting);
        }

        internal void OpenSmeltingView() => OpenSmelting(waitForScript: false);

        private void OpenSmelting(bool waitForScript)
        {
            MainMenu menu = _menu();
            int sessionId = ++_smeltingSessionId;
            void Home()
            {
                if (!_smeltingServiceActive || _smeltingSessionId != sessionId)
                    return;
                Action talk = _smeltingTalkScript > 0 ? () => menu.TalkToServiceNpc((uint)_smeltingTalkScript) : null;
                menu.ShowSmeltingHome(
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
                }, waitForScript, page: MenuSection.Crafting, onClosed: () =>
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

        internal void ShowCrafting(int page, Action back) =>
            ShowCraftingView(filter: 0, selectedIndex: Math.Max(0, page), feedback: null, isSmeltingEntry: false, talk: null, back: back);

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
            MainMenu menu = _menu();
            CraftingRecipe[] allRecipes = GetRecipesForEntry(isSmeltingEntry);

#if PAL3
            string[] filters = isSmeltingEntry
                ? new[] { "全部", menu.T("可冶炼", "可冶煉") }
                : new[] { "全部", menu.T("可制药", "可製藥") };
            filter = Math.Clamp(filter, 0, filters.Length - 1);
            CraftingRecipe[] filtered = filter == 1
                ? allRecipes.Where(recipe => CanCraft(recipe, isSmeltingEntry)).ToArray()
                : allRecipes;
#elif PAL3A
            string[] filters = { "全部", menu.T("待赠送", "待贈送"), menu.T("可制作", "可製作"), "未收集" };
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

            var entries = new List<CraftingEntry>(filtered.Length);
            for (int i = 0; i < filtered.Length; i++)
            {
                CraftingRecipe recipe = filtered[i];
                int entryIndex = i;
                bool medicine = recipe.Blueprint == 0 && recipe.Actor >= 0;
#if PAL3
                int chance = medicine ? (int)(NextMedicineRate(recipe) * 100f) : 100;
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
                        string nextFeedback = TryDonateBlueprint(recipe)
                            ? menu.T("已赠予", "已贈予") + _items[recipe.Blueprint].Name
                            : menu.T("无法赠送，请核对队友是否在队及物品数量。", "無法贈送，請核對隊友是否在隊及物品數量。");
                        ShowCraftingView(filter, entryIndex, nextFeedback, isSmeltingEntry, talk, back);
                    };
                }
#endif

                Action craftAction = () =>
                {
#if PAL3
                    if (isSmeltingEntry && _menu != null && !_smeltingServiceActive)
                        return;
                    if (!isSmeltingEntry && medicine)
                    {
                        menu.PresentMedicine(() =>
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
                        MainMenu.PlayUiFeedbackSfx(succeeded ? "wa026" : "wa004");
                    }
#endif
                    ShowCraftingView(filter, entryIndex, nextFeedback, isSmeltingEntry, talk, back);
                };

                entries.Add(new CraftingEntry
                {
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
                    CurrentFavor = recipe.Actor >= 0 ? _favor?.GetFavorByActor(recipe.Actor) ?? 0 : 0,
                    Materials = materials,
                    Learn = learnAction,
                    Craft = craftAction,
                });
            }

            var model = new CraftingViewModel
            {
                IsSmeltingEntry = isSmeltingEntry,
                FilterIndex = filter,
                Filters = filters,
                Entries = entries,
                SelectFilter = nextFilter => ShowCraftingView(nextFilter, 0, null, isSmeltingEntry, talk, back),
                Talk = talk,
                Back = back,
            };
            model.SelectEntry = index => ShowSelection(index, null);
            ShowSelection(selectedIndex, feedback);

            // Only a filter change or a transaction invalidates the recipe list.
            void ShowSelection(int index, string message)
            {
                model.SelectedIndex = index;
                model.Feedback = message;
#if PAL3A
                if (entries.Count > 0)
                    SetCraftingDialogue(menu, entries[Math.Clamp(index, 0, entries.Count - 1)]);
#endif
                menu.ShowCraftingView(model);
            }
        }

#if PAL3A
        private void SetCraftingDialogue(MainMenu menu, CraftingEntry entry)
        {
            if (!_team.IsActorInTeam((PlayerActorId)entry.ActorId))
            {
                entry.Speech = entry.ActorName + menu.T("不在队中。", "不在隊中。");
                return;
            }

            string Line(string key) => _craftingLines.GetValueOrDefault((entry.ActorId, key), string.Empty);
            string state = entry.MissingBlueprint ? "NONE" :
                entry.NeedsLearning ? "HASKEY" :
                entry.AlreadyCrafted ? "COMPOSED" :
                entry.MissingMaterials ? "NOSOURCE" :
                entry.CanCraft || entry.ProductFull ? "CANCOMPOSE" : "NOINTIMACY";
            entry.Portrait = Line(state + "_PIC");
            entry.Speech = entry.ProductFull
                ? entry.ProductName + menu.T("持有数量已达上限。", "持有數量已達上限。")
                : FormatCraftingLine(Line(state), entry);
            entry.Accept = Dialogue.DialogueTextProcessor.GetSelectionDisplayText(Line(state + "_YES"));
            entry.Decline = Dialogue.DialogueTextProcessor.GetSelectionDisplayText(Line(state + "_NO"));
            entry.Chat = () => FormatCraftingLine(Line("LANG" + UnityEngine.Random.Range(1, 5)), entry);
        }

        private static string FormatCraftingLine(string line, CraftingEntry entry) =>
            line.Replace(@"\k", entry.BlueprintName).Replace(@"\c", entry.ProductName)
                .Replace(@"\m", string.Join("、", entry.Materials.Select(m => m.Name)))
                .Replace(@"\n", "\n").Replace(@"\i", "").Replace(@"\r", "");
#endif
    }
}
