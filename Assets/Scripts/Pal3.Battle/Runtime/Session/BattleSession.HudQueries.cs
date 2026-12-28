// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public readonly struct BattleHudStateStamp : IEquatable<BattleHudStateStamp>
    {
        public long StateVersion
        {
            get;
        }

        public BattleSessionStatus Status
        {
            get;
        }

        public bool InputSuspended
        {
            get;
        }

        public bool ResolvingOutcome
        {
            get;
        }

        public string WaitingActor
        {
            get;
        }

        public string PendingInputActor
        {
            get;
        }

        public string ActiveFormationController
        {
            get;
        }

        public ulong StructuralHash
        {
            get;
        }

        internal BattleHudStateStamp(long stateVersion, BattleSessionStatus status, bool inputSuspended, bool resolvingOutcome,
            string waitingActor, string pendingInputActor, string activeFormationController, ulong structuralHash)
        {
            StateVersion = stateVersion;
            Status = status;
            InputSuspended = inputSuspended;
            ResolvingOutcome = resolvingOutcome;
            WaitingActor = waitingActor;
            PendingInputActor = pendingInputActor;
            ActiveFormationController = activeFormationController;
            StructuralHash = structuralHash;
        }

        public bool Equals(BattleHudStateStamp other) =>
            StateVersion == other.StateVersion &&
            Status == other.Status &&
            InputSuspended == other.InputSuspended &&
            ResolvingOutcome == other.ResolvingOutcome &&
            StructuralHash == other.StructuralHash &&
            string.Equals(WaitingActor, other.WaitingActor, StringComparison.Ordinal) &&
            string.Equals(PendingInputActor, other.PendingInputActor, StringComparison.Ordinal) &&
            string.Equals(ActiveFormationController, other.ActiveFormationController, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is BattleHudStateStamp other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(StateVersion, Status, InputSuspended, ResolvingOutcome, WaitingActor, PendingInputActor, ActiveFormationController, StructuralHash);

        public static bool operator ==(BattleHudStateStamp left, BattleHudStateStamp right) => left.Equals(right);

        public static bool operator !=(BattleHudStateStamp left, BattleHudStateStamp right) => !left.Equals(right);
    }

    public readonly struct BattleHudActorInfo
    {
        public string Id
        {
            get;
        }

        public BattleSide Side
        {
            get;
        }

        public int ActorId
        {
            get;
        }

        public int NativeIndex
        {
            get;
        }

        public BattleMagicSwordSnapshot MagicSword
        {
            get;
        }

        internal BattleHudActorInfo(string id, BattleSide side, int actorId, int nativeIndex, BattleMagicSwordSnapshot magicSword)
        {
            Id = id;
            Side = side;
            ActorId = actorId;
            NativeIndex = nativeIndex;
            MagicSword = magicSword;
        }
    }

    public readonly struct BattleHudItemEntry
    {
        public int Id
        {
            get;
        }

        public int Count
        {
            get;
        }

        internal BattleHudItemEntry(int id, int count)
        {
            Id = id;
            Count = count;
        }
    }

    public readonly struct BattleHudSkillEntry
    {
        public int Id
        {
            get;
        }

        public int Level
        {
            get;
        }

        public int Uses
        {
            get;
        }

        public bool Mastered
        {
            get;
        }

        public BattleHudSkillEntry(int id, int level, int uses, bool mastered)
        {
            Id = id;
            Level = level;
            Uses = uses;
            Mastered = mastered;
        }
    }

    public sealed partial class BattleSession
    {
        public string CanChooseAction(string actorId, BattleAction action, int abilityId = 0) =>
            ValidateCommand(new BattleCommand(actorId, action, abilityId: abilityId), fromController: false, elementWheel: false, requireExplicitTarget: false);

        private readonly Actor[] _hudAllies;

        public int HudAllyCount => _hudAllies.Length;

        public string HudAllyId(int index) => _hudAllies[index].Initial.InstanceId;

        public bool HasAutomaticAlly
        {
            get
            {
                foreach (Actor actor in _actors)
                {
                    if (actor.Initial.Side == BattleSide.Ally && !actor.Escaped && IsAiEnabled(actor))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public bool AreActiveAlliesAutomatic
        {
            get
            {
                bool any = false;
                foreach (Actor actor in _actors)
                {
                    if (actor.Initial.Side != BattleSide.Ally || !actor.Alive || actor.Escaped)
                        continue;
                    any = true;
                    if ((GetAiProfile(actor.Initial.InstanceId) & 32) == 0)
                        return false;
                }
                return any;
            }
        }

        // Vital bars advance on the UI clock, including between simulation ticks.
        public bool TryGetHudVitals(string actorId, out (int Hp, int MaxHp, int Sp, int MaxSp, int Mp, int MaxMp) values)
        {
            if (actorId != null && _byId.TryGetValue(actorId, out Actor actor))
            {
                values = (actor.Hp, actor.Attributes[0], actor.Sp, actor.Attributes[1], actor.Mp, actor.Attributes[2]);
                return true;
            }
            values = default;
            return false;
        }

        // A companion can die and revive between two HUD updates.
        public long? LastDeathTick(string actorId) =>
            actorId != null && _byId.TryGetValue(actorId, out Actor actor) ? actor.DeathTick : null;

        public bool TryGetHudActor(string actorId, out BattleHudActorInfo info)
        {
            if (actorId != null && _byId.TryGetValue(actorId, out Actor actor))
            {
                info = new BattleHudActorInfo(actor.Initial.InstanceId, actor.Initial.Side, actor.Initial.ActorId,
                    NativeActorIndex(actor), CaptureMagicSword(actor));
                return true;
            }
            info = default;
            return false;
        }

        public void CopyHudInventoryEntries(List<BattleHudItemEntry> destination)
        {
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            if (destination.Capacity < _inventoryOrder.Count)
                destination.Capacity = _inventoryOrder.Count;
            for (int i = 0; i < _inventoryOrder.Count; i++)
            {
                int id = _inventoryOrder[i];
                destination.Add(new BattleHudItemEntry(id, _inventory[id]));
            }
        }

        public void CopyHudActorSkills(string actorId, List<BattleHudSkillEntry> destination)
        {
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            if (actorId == null || !_byId.TryGetValue(actorId, out Actor actor))
                return;
            if (destination.Capacity < actor.Skills.Count)
                destination.Capacity = actor.Skills.Count;
            for (int i = 0; i < actor.Skills.Count; i++)
            {
                BattleSkill skill = actor.Skills[i];
                destination.Add(new BattleHudSkillEntry(skill.Id, skill.Level, skill.Uses, skill.Mastered));
            }
        }

        public IReadOnlyList<BattleMagicSlot> CaptureAllyMagicSlots(string actorId)
        {
            if (Definitions == null || actorId == null || !_byId.TryGetValue(actorId, out Actor actor) ||
                !Definitions.Actors.TryGetValue(actorId, out BattleActorDefinition definition))
                return Array.Empty<BattleMagicSlot>();
            return BattleMagicSlots.Capture(Definitions.Variant, Definitions, definition.Identity, actor.Skills);
        }

        // During a drag the HUD reads the same bag on each layout and repaint.
        // ChangeItem owns all mutations once battle initialization is complete.
        private ulong? _hudInventoryHash;

        private ulong ComputeHudInventoryHash()
        {
            ulong hash = 14695981039346656037UL;
            Mix(ref hash, (ulong)_inventoryOrder.Count);
            for (int i = 0; i < _inventoryOrder.Count; i++)
            {
                int id = _inventoryOrder[i];
                Mix(ref hash, (ulong)id);
                Mix(ref hash, (ulong)_inventory.GetValueOrDefault(id));
            }
            Mix(ref hash, (ulong)_inventory.Count);
            ulong invSum = 0;
            ulong invXor = 0;
            foreach (KeyValuePair<int, int> pair in _inventory)
            {
                ulong entry = MixStandalone((ulong)pair.Key, (ulong)pair.Value, 0UL, 0UL);
                invSum += entry;
                invXor ^= entry;
            }
            Mix(ref hash, invSum);
            Mix(ref hash, invXor);
            return hash;
        }

        public BattleHudStateStamp CaptureHudStateStamp()
        {
            ulong hash = 14695981039346656037UL;
            Mix(ref hash, (ulong)_stateVersion);
            Mix(ref hash, (ulong)_events.Count);
            Mix(ref hash, (ulong)_inputs.Count);
            Mix(ref hash, (ulong)Status);
            Mix(ref hash, (ulong)_money);
            Mix(ref hash, (ulong)_fiveSpiritElement);
            Mix(ref hash, (ulong)_fiveSpiritForce);
            Mix(ref hash, (ulong)_fiveSpiritRounds);
            Mix(ref hash, (ulong)_fiveSpiritRoundActor);
            Mix(ref hash, (ulong)_physicalProtectionTarget);
            Mix(ref hash, (ulong)_scenario.SceneElement);
            Mix(ref hash, (ulong)_coAttackStages.Count);
            Mix(ref hash, (ulong)_stage.Version);
            Mix(ref hash, (_ending ? 1UL : 0UL) |
                (_resolvingOutcome ? 2UL : 0UL) |
                (_pendingEffectFrame ? 4UL : 0UL) |
                (IsModalPresentation ? 8UL : 0UL) |
                (IsPreparingPresentation ? 16UL : 0UL) |
                (_automatic[0] ? 32UL : 0UL) |
                (_automatic[1] ? 64UL : 0UL) |
                (_ai?.Automatic == true ? 128UL : 0UL) |
                (_coAttackAtbPaused ? 256UL : 0UL) |
                (_fleeAtbPaused ? 512UL : 0UL));
            IReadOnlyList<int> charges = _spiritWheel.Charges;
            for (int i = 0; i < charges.Count; i++)
                Mix(ref hash, (ulong)charges[i]);
            Mix(ref hash, (ulong)_actors.Count);
            for (int i = 0; i < _actors.Count; i++)
            {
                Actor actor = _actors[i];
                int nativeIndex = NativeActorIndex(actor);
                Mix(ref hash, (ulong)nativeIndex);
                Mix(ref hash, (ulong)actor.Hp);
                Mix(ref hash, (ulong)actor.Sp);
                Mix(ref hash, (ulong)actor.Mp);
                Mix(ref hash, (ulong)actor.Level);
                Mix(ref hash, (ulong)actor.Experience);
                Mix(ref hash, (ulong)actor.Rounds);
                Mix(ref hash, (ulong)actor.ProcessedRounds);
                Mix(ref hash, (ulong)actor.Slot);
                Mix(ref hash, (actor.Alive ? 1UL : 0UL) |
                    (actor.ModelAlive ? 2UL : 0UL) |
                    (actor.Escaped ? 4UL : 0UL) |
                    (actor.EnemyFleeing ? 8UL : 0UL) |
                    (actor.Ready ? 16UL : 0UL) |
                    (actor.Guard ? 32UL : 0UL) |
                    (ActionBodyIdle(actor) ? 64UL : 0UL) |
                    (IsFleeing(actor) ? 128UL : 0UL) |
                    (IsAtHome(actor) ? 256UL : 0UL) |
                    (HasFormationMovement(actor) ? 512UL : 0UL));
                if (actor.Attributes != null)
                {
                    int attrCount = Math.Min(7, actor.Attributes.Length);
                    for (int a = 0; a < attrCount; a++)
                        Mix(ref hash, (ulong)actor.Attributes[a]);
                }
                ActionRun run = actor.Run;
                if (run != null)
                {
                    Mix(ref hash, (ulong)run.Id);
                    Mix(ref hash, (ulong)run.Kind);
                    Mix(ref hash, (ulong)(run.Ability?.Id ?? 0));
                    Mix(ref hash, (run.ItemConsumed ? 1UL : 0UL) |
                        (run.Casting ? 2UL : 0UL) |
                        (run.ElementWheel ? 4UL : 0UL) |
                        (run.EndRequested ? 8UL : 0UL) |
                        (run.StageHandle.HasValue ? 16UL : 0UL) |
                        (HasPendingStageAction(run) ? 32UL : 0UL));
                }
                else
                {
                    Mix(ref hash, 0UL);
                }
                Mix(ref hash, (ulong)actor.States.Count);
                ulong statesSum = 0;
                ulong statesXor = 0;
                foreach (KeyValuePair<BattleState, BattleStatusInstance> pair in actor.States)
                {
                    BattleStatusInstance status = pair.Value;
                    ulong entry = MixStandalone((ulong)pair.Key, (ulong)status.LatentRounds, (ulong)status.RemainingRounds, status.Permanent ? 1UL : 0UL);
                    statesSum += entry;
                    statesXor ^= entry;
                }
                Mix(ref hash, statesSum);
                Mix(ref hash, statesXor);
                Mix(ref hash, (ulong)actor.Skills.Count);
                for (int s = 0; s < actor.Skills.Count; s++)
                {
                    BattleSkill skill = actor.Skills[s];
                    Mix(ref hash, (ulong)skill.Id);
                    Mix(ref hash, (ulong)skill.Level);
                    Mix(ref hash, (ulong)skill.Uses);
                    Mix(ref hash, (ulong)skill.NativeMagicGroup);
                    Mix(ref hash, (ulong)skill.NativeMagicSlot);
                    Mix(ref hash, skill.Mastered ? 1UL : 0UL);
                }
                string actorId = actor.Initial.InstanceId;
                if (_magicSwords.TryGetValue(actorId, out BattleMagicSwordSnapshot sword))
                {
                    Mix(ref hash, (ulong)sword.SkillId);
                    Mix(ref hash, (ulong)BitConverter.SingleToInt32Bits(sword.Energy));
                }
                if (_pal3AForms.TryGetValue(actorId, out Pal3AFormState form))
                {
                    Mix(ref hash, (ulong)form.Kind);
                    Mix(ref hash, (ulong)form.Generation);
                    Mix(ref hash, (ulong)form.Rounds);
                    Mix(ref hash, form.Pending ? 1UL : 0UL);
                }
                if (_ai != null && nativeIndex >= 0 && nativeIndex < _ai.Roles.Length)
                {
                    BattleAiProfile profile = _ai.Roles[nativeIndex].Profile;
                    Mix(ref hash, (profile.Attack ? 1UL : 0UL) |
                        (profile.Magic ? 2UL : 0UL) |
                        (profile.Skill ? 4UL : 0UL) |
                        (profile.Item ? 8UL : 0UL) |
                        (profile.Negative ? 16UL : 0UL) |
                        (profile.Enabled ? 32UL : 0UL));
                }
                if (_monsterGenerations.TryGetValue(actorId, out int generation))
                    Mix(ref hash, (ulong)generation);
            }
            Mix(ref hash, _hudInventoryHash ??= ComputeHudInventoryHash());
            Mix(ref hash, (ulong)_treasureUses.Count);
            ulong treasureSum = 0;
            ulong treasureXor = 0;
            foreach (KeyValuePair<int, int> pair in _treasureUses)
            {
                ulong entry = MixStandalone((ulong)pair.Key, (ulong)pair.Value, 1UL, 0UL);
                treasureSum += entry;
                treasureXor ^= entry;
            }
            Mix(ref hash, treasureSum);
            Mix(ref hash, treasureXor);
            return new BattleHudStateStamp(_stateVersion, Status, IsBattleInputSuspended, _resolvingOutcome,
                WaitingActor, PendingInputActor, _formationController, hash);
        }

        private static void Mix(ref ulong hash, ulong value)
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }

        private static ulong MixStandalone(ulong a, ulong b, ulong c, ulong d)
        {
            ulong hash = 14695981039346656037UL;
            Mix(ref hash, a);
            Mix(ref hash, b);
            Mix(ref hash, c);
            Mix(ref hash, d);
            return hash;
        }

        public bool HasActiveState(string actorId, BattleState state) => actorId != null && _byId.TryGetValue(actorId, out Actor actor) &&
            actor.States.TryGetValue(state, out BattleStatusInstance status) && status.LatentRounds == 0;

        public BattleTargetRange GetActionTargetRange(BattleCommand command)
        {
            if (command.Actor == null || !_byId.TryGetValue(command.Actor, out Actor source) ||
                command.Action is not (BattleAction.Attack or BattleAction.Skill or BattleAction.Item))
                return BattleTargetRange.None;
            BattleAbilityDefinition ability = Ability(command);
            if (command.Action is BattleAction.Skill or BattleAction.Item && ability == null)
                return BattleTargetRange.None;
            return ActionRange(source, ability);
        }

        public string GetDefaultTarget(BattleCommand command)
        {
            var candidates = GetTargetCandidates(command);
            if (candidates.Count == 0)
                return null;
            BattleTargetRange range = GetActionTargetRange(command);
            if (range is BattleTargetRange.OwnSingle or BattleTargetRange.OwnAll)
            {
                BattleAbilityDefinition ability = Ability(command);
                if (ability != null)
                    return FriendlyTarget(command.Actor, ability, candidates);
            }
            else if (candidates[0].Side == BattleSide.Enemy)
            {
                int preferred = -1;
                if (range == BattleTargetRange.OpponentSingle)
                    preferred = FirstEnemyToReachCommand();
                else if (range is BattleTargetRange.OpponentRow or BattleTargetRange.OpponentColumn)
                    preferred = BattleTargetRules.BestEnemyLine(range == BattleTargetRange.OpponentRow, index =>
                    {
                        Actor actor = ActorAtNativeIndex(index);
                        return actor != null && actor.Hp > 0 && !actor.Escaped && !IsFleeing(actor) &&
                            (_scenario.Variant == "PAL3A" || !Has(actor, BattleState.Invisible));
                    });
                var selected = candidates.FirstOrDefault(actor => actor.NativeIndex == preferred);
                if (selected != null)
                    return selected.Id;
            }
            return LowestHpRatioTarget(candidates) ?? candidates[0].Id;
        }

        private string FriendlyTarget(string source, BattleAbilityDefinition ability, IReadOnlyList<BattleActorSnapshot> candidates)
        {
            // A barrier rejects even friendly magic. Keep manual targeting and item use unrestricted.
            bool avoidBarrier = ability.IsMagic && ability.Range == BattleTargetRange.OwnSingle &&
                candidates.Any(actor => (actor.Alive || ability.Revives) && !Has(_byId[actor.Id], BattleState.Barrier));
            BattleActorSnapshot first = null;
            BattleActorSnapshot self = null;
            BattleActorSnapshot cure = null;
            BattleActorSnapshot hurt = null;
            BattleActorSnapshot lowMp = null;
            BattleActorSnapshot lowSp = null;
            foreach (var actor in candidates)
            {
                if (avoidBarrier && Has(_byId[actor.Id], BattleState.Barrier))
                    continue;
                if (!actor.Alive)
                {
                    if (ability.Revives)
                        return actor.Id;
                    continue;
                }
                first ??= actor;
                // PAL3 healing herbs clear Dying as part of HP recovery, not as a separate cure.
                if (cure == null && ability.States.Any(effect => effect.Remove && effect.State != BattleState.Dying &&
                    AiBadState(effect.State) && Has(_byId[actor.Id], effect.State)))
                    cure = actor;
                if (actor.Id == source)
                    self = actor;
                if (actor.Hp < actor.MaxHp && (hurt == null || actor.Hp < hurt.Hp))
                    hurt = actor;
                if (actor.Mp < actor.MaxMp && (lowMp == null || actor.Mp < lowMp.Mp))
                    lowMp = actor;
                if (actor.Sp < actor.MaxSp && (lowSp == null || actor.Sp < lowSp.Sp))
                    lowSp = actor;
            }

            // Prefer a curable condition, then the lowest non-full value of a restored resource.
            if (cure != null)
                return cure.Id;
            if (hurt != null && RecoversResource(ability, 0))
                return hurt.Id;
            if (lowMp != null && RecoversResource(ability, 2))
                return lowMp.Id;
            if (lowSp != null && RecoversResource(ability, 1))
                return lowSp.Id;
            return self?.Id ?? first?.Id ?? candidates[0].Id;
        }

        private static bool RecoversResource(BattleAbilityDefinition ability, int resource) => ability.Attributes.Any(effect =>
            effect.Attribute == resource && (effect.Mode == BattleValueMode.RecoverToMax ||
                effect.Mode is BattleValueMode.Absolute or BattleValueMode.Percentage && effect.Value > 0));

        private static string LowestHpRatioTarget(IReadOnlyList<BattleActorSnapshot> candidates)
        {
            float lowest = 1f;
            string best = null;
            foreach (BattleActorSnapshot actor in candidates)
            {
                if (!actor.Alive)
                    continue;
                // The original compares its x87 division to the previous single-precision minimum.
                double ratio = actor.Hp / (double)actor.MaxHp;
                if (ratio <= lowest)
                {
                    lowest = (float)ratio;
                    best = actor.Id;
                }
            }
            return best;
        }

        private int FirstEnemyToReachCommand()
        {
            float shortest = 100000000f;
            int best = -1;
            foreach (Actor actor in _actors.Where(actor => actor.Initial.Side == BattleSide.Enemy).OrderBy(NativeActorIndex))
            {
                if (actor.Hp <= 0 || actor.Escaped || IsFleeing(actor))
                    continue;
                bool casting = actor.Run?.SystemStarted == true && CanInterruptCast(actor);
                int speed = casting ? actor.CastSpeed : GaugePerStep(actor);
                int firstGauge = actor.Run is { SystemStarted: false } ? FullGauge : actor.Gauge;
                double time = casting ? (FullCastGauge - actor.CastGauge) / (50.0 * speed) :
                    (FullGauge - firstGauge) / (50.0 * speed) + 10000.0;
                if (!(time >= shortest))
                {
                    shortest = (float)time;
                    best = NativeActorIndex(actor);
                }
            }
            return best;
        }

        // This is a potential area preview. Protection, random hit routing, and
        // original AI repetition are resolved only when the command executes.
        public IReadOnlyList<BattleActorSnapshot> GetPotentialAffectedTargets(BattleCommand command) =>
            GetPotentialAffectedTargets(command, null);

        // Only reuse candidates from the same command and synchronous HUD update.
        // A hover can change the anchor without changing the set of legal targets.
        public IReadOnlyList<BattleActorSnapshot> GetPotentialAffectedTargets(BattleCommand command,
            IReadOnlyList<BattleActorSnapshot> candidates) => GetPotentialAffectedTargets(command, candidates, null);

        private IReadOnlyList<BattleActorSnapshot> GetPotentialAffectedTargets(BattleCommand command,
            IReadOnlyList<BattleActorSnapshot> candidates, List<BattleActorSnapshot> buffer)
        {
            BattleTargetRange range = GetActionTargetRange(command);
            if (range == BattleTargetRange.None)
                return Array.Empty<BattleActorSnapshot>();
            candidates ??= GetTargetCandidates(command);
            if (range is BattleTargetRange.OwnAll or BattleTargetRange.OpponentAll)
                return candidates;

            BattleActorSnapshot anchor = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Id == command.Target)
                {
                    anchor = candidates[i];
                    break;
                }
            }
            if (anchor == null)
                return Array.Empty<BattleActorSnapshot>();

            // The public snapshot never borrows the HUD's mutable result list.
            var result = buffer ?? new List<BattleActorSnapshot>();
            result.Clear();
            if (range is BattleTargetRange.OpponentRow or BattleTargetRange.OpponentColumn)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    BattleActorSnapshot actor = candidates[i];
                    if (BattleTargetRules.Aligned(anchor.Side, anchor.Slot, actor.Slot, range == BattleTargetRange.OpponentRow, _scenario.SceneElement))
                        result.Add(actor);
                }
            }
            else
                result.Add(anchor);
            return buffer == null ? result.AsReadOnly() : result;
        }
    }
}
