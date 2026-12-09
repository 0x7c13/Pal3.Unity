// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Engine.Display
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public enum DisplayPlatformKind
    {
        Desktop,
        Android,
        IOS,
        Other
    }

    public readonly struct DisplayMode : IEquatable<DisplayMode>
    {
        public DisplayMode(int id, double refreshRate, bool hasNativeId = true)
        {
            Id = id;
            RefreshRate = refreshRate;
            HasNativeId = hasNativeId;
        }

        public int Id
        {
            get;
        }

        public double RefreshRate
        {
            get;
        }

        // A fallback rate has no native mode id; a queried native id may be zero.
        public bool HasNativeId
        {
            get;
        }

        public bool Equals(DisplayMode other) => Id == other.Id && RefreshRate == other.RefreshRate && HasNativeId == other.HasNativeId;

        public override bool Equals(object obj) => obj is DisplayMode other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Id, RefreshRate, HasNativeId);
    }

    // Immutable capability data. A display mode is always at the current physical resolution.
    public sealed class DisplayCapabilities
    {
        public DisplayCapabilities(DisplayPlatformKind platform, double currentRefreshRate,
            IEnumerable<DisplayMode> modes, bool supportsDividedVSync = false)
        {
            Platform = platform;
            CurrentRefreshRate = FrameRatePolicy.ValidRate(currentRefreshRate) ? currentRefreshRate : 60;
            DisplayMode[] valid = modes?.Where(mode => FrameRatePolicy.ValidRate(mode.RefreshRate)).ToArray()
                ?? Array.Empty<DisplayMode>();
            Modes = Array.AsReadOnly(valid.Length > 0 ? valid : new[] { new DisplayMode(0, CurrentRefreshRate, hasNativeId: false) });
            SupportsDividedVSync = supportsDividedVSync;
        }

        public DisplayPlatformKind Platform
        {
            get;
        }

        public double CurrentRefreshRate
        {
            get;
        }

        public IReadOnlyList<DisplayMode> Modes
        {
            get;
        }

        public bool SupportsDividedVSync
        {
            get;
        }

        public bool RequiresWholeRefreshIntervals => Platform is DisplayPlatformKind.Android or DisplayPlatformKind.IOS;

        public bool CanConfigureVSync => !RequiresWholeRefreshIntervals;
    }
}
