// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;

    internal sealed partial class SaveSlotStore
    {
        internal sealed class OriginalImportResult
        {
            internal int Imported;
            internal int Duplicates;
            internal readonly List<GameSaveSnapshot> ImportedSnapshots = new();
            internal string Error;
#if PAL3A
            internal bool ImportedCompletion;
#endif

            internal string Message => Error ?? $"已导入 {Imported} 个存档，跳过 {Duplicates} 个重复存档。";
        }

#if PAL3A
        // Used on the import worker as well as the main thread. Only the immutable task definitions are needed.
        internal Func<GameSaveSnapshot, GameSaveSnapshot> ResolveOriginalTasks
        {
            get; set;
        }
#endif

        private bool SameOriginal(GameSaveSnapshot first, GameSaveSnapshot second,
            Dictionary<GameSaveSnapshot, string> progressHashes)
        {
            if (first.OriginalArchiveSha256 != null && second.OriginalArchiveSha256 != null)
                // An older import cannot suppress a
                // newly recovered field, but an equal or newer copy covers it.
                // The hash-only ImportIdentity check below is just a prefilter.
                return first.OriginalArchiveSha256 == second.OriginalArchiveSha256 &&
                    first.OriginalImportRevision >= second.OriginalImportRevision;
            if (first.Money != second.Money || first.City != second.City || first.Scene != second.Scene)
                return false;
            // Serialize each legacy slot or candidate at most once per import,
            // independent of how many other archives it is compared against.
            string ProgressHash(GameSaveSnapshot save)
            {
                if (progressHashes.TryGetValue(save, out string cached))
                    return cached;
                // A shared .save already has script IDs. A matching old ARC slot may still contain row indices.
#if PAL3A
                var value = JObject.FromObject(ResolveOriginalTasks?.Invoke(save) ?? save);
#elif PAL3
                var value = JObject.FromObject(save);
                // Shared .save files have no ARC hash. Compare the same chest
                // state that would be restored, without changing either input.
                if (value[nameof(GameSaveSnapshot.World)] is JArray world)
                {
                    for (int i = 0; i < world.Count; i++)
                    {
                        var state = save.World[i].State;
                        var restored = state.ResolveLegacyRareChest();
                        if (!ReferenceEquals(restored, state))
                            world[i][nameof(SavedSceneObject.State)] = JObject.FromObject(restored);
                    }
                }
#endif
                // Object keys are sorted below, but the inventory's native order is part of the save.
                if (save.Items != null)
                    value[nameof(GameSaveSnapshot.Items)] = new JArray(save.Items.Select(item => new JArray(item.Key, item.Value)));
                value.Remove(nameof(GameSaveSnapshot.Screenshot));
                value.Remove(nameof(GameSaveSnapshot.OriginalArchiveSha256));
                value.Remove(nameof(GameSaveSnapshot.OriginalImportRevision));
                JToken Canonical(JToken token)
                {
                    if (token is JObject obj)
                        return new JObject(obj.Properties().OrderBy(property => property.Name, StringComparer.Ordinal)
                            .Select(property => new JProperty(property.Name, Canonical(property.Value))));
                    if (token is JArray array)
                        return new JArray(array.Select(Canonical));
                    return token.DeepClone();
                }
                string hash = OriginalSaveFolder.Hash(Encoding.UTF8.GetBytes(Canonical(value).ToString(Formatting.None)));
                progressHashes.Add(save, hash);
                return hash;
            }
            return ProgressHash(first) == ProgressHash(second);
        }

        internal bool ContainsOriginal(GameSaveSnapshot snapshot, Func<GameSaveSnapshot, bool> validate)
        {
            lock (SlotLock)
            {
                var progressHashes = new Dictionary<GameSaveSnapshot, string>();
                return ManualSnapshots(new[] { snapshot }, validate).Any(existing => SameOriginal(existing, snapshot, progressHashes));
            }
        }

        // A negative filter only. A possible match must still pass normal snapshot
        // validation, including the primary-before-backup rule, and SameOriginal.
        [UnityEngine.Scripting.Preserve]
        private sealed class ImportIdentity
        {
            [JsonProperty] public string OriginalArchiveSha256;
            [JsonProperty] public string City;
            [JsonProperty] public string Scene;
            [JsonProperty] public int Money;

            internal bool CouldMatch(GameSaveSnapshot other)
            {
                if (other == null)
                    return false;
                if (OriginalArchiveSha256 != null && other.OriginalArchiveSha256 != null)
                    return OriginalArchiveSha256 == other.OriginalArchiveSha256;
                return Money == other.Money && City == other.City && Scene == other.Scene;
            }
        }

        private readonly Dictionary<string, ImportIdentity> _importIdentities = new();

        private void RememberIdentity(string checksum, GameSaveSnapshot saved) =>
            RememberIdentity(checksum, new ImportIdentity
            {
                OriginalArchiveSha256 = saved.OriginalArchiveSha256,
                City = saved.City,
                Scene = saved.Scene,
                Money = saved.Money,
            });

        private void RememberIdentity(string checksum, ImportIdentity identity)
        {
            if (_importIdentities.Count >= 2 * ManualSlotCount)
                _importIdentities.Clear();
            _importIdentities[checksum] = identity;
        }

        // A cached checksum can rule out a file, never establish a duplicate.
        // Invalid data with the same header cannot produce a valid match either.
        private static string ImportHeader(string path)
        {
            if (!File.Exists(path))
                return null;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var binary = new BinaryReader(stream);
                int length = HeaderPrefix.Length + HashLength + 1;
                byte[] header = binary.ReadBytes(length);
                return header.Length == length ? GetFileChecksum(header) : UnavailableRevision;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return UnavailableRevision;
            }
        }

        private bool ExcludesImport(string checksum, IReadOnlyList<GameSaveSnapshot> candidates) =>
            checksum == null || (_importIdentities.TryGetValue(checksum, out var known) && !candidates.Any(known.CouldMatch));

        private bool CouldMatchImport(string path, IReadOnlyList<GameSaveSnapshot> candidates)
        {
            string checksum = ImportHeader(path);
            if (ExcludesImport(checksum, candidates))
                return false;
            if (checksum == UnavailableRevision || _importIdentities.ContainsKey(checksum))
                return true;

            var file = ReadVerifiedPayload(path);
            return CouldMatchPayload(file.File, file.Payload, candidates);
        }

        private bool CouldMatchPayload(byte[] bytes, string payload, IReadOnlyList<GameSaveSnapshot> candidates)
        {
            if (payload == null)
                return false;
            string checksum = GetFileChecksum(bytes);
            lock (SlotLock)
            {
                if (_importIdentities.TryGetValue(checksum, out ImportIdentity known))
                    return candidates.Any(known.CouldMatch);
            }
            try
            {
                using var reader = new JsonTextReader(new StringReader(payload))
                {
                    MaxDepth = JsonSettings.MaxDepth,
                    DateParseHandling = DateParseHandling.None,
                };
                var serializer = new JsonSerializer { MetadataPropertyHandling = MetadataPropertyHandling.Ignore };
                var identity = serializer.Deserialize<ImportIdentity>(reader);
                if (identity == null)
                    return true;
                lock (SlotLock)
                {
                    RememberIdentity(checksum, identity);
                }
                return candidates.Any(identity.CouldMatch);
            }
            catch (Exception exception) when (exception is JsonException or OverflowException or FormatException or ArgumentException)
            {
                return true;
            }
        }

        private IEnumerable<GameSaveSnapshot> ManualSnapshots(IReadOnlyList<GameSaveSnapshot> candidates,
            Func<GameSaveSnapshot, bool> validate)
        {
            if (candidates.Count == 0)
                yield break;

            for (int slot = 1; slot <= ManualSlotCount; slot++)
            {
                if (!SaveManager.IsManualSaveSlot(slot))
                    continue;
                string path = GetSlotPath(slot);
                if (!CouldMatchImport(path, candidates) && !CouldMatchImport(path + ".bak", candidates))
                    continue;
                GameSaveSnapshot snapshot = ReadPreview(slot, validate).Snapshot;
                if (snapshot != null)
                    yield return snapshot;
            }
        }

        internal OriginalImportResult ImportOriginalBatch(IReadOnlyList<GameSaveSnapshot> snapshots,
            Func<GameSaveSnapshot, bool> validate
#if PAL3A
            , IReadOnlyList<OriginalCompletionRecord> completions = null
#endif
        )
        {
            lock (SlotLock)
            {
                if (snapshots.Any(snapshot => snapshot == null || !validate(snapshot)))
                    return new OriginalImportResult { Error = "存档校验失败，未导入任何存档。" };
                var plan = PlanImports(snapshots, ManualSnapshots(snapshots, validate).ToList());
                return CommitImports(plan, validate, null
#if PAL3A
                    , completions
#endif
                );
            }
        }

        private sealed class ImportPlan
        {
            internal readonly OriginalImportResult Result = new();
            internal readonly List<GameSaveSnapshot> Pending = new();
        }

        private ImportPlan PlanImports(IReadOnlyList<GameSaveSnapshot> snapshots, List<GameSaveSnapshot> known,
            HashSet<GameSaveSnapshot> duplicates = null)
        {
            var plan = new ImportPlan();
            var progressHashes = new Dictionary<GameSaveSnapshot, string>();
            foreach (GameSaveSnapshot snapshot in snapshots)
            {
                if (duplicates?.Contains(snapshot) == true)
                {
                    plan.Result.Duplicates++;
                    continue;
                }
                GameSaveSnapshot duplicate = known.FirstOrDefault(existing => SameOriginal(existing, snapshot, progressHashes));
                if (duplicate != null)
                {
                    if (duplicate.Screenshot == null && plan.Pending.Contains(duplicate))
                        duplicate.Screenshot = snapshot.Screenshot;
                    plan.Result.Duplicates++;
                    continue;
                }
                known.Add(snapshot);
                plan.Pending.Add(snapshot);
            }
            return plan;
        }

        // Do not retain the world state of every matching slot. MoveNext runs on a
        // worker and hands one primary at a time to the Unity validation context.
        private IEnumerable<(int Slot, GameSaveSnapshot Primary, string Backup)> ScanImportSlots(
            IReadOnlyList<GameSaveSnapshot> snapshots, Dictionary<int, SlotRevision> revisions, Dictionary<int, SlotRevision> excluded)
        {
            if (snapshots.Count == 0)
                yield break;
            for (int slot = 1; slot <= ManualSlotCount; slot++)
            {
                if (!SaveManager.IsManualSaveSlot(slot))
                    continue;
                string path = GetSlotPath(slot);
                SlotBytes primary;
                SlotBytes backup;
                lock (SlotLock)
                {
                    // Skip both files only as a pair. A matching backup still requires
                    // full validation of the primary, even when its own header differs.
                    string firstHeader = ImportHeader(path);
                    string secondHeader = ImportHeader(path + ".bak");
                    if (ExcludesImport(firstHeader, snapshots) && ExcludesImport(secondHeader, snapshots))
                    {
                        excluded.Add(slot, new SlotRevision(firstHeader, secondHeader));
                        continue;
                    }
                    primary = ReadSlotBytes(path);
                    backup = ReadSlotBytes(path + ".bak");
                }

                revisions.Add(slot, new SlotRevision(primary.Revision, backup.Revision));
                if (primary.Bytes == null && backup.Bytes == null)
                    continue;
                string first = DecodePayload(primary.Bytes);
                string second = DecodePayload(backup.Bytes);
                if (CouldMatchPayload(primary.Bytes, first, snapshots) || CouldMatchPayload(backup.Bytes, second, snapshots))
                    yield return (slot, ReadValidated(first, _ => true, out _), second);
                else
                    yield return default;
            }
        }

        // Full hashes are verified off-thread. Recheck the file metadata under the
        // writer lock to catch a publication in the final handoff to Unity.
        private static (long Length, long Modified) ImportStamp(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? (file.Length, file.LastWriteTimeUtc.Ticks) : (-1L, 0L);
        }

        private bool VerifyImportSlot(int slot, SlotRevision expected, Dictionary<string, (long, long)> stamps)
        {
            string path = GetSlotPath(slot);
            string backup = path + ".bak";
            SlotBytes primary;
            SlotBytes secondary;
            lock (SlotLock)
            {
                stamps.Add(path, ImportStamp(path));
                stamps.Add(backup, ImportStamp(backup));
                primary = ReadSlotBytes(path);
                secondary = ReadSlotBytes(backup);
            }
            return expected.Matches(primary.Revision, secondary.Revision);
        }

        private int[] FreeImportSlots() => Enumerable.Range(1, ManualSlotCount).Where(SaveManager.IsManualSaveSlot)
            .Where(slot => GetVisibleSlotPath(slot) == null && !Directory.Exists(GetSlotPath(slot)) &&
                !Directory.Exists(GetSlotPath(slot) + ".bak")).ToArray();

        internal async Task<OriginalImportResult> ImportOriginalBatchAsync(IReadOnlyList<GameSaveSnapshot> snapshots,
            Func<GameSaveSnapshot, bool> validate, Func<bool> canCommit
#if PAL3A
            , IReadOnlyList<OriginalCompletionRecord> completions = null
#endif
            , Func<GameSaveSnapshot, Task<bool>> validateAsync = null)
        {
            Task<bool> ValidateAsync(GameSaveSnapshot save) => validateAsync != null
                ? validateAsync(save) : Task.FromResult(ValidateRecord(save, validate));

            var cancelled = new OriginalImportResult { Error = "游戏状态已变化，请重新选择存档。" };
            var changed = new OriginalImportResult { Error = "存档槽已发生变化，请重新选择存档。" };
            if (!canCommit())
                return cancelled;
            var revisions = new Dictionary<int, SlotRevision>();
            var excluded = new Dictionary<int, SlotRevision>();
            var duplicates = new HashSet<GameSaveSnapshot>();
            var sources = new HashSet<int>();
            var hashes = new Dictionary<GameSaveSnapshot, string>();
            using (var scan = ScanImportSlots(snapshots, revisions, excluded).GetEnumerator())
            {
                while (await Task.Run(scan.MoveNext))
                {
                    if (!canCommit())
                        return cancelled;
                    var (slot, existing, backup) = scan.Current;
                    if (existing == null || !await ValidateAsync(existing))
                    {
                        if (!canCommit())
                            return cancelled;
                        if (backup == null)
                            continue;
                        existing = await Task.Run(() => ReadValidated(backup, _ => true, out _));
                        if (!canCommit())
                            return cancelled;
                        if (existing == null || !await ValidateAsync(existing))
                            continue;
                    }

                    if (!canCommit())
                        return cancelled;
                    await Task.Run(() =>
                    {
                        foreach (GameSaveSnapshot candidate in snapshots)
                        {
                            if (candidate != null && !duplicates.Contains(candidate) && SameOriginal(existing, candidate, hashes))
                            {
                                duplicates.Add(candidate);
                                sources.Add(slot);
                            }
                        }
                        hashes.Remove(existing);
                    });
                    if (!canCommit())
                        return cancelled;
                    if (duplicates.Count == snapshots.Count)
                        break;
                }
            }

            foreach (var snapshot in snapshots)
            {
                if (!canCommit())
                    return cancelled;
                if (snapshot == null || !await ValidateAsync(snapshot))
                {
                    if (!canCommit())
                        return cancelled;
                    return new OriginalImportResult { Error = "存档校验失败，未导入任何存档。" };
                }
                await Task.Yield();
            }

            if (!canCommit())
                return cancelled;
            ImportPlan plan = await Task.Run(() => PlanImports(snapshots, new List<GameSaveSnapshot>(), duplicates));
            if (!canCommit())
                return cancelled;
            // Even a skip-only result depends on the matching slots still existing.
            // Only imports that will publish new manual saves depend on the other slots.
            if (plan.Pending.Count == 0)
            {
                revisions = sources.ToDictionary(slot => slot, slot => revisions[slot]);
                excluded.Clear();
            }

            int capacity = FreeImportSlots().Length;
            if (plan.Pending.Count > capacity)
                return InsufficientCapacity(plan, capacity);

            // Stage one file at a time. Until the final commit these temporary files
            // are invisible to readers and can be discarded on cancellation.
            var staged = new List<(string Path, string Checksum)>();
            try
            {
                foreach (GameSaveSnapshot pending in plan.Pending)
                {
                    string temporary = Path.Combine(_variantRoot, $".import-{Guid.NewGuid():N}.tmp");
                    string checksum = await Task.Run(() =>
                    {
                        var record = EncodeRecord(pending);
                        Directory.CreateDirectory(_variantRoot);
                        Publish(temporary, record.Header, record.Payload);
                        return record.Checksum;
                    });
                    staged.Add((temporary, checksum));
                    if (!canCommit())
                        return cancelled;
                }

                var stamps = new Dictionary<string, (long, long)>();
                foreach (var entry in revisions)
                {
                    if (entry.Value.Occupied && !await Task.Run(() => VerifyImportSlot(entry.Key, entry.Value, stamps)))
                        return changed;
                    if (!canCommit())
                        return cancelled;
                }
                lock (SlotLock)
                {
                    if (stamps.Any(stamp => ImportStamp(stamp.Key) != stamp.Value) ||
                        revisions.Any(entry => !entry.Value.Occupied && GetVisibleSlotPath(entry.Key) != null))
                        return changed;
                    foreach (var entry in excluded)
                    {
                        string path = GetSlotPath(entry.Key);
                        if (!entry.Value.Matches(ImportHeader(path), ImportHeader(path + ".bak")))
                            return changed;
                    }
                    return CommitImports(plan, validate, staged
#if PAL3A
                        , completions
#endif
                    );
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                plan.Result.Error = $"导入准备失败，未导入任何存档：{exception.Message}";
                return plan.Result;
            }
            finally
            {
                foreach (var file in staged)
                {
                    try
                    {
                        File.Delete(file.Path);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        // Unpublished temporary files are never considered for loading.
                    }
                }
            }
        }

        private static OriginalImportResult InsufficientCapacity(ImportPlan plan, int capacity)
        {
            plan.Result.Error = $"存档槽不足：需要 {plan.Pending.Count} 个空闲槽位，当前只有 {capacity} 个。未导入任何存档。";
            return plan.Result;
        }

        private bool PublishNewImport(int slot, (string Path, string Checksum) temporary, GameSaveSnapshot snapshot)
        {
            string path = GetSlotPath(slot);
            using var writer = OpenWriterLock(path);
            if (File.Exists(path) || File.Exists(path + ".bak") || Directory.Exists(path) || Directory.Exists(path + ".bak"))
                return false;
            File.Move(temporary.Path, path);
            RememberIdentity(temporary.Checksum, snapshot);
            _unsavedRestoreFailures.Remove(slot);
            return true;
        }

        private OriginalImportResult CommitImports(ImportPlan plan, Func<GameSaveSnapshot, bool> validate, List<(string Path, string Checksum)> staged
#if PAL3A
            , IReadOnlyList<OriginalCompletionRecord> completions
#endif
        )
        {
            var result = plan.Result;
            var pending = plan.Pending;
#if PAL3A
            OriginalCompletionRecord pendingCompletion = null;
            // Match the inheritance screen. A valid ordinary save in legacy
            // slot 98 must not hide a completion backup during duplicate checks.
            var completionPreview = completions is { Count: > 0 }
                ? ReadCompletionPreview(CompletionSnapshotValidator ?? (save => save.CompletionSave && validate(save)))
                : default;
            OriginalCompletionRecord existingCompletion = completionPreview.Original;
            if (existingCompletion == null && completionPreview.Snapshot?.CompletionSave == true)
                existingCompletion = new OriginalCompletionRecord { Inheritance = NewGameInheritance.FromSnapshot(completionPreview.Snapshot) };
            foreach (OriginalCompletionRecord record in completions ?? Array.Empty<OriginalCompletionRecord>())
            {
                if (record?.IsValid() != true || CompletionValidator?.Invoke(record) == false)
                {
                    result.Error = "通关档校验失败，未导入任何存档。";
                    return result;
                }
                OriginalCompletionRecord knownCompletion = pendingCompletion ?? existingCompletion;
                // JObject equality ignores property order, but new-game inheritance retains bag order.
                if (knownCompletion?.Inheritance?.Items is { } knownItems &&
                    knownItems.SequenceEqual(record.Inheritance.Items) &&
                    JToken.DeepEquals(JObject.FromObject(knownCompletion), JObject.FromObject(record)))
                {
                    result.Duplicates++;
                    continue;
                }
                if (pendingCompletion != null || completionPreview.Revision.Occupied || !completionPreview.Revision.CanVerify)
                {
                    result.Error = "98 通关档位已占用或无法核对，未导入任何存档。请先通过“导入通关档”确认替换。";
                    return result;
                }
                pendingCompletion = record;
            }
#endif
            int[] free = FreeImportSlots();
            if (pending.Count > free.Length)
                return InsufficientCapacity(plan, free.Length);
            try
            {
#if PAL3A
                if (pendingCompletion != null)
                {
                    if (!WriteOriginalCompletion(pendingCompletion, validate, completionPreview.Revision))
                        throw new IOException("通关档位已发生变化。");
                    result.ImportedCompletion = true;
                    result.Imported++;
                }
#endif
                for (int index = 0; index < pending.Count; index++)
                {
                    bool written = staged == null
                        ? Write(free[index], pending[index], validate, replaceExisting: false)
                        : PublishNewImport(free[index], staged[index], pending[index]);
                    if (!written)
                        throw new IOException("存档槽已发生变化。");
                    result.Imported++;
                    result.ImportedSnapshots.Add(pending[index]);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                result.Error = $"已导入 {result.Imported} 个，跳过 {result.Duplicates} 个重复存档；其余导入失败：{exception.Message}";
            }
            return result;
        }
    }
}
