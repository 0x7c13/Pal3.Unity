// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using System.Collections.Generic;
    using AiVectorGB = Core.Primitives.GameBoxVector3;

    // Ctor-only allocation scratch is retained by the same Scene bank. Reset,
    // Destroy, Init, Add and Patrol do not initialize these native fields.
    internal sealed class GhostHuntAiScratch
    {
        internal AiVectorGB WanderDirection;
        internal AiVectorGB Steer;
        internal AiVectorGB Target;
        internal AiVectorGB Start;
        internal readonly GhostHuntAiPath Path = new GhostHuntAiPath();
    }

    internal sealed class AiActor
    {
        internal readonly GhostRecoveryState Recovery;
        internal readonly GhostHuntActorPose Pose;
        internal readonly GhostHuntAiScratch Scratch;

        internal AiActor(GhostRecoveryState recovery, GhostHuntActorPose pose, GhostHuntAiScratch scratch)
        {
            Recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
            Pose = pose ?? throw new ArgumentNullException(nameof(pose));
            Scratch = scratch ?? throw new ArgumentNullException(nameof(scratch));
        }

        internal Func<bool> OwnerAdmission;

        internal bool OwnsCurrentAllocation => OwnerAdmission?.Invoke() ?? true;

        internal int Type;
        internal bool CgMarker = true;

        internal bool HitBusy => Recovery.Busy;
        internal bool FixedFrozen => Recovery.FixedStopped;
        internal bool DirectTrapFlag => Recovery.DirectTrapFlag;

        internal float TrapRemaining;
        internal bool AlphaMode;
        internal float Alpha = 1f;
        internal bool MirrorLatch, HurtLatch;
        internal int State, Behavior, Action;
        internal float CurrentSpeed, CurrentForce;

        internal AiVectorGB Position => Pose.Logical;
        internal float RenderY => Pose.Render.Y;

        internal AiVectorGB Forward = new AiVectorGB(0f, 0f, 1f);
        internal AiVectorGB Side = new AiVectorGB(-1f, 0f, 0f);
        internal AiVectorGB Up = new AiVectorGB(0f, 1f, 0f);
        internal AiVectorGB Velocity, Desired;

        internal AiVectorGB Steer
        {
            get => Scratch.Steer; set => Scratch.Steer = value;
        }

        internal AiVectorGB WanderDirection
        {
            get => Scratch.WanderDirection; set => Scratch.WanderDirection = value;
        }

        internal AiVectorGB Target
        {
            get => Scratch.Target; set => Scratch.Target = value;
        }

        internal AiVectorGB Start
        {
            get => Scratch.Start; set => Scratch.Start = value;
        }

        internal float Radius, HomeX, HomeZ, HomeRange, ChaseRange;
        internal int Layer, TargetLayer, RepathCounter;
        internal int Clearance = 2;
        internal float ModelPlaybackRate = 1f;
        internal float NativeYaw;
        internal bool PathMove, PathOut;
        internal GhostHuntPropState Bait;
        internal GhostHuntAiConfig Config;

        internal bool CanTriggerPurchased => Recovery.DirectTrapFlag || State == 1;
    }

    internal sealed class AiPlayer
    {
        internal AiVectorGB Position;
        internal float RenderY, Radius;
        internal int Layer;
        internal float MirrorRemaining, HurtRemaining;
        internal bool Protected, Present;
    }

    internal sealed class AiWorld
    {
        internal bool ControlEnabled;
        internal int GameState;
        internal float FreeSpeedL, AttackSpeedL;
        internal readonly AiPlayer Player = new AiPlayer();
        internal IReadOnlyList<GhostHuntPropState> Baits = Array.Empty<GhostHuntPropState>();
    }

    internal interface IAiBackend
    {
        double Length(AiVectorGB vector); // A558550 precision unresolved.

        AiVectorGB Normalize(AiVectorGB vector); // A558574 zero/fastsqrt unresolved.

        AiVectorGB Truncate(AiVectorGB vector, float cap); //4100DC.

        void UpdateSteer(AiActor actor, float delta); //411D7A BEFORE FSM dispatch.

        void OnChangeAction(AiActor actor); //410A7A.

        void RequestFast(AiActor actor, AiVectorGB target, int layer, int action); //411416.

        void RequestCached(AiActor actor, AiVectorGB target, int layer, int action, bool forceRepath); //4112B7.

        void RequestReturnHome(AiActor actor, AiVectorGB target, int action); //41102B.

        void ApplyHomeLimit(AiActor actor); //418464.

        void Seek(AiActor actor, float scale); //411743 changes Desired/Steer.

        void FinishBehavior(AiActor actor); //4120E8, including action/velocity effects.

        void Stand(AiActor actor); //4165CD.

        void ModelAction(AiActor actor, string name); //5221D4.

        void ModelRate(AiActor actor, float scale); //52234F.

        void Opacity(AiActor actor, float alpha); //418589.

        void CheckBearTrap(AiActor actor); //518FCB, return ignored by caller.

        bool ContactGetterGate(); //526E74→527046, not guessed input/HUD flag.

        void NeutralContact(AiActor actor); //51740C (blood).

        void PlayerContact(AiActor actor); //51724D, including its own289 guard.
    }

    internal sealed class GhostHuntAiState
    {
        private readonly IAiBackend _engine;

        private static AiVectorGB PositionOf(GhostHuntPropState bait) => new AiVectorGB(bait.Position.X, bait.Position.Y, bait.Position.Z);

        internal GhostHuntAiState(IAiBackend engine) => _engine = engine ?? throw new ArgumentNullException(nameof(engine));

        internal bool DetectsPlayer(AiActor actor, AiPlayer player)
        {
            if (!player.Present || player.Layer != actor.Layer)
                return false; //415AA2..AB4.
            return _engine.Length(GhostHuntAiMath.Subtract(player.Position, actor.Position))
                < (double)actor.ChaseRange * .8f; //415AF5, comparison before spill.
        }

        internal GhostHuntPropState FindBait(AiActor actor, IReadOnlyList<GhostHuntPropState> baits)
        {
            GhostHuntPropState nearest = null;
            float best = 100000f; //518EF1 float memory; equal distance retains first allocation.
            foreach (GhostHuntPropState bait in baits)
            {
                if (bait.InFlight || bait.State == 2 || (bait.ItemType != 0 && bait.ItemType != 1))
                    continue;
                AiVectorGB offset = GhostHuntAiMath.Subtract(actor.Position, PositionOf(bait));
                float distance = (float)_engine.Length(offset); //518F61 explicit spill.
                if ((double)actor.ChaseRange * .8f <= distance)
                    continue;
                if (_engine.Length(offset) >= best)
                    continue;
                best = (float)_engine.Length(offset); //518F8D explicit spill.
                nearest = bait;
            }
            return nearest; //518FBC clears out pointer when nothing qualifies.
        }

        internal void Advance(AiActor actor, AiWorld world, float delta)
        {
            if (actor == null || world?.Player == null)
                throw new ArgumentNullException();
            if (!actor.OwnsCurrentAllocation)
                return;
            if (!(!float.IsNaN(delta) && !float.IsInfinity(delta)) || delta < 0)
                throw new ArgumentOutOfRangeException(nameof(delta));

            if (actor.HitBusy || actor.FixedFrozen)
            {
                return;
            }
            if (actor.TrapRemaining > 0)
            {
                double next = (double)actor.TrapRemaining - delta;
                actor.TrapRemaining = (float)next;
                if (next <= 0)
                {
                    actor.TrapRemaining = 0;
                    Patrol(actor, world);
                }

                return; //41533F, no leftover discovery/contact even at expiry.
            }
            if (actor.AlphaMode)
            {
                if (actor.Alpha >= 1)
                {
                    actor.Alpha = .5f;
                    _engine.Opacity(actor, .5f);
                }
            }
            else if (actor.Alpha < 1)
            {
                double alpha = (double)actor.Alpha + delta;
                actor.Alpha = alpha >= 1 ? 1 : (float)alpha;
                _engine.Opacity(actor, actor.Alpha);
            }
            AiPlayer player = world.Player;
            float distance = (float)_engine.Length(GhostHuntAiMath.Subtract(actor.Position, player.Position)); //4153C9.
            if (actor.Type > 0 && player.MirrorRemaining > 0 && distance < 144)
            {
                actor.Behavior = 0;
                actor.State = 1;
            }
            if (actor.Type > 0 && (player.HurtRemaining > 0 || player.Protected) && distance < 72)
            {
                actor.Behavior = 0;
                actor.State = 1;
            }
            if (actor.MirrorLatch && player.MirrorRemaining <= 0 && actor.Type > 0)
            {
                if (!actor.HurtLatch)
                    actor.State = 0;
                actor.MirrorLatch = false;
            }
            if (actor.HurtLatch && player.HurtRemaining <= 0 && !player.Protected && actor.Type > 0)
            {
                if (!actor.MirrorLatch)
                    actor.State = 0;
                actor.HurtLatch = false;
            }

            _engine.UpdateSteer(actor, delta);
            bool controlCheck = false;
            switch (actor.State)
            {
                case 3:
                    if (!world.ControlEnabled)
                    {
                        return;
                    }
                    actor.PathMove = false;
                    actor.State = 2;

                    _engine.RequestReturnHome(actor, new(actor.HomeX, 0, actor.HomeZ), 1);
                    break;
                case 2:
                    if (actor.Behavior == 0)
                    {
                        actor.State = 0;
                        HomeThenWander(actor);
                        SetActOneLabel(actor, 0x415556);
                        controlCheck = true;
                    }
                    else if (DetectsPlayer(actor, player))
                    {
                        actor.State = 1;
                        Pursuit(actor, world);
                        SetActTwoLabel(actor, 0x4155AA);
                    }
                    else
                        controlCheck = true;
                    break;
                case 1:
                    if (actor.Type > 0 && player.MirrorRemaining > 0 && distance <= 144d * 1.4f)
                    {
                        actor.Behavior = 0;
                        actor.MirrorLatch = true;
                        Evade(actor, player, delta);
                        return;
                    }
                    if (actor.Type > 0 && (player.HurtRemaining > 0 || player.Protected) && distance <= 72)
                    {
                        actor.Behavior = 0;
                        actor.HurtLatch = true;
                        Evade(actor, player, delta);
                        return;
                    }
                    if (actor.Bait != null)
                    {
                        if (actor.Type > 0)
                        {
                            _engine.RequestFast(actor, PositionOf(actor.Bait), player.Layer, 2);
                        }
                        else
                        {
                            actor.Bait = null;
                        }
                    }
                    else if (actor.Type > 0)
                    {
                        actor.Bait = FindBait(actor, world.Baits);

                        _engine.RequestFast(actor, player.Position, player.Layer, 2);
                    }
                    else
                    {
                        _engine.RequestCached(actor, player.Position, player.Layer, 2, false);
                    }
                    _engine.ModelRate(actor, 1);
                    AiVectorGB leash = new((float)((double)actor.Position.X - actor.HomeX), actor.Position.Y,
                        (float)((double)actor.Position.Z - actor.HomeZ));
                    if (_engine.Length(leash) > actor.ChaseRange)
                    {
                        actor.HomeX = actor.Position.X;
                        actor.HomeZ = actor.Position.Z;
                        actor.State = 0;
                        Patrol(actor, world);
                        HomeThenWander(actor);
                        SetActOneLabel(actor, 0x41577A);

                    }
                    else
                        controlCheck = true;
                    break;
                case 0:
                    if (actor.Type > 0)
                    {
                        actor.Bait = FindBait(actor, world.Baits);
                        if (actor.Bait != null)
                        {
                            actor.State = 1;
                            _engine.RequestFast(actor, PositionOf(actor.Bait), actor.Layer, 1);
                        }
                    }
                    if (actor.State != 1 && DetectsPlayer(actor, player))
                    {
                        actor.State = 1;
                        Pursuit(actor, world);
                    }
                    if (actor.State == 1)
                        SetActTwoLabel(actor, 0x415803);
                    else
                    {
                        Patrol(actor, world);
                        _engine.ApplyHomeLimit(actor);
                        controlCheck = true;
                    }
                    break;
            }
            if (controlCheck && !world.ControlEnabled)
            {
                _engine.FinishBehavior(actor);
                _engine.Stand(actor);
                actor.State = 3;
            }
            if (!world.ControlEnabled)
            {
                return;
            }
            if (actor.Behavior != 0)
                Integrate(actor, delta, false);
            else
                Stop(actor);
            _engine.CheckBearTrap(actor); // No early return on trap hit.
            if (actor.Bait != null)
            {
                if (_engine.Length(GhostHuntAiMath.Subtract(actor.Position, PositionOf(actor.Bait))) > actor.Radius)
                    return;
                GhostHuntPropState bait = actor.Bait;
                if (bait.ItemType == 0)
                {
                    _engine.NeutralContact(actor);
                }
                else
                    Patrol(actor, world);
                bait.MarkConsumed();
                actor.Bait = null;
                return;
            }
            if (!player.Present || world.GameState != 4 || !_engine.ContactGetterGate())
                return;
            if (Math.Abs((double)actor.RenderY - player.RenderY) >= 24)
                return;
            if (_engine.Length(GhostHuntAiMath.Subtract(actor.Position, player.Position)) > 2d * player.Radius)
                return;
            _engine.PlayerContact(actor);
        }

        internal void Patrol(AiActor actor, AiWorld world)
        {
            if (!actor.OwnsCurrentAllocation || !actor.CgMarker)
                return; //415239.
            actor.Behavior = 1;
            actor.Action = 1;
            _engine.OnChangeAction(actor);
            actor.CurrentSpeed = (float)((double)world.FreeSpeedL * .5f);
            actor.CurrentForce = (float)((double)actor.CurrentForce * .5f);
            _engine.ModelAction(actor, actor.Type > 0 ? "z3" : "c02");
        }

        private void Pursuit(AiActor actor, AiWorld world)
        {
            _engine.RequestFast(actor, world.Player.Position, world.Player.Layer, 1);
            _engine.OnChangeAction(actor);
            actor.CurrentSpeed = world.AttackSpeedL;
        }

        private void SetActOneLabel(AiActor a, uint source)
        {
            a.Action = 1;
            _engine.ModelAction(a, a.Type > 0 ? "z1" : "c02");
            _engine.ModelRate(a, 1);
        }

        private void SetActTwoLabel(AiActor a, uint source)
        {
            a.Action = 2;
            _engine.ModelAction(a, a.Type > 0 ? "z3" : "c03");
            _engine.ModelRate(a, 1);
        }

        private void HomeThenWander(AiActor a)
        {
            _engine.ApplyHomeLimit(a);
            a.WanderDirection = a.Forward;
        }

        internal void Stop(AiActor a)
        {
            if (!a.OwnsCurrentAllocation)
                return;
            a.Action = 0;
            a.State = 0;
            a.CurrentSpeed = a.CurrentForce = 0;
            _engine.ModelAction(a, a.Type > 0 ? "z1" : "c01");
            //4151F1 does not clear velocity, behavior or DirectTrapFlag.
        }

        private void Evade(AiActor a, AiPlayer p, float delta)
        {
            AiVectorGB direction = _engine.Normalize(GhostHuntAiMath.Subtract(a.Position, p.Position));
            a.Target = new((float)((double)a.Position.X + (float)((double)direction.X * 72)),
                (float)((double)a.Position.Y + (float)((double)direction.Y * 72)),
                (float)((double)a.Position.Z + (float)((double)direction.Z * 72)));
            _engine.Seek(a, 1);
            Integrate(a, delta, true);
        }

        private void Integrate(AiActor a, float delta, bool evasion)
        {
            double scale = (double)delta * (evasion ? 4 : 1);
            float x = evasion ? (float)((double)a.Velocity.X + (float)((double)a.Steer.X * scale))
                : (float)((double)a.Velocity.X + (double)a.Steer.X * scale);
            float z = evasion ? (float)((double)a.Velocity.Z + (double)a.Steer.Z * scale)
                : (float)((double)a.Velocity.Z + (float)((double)a.Steer.Z * scale));
            float cap = evasion ? (float)((double)a.CurrentSpeed * 1.4f) : a.CurrentSpeed;
            a.Velocity = _engine.Truncate(new(x, 0, z), cap);
            // Deliberately no Position += velocity*dt: actor movement is a later
            // native caller; owner must preserve its own collision/height/clock.
        }
    }

}
#endif
