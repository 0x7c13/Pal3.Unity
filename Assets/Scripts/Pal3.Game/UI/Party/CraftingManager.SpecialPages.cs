// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Engine.Services;
    using UI;
    using UI.Party;

    internal sealed partial class CraftingManager
    {
        internal void ShowSpecialMenu(MenuSection page, Action back)
        {
            switch (page)
            {
#if PAL3
                case MenuSection.Sword:
                    if (_state.SwordPurifyingEnabled)
                        ShowSword(back);
                    else
                        back?.Invoke();
                    break;
#endif
                case MenuSection.Catalogue:
                    ShowCatalogue(back);
                    break;
#if PAL3A
                case MenuSection.Tasks:
                    ShowTasks(back);
                    break;
#endif
                case MenuSection.Crafting:
                    ShowCrafting(0, back);
                    break;
                default:
                    back?.Invoke();
                    break;
            }
        }

#if PAL3A
        private void ShowTasks(Action back)
        {
            var menu = _menu();
            var manager = ServiceLocator.Instance.Get<Task.TaskManager>();
            var tasks = manager.GetMenuTasks();
            var journal = new TaskJournal
            {
                Entries = tasks,
                Selected = manager.GetSelectedIndex(tasks),
                Select = manager.SelectTask,
                Picture = manager.GetTaskPicture,
                Completed = manager.IsCompleted
            };
            void Open() => menu.ShowTaskJournal(journal, back);

            if (menu.HasToolbarSession)
                journal.Collection = () => ShowCatalogue(Open);
            Open();
        }
#endif

        // Script frame 17 grants a single reading without changing the player's unlock flag.
        internal void OpenJusticeBook()
        {
            var menu = _menu();
            menu.TryOpenServiceMenu(() => menu.ShowCollection(BuildCollection(JusticeBookAccess.Direct), () => menu.CloseServiceMenu()),
                waitForScript: false, page: MenuSection.Catalogue);
        }

        private static readonly CombatActorType[] CatalogueRaces =
        {
            CombatActorType.God, CombatActorType.Fairy, CombatActorType.Ghost,
            CombatActorType.Monster, CombatActorType.Human, CombatActorType.Demon,
        };

        private string[] MonsterSkills(CombatActorInfo actor) => actor.SkillIds == null
            ? Array.Empty<string>()
            : actor.SkillIds.Where(id => id != 0 && _skills.ContainsKey((int)id))
                .Select(id => _skills[(int)id].Name).Distinct().ToArray();

        private CollectionMenu BuildCollection(JusticeBookAccess access)
        {
            var progress = ServiceLocator.Instance.Get<Battle.BattleManager>().Progress;
            var actors = _resources.GetCombatActorInfos();
            var roster = CatalogueEntries(progress.RecordedMonsters, actors)
                .Concat(actors.Values.Where(a => a.Type != CombatActorType.MainActor && InCatalogue((int)a.Id) &&
                    !progress.IsMonsterRecorded((int)a.Id)).OrderBy(a => a.Id)).ToArray();

            string ItemName(uint id) => _items.TryGetValue((int)id, out var item) ? item.Name : null;
            CatalogueEntry Monster(CombatActorInfo actor)
            {
                bool collected = progress.IsMonsterRecorded((int)actor.Id);
                return new CatalogueEntry
                {
                    Actor = actor,
                    Name = actor.Name,
                    Description = actor.Description,
                    Collected = collected,
                    Race = Array.IndexOf(CatalogueRaces, actor.Type),
                    Skills = collected ? string.Join("  ", MonsterSkills(actor)) : string.Empty,
                    Loot = ItemName(actor.NormalLoot),
                    Corpse = ItemName(actor.CorpseId),
                    HasCorpse = progress.HasCollectedCorpse((int)actor.CorpseId),
                    Steal = actor.StealableItemCount > 0 ? ItemName(actor.StealableItemId) : null,
                    HasStolen = progress.HasStolenFrom((int)actor.Id)
                };
            }

            CatalogueEntry[] Items(bool corpse)
            {
                // A single item can have multiple steal sources. Count it only once.
                return roster.Where(a => corpse || a.StealableItemCount > 0)
                    .GroupBy(a => (int)(corpse ? a.CorpseId : a.StealableItemId))
                    .Where(g => g.Key > 0 && _items.ContainsKey(g.Key)).OrderBy(g => g.Key)
                    .Select(g =>
                    {
                        var item = _items[g.Key];
                        var actor = g.First();
                        bool Acquired(CombatActorInfo source) => corpse ? progress.HasCollectedCorpse(g.Key)
                            : progress.HasStolenFrom((int)source.Id);
                        return new CatalogueEntry
                        {
                            ItemId = g.Key,
                            Name = item.Name,
                            Description = item.Description,
                            Actor = actor,
                            Collected = g.Any(Acquired),
                            Sources = g.Select(a => (a.Name, Acquired(a), progress.IsMonsterRecorded((int)a.Id))).ToArray(),
                            Skills = corpse && _skills.TryGetValue((int)actor.CorpseSkillId, out var skill) ? skill.Name : null
                        };
                    }).ToArray();
            }

            var races = access == JusticeBookAccess.Locked ? Array.Empty<CatalogueEntry[]>() :
                CatalogueRaces.Select(race => roster.Where(a => a.Type == race).Select(Monster).ToArray()).ToArray();
            var corpses = access == JusticeBookAccess.Direct ? Array.Empty<CatalogueEntry>() : Items(true);
            var thefts = access == JusticeBookAccess.Direct ? Array.Empty<CatalogueEntry>() : Items(false);
            var updates = new[] { progress.MonsterUpdates, progress.CorpseUpdates, progress.TheftUpdates };

            void Bind(int hall, IEnumerable<CatalogueEntry> entries)
            {
                var notices = updates[hall];
                foreach (var entry in entries.Where(e => e.Collected))
                {
                    entry.UnreadOrder = notices.Unread.IndexOf(entry.Id);
                    entry.Pending = entry.UnreadOrder >= notices.Presented;
                }
            }

            Bind(0, races.SelectMany(r => r));
            Bind(1, corpses);
            Bind(2, thefts);
#if PAL3
            uint performed = progress.CombinedAttackFlags;
#elif PAL3A
            uint performed = ServiceLocator.Instance.Get<TitleAchievementManager>().Capture().CombinedAttackFlags;
#endif
            return new CollectionMenu
            {
                BookAccess = access,
                Races = races,
                Corpses = corpses,
                Thefts = thefts,
                Combos = access == JusticeBookAccess.Direct ? Array.Empty<CatalogueCombo>() :
                    _resources.GetComboSkillInfos().Values.OrderBy(skill => skill.Id).Select(skill => new CatalogueCombo
                    {
                        Skill = skill,
                        Members = skill.MainActorRequirements.Where(id => id != 0).Select(id => actors[(int)id].Name).ToArray(),
                        Trigger = skill.SkillId == 0 ? null : _skills[(int)skill.SkillId].Name,
                        Performed = skill.Id is >= 501 and <= 510 && (performed & (1u << ((int)skill.Id - 501))) != 0
                    }).ToArray(),
                MarkPresented = hall => updates[hall].Presented = updates[hall].Unread.Count,
                MarkViewed = (hall, id) => updates[hall].View(id)
            };
        }

        private void ShowCatalogue(Action back) =>
            _menu().ShowCollection(BuildCollection(JusticeBookEnabled ? JusticeBookAccess.Unlocked : JusticeBookAccess.Locked), back);
    }
}
