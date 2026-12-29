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
    using System.Threading;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using GameSystems.Team;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    internal sealed partial class SaveSlotStore
    {
#if PAL3A
        internal enum CompletionRecordKind
        {
            Original,
            InheritanceOnly
        }
#endif

        // Display data only. Never pass a projected record to restoration or publication.
        [Preserve]
        internal sealed class ListEntry
        {
            [JsonProperty(Required = Required.Always)] public int Version;
            [JsonProperty(Required = Required.Always)] public string Game;
            [JsonProperty(Required = Required.Always)] public string City;
            [JsonProperty(Required = Required.Always)] public string Scene;
            [JsonProperty(Required = Required.Always)] public int Player;
            [JsonProperty(Required = Required.Always)] public int Money;
            [JsonProperty] public double PlayTimeSeconds;
            [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Formation;
            [JsonProperty(Required = Required.Always)] public Dictionary<int, Member> Progress;
            [JsonProperty] public byte[] Screenshot;
            [JsonIgnore] internal string PreviewKey;
            [JsonProperty] public string OriginalArchiveSha256;
#if PAL3A
            [JsonProperty] public bool CompletionSave;
            [JsonIgnore] internal CompletionRecordKind? CompletionRecord;
#endif

            internal bool IsValidOrdinarySave()
            {
                if (Money < 0 || !PlayTimeTracker.IsValid(PlayTimeSeconds) || !Enum.IsDefined(typeof(PlayerActorId), Player) ||
                    !SaveManager.IsResourceName(City) || !SaveManager.IsResourceName(Scene) ||
                    !SaveManager.IsValidFormation(Formation) || !SaveScreenshot.IsValid(Screenshot))
                    return false;

                // A missing entry uses the actor's initial level. A present but
                // invalid entry would make the full load reject this file.
                foreach (var pair in Progress)
                {
                    if (pair.Value is not { Level: >= 1 and <= PlayerProgressManager.MaximumLevel, Experience: >= 0 } ||
                        !ActorConstants.MainActorCombatActorIdMap.ContainsKey((PlayerActorId)pair.Key))
                        return false;
                }
                return true;
            }

            internal static ListEntry FromSnapshot(GameSaveSnapshot snapshot)
            {
                return snapshot == null ? null : new ListEntry
                {
                    City = snapshot.City,
                    Scene = snapshot.Scene,
                    Money = snapshot.Money,
                    PlayTimeSeconds = snapshot.PlayTimeSeconds,
                    Player = snapshot.Player,
                    Formation = snapshot.Formation,
                    Progress = snapshot.Progress?.ToDictionary(pair => pair.Key,
                        pair => pair.Value == null ? null : new Member { Level = pair.Value.Level, Experience = pair.Value.Experience }),
                    Screenshot = snapshot.Screenshot,
                    PreviewKey = snapshot.PreviewKey,
#if PAL3A
                    CompletionSave = snapshot.CompletionSave,
#endif
                };
            }

            [Preserve]
            internal sealed class Member
            {
                [JsonProperty(Required = Required.Always)] public int Level;
                [JsonProperty(Required = Required.Always)] public int Experience;
            }
        }

        internal static ListPreview UnavailableListPreview => new(new SlotRevision(UnavailableRevision, UnavailableRevision));

        internal readonly struct ListPreview
        {
            internal readonly SlotRevision Revision;
            internal readonly ListEntry Entry;
            internal readonly DateTime Modified;
            internal readonly bool Backup;

            internal ListPreview(SlotRevision revision, ListEntry entry = null, DateTime modified = default, bool backup = false)
            {
                Revision = revision;
                Entry = entry;
                Modified = modified;
                Backup = backup;
            }
        }

        // Called off the UI thread. A broken primary may have a much older
        // usable backup. Sort by the newest possible time, then compare the
        // actual loadable previews until no remaining pair can win.
        internal (int Slot, ListPreview? Preview) MostRecentLoadableSlot(HashSet<int> itemIds,
            CancellationToken cancellation, SaveManager.SaveSlotCardData[] cards = null)
        {
            var slots = Enumerable.Range(1, ManualSlotCount).Concat(AutoSaveSlots);
            var candidates = new List<(int Slot, DateTime Latest)>();
            foreach (int slot in slots)
            {
                cancellation.ThrowIfCancellationRequested();
                string path = GetSlotPath(slot);
                DateTime primary = Modified(path);
                DateTime backup = Modified(path + ".bak");
                DateTime latest = primary > backup ? primary : backup;
                if (latest != default)
                    candidates.Add((slot, latest));
            }

            (int Slot, ListPreview? Preview) selected = (1, null);
            DateTime newest = default;
            foreach (var candidate in candidates.OrderByDescending(pair => pair.Latest))
            {
                cancellation.ThrowIfCancellationRequested();
                if (candidate.Latest <= newest)
                    break;

                // A previous load may have rejected a structurally valid primary
                // or selected its backup. Reuse that verdict only for the exact pair.
                var cached = cards == null ? default : cards[candidate.Slot];
                var preview = ReadListPreview(candidate.Slot, cached.Revision, itemIds, forContinue: true,
                    primaryRejected: !cached.Readable || cached.RecoveredBackup);
                DateTime modified;
                if (!preview.Revision.ResumeBackup && preview.Revision.Matches(cached.Revision))
                {
                    if (!cached.Readable || cached.CompletionSave)
                        continue;
                    modified = cached.Modified.ToUniversalTime();
                }
                else
                {
                    if (preview.Entry == null)
                        continue;
#if PAL3A
                    if (preview.Entry.CompletionSave)
                        continue;
#endif
                    modified = preview.Modified.ToUniversalTime();
                }
                if (modified > newest)
                {
                    selected = (candidate.Slot, preview);
                    newest = modified;
                }
            }
            return selected;
        }

        // Rotation and the editor must use the same progress as the load list.
        // This reads save contents, so keep it on the worker.
        internal DateTime AutoSaveProgressTime(int slot)
        {
            var preview = ReadListPreview(slot, null);
            return preview.Entry == null ? default : preview.Modified.ToUniversalTime();
        }

        internal DateTime AutoSaveFileTime(int slot) =>
            GetVisibleSlotPath(slot) is { } path ? Modified(path) : default;

        private static DateTime Modified(string path)
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? file.LastWriteTimeUtc : default;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return default;
            }
        }

        private (SlotBytes Primary, SlotBytes Backup) ReadSlotPair(int slot)
        {
            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                return (ReadSlotBytes(path), ReadSlotBytes(path + ".bak"));
            }
        }

        internal ListPreview ReadListPreview(int slot, SlotRevision cached, HashSet<int> itemIds = null,
            bool inheritanceOnly = false, bool forContinue = false, bool primaryRejected = false)
        {
            var (primary, backup) = ReadSlotPair(slot);

            // Keep the exact pair of hashes, including the backup, even for warm previews.
            string main = primary.Revision;
            string copy = backup.Revision;
            (SlotRevision Revision, bool BackupFailed) failed = default;
            if (forContinue)
            {
                lock (SlotLock)
                    _failedRestores.TryGetValue(slot, out failed);
            }
            bool skipPrimary = failed.Revision?.Matches(main, copy) == true;
            var revision = new SlotRevision(main, copy, resumeBackup: skipPrimary);
            if (!revision.Occupied || (skipPrimary && failed.BackupFailed))
                return new ListPreview(revision);
            // A still-unavailable file cannot supply a different preview. Keep the full
            // validation verdict until the readable file changes or its partner returns.
            if (!skipPrimary && !inheritanceOnly && revision.Matches(cached))
                return new ListPreview(revision);

            // Replacing only the backup must not revive a rejected primary.
            if (!inheritanceOnly && primaryRejected && cached?.MatchesPrimary(main) == true)
                skipPrimary = true;
            ListEntry entry = skipPrimary ? null : ReadListEntry(slot, primary.Bytes, itemIds);
#if PAL3A
            // The inheritance prompt only accepts completion records. A legacy ordinary
            // primary in slot 98 must not hide the completion backup it just offered.
            if (inheritanceOnly && entry?.CompletionSave != true)
                entry = null;
#endif
            if (entry != null)
                return new ListPreview(revision, entry, primary.Modified);

            entry = ReadListEntry(slot, backup.Bytes, itemIds);
#if PAL3A
            if (inheritanceOnly && entry?.CompletionSave != true)
                entry = null;
#endif
            return new ListPreview(revision, entry, backup.Modified, entry != null);
        }

        private ListEntry ReadListEntry(int slot, byte[] bytes, HashSet<int> itemIds)
        {
            string payload = DecodePayload(bytes);
#if PAL3A
            // Only the reserved slot can contain either an original inheritance record or a
            // completion snapshot whose world is no longer restorable. Check those fields on
            // the worker, against a snapshot of the item catalog, without loading scene resources.
            if (slot == SaveManager.CompletionSaveSlotIndex)
            {
                bool ValidItems(NewGameInheritance data) => data?.IsValid() == true &&
                    data.Items.Keys.All(id => itemIds?.Contains(id) == true);
                var save = ReadValidated(payload, value => value != null && GameSaveSnapshot.SupportsVersion(value.Version) &&
                    value.Game == GameSaveSnapshot.CurrentGame &&
                    (!value.CompletionSave || ValidItems(NewGameInheritance.FromSnapshot(value))), out _, bytes);
                if (save == null)
                {
                    var original = ReadValidatedRecord<OriginalCompletionRecord>(payload,
                        value => value?.IsValid() == true && ValidItems(value.Inheritance), out _);
                    return original == null ? null : new ListEntry
                    {
                        CompletionRecord = CompletionRecordKind.Original,
                        CompletionSave = true,
                        Money = original.Inheritance.Money,
                    };
                }

                if (save.CompletionSave && (!SaveScreenshot.IsValid(save.Screenshot) ||
                    !SaveManager.IsResourceName(save.City) || !SaveManager.IsResourceName(save.Scene) ||
                    save.Formation.Count > 5 || !save.Actors.ContainsKey(save.Player)))
                    return new ListEntry { CompletionRecord = CompletionRecordKind.InheritanceOnly, CompletionSave = true, Money = save.Money };

                var card = ListEntry.FromSnapshot(save);
                return save.CompletionSave || card.IsValidOrdinarySave() ? card : null;
            }
#endif
            return ReadOrdinaryListEntry(bytes, payload);
        }

        private ListEntry ReadOrdinaryListEntry(byte[] bytes, string payload)
        {
            if (payload == null)
                return null;

            try
            {
                using var reader = new JsonTextReader(new StringReader(payload))
                {
                    MaxDepth = JsonSettings.MaxDepth,
                    DateParseHandling = DateParseHandling.None,
                };
                // Stream past world state and script records without constructing a JObject tree.
                var serializer = new JsonSerializer { MetadataPropertyHandling = MetadataPropertyHandling.Ignore };
                ListEntry entry = serializer.Deserialize<ListEntry>(reader);
                if (entry == null || reader.Read() || !GameSaveSnapshot.SupportsVersion(entry.Version) ||
                    entry.Game != GameSaveSnapshot.CurrentGame || !entry.IsValidOrdinarySave())
                    return null;

                lock (SlotLock)
                {
                    entry.PreviewKey = GetFileChecksum(bytes);
                    RememberIdentity(entry.PreviewKey, new ImportIdentity
                    {
                        OriginalArchiveSha256 = entry.OriginalArchiveSha256,
                        City = entry.City,
                        Scene = entry.Scene,
                        Money = entry.Money,
                    });
                }
                return entry;
            }
            catch (Exception exception) when (exception is JsonException or OverflowException or FormatException or ArgumentException)
            {
                return null;
            }
        }
    }
}
