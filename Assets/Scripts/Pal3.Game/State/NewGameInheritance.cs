// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Core.Contract.Enums;
    using GameSystems.Special;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    [Preserve]
    internal sealed class NewGameInheritance
    {
        private static readonly HashSet<int> ExcludedItems = new()
        {
            6119, 8152, 6120, 8153, 6121, 8154, 6122, 8155, 6123, 8156,
            6427, 6124, 8157, 6646, 8158, 6409, 6410, 6411, 6412, 6413,
        };

        [JsonProperty(Required = Required.Always)] public Dictionary<int, int> Items = new();
        [JsonProperty(Required = Required.Always)] public int Money;
        [JsonProperty(Required = Required.Always)] public double PlayTimeSeconds;
        [JsonProperty(Required = Required.Always)] public List<int> DefeatedMonsters = new();
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public List<int> CollectedCorpses;
        public List<int> StolenFrom = new();
        public TitleAchievementProgress Titles;

        [Preserve]
        public bool ShouldSerializeStolenFrom() => StolenFrom?.Count != 0;

        internal bool IsValid() => Money >= 0 && PlayTimeTracker.IsValid(PlayTimeSeconds) &&
            Items != null && Items.All(item => item.Key > 0 && item.Value > 0) &&
            SavedBattleProgress.IsValidCatalogue(DefeatedMonsters) &&
            (CollectedCorpses == null || SavedBattleProgress.IsValidCatalogue(CollectedCorpses)) &&
            SavedBattleProgress.IsValidCatalogue(StolenFrom) &&
            (Titles == null || Titles.IsValid());

        internal static NewGameInheritance FromSnapshot(GameSaveSnapshot snapshot) => new()
        {
            Items = snapshot.Items == null ? null : new Dictionary<int, int>(snapshot.Items),
            Money = snapshot.Money,
            PlayTimeSeconds = snapshot.PlayTimeSeconds,
            DefeatedMonsters = snapshot.Battle?.DefeatedMonsters == null
                ? new List<int>() : new List<int>(snapshot.Battle.DefeatedMonsters),
            CollectedCorpses = snapshot.Battle?.CollectedCorpses?.ToList(),
            StolenFrom = snapshot.Battle == null ? new() : snapshot.Battle.StolenFrom?.ToList(),
            Titles = snapshot.Titles?.Copy(),
        };

        internal Dictionary<int, int> FilterItems(Func<int, ItemType> itemType)
        {
            if (!IsValid())
                throw new ArgumentException("Invalid new-game inheritance.");
            return Items.Where(item => !ExcludedItems.Contains(item.Key) && CanInherit(item.Key, itemType(item.Key)))
                .ToDictionary(item => item.Key, item => item.Value);
        }

        private static bool CanInherit(int id, ItemType type) => type switch
        {
            ItemType.Plot => id is >= 6601 and <= 6638,
            // LoadFinish skips removal of the staff card. Advance past it like
            // any other retained item, even if the native loop would stall.
            ItemType.Wearable => id == TitleAchievementRules.CollectionReward,
            ItemType.Healing or ItemType.Throwable or ItemType.Treasure or ItemType.Antique or
                ItemType.Ore or ItemType.Corpse or ItemType.Blueprint => true,
            _ => false
        };
    }

    [Preserve]
    internal sealed class OriginalCompletionRecord
    {
        private int _version = GameSaveSnapshot.CurrentVersion;

        [JsonProperty(Required = Required.Always)]
        public int Version
        {
            get => _version == GameSaveSnapshot.CurrentVersion &&
                (Inheritance?.CollectedCorpses != null || Inheritance?.ShouldSerializeStolenFrom() == true)
                    ? GameSaveSnapshot.CatalogueVersion : _version;
            set => _version = value;
        }

        [JsonProperty(Required = Required.Always)] public string Game = "PAL3A";
        [JsonProperty(Required = Required.Always)] public string Kind = "OriginalCompletion";
        [JsonProperty(Required = Required.Always)] public NewGameInheritance Inheritance;

        internal bool IsValid() => Version is GameSaveSnapshot.CurrentVersion or GameSaveSnapshot.CatalogueVersion &&
            Game == "PAL3A" &&
            Kind == "OriginalCompletion" && Inheritance?.IsValid() == true;
    }
}
#endif
