// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public sealed class BattleAbilityPresentationSnapshot
    {
        public long ActionId
        {
            get;
        }

        public string Actor
        {
            get;
        }

        public BattleSide Side
        {
            get;
        }

        public int NativeIndex
        {
            get;
        }

        public BattleSlot Slot
        {
            get;
        }

        public int StageSlot
        {
            get;
        }

        public int AbilityId
        {
            get;
        }

        public string Name
        {
            get;
        }

        public bool IsItem
        {
            get;
        }

        public int ElementMask
        {
            get;
        }

        public bool NameVisible
        {
            get;
        }

        public double NameElapsedSeconds
        {
            get;
        }

        public bool LineupVisible
        {
            get;
        }

        public double LineupElapsedSeconds
        {
            get;
        }

        public double LineupDurationSeconds
        {
            get;
        }

        internal BattleAbilityPresentationSnapshot(long actionId, string actor, BattleSide side, int nativeIndex,
            BattleSlot slot, int stageSlot, BattleAbilityDefinition ability, bool nameVisible, double nameElapsed,
            bool lineupVisible = false, double lineupElapsed = 0, double lineupDuration = 0)
        {
            ActionId = actionId;
            Actor = actor;
            Side = side;
            NativeIndex = nativeIndex;
            Slot = slot;
            StageSlot = stageSlot;
            AbilityId = ability.Id;
            Name = ability.Name;
            IsItem = ability.IsItem;
            ElementMask = ability.ElementMask;
            NameVisible = nameVisible;
            NameElapsedSeconds = nameElapsed;
            LineupVisible = lineupVisible;
            LineupElapsedSeconds = lineupElapsed;
            LineupDurationSeconds = lineupDuration;
        }
    }

    // The renderer only needs the clock and side of visible lineup tasks.
    public readonly struct BattleLineupTiming
    {
        internal readonly int StageSlot;
        public readonly BattleSide Side;
        public readonly double Elapsed;
        public readonly double Duration;

        internal BattleLineupTiming(int stageSlot, BattleSide side, double elapsed, double duration)
        {
            StageSlot = stageSlot;
            Side = side;
            Elapsed = elapsed;
            Duration = duration;
        }
    }

    public enum BattleStageMessageKind
    {
        TrickName,
        ResultGetItem
    }

    public sealed partial class BattleSession
    {
        internal const float StealStageMessageDurationSeconds = 3f;

        private sealed class StageMessage
        {
            public BattleSide Side;
            public BattleStageMessageKind Kind;
            public string Text, LanguageKey;
            public bool AllowTrail;
            public BattleStageHandle? Handle;
            public long StartedTick;
            public float? DurationSeconds;
            public long ReferenceId;
            public BattleStageMessageSnapshot Published;
        }

        private readonly Dictionary<object, StageMessage> _stageMessageOwners = new();
        private readonly StageMessage[] _stageMessages = new StageMessage[2];
        private readonly Queue<(BattleSide Side, string Text)> _pendingResultStageMessages = new();
        private StageMessage _resultStageMessage;
        private readonly object _encounterStageMessage = new();
        private object _stealStageMessageOwner;
        private bool _encounterStageMessageStarted, _encounterStageMessageFinished;
        private long _nextStageMessage;

        private IReadOnlyList<BattleStageMessageSnapshot> _activeMessages = Array.Empty<BattleStageMessageSnapshot>();

        public IReadOnlyList<BattleStageMessageSnapshot> StageMessageReferences
        {
            get
            {
                if (Status != BattleSessionStatus.Running || _stageMessageOwners.Count == 0)
                    return _activeMessages = Array.Empty<BattleStageMessageSnapshot>();

                // Handles and timeouts can expire between draws. Each owner holds
                // its immutable snapshot only while it is part of the published set.
                int count = 0;
                bool added = false;
                foreach (StageMessage message in _stageMessageOwners.Values)
                {
                    if (!IsStageMessageActive(message))
                    {
                        message.Published = null;
                        continue;
                    }
                    count++;
                    if (message.Published != null)
                        continue;
                    message.Published = new BattleStageMessageSnapshot(message.Side, message.Text, message.LanguageKey,
                        message.AllowTrail, 1, message.ReferenceId, message.Kind);
                    added = true;
                }
                if (count == 0)
                    return _activeMessages = Array.Empty<BattleStageMessageSnapshot>();
                if (!added && count == _activeMessages.Count)
                    return _activeMessages;

                var active = new BattleStageMessageSnapshot[count];
                int index = 0;
                foreach (StageMessage message in _stageMessageOwners.Values)
                    if (message.Published != null)
                        active[index++] = message.Published;
                Array.Sort(active, (a, b) => a.ReferenceId.CompareTo(b.ReferenceId));
                return _activeMessages = Array.AsReadOnly(active);
            }
        }

        // UIStaticCB keeps the last SetText even when that particular caller
        // hides: its window remains visible until all ShowWindow references end.
        // ResultGetItem owns an independent channel mirroring native m_pResultGetItem.
        public IReadOnlyList<BattleStageMessageSnapshot> StageMessages
        {
            get
            {
                if (Status != BattleSessionStatus.Running)
                    return Array.Empty<BattleStageMessageSnapshot>();
                var list = new List<BattleStageMessageSnapshot>(3);
                foreach (StageMessage message in _stageMessages)
                {
                    if (message == null)
                        continue;
                    int references = _stageMessageOwners.Values.Count(owner =>
                        owner.Kind == BattleStageMessageKind.TrickName &&
                        owner.Side == message.Side &&
                        IsStageMessageActive(owner));
                    if (references > 0)
                        list.Add(new BattleStageMessageSnapshot(message.Side, message.Text, message.LanguageKey,
                            message.AllowTrail, references, message.ReferenceId, message.Kind));
                }
                if (_resultStageMessage != null)
                {
                    int references = _stageMessageOwners.Values.Count(owner =>
                        owner.Kind == BattleStageMessageKind.ResultGetItem &&
                        IsStageMessageActive(owner));
                    if (references > 0)
                        list.Add(new BattleStageMessageSnapshot(_resultStageMessage.Side, _resultStageMessage.Text,
                            _resultStageMessage.LanguageKey, _resultStageMessage.AllowTrail, references,
                            _resultStageMessage.ReferenceId, _resultStageMessage.Kind));
                }
                return Array.AsReadOnly(list.ToArray());
            }
        }

        private bool IsStageMessageActive(StageMessage message) =>
            (!message.Handle.HasValue || _stage.IsActive(message.Handle.Value)) &&
            (!message.DurationSeconds.HasValue ||
                (SimulationTick - message.StartedTick) * BattleStageScheduler.StepSeconds <= message.DurationSeconds.Value);

        private void ShowStageMessage(object owner, BattleSide side, string text = null, string languageKey = null,
            bool allowTrail = false, BattleStageHandle? handle = null,
            BattleStageMessageKind kind = BattleStageMessageKind.TrickName, float? durationSeconds = null)
        {
            if (_stageMessageOwners.ContainsKey(owner))
                return;
            var message = new StageMessage
            {
                Side = side,
                Kind = kind,
                Text = text,
                LanguageKey = languageKey,
                AllowTrail = allowTrail,
                Handle = handle,
                StartedTick = SimulationTick,
                DurationSeconds = durationSeconds,
                ReferenceId = checked(++_nextStageMessage)
            };
            _stageMessageOwners.Add(owner, message);
            if (kind == BattleStageMessageKind.ResultGetItem)
                _resultStageMessage = message;
            else
                _stageMessages[(int)side] = message;
        }

        private void HideStageMessage(object owner)
        {
            if (owner == null || !_stageMessageOwners.Remove(owner, out StageMessage removed))
                return;
            if (ReferenceEquals(owner, _stealStageMessageOwner))
                _stealStageMessageOwner = null;
            if (removed.Kind == BattleStageMessageKind.ResultGetItem && ReferenceEquals(_resultStageMessage, removed))
                _resultStageMessage = _stageMessageOwners.Values
                    .Where(message => message.Kind == BattleStageMessageKind.ResultGetItem && IsStageMessageActive(message))
                    .OrderBy(message => message.ReferenceId)
                    .LastOrDefault();
        }

        private void ShowStealStageMessage(BattleSide side, int stolenMoney, int actualMoney, int itemId, int stolenCount, int actualCount)
        {
            if (Status != BattleSessionStatus.Running || _ending)
                return;

            string itemName = null;
            if (stolenCount > 0)
            {
                itemName = itemId > 0 && Definitions?.Items.TryGetValue(itemId, out BattleAbilityDefinition item) == true &&
                    !string.IsNullOrWhiteSpace(item.Name)
                    ? item.Name
                    : $"物品 {itemId}";
            }

            string text = FormatStealStageMessage(stolenMoney, actualMoney, itemName, stolenCount, actualCount);
            _pendingResultStageMessages.Enqueue((side, text));
            AdvanceResultStageMessageQueue();
        }

        private void AdvanceResultStageMessageQueue()
        {
            if (Status != BattleSessionStatus.Running || _ending)
                return;
            if (_stealStageMessageOwner != null)
            {
                if (_stageMessageOwners.TryGetValue(_stealStageMessageOwner, out StageMessage active) &&
                    IsStageMessageActive(active))
                    return;
                HideStageMessage(_stealStageMessageOwner);
                _stealStageMessageOwner = null;
            }
            if (_pendingResultStageMessages.Count == 0)
                return;
            (BattleSide side, string text) = _pendingResultStageMessages.Dequeue();
            _stealStageMessageOwner = new object();
            ShowStageMessage(_stealStageMessageOwner, side, text, allowTrail: true,
                kind: BattleStageMessageKind.ResultGetItem, durationSeconds: StealStageMessageDurationSeconds);
        }

        internal static string FormatStealStageMessage(int stolenMoney, int actualMoney, string itemName, int stolenCount, int actualCount)
        {
            string moneyLine = null;
            if (stolenMoney > 0)
            {
                moneyLine = actualMoney <= 0
                    ? "金钱已达上限，未获得"
                    : actualMoney < stolenMoney
                        ? $"得到 {actualMoney} 文钱（已达上限）"
                        : $"得到 {actualMoney} 文钱";
            }

            string itemLine = null;
            if (stolenCount > 0)
            {
                string displayName = string.IsNullOrWhiteSpace(itemName) ? "物品" : itemName;
                itemLine = actualCount <= 0
                    ? $"{displayName}已达上限，未获得"
                    : actualCount < stolenCount
                        ? $"得到 {displayName} {actualCount}（已达上限）"
                        : actualCount == 1
                            ? $"得到 {displayName}"
                            : $"得到 {displayName} {actualCount}";
            }

            if (moneyLine != null && itemLine != null)
                return moneyLine + "\n" + itemLine;
            return moneyLine ?? itemLine ?? "未偷到任何物品";
        }

        private void UpdateEncounterStageFeedback()
        {
            List<object> expired = null;
            foreach (var pair in _stageMessageOwners)
                if (!IsStageMessageActive(pair.Value))
                    (expired ??= new List<object>()).Add(pair.Key);

            if (expired != null)
                foreach (object owner in expired)
                    HideStageMessage(owner);
            AdvanceResultStageMessageQueue();
            if (_encounterStageMessageFinished || _scenario.Encounter == BattleEncounter.Normal)
                return;
            if (!_encounterStageMessageStarted)
            {
                _encounterStageMessageStarted = true;
                bool ally = _scenario.Encounter == BattleEncounter.AllyAmbush;
                ShowStageMessage(_encounterStageMessage, ally ? BattleSide.Ally : BattleSide.Enemy,
                    languageKey: ally ? "WeSneakAttackEnemy" : "EnemySneakAttackUs");
            }
            if (BattleStageScheduler.TimeAt(SimulationTick) > 3f)
            {
                HideStageMessage(_encounterStageMessage);
                _encounterStageMessageFinished = true;
            }
        }

        private void ClearStageFeedback()
        {
            _stageMessageOwners.Clear();
            _activeMessages = Array.Empty<BattleStageMessageSnapshot>();
            Array.Clear(_stageMessages, 0, _stageMessages.Length);
            _pendingResultStageMessages.Clear();
            _resultStageMessage = null;
            _stealStageMessageOwner = null;
        }

        // These are captured views of already-advanced tasks. Inspection never
        // starts a task, samples a random stream, or moves either battle clock.
        public IReadOnlyList<BattleAbilityPresentationSnapshot> AbilityPresentations =>
            Array.AsReadOnly(CaptureAbilityPresentations().OrderBy(value => value.StageSlot).ToArray());

        private static bool LineupVisible(AbilityPresentationRun stage, AbilityPresentationSubtask lineup) =>
            stage.Profile.Kind == BattleAbilityStageKind.Magic && lineup.Status == 1;

        public void CopyVisibleLineups(List<BattleLineupTiming> destination)
        {
            if (destination == null)
                throw new ArgumentNullException(nameof(destination));
            destination.Clear();
            if (Status != BattleSessionStatus.Running)
                return;

            double time = BattleStageScheduler.TimeAt(SimulationTick);
            foreach (var pair in _abilityPresentations)
            {
                AbilityPresentationRun stage = pair.Value;
                ActionRun run = stage.Owner.Run;
                AbilityPresentationSubtask lineup = stage.Steps[(int)BattleAbilityStageStep.Lineup];
                if (run?.Id != pair.Key || !LineupVisible(stage, lineup))
                    continue;

                // Match the stable stage ordering of AbilityPresentations
                // without materializing names, weapons or unrelated stages.
                int slot = run.StageHandle?.Slot ?? int.MaxValue;
                int index = destination.Count;
                while (index > 0 && destination[index - 1].StageSlot > slot)
                    index--;
                destination.Insert(index, new BattleLineupTiming(slot, stage.Owner.Initial.Side,
                    Math.Max(0, time - lineup.Started), stage.Profile.LineupSeconds));
            }
        }

        private IEnumerable<BattleAbilityPresentationSnapshot> CaptureAbilityPresentations()
        {
            if (Status != BattleSessionStatus.Running)
                yield break;
            double time = BattleStageScheduler.TimeAt(SimulationTick);
            foreach (var pair in _abilityPresentations)
            {
                AbilityPresentationRun stage = pair.Value;
                Actor actor = stage.Owner;
                ActionRun run = actor.Run;
                if (run?.Id != pair.Key)
                    continue;
                AbilityPresentationSubtask name = stage.Steps[(int)BattleAbilityStageStep.Name];
                AbilityPresentationSubtask lineup = stage.Steps[(int)BattleAbilityStageStep.Lineup];
                yield return new BattleAbilityPresentationSnapshot(run.Id, actor.Initial.InstanceId,
                    actor.Initial.Side, NativeActorIndex(actor), actor.Slot, run.StageHandle?.Slot ?? int.MaxValue,
                    run.Ability, name.Status == 1, Math.Max(0, time - name.Started),
                    LineupVisible(stage, lineup),
                    Math.Max(0, time - lineup.Started), stage.Profile.LineupSeconds);
            }
            foreach (var pair in _magicSwordStages)
            {
                MagicSwordStageRun stage = pair.Value;
                Actor actor = _byId[stage.Actor];
                ActionRun run = actor.Run;
                if (run?.Id != pair.Key)
                    continue;
                double elapsed = Math.Max(0, time - stage.NameStarted);
                yield return new BattleAbilityPresentationSnapshot(run.Id, actor.Initial.InstanceId,
                    actor.Initial.Side, NativeActorIndex(actor), actor.Slot, run.StageHandle?.Slot ?? int.MaxValue,
                    run.Ability, stage.NameShown && elapsed <= BattleMagicSwordStageProfile.NameDelaySeconds,
                    elapsed);
            }
        }
    }

    public sealed class BattleStageMessageSnapshot
    {
        public BattleSide Side
        {
            get;
        }

        public string Text
        {
            get;
        }

        public string LanguageKey
        {
            get;
        }

        public bool AllowTrail
        {
            get;
        }

        public int ReferenceCount
        {
            get;
        }

        public long ReferenceId
        {
            get;
        }

        public BattleStageMessageKind Kind
        {
            get;
        }

        internal BattleStageMessageSnapshot(BattleSide side, string text, string languageKey, bool allowTrail, int references,
            long referenceId = 0, BattleStageMessageKind kind = BattleStageMessageKind.TrickName)
        {
            Side = side;
            Text = text;
            LanguageKey = languageKey;
            AllowTrail = allowTrail;
            ReferenceCount = references;
            ReferenceId = referenceId;
            Kind = kind;
        }
    }
}
