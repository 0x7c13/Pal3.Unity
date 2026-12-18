// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.MiniGames
{
    using System.Collections.Generic;
    using System.Linq;
    using Core.Command.SceCommands;
    using Favor;
    using Inventory;
    using Team;
    using global::Pal3.MiniGames;

    internal sealed class GameMiniGameEconomy : IMiniGameEconomy
    {
        private readonly InventoryManager _inventory;

        internal GameMiniGameEconomy(InventoryManager inventory) => _inventory = inventory;

        public int GetTotalMoney() => _inventory.GetTotalMoney();

        public int GetQuantity(int item) => _inventory.GetQuantity(item);

        public bool TryApplyInventoryChanges(IReadOnlyDictionary<int, long> changes, long moneyDelta = 0) =>
            _inventory.TryApplyInventoryChanges(changes, moneyDelta);

        public void NotifyItemGranted(int item, int count) => _inventory.NotifyItemGrantedSilent(item, count);
    }

    internal sealed class GameMiniGameParty : IMiniGameParty
    {
        private readonly TeamManager _team;
        private readonly PlayerProgressManager _actors;
        private readonly FavorManager _favor;

        internal GameMiniGameParty(TeamManager team, PlayerProgressManager actors, FavorManager favor)
        {
            _team = team;
            _actors = actors;
            _favor = favor;
        }

        public int[] Members => _team.GetActorsInTeam().Select(actor => (int)actor).Where(actor => actor < 5).ToArray();

        public string GetName(int actor) => _actors.GetName(actor);

        public int[] GetCurrentAttributes(int actor) => _actors.GetCurrentAttributes(actor);

        public int[] GetMaximumAttributes(int actor) => _actors.GetMaximumAttributes(actor);

        public void SetAttribute(int actor, int attribute, int value) => _actors.Execute(new ActorSetAttributeValueCommand(actor, attribute, value));

        // Encampment owns the reward cue independently of the script's favor threshold.
        public void AddFavor(int actor, int amount) => _favor.AddFavor(actor, amount);
    }
}
