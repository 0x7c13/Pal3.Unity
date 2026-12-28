// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading.Tasks;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

    internal sealed partial class SaveSlotStore
    {
        internal sealed class SlotRevision
        {
            private readonly string _primary;
            private readonly string _backup;

            private readonly bool? _previewBackup;

            internal readonly bool ResumeBackup;

            internal SlotRevision(string primary, string backup, bool? previewBackup = null, bool resumeBackup = false)
            {
                _primary = primary;
                _backup = backup;
                _previewBackup = previewBackup;
                ResumeBackup = resumeBackup;
            }

            // A projected list entry can pass the checksum but fail world validation. Never act
            // on a different file than the one shown, even if both file hashes still match.
            internal SlotRevision ForSelection(bool backup) => Occupied ? new SlotRevision(_primary, _backup, backup, ResumeBackup) : this;

            internal bool AcceptsSource(bool primaryValid, bool backupValid) =>
                !_previewBackup.HasValue || (_previewBackup.Value ? !primaryValid && backupValid : primaryValid);

            internal bool Occupied => _primary != null || _backup != null;

            internal bool CanVerify => _primary != UnavailableRevision && _backup != UnavailableRevision;

            internal bool MatchesPrimary(string primary) => _primary == primary;

            internal bool Matches(string primary, string backup) => MatchesPrimary(primary) && _backup == backup;

            internal bool Matches(SlotRevision other) => other != null && Matches(other._primary, other._backup);
        }

        internal enum DeleteOutcome
        {
            Deleted,
            NotOccupied,
            SlotChanged,
            Unverifiable,
            ProtectedCorrupt,
            ProtectedNewerVersion,
#if PAL3A
            ProtectedCompletion,
#endif
        }

        internal const int ManualSlotCount = 99;

        // Keep the original slot zero. Additional autosaves follow the manual range.
        internal static readonly int[] AutoSaveSlots = { SaveManager.AutoSaveSlotIndex, 100, 101, 102, 103 };

        internal static IEnumerable<int> ManualSlots => Enumerable.Range(1, ManualSlotCount);

        internal static bool IsAutoSaveSlot(int slot) => Array.IndexOf(AutoSaveSlots, slot) >= 0;

        internal const int ReadBufferSize = 64 * 1024;
        internal const int MaximumFileBytes = 16 * 1024 * 1024;
        private const string HeaderPrefix = "PAL3SAVE ";
        private const int HashLength = 64;
        private const string UnavailableRevision = "unavailable";
        private static readonly UTF8Encoding Utf8 = new(false, true);

        private static readonly JsonSerializerSettings JsonSettings = new()
        {
            Culture = CultureInfo.InvariantCulture,
            MaxDepth = 24,
            MissingMemberHandling = MissingMemberHandling.Error,
            MetadataPropertyHandling = MetadataPropertyHandling.Ignore,
        };

        // POSIX record locks are process-wide and can be released by closing another handle.
        private static readonly object SlotLock = new();

        private readonly string _variantRoot;
        private readonly Dictionary<int, string> _unsavedRestoreFailures = new();

        // Continue only. A manual load can retry the primary, even in the same session.
        private readonly Dictionary<int, (SlotRevision Revision, bool BackupFailed)> _failedRestores = new();

        internal SaveSlotStore(string root)
        {
            _variantRoot = Path.Combine(root, GameSaveSnapshot.CurrentGame);
        }

        internal string GetSlotPath(int slot)
        {
            if (slot > ManualSlotCount && IsAutoSaveSlot(slot))
                return Path.Combine(_variantRoot, $"auto_{slot - ManualSlotCount}.save");
            if (slot is < 0 or > ManualSlotCount)
                throw new ArgumentOutOfRangeException(nameof(slot));

            return Path.Combine(_variantRoot, $"slot_{slot}.save");
        }

        // A directory at either file name prevents a usable, revision-checked
        // save. Check both paths when selecting a slot and again at publication.
        private static bool IsSlotEmpty(string path) =>
            !File.Exists(path) && !File.Exists(path + ".bak") && !Directory.Exists(path) && !Directory.Exists(path + ".bak");

        internal string GetVisibleSlotPath(int slot)
        {
            lock (SlotLock)
            {
                string current = GetSlotPath(slot);
                if (File.Exists(current))
                    return current;
                if (File.Exists(current + ".bak"))
                    return current + ".bak";
                return null;
            }
        }

        internal (GameSaveSnapshot Snapshot, bool RecoveredBackup) Read(int slot, Func<GameSaveSnapshot, bool> validate) =>
            Read(slot, validate, out _);

        internal (GameSaveSnapshot Snapshot, bool RecoveredBackup) Read(int slot, Func<GameSaveSnapshot, bool> validate,
            out string primaryChecksum)
        {
            primaryChecksum = null;
            if (validate == null)
                throw new ArgumentNullException(nameof(validate));

            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                GameSaveSnapshot primary = ReadValidated(path, validate, out byte[] contents, out _);
                if (primary != null)
                {
                    primaryChecksum = GetFileChecksum(contents);
                    return (primary, false);
                }

                GameSaveSnapshot backup = ReadValidated(path + ".bak", validate, out _, out _);
                return (backup, backup != null);
            }
        }

        internal (GameSaveSnapshot Snapshot, bool RecoveredBackup, string PrimaryChecksum,
            Func<GameSaveSnapshot> ReadBackup, bool SlotChanged) ReadForLoad(
            int slot, Func<GameSaveSnapshot, bool> validate, SlotRevision expectedRevision)
        {
            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                var primary = ReadSlotFile(path);
                var backup = ReadSlotFile(path + ".bak");
                // Decode the same bytes that matched the preview. A later publication cannot change the recovery copy.
                if (!expectedRevision.Matches(primary.Revision, backup.Revision))
                    return (null, false, null, null, true);

                string primaryPayload = DecodePayload(primary.Bytes);
                string backupPayload = DecodePayload(backup.Bytes);
                GameSaveSnapshot snapshot = ReadValidated(primaryPayload, validate, out _);
#if PAL3A
                if (slot == SaveManager.CompletionSaveSlotIndex && IsProtectedCompletion(primaryPayload, snapshot))
                    return (null, false, null, null, false);
#endif
                if (snapshot != null && !expectedRevision.ResumeBackup)
                {
                    if (!expectedRevision.AcceptsSource(true, false))
                        return (null, false, null, null, true);
                    return (snapshot, false, GetFileChecksum(primary.Bytes), ReadApprovedBackup, false);
                }

                snapshot = ReadApprovedBackup();
                if (!expectedRevision.AcceptsSource(false, snapshot != null))
                    return (null, false, null, null, true);
                return (snapshot, snapshot != null, null, null, false);

                GameSaveSnapshot ReadApprovedBackup()
                {
                    GameSaveSnapshot candidate = ReadValidated(backupPayload, validate, out _);
#if PAL3A
                    if (slot == SaveManager.CompletionSaveSlotIndex && IsProtectedCompletion(backupPayload, candidate))
                        return null;
#endif
                    return candidate;
                }
            }
        }

        internal (SlotRevision Revision, GameSaveSnapshot Snapshot, DateTime Modified, bool RecoveredBackup) ReadPreview(
            int slot, Func<GameSaveSnapshot, bool> validate)
        {
            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                var primary = ReadSlotFile(path);
                var backup = ReadSlotFile(path + ".bak");
                var revision = new SlotRevision(primary.Revision, backup.Revision);
                GameSaveSnapshot snapshot = ReadValidated(DecodePayload(primary.Bytes), validate, out _, primary.Bytes);
                if (snapshot != null)
                    return (revision, snapshot, primary.Modified, false);

                snapshot = ReadValidated(DecodePayload(backup.Bytes), validate, out _, backup.Bytes);
                return (revision, snapshot, backup.Modified, snapshot != null);
            }
        }

        private static (byte[] Bytes, string Revision, DateTime Modified) ReadSlotFile(string path)
        {
            var file = ReadSlotBytes(path);
            return (file.Bytes, file.Revision, file.Modified);
        }

        private readonly struct SlotBytes
        {
            internal readonly byte[] Bytes;
            internal readonly DateTime ModifiedUtc;
            private readonly bool _unavailable;

            internal SlotBytes(byte[] bytes, DateTime utc)
            {
                Bytes = bytes;
                ModifiedUtc = utc;
                _unavailable = bytes == null;
            }

            internal bool CanVerify => !_unavailable;

            internal DateTime Modified => Bytes == null ? default : ModifiedUtc.ToLocalTime();

            internal string Revision => Bytes == null ? _unavailable ? UnavailableRevision : null
                : $"{GetHash(Bytes)}:{ModifiedUtc.Ticks}";
        }

        private static SlotBytes ReadSlotBytes(string path)
        {
            if (Directory.Exists(path))
            {
                return new SlotBytes(null, default);
            }

            if (!File.Exists(path))
            {
                return default;
            }

            try
            {
                DateTime modified = File.GetLastWriteTimeUtc(path);
                byte[] bytes = ReadBounded(path);
                return new SlotBytes(bytes, modified);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return default;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Presence is enough to prevent an unconfirmed write, but it cannot identify a file for replacement.
                return new SlotBytes(null, default);
            }
        }

        internal void RecordRestoreFailure(int slot, SlotRevision revision, bool backupFailed)
        {
            lock (SlotLock)
                _failedRestores[slot] = (revision, backupFailed);
        }

        internal void ClearRestoreFailure(int slot)
        {
            lock (SlotLock)
                _failedRestores.Remove(slot);
        }

        internal void MarkPrimaryRestoreFailed(int slot, string checksum)
        {
            lock (SlotLock)
            {
                _unsavedRestoreFailures[slot] = checksum;
                string path = GetSlotPath(slot);
                try
                {
                    using var writer = OpenWriterLock(path);
                    if (ReadVerifiedPayload(path).File is { } contents && GetFileChecksum(contents) == checksum)
                    {
                        Publish(path + ".restore-failed", Utf8.GetBytes(checksum), Array.Empty<byte>());
                        _unsavedRestoreFailures.Remove(slot);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Engine.Logging.EngineLogger.LogWarning($"Unable to record restore failure for slot {slot}: {exception.Message}");
                }
            }
        }

        internal GameSaveSnapshot ReadBackup(int slot, Func<GameSaveSnapshot, bool> validate)
        {
            lock (SlotLock)
                return ReadValidated(GetSlotPath(slot) + ".bak", validate, out _, out _);
        }

        // Only immutable snapshot data and file operations cross the thread
        // boundary. The game validates the previous world between these jobs.
        internal sealed class AutoSaveWrite
        {
            internal int Slot
            {
                get; private set;
            }

            private readonly SaveSlotStore _store;
            private readonly GameSaveSnapshot _snapshot;
            private SlotRevision _revision;
            private (byte[] Header, byte[] Payload, string Checksum) _encoded;
            private readonly int[] _slots;
            private Func<GameSaveSnapshot, bool, bool> _finishPreview;
            private Task<GameSaveSnapshot> _prepare;
            private Task _publish;
            private IEnumerator<bool> _validation;
            private bool _snapshotValidated;

            internal bool PrimaryOpened
            {
                get; private set;
            }

            internal AutoSaveWrite(SaveSlotStore store, GameSaveSnapshot snapshot, int[] slots,
                Func<GameSaveSnapshot, bool, bool> finishPreview = null)
            {
                _store = store;
                _snapshot = snapshot;
                _slots = slots;
                _finishPreview = finishPreview;
                if (finishPreview == null)
                    _prepare = Task.Run(() => Prepare(_slots));
            }

            private GameSaveSnapshot Prepare(int[] slots)
            {
                // Compare the same readable progress as the menu. Keep only the best
                // candidate and let PublishPrepared verify its exact pair again under lock.
                DateTime? oldest = null;
                string previousPayload = null;
                foreach (int slot in slots)
                {
                    var (primary, backup) = _store.ReadSlotPair(slot);
                    if (!primary.CanVerify || !backup.CanVerify)
                        continue;

                    string payload = DecodePayload(primary.Bytes);
                    if (HasNewerVersion(payload))
                        continue;

                    bool readable = _store.ReadOrdinaryListEntry(primary.Bytes, payload) != null;
                    if (readable && primary.ModifiedUtc >= oldest)
                        continue;

                    string backupPayload = DecodePayload(backup.Bytes);
                    if (HasNewerVersion(backupPayload))
                        continue;

                    DateTime progress = primary.ModifiedUtc;
                    if (!readable)
                    {
                        progress = _store.ReadOrdinaryListEntry(backup.Bytes, backupPayload) != null ? backup.ModifiedUtc : default;
                        if (progress >= oldest)
                            continue;
                    }

                    Slot = slot;
                    oldest = progress;
                    _revision = new SlotRevision(primary.Revision, backup.Revision);
                    previousPayload = payload;
                    if (progress == default)
                        break;
                }

                if (_revision == null)
                    throw new InvalidDataException("No automatic save slot can be safely replaced.");

                var previous = ReadValidated(previousPayload, _ => true, out _);
                _encoded = EncodeRecord(_snapshot);
                return previous;
            }

            // Poll from Update. A reader or shutdown can instead finish both
            // stages immediately. Neither worker waits for the Unity thread.
            internal bool Finish(Func<GameSaveSnapshot, IEnumerable<bool>> validate, bool wait)
            {
                // Freeze the preview on the Unity thread before a worker can
                // serialize the snapshot. A worker must never wait for a frame.
                if (_prepare == null)
                {
                    if (!_finishPreview(_snapshot, wait))
                        return false;
                    _finishPreview = null;
                    _prepare = Task.Run(() => Prepare(_slots));
                }

                if (_publish == null)
                {
                    if (!wait && !_prepare.IsCompleted)
                        return false;

                    var previous = _prepare.GetAwaiter().GetResult();
                    if (!_snapshotValidated)
                    {
                        bool? valid = AdvanceValidation(_snapshot, validate, wait);
                        if (!valid.HasValue)
                            return false;
                        if (!valid.Value)
                            throw new InvalidDataException("Cannot write an invalid save snapshot.");
                        _snapshotValidated = true;
                        // Each validation starts its own frame budget. Do not spend both
                        // in one Update. A synchronous flush still drains both stages.
                        if (!wait && previous != null)
                            return false;
                    }

                    bool? rotateBackup = previous == null ? false : AdvanceValidation(previous, validate, wait);
                    if (!rotateBackup.HasValue)
                        return false;
                    _publish = Task.Run(() => PublishPrepared(rotateBackup.Value));
                }

                if (!wait && !_publish.IsCompleted)
                    return false;
                _publish.GetAwaiter().GetResult();
                return true;
            }

            // Null means the current batch exhausted its frame budget.
            private bool? AdvanceValidation(GameSaveSnapshot snapshot, Func<GameSaveSnapshot, IEnumerable<bool>> validate, bool wait)
            {
                _validation ??= validate(snapshot).GetEnumerator();
                bool valid = true;
                while (_validation.MoveNext())
                {
                    valid = _validation.Current;
                    if (!valid)
                        break;
                    if (!wait)
                        return null;
                }

                _validation.Dispose();
                _validation = null;
                return valid;
            }

            private void PublishPrepared(bool primaryValid)
            {
                lock (SlotLock)
                {
                    string path = _store.GetSlotPath(Slot);
                    Directory.CreateDirectory(_store._variantRoot);
                    using var writer = OpenWriterLock(path);
                    var primary = ReadSlotBytes(path);
                    var backup = ReadSlotBytes(path + ".bak");
                    if (!_revision.Matches(primary.Revision, backup.Revision))
                        throw new IOException("Automatic save slot changed during preparation.");

                    bool rotate = primaryValid && !_store.ShouldPreserveBackup(Slot, path, primary.Bytes);
                    if (rotate)
                        Publish(path + ".bak", primary.Bytes, Array.Empty<byte>(), modifiedUtc: primary.ModifiedUtc);

                    Publish(path, _encoded.Header, _encoded.Payload, () => PrimaryOpened = true, replaceExisting: _revision.Occupied);
                    UpdateDisplayPreview(path, _encoded.Checksum, _snapshot.FullPreview, rotate);
                    _store.RememberIdentity(_encoded.Checksum, _snapshot);
                    _store._unsavedRestoreFailures.Remove(Slot);
                }
            }
        }

        internal bool Write(int slot, GameSaveSnapshot snapshot, Func<GameSaveSnapshot, bool> validate,
            bool replaceExisting = true, SlotRevision expectedRevision = null, bool allowOverwriteCorrupt = true,
            Action onPrimaryOpened = null)
        {
            if (validate == null)
                throw new ArgumentNullException(nameof(validate));
            if (snapshot == null || !validate(snapshot))
                throw new InvalidDataException("Cannot write an invalid save snapshot.");

            return WriteRecord(slot, snapshot, validate, replaceExisting, expectedRevision, allowOverwriteCorrupt, onPrimaryOpened);
        }

        private static (byte[] Header, byte[] Payload, string Checksum) EncodeRecord(object record)
        {
            // Indentation alone can push late PAL3A saves with thousands of scene objects past 16 MiB.
            byte[] payload = Utf8.GetBytes(JsonConvert.SerializeObject(record, Formatting.None, JsonSettings));
            if (payload.Length + HeaderPrefix.Length + HashLength + 1 > MaximumFileBytes)
                throw new InvalidDataException("Save exceeds the file size limit.");
            string checksum = GetHash(payload);
            return (Utf8.GetBytes(HeaderPrefix + checksum + "\n"), payload, checksum);
        }

        private bool WriteRecord(int slot, object record, Func<GameSaveSnapshot, bool> validate,
            bool replaceExisting, SlotRevision expectedRevision, bool allowOverwriteCorrupt, Action onPrimaryOpened = null)
        {
            // An empty slot is a create-only request, even if another writer appears during the flush.
            if (expectedRevision is { Occupied: false })
                replaceExisting = false;
            var (header, payload, checksum) = EncodeRecord(record);
            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                Directory.CreateDirectory(_variantRoot);
                using var writer = OpenWriterLock(path);
                string backup = path + ".bak";
                if (!replaceExisting && !IsSlotEmpty(path))
                    return false;

                // Validate the same bytes that passed the revision check.
                var primary = ReadSlotBytes(path);
                var secondary = ReadSlotBytes(backup);
                if (expectedRevision != null &&
                    (!expectedRevision.CanVerify || !expectedRevision.Matches(primary.Revision, secondary.Revision)))
                    return false;

                string primaryPayload = DecodePayload(primary.Bytes);
                string backupPayload = DecodePayload(secondary.Bytes);
                GameSaveSnapshot primarySnapshot = ReadValidated(primaryPayload, validate, out bool newerPrimary);
                bool primaryValid = primarySnapshot != null;
                // A valid primary already determines the selected source and
                // backup rotation. Still protect future versions in either file.
                bool needBackup = !primaryValid;
#if PAL3A
                needBackup |= slot == SaveManager.CompletionSaveSlotIndex;
#endif
                bool backupValid = false;
                bool newerBackup;
                if (needBackup)
                    backupValid = ReadValidated(backupPayload, validate, out newerBackup) != null;
                else
                    newerBackup = HasNewerVersion(backupPayload);
#if PAL3A
                if (slot == SaveManager.CompletionSaveSlotIndex)
                {
                    if (!primaryValid && CompletionSnapshotValidator != null)
                        primaryValid = ReadValidated(primaryPayload, CompletionSnapshotValidator, out _) != null;
                    if (!backupValid && CompletionSnapshotValidator != null)
                        backupValid = ReadValidated(backupPayload, CompletionSnapshotValidator, out _) != null;
                    primaryValid |= ReadOriginalCompletion(primaryPayload) != null;
                    backupValid |= ReadOriginalCompletion(backupPayload) != null;
                }
#endif
                if (newerPrimary || newerBackup)
                    throw new InvalidDataException("Cannot replace a save written by a newer version.");

                if (expectedRevision?.AcceptsSource(primaryValid, backupValid) == false)
                    return false;

                if (!allowOverwriteCorrupt && !primaryValid && !backupValid &&
                    (File.Exists(path) || File.Exists(backup)))
                    throw new InvalidDataException("Cannot replace a corrupt or unreadable save slot.");

                // Keep the backup if the primary failed validation or scene restoration.
                bool rotateBackup = primaryValid && !ShouldPreserveBackup(slot, path, primary.Bytes);
#if PAL3A
                // FINISH can fail after slot 98 commits. An identical import is
                // already complete. In-game saves must still open the primary to
                // publish archive history, but need not displace a valid backup.
                if (slot == SaveManager.CompletionSaveSlotIndex && primaryValid && GetFileChecksum(primary.Bytes) == checksum)
                {
                    if (record is OriginalCompletionRecord)
                        return true;
                    if (backupValid && primarySnapshot?.CompletionSave == true)
                        rotateBackup = false;
                }
#endif
                string backupOnReplace = null;
                if (rotateBackup)
                {
#if PAL3A
                    // A legacy ordinary save in slot 98 may have the only usable
                    // completion in its backup. Defer rotation until the new primary commits.
                    if (slot == SaveManager.CompletionSaveSlotIndex && primarySnapshot is { CompletionSave: false } && backupValid)
                        backupOnReplace = backup;
                    else
#endif
                        Publish(backup, primary.Bytes, Array.Empty<byte>(), modifiedUtc: primary.ModifiedUtc);
                }

                Publish(path, header, payload, onPrimaryOpened, replaceExisting, backupOnReplace);
                UpdateDisplayPreview(path, checksum, (record as GameSaveSnapshot)?.FullPreview, rotateBackup);
                if (record is GameSaveSnapshot saved)
                    RememberIdentity(checksum, saved);
                _unsavedRestoreFailures.Remove(slot);
                return true;
            }
        }

        internal DeleteOutcome Delete(int slot, Func<GameSaveSnapshot, bool> validate, SlotRevision expectedRevision)
        {
            if (validate == null)
                throw new ArgumentNullException(nameof(validate));
            if (expectedRevision == null)
                throw new ArgumentNullException(nameof(expectedRevision));

            string path = GetSlotPath(slot);
            if (!expectedRevision.CanVerify)
                return DeleteOutcome.Unverifiable;
            if (!expectedRevision.Occupied)
                return DeleteOutcome.NotOccupied;

            lock (SlotLock)
            {
                if (!Directory.Exists(_variantRoot))
                    return DeleteOutcome.SlotChanged;

                using var writer = OpenWriterLock(path);
                string backup = path + ".bak";
                string marker = path + ".restore-failed";

                var primaryState = ReadSlotFile(path);
                var backupState = ReadSlotFile(backup);
                if (!expectedRevision.Matches(primaryState.Revision, backupState.Revision))
                    return DeleteOutcome.SlotChanged;

                string primaryPayload = DecodePayload(primaryState.Bytes);
                string backupPayload = DecodePayload(backupState.Bytes);
                GameSaveSnapshot primarySnapshot = ReadValidated(primaryPayload, validate, out bool newerPrimary);
                GameSaveSnapshot backupSnapshot = ReadValidated(backupPayload, validate, out bool newerBackup);
                if (newerPrimary || newerBackup)
                    return DeleteOutcome.ProtectedNewerVersion;
#if PAL3A
                if (slot == SaveManager.CompletionSaveSlotIndex &&
                    (IsProtectedCompletion(primaryPayload, primarySnapshot) || IsProtectedCompletion(backupPayload, backupSnapshot)))
                    return DeleteOutcome.ProtectedCompletion;
#endif
                if (!expectedRevision.AcceptsSource(primarySnapshot != null, backupSnapshot != null))
                    return DeleteOutcome.SlotChanged;
                if (primarySnapshot == null && backupSnapshot == null)
                    return DeleteOutcome.ProtectedCorrupt;

                var staged = new List<(string Original, string Staged)>(3);
                try
                {
                    StageForDelete(path, staged);
                    StageForDelete(backup, staged);
                    StageForDelete(marker, staged);
                }
                catch
                {
                    RollbackStagedDeletes(staged);
                    throw;
                }

                _unsavedRestoreFailures.Remove(slot);
                CleanupStagedDeletes(staged);
                UpdateDisplayPreview(path, null, null, false);
                return DeleteOutcome.Deleted;
            }
        }

