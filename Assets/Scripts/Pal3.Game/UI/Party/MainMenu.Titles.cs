// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.UI
{
    using Engine.Services;
    using GameSystems.Favor;
    using GameSystems.Special;

    public sealed partial class MainMenu
    {
        private TitleAchievementCollector _titleCollector;

        private void PrepareTitleCollector() =>
            _titleCollector ??= new TitleAchievementCollector(_partyResources.GetGameItemInfos(), _partyResources.GetSkillInfos());

        private void EvaluateTitles()
        {
            PrepareTitleCollector();
            var facts = _titleCollector.Capture(_inventory, _progress, ServiceLocator.Instance.Get<FavorManager>(),
                ServiceLocator.Instance.Get<CraftingManager>().CraftedBlueprints, _saveManager.PlayTimeSeconds);
            ServiceLocator.Instance.Get<TitleAchievementManager>().Evaluate(facts);
        }
    }
}
#endif
