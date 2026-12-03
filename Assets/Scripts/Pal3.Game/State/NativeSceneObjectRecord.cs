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
    using Newtonsoft.Json;
    using Newtonsoft.Json.Linq;
    using UnityEngine.Scripting;

    // Native ReadScene installs the model-extra block before copying Info and
    // SubObj. Keep these bytes independently of the modern renderer/action.
    [Preserve]
    public sealed record NativeSceneObjectRecord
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

        // Includes the original geometry pointer slot and padding. OnLoad
        // retains its current geometry; these bytes never become a pointer.
        [JsonProperty(Required = Required.Always)]
        public byte[] SubObject
        {
            get; set;
        }

        internal NativeSceneObjectRecord Copy() => this with
        {
            Info = NativeObjectInfo.Copy(Info),
            SubObject = SubObject == null ? null : (byte[])SubObject.Clone(),
        };

        internal bool IsValid() => SubObject is { Length: 36 } &&
            (int)Info.Type is >= 0 and <= byte.MaxValue &&
            NativeArchiveObjectInfo.IsValid(Info, Info.Id, (byte)Info.Type, Info.SwitchState);

        public bool Equals(NativeSceneObjectRecord other) => ReferenceEquals(this, other) ||
            other is not null && string.Equals(ValueText(), other.ValueText(), StringComparison.Ordinal);

        public override int GetHashCode() => ValueText().GetHashCode(StringComparison.Ordinal);

        private string ValueText()
        {
            // Compare the data, including invalid/default DTO values, without
            // invoking Required.Always on this record during serialization.
            var token = JObject.FromObject(new
            {
                Info,
                InteractionCount,
                InteractionState,
                AnimationCompleted,
                SubObject
            });
            // Value equality treats positive and negative zero equally. The
            // canonical text must do the same; byte arrays also need their
            // contents rather than an array-instance hash.
            foreach (JValue value in token.Descendants().OfType<JValue>())
            {
                if (value.Type == JTokenType.Float && Convert.ToDouble(value.Value) == 0d)
                    value.Value = 0d;
            }
            return token.ToString(Formatting.None);
        }

        internal SceneObjectStateOverride ToWaterOverride()
        {
            if (!IsValid() || (int)Info.Type != 53)
                throw new System.ArgumentException("Invalid native water record.");
            NativeSceneObjectRecord copy = Copy();
            return new SceneObjectStateOverride
            {
                NativeWaterRecord = copy,
                IsActivated = copy.Info.InitActive != 0,
                GameBoxPosition = copy.Info.GameBoxPosition,
                GameBoxXRotation = copy.Info.GameBoxXRotation,
                GameBoxYRotation = copy.Info.GameBoxYRotation,
                GameBoxZRotation = copy.Info.GameBoxZRotation,
                LayerIndex = copy.Info.LayerIndex,
                ScriptActivated = copy.Info.ScriptActivated,
                ScriptMoved = copy.Info.ScriptMoved,
                SwitchState = copy.Info.SwitchState,
                TimesCount = copy.Info.Times,
                ScriptMovementRecordEligible = true,
            };
        }
    }
}
#endif
