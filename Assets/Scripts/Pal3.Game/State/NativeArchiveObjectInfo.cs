// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System.Linq;
    using Core.DataReader.Scn;
    using Core.Primitives;

    internal static class NativeArchiveObjectInfo
    {
        internal static bool IsValid(ScnObjectInfo info, byte id, byte type, byte switchState) =>
            info.Id == id && (int)info.Type is >= 0 and <= byte.MaxValue &&
            (byte)info.Type == type && info.SwitchState == switchState &&
            info.Name != null && info.FailedMessage != null && info.DependentSceneName != null && info.SfxName != null &&
            info.Parameters is { Length: 6 } && info.RawParameters is { Length: 6 } &&
            info.RawParameters.All(float.IsFinite) && info.Reserved is { Length: 44 } &&
            info.Path.GameBoxWaypoints is { Length: 16 } && info.Path.GameBoxWaypoints.All(Finite) &&
            Finite(info.GameBoxPosition) && Finite(info.GameBoxBoundsMin) && Finite(info.GameBoxBoundsMax) &&
            float.IsFinite(info.GameBoxXRotation) && float.IsFinite(info.GameBoxYRotation) &&
            float.IsFinite(info.GameBoxZRotation);

        private static bool Finite(GameBoxVector3 value) =>
            float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}
#endif
