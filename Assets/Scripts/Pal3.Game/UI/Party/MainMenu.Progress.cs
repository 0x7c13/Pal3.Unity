// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
#if PAL3
    using Core.Command.SceCommands;
#endif
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Data;
    using Engine.Services;
    using GamePlay;
    using GameSystems.Inventory;
    using GameSystems.Team;
    using State;

    public sealed partial class MainMenu
    {
        private const int NavigationBeeItemId = 6401;
        private const int EarthOrbItemId = 6427;
#if PAL3
        private const int SeekingMouseItemId = 6407;
        private const uint EarthOrbScriptId = 2101;
#elif PAL3A
        private const uint EarthOrbScriptId = 1601;
#endif

        private readonly PlayerProgressManager _progress;
        private readonly InventoryManager _inventory;
        private readonly GameResourceProvider _partyResources;

        private bool IsInMaze() => _sceneManager.GetCurrentScene()?.GetSceneInfo().SceneType == SceneType.Maze;

        private bool CanUseEarthOrb()
        {
            if (_sceneManager.GetCurrentScene()?.GetSceneInfo() is not { SceneType: SceneType.Maze } scene ||
                !_scriptManager.HasCurrentSceneScript(EarthOrbScriptId))
                return false;

            string city = scene.CityName.ToUpperInvariant();
#if PAL3
            return city != "M22";
#elif PAL3A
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
#if PAL3A
            // Script 1601 is queued at this point. Record the departure
            // room before it transfers the party, only if queuing succeeded.
            ServiceLocator.Instance.Get<SceneStateManager>().EarthOrb.Schedule(_sceneManager.GetCurrentScene().GetSceneInfo());
#endif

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
            {
                _gameStateManager.TryGoToState(GameState.Gameplay);
                Pal3.Instance.Execute(new UIDisplayNoteCommand(T("此地未发现隐藏的古董", "此地未發現隱藏的古董")));
            }
        }
#endif

        private bool TryUseNavigationBee()
        {
            if (_sceneManager.GetCurrentScene()?.GetSceneInfo() is not { SceneType: SceneType.Maze } scene ||
                !_inventory.HaveItem(NavigationBeeItemId) ||
                !_scriptManager.TryAddCurrentSceneScript($"_ylf_{scene.CityName}_{scene.SceneName}"))
                return false;

            _inventory.TryTake(NavigationBeeItemId, 1);
            HideMenu();
            _gameStateManager.TryGoToState(GameState.Cutscene);
            return true;
        }

        private bool CheckPartyMember(PlayerActorId actor)
        {
            if (_teamManager.IsActorInTeam(actor))
                return true;

            ShowPartyStatus(_selectedActor);
            return false;
        }

    }
}
