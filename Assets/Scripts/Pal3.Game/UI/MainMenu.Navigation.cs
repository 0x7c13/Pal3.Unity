// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using Engine.Services;
    using GameSystems.Special;
    using State;

    public sealed partial class MainMenu
    {
        private MenuSection _serviceSection = MenuSection.Dialog;
        private int _selectedActor;

        private List<(string Label, MenuSection Page, bool Enabled)> PartyTabs()
        {
            var tabs = new List<(string Label, MenuSection Page, bool Enabled)>
            {
                (T("状态", "狀態"), MenuSection.Status, true),
                ("物品", MenuSection.Inventory, true),
                (T("装备", "裝備"), MenuSection.Equipment, true),
                (T("仙术", "仙術"), MenuSection.Skills, true),
                (T("队列", "隊列"), MenuSection.Formation, true),
            };
#if PAL3
            var crafting = ServiceLocator.Instance.Get<CraftingManager>();
            tabs.Add((T("魔剑", "魔劍"), MenuSection.Sword, crafting.SwordPurifyingEnabled));
#elif PAL3A
            tabs.Add((T("任务", "任務"), MenuSection.Tasks, true));
#endif
            tabs.Add(("收藏", MenuSection.Catalogue, true));
            tabs.Add((T("系统", "系統"), MenuSection.System, true));
            return tabs;
        }

        private void StepPartyTab(List<(string Label, MenuSection Page, bool Enabled)> tabs,
            MenuSection current, int delta)
        {
            int index = Math.Max(0, tabs.FindIndex(tab => tab.Page == current));
            do
            {
                index = (index + tabs.Count + delta) % tabs.Count;
            }
            while (!tabs[index].Enabled);
            Navigate(tabs[index].Page);
        }

        private void Navigate(MenuSection page)
        {
            UiSound.Play(UiCue.Tab);
            var team = _teamManager.GetActorsInMenuOrder();
            PlayerActorId actor = team.FirstOrDefault(candidate => (int)candidate == _selectedActor);
            if (!team.Contains(actor) && team.Count > 0)
                actor = team[0];
            switch (page)
            {
                case MenuSection.Status:
                    ShowPartyStatus((int)actor);
                    break;
                case MenuSection.Inventory:
                    ShowInventory();
                    break;
                case MenuSection.Equipment:
                    ShowEquipment(actor);
                    break;
                case MenuSection.Skills:
                    ShowSpells(actor);
                    break;
                case MenuSection.Formation:
                    ShowFormation(actor);
                    break;
                case MenuSection.System:
                    ShowSystem();
                    break;
                default:
                    ShowSpecialPage(page);
                    break;
            }
        }

        private void ReturnToGameplay()
        {
            HideMenu();
            _gameStateManager.TryGoToState(GameState.Gameplay);
        }

        private void ShowSpecialPage(MenuSection page) =>
            OpenSpecialPage(page, () => ShowPartyStatus(_selectedActor));

        private void OpenSpecialPage(MenuSection page, Action back)
        {
            _serviceSection = page;
            ServiceLocator.Instance.Get<CraftingManager>().ShowSpecialMenu(page, back);
        }

    }
}
