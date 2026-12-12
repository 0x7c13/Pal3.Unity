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
        public int BankReboundDirection;

        public bool TouchingBank => BankReboundDirection != 0;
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
            int preferred = state.TouchingBank ? state.BankReboundDirection :
                Math.Sign(turn != 0 ? turn : -state.SideSpeed);
            int away = ReboundDirection(map, x, z, width, length, preferred);
            if (away != 0)
            {
                // A continuous scrape is one impact, not sixty damage awards per second.
                if (!state.TouchingBank)
                    state.Health = Math.Max(0, state.Health - random.Range(83, 117));

                // At a bend the first blocked corner can push the hull through the bank.
                // Slide the other way if possible, otherwise keep the last safe position.
                float rebound = away * BankReboundDistance;
                if (ReboundDirection(map, state.X + rebound, state.Z, width, length) == 0)
                {
                    state.X += rebound;
                }
                else if (ReboundDirection(map, state.X - rebound, state.Z, width, length) == 0)
                {
                    state.X -= rebound;
                    away = -away;
                }
                state.BankReboundDirection = away;
                if (state.Health == 0)
                    return SailingStepResult.Sunk;
            }
            else
            {
                if (state.TouchingBank && HasBankClearance(map, x, z, width, length))
                    state.BankReboundDirection = 0;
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
            // Expanding the hull can move a corner past a short bank while it still
            // scrapes the side. Check the margin around each original sample instead.
            // Its full span is smaller than one navigation tile.
            float left = x - BankReleaseMargin, right = x + BankReleaseMargin;
            float rear = z - BankReleaseMargin, front = z + BankReleaseMargin;
            return ReboundDirection(map, left, front, width, length) == 0 &&
                ReboundDirection(map, right, front, width, length) == 0 &&
                ReboundDirection(map, left, rear, width, length) == 0 &&
                ReboundDirection(map, right, rear, width, length) == 0;
        }

        private static int ReboundDirection(ISailingMap map, float x, float z, float width, float length,
            int preferred = 0)
        {
            float right = x + width / 2, left = x - width / 2;
            float front = z + length / 2, rear = z - length / 2;
            // If both bow corners hit together, use the rudder or existing drift
            // to choose a side. Keep sliding that way until clear of the bank.
            if (!map.IsClear(right, front))
                return preferred > 0 && !map.IsClear(left, front) ? 1 : -1;
            if (!map.IsClear(left, front))
                return 1;
            if (!map.IsClear(right, rear))
                return -1;
            if (!map.IsClear(left, rear))
                return 1;
            // Short obstacles in M04/1 can fit between the bow and stern.
            if (!map.IsClear(right, z))
                return -1;
            if (!map.IsClear(left, z))
                return 1;
            return map.IsClear(x, z) ? 0 : -1;
        }

        private static float MoveTowards(float value, float target, float delta) =>
            Math.Abs(target - value) <= delta ? target : value + Math.Sign(target - value) * delta;
    }
}
