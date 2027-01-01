// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Engine.Services;
    using GameSystems.Special;
    using GameSystems.Team;
    using State;
    using UI.Party;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private PartyPage _party;

        internal UnityEngine.Object[] PreloadMenuAssets()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return null;

            try
            {
#if PAL3A
                PrepareTitleCollector();
#endif
                _partyResources.WarmPartyPortraits();
                return UI.Toolkit.MenuScreen.Preload(Expansion, PartyTabs().Select(tab => tab.Page.ToString()));
            }
            catch (System.Exception error)
            {
                Engine.Logging.EngineLogger.LogWarning($"Could not preload menu artwork: {error.Message}");
                return null;
            }
        }

        private void CloseParty()
        {
            if (_party == null)
                return;
            _party.Close();
            _party = null;
            _menuArt?.ReleasePageThumbnails();
        }

        private PartyMenu BeginSpecialPage(System.Action back)
        {
            PartyMenu menu;
            if (HasToolbarSession)
            {
                var team = _teamManager.GetActorsInMenuOrder();
                menu = BeginPartyPage(team, (PlayerActorId)_selectedActor);
            }
            else
            {
                BeginPage();
                menu = ItemMenu();
            }
            menu.Back = back;
            return menu;
        }

#if PAL3
        internal void ShowSwordMenu(System.Func<SwordMenu> read, System.Action back)
        {
            var menu = BeginSpecialPage(back);
            _party = SwordScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, read, MenuAssets.ItemThumbnails);
        }
#elif PAL3A
        internal void ShowTaskJournal(TaskJournal journal, System.Action back)
        {
            var menu = BeginSpecialPage(back);
            _party = TaskScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, journal);
        }
#endif

        internal void ShowCollection(CollectionMenu collection, System.Action back)
        {
            var menu = BeginSpecialPage(back);
            foreach (var entry in collection.Thefts)
            {
                if (_inventory.TryGetItemInfo(entry.ItemId, out var item) && ItemDetails.ResolveEquipmentSlot(item.Type).HasValue)
                    entry.Description = ItemDetails.EquipmentDescription(item, menu.Traditional);
            }
            // Recipes include former party members. Use the party portraits even when they are away.
            collection.ComboMember = combatId =>
            {
                var actor = ActorConstants.MainActorCombatActorIdMap.First(pair => pair.Value == combatId).Key;
                return new PartyMember { Name = _progress.GetName((int)actor), Artwork = PortraitIndex(actor), Portrait = PartyPortrait(actor) };
            };
            collection.Models = MenuAssets.ItemThumbnails;
            collection.ModelPath = entry =>
            {
                if (entry.ItemId == 0)
                    return (MonsterModelPath(entry.Actor), null);
                return TryItemModel(entry.ItemId, out string model, out string skin) ? (model, skin) : default;
            };
            _party = CatalogueScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu, collection);
        }

        internal void ShowPartyStatus(int actor = 0)
        {
#if PAL3A
            bool activating = _party is not UI.Party.PartyScreen;
#endif
            _progress.RecalculatePartyAttributes();
#if PAL3A
            if (activating && HasToolbarSession && !_isInInitView)
                EvaluateTitles();
#endif
            IReadOnlyList<PlayerActorId> team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId focused = ResolvePartyActor(actor, team);
            _selectedActor = (int)focused;

            if (team.Count == 0)
            {
                ShowSystem();
                return;
            }

            var menu = BeginPartyPage(team, focused);
#if PAL3
            if (HasToolbarSession && ServiceLocator.Instance.Get<CraftingManager>().SwordSkillEnabled)
#elif PAL3A
            if (HasToolbarSession && ServiceLocator.Instance.Get<GameSystems.WorldMap.WorldMapManager>().CanShowFlightShortcut)
#endif
                menu.TryFly = TryOpenSwordTravel;
            _party = PartyScreen.Create(_menuHost, _inputManager, _gameSettings.InputPrompts,
                CanUseMenu, menu);
        }

        private PlayerActorId ResolvePartyActor(int actor, IReadOnlyList<PlayerActorId> team)
        {
            if (team.Count == 0)
            {
                return 0;
            }

            foreach (PlayerActorId member in team)
            {
                if ((int)member == actor)
                {
                    return member;
                }
            }

            if (actor >= 0 && actor < team.Count)
            {
                return team[actor];
            }

            return team[0];
        }

        private void ClosePartyPage()
        {
            UiSound.Play(UiCue.Back);
            if (IsServiceMenuOpen)
            {
                CloseServiceMenu();
            }
            else
            {
                ReturnToGameplay();
            }
        }

        private static string GetPoisonLabel(ActorCombatStateType? poison)
        {
            return poison switch
            {
                ActorCombatStateType.PoisonWind => "风毒",
                ActorCombatStateType.PoisonThunder => "雷毒",
                ActorCombatStateType.PoisonWater => "水毒",
                ActorCombatStateType.PoisonFire => "火毒",
                ActorCombatStateType.PoisonEarth => "土毒",
                _ => string.Empty,
            };
        }

        private PartyMenu BeginPartyPage(IReadOnlyList<PlayerActorId> team, PlayerActorId focused)
        {
            // The world stays paused between party tabs. Transfer the snapshot before closing its owner.
            var backdrop = _party?.TakeBackdrop() ?? _saves?.TakeBackdrop();
            BeginPage();
            var menu = ItemMenu();
            BindPartyTabs(menu);
            menu.Backdrop = backdrop;
            menu.Money = _inventory.GetTotalMoney();
            menu.PlayTime = PlayTimeTracker.Format(_saveManager.PlayTimeSeconds);
            menu.FieldStatus = PartyFieldStatus();
            menu.Members = team.Select(PartyCard).ToArray();
            menu.Selected = team.ToList().IndexOf(focused);
            menu.Back = ClosePartyPage;
            menu.Medicines = PartyMedicines;
            menu.Select = index =>
            {
                menu.Selected = index;
                _selectedActor = (int)team[index];
            };
            menu.Use = (item, index) =>
            {
                bool used = _progress.TryUseFieldItem(item, index.HasValue ? team[index.Value] : null);
                PlayUiFeedbackSfx(used ? SfxOk : SfxError);
                if (used)
                {
                    if (index.HasValue)
                        menu.Select(index.Value);
                    // Field item use recalculates and clamps the entire party's vitals.
                    menu.Members = team.Select(PartyCard).ToArray();
                    menu.FieldStatus = PartyFieldStatus();
                }
                return used;
            };
            return menu;
        }

        private void BindPartyTabs(PartyMenu menu)
        {
            var tabs = PartyTabs();
            menu.Tabs = tabs;
            menu.StepTab = (current, delta) => StepPartyTab(tabs, current, delta);
            menu.Navigate = Navigate;
        }

        internal PartyMenu ItemMenu() => new()
        {
            Rose = Expansion,
            Traditional = UseTraditionalChinese,
            ClearThumbnails = () => _menuArt?.ReleasePageThumbnails(),
            ResumeThumbnails = () => _menuArt?.ResumeSuspendedThumbnails(),
            Inspect = id => TryItemModel(id, out string model, out string skin)
                ? MenuAssets.ItemThumbnails.OpenModel(model, skin) : null,
            Thumbnail = ItemThumbnail
        };

        internal Texture PartyPortrait(PlayerActorId actor)
        {
            string name = ActorConstants.MainActorNameMap[actor];
            return _partyResources.GetActorAvatarTexture(name, name + "a")?.NativeObject as Texture;
        }

        private PartyMember PartyCard(PlayerActorId actor)
        {
            int id = (int)actor;
            int level = _progress.GetLevel(id);
            int xp = _progress.GetExperience(id);
            int next = level < 99 ? _progress.MinimumExperience(level + 1) : 0;
            int start = _progress.MinimumExperience(level);
            int[] current = _progress.GetCurrentAttributes(id);
            // Element order follows the five points on the original status wheel.
#if PAL3
            int spirit = actor switch
            {
                PlayerActorId.JingTian => 3,
                PlayerActorId.XueJian => 4,
                PlayerActorId.LongKui => 2,
                PlayerActorId.ZiXuan => 0,
                _ => 1
            };
#elif PAL3A
            int spirit = actor switch
            {
                PlayerActorId.NanGongHuang => 1,
                PlayerActorId.WenHui => 0,
                PlayerActorId.WangPengXu => 3,
                PlayerActorId.XingXuan => 4,
                _ => 2
            };
#endif
            return new PartyMember
            {
                Name = _progress.GetName(id),
                Portrait = PartyPortrait(actor),
                Artwork = PortraitIndex(actor),
                Spirit = spirit,
                Level = level,
                Remaining = next == 0 ? -1 : Mathf.Max(0, next - xp),
                Experience = next > start ? Mathf.InverseLerp(start, next, xp) : 1,
                Current = current,
                Maximum = _progress.GetMaximumAttributes(id),
                Condition = current[0] <= 0 ? T("阵亡", "陣亡") : GetPoisonLabel(_progress.GetRolePoison(id)).Replace("风", T("风", "風"))
            };
        }

        private string PartyFieldStatus()
        {
            var effects = new List<string>();
#if PAL3
            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.RevealEnemyCount))
                effects.Add("探查");
