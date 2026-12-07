// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using V = Core.Primitives.GameBoxVector3;

    // Resource/scene boundary. The production owner binds each required
    // operation to the live allocation, current model and native owner map.
    internal sealed class GhostHuntAiServices
    {
        internal Func<int> NextRandom;
        internal Func<bool> ControlEnabled;
        internal Func<AiActor, V, V[]> FindPath;
        internal Func<AiActor, V, bool> CanDirectGo;
        internal Func<AiActor, bool> MouseRayHitsRole;
        internal Func<AiActor, V, bool> CanGoto;
        internal Func<AiActor, V, bool> AutoPosition;
        internal Action<AiActor> PublishRender;
        internal Action<AiActor> Rotate;
        internal Action<AiActor, string> ModelAction;
        internal Action<AiActor, float> ModelRate;
        internal Action<AiActor, float> Opacity;
        internal Action<AiActor> BearTrap;
        internal Func<bool> ContactGate;
        internal Action<AiActor> NeutralContact, PlayerContact;
    }

    // Native game-owned requests/steering and Role.Update movement consumer.
    // A behavior2 is deliberately here, AFTER AI, not added to UpdateSteer.
    internal sealed class GhostHuntAiDriver : IAiBackend
    {
        private readonly GhostHuntAiServices _world;

        internal GhostHuntAiDriver(GhostHuntAiServices world)
        {
            _world = world ?? throw new ArgumentNullException(nameof(world));
        }

        public double Length(V vector) => GhostHuntAiMath.Length(vector);

        public V Normalize(V vector) => GhostHuntAiMath.Normalize(vector);

        public V Truncate(V vector, float cap) => GhostHuntAiMath.Truncate(vector, cap);

        public void ModelAction(AiActor actor, string name)
        {
            if (actor.OwnsCurrentAllocation)
                _world.ModelAction(actor, name);
        }

        public void ModelRate(AiActor actor, float scale)
        {
            if (actor.OwnsCurrentAllocation)
                _world.ModelRate(actor, scale);
        }

        public void Opacity(AiActor actor, float alpha)
        {
            if (actor.OwnsCurrentAllocation)
                _world.Opacity(actor, alpha);
        }

        public void CheckBearTrap(AiActor actor)
        {
            if (actor.OwnsCurrentAllocation)
                _world.BearTrap(actor);
        }

        public bool ContactGetterGate() => _world.ContactGate();

        public void NeutralContact(AiActor actor)
        {
            if (actor.OwnsCurrentAllocation)
                _world.NeutralContact(actor);
        }

        public void PlayerContact(AiActor actor)
        {
            if (actor.OwnsCurrentAllocation)
                _world.PlayerContact(actor);
        }

        public void Seek(AiActor actor, float scale)
        {
            if (actor.OwnsCurrentAllocation)
                GhostHuntAiSteering.Seek(actor, scale);
        }

        public void ApplyHomeLimit(AiActor actor)
        {
            if (actor.OwnsCurrentAllocation)
                GhostHuntAiSteering.Home(actor);
        }

        public void OnChangeAction(AiActor actor)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            GhostHuntAiSteering.ChangeAction(actor);
            // All actual CG definitions are monster-kind2. Generic SelectAct
            // maps0/1/2 toNPC50/52/58 (z1/z3/z3), even forGH04. Its missing
            // entries retain the current model. CG helpers chooseC01/02/03
            // explicitly; do not silently promote every generic action label.
            switch (actor.Action)
            {
                case 0:
                    ModelAction(actor, "z1");
                    break;
                case 1:
                case 3:
                    ModelAction(actor, "z3");
                    break;
                case 2:
                    ModelAction(actor, "z3");
                    break;
            }
            ModelRate(actor, actor.Action == 2 ? 2.4f : 1f);
        }

        public void FinishBehavior(AiActor actor)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            actor.Behavior = 0;
            actor.Action = 0;
            OnChangeAction(actor);
            actor.Velocity = actor.Desired = new V();
            if (actor.PathOut)
            {
                actor.PathOut = false;
                actor.Recovery.ActorEnabled = false;
            }
        }

        // Visible A Stand fields are closed; its protected41D97D model call
        // uses the P-source OnChangeAct compatibility boundary here.
        public void Stand(AiActor actor)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            FinishBehavior(actor);
            actor.Action = 0;
            OnChangeAction(actor);
            actor.Pose.SetWanted(actor.Position);
            actor.PathMove = false;
        }

        public void RequestFast(AiActor actor, V target, int layer, int action)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            actor.Target = target;
            actor.TargetLayer = layer;
            actor.PathMove = true;
            if (actor.Behavior == 2)
            {
                if (layer == actor.Layer)
                    actor.Scratch.Path.Set(new[] { actor.Position, target });
                actor.RepathCounter = unchecked(actor.RepathCounter + 1);
                if (actor.RepathCounter <= 30)
                    return;
            }
            if (actor.CgMarker && actor.Type != 0)
                DirectSeek(actor, target, action);
            else
                WorldPath(actor, target, layer, action);
            actor.RepathCounter = 0;
        }

        public void RequestCached(AiActor actor, V target, int layer, int action, bool forceRepath)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            actor.Target = target;
            actor.TargetLayer = layer;
            actor.PathMove = true;
            if (actor.Behavior != 2)
            {
                WorldPath(actor, target, layer, action);
                actor.RepathCounter = 0;
                return;
            }
            if (layer == actor.Layer && _world.CanDirectGo(actor, target))
            {
                actor.Scratch.Path.Set(new[] { actor.Position, target });
                return;
            }
            if (!forceRepath)
            {
                actor.RepathCounter = unchecked(actor.RepathCounter + 1);
                if (actor.RepathCounter <= 30)
                    return;
            }
            actor.RepathCounter = 0;
            WorldPath(actor, target, layer, action);
        }

        public void RequestReturnHome(AiActor actor, V target, int action) => PathTo(actor, target, action);

        internal void DirectSeek(AiActor actor, V target, int action)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            if (Length(new V(target.X - actor.Position.X, -actor.Position.Y, target.Z - actor.Position.Z)) < 12d)
            {
                actor.Behavior = 0;
                return;
            }
            actor.Action = action;
            actor.Behavior = 4;
            actor.Target = new V(target.X, 0f, target.Z);
            actor.Start = new V(actor.Position.X, 0f, actor.Position.Z);
            OnChangeAction(actor); // Even when action already equals the requested value.
        }

        private void WorldPath(AiActor actor, V target, int layer, int action)
        {
            // Actual CG y01 has one layer. Do not silently implement a whole
            // game portal graph with a modern pathfinding substitute.
            if (layer != 0 || actor.Layer != 0)
                throw new InvalidOperationException("CG native path owner requires the actual single-layer y01 NAV.");
            PathTo(actor, target, action);
        }

        private bool PathTo(AiActor actor, V target, int action)
        {
            if (!actor.OwnsCurrentAllocation)
                return false;
            V offset = new V(target.X - actor.Position.X, -actor.Position.Y, target.Z - actor.Position.Z);
            if (Length(offset) < 12d)
                return true;
            if (_world.ControlEnabled() && _world.MouseRayHitsRole(actor))
                return true;
            V[] points = _world.FindPath(actor, target);
            actor.Scratch.Path.Set(points);
            if (points.Length <= 1)
            {
                FinishBehavior(actor);
                return false;
            }
            actor.Behavior = 2;
            if (actor.Action != action)
            {
                actor.Action = action;
                OnChangeAction(actor);
            }
            return true;
        }

        public void UpdateSteer(AiActor actor, float delta)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            switch (actor.Behavior)
            {
                case 1:
                    GhostHuntAiSteering.Wander(actor, _world.NextRandom);
                    break;
                case 4:
                    Seek(actor, 1f);
                    if (EndpointReached(actor.Position, actor.Start, actor.Target))
                    {
                        V target = actor.Target;
                        FinishBehavior(actor);
                        actor.Pose.SetWanted(target);
                        if (_world.AutoPosition(actor, target))
                            _world.PublishRender(actor);
                    }
                    break;
                    // Native CG only installs wander, direct seek and path follow.
                    // Path2 intentionally retains old steer until Role.Update.
            }
        }

        internal static bool EndpointReached(V position, V start, V target)
        {
            V direction = GhostHuntAiMath.Subtract(target, start);
            double length = LengthStatic(direction);
            if (length < .00005f)
                return true;
            double projection = length > 0 ? GhostHuntAiMath.Dot(direction, GhostHuntAiMath.Subtract(position, start)) / length : 0d;
            if (projection < 0d)
                return false;
            return projection - length > -.1f;
        }

        private static double LengthStatic(V value) => GhostHuntAiMath.Length(value);

        internal void AdvanceMovement(AiActor actor, float delta)
        {
            if (!actor.OwnsCurrentAllocation)
                return;
            if (actor.TrapRemaining > 0f)
                return;
            V velocity = actor.Velocity;
            actor.Velocity = new V(velocity.X, 0f, velocity.Z);
            if (actor.Behavior != 2 && GhostHuntAiMath.Dot(actor.Velocity, actor.Velocity) <= .005f)
                return;
            V beforeLogical = actor.Position, beforeGround = actor.Pose.Ground, beforeRender = actor.Pose.Render;
            if (actor.Behavior == 2)
            {
                if (AdvancePath(actor, delta))
                    FinishBehavior(actor);
            }
            else
            {
                V movement = Truncate(GhostHuntAiMath.Scale(actor.Velocity, delta), 18f);
                V wanted = GhostHuntAiMath.Add(actor.Position, movement);
                actor.Pose.SetWanted(wanted);
                if (!_world.CanGoto(actor, wanted))
                    FinishBehavior(actor);
                else if (_world.AutoPosition(actor, wanted))
                {
                    _world.Rotate(actor);
                    _world.PublishRender(actor);
                }
            }
            if (Math.Abs((double)actor.Pose.Render.Y - beforeRender.Y) > 45d)
            {
                actor.Pose.RestoreCached(beforeLogical, beforeGround, beforeRender);
                FinishBehavior(actor);
            }
        }

        private bool AdvancePath(AiActor actor, float delta)
        {
            V offset = new V(actor.Target.X - actor.Position.X, -actor.Position.Y, actor.Target.Z - actor.Position.Z);
            if (actor.PathMove && GhostHuntAiMath.Dot(offset, offset) < 144f)
                return true;
            if (actor.PathOut && !actor.Recovery.InfoActive)
                return true;
            GhostHuntAiPath path = actor.Scratch.Path;
            if (path.Points.Length < 2)
                throw new InvalidOperationException("Native path behavior has no cached polyline.");
            float distance = path.DistanceAlong(actor.Position);
            float advance = (float)((double)distance + (double)delta * actor.CurrentSpeed);
            if (advance >= path.TotalLength)
            {
                V last = path.Points[path.Points.Length - 1];
                V wanted = new V(last.X, 0f, last.Z);
                actor.Pose.SetWanted(wanted);
                _world.AutoPosition(actor, wanted);
                _world.PublishRender(actor);
                return true;
            }
            V sample = path.At(advance);
            V candidate = new V(sample.X, 0f, sample.Z);
            V step = Normalize(GhostHuntAiMath.Subtract(candidate, actor.Position));
            step = GhostHuntAiMath.Scale(step, (double)delta * actor.CurrentSpeed);
            candidate = GhostHuntAiMath.Add(actor.Position, step);
            actor.Pose.SetWanted(candidate);
            V lookAhead = path.At((float)((double)advance + 48f));
            actor.Velocity = GhostHuntAiMath.Subtract(new V(lookAhead.X, 0f, lookAhead.Z), actor.Position);
            if (!_world.CanGoto(actor, candidate))
                return true;
            _world.AutoPosition(actor, candidate);
            _world.PublishRender(actor);
            _world.Rotate(actor);
            return false;
        }
    }
}
#endif