#if PAL3A
        private bool IsProtectedCompletion(string payload, GameSaveSnapshot snapshot) =>
            snapshot?.CompletionSave == true || ReadOriginalCompletion(payload) != null ||
            CompletionSnapshotValidator != null &&
            ReadValidated(payload, CompletionSnapshotValidator, out _)?.CompletionSave == true;
#endif

        private static void StageForDelete(string path, List<(string Original, string Staged)> staged)
        {
            if (!File.Exists(path))
                return;

            string stagedPath = path + $".{Guid.NewGuid():N}.del.tmp";
            File.Move(path, stagedPath);
            staged.Add((path, stagedPath));
        }

        private static void RollbackStagedDeletes(List<(string Original, string Staged)> staged)
        {
            for (int i = staged.Count - 1; i >= 0; i--)
            {
                (string original, string temp) = staged[i];
                try
                {
                    if (File.Exists(temp) && !File.Exists(original))
                        File.Move(temp, original);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original staging error when rollback fails.
                }
            }
        }

        private static void CleanupStagedDeletes(List<(string Original, string Staged)> staged)
        {
            for (int i = 0; i < staged.Count; i++)
            {
                try
                {
                    File.Delete(staged[i].Staged);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Engine.Logging.EngineLogger.LogWarning(
                        $"Unable to remove temporary deleted save file {staged[i].Staged}: {exception.Message}");
                }
            }
        }

        private static FileStream OpenWriterLock(string path)
        {
            var writer = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            try
            {
                // Unity's POSIX sharing flags coordinate handles only within one process.
                writer.Lock(0, 1);
                return writer;
            }
            catch
            {
                writer.Dispose();
                throw;
            }
        }

        private bool ShouldPreserveBackup(int slot, string path, byte[] primary)
        {
            if (_unsavedRestoreFailures.TryGetValue(slot, out string checksum) && GetFileChecksum(primary) == checksum)
                return true;

            try
            {
                using var stream = File.OpenRead(path + ".restore-failed");
                using var reader = new BinaryReader(stream);
                byte[] marker = reader.ReadBytes(HashLength + 1);
                return marker.Length == HashLength &&
                    marker.AsSpan().SequenceEqual(primary.AsSpan(HeaderPrefix.Length, HashLength));
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        private static string GetFileChecksum(byte[] bytes) => Utf8.GetString(bytes, HeaderPrefix.Length, HashLength);

        private static void Publish(string path, byte[] bytes, byte[] payload, Action onOpened = null,
            bool replaceExisting = true, string backupOnReplace = null, DateTime? modifiedUtc = null)
        {
            string temporaryPath = path + $".{Guid.NewGuid():N}.tmp";
            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    // Native Archive.Save publishes memory only after its
                    // output opens, before the first write. This optional hook
                    // must only install already prepared data synchronously.
                    // Backup/marker/maintenance publications omit the hook.
                    onOpened?.Invoke();
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Write(payload, 0, payload.Length);
                    stream.Flush(flushToDisk: true);
                }

                // A rotated backup must retain the time of the progress it contains.
                if (modifiedUtc.HasValue)
                    File.SetLastWriteTimeUtc(temporaryPath, modifiedUtc.Value);

                // A non-cooperating writer may have created the target during the flush.
                if (!replaceExisting && !IsSlotEmpty(path))
                    throw new IOException("The selected save slot is no longer empty.");
                if (replaceExisting && File.Exists(path))
                {
                    // Unity can move the old primary before installing its replacement.
                    // Leave the existing backup in place across both steps.
                    string previous = backupOnReplace == null ? null : temporaryPath + ".previous";
                    File.Replace(temporaryPath, path, previous);
                    if (previous != null)
                    {
                        try
                        {
                            File.Replace(previous, backupOnReplace, null);
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            // The primary is committed. Retain the previous save for recovery.
                            Engine.Logging.EngineLogger.LogWarning($"Unable to rotate save backup from {previous}: {exception.Message}");
                        }
                    }
                }
                else
                    File.Move(temporaryPath, path);
            }
            finally
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original publication error when cleanup fails.
                }
            }
        }

        internal static byte[] ReadBounded(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new BinaryReader(stream);
            long length = stream.Length;
            if (length > MaximumFileBytes)
                throw new InvalidDataException("Save exceeds the file size limit.");

            byte[] bytes = reader.ReadBytes((int)length);
            if (bytes.Length != length || stream.ReadByte() != -1)
                throw new InvalidDataException("Save size changed during read.");

            return bytes;
        }

        internal static byte[] ReadBounded(Func<byte[], int, int> read, int maximumBytes = MaximumFileBytes)
        {
            if (maximumBytes is <= 0 or > MaximumFileBytes)
                throw new ArgumentOutOfRangeException(nameof(maximumBytes));
            using var data = new MemoryStream();
            var buffer = new byte[ReadBufferSize];
            while (true)
            {
                int remaining = maximumBytes - (int)data.Length;
                int count = read(buffer, Math.Min(buffer.Length, remaining + 1));
                if (count == 0)
                    return data.ToArray();
                if (count > remaining)
                    throw new InvalidDataException("Save exceeds the file size limit.");
                data.Write(buffer, 0, count);
            }
        }

        private static (string Payload, byte[] File) ReadVerifiedPayload(string path)
        {
            if (!File.Exists(path))
                return default;

            try
            {
                byte[] bytes = ReadBounded(path);
                string payload = DecodePayload(bytes);
                return payload == null ? default : (payload, bytes);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                DecoderFallbackException)
            {
                return default;
            }
        }

        internal static GameSaveSnapshot ReadImportedSnapshot(byte[] bytes, Func<GameSaveSnapshot, bool> validate)
        {
            if (bytes == null || bytes.Length > MaximumFileBytes)
                return null;
            try
            {
                return ReadValidated(DecodePayload(bytes), validate, out _, bytes);
            }
            catch (Exception exception) when (exception is NullReferenceException or ArgumentException)
            {
                return null;
            }
        }

        private static string DecodePayload(byte[] bytes)
        {
            int headerLength = HeaderPrefix.Length + HashLength + 1;
            if (bytes == null || bytes.Length <= headerLength)
                return null;

            try
            {
                string header = Utf8.GetString(bytes, 0, headerLength);
                if (string.Equals(header, HeaderPrefix + GetHash(bytes, headerLength) + "\n", StringComparison.Ordinal))
                    return Utf8.GetString(bytes, headerLength, bytes.Length - headerLength);
            }
            catch (DecoderFallbackException)
            {
                // A corrupt file can still be matched by its raw contents for overwrite confirmation.
            }

            return null;
        }

        private static bool HasNewerVersion(string payload)
        {
            if (payload == null)
                return false;

            // Probe only the envelope metadata before applying the current schema's depth limit.
            using var reader = new JsonTextReader(new StringReader(payload)) { MaxDepth = null, DateParseHandling = DateParseHandling.None };
            try
            {
                while (reader.Read())
                {
                    if (reader.Depth != 1 || reader.TokenType != JsonToken.PropertyName ||
                        !string.Equals((string)reader.Value, nameof(GameSaveSnapshot.Version), StringComparison.OrdinalIgnoreCase))
                        continue;

                    return reader.Read() && reader.TokenType == JsonToken.Integer &&
                        long.TryParse(Convert.ToString(reader.Value, CultureInfo.InvariantCulture),
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out long version) &&
                        version > GameSaveSnapshot.LatestSupportedVersion;
                }
            }
            catch (JsonException)
            {
                // A malformed payload with no readable version is not a newer save.
            }

            return false;
        }

        private static GameSaveSnapshot ReadValidated(string path, Func<GameSaveSnapshot, bool> validate,
            out byte[] file, out bool newerVersion)
        {
            (string payload, byte[] contents) = ReadVerifiedPayload(path);
            GameSaveSnapshot snapshot = ReadValidated(payload, validate, out newerVersion);
            file = snapshot == null ? null : contents;
            return snapshot;
        }

        private static GameSaveSnapshot ReadValidated(string payload, Func<GameSaveSnapshot, bool> validate,
            out bool newerVersion, byte[] previewSource = null)
        {
            var snapshot = ReadValidatedRecord(payload, validate, out newerVersion);
            if (snapshot != null && previewSource != null)
                snapshot.PreviewKey = GetFileChecksum(previewSource);
            return snapshot;
        }

        private static bool ValidateRecord<T>(T snapshot, Func<T, bool> validate)
        {
            try
            {
                return validate(snapshot);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                JsonException or DecoderFallbackException or OverflowException)
            {
                return false;
            }
        }

        private static T ReadValidatedRecord<T>(string payload, Func<T, bool> validate, out bool newerVersion) where T : class
        {
            newerVersion = HasNewerVersion(payload);
            if (payload == null || newerVersion)
                return null;

            try
            {
                using var json = new JsonTextReader(new StringReader(payload))
                {
                    MaxDepth = JsonSettings.MaxDepth,
                    DateParseHandling = DateParseHandling.None,
                };
                var token = JObject.Load(json, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error,
                });
                if (json.Read())
                    return null;

                var snapshot = token.ToObject<T>(JsonSerializer.Create(JsonSettings));
                if (!ValidateRecord(snapshot, validate))
                    return null;

                return snapshot;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or
                JsonException or DecoderFallbackException or OverflowException)
            {
                return null;
            }
        }

        private static string GetHash(byte[] bytes, int offset = 0)
        {
            using var sha256 = SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(bytes, offset, bytes.Length - offset)).Replace("-", string.Empty);
        }
    }
}
