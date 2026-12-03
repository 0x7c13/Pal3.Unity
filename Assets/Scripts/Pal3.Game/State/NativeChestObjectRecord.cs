// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using System;
    using System.Linq;
    using Core.DataReader.Scn;
    using Core.Primitives;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    // The saved Info/Sub and model extra are independent of live action and
    // CVD clocks. Native OnLoad restores its own geometry pointer after copy.
    [Preserve]
    public sealed record NativeChestObjectRecord
    {
        [JsonProperty(Required = Required.Always)]
        public ScnObjectInfo Info
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public int InteractionCount
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public int InteractionState
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public byte AnimationCompleted
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public GameBoxVector3 SubPosition
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public GameBoxVector3 SubVelocity
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public byte SubState
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public byte SubBoxState
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public float SubTime
        {
            get; set;
        }

        internal NativeChestObjectRecord Copy() => this with { Info = CopyInfo(Info) };

        internal bool IsValid() => (int)Info.Type is 26 or 41 && Info.Name != null &&
            Info.Parameters is { Length: 6 } && Info.RawParameters is { Length: 6 } &&
            Info.RawParameters.All(float.IsFinite) && Info.Reserved is { Length: 44 } &&
            Info.Path.GameBoxWaypoints is { Length: 16 } && Info.Path.GameBoxWaypoints.All(Finite) &&
            Finite(Info.GameBoxPosition) &&
            Finite(Info.GameBoxBoundsMin) && Finite(Info.GameBoxBoundsMax) &&
            float.IsFinite(Info.GameBoxXRotation) && float.IsFinite(Info.GameBoxYRotation) &&
            float.IsFinite(Info.GameBoxZRotation) && Finite(SubPosition) && Finite(SubVelocity) && float.IsFinite(SubTime);

        internal static ScnObjectInfo CopyInfo(ScnObjectInfo info) => NativeObjectInfo.Copy(info);

        private static bool Finite(GameBoxVector3 value) =>
            float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}
#endif
