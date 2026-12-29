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
        public IReadOnlyList<BattleCostEstimate> GetCostEstimate(BattleCommand command)
        {
            if (command.Actor == null || !_byId.TryGetValue(command.Actor, out Actor actor))
                return Array.Empty<BattleCostEstimate>();
            BattleAbilityDefinition ability = Ability(command);
            if (ability == null || ability.IsItem || ability.Costs.Count == 0)
                return Array.Empty<BattleCostEstimate>();
            var estimates = new BattleCostEstimate[ability.Costs.Count];
            for (int i = 0; i < ability.Costs.Count; i++)
                estimates[i] = EvaluateCost(actor, ability, ability.Costs[i]);
            return Array.AsReadOnly(estimates);
        }

        private BattleCostEstimate EvaluateCost(Actor actor, BattleAbilityDefinition ability, BattleCost cost)
        {
            int amount = CostAmount(actor, ability, cost);
            int required = cost.Resource is 1 or 2 ? (cost.Resource == (ability.IsMagic ? 2 : 1) ? amount : 0) : amount;
            required = SpecialRequiredCost(ability, cost, required);
            int saving = cost.Resource == 1 ? EquipmentSavingBonus(actor, mpSaving: false) : cost.Resource == 2 ? EquipmentSavingBonus(actor, mpSaving: true) : 0;
            int payable = -BattleEffectRules.ReduceResourceLoss(-amount, saving);
            return new BattleCostEstimate(cost.Resource, required, payable, ResourceValue(actor, cost.Resource));
        }

        private static int EquipmentSavingBonus(Actor actor, bool mpSaving)
        {
            IReadOnlyList<BattleEquipmentDefinition> equipment = actor.Definition?.Equipment;
            if (equipment == null)
                return 0;
            int total = 0;
            for (int i = 0; i < equipment.Count; i++)
            {
                BattleEquipmentDefinition item = equipment[i];
                if (item.Slot != 0)
                    total += mpSaving ? item.MpSaving : item.SpSaving;
            }
            return total;
        }

        private int CostAmount(Actor actor, BattleAbilityDefinition ability, BattleCost cost)
        {
            if (cost.Resource == 0 && BattleSpecialRules.UsesAbsoluteHpCost(Definitions.Variant, ability.Id))
                return Math.Max(0, cost.Value);
            if (cost.Resource == 1 && Definitions.Variant == "PAL3A" && ability.Id == 4308)
                return actor.Attributes[1];
            // GP/MP consume mode bytes are metadata; original FightSkillCost reads their absolute integers.
            if (cost.Resource is 1 or 2)
                return Math.Max(0, cost.Value);
            if (cost.Resource == 16)
                return 1;
            if (cost.Mode == BattleValueMode.Percentage)
                return (int)((long)ResourceValue(actor, cost.Resource) * cost.Value / 100);
            return Math.Max(0, cost.Value);
        }

        private int ResourceValue(Actor actor, int resource) => resource switch
        {
            0 => actor.Hp,
            1 => actor.Sp,
            2 => actor.Mp,
            6 => actor.Experience,
            7 => actor.Attributes[5],
            8 => actor.Attributes[6],
            10 => _money,
            16 => _inventory.GetValueOrDefault(BattlePal3ARules.GuInventoryItem),
            _ => 0,
        };

        private static int EquipmentBonus(Actor actor, Func<BattleEquipmentDefinition, int> select) =>
            actor.Definition?.Equipment.Where(item => item.Slot != 0).Sum(select) ?? 0;

        private int ItemRecoveryBonus(Actor actor) => actor.Definition?.Equipment.Where(item => item.Slot != 0)
            .Sum(item => item.SpecialEffect is 21 or 22 ? 10 : 0) ?? 0;

        private void PaySkillCost(Actor actor, BattleAbilityDefinition ability, long actionId, int lastTargetReturn)
        {
            foreach (BattleCost cost in ability.Costs.OrderBy(value => value.Resource is 1 or 2 ? value.Resource : 100 + value.Resource))
            {
                int amount = cost.Resource == 10 && ability.Handler == BattleSpecialHandler.MoneyRecovery ? lastTargetReturn : CostAmount(actor, ability, cost);
                if (cost.Resource == 0 && Definitions.Variant == "PAL3")
                    continue; // Released PAL3 leaves special HP costs unimplemented; PAL3A actually charges them.
                if (cost.Resource == 16)
                {
                    if (_inventory.GetValueOrDefault(BattlePal3ARules.GuInventoryItem) > 0)
                    {
                        ChangeItem(BattlePal3ARules.GuInventoryItem, -1, actor.Initial.InstanceId, "fixed original Gu skill cost " + ability.Id);
                        QueueNumber(actor, 16, -1, 3.5f, false);
                    }
                }
                else if (cost.Resource == 0 && BattleSpecialRules.UsesAbsoluteHpCost(Definitions.Variant, ability.Id))
                    ChangeHp(actor, -amount, null, actionId, "skill cost " + ability.Id, showAction: false);
                else
                    ChangeResource(actor, cost.Resource, -amount, actor, actionId, "skill cost " + ability.Id);
            }
            // Spirit capture counts at action start in its own story counter, even on a story defeat.
            if (actor.Initial.Side != BattleSide.Ally ||
                Definitions.Variant == "PAL3A" && ability.Id == BattlePal3ARules.SpiritCaptureSkill)
                return;

            if (ability.IsMagic || ability.SkillTypeId == 0)
            {
                BattleSkill skill = AiSkill(actor, ability.Id);
                int maximum = Definitions.Variant == "PAL3A" ? ushort.MaxValue : byte.MaxValue;
                actor.RecordSkillUse(skill, maximum);
            }
        }

        private void ResolveEquipmentThrow(Actor source, ActionRun run)
        {
            if (source.Run != run || run.EndRequested || run.ItemConsumed || run.Targets.Length != 1)
                return;

            BattleAbilityDefinition ability = run.Ability;
            if (_inventory.GetValueOrDefault(ability.Id) <= 0)
                return;
            Actor target = _byId[run.Targets[0]];
            if (_effects != null)
                StartEffect(new BattleEffectRequest(470, target.Initial.InstanceId, run.Targets, target.Home, unchecked((uint)_scenario.Seed)));
            ChangeItem(ability.Id, -1, source.Initial.InstanceId, "equipment thrown");
            run.ItemConsumed = true;
            // A dying model can still be at home. ChangeHp ignores a cleared
            // data life flag without scheduling a miss number or advancing RNG.
            if (!target.ModelAlive || !IsAtHome(target))
            {
                Add(BattleEventKind.Miss, source.Initial.InstanceId, target.Initial.InstanceId, run.Id, "equipment throw missed");
                QueueNumber(target, 0, 0, 1f, false, miss: true);
                return;
            }
            ChangeHp(target, ability.EquipmentThrowHpDelta, source, run.Id, ability.Name);
        }

        // Pin delayed visuals to the same formation slots that can receive the hit.
        private static bool RequiresTargetAtHome(BattleAbilityDefinition ability) =>
            ability.IsEquipmentThrow || (!ability.Revives &&
                (ability.IsMagic || ability.Range is BattleTargetRange.OwnSingle or BattleTargetRange.OpponentSingle));

        private void ResolveActionMarker(Actor source, ActionRun run)
        {
            if (ResolveElementWheelMarker(source, run))
                return;
            if (ResolvePal3AAbilityMarker(source, run))
                return;
            if (ResolveMagicSwordMarker(source, run))
                return;
            if (run.Ability == null)
            {
                ResolvePhysicalMarker(source, run);
                CheckResult();
                return;
            }
            if (run.AbilityResolved)
                return;
            run.AbilityResolved = true;
            BattleAbilityDefinition ability = run.Ability;
            if (ability.IsEquipmentThrow)
            {
                ResolveEquipmentThrow(source, run);
                CheckResult();
                return;
            }
            ResolveAiSceneMagic(source, ability);
            int lastTargetReturn = 0;
            foreach (string targetId in run.Targets)
            {
                Actor target = _byId[targetId];
                if (target.Escaped)
                    continue;
                bool multi = ability.Range is not (BattleTargetRange.OwnSingle or BattleTargetRange.OpponentSingle);
                if (!TechniqueSucceeds(source, target, run))
                    continue;
                if (!IsAtHome(target) && RequiresTargetAtHome(ability))
                {
                    Add(BattleEventKind.Miss, source.Initial.InstanceId, targetId, run.Id, "target away from home");
                    QueueNumber(target, 0, 0, 1f, false, miss: true);
                    continue;
                }
                if (ability.IsMagic && Has(target, BattleState.Barrier))
                {
                    Add(BattleEventKind.Miss, source.Initial.InstanceId, targetId, run.Id, "界 rejects all magic effects");
                    continue;
                }
                if (ResolveSpecialBeforeStates(source, target, run))
                {
                    lastTargetReturn = 0;
                    continue;
                }
                // Ordinary spells and techniques change statuses before resource values. Resurrection depends on this order.
                ApplyAbilityStates(source, target, run);
                int progressIndex = ability.Id switch
                {
                    6201 => 2,
                    6206 => 3,
                    4106 => 6,
                    4105 => 7,
                    _ => 0
                };
                if (progressIndex != 0)
                    IncrementProgress(progressIndex);
                int oldHp = target.Hp;
                int lastReturnedDelta = 0;
                bool hpRecovered = false, mpRecovered = false;
                foreach (BattleAttributeEffect effect in ability.Attributes.OrderBy(value => value.Attribute))
                {
                    if (effect.Value == 0)
                        continue;
                    int power = effect.Value;
                    BattleValueMode mode = effect.Mode;
                    if (ability.IsMagic)
                        power = _effectRules.MagicPower(power, RuleParticipant(source), RuleParticipant(target), ability.ElementMask, _random,
                            enhancementMask: Definitions.Variant == "PAL3A" && FiveSpiritElement > 0 ? 1 << (FiveSpiritElement - 1) : 0,
                            weatherElement: Definitions.Variant == "PAL3A" ? BattleEffectRules.GreaterElement(FiveSpiritElement) : 0);
                    if (ability.IsMagic)
                        power = AdjustPal3AMagicPower(source, power);
                    else if (!ability.IsItem)
                        power = _effectRules.TechniquePower(power, RuleParticipant(source), RuleParticipant(target), multi, ability.Id,
                            _actors.FirstOrDefault(actor => actor.Definition?.Identity == 0)?.Level ?? source.Level, _random, out mode);
                    else if (power > 0 && source.Initial.Side == BattleSide.Ally)
                        power += BattleBasicRules.Round(power * (float)ItemRecoveryBonus(source) / 100);
                    if (effect.Attribute > 2)
                        throw new NotSupportedException("Combat attributes outside HP/SP/MP need an explicit effect handler.");
                    int resource = effect.Attribute;
                    if (mode == BattleValueMode.IncreaseMax)
                    {
                        if (resource != 1)
                        {
                            int before = target.Attributes[resource];
                            target.Attributes[resource] = Math.Max(0, unchecked(before + power));
                            AddResource(source, target, run.Id, resource, before, target.Attributes[resource], power, "maximum increased");
                        }
                        lastReturnedDelta = 0;
                        continue;
                    }
                    int requested = mode == BattleValueMode.RecoverToMax ? target.Attributes[resource] - ResourceValue(target, resource) :
                        mode == BattleValueMode.Percentage ? (int)((long)target.Attributes[resource] * power / 100) : power;
                    lastReturnedDelta = ChangeResource(target, resource, requested, source, run.Id, ability.Name,
                        showNumber: Definitions.Variant == "PAL3A" && resource == 2);
                    hpRecovered |= resource == 0 && lastReturnedDelta > 0;
                    mpRecovered |= resource == 2 && lastReturnedDelta > 0;
                }
                PlaySound(BattleEffectAudioRules.Recovery(hpRecovered, mpRecovered));
                lastTargetReturn = lastReturnedDelta;
                ResolveSpecialAfterValues(source, target, run, oldHp, lastReturnedDelta);
                if (lastReturnedDelta < 0)
                    ApplyAbilityCastDelay(target, ability.IsMagic ? ability : null);
                ResolveSpecialAfterTarget(source, target, run);
                TryObtainOriginalCorpse(source, target, run);
            }
            // All targets resolve before costs and the single skill use; a last lethal hit must not skip payment.
            if (!ability.IsItem && (!ability.IsMagic || !_bossRules.SkipsMagicCost(source.Initial.ActorId)))
                PaySkillCost(source, ability, run.Id, lastTargetReturn);
            HandleOriginalPostMagic(source, run);
            CheckResult();
        }

        private void ApplyAbilityCastDelay(Actor target, BattleAbilityDefinition spell = null)
        {
            if (target.Run?.Casting != true)
                return;
            if (spell == null)
            {
                // Techniques, items, sword skills and combos restart only the
                // second gauge. The first must remain full to keep MagicWait.
                target.CastGauge = 0;
                MarkStateChanged();
                return;
            }

            int gauge = FullGauge - FullGauge * spell.SpellRank / 8;
            if (IsFleeWaiting(target))
                InterruptFleeWaiting(target, "magic hit interrupted escape waiting", gauge);
            else
            {
                Cancel(target, "ability hit interrupted casting");
                target.Ready = false;
                target.Gauge = gauge;
            }
        }

        private void ResolvePhysicalMarker(Actor source, ActionRun run)
        {
            GainMagicSwordOnPhysicalWork(source, run.Id);
            int sourceLuck = EffectiveAttributes(source)[6];
            bool critical = _random.Probability((int)(Math.Sqrt(sourceLuck / 2) * 10));
            int identity = NativeActorIndex(source);
            if (source.Initial.Side == BattleSide.Ally && identity is >= 0 and < 5)
            {
                IncrementProgress(8 + identity);
                if (critical)
                    IncrementProgress(13 + identity);
            }
            BattleTargetRange range = ActionRange(source, null);
            foreach (string targetId in run.Targets)
            {
                Actor target = _byId[targetId];
                if (!target.Alive || target.Escaped)
                    continue;
                if (!IsAtHome(target) || Has(target, BattleState.Evade))
                {
                    Add(BattleEventKind.Miss, source.Initial.InstanceId, targetId, run.Id, "away target or 避");
                    QueueNumber(target, 0, 0, 1f, false, miss: !Has(target, BattleState.Evade));
                    continue;
                }
                bool dodged = target.Initial.Side == BattleSide.Ally && _random.Probability(Math.Max(0, (EffectiveAttributes(target)[5] - EffectiveAttributes(source)[5]) * 5));
                if (Has(target, BattleState.Reflection) || Has(target, BattleState.Paralysis) || Has(target, BattleState.Sleep))
                    dodged = false;
                int damage = Has(target, BattleState.Invisible) ? 0 : _effectRules.PhysicalPower(RuleParticipant(source), RuleParticipant(target), source.Definition,
                    target.Definition, range, _catalog.DamageDivisor(source.Initial.InstanceId), Has(source, BattleState.Madness), _random);
                if (dodged || damage >= 0)
                {
                    _events.Add(new BattleEvent
                    {
                        Tick = Tick,
                        Kind = BattleEventKind.Miss,
                        Source = source.Initial.InstanceId,
                        Target = targetId,
                        ActionId = run.Id,
                        Critical = critical,
                        Dodged = dodged,
                        RandomState = _random.State,
                        Detail = dodged ? "dodged" : "nonnegative native damage"
                    });
                    QueueNumber(target, 0, 0, 1f, false, miss: true, dodgeBody: true);
                    continue;
                }
                if (critical)
                    damage = _effectRules.CriticalPower(damage, EquipmentBonus(source, item => item.CriticalBonus));
                bool reflected = Has(target, BattleState.Reflection) ||
                    _random.Probability(4) && target.Definition.Equipment.Any(item => item.PhysicalReflectionPassive);
                if (reflected)
                    ApplyHpChange(source, damage, target, run.Id, "physical reflection", false, critical, ignoreInvisible: false, physical: true);
                else
                {
                    bool protectedHit = TryGetPhysicalProtector(source, target, out Actor guardian);
                    Actor receiver = protectedHit ? guardian : target;
                    bool fleeing = IsFleeWaiting(receiver);
                    if (!protectedHit && target.Run?.Casting == true)
                    {
                        if (IsFleeWaiting(target))
                            InterruptFleeWaiting(target, "physical request interrupted the second slot before HP payment", FullGauge / 2);
                        else
                        {
                            Cancel(target, "physical request interrupted the second slot before HP payment");
                            target.Gauge = FullGauge / 2;
                            target.Ready = false;
                        }
                    }
                    if (critical && !protectedHit && _effects != null)
                        StartEffect(new BattleEffectRequest(470, target.Initial.InstanceId, new[] { target.Initial.InstanceId }, target.Position, unchecked((uint)_scenario.Seed)));
                    int actualHp = ApplyHpChange(receiver, damage, source, run.Id, "physical", true, critical, ignoreInvisible: false, physical: true);
                    if (protectedHit)
                    {
                        ChangeLove(target, 1);
                        if (critical && _effects != null)
                            StartEffect(new BattleEffectRequest(470, receiver.Initial.InstanceId, new[] { receiver.Initial.InstanceId }, receiver.Position, unchecked((uint)_scenario.Seed)));
                    }
                    if (fleeing && actualHp < 0)
                        receiver.Gauge = 0;
                    if (target.Initial.Side == BattleSide.Ally)
                        ChangeResource(target, 1, _catalog.SpImpact(source.Initial.InstanceId), source, run.Id, "physical SP impact");
                    if (source.Initial.Side == BattleSide.Enemy)
                    {
                        int probability = 5 + EffectiveAttributes(source)[6] - EffectiveAttributes(receiver)[6];
                        if (_random.Probability(probability))
                        {
                            int mode = source.Definition.NormalAttackMode;
                            BattleState? state = BattlePhysicalAttackModes.AddedState(mode);
                            if (state.HasValue)
                                ApplyState(receiver, state.Value, false, source: source, actionId: run.Id);
                            else if (mode == 912)
                            {
                                foreach (int resource in new[] { 2, 1 })
                                {
                                    int transfer = Math.Min(10, ResourceValue(receiver, resource));
                                    ChangeResource(receiver, resource, -transfer, source, run.Id, "normal attack resource transfer", showNumber: true);
                                    ChangeResource(source, resource, transfer, source, run.Id, "normal attack resource transfer", showNumber: true);
                                }
                            }
                            else if (mode == 915)
                                ApplyRandomPoison(source, receiver, run.Id);
                            else
                                ResolvePhysicalSpecial(source, receiver, run, mode);
                        }
                    }
                    foreach (BattleEquipmentDefinition weapon in source.Definition.Equipment.Where(item => item.Slot == 0))
                        foreach (BattleStatusEffect state in weapon.States.OrderBy(value => value.State))
                            if (state.State < BattleState.Dying && _random.Probability(state.Value))
                            {
                                ApplyState(receiver, state.State, false, source: source, actionId: run.Id);
                                break;
                            }
                    ResolveAttackSteal(source, receiver, run);
                }
            }
        }

        private int ChangeResource(Actor actor, int resource, int requested, Actor source, long actionId, string reason, bool showNumber = false)
        {
            if (resource == 0)
                return ChangeHp(actor, requested, source, actionId, reason);
            int before = ResourceValue(actor, resource);
            int delta = requested;
            if (resource is 1 or 2)
            {
                if (!actor.Alive || resource == 2 && Pal3AIgnoresMpChange(actor))
                    return 0;
                int saving = resource == 1 ? EquipmentBonus(actor, item => item.SpSaving) : EquipmentBonus(actor, item => item.MpSaving);
                delta = BattleEffectRules.ReduceResourceLoss(delta, saving);
                if (resource == 2)
                    TrackPal3AMpLoss(actor, delta);
                int after = (int)Math.Clamp((long)before + delta, 0, actor.Attributes[resource]);
                if (resource == 1)
                    actor.Sp = after;
                else
                    actor.Mp = after;
            }
            else if (resource == 10)
            {
                _money = (int)Math.Clamp((long)_money + delta, 0, int.MaxValue);
                if (_money < 50)
                    IncrementProgress(1);
            }
            else if (resource == 7 || resource == 8)
            {
                actor.Attributes[resource == 7 ? 5 : 6] = (int)Math.Clamp((long)before + delta, 0, 1000000);
                if (resource == 7 && actor.Run?.Casting == true)
                    actor.CastSpeed = GaugePerStep(actor);
            }
            else
                throw new NotSupportedException("Unsupported resource " + resource);
            int actual = ResourceValue(actor, resource) - before;
            MarkStateChanged();
            AddResource(source, actor, actionId, resource, before, ResourceValue(actor, resource), requested, reason);
            if (resource == 10 && actual < 0)
                QueueNumber(actor, resource, actual, 3f, false);
            // Only a successfully registered displayed GP/MP number clamps the native return value.
            bool displayed = resource is 1 or 2 && requested != 0 && showNumber && QueueNumber(actor, resource, actual, 2.5f, false);
            return resource is 1 or 2 ? displayed ? actual : delta : actual;
        }

        private int ChangeHp(Actor target, int requested, Actor source, long actionId, string reason, bool showAction = true, bool critical = false,
            bool ignoreInvisible = false) =>
            ApplyHpChange(target, requested, source, actionId, reason, showAction, critical, ignoreInvisible, physical: false);

        private int ApplyHpChange(Actor target, int requested, Actor source, long actionId, string reason, bool showAction, bool critical,
            bool ignoreInvisible, bool physical)
        {
            int before = target.Hp;
            if (target.Escaped || !target.Alive || !ignoreInvisible && Has(target, BattleState.Invisible))
                return 0;
            int delta = requested;
            bool guarded = target.Guard;
            if (delta < -1 && guarded)
                delta /= 2;
            if (delta < 0 && Definitions?.Variant == "PAL3" && target.Definition.MoneyShield)
            {
                delta = ApplyMoneyShield(target, delta, source, actionId);
                if (delta == 0)
                    return 0;
            }
            TrackPal3AHpLoss(target, delta);
            target.Hp = (int)Math.Clamp((long)target.Hp + delta, 0, target.Attributes[0]);
            if (requested < 0 && Has(target, BattleState.Sleep))
                ApplyState(target, BattleState.Sleep, true, source: source, actionId: actionId);
            ApplyOriginalMustFailHp(target);
            HandlePal3AFormHpFloor(target, actionId);
            int actual = target.Hp - before;
            if (target.Hp > 0)
                target.Reviving = false;
            MarkStateChanged();
            _events.Add(new BattleEvent
            {
                Tick = Tick,
                Kind = actual < 0 ? BattleEventKind.Hit : BattleEventKind.ResourceChanged,
                PhysicalHitSimulationTick = physical && actual < 0 ? SimulationTick : -1,
                PhysicalHitTargetGeneration = physical && actual < 0 ? MonsterGeneration(target.Initial.InstanceId) : 0,
                Guarded = actual < 0 && guarded,
                Source = source?.Initial.InstanceId,
                Target = target.Initial.InstanceId,
                ActionId = actionId,
                HpBefore = before,
                HpAfter = target.Hp,
                RequestedDelta = requested,
                ActualDelta = actual,
                Critical = critical,
                Resource = 0,
                ValueBefore = before,
                ValueAfter = target.Hp,
                RandomState = _random.State,
                Detail = reason
            });
            // Record the lethal hit before the next form reuses the same actor slot.
            if (HandleOriginalBossLethal(target, actionId))
                return -before;
            if (requested < 0 && IsFleeWaiting(target))
                InterruptFleeWaiting(target, "negative HP request interrupted escape waiting");
            bool displayed = target.ModelAlive && QueueNumber(target, 0, delta > 0 ? actual : delta,
                delta > 0 ? 2.5f : 2f, delta < 0 && showAction, recovery: delta > 0, critical: critical && delta < 0);
            if (target.Hp == 0)
            {
                if (before > 0 && target.Initial.ActorId == 7412)
                    IncrementProgress(19);
                target.Reviving = false;
                target.Killer = source?.Initial.InstanceId;
                target.DeathTick = SimulationTick;
                RequestRoleEnd(target);
                target.PoseStarted = (int)SimulationTick;
                Add(BattleEventKind.Death, source?.Initial.InstanceId, target.Initial.InstanceId, actionId);
            }
            return delta > 0 && !displayed ? delta : delta <= 0 ? -Math.Abs(actual) : actual;
        }

        private void ApplyAbilityStates(Actor source, Actor target, ActionRun run)
        {
            foreach (BattleStatusEffect state in run.Ability.States)
                ApplyState(target, state.State, state.Remove, source: source, actionId: run.Id);
            // Native cure cues describe the requested operation, even when the
            // recipient had none of these ailments. Expiry and waking are silent.
            foreach (string sound in BattleEffectAudioRules.ClearedAilments(run.Ability.States))
                PlaySound(sound);
        }

        // The second gauge can fill during ATB advancement before the next
        // system pass transfers MagicWait to the spell's stage.
        private static bool CanInterruptCast(Actor actor) => actor.Run?.Casting == true ||
            actor.CastGauge == FullCastGauge && actor.Run is
            { Kind: BattleAction.Skill, StageHandle: null, Ability: { IsMagic: true }, ElementWheel: false } &&
            // A completed chant still owns MagicWait while hurt delays stage entry.
            // Instant level-four spells have no positive cast speed to retain.
            (actor.Run.SystemStarted || actor.Run.AwaitingBodyIdle && actor.CastSpeed > 0);

        private bool ApplyState(Actor target, BattleState state, bool remove, int? duration = null, bool permanent = false, Actor source = null, long actionId = 0, bool sound = true)
        {
            if (Has(target, BattleState.Invisible) && state != BattleState.Invisible)
                return false;
            if (state == BattleState.Death)
            {
                if (remove && !target.Alive)
                {
                    // Native resurrection restores life without deleting the
                    // stage thread or its body queue. Existing end requests stay.
                    target.States.Clear();
                    target.Reviving = true;
                    target.Alive = true;
                    target.ModelAlive = true;
                    target.Ready = false;
                    target.Gauge = FullGauge * 2 / 3;
                    target.CastGauge = 0;
                    target.PoseStarted = (int)SimulationTick;
                    QueuePhysicalRevivalReturn(target);
                    Add(BattleEventKind.StatusRemoved, source?.Initial.InstanceId, target.Initial.InstanceId, actionId, "Death; resurrection enabled before HP recovery");
                    if (sound)
                        PlaySound("wd004");
                    return true;
                }
                if (!remove && target.Alive)
                    ChangeHp(target, -target.Hp * (target.Guard ? 2 : 1), source, actionId, "death status");
                return false;
            }
            // PAL3 clears poison on death, but a subsequent enemy spell can poison
            // a fallen companion again. Co-attacks check that new state.
            bool affectFallen = !target.Alive && _scenario.Variant == "PAL3" && target.Initial.Side == BattleSide.Ally &&
                IsPoisonState(state) && (remove || source?.Initial.Side == BattleSide.Enemy && source.Run?.Ability != null);
            if (!target.Alive && !permanent && !affectFallen)
            {
                // Native removal cues still play for dead roles (including the
                // victory cleanup); their stage-only undo animation is skipped.
                if (remove && sound)
                    PlaySound(BattleEffectAudioRules.State(state, true));
                return false;
            }
            if (remove)
            {
                if (sound)
                    PlaySound(BattleEffectAudioRules.State(state, true));
                if (!target.States.Remove(state))
                    return false;
                Add(BattleEventKind.StatusRemoved, source?.Initial.InstanceId, target.Initial.InstanceId, actionId, state.ToString());
            }
            else
            {
                string denied = _statusRules.CanAdd(state, target.States.Keys, target.Definition.ImmuneStates);
                if (denied != null)
                {
                    Add(BattleEventKind.Miss, source?.Initial.InstanceId, target.Initial.InstanceId, actionId, denied);
                    return false;
                }
                BattleStatusInstance instance = _statusRules.Create(state, target.Attributes[0], duration, permanent, _random, target.Initial.Side == BattleSide.Ally);
                foreach (BattleState conflict in _statusRules.ReplacedBy(state))
                    if (target.States.Remove(conflict))
                        Add(BattleEventKind.StatusRemoved, source?.Initial.InstanceId, target.Initial.InstanceId, actionId, conflict + " replaced");
                target.States.Add(state, instance);
                Add(BattleEventKind.StatusAdded, source?.Initial.InstanceId, target.Initial.InstanceId, actionId, state + (permanent ? " permanent" : " " + instance.RemainingRounds));
                if (sound)
                    PlaySound(BattleEffectAudioRules.State(state, false));
            }
            if (state is BattleState.SpeedIncrease or BattleState.SpeedDecrease && target.Run?.Casting == true)
                target.CastSpeed = GaugePerStep(target);
            bool losesControl = !remove && state is BattleState.Paralysis or BattleState.Sleep or BattleState.Chaos or BattleState.Madness;
            if (losesControl)
                ReleaseManualControlIfInvalid();
            if (losesControl && (IsFleeWaiting(target) || IsFleeStageRun(target.Run)))
            {
                if (!_fleeAlwaysSucceeds)
                {
                    if (IsFleeWaiting(target))
                        InterruptFleeWaiting(target, state + " interrupted escape waiting");
                    else
                    {
                        target.Gauge = target.CastGauge = 0;
                        target.Ready = false;
                    }
                }
                return true;
            }
            // HandleUncontrolableState resets only the second gauge. ProcControl
            // handles sleep and paralysis when the first gauge reaches its command mark.
            if (!remove && CanInterruptCast(target) && (losesControl && !_fleeAlwaysSucceeds ||
                state == BattleState.Seal && target.Run.Kind == BattleAction.Skill ||
                state == BattleState.Forbidden && target.Run.Kind == BattleAction.Flee && !_fleeAlwaysSucceeds))
            {
                if (IsFleeWaiting(target))
                    InterruptFleeWaiting(target, state + " interrupted escape waiting");
                else
                {
                    Cancel(target, state + " interrupted action");
                    target.Gauge = target.CastGauge = 0;
                    target.Ready = false;
                }
            }
            MarkStateChanged();
            return true;
        }

        private int ChangeItem(int itemId, int amount, string actor, string detail)
        {
            int before = _inventory.GetValueOrDefault(itemId);
            long sum = (long)before + amount;
            // Existing entries cap additions at 99. A larger authored stack keeps its current quantity.
            int after = Definitions != null && before > 0 && amount > 0
                ? (int)Math.Min(Math.Max(99, before), sum) : checked((int)sum);
            if (after < 0)
                throw new InvalidOperationException("Inventory cannot become negative.");
            _inventory[itemId] = after;
            _hudInventoryHash = null;
            _aiItems = null;
            if (before <= 0 && after > 0)
                _inventoryOrder.Add(itemId);
            else if (before > 0 && after == 0)
                _inventoryOrder.Remove(itemId);
            MarkStateChanged();
            int actual = after - before;
            _events.Add(new BattleEvent
            {
                Tick = Tick,
                Kind = BattleEventKind.ItemChanged,
                Source = actor,
                AbilityId = itemId,
                ValueBefore = before,
                ValueAfter = after,
                RequestedDelta = amount,
                ActualDelta = actual,
                RandomState = _random.State,
                Detail = detail
            });
            return actual;
        }

        private void AddResource(Actor source, Actor target, long actionId, int resource, int before, int after, int requested, string detail)
            => _events.Add(new BattleEvent
            {
                Tick = Tick,
                Kind = BattleEventKind.ResourceChanged,
                Source = source?.Initial.InstanceId,
                Target = target.Initial.InstanceId,
                ActionId = actionId,
                Resource = resource,
                ValueBefore = before,
                ValueAfter = after,
                RequestedDelta = requested,
                ActualDelta = after - before,
                RandomState = _random.State,
                Detail = detail
            });

    }
}
