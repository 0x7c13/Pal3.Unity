// ------------------------------------------------------------------------
//  Copyright (c) 2021-2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Core.DataReader.Bink
{
    using System;

    /// <summary>
    /// Coordinates Bink video presentation timing against real audio playback progress.
    /// Excludes silence-padded underrun frames from the audio clock so main-thread stalls
    /// self-recover without permanent A/V drift, preserves clock continuity across audio
    /// sample-rate changes, and automatically falls back to wall-clock time if the audio
    /// callback stops progressing (e.g. device failure or audio ending earlier than video).
    /// </summary>
    public sealed class BinkPlaybackClock
    {
        private const double AudioStallFallbackSeconds = 0.25;
        private const double HardSyncThresholdSeconds = 0.05;
        private const double SoftSyncThresholdSeconds = 0.015;
        private const double MaxSingleFrameStallIncrementSeconds = 0.05;
        private const double MaxPreAudioDeltaTimeSeconds = 0.05;

        private readonly bool _hasAudio;
        private int _sampleRate;
        private double _audioClockBaseSeconds;
        private long _lastObservedRealFrames;
        private long _lastObservedUnderrunFrames;
        private double _elapsedSeconds;
        private double _consecutiveAudioStallSeconds;
        private bool _audioFallbackToWallClock;

        public double ElapsedSeconds => _elapsedSeconds;
        public bool IsWallClockFallbackActive => _audioFallbackToWallClock;
        public int SampleRate => _sampleRate;

        public BinkPlaybackClock(bool hasAudio, int sampleRate)
        {
            _hasAudio = hasAudio;
            _sampleRate = sampleRate;
        }

        public void OnSampleRateChanged(
            int newSampleRate,
            long realAudioFramesBeforeSwitch,
            long droppedAudioFramesBeforeSwitch,
            double discardedBufferedSeconds)
        {
            if (_sampleRate > 0)
            {
                _audioClockBaseSeconds += (double)(realAudioFramesBeforeSwitch + droppedAudioFramesBeforeSwitch) / _sampleRate;
            }

            if (discardedBufferedSeconds > 0.0)
            {
                _audioClockBaseSeconds += discardedBufferedSeconds;
            }

            _sampleRate = newSampleRate;
            _lastObservedRealFrames = 0;
            _lastObservedUnderrunFrames = 0;
            _consecutiveAudioStallSeconds = 0.0;
            _audioFallbackToWallClock = false;
        }

        public double Advance(
            double deltaTimeSeconds,
            long realAudioFramesConsumed,
            long underrunFrames,
            long droppedAudioFrames,
            bool hasBufferedAudio,
            bool isEndOfStream)
        {
            double dt = deltaTimeSeconds > 0.0 ? deltaTimeSeconds : 0.0;

            if (!_hasAudio || _sampleRate <= 0)
            {
                _elapsedSeconds += dt;
                return _elapsedSeconds;
            }

            bool realAudioAdvanced = realAudioFramesConsumed > _lastObservedRealFrames;
            bool underrunOccurred = underrunFrames > _lastObservedUnderrunFrames;
            _lastObservedRealFrames = realAudioFramesConsumed;
            _lastObservedUnderrunFrames = underrunFrames;

            if (realAudioAdvanced)
            {
                _consecutiveAudioStallSeconds = 0.0;
                _audioFallbackToWallClock = false;
            }
            else
            {
                // Cap per-frame accumulation so a single long main-thread hitch does not
                // immediately trigger wall-clock fallback before decoding refills the buffer.
                _consecutiveAudioStallSeconds += Math.Min(dt, MaxSingleFrameStallIncrementSeconds);
                if (_consecutiveAudioStallSeconds >= AudioStallFallbackSeconds ||
                    (isEndOfStream && !hasBufferedAudio))
                {
                    _audioFallbackToWallClock = true;
                }
            }

            if (_audioFallbackToWallClock)
            {
                _elapsedSeconds += dt;
                return _elapsedSeconds;
            }

            if (realAudioFramesConsumed == 0 && _audioClockBaseSeconds <= 0.0)
            {
                _elapsedSeconds += Math.Min(dt, MaxPreAudioDeltaTimeSeconds);
                return _elapsedSeconds;
            }

            _elapsedSeconds += dt;
            double audioClock = _audioClockBaseSeconds +
                (double)(realAudioFramesConsumed + droppedAudioFrames) / _sampleRate;

            double diff = audioClock - _elapsedSeconds;
            bool shouldHardSyncOnUnderrun = underrunOccurred &&
                (realAudioAdvanced || dt > HardSyncThresholdSeconds);

            if (shouldHardSyncOnUnderrun || Math.Abs(diff) > HardSyncThresholdSeconds)
            {
                _elapsedSeconds = audioClock;
            }
            else if (realAudioAdvanced && Math.Abs(diff) > SoftSyncThresholdSeconds)
            {
                _elapsedSeconds += diff * 0.25;
            }

            return _elapsedSeconds;
        }
    }
}
