// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using Core.DataReader.Scn;

    // Ordinary loads and new stories reuse native SceneObj slots. In
    // particular, loading cycle=-1 does not reset a slot's previous phase.
    internal sealed class NativeThreePhaseProcessState
    {
        private const int SlotsPerBank = 256;
        private readonly int[,] _phases = new int[2, SlotsPerBank];

        internal int Cycle { get; private set; } = -1;

        private bool _isLegacySession;

        internal event Action PolicyChanged;

        internal bool IsLegacySession
        {
            get => _isLegacySession;
            private set
            {
                if (_isLegacySession == value)
                    return;
                _isLegacySession = value;
                PolicyChanged?.Invoke();
            }
        }

        internal bool RotationPositiveDone
        {
            get; set;
        }

        internal bool RotationZeroDone
        {
            get; set;
        }

        internal bool RotationNegativeDone
        {
            get; set;
        }

        internal bool BridgeMovementDone
        {
            get; set;
        }

        internal float BridgeDistance { get; set; } = 50f;

        internal float? PostArchiveDistance
        {
            get; set;
        }

        internal int? CaptureCycle() => IsLegacySession ? null : Cycle;

        internal void RestoreCycle(int? cycle)
        {
            if (cycle is < -1 or > 3)
                throw new ArgumentOutOfRangeException(nameof(cycle));

            IsLegacySession = !cycle.HasValue;
            if (cycle.HasValue)
                Cycle = cycle.Value;
        }

        internal void ResetStoryPolicy()
        {
            // Neither the native global nor the static SceneObj arrays are
            // cleared by the ordinary new-story/reset path.
            IsLegacySession = false;
        }

        internal void PublishCycle(int oldPhase)
        {
            ValidatePhase(oldPhase);
            if (IsLegacySession)
                throw new InvalidOperationException("Legacy three-phase sessions do not publish native cycles.");
            Cycle = oldPhase;
        }

        internal int ReadPhase(ScnSceneInfo scene, int allocationOrdinal)
        {
            ValidateOrdinal(allocationOrdinal);
            return _phases[Bank(scene), allocationOrdinal];
        }

        internal void WritePhase(ScnSceneInfo scene, int allocationOrdinal, int phase)
        {
            ValidateOrdinal(allocationOrdinal);
            ValidatePhase(phase);
            _phases[Bank(scene), allocationOrdinal] = phase;
        }

        internal Memento CaptureMemento() => new(this);

        internal void RestoreMemento(Memento previous)
        {
            if (previous == null)
                throw new ArgumentNullException(nameof(previous));
            previous.RestoreTo(this);
        }

        private static int Bank(ScnSceneInfo scene) => (int)scene.SceneType switch
        {
            0 or 2 => 0,
            1 => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(scene), "Unsupported native scene bank."),
        };

        private static void ValidateOrdinal(int allocationOrdinal)
        {
            if ((uint)allocationOrdinal >= SlotsPerBank)
                throw new ArgumentOutOfRangeException(nameof(allocationOrdinal));
        }

        private static void ValidatePhase(int phase)
        {
            if (phase is < 0 or > 3)
                throw new ArgumentOutOfRangeException(nameof(phase));
        }

        // A failed modern load must not contaminate a later recovery attempt
        // whose native cycle=-1 deliberately leaves slot history unchanged.
        // This payload never enters a save slot or an original archive.
        internal sealed class Memento
        {
            private readonly int[,] _phases;
            private readonly int _cycle;
            private readonly bool _legacy;
            private readonly bool _positiveDone;
            private readonly bool _zeroDone;
            private readonly bool _negativeDone;
            private readonly bool _bridgeDone;
            private readonly float _bridgeDistance;
            private readonly float? _postArchiveDistance;

            internal Memento(NativeThreePhaseProcessState process)
            {
                _phases = (int[,])process._phases.Clone();
                _cycle = process.Cycle;
                _legacy = process.IsLegacySession;
                _positiveDone = process.RotationPositiveDone;
                _zeroDone = process.RotationZeroDone;
                _negativeDone = process.RotationNegativeDone;
                _bridgeDone = process.BridgeMovementDone;
                _bridgeDistance = process.BridgeDistance;
                _postArchiveDistance = process.PostArchiveDistance;
            }

            internal void RestoreTo(NativeThreePhaseProcessState process)
            {
                Array.Copy(_phases, process._phases, _phases.Length);
                process.Cycle = _cycle;
                process.IsLegacySession = _legacy;
                process.RotationPositiveDone = _positiveDone;
                process.RotationZeroDone = _zeroDone;
                process.RotationNegativeDone = _negativeDone;
                process.BridgeMovementDone = _bridgeDone;
                process.BridgeDistance = _bridgeDistance;
                process.PostArchiveDistance = _postArchiveDistance;
            }
        }
    }
}
#endif
