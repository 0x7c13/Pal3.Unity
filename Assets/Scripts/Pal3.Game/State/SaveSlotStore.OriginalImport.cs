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

        private static bool SameOriginal(GameSaveSnapshot first, GameSaveSnapshot second,
            Dictionary<GameSaveSnapshot, string> progressHashes)
        {
            if (first.OriginalArchiveSha256 != null && second.OriginalArchiveSha256 != null)
                return first.OriginalArchiveSha256 == second.OriginalArchiveSha256;
            // Serialize each legacy slot or candidate at most once per import,
            // independent of how many other archives it is compared against.
            string ProgressHash(GameSaveSnapshot save)
            {
                if (progressHashes.TryGetValue(save, out string cached))
                    return cached;
                var value = JObject.FromObject(save);
                value.Remove(nameof(GameSaveSnapshot.Screenshot));
                value.Remove(nameof(GameSaveSnapshot.OriginalArchiveSha256));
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
                return ManualSnapshots(validate).Any(existing => SameOriginal(existing, snapshot, progressHashes));
            }
        }

        private IEnumerable<GameSaveSnapshot> ManualSnapshots(Func<GameSaveSnapshot, bool> validate)
        {
            for (int slot = 1; slot <= ManualSlotCount; slot++)
            {
                if (!SaveManager.IsManualSaveSlot(slot))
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
            var result = new OriginalImportResult();
            lock (SlotLock)
            {
                var known = ManualSnapshots(validate).ToList();
                var progressHashes = new Dictionary<GameSaveSnapshot, string>();
                var pending = new List<GameSaveSnapshot>();
                foreach (GameSaveSnapshot snapshot in snapshots)
                {
                    if (snapshot == null || !validate(snapshot))
                    {
                        result.Error = "存档校验失败，未导入任何存档。";
                        return result;
                    }
                    GameSaveSnapshot duplicate = known.FirstOrDefault(existing => SameOriginal(existing, snapshot, progressHashes));
                    if (duplicate != null)
                    {
                        if (duplicate.Screenshot == null && pending.Contains(duplicate))
                            duplicate.Screenshot = snapshot.Screenshot;
                        result.Duplicates++;
                        continue;
                    }
                    known.Add(snapshot);
                    pending.Add(snapshot);
                }
#if PAL3A
                OriginalCompletionRecord pendingCompletion = null;
                var completionPreview = ReadCompletionPreview(save => validate(save) || CompletionSnapshotValidator?.Invoke(save) == true);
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
                    if (knownCompletion != null && JToken.DeepEquals(JObject.FromObject(knownCompletion), JObject.FromObject(record)))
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
                int[] free = Enumerable.Range(1, ManualSlotCount).Where(SaveManager.IsManualSaveSlot)
                    .Where(slot => GetVisibleSlotPath(slot) == null && !Directory.Exists(GetSlotPath(slot)) &&
                        !Directory.Exists(GetSlotPath(slot) + ".bak")).ToArray();
                if (pending.Count > free.Length)
                {
                    result.Error = $"存档槽不足：需要 {pending.Count} 个空闲槽位，当前只有 {free.Length} 个。未导入任何存档。";
                    return result;
                }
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
                        if (!Write(free[index], pending[index], validate, replaceExisting: false))
                            throw new IOException("存档槽已发生变化。");
                        result.Imported++;
                        result.ImportedSnapshots.Add(pending[index]);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    result.Error = $"已导入 {result.Imported} 个，跳过 {result.Duplicates} 个重复存档；其余导入失败：{exception.Message}";
                }
            }
            return result;
        }
    }
}
