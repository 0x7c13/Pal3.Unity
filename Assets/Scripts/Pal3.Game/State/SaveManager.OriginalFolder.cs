// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using Engine.Logging;
    using Engine.Services;

    public sealed partial class SaveManager
    {
        internal SaveSlotStore.OriginalImportResult ImportOriginalFolder(OriginalArchiveBytes[] archives, int generation)
        {
            if (_isRestoring || generation != _loadGeneration || !CanLoadFromCurrentLocation)
                return new SaveSlotStore.OriginalImportResult { Error = "游戏状态已变化，请重新选择存档。" };
            var snapshots = new List<GameSaveSnapshot>();
#if PAL3A
            var completions = new List<OriginalCompletionRecord>();
#endif
            foreach (OriginalArchiveBytes archive in archives)
            {
                try
                {
#if PAL3A
                    if (_slots.ReadImportedCompletion(archive.Data) is { } sharedCompletion)
                    {
                        completions.Add(sharedCompletion);
                        continue;
                    }
                    if (string.Equals(archive.Name, "pal3a98.arc", StringComparison.OrdinalIgnoreCase))
                    {
                        completions.Add(ParseOriginalCompletion(archive.Data));
                        continue;
                    }
#endif
                    GameSaveSnapshot snapshot = ReadImportSnapshot(archive.Data);
                    snapshot.Screenshot = archive.Screenshot ?? snapshot.Screenshot;
                    if (!ValidateSnapshot(snapshot))
                        throw new System.IO.InvalidDataException("存档状态与当前游戏不兼容。");
                    snapshots.Add(snapshot);
                }
                catch (Exception exception) when (IsSaveException(exception) || exception is System.Collections.Generic.KeyNotFoundException)
                {
                    EngineLogger.LogWarning($"Unable to import original save {archive.Name}: {exception.Message}");
                    return new SaveSlotStore.OriginalImportResult { Error = $"无法导入 {archive.Name}，请确认是当前作品的有效 .arc 或 .save 存档。未导入任何存档。" };
                }
            }
            var result = _slots.ImportOriginalBatch(snapshots, ValidateSnapshot
#if PAL3A
                , completions
#endif
            );
#if PAL3
            if (result.Imported > 0)
                foreach (GameSaveSnapshot snapshot in result.ImportedSnapshots)
                    ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.MergeMiniGames(snapshot.TitleMiniGames);
#elif PAL3A
            if (result.ImportedCompletion)
                ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.SetGameFinished(true);
#endif
            return result;
        }
    }
}
