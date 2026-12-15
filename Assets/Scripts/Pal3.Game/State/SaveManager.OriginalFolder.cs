// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using Engine.Logging;
    using Engine.Services;

    public sealed partial class SaveManager
    {
#if PAL3A
        // A renamed remake file still carries its own completion metadata.
        // Only the native format needs the original slot name to identify it.
        private static bool IsOriginalCompletionArchive(string name, byte[] data) =>
            string.Equals(name, "pal3a98.arc", StringComparison.OrdinalIgnoreCase) && OriginalSaveImporter.HasArchiveSignature(data);
#endif

        internal async Task<SaveSlotStore.OriginalImportResult> ImportOriginalFolderAsync(
            OriginalArchiveBytes[] archives, int generation, Func<bool> ownsMenu)
        {
            bool CanImport() => ownsMenu() && !_isRestoring && generation == _loadGeneration && CanLoadFromCurrentLocation;
            var cancelled = new SaveSlotStore.OriginalImportResult { Error = "游戏状态已变化，请重新选择存档。" };
            var snapshots = new List<GameSaveSnapshot>();
#if PAL3A
            var completions = new List<OriginalCompletionRecord>();
#endif
            foreach (OriginalArchiveBytes archive in archives)
            {
                // ARC conversion and validation consult live scene and inventory resources.
                // Keep those on the Unity context and never process a whole folder in one frame.
                await Task.Yield();
                if (!CanImport())
                    return cancelled;
                try
                {
                    byte[] data = archive.Data;
                    bool original = OriginalSaveImporter.HasArchiveSignature(data);
                    GameSaveSnapshot snapshot = null;
                    if (!original)
                    {
                        snapshot = await Task.Run(() => SaveSlotStore.ReadImportedSnapshot(data, _ => true));
                        if (!CanImport())
                            return cancelled;
#if PAL3A
                        if (snapshot == null && await Task.Run(() => SaveSlotStore.ReadSharedCompletion(data)) is { } shared)
                        {
                            completions.Add(shared);
                            continue;
                        }
                        if (ValidateCompletionSource(snapshot))
                        {
                            completions.Add(new OriginalCompletionRecord { Inheritance = NewGameInheritance.FromSnapshot(snapshot) });
                            continue;
                        }
#endif
                        if (snapshot == null || !await ValidateImportSnapshotAsync(snapshot, CanImport))
                        {
                            if (!CanImport())
                                return cancelled;
                            throw new System.IO.InvalidDataException("存档状态与当前游戏不兼容。");
                        }
                        snapshot = DetachOriginalArchive(snapshot);
                    }
#if PAL3A
                    if (IsOriginalCompletionArchive(archive.Name, data))
                    {
                        completions.Add(ParseOriginalCompletion(data));
                        continue;
                    }
#endif
                    snapshot ??= ReadImportSnapshot(data);
                    snapshot.Screenshot = archive.Screenshot ?? snapshot.Screenshot;
                    snapshots.Add(snapshot);
                }
                catch (Exception exception) when (IsSaveException(exception) || exception is System.Collections.Generic.KeyNotFoundException)
                {
                    EngineLogger.LogWarning($"Unable to import original save {archive.Name}: {exception.Message}");
                    return new SaveSlotStore.OriginalImportResult { Error = $"无法导入 {archive.Name}，请确认是当前作品的有效 .arc 或 .save 存档。未导入任何存档。" };
                }
            }
            var result = await _slots.ImportOriginalBatchAsync(snapshots, ValidateSnapshot, CanImport
#if PAL3A
                , completions
#endif
                , validateAsync: save => ValidateImportSnapshotAsync(save, CanImport));
#if PAL3
            // A confirmed duplicate can repair missing title preferences. On
            // partial failure, merge only slots that actually reached disk.
            var accepted = result.Error == null ? snapshots : result.ImportedSnapshots;
            if (accepted.Count > 0)
            {
                int unlocks = 0;
                foreach (GameSaveSnapshot snapshot in accepted)
                    unlocks |= snapshot.TitleMiniGames;
                // Even a zero mask retries pending preference writes.
                ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.MergeMiniGames(unlocks);
            }
#elif PAL3A
            if (completions.Count > 0)
                PublishCompletionImport(result);
#endif
            return result;
        }

#if PAL3A
        private static void PublishCompletionImport(SaveSlotStore.OriginalImportResult result)
        {
            // Slot 98 and FINISH are separate writes. A successful duplicate
            // check can retry the preference without replacing the archive.
            // A later manual slot failure must not undo a published completion.
            if (result.Error != null && !result.ImportedCompletion)
                return;

            try
            {
                ServiceLocator.Instance.Get<Settings.GameSettings>().Progress.SetGameFinished(true);
            }
            catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or UnityEngine.PlayerPrefsException)
            {
                EngineLogger.LogWarning($"Unable to persist completion flag after import: {exception.Message}");
                result.Error = result.Message + " 通关标记保存失败，请重新导入同一通关档。";
            }
        }
#endif
    }
}
