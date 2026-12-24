// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public sealed partial class BattleSession
    {
        private readonly BattleStageScheduler _stage = new();
        private readonly List<Actor> _stageActors = new();

        public IReadOnlyList<BattleStageTaskSnapshot> StageTasks => _stage.Snapshot();

        private sealed class AbilityStageJob : IBattleStageJob
        {
            private readonly BattleSession _session;
            private readonly Actor _actor;
            private readonly ActionRun _run;

            internal AbilityStageJob(BattleSession session, Actor actor, ActionRun run)
            {
                _session = session;
                _actor = actor;
                _run = run;
            }

            public bool Advance(BattleStageContext context) => _session.AdvanceAbilityStage(_actor, _run, context);
        }

        private sealed class ReturnHomeStageJob : IBattleStageJob
        {
            private readonly BattleSession _session;
            private readonly Actor _actor;

            internal ReturnHomeStageJob(BattleSession session, Actor actor)
            {
                _session = session;
                _actor = actor;
            }

            public bool Advance(BattleStageContext context) =>
                !HasFormationMovement(_actor) && !_session.PhysicalBodyBusy(_actor) && context.Tick >= _actor.HurtUntil;
        }

        private void ResumeOriginalAtb() => _coAttackAtbPaused = false;

        // MagicWait has no stage task. Until the system thread checks for a
        // formation-dependent combo, the submitted command still owns its place.
        private static bool HasPendingStageAction(ActionRun run) =>
            run is { StageHandle: null } &&
            run is not { Kind: BattleAction.Skill, SystemStarted: true, Casting: true, AwaitingBodyIdle: false };

        private int StageTaskCount(Actor actor) => _stage.CountOwner(actor.Initial.InstanceId) +
            (HasPendingStageAction(actor.Run) ? 1 : 0);

        // Each pass can change other actors' runs. Snapshot membership before dispatch.
        private List<Actor> StageActors(Func<BattleSession, ActionRun, bool> include, bool orderById = false)
        {
            _stageActors.Clear();
            foreach (Actor actor in _actors)
                if (actor.Run != null && include(this, actor.Run))
                    _stageActors.Add(actor);
            if (orderById && _stageActors.Count > 1)
                _stageActors.Sort((a, b) => a.Run.Id.CompareTo(b.Run.Id));
            return _stageActors;
        }

        // System threads prepare a stage action before ATB/state/AI and stage traversal.
        private void PrepareStageActions()
        {
            foreach (Actor actor in StageActors(static (_, run) => run.AwaitingBodyIdle))
                ResumeHurtSelectedCommand(actor);
            PrepareFleeThreads();
            if (Status != BattleSessionStatus.Running)
                return;
            PrepareAiActions();
            PreparePhysicalThreads();
            PrepareCoAttackThreads();
            foreach (Actor actor in StageActors(static (_, run) => !run.SystemStarted && !run.AwaitingBodyIdle, orderById: true))
            {
                actor.Run.SystemStarted = true;
                if (actor.Run.Kind == BattleAction.Flee)
                    StartFleeAction(actor, actor.Run);
                else if (actor.Run.Kind == BattleAction.Transform)
                    StartPal3ATransformAction(actor, actor.Run);
                else if (!TryReplaceWithCoAttack(actor, actor.Run) && !TryStartPhysicalStage(actor, actor.Run))
                    StartMagicSwordAction(actor, actor.Run);
            }
            foreach (Actor actor in StageActors(static (session, run) => run.EndRequested && run.Ability == null &&
                !session.IsFleeStageRun(run) && !session.IsCoAttackRun(run) && !session.IsPhysicalRun(run)))
                Cancel(actor, "physical stage received an end request");
            foreach (Actor actor in StageActors(static (session, run) => run.Ability != null &&
                !run.AwaitingBodyIdle && !session.IsCoAttackRun(run), orderById: true))
            {
                ActionRun run = actor.Run;
                if (run == null)
                    continue;
                if (run.Casting)
                {
                    if (run.EndRequested || actor.Gauge < FullGauge)
                        Cancel(actor, "casting lost its first gauge");
                    continue;
                }
                if (run.StageHandle is { } handle)
                {
                    if ((_stage.IsFinished(handle) || !_stage.IsActive(handle)) && (run.EndRequested || SimulationTick - run.TimelineOriginTick >= run.Timing.MinimumEndTick))
                        Finish(actor);
                    continue;
                }
                ScheduleAbilityStage(actor, run);
            }
        }

        private void ScheduleAbilityStage(Actor actor, ActionRun run)
        {
            if (run.Ability == null || run.Casting || run.StageHandle.HasValue || IsCoAttackRun(run))
                return;
            if (_stage.TryAdd(actor.Initial.InstanceId, "ability", new AbilityStageJob(this, actor, run),
                BattleStageScheduler.TimeAt(SimulationTick), out BattleStageHandle handle, autoDelete: false))
            {
                run.StageHandle = handle;
                if (run.Kind == BattleAction.Item && !run.Ability.IsEquipmentThrow && !run.ItemConsumed)
                {
                    ConsumeItemAtStart(actor, run.Ability);
                    run.ItemConsumed = true;
                }
            }
            else
                Cancel(actor, "stage action allocation failed");
        }

        private bool AdvanceAbilityStage(Actor actor, ActionRun run, BattleStageContext context)
        {
            if (actor.Run != run || Status != BattleSessionStatus.Running)
                return true;
            if (IsMagicSwordAbility(run.Ability))
                return AdvanceMagicSwordStage(actor, run, context);
            if (_scenario.Variant == "PAL3A" && run.Ability?.Id == BattlePal3ARules.PengxuTransformSkill)
                return AdvancePal3APengxuStage(actor, run, context);
            if (TryAdvanceAbilityPresentation(actor, run, context, out bool presentationFinished))
                return presentationFinished;
            long stageStart = run.TimelineOriginTick + run.Timing.PreparationTicks;
            int elapsed = checked((int)(context.Tick - stageStart));
            if (elapsed < 0)
                return false;
            run.Elapsed = checked((int)(context.Tick - run.TimelineOriginTick));
            if (!run.StageStarted)
            {
                if (!run.ElementWheel && run.Ability.IsMagic && GetCostEstimate(new BattleCommand(actor.Initial.InstanceId, BattleAction.Skill,
                    run.Target, run.Ability.Id)).Any(cost => cost.Required > cost.Available))
                {
                    run.AbilityResolved = true;
                    return true;
                }
                if (HasFormationMovement(actor) || context.Tick < actor.HurtUntil || !TryGrabStageBody(actor, context.Handle))
                    return false;
                run.StageStarted = true;
                if (run.ElementWheel && actor.Alive && !run.EndRequested)
                    IncrementProgress(24);
                CountPal3ASpiritCaptureAct(actor, run);
                run.BodyElapsed = 0;
                run.BodyRestartPending = true;
            }
            while (run.NextHit < run.Timing.HitTicks.Count)
            {
                bool reached = run.Timing.NativeWorkTimeSeconds is { } seconds
                    ? (double)context.Time - BattleStageScheduler.TimeAt(stageStart) >= seconds
                    : elapsed >= run.Timing.HitTicks[run.NextHit];
                if (!reached)
                    break;
                run.NextHit++;
                if (actor.Alive && !actor.Escaped)
                    ResolveActionMarker(actor, run);
                if (actor.Run != run || Status != BattleSessionStatus.Running)
                    return true;
            }
            bool finished = run.EndRequested || run.NextHit >= run.Timing.HitTicks.Count && elapsed >= run.Timing.AnimationTicks &&
                run.BodyElapsed >= run.Timing.BodyAnimationTicks && context.Tick >= actor.HurtUntil &&
                context.Tick - run.TimelineOriginTick >= run.Timing.MinimumEndTick - 1;
            if (finished)
                ReleaseStageBody(actor, context.Handle);
            return finished;
        }

        private void AdvanceAbilityBody(Actor actor, ActionRun run)
        {
            if (HasActivePal3AFormBody(actor) || _scenario.Variant == "PAL3A" && run.Ability?.Id == BattlePal3ARules.PengxuTransformSkill)
                return;
            if (TryAdvanceExternalEffectBody(actor, run))
                return;
            if (TryAdvanceOrdinaryAbilityBody(actor, run))
                return;
            if (!run.StageStarted || SimulationTick < actor.HurtUntil || !actor.ModelAlive)
                return;
            if (run.BodyRestartPending)
                run.BodyRestartPending = false;
            else
                run.BodyElapsed++;
        }

        private void FixNativeState()
        {
            foreach (Actor actor in _actors)
            {
                if (actor.Hp <= 0)
                {
                    actor.Alive = false;
                    actor.States.Remove(BattleState.Dying);
                    actor.States[BattleState.Death] = new BattleStatusInstance(BattleState.Death, 0, short.MaxValue, true);
                }
                else if (actor.Hp < actor.Attributes[0] / 10)
                    actor.States[BattleState.Dying] = new BattleStatusInstance(BattleState.Dying, 0, short.MaxValue, true);
            }
        }

        private void UpdateModelLife(Actor actor)
        {
            if (actor.Escaped)
                return;
            if (actor.Alive)
            {
                if (!actor.ModelAlive && actor.Hp > 0)
                    actor.ModelAlive = true;
                return;
            }
            // FixState changes data life first. A lethal hit still plays the
            // queued block; the body becomes dead only when that work ends.
            if (actor.ModelAlive && SimulationTick >= actor.HurtUntil && !HasFormationMovement(actor) && !PhysicalBodyBusy(actor) &&
                (actor.Run == null || _catalog is IBattlePhysicalTimings && actor.Run.Ability == null || actor.Run.EndRequested || actor.Run.Ability != null &&
                    actor.Run.BodyElapsed >= actor.Run.Timing.BodyAnimationTicks))
            {
                HideDefeatedModel(actor);
                actor.PoseStarted = checked((int)SimulationTick);
            }
        }

        private void HideDefeatedModel(Actor actor)
        {
            actor.ModelAlive = false;
            if (actor.Initial.Side == BattleSide.Enemy)
                RefreshPendingAbilityTargets();
        }

        private void RequestRoleEnd(Actor actor)
        {
            RequestPhysicalRoleEnd(actor);
            if (actor.Run != null)
                actor.Run.EndRequested = true;
            actor.States.Clear();
            actor.Guard = actor.Ready = false;
            actor.Gauge = actor.CastGauge = 0;
            ReleaseManualControlIfInvalid();
        }

        private bool QueueReturnHomeStage(Actor actor)
        {
            return _stage.TryAdd(actor.Initial.InstanceId, "return home", new ReturnHomeStageJob(this, actor),
                BattleStageScheduler.TimeAt(SimulationTick), out _);
        }

        private bool QueueNumber(Actor actor, int resource, int signedValue, float duration,
            bool blockBody, bool miss = false, bool dodgeBody = false, bool recovery = false, bool critical = false)
        {
            if (Definitions == null)
                return false;
            var number = new BattleStageNumber(duration, context =>
            {
                int offset = _random.Next() % 32;
                // Freeze the native anchor at activation. Repainting and replay
                // must not resample an actor which has since moved or vanished.
                BattleMovementPoint anchor = miss || resource is 10 or 16 ? actor.Home : actor.Position;
                _events.Add(new BattleEvent
                {
                    Tick = Tick,
                    Kind = BattleEventKind.NumberShown,
                    Target = actor.Initial.InstanceId,
                    Resource = resource,
                    RequestedDelta = signedValue,
                    RandomState = _random.State,
                    NumberOffset = offset,
                    DurationSeconds = duration,
                    NumberActivationTick = context.Tick,
                    NumberStartedTime = blockBody || dodgeBody ? context.Time : context.CreatedTime,
                    NumberPosition = new BattleMovementPoint(anchor.X, miss ? anchor.Y + 80 : 50, anchor.Z),
                    NumberIsMiss = miss,
                    NumberIsRecovery = recovery,
                    Critical = critical,
                    Detail = miss ? "native miss" : "native resource number"
                });
            }, blockBody || dodgeBody ? _ => PushBodyBlock(actor, dodgeBody) : null);
            // ChangeMoney schedules ShowCost without a source command. The payer
            // anchors the number but owns no task that would prevent formation changes.
            string owner = resource == 10 ? string.Empty : actor.Initial.InstanceId;
            return _stage.TryAdd(owner, miss ? "miss number" : "resource number", number, BattleStageScheduler.TimeAt(SimulationTick), out _);
        }

        private void PushBodyBlock(Actor actor, bool dodge = false)
        {
            if (!actor.ModelAlive || Has(actor, BattleState.Paralysis) || Has(actor, BattleState.Sleep))
            {
                if (actor.ModelAlive && !dodge)
                    ShowOriginalHitFlash(actor);
                return;
            }
            actor.PoseStarted = (int)SimulationTick;
            actor.Dodging = dodge;
            int duration = dodge ? (_catalog as IBattleDodgeTimings)?.Dodge(actor.Initial.InstanceId) ?? 1 : _catalog.Hurt(actor.Initial.InstanceId);
            actor.HurtUntil = checked((int)SimulationTick + Math.Max(1, duration));
            if (PushPhysicalBody(actor, dodge))
                return;
            RestartOrdinaryAbilityBodyAfterPush(actor);
            ActionRun run = actor.Run;
            if (run != null && !run.Casting)
            {
                if (run.Ability != null)
                {
                    _abilityPresentations.TryGetValue(run.Id, out AbilityPresentationRun stage);
                    if (stage?.UsesBodyBinding == true)
                        return;
                    if (run.BodyElapsed < run.Timing.BodyAnimationTicks)
                    {
                        bool magicBody = stage != null
                            ? stage.Profile.Kind is BattleAbilityStageKind.Magic or BattleAbilityStageKind.ElementWheel
                            : !IsMagicSwordAbility(run.Ability) && !run.Ability.IsItem &&
                                (run.ElementWheel || run.Ability.IsMagic || actor.Initial.Side != BattleSide.Ally || (actor.Definition?.Identity ?? 0) < 0);
                        if (run.StageStarted && !run.BodyRestartPending && magicBody)
                            run.BodyElapsed = Math.Max(run.Timing.BodyAnimationTicks, stage?.Profile.BodyAnimationTicks ?? 0);
                        else
                        {
                            run.BodyElapsed = 0;
                            run.BodyRestartPending = true;
                        }
                    }
                }
                else if (run.Kind is BattleAction.Attack or BattleAction.Defend)
                {
                    bool afterHit = run.Kind == BattleAction.Attack && run.NextHit > 0;
                    run.DiscardRemainingHits = afterHit;
                    if (!afterHit)
                        run.Elapsed = 0;
                    Add(BattleEventKind.Interrupted, actor.Initial.InstanceId, run.Target, run.Id,
                        afterHit ? "body hurt after work: discard remaining physical work" : "body task restarts after hurt");
                }
            }
            if (actor.Movement?.Finished == false)
            {
                BattleMovementPlan old = actor.Movement.Plan;
                actor.Movement = new BattleMovement(_scenario.Variant, new BattleMovementPlan(old.Kind, actor.Position, old.To,
                    old.FlyUpTick, old.FlyDownTick, old.OverTick, old.TargetBlend, actor.Movement.Blend));
            }
        }

        private void CancelStageAction(ActionRun run)
        {
            CancelFleeStage(run);
            CancelPhysicalStage(run);
            CancelAbilityPresentation(run);
            CancelMagicSwordStage(run);
            CancelCoAttackStage(run);
            if (run?.StageHandle is { } handle && (run.Kind != BattleAction.Transform || !_stage.IsFinished(handle)))
            {
                Actor owner = _actors.Find(actor => actor.Run == run);
                if (owner != null)
                    ReleaseStageBody(owner, handle);
                _stage.Cancel(handle);
            }
        }

        private void StopStage()
        {
            ClearStageFeedback();
            foreach (BattleStageTaskSnapshot task in _stage.Snapshot())
                _stage.Cancel(task.Handle);
            _bodyStageOwners.Clear();
            StopFleeStages();
            ClearThrownWeapons();
        }
    }
}
