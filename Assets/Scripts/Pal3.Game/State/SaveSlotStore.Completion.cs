// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.IO;

    internal sealed partial class SaveSlotStore
    {
        internal Func<OriginalCompletionRecord, bool> CompletionValidator
        {
            get; set;
        }

        internal Func<GameSaveSnapshot, bool> CompletionSnapshotValidator
        {
            get; set;
        }

        internal (SlotRevision Revision, GameSaveSnapshot Snapshot, OriginalCompletionRecord Original,
            DateTime Modified, bool RecoveredBackup) ReadCompletionPreview(Func<GameSaveSnapshot, bool> validate)
        {
            lock (SlotLock)
            {
                string path = GetSlotPath(SaveManager.CompletionSaveSlotIndex);
                var primary = ReadSlotFile(path);
                var backup = ReadSlotFile(path + ".bak");
                var revision = new SlotRevision(primary.Revision, backup.Revision);
                string payload = DecodePayload(primary.Bytes);
                GameSaveSnapshot snapshot = ReadValidated(payload, validate, out _, primary.Bytes);
                OriginalCompletionRecord original = ReadOriginalCompletion(payload);
                if (snapshot != null || original != null)
                    return (revision, snapshot, original, primary.Modified, false);
                payload = DecodePayload(backup.Bytes);
                snapshot = ReadValidated(payload, validate, out _, backup.Bytes);
                original = ReadOriginalCompletion(payload);
                return (revision, snapshot, original, backup.Modified, snapshot != null || original != null);
            }
        }

        internal bool WriteOriginalCompletion(OriginalCompletionRecord record, Func<GameSaveSnapshot, bool> validateSnapshot,
            SlotRevision expectedRevision)
        {
            if (validateSnapshot == null)
                throw new ArgumentNullException(nameof(validateSnapshot));
            if (record?.IsValid() != true || CompletionValidator?.Invoke(record) == false || expectedRevision == null)
                throw new InvalidDataException("Cannot write an invalid or unapproved original completion record.");
            return WriteRecord(SaveManager.CompletionSaveSlotIndex, record, validateSnapshot,
                replaceExisting: true, expectedRevision, allowOverwriteCorrupt: false);
        }

        internal static OriginalCompletionRecord ReadSharedCompletion(byte[] bytes) =>
            bytes == null || bytes.Length > MaximumFileBytes ? null :
                ReadValidatedRecord<OriginalCompletionRecord>(DecodePayload(bytes), record => record?.IsValid() == true, out _);

        internal OriginalCompletionRecord ReadImportedCompletion(byte[] bytes)
        {
            if (bytes == null || bytes.Length > MaximumFileBytes)
                return null;
            string payload = DecodePayload(bytes);
            OriginalCompletionRecord record = ReadOriginalCompletion(payload);
            if (record != null)
                return record;
            GameSaveSnapshot snapshot = ReadImportedSnapshot(bytes, save => CompletionSnapshotValidator?.Invoke(save) == true);
            return snapshot == null ? null : new OriginalCompletionRecord { Inheritance = NewGameInheritance.FromSnapshot(snapshot) };
        }

        private OriginalCompletionRecord ReadOriginalCompletion(string payload) =>
            ReadValidatedRecord<OriginalCompletionRecord>(payload,
                record => record?.IsValid() == true && CompletionValidator?.Invoke(record) != false, out _);
    }
}
#endif
