// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;
    using Model = global::Pal3.Battle;
    using Hud = global::Pal3.Battle.Presentation;

    [Preserve]
    internal sealed class SavedBattlePlayerMemory
    {
        public int ActorIdentity;
        public Model.BattleRepeatCommand Repeat;
        public int? MagicPage;
        // The native item page has no matching selector in the remake HUD.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int NativeItemPage;
        // Remake extension: stable ability IDs, not native list row positions.
        public List<SavedBattleAbilityMemory> AbilityRows = new();

        internal bool IsValid() => ActorIdentity is >= 0 and < 5 &&
            (Repeat == null || Repeat.IsValid() && Repeat.Kind != 0x10f && Repeat.ActorIdentity == ActorIdentity) &&
            (MagicPage == null || MagicPage is >= 0 and <= 5) &&
            AbilityRows != null && AbilityRows.Count <= 7 && AbilityRows.All(row => row != null && row.IsValid()) &&
            AbilityRows.Select(row => (row.Page, row.Category)).Distinct().Count() == AbilityRows.Count;

        internal void SetRepeat(Model.BattleRepeatCommand command)
        {
            // Strict v2 readers reject both extra fields and the native 0x10f kind.
            // Keep the item ID and restore the subtype from the battle database.
            Repeat = command.Copy();
            if (Repeat.Kind == 0x10f)
                Repeat.Kind = 0x106;
        }

        internal SavedBattlePlayerMemory Copy() => new()
        {
            ActorIdentity = ActorIdentity,
            Repeat = Repeat?.Copy(),
            MagicPage = MagicPage,
            NativeItemPage = NativeItemPage,
            AbilityRows = AbilityRows?.Select(row => row?.Copy()).ToList(),
        };
    }

    [Preserve]
    internal sealed class SavedBattleAbilityMemory
    {
        public Hud.BattleHudPage Page;
        public int Category;
        public int AbilityId;

        internal bool IsValid() => AbilityId > 0 &&
            (Page == Hud.BattleHudPage.Skills && Category == 0 ||
                Page == Hud.BattleHudPage.Magic && Category is >= 0 and <= 5);

        internal SavedBattleAbilityMemory Copy() => (SavedBattleAbilityMemory)MemberwiseClone();
    }

    internal static class BattlePlayerMemoryStorage
    {
        internal static bool IsValid(IReadOnlyList<SavedBattlePlayerMemory> players) => players != null &&
            players.Count <= 5 && players.All(player => player != null && player.IsValid()) &&
            players.Select(player => player.ActorIdentity).Distinct().Count() == players.Count;

        private static bool TryIdentity(string controller, out int identity)
        {
            identity = -1;
            if (controller?.Length != 7 || !controller.StartsWith("party:", StringComparison.Ordinal) ||
                controller[6] is < '0' or > '4')
                return false;
            identity = controller[6] - '0';
            return true;
        }

        internal static List<SavedBattlePlayerMemory> Capture(IReadOnlyDictionary<int, Model.BattleRepeatCommand> commands,
            Hud.BattleHudMenuMemory menu, IReadOnlyList<SavedBattlePlayerMemory> previous)
        {
            var players = new Dictionary<int, SavedBattlePlayerMemory>();
            SavedBattlePlayerMemory Player(int identity)
            {
                if (!players.TryGetValue(identity, out SavedBattlePlayerMemory player))
                    players.Add(identity, player = new SavedBattlePlayerMemory { ActorIdentity = identity });
                return player;
            }
            foreach (var player in previous)
                if (player.NativeItemPage != 0)
                    Player(player.ActorIdentity).NativeItemPage = player.NativeItemPage;
            foreach (var entry in commands)
                Player(entry.Key).SetRepeat(entry.Value);
            // Use the presenter's existing persistence policy before converting
            // runtime controller keys into the game's stable player identities.
            var persistent = new Hud.BattleHudMenuMemory(menu.MagicCategories, menu.AbilityRows);
            foreach (var entry in persistent.MagicCategories)
                if (TryIdentity(entry.Key, out int identity))
                    Player(identity).MagicPage = entry.Value;
            foreach (var entry in persistent.AbilityRows.OrderBy(entry => entry.Key.Page).ThenBy(entry => entry.Key.Category))
                if (TryIdentity(entry.Key.Controller, out int identity))
                    Player(identity).AbilityRows.Add(new SavedBattleAbilityMemory
                    {
                        Page = entry.Key.Page,
                        Category = entry.Key.Category,
                        AbilityId = entry.Value,
                    });
            return players.Values.OrderBy(player => player.ActorIdentity).ToList();
        }

        internal static Dictionary<int, Model.BattleRepeatCommand> Commands(IReadOnlyList<SavedBattlePlayerMemory> players) =>
            players.Where(player => player.Repeat != null).ToDictionary(player => player.ActorIdentity, player => player.Repeat.Copy());

        internal static Hud.BattleHudMenuMemory Menu(IReadOnlyList<SavedBattlePlayerMemory> players) => new(
            players.Where(player => player.MagicPage.HasValue).ToDictionary(player => "party:" + player.ActorIdentity, player => player.MagicPage.Value),
            players.SelectMany(player => player.AbilityRows.Select(row => new
            {
                Key = new Hud.BattleHudAbilityMemoryKey("party:" + player.ActorIdentity, row.Page, row.Category),
                row.AbilityId,
            })).ToDictionary(row => row.Key, row => row.AbilityId));
    }
}
