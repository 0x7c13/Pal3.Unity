// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    using System;
    using System.Collections.Generic;

    // Coordinates pure policy and a platform port. It neither stores user
    // preferences nor changes Unity globals, so it can be tested without a Player.
    public sealed class DisplayController : IDisplaySettings, IDisposable
    {
        private readonly IDisplayPlatform _platform;
        private double _pollAfter;
        private bool _dirty = true;
        private int _requested = int.MinValue;
        private int _vSync = int.MinValue;
        private bool _disposed;
        private bool _initialReadAvailable = true;

        public DisplayController(IDisplayPlatform platform)
        {
            _platform = platform ?? throw new ArgumentNullException(nameof(platform));
            Capabilities = _platform.ReadCapabilities();
            AvailableRates = FrameRatePolicy.AvailableRates(Capabilities);
            Plan = FrameRatePolicy.Resolve(Capabilities, -1, 0);
        }

        public event Action Changed;

        public DisplayCapabilities Capabilities
        {
            get; private set;
        }

        public IReadOnlyList<int> AvailableRates
        {
            get; private set;
        }

        public FrameRatePlan Plan
        {
            get; private set;
        }

        // A submitted mode is only a preference: retain the observed display
        // rate until the platform actually reports that the switch took effect.
        public double AdaptedFrameRate => Capabilities.RequiresWholeRefreshIntervals
            ? FrameRatePolicy.MobileFrameRate(Plan.FrameRate, Capabilities.CurrentRefreshRate)
            : Plan.PresentationRate;

        public void Update(double now, int requested, int vSync)
        {
            if (_disposed)
                return;
            bool preferencesChanged = requested != _requested || vSync != _vSync;
            bool capabilitiesChanged = false;
            bool poll = _dirty || now >= _pollAfter;
            if (poll)
            {
                DisplayCapabilities next = _initialReadAvailable ? Capabilities : _platform.ReadCapabilities();
                _initialReadAvailable = false;
                capabilitiesChanged = !Equivalent(Capabilities, next);
                if (capabilitiesChanged)
                {
                    Capabilities = next;
                    AvailableRates = FrameRatePolicy.AvailableRates(next);
                }
                _pollAfter = now + 1;
            }
            if (!_dirty && !preferencesChanged && !poll)
                return;

            FrameRatePlan nextPlan = FrameRatePolicy.Resolve(Capabilities, requested, vSync);
            // Reads never submit an old plan. Reconcile once, after selection,
            // including pending receipts/retries when capabilities are unchanged.
            _platform.Apply(nextPlan);
            bool notify = _dirty || preferencesChanged || capabilitiesChanged;
            Plan = nextPlan;
            _requested = requested;
            _vSync = vSync;
            _dirty = false;
            if (notify)
                Changed?.Invoke();
        }

        private static bool Equivalent(DisplayCapabilities left, DisplayCapabilities right)
        {
            // Ignore sub-millihertz reporting noise, while retaining meaningful
            // fractional-rate changes and all native mode-id changes.
            const double rateTolerance = .001;
            if (left.Platform != right.Platform || Math.Abs(left.CurrentRefreshRate - right.CurrentRefreshRate) > rateTolerance ||
                left.SupportsDividedVSync != right.SupportsDividedVSync || left.Modes.Count != right.Modes.Count)
                return false;
            for (int i = 0; i < left.Modes.Count; i++)
            {
                DisplayMode first = left.Modes[i];
                DisplayMode second = right.Modes[i];
                if (first.Id != second.Id || first.HasNativeId != second.HasNativeId ||
                    Math.Abs(first.RefreshRate - second.RefreshRate) > rateTolerance)
                    return false;
            }
            return true;
        }

        public void Invalidate()
        {
            _dirty = true;
            _initialReadAvailable = false;
            _platform.Invalidate();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _platform.Dispose();
            Changed = null;
        }
    }
}
