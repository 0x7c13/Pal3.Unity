// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Dev
{
    using Core.Contract.Constants;
    using Engine.Services;
    using GameSystems.Favor;
    using GameSystems.Special;
    using UI.NativeMenus;

    public sealed partial class MainMenu
    {
        private TitleAchievementCollector _nativeTitleCollector;

        private void EvaluateNativeTitles()
        {
            _nativeTitleCollector ??= new TitleAchievementCollector(_partyResources.GetGameItemInfos(), _partyResources.GetSkillInfos());
            var facts = _nativeTitleCollector.Capture(_inventory, _progress, ServiceLocator.Instance.Get<FavorManager>(),
                ServiceLocator.Instance.Get<CraftingManager>().Capture(), _saveManager.PlayTimeSeconds);
            ServiceLocator.Instance.Get<TitleAchievementManager>().Evaluate(facts);
        }

        private bool DrawNativeLatestTitle()
        {
            int index = ServiceLocator.Instance.Get<TitleAchievementManager>().Capture().LatestTitleIndex;
            int itemId = TitleAchievementRules.ItemForTitle(index);
            if (itemId == 0 || !_inventory.TryGetItemInfo(itemId, out var item) || string.IsNullOrEmpty(item.ModelName))
                return false;
            var host = _nativeView.Rect("Latest title " + itemId,
                new UnityEngine.Rect(0, 0, NativeMenuView.LogicalWidth, NativeMenuView.LogicalHeight));
            bool created = NativeMenuModelPreview.TryCreate(_partyResources, _nativeView.Art,
                FileConstants.GetGameItemModelFileVirtualPath(item.ModelName), host,
                textureOverride: item.ModelName + item.ImageId + ".tga", nativeTitle: true);
            if (!created)
                host.gameObject.SetActive(false);
            return created;
        }
    }
}
#endif
