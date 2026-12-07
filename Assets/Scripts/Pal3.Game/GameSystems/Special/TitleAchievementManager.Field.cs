// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using GamePlay;
    using Inventory;
    using Team;

    internal sealed partial class TitleAchievementManager
    {
        private InventoryManager _inventory;
        private PlayerProgressManager _actors;
        private PlayerGamePlayManager _gameplay;

        internal void TrackFieldEvents(InventoryManager inventory, PlayerProgressManager actors, PlayerGamePlayManager gameplay)
        {
            if (_inventory != null || _actors != null || _gameplay != null)
                throw new InvalidOperationException("Title field events are already registered.");
            _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));
            _gameplay = gameplay ?? throw new ArgumentNullException(nameof(gameplay));
            _inventory.TradeCompleted += OnTradeCompleted;
            _actors.FieldItemUsed += OnFieldItemUsed;
            _gameplay.ActorInteractionStarted += OnActorInteractionStarted;
        }

        private void OnTradeCompleted()
        {
            if (_inventory.GetTotalMoney() < 50)
                RecordEvent(1);
        }

        private void OnFieldItemUsed(int item)
        {
            if (item == 6201)
                RecordEvent(2);
            else if (item == 6206)
                RecordEvent(3);
        }

        private void OnActorInteractionStarted() => RecordEvent(26);

        private void UnsubscribeFieldEvents()
        {
            if (_inventory != null)
                _inventory.TradeCompleted -= OnTradeCompleted;
            if (_actors != null)
                _actors.FieldItemUsed -= OnFieldItemUsed;
            if (_gameplay != null)
                _gameplay.ActorInteractionStarted -= OnActorInteractionStarted;
            _inventory = null;
            _actors = null;
            _gameplay = null;
        }
    }
}
#endif
