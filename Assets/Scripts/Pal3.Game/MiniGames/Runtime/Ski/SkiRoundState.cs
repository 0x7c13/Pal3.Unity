// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;

    internal enum SkiRoundMode
    {
        Instructions, Running, Finishing, Result
    }

    // Native UI clocks are independent of the course's motion integrator.
    internal sealed class SkiRoundState
    {
        private readonly double _timerRate;
        private readonly double _ballDelayMilliseconds;
        private readonly List<int> _collected = new();
        private readonly List<double> _collectedAt = new();
        private readonly ReadOnlyCollection<int> _collectedView;
        private double _uiMilliseconds;
        private double _timerMilliseconds;
        private double _timerStarted;
        private double _modalStarted;
        private double _warningStarted;
        private double _ballStarted;
        private bool _timerArmed;
        private bool _modalArmed;
        private bool _warningArmed;
        private bool _ballArmed;
        private bool _snowballStarted;
        private bool _entryUpdated;
        private double _entryAge;
        private double _exitAge;

        internal SkiRoundMode Mode { get; private set; } = SkiRoundMode.Instructions;

        internal int Seconds { get; private set; } = 59;

        internal IReadOnlyList<int> Collected => _collectedView;

        internal bool Success
        {
            get; private set;
        }

        internal int Score => Success ? Seconds * 30 + _collected.Count * 100 : 0;

        internal bool CanAcceptModal
        {
            get; private set;
        }

        internal bool WarningVisible
        {
            get; private set;
        }

        internal int WarningFrame
        {
            get; private set;
        }

        internal bool BallReleased
        {
            get; private set;
        }

        internal float EntryFadeAlpha => (float)Math.Max(0, 1 - _entryAge / 2.5);

        internal float ExitFadeAlpha => (float)Math.Min(1, _exitAge / 2.5);

        internal bool ExitFadeComplete
        {
            get; private set;
        }

        internal SkiRoundState(float durationSeconds = 59, float ballDelaySeconds = .3f)
        {
            if (!float.IsFinite(durationSeconds) || durationSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            if (!float.IsFinite(ballDelaySeconds) || ballDelaySeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(ballDelaySeconds));
            _timerRate = 59000d / durationSeconds;
            _ballDelayMilliseconds = Math.Floor(ballDelaySeconds * 1000d);
            _collectedView = _collected.AsReadOnly();
        }

        internal bool Start()
        {
            if (Mode != SkiRoundMode.Instructions || !CanAcceptModal)
                return false;
            Mode = SkiRoundMode.Running;
            ResetModal();
            _timerArmed = false;
            return true;
        }

        internal bool Collect(int id)
        {
            if (Mode != SkiRoundMode.Running || id is not (6019 or 6029 or 6017) || _collected.Contains(id))
                return false;
            _collected.Add(id);
            _collectedAt.Add(_uiMilliseconds);
            return true;
        }

        internal float CollectionAlpha(int index)
        {
            // HeadMsg type1 holds for1.5 seconds, then fades over2.5.
            double elapsed = (_uiMilliseconds - _collectedAt[index]) / 1000;
            return (int)(Math.Max(0, 1 - Math.Max(0, elapsed - 1.5) / 2.5) * 255) / 255f;
        }

        internal void NotifySnowball()
        {
            if (Mode != SkiRoundMode.Running || WarningVisible)
                return;
            _snowballStarted = true;
            WarningVisible = true;
            WarningFrame = 0;
            _warningArmed = false;
        }

        internal bool Finish(bool success)
        {
            if (Mode is not (SkiRoundMode.Instructions or SkiRoundMode.Running))
                return false;
            Success = Mode == SkiRoundMode.Running && success && Seconds > 0;
            Mode = SkiRoundMode.Finishing;
            WarningVisible = false;
            ResetModal();
            return true;
        }

        internal bool ShowResult(bool stopped)
        {
            if (Mode != SkiRoundMode.Finishing || !stopped || !ExitFadeComplete)
                return false;
            Mode = SkiRoundMode.Result;
            ResetModal();
            return true;
        }

        internal void Tick(float delta, bool advanceEffects = true, bool advancePendingBall = false)
        {
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            _uiMilliseconds += delta * 1000d;
            _timerMilliseconds += delta * _timerRate;
            if (advanceEffects)
                TickEffects(delta);
            if (Mode is SkiRoundMode.Instructions or SkiRoundMode.Result)
            {
                if (Wait(ref _modalArmed, ref _modalStarted, Math.Floor(_uiMilliseconds), 600))
                    CanAcceptModal = true;
            }
            if (_snowballStarted && !BallReleased && (Mode == SkiRoundMode.Running || advancePendingBall) &&
                Wait(ref _ballArmed, ref _ballStarted, Math.Floor(_uiMilliseconds), _ballDelayMilliseconds))
                BallReleased = true;
            if (Mode != SkiRoundMode.Running)
                return;
            if (Seconds > 0 && Wait(ref _timerArmed, ref _timerStarted, Math.Floor(_timerMilliseconds), 1000))
                Seconds--;
            if (WarningVisible && Wait(ref _warningArmed, ref _warningStarted, Math.Floor(_uiMilliseconds), 160))
                WarningFrame = 1 - WarningFrame;
        }

        internal void TickEffects(float delta)
        {
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            // FadeIn alone skips its first update. FadeOut uses ScreenEffect's
            // ordinary first-frame integration and strict age > life completion.
            if (_entryUpdated)
                _entryAge = Math.Min(2.5, _entryAge + delta);
            _entryUpdated = true;
            if (Mode == SkiRoundMode.Finishing)
            {
                if (!ExitFadeComplete)
                {
                    _exitAge += delta;
                    if (_exitAge > 2.5)
                    {
                        _exitAge = 2.5;
                        ExitFadeComplete = true;
                    }
                }
            }
        }

        private void ResetModal()
        {
            CanAcceptModal = false;
            _modalArmed = false;
        }

        private static bool Wait(ref bool armed, ref double started, double now, double milliseconds)
        {
            if (!armed)
            {
                armed = true;
                started = now;
                return false;
            }
            if (now - started <= milliseconds)
                return false;
            armed = false;
            return true;
        }
    }
}
#endif
