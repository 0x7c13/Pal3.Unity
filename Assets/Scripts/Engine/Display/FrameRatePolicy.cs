// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    using System;
    using System.Collections.Generic;

    // No Unity or native dependencies: options, selection and pacing share one policy.
    public static class FrameRatePolicy
    {
        private static readonly int[] CommonRates = { 90, 120, 144, 165, 180, 240, 360, 480 };

        public static bool ValidRate(double rate) => double.IsFinite(rate) && rate >= 1 && rate <= 1000;

        public static int NominalRate(double rate)
        {
            if (!ValidRate(rate))
                return 60;
            double nearest = Math.Round(rate);
            return (int)(Math.Abs(rate - nearest) <= .25 ? nearest : Math.Ceiling(rate));
        }

        // The render target is integral, but a display interval can yield a
        // fractional presentation rate (for example 165/2 = 82.5 fps).
        public static double MobileFrameRate(int requested, double refreshRate)
        {
            double refresh = ValidRate(refreshRate) ? refreshRate : 60;
            int nominal = NominalRate(refresh);
            if (Math.Abs(refresh - nominal) <= .25)
                refresh = nominal;
            double cap = requested > 0 ? Math.Min(requested, refresh) : refresh;
            return refresh / Math.Ceiling(refresh / cap);
        }

        public static DisplayMode SelectMode(IReadOnlyList<DisplayMode> modes, int requested)
        {
            DisplayMode best = modes[0];
            double bestFrameRate = MobileFrameRate(requested, best.RefreshRate);
            for (int i = 1; i < modes.Count; i++)
            {
                DisplayMode candidate = modes[i];
                double frameRate = MobileFrameRate(requested, candidate.RefreshRate);
                int nominal = NominalRate(candidate.RefreshRate);
                int bestNominal = NominalRate(best.RefreshRate);
                bool better = frameRate > bestFrameRate || frameRate == bestFrameRate &&
                    (nominal < bestNominal || nominal == bestNominal &&
                        Math.Abs(candidate.RefreshRate - nominal) < Math.Abs(best.RefreshRate - bestNominal));
                if (!better)
                    continue;
                best = candidate;
                bestFrameRate = frameRate;
            }
            return best;
        }

        public static IReadOnlyList<int> AvailableRates(DisplayCapabilities capabilities)
        {
            int maximum = MaximumRate(capabilities);
            // The base caps are always selectable, even when mobile pacing
            // adapts them down (for example, a 60 fps cap on a 90 Hz display).
            var rates = new SortedSet<int> { 30, 60 };
            foreach (int rate in CommonRates)
                if (rate <= maximum && CanOffer(capabilities, rate))
                    rates.Add(rate);
            foreach (DisplayMode mode in capabilities.Modes)
            {
                int rate = NominalRate(mode.RefreshRate);
                if (rate >= 30 && rate <= maximum && CanOffer(capabilities, rate))
                    rates.Add(rate);
            }
            var result = new List<int>(rates.Count + 1) { -1 };
            result.AddRange(rates);
            return result.AsReadOnly();
        }

        // iOS reports the ProMotion ceiling, not a list of switchable modes.
        // Offer 90 as a cap without claiming a fixed 90 Hz display mode.
        public static bool IsIos90Cap(DisplayCapabilities capabilities, int rate) =>
            capabilities.Platform == DisplayPlatformKind.IOS && rate == 90 && NominalRate(capabilities.CurrentRefreshRate) >= rate;

        private static bool CanOffer(DisplayCapabilities capabilities, int rate) =>
            !capabilities.RequiresWholeRefreshIntervals || IsIos90Cap(capabilities, rate) || MobileFrameRate(rate,
                SelectMode(capabilities.Modes, rate).RefreshRate) == rate;

        public static int MaximumRate(DisplayCapabilities capabilities)
        {
            if (!capabilities.RequiresWholeRefreshIntervals)
                return NominalRate(capabilities.CurrentRefreshRate);
            int maximum = 1;
            foreach (DisplayMode mode in capabilities.Modes)
                maximum = Math.Max(maximum, NominalRate(mode.RefreshRate));
            return maximum;
        }

        public static FrameRatePlan Resolve(DisplayCapabilities capabilities, int requested, int configuredVSync)
        {
            int cap = requested > 0 ? requested : MaximumRate(capabilities);
            if (capabilities.RequiresWholeRefreshIntervals)
            {
                DisplayMode selected = SelectMode(capabilities.Modes, cap);
                double presentationRate = MobileFrameRate(cap, selected.RefreshRate);
                // Pass the preference through to Unity's display link. Keep
                // the conservative interval estimate for adaptive resolution.
                if (IsIos90Cap(capabilities, cap))
                    return new FrameRatePlan(cap, 0, selected, presentationRate);

                // Rounding this down would introduce an extra Unity division:
                // target 83 on 165 Hz presents at 82.5; target 82 presents at 55.
                return new FrameRatePlan((int)Math.Ceiling(presentationRate), 0, selected, presentationRate);
            }

            int refresh = NominalRate(capabilities.CurrentRefreshRate);
            int frameRate = Math.Min(cap, refresh);
            int vSync = 0;
            if (configuredVSync > 0)
            {
                int configured = Math.Min(configuredVSync, 4);
                if (refresh / (double)configured <= frameRate)
                {
                    if (configured == 1 || capabilities.SupportsDividedVSync)
                        vSync = configured;
                    // Preserve an explicit every-N-refresh preference. Backends
                    // without divided v-sync emulate its rate with software pacing.
                    frameRate = Math.Min(frameRate, Math.Max(1, refresh / configured));
                }
                else if (capabilities.SupportsDividedVSync && refresh % frameRate == 0 && refresh / frameRate <= 4)
                {
                    vSync = refresh / frameRate;
                }
            }
            // The integer software limit is ignored when DXGI waits for refresh intervals.
            double presentationRateDesktop = vSync > 0 ? capabilities.CurrentRefreshRate / vSync : frameRate;
            return new FrameRatePlan(frameRate, vSync, new DisplayMode(0, capabilities.CurrentRefreshRate, hasNativeId: false),
                presentationRateDesktop);
        }

        public static int NextRate(IReadOnlyList<int> available, int selected)
        {
            for (int i = 0; i < available.Count; i++)
                if (available[i] == selected)
                    return available[(i + 1) % available.Count];
            // A saved preference from another display remains saved until the user acts.
            foreach (int rate in available)
                if (rate > selected)
                    return rate;
            return -1;
        }
    }
}
