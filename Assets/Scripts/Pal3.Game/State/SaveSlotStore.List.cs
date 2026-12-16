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
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    internal sealed partial class SaveSlotStore
    {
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
            [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Formation;
            [JsonProperty(Required = Required.Always)] public Dictionary<int, Member> Progress;
            [JsonProperty] public byte[] Screenshot;
            [JsonProperty] public string OriginalArchiveSha256;
#if PAL3A
            [JsonProperty] public bool CompletionSave;
            [JsonIgnore] public string CompletionLabel;
#endif

            internal static ListEntry FromSnapshot(GameSaveSnapshot snapshot)
            {
                return snapshot == null ? null : new ListEntry
                {
                    City = snapshot.City,
                    Scene = snapshot.Scene,
                    Money = snapshot.Money,
                    Player = snapshot.Player,
                    Formation = snapshot.Formation,
                    Progress = snapshot.Progress?.ToDictionary(pair => pair.Key,
                        pair => pair.Value == null ? null : new Member { Level = pair.Value.Level }),
                    Screenshot = snapshot.Screenshot,
#if PAL3A
                    CompletionSave = snapshot.CompletionSave,
#endif
                };
            }

            [Preserve]
            internal sealed class Member
            {
                [JsonProperty(Required = Required.Always)] public int Level;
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

        private (SlotBytes Primary, SlotBytes Backup) ReadSlotPair(int slot)
        {
            lock (SlotLock)
            {
                string path = GetSlotPath(slot);
                return (ReadSlotBytes(path), ReadSlotBytes(path + ".bak"));
            }
        }

        internal ListPreview ReadListPreview(int slot, SlotRevision cached, HashSet<int> itemIds = null, bool inheritanceOnly = false)
        {
            var (primary, backup) = ReadSlotPair(slot);

            // Keep the exact pair of hashes, including the backup, even for warm previews.
            var revision = new SlotRevision(primary.Revision, backup.Revision);
            if (!revision.Occupied || !inheritanceOnly && revision.CanVerify && revision.Matches(cached))
                return new ListPreview(revision);

            ListEntry entry = ReadListEntry(slot, primary.Bytes, itemIds);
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
            if (payload == null)
                return null;

#if PAL3A
            // Only the reserved slot can contain either an original inheritance record or a
            // completion snapshot whose world is no longer restorable. Check those fields on
            // the worker, against a snapshot of the item catalog, without loading scene resources.
            if (slot == SaveManager.CompletionSaveSlotIndex)
            {
                bool ValidItems(NewGameInheritance data) => data?.IsValid() == true &&
                    data.Items.Keys.All(id => itemIds?.Contains(id) == true);
                var save = ReadValidated(payload, value => value != null && value.Version == GameSaveSnapshot.CurrentVersion &&
                    value.Game == GameSaveSnapshot.CurrentGame &&
                    (!value.CompletionSave || ValidItems(NewGameInheritance.FromSnapshot(value))), out _);
                if (save == null)
                {
                    var original = ReadValidatedRecord<OriginalCompletionRecord>(payload,
                        value => value?.IsValid() == true && ValidItems(value.Inheritance), out _);
                    return original == null ? null : new ListEntry
                    {
                        CompletionLabel = "原版通关档",
                        CompletionSave = true,
                        Money = original.Inheritance.Money,
                    };
                }

                if (save.CompletionSave && (!SaveScreenshot.IsValid(save.Screenshot) ||
                    !SaveManager.IsResourceName(save.City) || !SaveManager.IsResourceName(save.Scene) ||
                    save.Formation.Count > 5 || !save.Actors.ContainsKey(save.Player)))
                    return new ListEntry { CompletionLabel = "通关继承记录", CompletionSave = true, Money = save.Money };

                return ListEntry.FromSnapshot(save);
            }
#endif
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
                    entry.Game != GameSaveSnapshot.CurrentGame || entry.Money < 0 ||
                    !SaveManager.IsResourceName(entry.City) || !SaveManager.IsResourceName(entry.Scene) ||
                    entry.Formation.Count > 5 || !SaveScreenshot.IsValid(entry.Screenshot))
                    return null;

                lock (SlotLock)
                {
                    RememberIdentity(GetFileChecksum(bytes), new ImportIdentity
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
