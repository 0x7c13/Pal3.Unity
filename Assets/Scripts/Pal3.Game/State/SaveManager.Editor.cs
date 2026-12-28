// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;

    internal sealed partial class SaveSlotStore
    {
        internal (byte[] Primary, byte[] Backup, DateTime Modified, DateTime BackupModified) ReadEditorFiles(
            int slot, SlotRevision expected)
        {
            var (primary, backup) = ReadSlotPair(slot);
            if (!expected.Matches(primary.Revision, backup.Revision))
                throw new InvalidDataException("存档或备份已变化，请重新选择。");
            return (primary.Bytes, backup.Bytes, primary.Modified, backup.Modified);
        }

        // The caller validates on Unity's context. This path can only publish
        // to an empty manual slot and must never validate live resources here.
        internal bool PublishEditorCopy(int slot, GameSaveSnapshot validated) =>
            SaveManager.IsManualSaveSlot(slot) && WriteRecord(slot, validated, _ => false, replaceExisting: false,
                expectedRevision: new SlotRevision(null, null), allowOverwriteCorrupt: false);
    }

    public sealed partial class SaveManager
    {
        internal Task<int[]> ListDeletableSlotsAsync()
        {
#if PAL3A
            var itemIds = ListItemIds;
#endif
            return Task.Run(() => SaveSlotStore.ManualSlots
                .Where(slot => _slots.GetVisibleSlotPath(slot) != null)
#if PAL3A
                // Deletion removes both files. A legacy ordinary primary can hide the only completion backup.
                .Where(slot => slot != CompletionSaveSlotIndex ||
                    _slots.ReadListPreview(slot, null, itemIds, inheritanceOnly: true).Entry == null)
#endif
                .ToArray());
        }

        internal Task<int[]> ListEditorSlotsAsync()
        {
            // Finish pending writes on Unity's thread before the worker reads previews.
            var store = SlotsForRead(AutoSaveSlotIndex);
            return Task.Run(() => Enumerable.Range(0, SaveSlotStore.ManualSlotCount + SaveSlotStore.AutoSaveSlots.Length)
                .Select(slot => (Slot: slot, Path: store.GetVisibleSlotPath(slot)))
                .Where(entry => entry.Path != null)
                .OrderByDescending(entry => SaveSlotStore.IsAutoSaveSlot(entry.Slot)
                    ? store.AutoSaveProgressTime(entry.Slot)
                    : File.GetLastWriteTimeUtc(entry.Path))
                .Select(entry => entry.Slot)
                .ToArray());
        }

        internal async Task<GameSaveSnapshot> OpenEditorSlotAsync(int slot, SaveSlotStore.SlotRevision revision, Func<bool> active)
        {
            if (revision == null)
                throw new InvalidDataException("无法核对存档。");

            var store = SlotsForRead(slot);
            var files = await Task.Run(() => store.ReadEditorFiles(slot, revision));
            GameSaveSnapshot save;
            bool backup = false;
            try
            {
                save = await DecodeEditorSaveAsync(files.Primary, active);
                if (save == null && files.Backup != null)
                {
                    save = await DecodeEditorSaveAsync(files.Backup, active);
                    backup = save != null;
                }
            }
            catch (InvalidDataException) when (active())
            {
                // A legacy ordinary save can hide a protected completion backup.
                GetSlotCardData(slot);
                throw;
            }

            // A projected primary can fail full scene validation. Refresh the
            // cached card and let the player select the actual recovery copy.
            if (!revision.AcceptsSource(save != null && !backup, backup))
            {
                _listCards[slot] = BuildSlotCardData(slot, revision, save, backup ? files.BackupModified : files.Modified,
                    backup, actorId => _playerProgress.CreateInitialProgress(actorId).Level);
                throw new InvalidDataException("存档或可用备份已变化，请重新选择。");
            }
            return PrepareEditorSnapshot(save);
        }

        private async Task<GameSaveSnapshot> DecodeEditorSaveAsync(byte[] bytes, Func<bool> active)
        {
            if (!active())
                throw new OperationCanceledException();
            if (bytes == null)
                return null;
#if PAL3A
            var (save, original) = await Task.Run(() =>
            {
                var snapshot = SaveSlotStore.ReadImportedSnapshot(bytes, _ => true);
                return (snapshot, snapshot == null ? SaveSlotStore.ReadSharedCompletion(bytes) : null);
            });
            // Use the same item catalogue as the load list. An unusable inheritance
            // must not hide a valid ordinary backup in a legacy mixed slot.
            if (!active())
                throw new OperationCanceledException();
            if (ValidateCompletionSource(save) || original != null && IsValidInheritance(original.Inheritance))
                throw new InvalidDataException("通关继承记录不能作为普通存档编辑。");
#elif PAL3
            var save = await Task.Run(() => SaveSlotStore.ReadImportedSnapshot(bytes, _ => true));
#endif
            return await ValidateEditorSaveAsync(save, active);
        }

        private async Task<GameSaveSnapshot> ValidateEditorSaveAsync(GameSaveSnapshot save, Func<bool> active)
        {
            if (!active())
                throw new OperationCanceledException();
            bool valid = save != null && await ValidateImportSnapshotAsync(save, active);
            if (!active())
                throw new OperationCanceledException();
            return valid ? save : null;
        }

        internal async Task<GameSaveSnapshot> OpenEditorDocumentAsync(byte[] bytes, byte[] screenshot, string archiveName, Func<bool> active)
        {
#if PAL3A
            if (IsOriginalCompletionArchive(archiveName, bytes))
                throw new InvalidDataException("通关继承记录不能作为普通存档编辑。");
#endif
            if (!active())
                throw new OperationCanceledException();
            GameSaveSnapshot save;
            if (OriginalSaveImporter.HasArchiveSignature(bytes))
            {
                save = await OriginalSaveImporter.ReadForEditorAsync(bytes, _resources, _playerProgress, active);
                save = await ValidateEditorSaveAsync(save, active);
            }
            else
                save = await DecodeEditorSaveAsync(bytes, active);

            save = PrepareEditorSnapshot(save);
            if (screenshot != null && SaveScreenshot.IsValid(screenshot))
                save.Screenshot = screenshot;
            return save;
        }

        private GameSaveSnapshot PrepareEditorSnapshot(GameSaveSnapshot save)
        {
            if (save == null)
                throw new InvalidDataException("请选择本作可正常读取的 .arc 或 .save 存档。");
#if PAL3A
            if (save.CompletionSave)
                throw new InvalidDataException("通关继承记录不能作为普通存档编辑。");
#endif
            return DetachOriginalArchive(save);
        }

        internal async Task<bool> WriteEditorCopyAsync(int slot, GameSaveSnapshot save, Func<bool> active)
        {
            if (!IsManualSaveSlot(slot) || _isRestoring || save == null)
                return false;
            save = PrepareEditorSnapshot(save);
            if (await ValidateEditorSaveAsync(save, active) == null)
                throw new InvalidDataException("修改后的存档未通过校验。");
            if (_isRestoring)
                return false;
            return await Task.Run(() => _slots.PublishEditorCopy(slot, save));
        }
    }
}
