// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using global::Pal3.Battle;

    // Formal encounters alone own a binding. Preparation is private until the
    // view, script waiter and combat state have all been installed successfully.
    internal sealed class BattleTitleProgressBinding
    {
        private readonly TitleAchievementManager _manager;
        private readonly Action<int, int> _preserveAward;
        private readonly long _generation;
        private readonly long _revision;
        private readonly TitleAchievementProgress _prepared;
        private readonly List<(int Item, int Count)> _receipts = new();
        private BattleSession _session;
        private bool _active;
        private bool _detached;
        private bool _delivered;

        internal BattleTitleProgressBinding(TitleAchievementManager manager, Action<int, int> preserveAward)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
            _preserveAward = preserveAward ?? throw new ArgumentNullException(nameof(preserveAward));
            _generation = manager.Generation;
            _revision = manager.Revision;
            _prepared = manager.Capture();
        }

        internal void Record(BattleSession session, BattleProgressSignal signal)
        {
            if (_detached || _manager.Generation != _generation)
                return;
            if (_session != null && !ReferenceEquals(_session, session))
                throw new InvalidOperationException("A title binding cannot consume another encounter.");
            _session = session;
            int item = _active ? _manager.RecordBattleSignal(signal) : _manager.ApplyBattleSignal(_prepared, signal);
            if (item != 0)
            {
                int actual = session.GrantProgressItem(item);
                if (actual > 0)
                    _receipts.Add((item, actual));
            }
        }

        internal void Activate(BattleSession session)
        {
            if (_detached || _active || session == null || _session != null && !ReferenceEquals(_session, session) ||
                !_manager.PublishPreparedBattle(_generation, _revision, _prepared))
                throw new InvalidOperationException("The prepared title progress no longer belongs to this encounter.");
            _session = session;
            _active = true;
        }

        internal void MarkInventoryDelivered(BattleSession session)
        {
            if (!_detached && _active && ReferenceEquals(_session, session))
                _delivered = true;
        }

        // Reset/load/title/shutdown replace the whole progress state. Invalidate
        // before dispatch: Reset handlers have no defined execution order.
        internal void Discard()
        {
            _detached = true;
            _receipts.Clear();
        }

        internal void Detach()
        {
            if (_detached)
                return;
            _detached = true;
            if (_active && !_delivered && _manager.Generation == _generation)
                foreach ((int item, int count) in _receipts)
                    _preserveAward(item, count);
            _receipts.Clear();
        }
    }
}
#endif
