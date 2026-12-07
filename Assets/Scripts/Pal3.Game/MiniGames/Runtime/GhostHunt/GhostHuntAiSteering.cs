// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using V = Core.Primitives.GameBoxVector3;

    // A imports Length/Normalize from the absent engine. This explicitly uses
    // ordinary-sqrt, P-source-compatible vector math, not bit-exact A engine math.
    // Keep this local: Core.Cross has an unrelated historical first-axis typo.
    internal static class GhostHuntAiMath
    {
        internal static V Subtract(V a, V b) => new V(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        internal static V Add(V a, V b) => new V(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        internal static V Scale(V a, double scale) => new V((float)(a.X * scale), (float)(a.Y * scale), (float)(a.Z * scale));

        internal static float Dot(V a, V b) => (float)((double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z);

        internal static double Length(V a) => (float)Math.Sqrt((double)a.X * a.X + (double)a.Y * a.Y + (double)a.Z * a.Z);

        internal static V Normalize(V a)
        {
            double length = Length(a);
            // P gbmath.cpp47..77 and GBZERO_TOLERANCE=.005f. The A engine
            // body is unavailable; this is an explicit source-compatible rule.
            if (length < .005f)
                return new V(0f, 1f, 0f);
            return new V((float)(a.X / length), (float)(a.Y / length), (float)(a.Z / length));
        }

        internal static V Truncate(V a, float cap)
        {
            double length = Length(a);
            return length > cap ? Scale(a, cap / length) : a;
        }

        internal static float StandingRadius(float x, float z) => (float)(Math.Sqrt((double)x * x + (double)z * z) * .4f);

        internal static int StandingClearance(float x, float z)
        {
            double radius = Math.Sqrt((double)x * x + (double)z * z) * .4f;
            return Math.Clamp((int)Math.Max(1d, radius / 12d - 1d), 2, 6);
        }

        internal static V Cross(V a, V b) => new V((float)((double)a.Y * b.Z - (double)a.Z * b.Y),
            (float)((double)a.Z * b.X - (double)a.X * b.Z), (float)((double)a.X * b.Y - (double)a.Y * b.X));
    }

    internal sealed class GhostHuntAiConfig
    {
        internal float FreeSpeedL, WalkForce, RunSpeed, RunForce, AttackSpeedL;
        internal readonly float[] FreeSpeed = new float[4];
        internal readonly float[] AttackSpeed = new float[3];
        internal readonly float[] FreeRange = new float[4];
        internal int MoveSpeedLevel, ChaseSpeedLevel, MoveRangeLevel;
        internal float AttackRange;

        internal float CreatedHomeRange => MoveRangeLevel == 0 || MoveRangeLevel == 1 ? FreeRange[1]
            : MoveRangeLevel == 2 ? FreeRange[2] : MoveRangeLevel == 3 ? FreeRange[3] : 0f;

        internal static GhostHuntAiConfig Read(Func<string, float> scalar, int move, int chase, int range)
        {
            var config = new GhostHuntAiConfig
            {
                FreeSpeedL = scalar("FreeSpeedL"),
                WalkForce = scalar("WalkForce"),
                RunSpeed = scalar("PRunSpeed"),
                RunForce = scalar("RunForce"),
                AttackSpeedL = scalar("AttackSpeedL"),
                AttackRange = scalar("AttackRange"),
                MoveRangeLevel = range,
                MoveSpeedLevel = move,
                ChaseSpeedLevel = chase
            };
            config.FreeSpeed[1] = scalar("FreeSpeedS");
            config.FreeSpeed[2] = scalar("FreeSpeedM");
            config.FreeSpeed[3] = config.FreeSpeedL;
            config.FreeRange[1] = scalar("FreeRangeS");
            config.FreeRange[2] = scalar("FreeRangeM");
            config.FreeRange[3] = scalar("FreeRangeL");
            config.AttackSpeed[0] = scalar("AttackSpeedS");
            config.AttackSpeed[1] = scalar("AttackSpeedM");
            config.AttackSpeed[2] = config.AttackSpeedL;
            return config;
        }

    }

    internal static class GhostHuntAiSteering
    {
        // 41201B stores third/second/first CRT values as XYZ before Normalize.
        // No draw occurs in Add, Reset, Create or Patrol.
        internal static V UnitRandom(Func<int> next)
        {
            float scale = 2f / 32767f;
            float first = (float)(next() * (double)scale - 1d);
            float second = (float)(next() * (double)scale - 1d);
            float third = (float)(next() * (double)scale - 1d);
            return GhostHuntAiMath.Normalize(new V(third, second, first));
        }

        internal static void Seek(AiActor actor, float weight)
        {
            V offset = GhostHuntAiMath.Subtract(actor.Target, actor.Position);
            double length = GhostHuntAiMath.Length(offset);
            // A performs division before multiplying each component. Preserve
            // its stage boundaries; the zero-vector engine boundary is explicit.
            actor.Desired = GhostHuntAiMath.Scale(offset, actor.CurrentSpeed / length);
            actor.Desired = GhostHuntAiMath.Scale(actor.Desired, weight);
            actor.Steer = GhostHuntAiMath.Truncate(GhostHuntAiMath.Subtract(actor.Desired, actor.Velocity), actor.CurrentForce);
        }

        internal static void Wander(AiActor actor, Func<int> next)
        {
            float strength = (float)((double)actor.CurrentForce * .2f);
            V jitter = UnitRandom(next);
            V old = actor.WanderDirection;
            actor.WanderDirection = GhostHuntAiMath.Normalize(new V(
                (float)((double)old.X + (float)(jitter.X * (double).2f)), old.Y,
                (float)((double)old.Z + (float)(jitter.Z * (double).2f))));
            V local = actor.WanderDirection;
            // 40CE54: local.x*side + local.y*up + local.z*forward.
            // 40CE54 spills X/Y partials, while the Z chain remains on the
            // x87 stack until its final store. Retain those distinct stages.
            float x = (float)((double)(float)(actor.Side.X * (double)local.X) + (float)(actor.Up.X * (double)local.Y));
            float y = (float)((double)(float)(actor.Side.Y * (double)local.X) + (float)(actor.Up.Y * (double)local.Y));
            double z = actor.Side.Z * (double)local.X + actor.Up.Z * (double)local.Y;
            V global = new V((float)((double)x + (float)(actor.Forward.X * (double)local.Z)),
                (float)((double)y + (float)(actor.Forward.Y * (double)local.Z)),
                (float)(z + actor.Forward.Z * (double)local.Z));
            V wander = GhostHuntAiMath.Scale(global, strength);
            V forward = GhostHuntAiMath.Scale(actor.Forward, (double)strength * 1.414f);
            actor.Steer = GhostHuntAiMath.Truncate(GhostHuntAiMath.Add(forward, wander), (float)((double)actor.CurrentForce * .3f));
            V result = actor.Steer;
            actor.Steer = new V(result.X, 0f, result.Z);
        }

        internal static void Home(AiActor actor)
        {
            V position = actor.Position;
            V predicted = new V((float)((double)position.X + actor.Velocity.X * (double)1.4f), 0f,
                (float)((double)position.Z + (float)(actor.Velocity.Z * (double)1.4f)));
            V home = new V(actor.HomeX, 0f, actor.HomeZ);
            float distance = (float)GhostHuntAiMath.Length(GhostHuntAiMath.Subtract(predicted, home));
            if (distance <= actor.HomeRange && actor.Behavior != 0)
                return;
            actor.WanderDirection = GhostHuntAiMath.Normalize(GhostHuntAiMath.Subtract(home, position));
            double strength = ((double)distance - actor.HomeRange) * 1.4f;
            actor.Steer = GhostHuntAiMath.Truncate(GhostHuntAiMath.Add(actor.Steer,
                GhostHuntAiMath.Scale(actor.WanderDirection, strength)), actor.CurrentForce);
        }

        internal static void ChangeAction(AiActor actor)
        {
            if (actor.Action < 0 || actor.Action >= 64)
                actor.Action = 0;
            switch (actor.Action)
            {
                case 0:
                case 5:
                case 7:
                    actor.CurrentSpeed = 0f;
                    actor.CurrentForce = 0f;
                    actor.Velocity = actor.Desired = new V();
                    break;
                case 2:
                    actor.CurrentSpeed = actor.Config.RunSpeed;
                    actor.CurrentForce = actor.Config.RunForce;
                    break;
                case 1:
                case 3:
                    actor.CurrentForce = actor.Config.WalkForce;
                    if (actor.State == 1)
                    {
                        int index = actor.Config.ChaseSpeedLevel;
                        actor.CurrentSpeed = actor.Config.AttackSpeed[index == 1 ? 1 : index == 2 ? 2 : 0];
                    }
                    else
                    {
                        int index = actor.Config.MoveSpeedLevel;
                        actor.CurrentSpeed = actor.Config.FreeSpeed[index >= 0 && index < 3 ? index : 3];
                    }
                    break;
            }
        }
    }
}
#endif
