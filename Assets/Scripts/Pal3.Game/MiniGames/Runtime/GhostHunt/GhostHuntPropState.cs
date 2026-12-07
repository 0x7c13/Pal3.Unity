// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;

    internal readonly struct PropVectorGB
    {
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;

        internal PropVectorGB(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    internal readonly struct PropRect
    {
        internal readonly int Left;
        internal readonly int Top;
        internal readonly int Right;
        internal readonly int Bottom;

        internal PropRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        // ImportRect proves 558160 = USER32!PtInRect. Do not reuse inclusive
        // owner-raster or purchased-trap rectangle intersection predicates.
        internal bool HalfOpenContains(int x, int y)
            => Left <= x && x < Right && Top <= y && y < Bottom;
    }

    internal interface IPropTrajectory
    {
        bool Descending
        {
            get;
        }

        PropVectorGB StepGB(float delta, bool verticalOnly);

        float ApplyVerticalOnlyYGB(float currentY);
    }

    // Prop positions remain in native GB units through initialization and
    // per-callback motion. The owner controls model/FX/host lifetime.
    internal sealed class MainTrajectoryAdapter : IPropTrajectory
    {
        private readonly GhostHuntTrajectory _trajectory;

        internal MainTrajectoryAdapter(PropVectorGB start, PropVectorGB target)
        {
            _trajectory = GhostHuntTrajectory.FromGameBoxPositions(
                new UnityEngine.Vector3(start.X, start.Y, start.Z),
                new UnityEngine.Vector3(target.X, target.Y, target.Z));
        }

        public bool Descending => _trajectory.Descending;

        public PropVectorGB StepGB(float delta, bool verticalOnly)
        {
            UnityEngine.Vector3 old = _trajectory.VelocityGB;
            _trajectory.Step(delta, verticalOnly);
            // Avoid an extra Unity /20 then GB *20 roundtrip in native normal
            // displacement. Original 514B17 spills old-v*dt directly to float.
            return verticalOnly ? new PropVectorGB(0f, 0f, 0f)
                : new PropVectorGB((float)((double)old.x * delta),
                    (float)((double)old.y * delta), (float)((double)old.z * delta));
        }

        public float ApplyVerticalOnlyYGB(float currentY)
            => _trajectory.ApplyVerticalOnlyPositionYGB(currentY);

    }

    internal delegate bool PropWallQuery(PropVectorGB from, PropVectorGB to, out PropVectorGB hit);

    internal sealed class PropCallbacks
    {
        internal PropWallQuery TryWall;
        internal Func<int> CurrentGlobalSlot;
        // Owner performs 518DC3's real nearby TYPE5/6/active/chain checks.
        // Only AFTER issuing mode2 to a qualifying target does it call
        // prop.MarkIgnited(). Merely landing in slot2 does not consume life.
        internal Action<GhostHuntPropState> FireLanding;
        internal Action<GhostHuntPropState> Removed;
    }

    internal sealed class PropCreateContext
    {
        internal PropVectorGB PlayerRenderGB;
        internal PropVectorGB ClickedGB;
        internal float PlayerYaw;
        internal Func<PropVectorGB, (int X, int Y)> WorldToTileLayer0;
        internal Func<PropVectorGB, float> GroundHeightLayer0GB;
        internal Func<PropVectorGB, PropVectorGB, IPropTrajectory> MakeTrajectory
            = (start, target) => new MainTrajectoryAdapter(start, target);
    }

    internal sealed class GhostHuntPropState
    {
        // 0 blood6701, 1 money6702, 2 fire6703, 3 capture6704.
        internal int ItemType;
        internal PropVectorGB Position;
        internal PropVectorGB Previous;
        internal PropVectorGB Target;
        internal PropRect Rect;
        internal float Age;
        internal bool AgeEnabled;
        internal float Life;
        internal int State;
        internal bool Blocked;
        internal bool InFlight;
        internal bool HasThrow;
        internal float RotationX;
        internal float RotationY;
        internal float RotationZ;
        internal IPropTrajectory Trajectory;

        internal static GhostHuntPropState Create(int itemType, float life, PropCreateContext context)
        {
            if (itemType < 0 || itemType > 3)
                throw new ArgumentOutOfRangeException(nameof(itemType));
            var prop = new GhostHuntPropState
            {
                ItemType = itemType,
                Life = life,
                InFlight = true,
                HasThrow = itemType is 1 or 2,
                RotationX = 0f,
                RotationY = 0f,
                RotationZ = 0f,
            };
            PropVectorGB player = context.PlayerRenderGB;
            if (!prop.HasThrow)
            {
                prop.InFlight = false;
                (int x, int y) = context.WorldToTileLayer0(player);
                prop.Rect = new PropRect(x - 1, y - 1, x + 1, y + 1);
                prop.Position = player;
                // Full render Y, not floor/zero.
                // Previous remains constructor zero in this non-flight path.
                if (itemType == 0)
                    prop.RotationY = context.PlayerYaw;
                return prop;
            }

            // Normalize FULL 3D clicked - (playerRender+Y20), not XZ alone.
            // Preserve the Y20 register value until DY's explicit float spill.
            float dx = (float)((double)context.ClickedGB.X - player.X);
            float dy = (float)((double)context.ClickedGB.Y - ((double)player.Y + 20d));
            float dz = (float)((double)context.ClickedGB.Z - player.Z);
            // Managed/P-compatible normalization. The missing A engine vector
            // implementation remains an explicit numeric compatibility limit.
            float length = (float)Math.Sqrt((double)dx * dx + (double)dy * dy + (double)dz * dz);
            float nx = Math.Abs(length) < .005f ? 0f : dx / length;
            float nz = Math.Abs(length) < .005f ? 0f : dz / length;
            float spawnX = (float)((double)player.X + (double)nx * 20f);
            // 51891F spills Z*20 before adding playerZ; X retains register.
            float spawnZ = (float)((double)player.Z + (float)((double)nz * 20f));
            prop.Position = new PropVectorGB(spawnX, (float)((double)player.Y + 20d), spawnZ);
            prop.Previous = prop.Position;
            float targetX = itemType == 2 ? context.ClickedGB.X
                : (float)((double)spawnX + (double)nx * 280f);
            float targetZ = itemType == 2 ? context.ClickedGB.Z
                : (float)((double)spawnZ + (float)((double)nz * 280f));
            var targetXZ = new PropVectorGB(targetX, 0f, targetZ);
            prop.Target = new PropVectorGB(targetX,
                (float)((double)context.GroundHeightLayer0GB(targetXZ) + 6d), targetZ);
            prop.Trajectory = context.MakeTrajectory(prop.Position, prop.Target);
            return prop;
        }

        internal bool ShouldRemove => ItemType switch
        {
            0 => State == 2 || Age > Life,
            1 or 3 => State == 2,
            2 => Age > Life,
            _ => false,
        };

        internal void MarkConsumed() => State = 2;

        internal void MarkIgnited() => Age = Life;

        internal void Step(float delta, PropCallbacks callbacks)
        {
            if (AgeEnabled)
                Age = (float)((double)Age + delta);
            if (!InFlight || !HasThrow)
                return;
            Previous = Position;
            if (!Blocked)
            {
                PropVectorGB displacement = Trajectory.StepGB(delta, false);
                Position = new PropVectorGB((float)((double)Position.X + displacement.X),
                    (float)((double)Position.Y + displacement.Y),
                    (float)((double)Position.Z + displacement.Z));
                RotationX = (float)((double)RotationX + (double)delta * 800f);
                if (callbacks.TryWall != null)
                {
                    Blocked = callbacks.TryWall(Previous, Position, out PropVectorGB hit);
                    if (Blocked)
                        Position = hit;
                }
            }
            else
            {
                Trajectory.StepGB(delta, true);
                Position = new PropVectorGB(Position.X,
                    Trajectory.ApplyVerticalOnlyYGB(Position.Y), Position.Z);
            }
            if (!Trajectory.Descending)
                return;
            float dx = (float)((double)Target.X - Position.X);
            float dz = (float)((double)Target.Z - Position.Z);
            float horizontal = (float)Math.Sqrt((double)dx * dx + (double)dz * dz);
            if (Position.Y > Target.Y && horizontal > 2f)
                return;
            InFlight = false;
            Position = new PropVectorGB(Position.X, Target.Y, Position.Z);
            AgeEnabled = true;
            RotationX = 0f;
            if (callbacks.CurrentGlobalSlot?.Invoke() == 2)
                callbacks.FireLanding?.Invoke(this);
            // Slots3/4 call4B7D29 ret; other slots have no landing effect.
        }
    }

    internal static class GhostHuntPropStep
    {
        internal static void Advance(List<GhostHuntPropState> props, float delta, PropCallbacks callbacks)
        {
            // Equivalent stable remove_if BEFORE any survivor's age/movement.
            var removed = new List<GhostHuntPropState>();
            for (int index = 0; index < props.Count;)
            {
                GhostHuntPropState prop = props[index];
                if (prop.ShouldRemove)
                {
                    removed.Add(prop);
                    props.RemoveAt(index);
                }
                else
                    index++;
            }
            foreach (GhostHuntPropState prop in removed)
                callbacks.Removed?.Invoke(prop);
            foreach (GhostHuntPropState prop in props)
                prop.Step(delta, callbacks);
        }
    }
}
#endif
