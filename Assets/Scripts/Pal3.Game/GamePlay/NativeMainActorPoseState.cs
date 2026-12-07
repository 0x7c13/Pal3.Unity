// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GamePlay
{
    using System;

    internal readonly struct NativePlayerEntryPose
    {
        internal readonly float? LogicalYGB;
        internal readonly float? NativeYawDegrees;
        internal readonly bool CompatibleHeading;

        internal NativePlayerEntryPose(float? logicalYGB, float? nativeYawDegrees, bool compatibleHeading)
        {
            LogicalYGB = logicalYGB;
            NativeYawDegrees = nativeYawDegrees;
            CompatibleHeading = compatibleHeading;
        }
    }

    // Five global Role instances, not scene NPCs or the pet slot. Native CRT
    // construction establishes Y0 once; NewGame/Load/scene changes do not.
    internal sealed class NativeMainActorPoseState
    {
        private const int MainRoleCount = 5;
        internal static readonly NativeMainActorPoseState Process = new NativeMainActorPoseState(true);
        private readonly NativePlayerEntryPose[] _roles = new NativePlayerEntryPose[MainRoleCount];

        // false represents genuinely unknown prior process state, not fresh0.
        internal NativeMainActorPoseState(bool nativeProcessConstruction)
        {
            if (nativeProcessConstruction)
                for (int id = 0; id < MainRoleCount; id++)
                    _roles[id] = new NativePlayerEntryPose(0f, null, false);
        }

        internal static bool IsMainRole(int id) => id >= 0 && id < MainRoleCount;

        internal NativePlayerEntryPose Read(int id) => IsMainRole(id) ? _roles[id] : default;

        internal void SetLogicalY(int id, float value)
        {
            RequireFinite(value);
            if (!IsMainRole(id))
                return;
            NativePlayerEntryPose old = _roles[id];
            _roles[id] = new NativePlayerEntryPose(value, old.NativeYawDegrees, old.CompatibleHeading);
        }

        internal void InvalidateLogicalY(int id)
        {
            if (!IsMainRole(id))
                return;
            NativePlayerEntryPose old = _roles[id];
            _roles[id] = new NativePlayerEntryPose(null, old.NativeYawDegrees, old.CompatibleHeading);
        }

        // A queued path accepted step may preserve Y or accept wanapos.Y0.
        // Until its native stepping backend is reproduced, only positive zero
        // is identical under both outcomes. Never promote unknown to zero.
        internal void AcceptedAutoPositionStep(int id)
        {
            if (!IsMainRole(id))
                return;
            if (_roles[id].LogicalYGB is { } y && BitConverter.SingleToInt32Bits(y) != 0)
                InvalidateLogicalY(id);
        }

        // Call at the actual AMove state10 UPDATE, not merely on enqueue.
        internal void NativeSpaceStep(int id) => SetLogicalY(id, 0f);

        internal void SetNativeYaw(int id, float value, bool compatible = false)
        {
            RequireFinite(value);
            if (!IsMainRole(id))
                return;
            _roles[id] = new NativePlayerEntryPose(_roles[id].LogicalYGB, value, compatible);
        }

        // Scene rebinding has not been proved to use40D3CF(copy=true).
        // Keep a known value only if either possible source has identical bits.
        internal void UnprovenSelection(int source, int destination)
        {
            if (!IsMainRole(destination))
                return;
            NativePlayerEntryPose from = Read(source);
            NativePlayerEntryPose to = Read(destination);
            float? y = SameBits(from.LogicalYGB, to.LogicalYGB) ? to.LogicalYGB : null;
            float? yaw = SameBits(from.NativeYawDegrees, to.NativeYawDegrees) ? to.NativeYawDegrees : null;
            _roles[destination] = new NativePlayerEntryPose(y, yaw,
                from.CompatibleHeading || to.CompatibleHeading);
        }

        private static bool SameBits(float? first, float? second) => first.HasValue && second.HasValue &&
            BitConverter.SingleToInt32Bits(first.Value) == BitConverter.SingleToInt32Bits(second.Value);

        internal void CopyRole(int source, int destination)
        {
            if (IsMainRole(destination))
                _roles[destination] = Read(source);
        }

        // The separate native frame owns these same global roles while its
        // scene is displayed by the minigame stage. A known render height is
        // still not a substitute for a missing logicalY value.
        internal void ApplyNativeFramePose(int id, NativePlayerEntryPose pose)
        {
            if (!IsMainRole(id))
                return;
            if (pose.LogicalYGB is { } y)
                RequireFinite(y);
            if (pose.NativeYawDegrees is { } yaw)
                RequireFinite(yaw);
            _roles[id] = pose;
        }

        // Isolation/rollback only. This is deliberately NOT a save/arc reader.
        internal NativePlayerEntryPose[] CaptureForIsolation() => (NativePlayerEntryPose[])_roles.Clone();

        internal void RestoreForIsolation(NativePlayerEntryPose[] state)
        {
            if (state == null || state.Length != MainRoleCount)
                throw new ArgumentException(nameof(state));
            foreach (NativePlayerEntryPose role in state)
            {
                if (role.LogicalYGB is { } y)
                    RequireFinite(y);
                if (role.NativeYawDegrees is { } yaw)
                    RequireFinite(yaw);
            }
            state.CopyTo(_roles, 0);
        }

        private static void RequireFinite(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));
        }
    }
}
#endif
