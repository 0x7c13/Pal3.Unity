// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Dev
{
    using System;
    using System.Linq;
    using Core.Command.SceCommands;
    using Core.Contract.Enums;
    using GameSystems.Battle;
    using GameSystems.Inventory;
    using GameSystems.Team;

    public sealed partial class MainMenu
    {
        private const int ProgressPageSize = 5;

        private readonly PlayerProgressManager _progress;
        private readonly InventoryManager _inventory;

        private static readonly string[] EquipmentLabels = { "武器", "头部", "衣服", "鞋子", "饰品一", "饰品二" };
        private static readonly string[] FormationLabels = { "水", "火", "风", "雷", "土", "中" };

        private void BeginProgressPage(Action back)
        {
            DestroyAllMenuItems();
            SetupMenuLayout(isVertical: true);
            CreateMenuButton("返回", _ => () => back());
        }

        private void EndProgressPage()
        {
            SetupButtonNavigations(isUpAndDown: true);
            SelectFirstButtonForEventSystem();
            UpdateRectTransformWidthAndHeight(_backgroundTransform,
                _contentGridLayoutGroup.cellSize.x,
                (_contentGridLayoutGroup.cellSize.y + _contentGridLayoutGroup.spacing.y) * _menuItems.Count
                - _contentGridLayoutGroup.spacing.y);
        }

        private void ShowPartyMenu()
        {
            BeginProgressPage(SetupMainMenu);
            CreateMenuButton($"背包 · {_inventory.GetTotalMoney()} 文", _ => () => ShowInventoryPage(0));
            foreach (PlayerActorId actor in _teamManager.GetActorsInTeam())
            {
                string name = _progress.GetName((int)actor);
                CreateMenuButton($"{name}  Lv.{_progress.GetLevel((int)actor)}", _ => () => ShowActorProgress(actor));
            }
            EndProgressPage();
        }

        private void SetupMainMenu()
        {
            DestroyAllMenuItems();
            SetupMainMenuButtons();
        }

        private void ShowInventoryPage(int page)
        {
            BeginProgressPage(ShowPartyMenu);
            var items = _inventory.GetAllItems().ToArray();
            foreach (var item in items.Skip(page * ProgressPageSize).Take(ProgressPageSize))
                CreateMenuButton($"{ItemName(item.Key)} × {item.Value}", null);
            if (items.Length == 0)
                CreateMenuButton("背包为空", null);
            AddPageNavigation(page, items.Length, ShowInventoryPage);
            EndProgressPage();
        }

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

            BeginProgressPage(ShowPartyMenu);
            int actorId = (int)actor;
            int[] current = _progress.GetCurrentAttributes(actorId);
            int[] maximum = _progress.GetMaximumAttributes(actorId);
            CreateMenuButton($"{_progress.GetName(actorId)}  Lv.{_progress.GetLevel(actorId)}  经验 {_progress.GetExperience(actorId)}", null);
            CreateMenuButton($"精 {current[0]}/{maximum[0]}  气 {current[1]}/{maximum[1]}  神 {current[2]}/{maximum[2]}", null);
            CreateMenuButton($"武 {current[3]}  防 {current[4]}  速 {current[5]}  运 {current[6]}", null);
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

            BeginProgressPage(() => ShowActorProgress(actor));
            var skills = _progress.GetSkills((int)actor);
            foreach (var skill in skills.Skip(page * ProgressPageSize).Take(ProgressPageSize))
                CreateMenuButton($"{skill.Name}  Lv.{skill.Proficiency}  次数 {skill.Uses}", null);
            if (skills.Length == 0)
                CreateMenuButton("尚未习得技能", null);
            AddPageNavigation(page, skills.Length, next => ShowSkills(actor, next));
            EndProgressPage();
        }

        private void ShowEquipmentSlots(PlayerActorId actor)
        {
            if (!CheckPartyMember(actor))
                return;

            BeginProgressPage(() => ShowActorProgress(actor));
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
                CreateMenuButton($"{ItemName(item.Key)} × {item.Value}", _ => () => EquipFromMenu(actor, slot, item.Key));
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
