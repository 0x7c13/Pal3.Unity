// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Linq;
    using System.IO;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using Core.Contract.Constants;
    using Core.Utilities;
    using Data;
    using Engine.Services;
    using Engine.Utilities;
    using GamePlay;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;
#if PAL3A
#endif
    using State;
    using UnityEngine;
    using UnityEngine.UI;
    using TMPro;

    public sealed partial class MainMenu
    {
        private const int ProgressPageSize = 5;
        private const int NavigationBeeItemId = 6401;
        private const int EarthOrbItemId = 6427;
#if PAL3
        private const int SeekingMouseItemId = 6407;
        private const uint EarthOrbScriptId = 2101;
#else
        private const uint EarthOrbScriptId = 1601;
#endif

        private readonly PlayerProgressManager _progress;
        private readonly InventoryManager _inventory;
        private readonly GameResourceProvider _partyResources;

        private static readonly string[] EquipmentLabels = { "武器", "头部", "衣服", "鞋子", "饰品一", "饰品二" };
        private static readonly string[] FormationLabels = { "水", "火", "风", "雷", "土", "中" };

        private void BeginProgressPage(Action back, string title = null)
        {
            DestroyAllMenuItems();
            _pageBack = back;
            SetupMenuLayout(isVertical: true);
            _contentGridLayoutGroup.cellSize = UnityEngineUtility.IsHandheldDevice()
                ? new Vector2(680, 84)
                : new Vector2(580, 64);
            _contentGridLayoutGroup.spacing = new Vector2(10, 9);
            _contentTransform.anchoredPosition = Vector2.zero;
            if (!string.IsNullOrEmpty(title))
                CreateMenuButton(title, null);
            CreateMenuButton("返回", _ => () => back());
        }

        private void EndProgressPage(bool focusBack = false, Button preferredFocus = null)
        {
            SetupButtonNavigations(isUpAndDown: true);
            Button[] buttons = _menuItems.Select(item => item.GetComponent<Button>())
                .Where(button => button.interactable).ToArray();
            Button focus = preferredFocus ?? (focusBack ? null : buttons.Skip(1).FirstOrDefault()) ?? buttons.FirstOrDefault();
            _eventSystem.firstSelectedGameObject = focus?.gameObject;
            _eventSystem.SetSelectedGameObject(focus?.gameObject);

            UpdateRectTransformWidthAndHeight(_backgroundTransform,
                _contentGridLayoutGroup.cellSize.x,
                (_contentGridLayoutGroup.cellSize.y + _contentGridLayoutGroup.spacing.y) * _menuItems.Count
                - _contentGridLayoutGroup.spacing.y);
        }

        private void ShowPartyMenu()
        {
            BeginProgressPage(SetupMainMenu, "队伍");
            CreateMenuButton($"背包 · {_inventory.GetTotalMoney()} 文", _ => () => ShowInventoryPage(0));
            foreach (PlayerActorId actor in _teamManager.GetActorsInTeam())
            {
                int id = (int)actor;
                string name = _progress.GetName(id);
                CreateMenuButton($"{name}  Lv.{_progress.GetLevel(id)}  ·  {Vitals(actor)}",
                    _ => () => ShowActorProgress(actor));
            }
            EndProgressPage();
        }

        private void SetupMainMenu()
        {
            DestroyAllMenuItems();
            SetupMainMenuButtons();
        }

        private enum BagView
        {
            All,
            Usable,
            Equipment,
            Other,
        }

        private void ShowInventoryPage(int page, BagView filter = BagView.All)
        {
            string[] filters = { "全部", "可使用", "装备", "其他" };
            Action back = () => ShowInventoryPage(page, filter);
            BeginProgressPage(ShowPartyMenu, $"背包  ·  {filters[(int)filter]}  ·  {_inventory.GetTotalMoney()} 文");
            CreateMenuButton("分类", _ => () =>
            {
                BeginProgressPage(back, "背包分类");
                foreach (BagView choice in Enum.GetValues(typeof(BagView)))
                    CreateMenuButton(filters[(int)choice], _ => () => ShowInventoryPage(0, choice));
                EndProgressPage();
            });

            var items = _inventory.GetAllItems().Where(item => InBagView(item.Key, filter)).ToArray();
            page = Math.Clamp(page, 0, Math.Max(0, (items.Length - 1) / ProgressPageSize));
            foreach (var item in items.Skip(page * ProgressPageSize).Take(ProgressPageSize))
            {
                CreateMenuButton($"{ItemName(item.Key)} × {item.Value}", _ => () => ShowItemDetails(item.Key, back));
                AddItemArt(item.Key);
            }
            if (items.Length == 0)
                CreateMenuButton("此分类没有物品", null);
            AddPageNavigation(page, items.Length, next => ShowInventoryPage(next, filter));
            EndProgressPage();
        }

        private bool InBagView(int id, BagView filter)
        {
            if (!_inventory.TryGetItemInfo(id, out var item))
                return false;

            bool equipment = item.Type is ItemType.Weapon or ItemType.Hat or ItemType.Cloth or ItemType.Shoes or ItemType.Wearable;
            bool usable = id is NavigationBeeItemId or EarthOrbItemId ||
#if PAL3
                id == SeekingMouseItemId ||
#endif
                _progress.TryGetFieldItem(id, out _);
            return filter switch
            {
                BagView.Usable => usable,
                BagView.Equipment => equipment,
                BagView.Other => !usable && !equipment,
                _ => true,
            };
        }

        private void ShowItemDetails(int id, Action back)
        {
            if (!_inventory.TryGetItemInfo(id, out var item) || _inventory.GetQuantity(id) == 0)
            {
                back();
                return;
            }

            BeginProgressPage(back, $"{item.Name}  ·  持有 {_inventory.GetQuantity(id)}");
            AddItemDescription(id, item.Description);
            if (id == NavigationBeeItemId)
            {
                CreateMenuButton("使用", IsInMaze() ? _ => UseNavigationBee : null);
            }
            else if (id == EarthOrbItemId)
            {
                CreateMenuButton("使用", CanUseEarthOrb() ? _ => UseEarthOrb : null);
            }
#if PAL3
            else if (id == SeekingMouseItemId)
            {
                CreateMenuButton("使用", _ => UseSeekingMouse);
            }
#endif
            else if (_progress.TryGetFieldItem(id, out _))
            {
                bool IsAvailable() => id != PlayerProgressManager.LuringPowderItemId || IsInMaze();
                CreateMenuButton("使用", IsAvailable() ? _ => () => ShowRecoveryTargets(item.Name, item.TargetRangeType,
                    () => ShowItemDetails(id, back),
                    target => IsAvailable() && _progress.CanUseFieldItem(id, target),
                    target => IsAvailable() && _progress.TryUseFieldItem(id, target)) : null);
            }
            EndProgressPage();
        }

        private bool IsInMaze() => _sceneManager.GetCurrentScene()?.GetSceneInfo().SceneType == SceneType.Maze;

        private bool CanUseEarthOrb()
        {
            if (_sceneManager.GetCurrentScene()?.GetSceneInfo() is not { SceneType: SceneType.Maze } scene)
                return false;

            string city = scene.CityName.ToUpperInvariant();
#if PAL3
            return city != "M22";
#else
            const int lockedMountShuStory = 170900;
            return city is not ("M08" or "M10" or "M11" or "M18") &&
                (city != "M02" || _userVariableStore.Get(ScriptConstants.MainStoryVariableId) != lockedMountShuStory);
#endif
        }

        private void UseEarthOrb()
        {
            if (!CanUseEarthOrb() || _inventory.GetQuantity(EarthOrbItemId) == 0 ||
                !_scriptManager.TryAddCurrentSceneScript(EarthOrbScriptId))
                return;

            HideMenu();
            _gameStateManager.TryGoToState(GameState.Cutscene);
        }

#if PAL3
        private void UseSeekingMouse()
        {
            if (_sceneManager.GetCurrentScene() == null || !_inventory.TryTake(SeekingMouseItemId, 1))
                return;

            HideMenu();
            var gameplay = ServiceLocator.Instance.Get<PlayerGamePlayManager>();
            if (!gameplay.TryShowSeekingMouse())
                _gameStateManager.TryGoToState(GameState.Gameplay);
        }
#endif

        private void UseNavigationBee()
        {
            if (_sceneManager.GetCurrentScene()?.GetSceneInfo() is not { SceneType: SceneType.Maze } scene ||
                !_inventory.TryTake(NavigationBeeItemId, 1))
                return;

            // The original consumes the bee in any maze, including rooms without a route.
            bool hasRoute = _scriptManager.TryAddCurrentSceneScript($"_ylf_{scene.CityName}_{scene.SceneName}");
            HideMenu();
            _gameStateManager.TryGoToState(hasRoute ? GameState.Cutscene : GameState.Gameplay);
        }

        private void ShowRecoveryTargets(string title, TargetRangeType range, Action back,
            Func<PlayerActorId?, bool> canUse, Func<PlayerActorId?, bool> use, PlayerActorId? previousTarget = null)
        {
            Button preferredFocus = null;
            BeginProgressPage(back, title);
            if (range == TargetRangeType.FirstPartyAll)
                AddTarget("全队", null);
            else
            {
                foreach (PlayerActorId actor in _teamManager.GetActorsInTeam())
                    AddTarget($"{_progress.GetName((int)actor)}  ·  {Vitals(actor)}", actor);
            }

            EndProgressPage(focusBack: previousTarget.HasValue && preferredFocus == null, preferredFocus: preferredFocus);

            void AddTarget(string label, PlayerActorId? target)
            {
                bool usable = canUse(target);
                CreateMenuButton(label, !usable ? null : _ => () =>
                {
                    if (use(target))
                        Pal3.Instance.Execute(new UIDisplayNoteCommand($"已使用{title}"));
                    else
                        Pal3.Instance.Execute(new UIDisplayNoteCommand("当前无法使用"));
                    ShowRecoveryTargets(title, range, back, canUse, use, target);
                });
                if (usable && target.HasValue && target == previousTarget)
                    preferredFocus = _menuItems[^1].GetComponent<Button>();
            }
        }

        private string Vitals(PlayerActorId actor)
        {
            int[] current = _progress.GetCurrentAttributes((int)actor);
            int[] maximum = _progress.GetMaximumAttributes((int)actor);
            string status = _progress.GetFieldPoison((int)actor) switch
            {
                ActorCombatStateType.PoisonWind => " · 风毒",
                ActorCombatStateType.PoisonThunder => " · 雷毒",
                ActorCombatStateType.PoisonWater => " · 水毒",
                ActorCombatStateType.PoisonFire => " · 火毒",
                ActorCombatStateType.PoisonEarth => " · 土毒",
                _ => string.Empty,
            };
            return $"精 {current[0]}/{maximum[0]}  气 {current[1]}/{maximum[1]}  神 {current[2]}/{maximum[2]}{status}";
        }

        private void AddItemDescription(int id, string description)
        {
            if (string.IsNullOrWhiteSpace(description))
                return;

            CreateMenuButton(description.Trim().Replace('$', '\n'), null);
            AddItemArt(id);
        }

        private void AddItemArt(int id)
        {
            if (!_inventory.TryGetItemInfo(id, out var item) || string.IsNullOrEmpty(item.ModelName))
                return;

            string file = FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
            string textureName = item.ModelName + item.ImageId + ".tga";
            string directory = CoreUtility.GetDirectoryName(file, '\\');
            if (!HasItemTexture(directory, textureName) && item.Type == ItemType.Weapon)
                directory = CoreUtility.GetDirectoryName(FileConstants.GetWeaponModelFileVirtualPath(item.ModelName), '\\');
            if (!HasItemTexture(directory, textureName))
                return;

            var textures = _partyResources.CreateTextureResourceProvider(directory, usage: TextureUsage.Sprite);
            if (textures.GetTexture(textureName)?.NativeObject is not Texture2D texture)
                return;

            GameObject row = _menuItems[^1];
            var artwork = new GameObject("物品图标", typeof(RectTransform), typeof(RawImage));
            var rect = (RectTransform)artwork.transform;
            rect.SetParent(row.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, .5f);
            rect.sizeDelta = new Vector2(42f, 42f);
            rect.anchoredPosition = new Vector2(31f, 0f);
            var image = artwork.GetComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            var label = row.GetComponentInChildren<TextMeshProUGUI>();
            Vector4 margin = label.margin;
            margin.x += 55;
            label.margin = margin;
        }

        private bool HasItemTexture(string directory, string textureName) =>
            _partyResources.FileExists(directory + '\\' + textureName) ||
            _partyResources.FileExists(directory + '\\' + Path.ChangeExtension(textureName, ".dds"));

        private bool CheckPartyMember(PlayerActorId actor)
        {
            if (_teamManager.IsActorInTeam(actor))
                return true;

            ShowPartyMenu();
            return false;
        }

        private void ShowActorProgress(PlayerActorId actor)
        {
            if (!CheckPartyMember(actor))
                return;

            int actorId = (int)actor;
            BeginProgressPage(ShowPartyMenu, $"{_progress.GetName(actorId)}  ·  状态");
            int[] current = _progress.GetCurrentAttributes(actorId);
            CreateMenuButton($"等级 {_progress.GetLevel(actorId)}  ·  经验 {_progress.GetExperience(actorId)}", null);
            CreateMenuButton(Vitals(actor), null);
            CreateMenuButton($"武 {current[3]}  防 {current[4]}  速 {current[5]}  运 {current[6]}", null);
            CreateMenuButton($"水 {current[7]}  火 {current[8]}  风 {current[9]}  雷 {current[10]}  土 {current[11]}", null);
            CreateMenuButton("装备", _ => () => ShowEquipmentSlots(actor));
            CreateMenuButton("技能", _ => () => ShowSkills(actor, 0));
            CreateMenuButton($"阵位 · {FormationLabels[(int)_teamManager.GetFormationPosition(actor)]}",
                _ => () => ShowFormationPositions(actor));
            EndProgressPage();
        }

        private void ShowSkills(PlayerActorId actor, int page)
        {
            if (!CheckPartyMember(actor))
                return;

            BeginProgressPage(() => ShowActorProgress(actor), $"{_progress.GetName((int)actor)}  ·  技能");
            var skills = _progress.GetSkills((int)actor);
            foreach (var skill in skills.Skip(page * ProgressPageSize).Take(ProgressPageSize))
                CreateMenuButton($"{skill.Name}  ·  熟练 {skill.Proficiency}  ·  使用 {skill.Uses} 次",
                    _ => () => ShowSkillDetails(actor, skill.Id, page));
            if (skills.Length == 0)
                CreateMenuButton("尚未习得技能", null);
            AddPageNavigation(page, skills.Length, next => ShowSkills(actor, next));
            EndProgressPage();
        }

        private void ShowSkillDetails(PlayerActorId actor, int id, int page)
        {
            if (!CheckPartyMember(actor) || !_progress.TryGetSkillInfo(id, out var skill))
                return;

            BeginProgressPage(() => ShowSkills(actor, page), skill.Name);
            if (!string.IsNullOrWhiteSpace(skill.Description))
                CreateMenuButton(skill.Description.Trim().Replace('$', '\n'), null);
            CreateMenuButton($"消耗  ·  气 {skill.SpConsumeValue}  神 {skill.MpConsumeValue}", null);
            if (_progress.TryGetFieldSkill(actor, id, out _))
            {
                if (skill.SpecialConsumeType == 10)
                    CreateMenuButton($"场外按恢复的精扣钱 · 需至少 {skill.SpecialConsumeValue} 文", null);
                else if (skill.AttributeImpacts.Values.Any(impact => impact.Type == AttributeImpactType.Percentage))
                    CreateMenuButton("场外按施术者等级恢复，可能无法回满", null);
                CreateMenuButton("施放", _ => () => ShowRecoveryTargets(skill.Name, skill.TargetRangeType,
                    () => ShowSkillDetails(actor, id, page),
                    target => _progress.CanUseFieldSkill(actor, id, target),
                    target => _progress.TryUseFieldSkill(actor, id, target)));
            }
            EndProgressPage();
        }

        private void ShowEquipmentSlots(PlayerActorId actor)
        {
            if (!CheckPartyMember(actor))
                return;

            BeginProgressPage(() => ShowActorProgress(actor), $"{_progress.GetName((int)actor)}  ·  装备");
            CreateMenuButton("填补空装备栏", _ => () =>
            {
                if (!CheckPartyMember(actor))
                    return;

                if (_progress.FillEmptyEquipmentSlots((int)actor) == 0)
                    Pal3.Instance.Execute(new UIDisplayNoteCommand("没有可填补的装备栏"));
                ShowEquipmentSlots(actor);
            });
            for (int i = 0; i < EquipmentLabels.Length; i++)
            {
                var slot = (EquipmentSlot)i;
                int item = _progress.GetEquipment((int)actor, slot);
                CreateMenuButton($"{EquipmentLabels[i]} · {ItemName(item)}", _ => () => ShowEquipmentChoices(actor, slot, 0));
                AddItemArt(item);
            }
            EndProgressPage();
        }

        private void ShowEquipmentChoices(PlayerActorId actor, EquipmentSlot slot, int page)
        {
            if (!CheckPartyMember(actor))
                return;

            BeginProgressPage(() => ShowEquipmentSlots(actor));
            int actorId = (int)actor;
            if (_progress.GetEquipment(actorId, slot) != 0)
                CreateMenuButton("卸下", _ => () => EquipFromMenu(actor, slot, 0));

            var items = _inventory.GetAllItems().Where(pair => _progress.CanEquip(actorId, slot, pair.Key)).ToArray();
            foreach (var item in items.Skip(page * ProgressPageSize).Take(ProgressPageSize))
            {
                CreateMenuButton($"{ItemName(item.Key)} × {item.Value}", _ => () => EquipFromMenu(actor, slot, item.Key));
                AddItemArt(item.Key);
            }
            if (items.Length == 0)
                CreateMenuButton("背包里没有可穿戴的物品", null);
            AddPageNavigation(page, items.Length, next => ShowEquipmentChoices(actor, slot, next));
            EndProgressPage();
        }

        private void EquipFromMenu(PlayerActorId actor, EquipmentSlot slot, int itemId)
        {
            if (!CheckPartyMember(actor))
                return;

            if (!_progress.TryEquip((int)actor, slot, itemId))
                Pal3.Instance.Execute(new UIDisplayNoteCommand("未能更换装备"));
            ShowEquipmentSlots(actor);
        }

        private void ShowFormationPositions(PlayerActorId actor)
        {
            if (!CheckPartyMember(actor))
                return;

            BeginProgressPage(() => ShowActorProgress(actor));
            var team = _teamManager.GetActorsInTeam().ToDictionary(_teamManager.GetFormationPosition);
            for (int i = 0; i < FormationLabels.Length; i++)
            {
                var position = (ElementPosition)i;
                string occupant = team.TryGetValue(position, out PlayerActorId teammate)
                    ? _progress.GetName((int)teammate)
                    : "空";
                CreateMenuButton($"{FormationLabels[i]} · {occupant}", _ => () =>
                {
                    _teamManager.TrySetFormationPosition(actor, position);
                    ShowActorProgress(actor);
                });
            }
            EndProgressPage();
        }

        private void AddPageNavigation(int page, int count, Action<int> show)
        {
            if (page > 0)
                CreateMenuButton("上一页", _ => () => show(page - 1));
            if ((page + 1) * ProgressPageSize < count)
                CreateMenuButton("下一页", _ => () => show(page + 1));
        }

        private string ItemName(int itemId) =>
            _inventory.TryGetItemInfo(itemId, out var item) && itemId != 0 ? item.Name : "空";
    }
}
