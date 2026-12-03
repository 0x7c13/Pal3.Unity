// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.State
{
    using Core.Primitives;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    // These are the native extra model fields and SubObj logical payload.
    // The switch phase at SceneObj+100 is process scratch, not archive data.
    [Preserve]
    public sealed record NativeThreePhaseObjectRecord
    {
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
        public byte NonBlocking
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
        public byte SubBoxState
        {
            get; set;
        }

        [JsonProperty(Required = Required.Always)]
        public float SubTime
        {
            get; set;
        }

        internal bool IsValid() =>
            Finite(SubPosition) && Finite(SubVelocity) && float.IsFinite(SubTime);

        internal NativeThreePhaseObjectRecord Copy() => this with { };

        private static bool Finite(GameBoxVector3 vector) =>
            float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);
    }
}
#endif