#elif PAL3A
            int index = ServiceLocator.Instance.Get<TitleAchievementManager>().LatestTitleIndex;
            int id = TitleAchievementRules.ItemForTitle(index);
            if (id != 0 && _inventory.TryGetItemInfo(id, out var title))
                effects.Add(title.Name);
#endif
            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.ExperienceBoost))
                effects.Add(T("经验提升", "經驗提升"));
            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.RepelDetection))
                effects.Add(T("驱魔", "驅魔"));
            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.Evade))
                effects.Add(T("避敌", "避敵"));
            if (_progress.HasFieldEffect(PlayerProgressManager.FieldEffects.LureMoreMonsters))
                effects.Add(T("引敌", "引敵"));
            return string.Join(" · ", effects);
        }

        private List<Remedy> PartyMedicines()
        {
            var medicines = new List<Remedy>();
            foreach (var pair in _inventory.GetItemsInBagOrder())
            {
                if (pair.Value <= 0 || !_progress.TryPreviewMedicine(pair.Key, (PlayerActorId)_selectedActor, out var item, out var after))
                    continue;

                var effects = new List<string>();
                if (item.AttributeImpacts != null)
                {
                    foreach (var (attribute, impact) in item.AttributeImpacts)
                    {
                        if (attribute is >= ActorAttributeType.Hp and <= ActorAttributeType.Mp &&
                            ItemDetails.FormatImpact(T("精气神", "精氣神")[(int)attribute] + " ", impact, UseTraditionalChinese) is { } label)
                            effects.Add(label);
                    }
                }
                medicines.Add(new Remedy
                {
                    Id = pair.Key,
                    Quantity = pair.Value,
                    Name = item.Name,
                    Effect = effects.Count == 0 ? "解毒" : string.Join("  ", effects),
                    After = after
                });
            }
            return medicines;
        }

        private (Texture Image, double RetryAt) ItemThumbnail(int id)
        {
            if (!TryItemModel(id, out string model, out string skin))
                return default;
            var cache = MenuAssets.ItemThumbnails;
            var entry = cache.Get(model, skin);
            if (entry.Texture != null)
                cache.KeepBound(entry.Texture);
            return entry;
        }
    }
}
