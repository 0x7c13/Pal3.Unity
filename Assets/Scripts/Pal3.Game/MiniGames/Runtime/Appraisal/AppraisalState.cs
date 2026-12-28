// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.MiniGames
{
    using System;

    internal enum AppraisalMode
    {
        Study, Comparing, MagnifierArmed, Magnified, CorrectAcknowledgement, FailedAcknowledgement, Result
    }

    internal sealed class AppraisalState
    {
        private const int AllItems = (1 << 5) - 1;
        private readonly Func<int> _nextCorrectSide;
        private readonly double _nativeMillisecondsPerSecond;
        private double _clockMilliseconds;
        private double _timerStartMilliseconds;
        private bool _timerArmed;

        internal AppraisalMode Mode
        {
            get; private set;
        }

        internal bool CanManipulateModel => Mode == AppraisalMode.Magnified || Mode == AppraisalMode.Study && StudyZoomed;

        internal int StudyItem
        {
            get; private set;
        }

        internal bool StudyZoomed
        {
            get; private set;
        }

        internal int CurrentItem
        {
            get; private set;
        }

        internal int CorrectSide
        {
            get; private set;
        }

        internal int SelectedSide { get; private set; } = -1;

        internal int CompletedMask
        {
            get; private set;
        }

        internal int SuccessfulMask
        {
            get; private set;
        }

        internal int UsedMagnifierMask
        {
            get; private set;
        }

        internal int MagnifiersRemaining { get; private set; } = 3;

        internal int ArmedMagnifier { get; private set; } = -1;

        internal int ZoomedSide { get; private set; } = -1;

        internal int Minute { get; private set; } = 1;

        internal int Second
        {
            get; private set;
        }

        internal int RemainingSeconds => Minute * 60 + Second;

        internal int ProgressValue { get; private set; } = 620;

        internal bool Success
        {
            get; private set;
        }

        internal int Score
        {
            get
            {
                int step = 80;
                for (int index = 0; index < 5; index++)
                {
                    if ((SuccessfulMask & (1 << index)) != 0)
                        step += step + index * 20;
                }
                return step + MagnifiersRemaining * 40;
            }
        }

        internal AppraisalState(float nominalSeconds, Func<int> nextCorrectSide)
        {
            if (!float.IsFinite(nominalSeconds) || nominalSeconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(nominalSeconds));
            _nextCorrectSide = nextCorrectSide ?? throw new ArgumentNullException(nameof(nextCorrectSide));
            // The editor's duration option scales the original clock, including its strict Wait gate.
            // Formal gameplay uses60 seconds and therefore exactly1000 native milliseconds per second.
            _nativeMillisecondsPerSecond = 60000d / nominalSeconds;
        }

        internal bool SelectStudy(int index)
        {
            if (Mode != AppraisalMode.Study || !IsItem(index))
                return false;
            StudyItem = index;
            StudyZoomed = true;
            return true;
        }

        internal bool CloseStudyZoom()
        {
            if (Mode != AppraisalMode.Study || !StudyZoomed)
                return false;
            StudyZoomed = false;
            return true;
        }

        internal bool Begin()
        {
            if (Mode != AppraisalMode.Study || !StudyZoomed)
                return false;
            EnterComparison(StudyItem);
            return true;
        }

        internal bool CanSelectQueue(int index) =>
            Mode == AppraisalMode.Comparing && SelectedSide < 0 && index != CurrentItem && IsItem(index) && !IsCompleted(index);

        internal bool SelectQueue(int index)
        {
            if (!CanSelectQueue(index))
                return false;
            EnterComparison(index);
            return true;
        }

        internal bool SelectSide(int side)
        {
            if (side is < 0 or > 1)
                return false;
            if (Mode == AppraisalMode.MagnifierArmed)
            {
                // Native result buttons pop both answers while carrying a magnifier.
                SelectedSide = -1;
                return true;
            }
            if (Mode != AppraisalMode.Comparing)
                return false;
            SelectedSide = SelectedSide == side ? -1 : side;
            return true;
        }

        internal bool Confirm()
        {
            if (Mode != AppraisalMode.Comparing || SelectedSide < 0)
                return false;
            Mode = SelectedSide == CorrectSide ? AppraisalMode.CorrectAcknowledgement : AppraisalMode.FailedAcknowledgement;
            return true;
        }

        internal bool Acknowledge()
        {
            if (Mode == AppraisalMode.FailedAcknowledgement)
            {
                Mode = AppraisalMode.Result;
                return true;
            }
            if (Mode != AppraisalMode.CorrectAcknowledgement)
                return false;
            CompletedMask |= 1 << CurrentItem;
            SuccessfulMask |= 1 << CurrentItem;
            if (CompletedMask == AllItems)
            {
                Success = true;
                Mode = AppraisalMode.Result;
                return true;
            }
            int next = (CurrentItem + 1) % 5;
            while (IsCompleted(next))
                next = (next + 1) % 5;
            EnterComparison(next);
            return true;
        }

        internal bool ArmMagnifier(int index)
        {
            if (Mode != AppraisalMode.Comparing || index is < 0 or > 2 || (UsedMagnifierMask & (1 << index)) != 0)
                return false;
            ArmedMagnifier = index;
            Mode = AppraisalMode.MagnifierArmed;
            return true;
        }

        internal bool Magnify(int side)
        {
            if (Mode != AppraisalMode.MagnifierArmed || side is < 0 or > 1 || MagnifiersRemaining <= 0)
                return false;
            UsedMagnifierMask |= 1 << ArmedMagnifier;
            MagnifiersRemaining--;
            ArmedMagnifier = -1;
            ZoomedSide = side;
            Mode = AppraisalMode.Magnified;
            return true;
        }

        internal bool Recover()
        {
            if (Mode is not (AppraisalMode.MagnifierArmed or AppraisalMode.Magnified))
                return false;
            ArmedMagnifier = ZoomedSide = -1;
            Mode = AppraisalMode.Comparing;
            return true;
        }

        internal bool CancelRound()
        {
            if (Mode is not (AppraisalMode.Study or AppraisalMode.Comparing))
                return false;
            Mode = AppraisalMode.Result;
            return true;
        }

        internal bool IsCompleted(int index) => IsItem(index) && (CompletedMask & (1 << index)) != 0;

        internal void Tick(float delta)
        {
            if (!float.IsFinite(delta) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));
            if (Mode == AppraisalMode.Result)
                return;
            _clockMilliseconds += delta * _nativeMillisecondsPerSecond;
            if (Mode is not (AppraisalMode.Comparing or AppraisalMode.MagnifierArmed))
                return;
            // _TimeMgr samples GetTickCount, not fractional milliseconds. Its first call arms
            // the timer; a successful strict >1000 wait disarms it for the next eligible call.
            double now = Math.Floor(_clockMilliseconds);
            if (!_timerArmed)
            {
                _timerStartMilliseconds = now;
                _timerArmed = true;
                return;
            }
            if (now - _timerStartMilliseconds <= 1000)
                return;
            _timerArmed = false;
            if (--Second < 0)
            {
                Second = 59;
                if (--Minute < 0)
                {
                    Minute = Second = 0;
                    Mode = AppraisalMode.Result;
                }
            }
            ProgressValue = (Second + 2) * 10;
        }

        private void EnterComparison(int index)
        {
            int side = _nextCorrectSide();
            if (side is < 0 or > 1)
                throw new InvalidOperationException("The appraisal random source must choose one of two sides.");
            CurrentItem = index;
            CorrectSide = side;
            SelectedSide = -1;
            ArmedMagnifier = ZoomedSide = -1;
            Mode = AppraisalMode.Comparing;
        }

        private static bool IsItem(int index) => index is >= 0 and < 5;
    }
}
#endif
