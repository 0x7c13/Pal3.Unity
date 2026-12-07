// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.MiniGames
{
    using System;
    using Engine.Extensions;
    using Scene.SceneObjects;
    using UnityEngine;

    internal sealed partial class GhostHuntRound
    {
        internal const double FixedTrapCooldownSeconds = 10d;
        internal const float FixedTrapReadyTimestamp = float.NegativeInfinity;
        private static readonly int[] TrapEffects = { 0, 424, 0, 424, 0, 425, 476, 424, 424 };
        private readonly FixedWork[] _fixedWork = { new(), new() };
        private double _sceneClock;
        private double _absoluteClock;
        private bool _fixedControls;
        private Vector3? _fixedCamera;

        internal static bool IsFixedTrapReady(double absoluteClock, float completedAt) =>
            absoluteClock - completedAt >= FixedTrapCooldownSeconds;

        // CG consumes these positive handles before Scene.Update. An impact
        // published by an object's action cannot deal its area damage here
        // until a subsequent CG update, even if its effect already finished.
        private void ConsumeTrapImpacts()
        {
            foreach (Trap trap in _traps)
            {
                if (trap.EffectHandle <= 0)
                    continue;
                trap.EffectHandle = -1;
                float radius = Radii[trap.Type] * 12 / 20f;
                Area(trap.ImpactPosition, radius, Damage[trap.Type], false);
                if (trap.Type >= 7)
                    continue;
                foreach (Trap other in _traps)
                    if (other.Active && other.Type is 5 or 6 && Vector3.Distance(other.Position, trap.ImpactPosition) <= radius)
                        QueueTrap(other, null, true, .5f);
            }
        }

        private void QueueTrap(Trap trap, Ghost actor, bool flame, float delay)
        {
            if (!trap.Active || trap.Busy || trap.Type is 5 or 6 && !flame)
                return;
            // 42A67D: accepted wood/spear/stone/spike/falling actions sound
            // before enqueue. Oil/powder's shared 42A8C1 flame branch does not.
            if (trap.Type is 0 or 1 or 2 or 3 or 4 or 7 or 8)
                _screen.Context.PlaySound?.Invoke("wd050");
            trap.Busy = true;
            trap.Started = false;
            trap.Context = actor;
            trap.ReadyAt = _sceneClock + delay;
        }

        private void TrapImpact(Trap trap, Ghost actor, Vector3 position, bool keepModel = false)
        {
            if (!keepModel)
                trap.Active = false;
            if (!_recovery.GameOver)
            {
                if (actor != null)
                    Hit(actor, Damage[trap.Type], direct: true);
                trap.ImpactPosition = position;
                int group = TrapEffects[trap.Type];
                if (group > 0)
                    trap.EffectHandle = _stage.AddNativeEffect(group, position, NextEffectSeed(), _screen.Context.PlaySound);
            }
            if (keepModel)
                return;
            trap.Active = trap.Busy = false;
            trap.NativeCarrying = false;
            MiniGameModelStage.SetVisible(trap.Model, false);
        }

        private uint _effectSequence;

        private uint NextEffectSeed() => unchecked(++_effectSequence);

        private void AdvanceTrapAction(Trap trap, float delta)
        {
            if (!trap.Busy || _sceneClock < trap.ReadyAt)
                return;
            if (!trap.Started)
            {
                trap.Started = true;
                // These belong to the first action callback, not its contact
                // scan or eventual impact effect. Busy callbacks must not loop.
                string startSound = trap.Type switch
                {
                    0 or 2 => "wd042", // 43528B, both wood variants.
                    1 => "wd043", // 434E4E, spear.
                    3 => "wd041", // 435691, rolling stone.
                    _ => null
                };
                if (startSound != null)
                    _screen.Context.PlaySound?.Invoke(startSound);
                if (trap.Type is 5 or 6)
                {
                    TrapImpact(trap, null, trap.Position);
                    return;
                }
                if (trap.Type == 4)
                {
                    trap.Cvd.Start();
                    TrapImpact(trap, trap.Context, trap.Position, keepModel: true);
                }
                else
                    trap.Motion = new GhostHuntTrapMotion(trap.Type, trap.Position,
                        GhostHuntTrapAngles.RawDirection(trap.NativeYaw, trap.XRotation, 0f));
            }
            if (trap.Type == 4)
            {
                // This action polls before this object's model update. The
                // completion message generated below belongs to a later poll.
                if (trap.Cvd.ConsumeIsOver())
                {
                    trap.Active = trap.Busy = false;
                    trap.Cvd.StopAtRest();
                    MiniGameModelStage.SetVisible(trap.Model, false);
                }
                return;
            }
            trap.Motion.BeginAdvance(delta, Ground(trap.Position).y);
            trap.Position = trap.Motion.Position;
            trap.XRotation = trap.Motion.XRotation;
            if (trap.Type is 7 or 8)
            {
                if (trap.Motion.Grounded)
                    TrapImpact(trap, null, trap.Position);
            }
            else if (trap.Type is 0 or 2)
            {
                if (trap.Context != null && TrapHitsActor(trap, trap.Context))
                    trap.NativeCarrying = true;
                bool blocked = false;
                if (trap.Context != null && trap.NativeCarrying)
                {
                    Vector3 next = trap.Position + trap.Motion.Velocity * delta;
                    blocked = !CanCarryActor(trap.Context, next) || GhostHuntGeometry.TryHitWalls(_walls, trap.Position, next, out _);
                    if (!blocked)
                    {
                        //435545 Stand, then435557 OnSetPosition. This is an
                        //object action last-writer, not a role AI freeze flag.
                        if (NativeAiOwner(trap.Context))
                            _nativeAiDriver.Stand(trap.Context.Ai);
                        SetGhostNativePosition(trap.Context, trap.Position);
                    }
                    else
                        trap.NativeCarrying = false;
                }
                trap.Motion.CompleteAdvance();
                trap.Position = trap.Motion.Position;
                if (blocked || trap.Motion.WoodAtEndpoint)
                    TrapImpact(trap, trap.Context, trap.Position);
            }
            else if (trap.Context != null && TrapHitsActor(trap, trap.Context))
                TrapImpact(trap, trap.Context, trap.Type == 1 ? trap.Context.Pose.Render.ToUnityPosition() : trap.Position);
            else if (TrapMotionBlocked(trap.Position, trap.Position + trap.Motion.Velocity * delta, out Vector3 impact))
                TrapImpact(trap, null, impact);
            if (trap.Type is not (0 or 2))
                trap.Motion.CompleteAdvance();
            trap.Model.transform.position = trap.Position;
            ApplyTrapRotation(trap);
        }

        private void AdvanceFixedAction(FixedTrap trap, float delta)
        {
            if (!trap.Busy)
                return;
            FixedWork work = _fixedWork[(int)trap.Info.Type - 57];
            if (!trap.Started)
            {
                trap.Started = true;
                SetNativeFrameInput(false);
                _fixedCamera = trap.Target;
                _destination = null;
                _player.SetAction("c01", restart: true);
                _throwRemaining = 0;
                foreach (Ghost ghost in _ghosts)
                {
                    if (!ghost.Recovery.Busy)
                    {
                        StopGhost(ghost);
                    }
                    ghost.FixedStopped = true;
                }
                int count = NextFixedRandom() % 6 + 5;
                work.Points = new Vector3[count];
                work.Handles = new int[count];
                for (int i = 0; i < count; i++)
                {
                    Vector3 direction = new(-(NextFixedRandom() % 100 - 50), 0, NextFixedRandom() % 100 - 50);
                    direction.Normalize();
                    float radius = (NextFixedRandom() % trap.Info.Parameters[2] + 1) / 20f;
                    work.Points[i] = trap.Target + direction * radius;
                }
                work.Center = _stage.AddNativeEffect(trap.Info.Parameters[0], trap.Target, NextEffectSeed(), _screen.Context.PlaySound);
                work.Phase = 0;
                work.Elapsed = 0;
                work.Damaged = false;
            }
            if (work.Phase == 0)
            {
                if (!_stage.NativeEffectIsAlive(work.Center))
                    work.Phase = 1;
                return;
            }
            if (work.Phase == 1)
            {
                for (int i = 0; i < work.Points.Length; i++)
                    work.Handles[i] = _stage.AddNativeEffect(trap.Info.Parameters[1], work.Points[i], NextEffectSeed(), _screen.Context.PlaySound);
                work.Phase = 2;
                return;
            }
            work.Elapsed += delta;
            if (!work.Damaged && work.Elapsed > 1)
            {
                foreach (Vector3 point in work.Points)
                    Area(point, trap.Info.Parameters[5] / 20f, 10, true);
                work.Damaged = true;
            }
            foreach (int handle in work.Handles)
                if (_stage.NativeEffectIsAlive(handle))
                    return;
            _fixedCamera = null;
            SetNativeFrameInput(true);
            foreach (Ghost ghost in _ghosts)
                ghost.FixedStopped = false;
            trap.CompletedAt = (float)_absoluteClock;
            trap.Busy = false;
            work.Points = Array.Empty<Vector3>();
            work.Handles = Array.Empty<int>();
        }

        // 4326CB uses CUtil state/count, independent of the EXE CRT stream
        // consumed by type17, props, actor types, spawn and AI wander.
        private static int NextFixedRandom() => NativeBattleRandom.Next();

        private sealed class FixedWork
        {
            internal int Center, Phase;
            internal float Elapsed;
            internal bool Damaged;
            internal Vector3[] Points = Array.Empty<Vector3>();
            internal int[] Handles = Array.Empty<int>();
        }
    }
}
#endif
