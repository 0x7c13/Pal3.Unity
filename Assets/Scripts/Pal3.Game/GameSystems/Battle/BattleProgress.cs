// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using BattleEditor;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Favor;
    using Inventory;
    using Team;
    using State;
    using BattleModel = global::Pal3.Battle;

    internal sealed class BattleProgress
    {
        private readonly TeamManager _team;
        private readonly PlayerProgressManager _actors;
        private readonly InventoryManager _inventory;
        private readonly FavorManager _favor;
        private SavedBattleProgress _state = new() { CollectedCorpses = new() };
        private Dictionary<int, BattleModel.BattleRepeatCommand> _repeatCommands = new();
        private BattleModel.Presentation.BattleHudMenuMemory _menuMemory = new();

        internal BattleModel.Presentation.BattleHudMenuMemory MenuMemory
        {
            get => _menuMemory;
            set => _menuMemory = new(value?.MagicCategories, value?.AbilityRows);
        }

        internal void ClearMenuMemory()
        {
            _menuMemory.MagicCategories.Clear();
            _menuMemory.AbilityRows.Clear();
        }

        internal BattleProgress(TeamManager team, PlayerProgressManager actors, InventoryManager inventory, FavorManager favor)
        {
            _team = team;
            _actors = actors;
            _inventory = inventory;
            _favor = favor;
        }

        internal bool ScriptReportsSuccess => _state.LastOutcome != EncounterOutcome.Defeat;

        internal IReadOnlyList<int> RecordedMonsters => _state.DefeatedMonsters;

        internal CatalogueUpdates MonsterUpdates => _state.MonsterUpdates;

        internal CatalogueUpdates CorpseUpdates => _state.CorpseUpdates;

        internal CatalogueUpdates TheftUpdates => _state.TheftUpdates;

        internal bool HasCollectedCorpse(int id) => _state.CollectedCorpses.Contains(id);

        internal bool HasStolenFrom(int id) => _state.StolenFrom.Contains(id);

        internal void RecordThefts(IEnumerable<int> sources, IDictionary<int, Core.DataReader.Gdb.CombatActorInfo> actors)
        {
            // Keep each source for the detail page, but celebrate an item only once.
            foreach (int source in sources)
            {
                if (HasStolenFrom(source))
                    continue;
                if (actors.TryGetValue(source, out var actor) && actor.StealableItemId > 0 &&
                    !_state.StolenFrom.Any(id => actors.TryGetValue(id, out var prior) && prior.StealableItemId == actor.StealableItemId))
                    TheftUpdates.Unread.Add((int)actor.StealableItemId);
                _state.StolenFrom.Add(source);
            }
        }

        private bool IsCorpse(int id) => _inventory.TryGetItemInfo(id, out var item) && item.Type == ItemType.Corpse;

        private void RecordCorpse(int id, bool notify = true)
        {
            if (IsCorpse(id) && !HasCollectedCorpse(id))
            {
                _state.CollectedCorpses.Add(id);
                if (notify)
                    CorpseUpdates.Unread.Add(id);
            }
        }

        internal bool IsMonsterRecorded(int id) => _state.DefeatedMonsters.Contains(id);

#if PAL3A
        internal int SpiritWheelUseCount => _state.SpiritWheelUseCount;
#endif

        internal uint GetContactEncounterCount(uint authoredCount) => _actors.GetContactEncounterCount(authoredCount);

#if PAL3
        internal BattleModel.BattleMagicSword CaptureMagicSword() => _state.MagicSword.Copy();
#endif

        internal SavedBattleProgress Capture()
        {
            _state.PlayerMemory = BattlePlayerMemoryStorage.Capture(_repeatCommands, _menuMemory, _state.PlayerMemory);
            var snapshot = _state.Copy();
            // Omit an empty history only when restoring from the bag would give the same result.
            if (snapshot.CollectedCorpses.Count == 0 && _inventory?.GetItemsInBagOrder().Any(item => IsCorpse(item.Key)) != true)
                snapshot.CollectedCorpses = null;
            return snapshot;
        }

        internal void Restore(SavedBattleProgress snapshot, bool recalculateAttributes = true)
        {
            if (snapshot != null && !BattlePlayerMemoryStorage.IsValid(snapshot.PlayerMemory))
                throw new ArgumentException("Invalid saved player battle memory.", nameof(snapshot));
            var replacement = snapshot?.Copy() ?? new SavedBattleProgress();
            var commands = BattlePlayerMemoryStorage.Commands(replacement.PlayerMemory);
            var menu = BattlePlayerMemoryStorage.Menu(replacement.PlayerMemory);
#if PAL3
            _actors.SetMagicSwordCultivation(replacement.MagicSword.Capture(), recalculateAttributes);
#endif
            // Publish complete replacements only after validation and construction.
            // Missing old-v2 memory therefore clears both caches, never merges slots.
            replacement.CollectedCorpses ??= new();
            _state = replacement;
            // Original and older saves retain only the corpses still in the bag.
            if (snapshot is { CollectedCorpses: null } && _inventory != null)
                foreach (var item in _inventory.GetItemsInBagOrder())
                    if (item.Value > 0)
                        RecordCorpse(item.Key, notify: false);
            _repeatCommands = commands;
            _menuMemory = menu;
        }

        internal void RecordBattleEntry()
        {
            _state.BattleCount = unchecked(_state.BattleCount + 1);
        }

        internal void CaptureRepeatCommands(BattleModel.BattleSession session)
        {
            // A present player's cleared command (e.g. PAL3A field denial)
            // replaces its old memory; players absent from this fight retain theirs.
            foreach (BattleModel.BattleActorSnapshot actor in session.Actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally))
                _repeatCommands.Remove(BattleData.PlayerIdentity(actor.ActorId));
            foreach (BattleModel.BattleRepeatCommand command in session.CaptureRepeatCommands())
                _repeatCommands[command.ActorIdentity] = command.Copy();
        }

        internal BattleModel.BattleScenario CreateScenario(BattleData data, BattleContext context, bool toon)
        {
#if PAL3A
            _actors.FlushPendingRareChestLevels();
#endif
            int seed = UnityEngine.Random.Range(1, int.MaxValue);
            BattleModel.BattleEncounter encounter = ResolveEncounter(context, ref seed);
            var scenario = new BattleModel.BattleScenario
            {
                Variant = BattleData.Variant,
                DataFingerprint = data.Fingerprint,
                RepeatCommands = _repeatCommands.OrderBy(entry => entry.Key).Select(entry => entry.Value.Copy()).ToList(),
                Scene = context.BattleSceneName,
                SceneElement = (int)context.BattleSceneElementType,
                Music = context.BattleMusicName,
                Seed = seed,
                RoundLimit = context.MaxRound,
                FieldExperienceBoost = _actors.HasFieldExperienceBoost,
                ScriptBattle = context.IsScriptTriggeredBattle,
                MustFail = context.IsUnbeatable,
                GameOverOnDefeat = !context.IsNoGameOverWhenLose,
                ToonRendering = toon,
                Encounter = encounter,
                Money = _inventory.GetTotalMoney(),
                Items = _inventory.GetItemsInBagOrder().Select(item => new BattleModel.BattleItem { Id = item.Key, Count = item.Value }).ToList(),
#if PAL3A
                Pal3A = new BattleModel.BattlePal3AState
                {
                    SpiritWheel = new BattleModel.BattleSpiritWheel { Charges = (int[])_state.SpiritCharges.Clone() },
                    SpiritWheelUseCount = _state.SpiritWheelUseCount,
                    ProtectionTarget = _team.ProtectionTarget ?? -1,
                    NangongAbilitiesEnabled = context.NanGongHuangAbilitiesEnabled,
                    PengxuTransformEnabled = context.WangPengXuTransformEnabled,
                    NangongStartsTransformed = context.NanGongHuangStartsTransformed,
                    PengxuStartsTransformed = context.WangPengXuStartsTransformed,
                    PreserveLiaoRiLosses = context.PreserveLiaoRiLosses,
                    HpLoss = context.LiaoRiHpBonus,
                    MpLoss = context.LiaoRiMpBonus,
                },
#endif
            };

            var treasure = new Dictionary<int, int>(_state.TreasureUses);
            foreach (BattleModel.BattleItem item in scenario.Items)
                if (BattleModel.BattleSpecialRules.IsTreasure(BattleData.Variant, item.Id))
                    treasure.TryAdd(item.Id, 3);
            scenario.TreasureUses = treasure.Select(item => new BattleModel.BattleItem { Id = item.Key, Count = item.Value }).ToList();

            IEnumerable<PlayerActorId> party = _team.GetActorsInTeam();
            PlayerActorId leader = (PlayerActorId)context.PlayerActorId;
            if (!_team.IsActorInTeam(leader) && ActorConstants.MainActorCombatActorIdMap.ContainsKey(leader))
                party = party.Prepend(leader);
            BattleModel.BattleSlot[] usedSlots = party.Where(_team.IsActorInTeam)
                .Select(actor => (BattleModel.BattleSlot)_team.GetFormationPosition(actor)).ToArray();
            foreach (PlayerActorId actor in party)
            {
                BattleModel.BattleSlot slot = _team.IsActorInTeam(actor)
                    ? (BattleModel.BattleSlot)_team.GetFormationPosition(actor)
                    : Enum.GetValues(typeof(BattleModel.BattleSlot)).Cast<BattleModel.BattleSlot>().First(slot => !usedSlots.Contains(slot));
                scenario.Participants.Add(CreateAlly(data, actor, slot));
            }

            for (int slot = 0; slot < context.EnemyIds.Length; slot++)
            {
                uint id = context.EnemyIds[slot];
                if (id == 0)
                    continue;
                BattleModel.BattleParticipant enemy = data.CreateParticipant(checked((int)id),
                    BattleModel.BattleSide.Enemy, (BattleModel.BattleSlot)slot);
                enemy.InstanceId = $"enemy:{slot}";
                scenario.Participants.Add(enemy);
            }
            return scenario;
        }

        private static BattleModel.BattleEncounter ResolveEncounter(BattleContext context, ref int seed)
        {
            if (context.IsScriptTriggeredBattle)
                return BattleModel.BattleEncounter.Normal;

            BattleModel.BattleEncounter ambush = context.MeetType switch
            {
                MeetType.PlayerChasingEnemy => BattleModel.BattleEncounter.AllyAmbush,
                MeetType.EnemyChasingPlayer => BattleModel.BattleEncounter.EnemyAmbush,
                _ => BattleModel.BattleEncounter.Normal
            };
            if (ambush == BattleModel.BattleEncounter.Normal)
                return ambush;

            var random = new BattleModel.BattleRandom(seed, BattleData.Variant);
            bool succeeds = random.Probability(50);
            // The battle starts from the same random stream after the sneak attack roll.
            seed = unchecked((int)random.State);
            return succeeds ? ambush : BattleModel.BattleEncounter.Normal;
        }

        private BattleModel.BattleParticipant CreateAlly(BattleData data, PlayerActorId id, BattleModel.BattleSlot slot)
        {
            int actorId = (int)id;
            BattleModel.BattleParticipant actor = data.CreateParticipant(ActorConstants.MainActorCombatActorIdMap[id],
                BattleModel.BattleSide.Ally, slot);
            actor.InstanceId = $"party:{actorId}";
            actor.Level = _actors.GetLevel(actorId);
            actor.Experience = _actors.GetExperience(actorId);
            actor.Love = Math.Clamp(_favor.GetFavorByActor(actorId), 0, 999);
            actor.Equipment = Enumerable.Range(0, 6).Select(slotIndex => _actors.GetEquipment(actorId, (EquipmentSlot)slotIndex)).ToArray();
            actor.UsesNativeDefaultWeapon = false;
            actor.AttributeSource = BattleModel.BattleAttributeSource.ExplicitEffective;
            actor.Skills = _actors.CaptureBattleSkills(actorId);
            actor.MagicSword = null;
            BattleModel.BattleMagicSwordSnapshot cultivation = null;
#if PAL3
            cultivation = _state.MagicSword.Capture();
            if (actorId == 0 && actor.Equipment[0] is 0 or BattleModel.BattleMagicSwordRules.WeaponId)
                actor.MagicSword = _state.MagicSword.Copy();
#endif
            actor = BattleModel.BattleLoadoutRules.Prepare(BattleData.Variant, actor);
            actor.Attributes = _actors.GetBattleAttributes(actorId, actor, cultivation);
            actor.Vitals = _actors.GetCurrentAttributes(actorId).Take(3)
                .Select((value, index) => Math.Clamp(value, 0, actor.Attributes[index])).ToArray();
            return actor;
        }

        internal void SkipEncounter(bool mustFail) =>
            _state.LastOutcome = mustFail ? EncounterOutcome.Defeat : EncounterOutcome.Victory;

        internal int GetAiProfile(PlayerActorId actor) => _state.AiProfiles.GetValueOrDefault((int)actor);

        internal void ToggleStrategy(PlayerActorId actor, int bit)
        {
            if (_team.IsActorInTeam(actor))
            {
                _state.ToggleStrategy((int)actor, bit);
            }
        }

        internal void DisableAutomaticProfiles(BattleModel.BattleSession session)
        {
            // Stop only the current combatants, retaining their action permissions.
            foreach (var actor in session.Actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally))
            {
                int identity = BattleData.PlayerIdentity(actor.ActorId);
                if (_state.AiProfiles.TryGetValue(identity, out int flags))
                    _state.AiProfiles[identity] = flags & ~32;
                int profile = session.GetConfiguredAiProfile(actor.Id);
                if ((profile & 32) != 0)
                    session.SetAiProfile(actor.Id, profile & ~32);
            }
            session.SetAiAutoOnly(false);
        }

        internal void ApplyAiProfiles(BattleModel.BattleSession session)
        {
            foreach (BattleModel.BattleActorSnapshot actor in session.Actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally))
            {
                int identity = BattleData.PlayerIdentity(actor.ActorId);
                session.SetAiProfile(actor.Id, _state.AiProfiles.GetValueOrDefault(identity));
            }
        }

        internal void StoreAiProfiles(BattleModel.BattleSession session)
        {
            foreach (BattleModel.BattleActorSnapshot actor in session.Actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally))
            {
                _state.AiProfiles[BattleData.PlayerIdentity(actor.ActorId)] = session.GetConfiguredAiProfile(actor.Id);
            }
        }

        internal void Settle(BattleModel.BattleSession session, Action inventoryCommitted = null)
        {
            BattleModel.BattleResult result = session.Result;
            if (result.Status != BattleModel.BattleSessionStatus.Completed)
                return;

            StoreAiProfiles(session);
            // Result.Items is sorted by ID. The live battle bag retains stack removal and pickup order.
            var items = session.InventoryEntries.Where(item => item.Count > 0).ToDictionary(item => item.Id, item => item.Count);
            var treasureUses = result.TreasureUses.ToDictionary(item => item.Id, item => item.Count);
            bool writeActorProgress = result.Escaped || result.Winner == BattleModel.BattleSide.Ally;
            var formation = new Dictionary<int, int>();
            foreach (BattleModel.BattleActorSnapshot actor in result.Actors.Where(actor => actor.Side == BattleModel.BattleSide.Ally))
            {
                int identity = BattleData.PlayerIdentity(actor.ActorId);
                // Both released defeat paths write back formation configuration while
                // leaving the party's pre-battle HP, MP, SP, EXP, skills and favor intact.
                if (writeActorProgress)
                {
                    int startFavor = Math.Clamp(_favor.GetFavorByActor(identity), 0, 999);
                    _actors.SettleBattleActor(identity, actor);
                    _favor.ApplyBattleFavor(identity, startFavor, actor.Love);
                }
                if (_team.IsActorInTeam((PlayerActorId)identity))
                    formation.Add(identity, (int)actor.Slot);
            }
            if (writeActorProgress)
                _state.RecordMonsters(result.Actors.Where(actor => actor.Side == BattleModel.BattleSide.Enemy && actor.Hp <= 0)
                    .OrderBy(actor => actor.NativeIndex).Select(actor => actor.ActorId));

            // Keep the catalogue in acquisition order. Result.Loot is grouped and sorted by item ID.
            for (int i = result.SettlementEventStart; i < session.Events.Count; i++)
            {
                var entry = session.Events[i];
                if (entry.Kind == BattleModel.BattleEventKind.ItemChanged && entry.ActualDelta > 0)
                    RecordCorpse(entry.AbilityId);
            }
#if PAL3A
            // Only a participating pair can lose its selection. Keep absent roles and legacy 0/null intact.
            if (formation.ContainsKey(0))
            {
                if (session.ProtectionTarget is { } target)
                    _team.ProtectionTarget = result.Actors.First(actor => actor.Id == target).NativeIndex;
                else if (_team.ProtectionTarget is 1 or 2 && formation.ContainsKey(_team.ProtectionTarget.Value))
                    _team.ProtectionTarget = -1;
            }
#endif
            _team.RestoreFormation(formation);
            _inventory.RestoreInventory(writeActorProgress ? result.MoneyAfter : result.MoneyBefore, items);
            inventoryCommitted?.Invoke();
            _state.TreasureUses = treasureUses;
            _state.LastOutcome = result.Escaped ? EncounterOutcome.Escaped :
                result.Winner == BattleModel.BattleSide.Ally ? EncounterOutcome.Victory : EncounterOutcome.Defeat;

#if PAL3
            if (writeActorProgress && result.MagicSwords.TryGetValue("party:0", out BattleModel.BattleMagicSwordSnapshot sword))
                _state.MagicSword.Energy = sword.Energy;
#elif PAL3A
            if (writeActorProgress)
                _state.SpiritCharges = result.Pal3A.SpiritWheel.Charges.ToArray();
            // Each wheel use counts toward the ending even in a story defeat.
            _state.SpiritWheelUseCount = result.Pal3A.SpiritWheelUseCount;
#endif
        }
    }
}
