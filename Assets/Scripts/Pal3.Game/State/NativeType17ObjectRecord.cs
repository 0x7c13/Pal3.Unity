// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.State
{
    using Core.Primitives;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    // The original archive stores logical SubObj data, not the CVD clock,
    // pending Common actions, model messages or the process random stream.
    [Preserve]
    public sealed record NativeType17ObjectRecord
    {
#if PAL3A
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
#endif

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

        internal bool IsValid() =>
            Finite(SubPosition) && Finite(SubVelocity) && float.IsFinite(SubTime);

        internal NativeType17ObjectRecord Copy() => this with { };

        private static bool Finite(GameBoxVector3 value) =>
            float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}
