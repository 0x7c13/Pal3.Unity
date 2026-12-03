// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using UnityEngine;

    // Native scalar branches/spills follow 5149C0. A's imported vector helpers
    // are unavailable: the nonzero normalization/length below is a managed
    // compatibility approximation, not a claim of bit-identical engine math.
    internal sealed class GhostHuntTrajectory
    {
        private float _vx;
        private float _vy;
        private float _vz;
        private readonly float _gravity;

        internal GhostHuntTrajectory(Vector3 startUnity, Vector3 targetUnity,
            float heightGB = 5f, float gravityGB = 784f)
            : this(startUnity, targetUnity, heightGB, gravityGB, false)
        {
        }

        // Props already store native coordinates. Converting through Unity
        // can collapse distinct start/target heights and change the branch.
        internal static GhostHuntTrajectory FromGameBoxPositions(Vector3 startGB, Vector3 targetGB,
            float heightGB = 5f, float gravityGB = 784f) =>
            new GhostHuntTrajectory(startGB, targetGB, heightGB, gravityGB, true);

        private GhostHuntTrajectory(Vector3 start, Vector3 target,
            float heightGB, float gravityGB, bool gameBoxPositions)
        {
            if (!Finite(start) || !Finite(target) || !Finite(heightGB)
                || !Finite(gravityGB) || gravityGB <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(gravityGB));
            }

            // Use native units for stored velocity/spills. Unity X is mirrored.
            float sx = gameBoxPositions ? start.x : -start.x * 20f;
            float sy = gameBoxPositions ? start.y : start.y * 20f;
            float sz = gameBoxPositions ? start.z : start.z * 20f;
            float tx = gameBoxPositions ? target.x : -target.x * 20f;
            float ty = gameBoxPositions ? target.y : target.y * 20f;
            float tz = gameBoxPositions ? target.z : target.z * 20f;
            float h = heightGB < 1f ? 1f : heightGB;
            _gravity = gravityGB;

            // 514A2B stores the first sqrt to binary32. Keep later register
            // arithmetic double until each explicit native memory store.
            float a = (float)Math.Sqrt((2d * h) / gravityGB);
            double second;
            if (ty > sy)
            {
                second = Math.Sqrt((2d * Math.Abs((double)h - ((double)ty - sy))) / gravityGB)
                    + (double)h / gravityGB;
            }
            else if (sy > ty)
            {
                second = Math.Sqrt((2d * ((double)a / (2d * gravityGB) + ((double)sy - ty))) / gravityGB)
                    + (double)h / gravityGB;
            }
            else
            {
                second = Math.Sqrt((2d * (Math.Abs((double)ty - sy) + h)) / gravityGB);
            }

            NativeTime = (float)(second + a); // 514AB2 binary32 spill
            float dx = (float)((double)tx - sx);
            float dz = (float)((double)tz - sz);
            float length = (float)Math.Sqrt((double)dx * dx + (double)dz * dz);
            // P gbmath.cpp Normalize fallback; A import body not available.
            float nx = Math.Abs(length) < .005f ? 0f : dx / length;
            float nz = Math.Abs(length) < .005f ? 0f : dz / length;
            double horizontalSpeed = length / (2d * NativeTime);
            _vx = (float)(horizontalSpeed * nx);
            _vz = (float)(horizontalSpeed * nz);
            _vy = (float)((double)NativeTime * gravityGB);
        }

        internal float NativeTime
        {
            get;
        }

        internal bool Descending
        {
            get; private set;
        }

        internal Vector3 VelocityGB => new Vector3(_vx, _vy, _vz);

        // Native vertical-only 514B6E returns this product in a register;
        // owner 518C5B adds native positionY BEFORE rounding to float. A
        // Vector3 return cannot preserve that extra precision by itself.
        internal double LastVerticalOnlyDisplacementGB
        {
            get; private set;
        }

        internal Vector3 Step(float delta, bool verticalOnly = false)
        {
            if (!Finite(delta) || delta < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(delta));
            }

            // 514B17/514B6E returns displacement from OLD velocity. In the
            // vertical-only path X/Z velocity is retained, not zeroed.
            LastVerticalOnlyDisplacementGB = verticalOnly ? (double)_vy * delta : 0d;
            float dx = verticalOnly ? 0f : (float)((double)_vx * delta);
            float dy = (float)((double)_vy * delta);
            float dz = verticalOnly ? 0f : (float)((double)_vz * delta);
            double nextY = (double)_vy - (double)delta * _gravity;
            _vy = (float)nextY;
            // Native fst [vy] leaves the unrounded result on the x87 stack
            // for comparison with 0, before popping it in fcomp.
            Descending = nextY <= 0d;
            return new Vector3(-dx / 20f, dy / 20f, dz / 20f);
        }

        // 518C5B adds the unspilled vertical-only result to a native GB Y
        // before storing once. Do not route this through Step's float Vector3.
        internal float ApplyVerticalOnlyPositionYGB(float positionYGB)
        {
            if (!Finite(positionYGB))
                throw new ArgumentOutOfRangeException(nameof(positionYGB));
            return (float)((double)positionYGB + LastVerticalOnlyDisplacementGB);
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    }
}
#endif
