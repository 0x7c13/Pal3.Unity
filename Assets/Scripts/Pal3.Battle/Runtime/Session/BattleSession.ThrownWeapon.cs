// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;
    using System.Collections.Generic;

    public sealed class BattleThrownWeaponSnapshot
    {
        public string Actor
        {
            get;
        }

        public BattleMovementPoint Position
        {
            get;
        }

        public BattleMovementPoint RotationDegrees
        {
            get;
        }

        public bool Active
        {
            get;
        }

        public int ThrownItemId
        {
            get;
        }

        public long PresentationTick
        {
            get;
        }

        internal BattleThrownWeaponSnapshot(string actor, long presentationTick, int item, BattleMovementPoint from, BattleMovementPoint to,
            float elapsed, float duration)
        {
            Actor = actor;
            PresentationTick = presentationTick;
            ThrownItemId = item;
            Active = true;
            float progress = elapsed / duration;
            float dx = to.X - from.X;
            float dz = to.Z - from.Z;
            Position = new BattleMovementPoint(from.X + dx * progress,
                32 + 80 * progress * (1 - progress), from.Z + dz * progress);
            RotationDegrees = new BattleMovementPoint(800 * elapsed, (float)(Math.Atan2(dx, dz) * 180 / Math.PI), 0);
        }

        internal BattleThrownWeaponSnapshot(string actor, BattleThrownWeapon projectile, long presentationTick)
        {
            Actor = actor;
            PresentationTick = presentationTick;
            Position = projectile.Position;
            RotationDegrees = projectile.Rotation;
            Active = projectile.Active;
        }
    }

    public sealed partial class BattleSession
    {
        private sealed class ThrownWeaponRun
        {
            internal Actor Source;
            internal ActionRun Command;
            internal BattleThrownWeapon Projectile;
            internal bool RestoreQueued;
        }

        private readonly Dictionary<string, ThrownWeaponRun> _thrownWeapons = new(StringComparer.Ordinal);

        public IReadOnlyList<BattleThrownWeaponSnapshot> ThrownWeapons
        {
            get
            {
                if (_thrownWeapons.Count == 0 && _abilityPresentations.Count == 0)
                    return Array.Empty<BattleThrownWeaponSnapshot>();

                var snapshots = new List<BattleThrownWeaponSnapshot>();
                CopyThrownWeapons(snapshots);
                return snapshots.AsReadOnly();
            }
        }

        public void CopyThrownWeapons(List<BattleThrownWeaponSnapshot> snapshots)
        {
            snapshots.Clear();
            foreach (ThrownWeaponRun run in _thrownWeapons.Values)
                snapshots.Add(new BattleThrownWeaponSnapshot(run.Source.Initial.InstanceId, run.Projectile, run.Source.PresentationTick));
            foreach (var entry in _abilityPresentations)
            {
                AbilityPresentationRun stage = entry.Value;
                if (stage.EquipmentFlight != null && stage.Owner.Run is { EndRequested: false } run && run.Id == entry.Key)
                    snapshots.Add(stage.EquipmentFlight);
            }
            if (snapshots.Count > 1)
                snapshots.Sort((left, right) => _byId[left.Actor].NativeIndex.CompareTo(_byId[right.Actor].NativeIndex));
        }

        private void AdvanceThrownWeapon(Actor actor)
        {
            if (!_thrownWeapons.TryGetValue(actor.Initial.InstanceId, out ThrownWeaponRun run))
                return;
            run.Projectile.Advance(actor.Alive);
            SetWeaponDrawingEnabled(actor.Initial.InstanceId, run.Projectile.WeaponVisible);
            if (run.Projectile.HitThisPass)
            {
                run.Command.NextHit++;
                ResolveActionMarker(actor, run.Command);
            }
            if (run.Projectile.RestoreRequested && !run.RestoreQueued)
            {
                run.RestoreQueued = true;
                PushThrownWeaponRestore(actor);
            }
        }

        private void AdvanceThrownWeaponBody(Actor actor, PhysicalBodyState body, PhysicalBodyTask task)
        {
            if (task.Kind == BattlePhysicalBodyKind.ThrownWeapon)
            {
                if (!task.Executed)
                {
                    var projectile = new BattleThrownWeapon(actor.Position, task.Destination);
                    _thrownWeapons[actor.Initial.InstanceId] = new ThrownWeaponRun { Source = actor, Command = task.Run, Projectile = projectile };
                    body.Pose = BattlePose.Attacking;
                    body.BladeSeconds = .25f;
                    TryPlayBodyAnimation(actor, body.Profile.ThrownStart, true, body.Pose, 61);
                    task.Executed = true;
                }
                BattleThrownWeapon projectileState = _thrownWeapons[actor.Initial.InstanceId].Projectile;
                projectileState.AdvanceBody(GetBodyBinding(actor).LastPoppedMarker, actor.Alive);
                SetWeaponDrawingEnabled(actor.Initial.InstanceId, projectileState.WeaponVisible);
                task.Finished = projectileState.BodyFinished;
                return;
            }
            if (!task.Executed)
            {
                body.Pose = BattlePose.Attacking;
                TryPlayBodyAnimation(actor, body.Profile.ThrownReturn, true, body.Pose, 62);
                task.Executed = true;
            }
            BattlePhysicalMarkerKind? marker = GetBodyBinding(actor).LastPoppedMarker;
            if (marker is BattlePhysicalMarkerKind.Catched or BattlePhysicalMarkerKind.Over || !actor.Alive)
            {
                if (_thrownWeapons.TryGetValue(actor.Initial.InstanceId, out ThrownWeaponRun run))
                    run.Projectile.FinishRestore();
                SetWeaponDrawingEnabled(actor.Initial.InstanceId, true);
                if (marker == BattlePhysicalMarkerKind.Catched)
                {
                    body.Pose = BattlePose.Idle;
                    TryPlayBodyAnimation(actor, body.Profile.Animation(BattlePose.Idle), true, body.Pose, 32);
                }
                task.Finished = true;
            }
        }

        private void PushThrownWeaponRestore(Actor actor)
        {
            PhysicalBodyState body = PhysicalBody(actor);
            body.Pushed = body.PushExecuted = false;
            actor.HurtUntil = checked((int)SimulationTick);
            actor.Dodging = false;
            RestartOrdinaryAbilityBodyAfterPush(actor);
            if (body.Tasks.Count > 0 && body.Tasks[0].DiscardOnPush)
                body.Tasks.RemoveAt(0);
            if (body.Tasks.Count > 0)
                body.Tasks[0].Executed = false;
            else if (actor.Movement != null)
            {
                body.PausedMovement = actor.Movement.Plan;
                body.PausedMovementRestoresFacing = actor.MovementRestoresFacing;
                body.PausedBlend = actor.Movement.Blend;
                body.PausedAnimation = GetBodyBinding(actor).CurrentAnimation;
                body.PausedPose = GetBodyBinding(actor).LogicalPose;
                body.PausedNativeAction = GetBodyBinding(actor).RequestedNativeActionIndex;
            }
            actor.Movement = null;
            actor.MovementRestoresFacing = false;
            body.Tasks.Insert(0, new PhysicalBodyTask { Kind = BattlePhysicalBodyKind.RestoreThrownWeapon, DiscardOnPush = true });
        }

        private void CancelOwnedThrownWeapon(Actor actor, ActionRun run)
        {
            // Natural command completion leaves the projectile independent.
            // An explicit cancellation must not destroy an older command's flight.
            if (_thrownWeapons.TryGetValue(actor.Initial.InstanceId, out ThrownWeaponRun thrown) && ReferenceEquals(thrown.Command, run))
                ClearActorThrownWeapon(actor.Initial.InstanceId);
        }

        private void ClearActorThrownWeapon(string actorId)
        {
            if (_thrownWeapons.Remove(actorId))
                SetWeaponDrawingEnabled(actorId, true);
        }

        private void ClearThrownWeapons()
        {
            foreach (ThrownWeaponRun run in _thrownWeapons.Values)
                SetWeaponDrawingEnabled(run.Source.Initial.InstanceId, true);
            _thrownWeapons.Clear();
        }
    }
}
