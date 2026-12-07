// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;
    using System.Collections.Generic;

    public sealed partial class BattleSession
    {
        private readonly Action<BattleSession, BattleProgressSignal> _progress;
        private readonly List<BattleProgressAward> _progressAwards = new();
        private long _progressSequence, _dispatchingProgressSequence;
        private bool _outcomeProgressPublished, _captureProgressPublished;

        public IReadOnlyList<BattleProgressAward> ProgressAwards => _progressAwards.AsReadOnly();

        // Only the synchronous observer may grant a progress reward. In particular,
        // a completed result cannot be patched after its inventory was captured.
        public int GrantProgressItem(int itemId)
        {
            if (_dispatchingProgressSequence == 0 || Result != null)
                throw new InvalidOperationException("Progress items can only be granted inside a progress signal callback.");
            if (itemId <= 0)
                throw new ArgumentOutOfRangeException(nameof(itemId));
            int actual = ChangeItem(itemId, 1, null, "progress reward");
            _progressAwards.Add(new BattleProgressAward(_dispatchingProgressSequence, itemId, actual));
            return actual;
        }

        private void EmitProgress(BattleProgressSignalKind kind, int index)
        {
            if (_scenario.Variant != "PAL3A")
                return;
            if (_dispatchingProgressSequence != 0)
                throw new InvalidOperationException("Progress observers cannot reenter the battle simulation.");
            var signal = new BattleProgressSignal(kind, index, ++_progressSequence);
            _dispatchingProgressSequence = signal.Sequence;
            try
            {
                _progress?.Invoke(this, signal);
            }
            finally
            {
                _dispatchingProgressSequence = 0;
            }
        }

        private void IncrementProgress(int index) => EmitProgress(BattleProgressSignalKind.IncrementCounter, index);

        private void EnsureOutsideProgressCallback()
        {
            if (_dispatchingProgressSequence != 0)
                throw new InvalidOperationException("Progress observers cannot change battle control flow.");
        }

        private void PublishOutcomeProgress(BattleSide? winner, bool escaped = false)
        {
            if (_outcomeProgressPublished)
                return;
            _outcomeProgressPublished = true;
            if (escaped || winner != BattleSide.Ally)
                EmitProgress(BattleProgressSignalKind.ResetCounter, 18);
            else
                IncrementProgress(18);
        }

        private void PublishCaptureProgress()
        {
            if (_captureProgressPublished || _partyEscaped)
                return;
            _captureProgressPublished = true;
            foreach (Actor actor in _actors)
                if (NativeActorIndex(actor) is >= 5 and <= 10 && WasSpiritCaptured(actor.Initial.InstanceId))
                    IncrementProgress(22);
        }
    }
}
