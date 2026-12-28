// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.UI
{
    using System;
    using System.Linq;
    using Command.Extensions;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using UnityEngine;

    public sealed partial class MainMenu
    {
        private MenuAssetCache _menuArt;

        internal MenuAssetCache MenuAssets => _menuArt ??= new MenuAssetCache(_partyResources);

        private static int PortraitIndex(PlayerActorId actor)
        {
#if PAL3
            // Hua Ying is the flying companion; Chang Qing owns the fifth native portrait.
            return (int)actor == 5 ? 4 : Math.Clamp((int)actor, 0, 4);
#elif PAL3A
            return Math.Clamp((int)actor, 0, 4);
#endif
        }

        // Battle rows borrow the inventory cache without pinning each item scrolled past.
        internal (Texture Image, double RetryAt) BattleThumbnail(int id) =>
            TryItemModel(id, out string model, out string skin) ? MenuAssets.ItemThumbnails.Get(model, skin) : default;

        internal bool TryItemModel(int itemId, out string model, out string skin)
        {
            model = skin = null;
            if (!_inventory.TryGetItemInfo(itemId, out var item) || string.IsNullOrEmpty(item.ModelName))
                return false;

            skin = item.ModelName + item.ImageId + ".tga";
            model = FileConstants.GetGameItemModelFileVirtualPath(item.ModelName);
            bool hasItemModel = _partyResources.FileExists(model);
            if (item.Type != ItemType.Weapon)
                return hasItemModel;

            // Some PAL3A item meshes only ship one skin. Prefer a matching weapon mesh and skin.
            string weapon = FileConstants.GetWeaponModelFileVirtualPath(item.ModelName);
            string texture = FileConstants.WeaponFolderVirtualPath + item.ModelName + @"\" + skin;
            if (_partyResources.FileExists(weapon) && (!hasItemModel || _partyResources.FileExists(texture) ||
                _partyResources.FileExists(System.IO.Path.ChangeExtension(texture, ".dds"))))
            {
                model = weapon;
                return true;
            }
            return hasItemModel;
        }

        private string MonsterModelPath(CombatActorInfo actor)
        {
            if (string.IsNullOrEmpty(actor.ModelId) || string.Equals(actor.ModelId, "Null", StringComparison.OrdinalIgnoreCase))
                return null;
            var config = _partyResources.GetActorActionConfig(actor.ModelId, actor.ModelId + ".ini");
            if (config == null)
                return null;
            foreach (string idle in new[] { "z1", "z0", "z01", "z2", "c01" })
            {
                var action = config.ActorActions.FirstOrDefault(action => string.Equals(action.ActionName, idle, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(action.ActionFileName))
                    return FileConstants.GetActorFolderVirtualPath(actor.ModelId) + action.ActionFileName;
            }
            return null;
        }

        internal void ReleaseInactiveThumbnails()
        {
            if (_menuArt != null && _library?.VisiblePicture is RenderTexture preview)
            {
                _menuArt.ResetThumbnailBindings();
                _menuArt.ItemThumbnails.KeepBound(preview);
                _menuArt.ReleaseInactiveThumbnails(true);
            }
            else
                _menuArt?.ReleaseInactiveThumbnails(_party != null);
        }

        private bool _itemPreviewWarmed;

        public void Execute(ScenePostLoadingNotification command)
        {
            if (_isInInitView)
                return;

            _saveManager.EnableAutoSaveAfterSceneLoad();
            if (_itemPreviewWarmed || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                return;

            // Share the common recovery items with the existing inventory thumbnail cache.
            _itemPreviewWarmed = true;
            try
            {
                foreach (int id in new[] { 6201, 6202, 6205, 6206 })
                {
                    if (TryItemModel(id, out string model, out string skin))
                        MenuAssets.GetItemThumbnail(model, skin);
                }
            }
            catch (Exception exception)
            {
                // Optional preview failures must not abort the scene or its entry script.
                Engine.Logging.EngineLogger.LogWarning($"Unable to prepare menu previews: {exception.Message}");
            }
        }
    }
}
