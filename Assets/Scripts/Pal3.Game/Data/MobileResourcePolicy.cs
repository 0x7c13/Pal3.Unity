// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Data
{
    using System;

    // Calibrate on actual GLES uploads. The render thread can still be draining
    // the upload queue after loading has finished.
    internal sealed class MobileResourcePolicy
    {
        private const int MinimumBatch = 64;
        private const double StallSeconds = 0.15;
        private const double SevereStallSeconds = 0.5;
        private readonly long _budget;
        private int _startCount;
        private int _remaining;
        private double _last;
        private bool _slow;
        private bool _previousLoadStalled;
        private bool _pressure;

        internal MobileResourcePolicy(int memoryMiB)
        {
            // Reserve at most 1/96 of reported RAM between transitions.
            if (CanKeepStreet(memoryMiB))
                _budget = Math.Min(120, memoryMiB / 96) * 1024L * 1024;
        }

        internal static bool CanKeepStreet(int memoryMiB) => memoryMiB >= 3072;

        internal bool Observing => _remaining > 0;

        internal long BudgetBytes => _slow && !_pressure ? _budget : 0;

        // Allow the previous and outgoing sets to coexist until the new scene
        // reclaims its textures. The spare budget is released at EndLoad.
        internal long TransitionBudgetBytes => BudgetBytes * 2;

        internal void BeginLoad(int uploads)
        {
            Cancel();
            _startCount = uploads;
        }

        internal void EndLoad(int uploads, double now)
        {
            if (_slow || _pressure || _budget == 0 || uploads - _startCount < MinimumBatch)
                return;
            _last = now;
            _remaining = 2;
        }

        internal void ExcludeCollectionTime(double seconds)
        {
            if (Observing)
                _last += seconds;
        }

        internal void Sample(double now)
        {
            if (!Observing)
                return;
            double delta = now - _last;
            _last = now;
            _remaining--;
            if (delta >= StallSeconds)
            {
                // Ignore an isolated moderate hitch, e.g. first shader use.
                _slow = _previousLoadStalled || delta >= SevereStallSeconds;
                _previousLoadStalled = true;
                Cancel();
            }
            else if (!Observing)
                _previousLoadStalled = false;
        }

        internal void Cancel() => _remaining = 0;

        internal void OnLowMemory()
        {
            _pressure = true;
            Cancel();
        }
    }
}
