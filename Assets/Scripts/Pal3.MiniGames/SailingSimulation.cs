// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.MiniGames
{
    using System;

    public enum SailingStepResult
    {
        Travel, Sunk, Transfer, Finished
    }

    public interface ISailingMap
    {
        bool IsClear(float x, float z);

        float Height(float x, float z);

        SailingStepResult Destination(float x, float z);
    }

    public struct SailingState
    {
        public float X, Y, Z, Speed, SideSpeed, TargetSpeed;
        public int Health;
        public bool TouchingBank;
    }

    // One native 60 Hz step, shared by live scenes and the detached workbench.
    public static class SailingSimulation
    {
        private const float BankReboundDistance = 1.58f / 20;
        private const float BankReleaseMargin = BankReboundDistance * 2;

        public static float GearSpeed(int gear) => gear switch { <= 0 => .28f, 1 => .68f, 2 => 1.26f, _ => 1.6f };

        public static SailingStepResult Step(ref SailingState state, float turn, float width, float length,
            float speedScale, ISailingMap map, MiniGameRandom random)
        {
            state.Speed = MoveTowards(state.Speed, state.TargetSpeed, .018f);
            state.SideSpeed = Math.Clamp(state.SideSpeed - Math.Clamp(turn, -1, 1) * .058f * 1.96f, -state.Speed, state.Speed);
            float x = state.X - state.SideSpeed / 20 * speedScale, z = state.Z + state.Speed / 20 * speedScale;
            float away = 0;
            // Native corner order: front-right, front-left, rear-right, rear-left.
            for (int corner = 0; corner < 4; corner++)
            {
                float dx = (corner & 1) == 0 ? width / 2 : -width / 2;
                float dz = corner < 2 ? length / 2 : -length / 2;
                if (!map.IsClear(x + dx, z + dz))
                {
                    away = -Math.Sign(dx);
                    break;
                }
            }
            if (away != 0)
            {
                // A continuous scrape is one impact, not sixty damage awards per second.
                if (!state.TouchingBank)
                    state.Health = Math.Max(0, state.Health - random.Range(83, 117));
                state.TouchingBank = true;
                state.X += away * BankReboundDistance;
                if (state.Health == 0)
                    return SailingStepResult.Sunk;
            }
            else
            {
                // The rebound can make the next exact footprint clear for a frame while
                // lateral drift still scrapes the same bank. Release only after the hull
                // plus a margin wider than that rebound has genuinely cleared the shore.
                if (state.TouchingBank && HasBankClearance(map, x, z, width, length))
                    state.TouchingBank = false;
                state.X = x;
                state.Z = z;
            }
            float height = map.Height(state.X, state.Z);
            if (float.IsFinite(height))
                state.Y = MoveTowards(state.Y, height + 58f / 20, .16f);
            return map.Destination(state.X, state.Z);
        }

        private static bool HasBankClearance(ISailingMap map, float x, float z, float width, float length)
        {
            for (int corner = 0; corner < 4; corner++)
            {
                float dx = (corner & 1) == 0 ? width / 2 + BankReleaseMargin : -width / 2 - BankReleaseMargin;
                float dz = corner < 2 ? length / 2 + BankReleaseMargin : -length / 2 - BankReleaseMargin;
                if (!map.IsClear(x + dx, z + dz))
                    return false;
            }
            return true;
        }

        private static float MoveTowards(float value, float target, float delta) =>
            Math.Abs(target - value) <= delta ? target : value + Math.Sign(target - value) * delta;
    }
}
