// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.GameSystems.Team
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Command;
    using Command.Extensions;
    using Core.Command;
    using Core.Command.SceCommands;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Core.DataReader.Ini;
    using Core.Primitives;
    using Data;
    using Inventory;
    using Newtonsoft.Json;
    using global::Pal3.Battle;

    public sealed partial class PlayerProgressManager : IDisposable,
        ICommandExecutor<PlayerSetActorLevelCommand>,
        ICommandExecutor<ActorSetAttributeValueCommand>,
        ICommandExecutor<ActorAddAttributeValueCommand>,
        ICommandExecutor<ActorEquipStorySwordCommand>,
        ICommandExecutor<ActorSetAttributeToFullCommand>,
        ICommandExecutor<TeamSetAttributeToFullCommand>,
        ICommandExecutor<ActorAddSkillCommand>,
        ICommandExecutor<PlayerSetProgressCommand>,
        ICommandExecutor<InventoryGrantEquipmentCommand>,
        ICommandExecutor<InventoryGrantRewardCommand>,
        ICommandExecutor<ResetGameStateCommand>
    {
#if PAL3
        private const string Variant = "PAL3";
        private const int DemonSuppressingSword = 6602;
        private const int DemonSword = 6603;

        private static readonly (int Level, int Experience, int Weapon, (int Skill, int Uses)[] Skills)[] StartingProgress =
        {
            (1, 0, 0, new[] { (301, 0) }),
            (1, 0, 82201, new[] { (321, 0) }),
            (14, 5594, 82101, new[] { (4301, 0), (4302, 0), (311, 45), (312, 0) }),
            (10, 1943, 82301, new[] { (4401, 0), (316, 45), (317, 15), (318, 0) }),
            (13, 4341, 82001, new[] { (4501, 0), (306, 45), (307, 15), (308, 0) })
        };
#elif PAL3A
        private const string Variant = "PAL3A";

        // The released new-game initializer at 0x40AA83–0x40B380 overrides the GDB defaults.
        private static readonly (int Level, int Experience, int[] Equipment, (int Skill, int Uses)[] Skills)[] StartingProgress =
        {
            (1, 0, new[] { 82101, 80001, 0, 83002 }, new[] { (306, 0) }),
            (1, 0, new[] { 82201, 0, 84101, 0 }, new[] { (316, 0) }),
            (6, 240, new[] { 82301, 80102, 84102, 83101 }, new[] { (301, 45), (302, 0), (4301, 0) }),
            (30, 21150, new[] { 82404, 80006, 84004, 83005 }, new[] { (321, 45), (322, 30), (323, 0), (4401, 0), (4402, 0), (4403, 0) }),
            (22, 7700, new[] { 82508, 80005, 84007, 83006 }, new[] { (311, 45), (312, 0) })
        };
#endif

        internal const int NoNativePoison = 31; // FS_NUM in both archives
        internal const int MaximumLevel = 100;
        private const int WholeTeamActorId = 6;

        // This state owns its arrays. The cached resource records are read-only inputs.
        [UnityEngine.Scripting.Preserve]
        internal sealed class ActorProgress
        {
            [JsonProperty(Required = Required.Always)] public int Level;
            [JsonProperty(Required = Required.Always)] public int Experience;
            [JsonProperty(Required = Required.Always)] public int[] Equipment = new int[6];
            [JsonProperty(Required = Required.Always)] public int?[] AttributeOverrides = new int?[12];
            [JsonProperty(Required = Required.Always)] public Dictionary<int, int> SkillUses = new();

            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] BaseAttributeAdjustments;
            public Dictionary<int, BattleSkill> BattleSkills = new();
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public ActorCombatStateType? FieldPoison;
            // Absent in older saves and when the leader's role agrees with the locale.
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? NativeRolePoison;
            // Only old snapshots omit the counter. Native zero still owes its first hit.
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? FieldPoisonCounter;
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public float FieldPoisonLastHurt;
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public float FieldPoisonTime;
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public float FieldPoisonDistance;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public GameBoxVector3? FieldPoisonLastPosition;
            // Retain the archive key used when the shared clock only tracked 神炼水.
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public float FieldExperienceBoostRemaining;
            [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public FieldEffects ActiveFieldEffects;

            // Original saves and story sword swaps can retain maxima until the next stat refresh.
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int[] StorySwordAttributes;

            [JsonIgnore] public int[] MaximumAttributes;

            // Antidotes and party status consult fightstate. Only the leader's
            // terrain damage and field HUD follow the active locale instead.
            [JsonIgnore]
            internal ActorCombatStateType? RolePoison => NativeRolePoison switch
            {
                null => FieldPoison,
                NoNativePoison => null,
                int poison => (ActorCombatStateType)poison,
            };

            internal void SetFieldPoison(ActorCombatStateType? poison)
            {
                NativeRolePoison = null;
                FieldPoison = poison;
                // A newly applied poison owes its first hit. Original role flags are restored separately.
                FieldPoisonCounter = poison.HasValue ? 0 : null;
                FieldPoisonLastHurt = 0f;
                FieldPoisonTime = 0f;
                FieldPoisonDistance = 0f;
                FieldPoisonLastPosition = null;
            }
        }

        private const int MaximumBaseAttributeAdjustment = 9999;

        private readonly IDictionary<int, CombatActorInfo> _actors;
        private readonly IDictionary<int, GameItemInfo> _items;
        private readonly IDictionary<int, SkillInfo> _skills;
        private readonly Dictionary<int, int> _techniqueOrder = new();
        private readonly int[] _experienceThresholds;
        private readonly Action<string, string> _notifySkillLearned;
        private readonly TeamManager _team;
        private readonly InventoryManager _inventory;
        private readonly Dictionary<int, ActorProgress> _progress = new();
#if PAL3
        private BattleMagicSwordSnapshot _magicSwordCultivation = new BattleMagicSword().Capture();
#endif

        internal event Action<int> WeaponChanged;

#if PAL3A
        internal event Action<int> FieldItemUsed;
#endif

        public PlayerProgressManager(GameResourceProvider resources, TeamManager team, InventoryManager inventory)
            : this(resources.GetCombatActorInfos(), resources.GetGameItemInfos(), team, inventory,
                resources.GetSkillInfos(), resources.GetGameResourceFile<CombatConfigFile>(
                    FileConstants.DataScriptFolderVirtualPath + "combat.ini").LevelExperienceTable, resources.SkillOrder)
        {
            string learned = resources.Codepage == 950 ? "習得" : "习得";
            _notifySkillLearned = (actor, skill) =>
                Pal3.Instance.Execute(new UIDisplayHeadMessageCommand($"{actor}{learned}{skill}"));
        }

        internal PlayerProgressManager(IDictionary<int, CombatActorInfo> actors,
            IDictionary<int, GameItemInfo> items, TeamManager team, InventoryManager inventory = null,
            IDictionary<int, SkillInfo> skills = null, int[] experienceThresholds = null, IReadOnlyList<int> skillOrder = null)
        {
            _actors = actors;
            _items = items;
            _team = team;
            _inventory = inventory;
            _skills = skills ?? new Dictionary<int, SkillInfo>();
            if (skillOrder != null)
            {
                foreach (int id in skillOrder)
                    if (_skills.TryGetValue(id, out var skill) && skill.Type == SkillType.Technique)
                        _techniqueOrder.TryAdd(id, _techniqueOrder.Count);
            }

            _experienceThresholds = experienceThresholds ?? Array.Empty<int>();
            if (_inventory != null)
                _inventory.RemoveEquippedItems += TryRemoveEquippedItems;
            CommandExecutorRegistry<ICommand>.Instance.Register(this);
        }

        public void Dispose()
        {
            if (_inventory != null)
                _inventory.RemoveEquippedItems -= TryRemoveEquippedItems;
            CommandExecutorRegistry<ICommand>.Instance.UnRegister(this);
        }

        internal bool TryGetActor(int actorId, out CombatActorInfo actor)
        {
            actor = default;
            return ActorConstants.MainActorCombatActorIdMap.TryGetValue((PlayerActorId)actorId, out int combatId)
                && _actors.TryGetValue(combatId, out actor);
        }

        private ActorProgress Get(int actorId)
        {
            if (_progress.TryGetValue(actorId, out ActorProgress progress))
                return progress;
            progress = CreateInitialProgress(actorId);
            _progress.Add(actorId, progress);
            return progress;
        }

        internal ActorProgress CreateInitialProgress(int actorId)
        {
            if (!TryGetActor(actorId, out _))
                throw new ArgumentOutOfRangeException(nameof(actorId));

            var starting = StartingProgress[actorId];
            var progress = new ActorProgress
            {
                Level = starting.Level,
                Experience = starting.Experience
            };
#if PAL3
            if (CanEquip(actorId, EquipmentSlot.Weapon, starting.Weapon))
                progress.Equipment[(int)EquipmentSlot.Weapon] = starting.Weapon;
#elif PAL3A
            for (int slot = 0; slot < starting.Equipment.Length; slot++)
            {
                int item = starting.Equipment[slot];
                if (CanEquip(actorId, (EquipmentSlot)slot, item))
                    progress.Equipment[slot] = item;
            }
#endif

            foreach ((int skill, int uses) in starting.Skills)
            {
                if (_skills.ContainsKey(skill))
                    progress.SkillUses[skill] = uses;
            }

            LearnTechniquesForLevel(actorId, progress);
            return progress;
        }

        public int GetLevel(int actorId) => Get(actorId).Level;

        public int GetExperience(int actorId) => Get(actorId).Experience;

        public string GetName(int actorId) => TryGetActor(actorId, out CombatActorInfo actor) ? actor.Name : string.Empty;

        public int GetEquipment(int actorId, EquipmentSlot slot) => Get(actorId).Equipment[(int)slot];

        internal bool TryGetWeapon(int actorId, out GameItemInfo weapon)
        {
            weapon = default;
            return TryGetActor(actorId, out _) &&
                _items.TryGetValue(GetEquipment(actorId, EquipmentSlot.Weapon), out weapon);
        }

        internal (string Model, string Texture) GetWeaponPresentation(int actorId)
        {
            return TryGetWeapon(actorId, out GameItemInfo weapon) && !string.IsNullOrWhiteSpace(weapon.ModelName)
                ? (weapon.ModelName, weapon.ModelName + weapon.ImageId + ".tga")
                : (null, null);
        }

        public int GetWeaponType(int actorId) => TryGetWeapon(actorId, out GameItemInfo weapon) ? (int)weapon.WeaponType : 0;

        public (int Id, string Name, int Uses, int Proficiency)[] GetSkills(int actorId)
        {
            ActorProgress progress = Get(actorId);
            int[] ids = progress.SkillUses.Keys.OrderBy(id => id).ToArray();
            if (_techniqueOrder.Count > 0)
            {
                // Native technique slots follow the GDB table. Only replace technique
                // rows so the combined menu keeps each spell in its original position.
                int[] techniques = ids.Where(_techniqueOrder.ContainsKey).OrderBy(id => _techniqueOrder[id]).ToArray();
                int slot = 0;
                for (int i = 0; i < ids.Length; i++)
                    if (_techniqueOrder.ContainsKey(ids[i]))
                        ids[i] = techniques[slot++];
            }

            return ids.Select(id =>
            {
                SkillInfo skill = _skills[id];
                return (id, skill.Name, progress.SkillUses[id], GetSkillProficiency(progress, id, skill));
            }).ToArray();
        }

        internal static int GetSkillProficiency(ActorProgress progress, int id, SkillInfo skill)
        {
            int tier = skill.Type is SkillType.AssistMagic or SkillType.DamageMagic or SkillType.RecoverMagic &&
                skill.CumulativeUseThresholds != null
                ? BattleSkill.CalculateProficiency(progress.SkillUses[id], 1,
                    skill.CumulativeUseThresholds.Select(value => (int)value).ToArray())
                : 1;
            return progress.BattleSkills.TryGetValue(id, out BattleSkill battleSkill)
                ? Math.Max(tier, battleSkill.Level)
                : tier;
        }

        public bool TrySetSkillUses(int actorId, int skillId, int uses)
        {
            if (uses < 0 || !TryGetActor(actorId, out _))
                return false;

            ActorProgress progress = Get(actorId);
            if (!progress.SkillUses.ContainsKey(skillId))
                return false;

            progress.SkillUses[skillId] = uses;
            return true;
        }

        internal List<BattleSkill> CaptureBattleSkills(int actorId)
        {
            ActorProgress progress = Get(actorId);
            int limit = Variant == "PAL3A" ? ushort.MaxValue : byte.MaxValue;
            var skills = progress.BattleSkills.ToDictionary(pair => pair.Key, pair => pair.Value.Copy());
            foreach (var skill in GetSkills(actorId))
            {
                if (!skills.TryGetValue(skill.Id, out BattleSkill captured))
                {
                    captured = new BattleSkill { Id = skill.Id };
                    skills.Add(skill.Id, captured);
                }
                captured.Level = Math.Max(captured.Level, skill.Proficiency);
                captured.Uses = Math.Min(skill.Uses, limit);
                captured.Mastered = true;
            }
            return skills.Values.OrderBy(skill => skill.Id).ToList();
        }

        internal void SettleBattleActor(int actorId, BattleActorSnapshot actor)
        {
#if PAL3A
            FlushPendingRareChestLevel(actorId);
#endif
            ActorProgress progress = Get(actorId);
            bool preserveVitals = progress.StorySwordAttributes != null;
            progress.Level = actor.Level;
            progress.Experience = Math.Max(0, actor.Experience);
            InvalidateAttributes(progress);
            int[] vitals = { actor.Hp, actor.Sp, actor.Mp };
            int[] maxima = MaximumAttributes(actorId, progress);
            for (int i = 0; i < vitals.Length; i++)
                progress.AttributeOverrides[i] = preserveVitals ? Math.Max(0, vitals[i]) : Math.Clamp(vitals[i], 0, Math.Max(0, maxima[i]));
            foreach (BattleSkillSnapshot skill in actor.Skills)
            {
                if (!_skills.ContainsKey(skill.Id))
                    continue;
                if (skill.Mastered)
                    progress.SkillUses[skill.Id] = skill.Uses;
                progress.BattleSkills[skill.Id] = new BattleSkill
                {
                    Id = skill.Id,
                    Level = skill.Level,
                    Uses = skill.Uses,
                    Mastered = skill.Mastered,
                    NativeMagicGroup = skill.NativeMagicGroup,
                    NativeMagicSlot = skill.NativeMagicSlot
                };
            }
        }

        internal int[] GetBattleAttributes(int actorId, BattleParticipant participant, BattleMagicSwordSnapshot cultivation)
        {
            ActorProgress progress = Get(actorId);
            var loadout = new ActorProgress
            {
                Level = progress.Level,
                Equipment = participant.Equipment,
                BaseAttributeAdjustments = progress.BaseAttributeAdjustments
            };
            return (progress.StorySwordAttributes ?? CalculateMaximumAttributes(actorId, loadout, cultivation, participant.UsesNativeDefaultWeapon))
                .Select(value => Math.Max(0, value))
                .ToArray();
        }

        public int[] GetMaximumAttributes(int actorId) => MaximumAttributes(actorId, Get(actorId)).ToArray();

        // A party member can enter the map before the first movement update
        // initializes their progress. Leave script-only actors untouched.
        internal void PrepareFieldAttributes(int actorId)
        {
#if PAL3A
            // Match the field HUD's alternate form mapping.
            if (actorId == 5)
                actorId = 2;
#endif
            if (_team.IsActorInTeam((PlayerActorId)actorId) && TryGetActor(actorId, out _))
            {
                _ = MaximumAttributes(actorId, Get(actorId));
            }
        }

        internal (int Hp, int MaxHp, int Sp, int MaxSp, int Magic, int MaxMagic) GetFieldVitals(int actorId)
        {
            ActorProgress progress = Get(actorId);
            int[] maximum = MaximumAttributes(actorId, progress);
            return (progress.AttributeOverrides[0] ?? maximum[0], maximum[0],
                progress.AttributeOverrides[1] ?? maximum[1], maximum[1],
                progress.AttributeOverrides[2] ?? maximum[2], maximum[2]);
        }

        internal (int Current, int Maximum) GetHp(int actorId)
        {
            ActorProgress progress = Get(actorId);
            int maximum = MaximumAttributes(actorId, progress)[0];
            return (progress.AttributeOverrides[0] ?? maximum, maximum);
        }

        public int[] GetCurrentAttributes(int actorId)
        {
            ActorProgress progress = Get(actorId);
            int[] values = MaximumAttributes(actorId, progress).ToArray();
            for (int attribute = 0; attribute < values.Length; attribute++)
                values[attribute] = progress.AttributeOverrides[attribute] ?? values[attribute];
            return values;
        }

        internal int[] PreviewEquipmentAttributes(int actorId, EquipmentSlot slot, int itemId)
        {
            int[] current = GetCurrentAttributes(actorId);
            if ((uint)slot >= 6 || itemId != 0 && !CanEquip(actorId, slot, itemId))
                return current;
            if (GetEquipment(actorId, slot) == itemId)
                return current;
            int[] values = PreviewEquipmentMaximumAttributes(actorId, slot, itemId);
            for (int index = 0; index < 3; index++)
                values[index] = Math.Clamp(current[index], 0, Math.Max(0, values[index]));
            return values;
        }

        internal int[] PreviewEquipmentMaximumAttributes(int actorId, EquipmentSlot slot, int itemId)
        {
            ActorProgress progress = Get(actorId);
            if ((uint)slot >= 6 || itemId != 0 && !CanEquip(actorId, slot, itemId) || progress.Equipment[(int)slot] == itemId)
                return GetMaximumAttributes(actorId);
            var loadout = new ActorProgress
            {
                Level = progress.Level,
                Equipment = progress.Equipment.ToArray(),
                BaseAttributeAdjustments = progress.BaseAttributeAdjustments,
            };
            loadout.Equipment[(int)slot] = itemId;
            return CalculateMaximumAttributes(actorId, loadout);
        }

        public bool CanEquip(int actorId, EquipmentSlot slot, int itemId)
        {
            ItemType type = slot.ItemTypeForSlot();
            return type != ItemType.None && itemId > 0 &&
                (Variant != "PAL3" || itemId != BattleMagicSwordRules.WeaponId || actorId == 0) &&
                _items.TryGetValue(itemId, out GameItemInfo item) &&
                item.Type == type && item.ApplicableActors?.Contains((PlayerActorId)actorId) == true;
        }

        // The original menus have no selectable empty weapon row (PAL3 MainEquipUI,
        // PAL3A 0x48F3E9 / 0x48F420). Script and restore paths can still use empty slots.
        internal static bool CanManuallyUnequip(EquipmentSlot slot) => slot != EquipmentSlot.Weapon;

        internal bool TryEquipFromMenu(int actorId, EquipmentSlot slot, int itemId) =>
            (itemId != 0 || CanManuallyUnequip(slot)) && TryEquip(actorId, slot, itemId);

        public bool TryEquip(int actorId, EquipmentSlot slot, int itemId)
        {
            if (_inventory == null || !TryGetActor(actorId, out _) || slot.ItemTypeForSlot() == ItemType.None ||
                (itemId != 0 && !CanEquip(actorId, slot, itemId)))
                return false;

            ActorProgress progress = Get(actorId);
            int previous = progress.Equipment[(int)slot];
            if (previous == itemId)
                return true;
            if (previous != 0 && _inventory.GetQuantity(previous) == int.MaxValue)
                return false;
            if (itemId != 0 && !_inventory.TryTake(itemId, 1))
                return false;

            if (previous != 0)
                _inventory.TryAdd(previous, 1);

            SetEquipment(actorId, progress, slot, itemId);
            return true;
        }

        internal bool TryHandleScriptReward(InventoryAddItemCommand command)
        {
            const int recipient = 0;
            int itemId = command.ItemId;
            bool equip = TryGetActor(recipient, out _) && CanEquip(recipient, EquipmentSlot.Weapon, itemId);
#if PAL3
            if (equip)
            {
                int currentWeapon = GetEquipment(recipient, EquipmentSlot.Weapon);
                equip = currentWeapon != DemonSword &&
                    (currentWeapon != DemonSuppressingSword || itemId == DemonSword);
            }
#elif PAL3A
            // This side-quest reward has an unambiguous recipient in the item table.
            equip &= itemId == 82116;
#endif

            int[] companions = InventoryManager.GetScriptRewardCompanions(itemId);
            if (!equip && companions.Length == 0)
                return false;

            int[] linkedChanges = new int[companions.Length * 2];
            for (int i = 0; i < companions.Length; i++)
            {
                linkedChanges[i * 2] = companions[i];
                linkedChanges[i * 2 + 1] = 1;
            }

            GrantReward(new InventoryGrantRewardCommand(itemId, command.Count, equip ? recipient : -1,
                equip ? (int)EquipmentSlot.Weapon : -1, linkedChanges), notifyLinked: false);
            return true;
        }

        public void Execute(InventoryGrantEquipmentCommand command) =>
            Execute(new InventoryGrantRewardCommand(command.ItemId, command.Count, command.ActorId,
                command.Slot, Array.Empty<int>()));

        public void Execute(InventoryGrantRewardCommand command) => GrantReward(command, notifyLinked: true);

        private void GrantReward(InventoryGrantRewardCommand command, bool notifyLinked)
        {
            if (_inventory == null || command.Count <= 0 || command.LinkedChanges.Length % 2 != 0)
                return;

            var changes = new Dictionary<int, long> { [command.ItemId] = command.Count };
            for (int index = 0; index < command.LinkedChanges.Length; index += 2)
            {
                int itemId = command.LinkedChanges[index];
                int quantity = command.LinkedChanges[index + 1];
                if (itemId == command.ItemId || quantity == 0)
                    return;

                changes[itemId] = changes.GetValueOrDefault(itemId) + quantity;
            }

            if (!_inventory.TryApplyInventoryChanges(changes))
                return;

            // A reward without a usable equipment target stays in the bag.
            TryEquip(command.ActorId, (EquipmentSlot)command.Slot, command.ItemId);
            foreach ((int itemId, long delta) in changes)
            {
                bool notify = itemId == command.ItemId ? !command.SuppressPrimaryNotification : notifyLinked;
                if (!notify)
                    continue;
                if (delta > 0)
                    _inventory.NotifyItemGranted(itemId, (int)delta);
                else if (delta < 0)
                    _inventory.NotifyItemRemoved(itemId, (int)-delta);
            }
        }

        public int FillEmptyEquipmentSlots(int actorId)
        {
            if (_inventory == null || !TryGetActor(actorId, out _))
                return 0;

            int equipped = 0;
            foreach (EquipmentSlot slot in Enum.GetValues(typeof(EquipmentSlot)))
            {
                if (GetEquipment(actorId, slot) != 0)
                    continue;

                int itemId = _inventory.GetAllItems().FirstOrDefault(item => CanEquip(actorId, slot, item.Key)).Key;
                if (itemId != 0 && TryEquip(actorId, slot, itemId))
                    equipped++;
            }

            return equipped;
        }

        private bool TryRemoveEquippedItems(int itemId, bool allCopies)
        {
            if (itemId <= 0)
                return false;

            bool removed = false;
            foreach (PlayerActorId actor in ActorConstants.MainActorCombatActorIdMap.Keys.OrderBy(id => id))
            {
                int actorId = (int)actor;
                if (!TryGetActor(actorId, out _))
                    continue;

                ActorProgress progress = Get(actorId);
                for (int slot = 0; slot < progress.Equipment.Length; slot++)
                {
                    if (progress.Equipment[slot] != itemId)
                        continue;

                    SetEquipment(actorId, progress, (EquipmentSlot)slot, 0);
                    if (!allCopies)
                        return true;
                    removed = true;
                }
            }
            return removed;
        }

        private void SetEquipment(int actorId, ActorProgress progress, EquipmentSlot slot, int itemId)
        {
#if PAL3A
            FlushPendingRareChestLevel(actorId);
#endif
            // Keep the current vitals on a gear swap, clamped to the new maxima.
            int[] before = GetCurrentAttributes(actorId);
            progress.Equipment[(int)slot] = itemId;
            RefreshAfterEquipmentChange(actorId, progress, before);

            if (slot == EquipmentSlot.Weapon)
                WeaponChanged?.Invoke(actorId);
        }

        private void RefreshAfterEquipmentChange(int actorId, ActorProgress progress, int[] before)
        {
            InvalidateAttributes(progress);
            int[] maxima = MaximumAttributes(actorId, progress);
            for (int i = 0; i < 3; i++)
                progress.AttributeOverrides[i] = Math.Clamp(before[i], 0, Math.Max(0, maxima[i]));
        }

#if PAL3
        internal bool CanTryOn(int actorId, EquipmentSlot slot, int itemId) =>
            _team.IsActorInTeam((PlayerActorId)actorId) && TryGetActor(actorId, out _) && CanEquip(actorId, slot, itemId);

        // EquipUI::EquipThis compares against the current trial outfit. Keep that outfit out of saved progress.
        internal int[] PreviewFittedEquipmentDeltas(int actorId, EquipmentSlot slot, int candidate,
            IReadOnlyList<(int ActorId, EquipmentSlot Slot, int ItemId)> fittings)
        {
            ActorProgress progress = Get(actorId);
            var outfit = new ActorProgress
            {
                Level = progress.Level,
                Equipment = progress.Equipment.ToArray(),
                BaseAttributeAdjustments = progress.BaseAttributeAdjustments,
            };
            foreach (var (actor, target, item) in fittings)
                if (actor == actorId)
                    outfit.Equipment[(int)target] = item;

            if (outfit.Equipment[(int)slot] == candidate)
                return new int[12];

            int[] before = CalculateMaximumAttributes(actorId, outfit);
            outfit.Equipment[(int)slot] = candidate;
            int[] after = CalculateMaximumAttributes(actorId, outfit);
            for (int i = 0; i < after.Length; i++)
                after[i] -= before[i];
            return after;
        }

        internal bool TryBuyFittedShopOrder(InventoryManager inventory, IReadOnlyDictionary<int, int> order, long price,
            IReadOnlyList<(int ActorId, EquipmentSlot Slot, int ItemId)> fittings)
        {
            if (inventory != _inventory || !inventory.TryPrepareShopOrder(order, price, out var changes))
                return false;

            // Reserve only purchased copies. A returned item cannot fund a second fitting.
            var occupied = new HashSet<(int, EquipmentSlot)>();
            foreach (var (actorId, slot, itemId) in fittings)
            {
                if (!occupied.Add((actorId, slot)) || !CanTryOn(actorId, slot, itemId) ||
                    changes.GetValueOrDefault(itemId) <= 0)
                    return false;

                changes[itemId]--;
            }

            var loadouts = new Dictionary<int, int[]>();
            foreach (var (actorId, slot, itemId) in fittings)
            {
                int previous = GetEquipment(actorId, slot);
                if (previous != 0)
                    changes[previous] = changes.GetValueOrDefault(previous) + 1;
                if (itemId == previous)
                    continue;

                if (!loadouts.TryGetValue(actorId, out int[] equipment))
                    loadouts[actorId] = equipment = Get(actorId).Equipment.ToArray();
                equipment[(int)slot] = itemId;
            }

            // Original Inventory::AddItem caps returns at 99. Refuse before payment instead of losing old gear.
            if (changes.Any(pair => pair.Value > inventory.GetShopPurchaseCapacity(pair.Key)) ||
                !inventory.TryApplyInventoryChanges(changes, -price))
                return false;

            // Clamp vitals once against the final outfit, then notify weapon observers.
            var weapons = new List<int>();
            foreach (var (actorId, equipment) in loadouts)
            {
                ActorProgress progress = Get(actorId);
                int[] before = GetCurrentAttributes(actorId);
                if (progress.Equipment[(int)EquipmentSlot.Weapon] != equipment[(int)EquipmentSlot.Weapon])
                    weapons.Add(actorId);
                progress.Equipment = equipment;
                RefreshAfterEquipmentChange(actorId, progress, before);
            }
            foreach (int actorId in weapons)
                WeaponChanged?.Invoke(actorId);
            return true;
        }

        internal void SetMagicSwordCultivation(BattleMagicSwordSnapshot cultivation, bool recalculate = true)
        {
            _progress.TryGetValue(0, out ActorProgress jingtian);
            int[] current = recalculate && jingtian != null ? GetCurrentAttributes(0) : null;
            _magicSwordCultivation = cultivation;
            if (jingtian != null)
            {
                if (recalculate)
                {
                    InvalidateAttributes(jingtian);
                    for (int index = 0; index < 3; index++)
                        jingtian.AttributeOverrides[index] = current[index];
                }
                else
                    jingtian.MaximumAttributes = null;
            }
        }
#endif

        private int[] MaximumAttributes(int actorId, ActorProgress progress) =>
            progress.StorySwordAttributes ?? (progress.MaximumAttributes ??= CalculateMaximumAttributes(actorId, progress));

        private static void InvalidateAttributes(ActorProgress progress)
        {
            progress.StorySwordAttributes = null;
            progress.MaximumAttributes = null;
            Array.Clear(progress.AttributeOverrides, 3, 9);
        }

        internal void RecalculateAttributes(int actorId, bool clampVitals = false)
        {
#if PAL3A
            FlushPendingRareChestLevel(actorId);
#endif
            ActorProgress progress = Get(actorId);
            int[] current = GetCurrentAttributes(actorId);
            InvalidateAttributes(progress);
            int[] maximum = MaximumAttributes(actorId, progress);
            for (int index = 0; index < 3; index++)
                progress.AttributeOverrides[index] = clampVitals ? Math.Clamp(current[index], 0, maximum[index]) : current[index];
        }

        internal void RecalculatePartyAttributes(bool clampVitals = false)
        {
            foreach (PlayerActorId actor in ActorConstants.MainActorCombatActorIdMap.Keys)
                if (TryGetActor((int)actor, out _))
                    RecalculateAttributes((int)actor, clampVitals);
        }

        internal int[] GetBaseAttributes(int actorId, int level)
        {
            TryGetActor(actorId, out CombatActorInfo actor);
            int[] values = Enumerable.Range(0, 12)
                .Select(index => actor.AttributeValues?.GetValueOrDefault((ActorAttributeType)index) ?? 0)
                .ToArray();
            BattlePlayerGrowth.Apply(values, actorId, level, Variant);
            return values;
        }

#if PAL3A
        internal int[] GetTitleBaseVitals(int actorId)
        {
            ActorProgress progress = Get(actorId);
            int[] values = GetBaseAttributes(actorId, progress.Level);
            return Enumerable.Range(0, 3).Select(index => checked(values[index] +
                (progress.BaseAttributeAdjustments?[index] ?? 0))).ToArray();
        }
#endif

        internal int[] CalculateMaximumAttributes(int actorId, ActorProgress progress,
            BattleMagicSwordSnapshot magicSword = null, bool usesNativeDefaultWeapon = false,
            bool includePermanentBonuses = true)
        {
            int[] values = GetBaseAttributes(actorId, progress.Level);
            if (includePermanentBonuses && progress.BaseAttributeAdjustments is { } adjustments)
            {
                for (int index = 0; index < values.Length; index++)
                    values[index] = Math.Max(0, checked(values[index] + adjustments[index]));
            }

            // Equipment attribute order matches BattleAttributeCalculator's loadout.
            var equipment = new List<BattleEquipmentDefinition>();
            for (int slot = 0; slot < progress.Equipment.Length; slot++)
            {
                int id = progress.Equipment[slot];
                if (id == 0 || !_items.TryGetValue(id, out GameItemInfo item))
                    continue;

                equipment.Add(new BattleEquipmentDefinition(new BattleEquipmentData
                {
                    Id = id,
                    Slot = slot,
                    MagicSwordCultivation = usesNativeDefaultWeapon && id == BattleMagicSwordRules.WeaponId ? magicSword : null,
                    Attributes = item.AttributeImpacts?.Where(pair => pair.Value.Type == AttributeImpactType.Absolute)
                        .Select(pair => new BattleAttributeEffect((int)pair.Key, BattleValueMode.Absolute, pair.Value.Value))
                        .ToArray() ?? Array.Empty<BattleAttributeEffect>(),
                    ElementMask = item.ElementAttributes?.Aggregate(0, (mask, element) => mask | (1 << (int)element)) ?? 0
                }));
            }

            var participant = new BattleParticipant
            {
                ActorId = ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)actorId],
                AttributeSource = BattleAttributeSource.BaseWithEquipment,
                Attributes = values,
                Equipment = progress.Equipment,
                UsesNativeDefaultWeapon = usesNativeDefaultWeapon,
            };
            return BattleAttributeCalculator.Calculate(participant, new BattleActorDefinition(new BattleActorData
            {
                InstanceId = participant.InstanceId,
                Identity = actorId,
                Equipment = equipment.ToArray(),
#if PAL3
                MagicSword = actorId == 0 && progress.Equipment[0] == BattleMagicSwordRules.WeaponId
                    ? magicSword ?? _magicSwordCultivation
                    : null
#endif
            }), Variant);
        }

        internal Dictionary<int, ActorProgress> CaptureProgress()
        {
#if PAL3A
            // The committed level must never outlive its unarchived refresh.
            FlushPendingRareChestLevels();
#endif
            return _progress.ToDictionary(pair => pair.Key, pair => CopyProgress(pair.Value));
        }

        internal void RestoreProgress(Dictionary<int, ActorProgress> progress)
        {
            int[] previousActors = _progress.Keys.ToArray();
#if PAL3A
            _pendingRareChestLevels.Clear();
#endif
            _progress.Clear();
            foreach ((int actorId, ActorProgress state) in progress)
                _progress.Add(actorId, CopyProgress(state));

            foreach (int actorId in previousActors.Union(progress.Keys))
                WeaponChanged?.Invoke(actorId);
        }

        internal static ActorProgress CopyProgress(ActorProgress source) => new()
        {
            Level = source.Level,
            Experience = source.Experience,
            Equipment = (int[])source.Equipment.Clone(),
            AttributeOverrides = (int?[])source.AttributeOverrides.Clone(),
            BaseAttributeAdjustments = (int[])source.BaseAttributeAdjustments?.Clone(),
            StorySwordAttributes = (int[])source.StorySwordAttributes?.Clone(),
            SkillUses = new Dictionary<int, int>(source.SkillUses),
            BattleSkills = source.BattleSkills.ToDictionary(pair => pair.Key, pair => pair.Value.Copy()),
            FieldPoison = source.FieldPoison,
            NativeRolePoison = source.NativeRolePoison,
            FieldPoisonCounter = source.FieldPoisonCounter,
            FieldPoisonLastHurt = source.FieldPoisonLastHurt,
            FieldPoisonTime = source.FieldPoisonTime,
            FieldPoisonDistance = source.FieldPoisonDistance,
            FieldPoisonLastPosition = source.FieldPoisonLastPosition,
            FieldExperienceBoostRemaining = source.FieldExperienceBoostRemaining,
            ActiveFieldEffects = source.ActiveFieldEffects,
        };

        internal bool IsValidProgress(int actorId, ActorProgress progress)
        {
            if (!TryGetActor(actorId, out _) ||
                progress is not { Equipment: { Length: 6 }, AttributeOverrides: { Length: 12 }, SkillUses: not null } ||
                progress.Level is < 1 or > MaximumLevel || progress.Experience < 0 ||
                (progress.StorySwordAttributes is { } storyAttributes && (storyAttributes.Length != 12 || storyAttributes.Any(value => value < 0))) ||
                !IsValidFieldPoison(progress) ||
                !IsValidFieldEffects(actorId, progress) ||
                (progress.BaseAttributeAdjustments is { } adjustments &&
                    (adjustments.Length != 12 || adjustments.Any(value => value is < -MaximumBaseAttributeAdjustment or > MaximumBaseAttributeAdjustment))) ||
                progress.SkillUses.Any(pair => pair.Value < 0 || !_skills.ContainsKey(pair.Key)) ||
                progress.BattleSkills == null || progress.BattleSkills.Any(pair => !_skills.ContainsKey(pair.Key) ||
                    pair.Value == null || pair.Value.Id != pair.Key || pair.Value.Level is < 1 or > 10 ||
                    pair.Value.Uses < 0 || pair.Value.Mastered && !progress.SkillUses.ContainsKey(pair.Key) ||
                    !ValidBattleMagicSlot(pair.Value)) ||
                progress.BattleSkills.Values.Where(skill => skill.NativeMagicGroup >= 0)
                    .GroupBy(skill => (skill.NativeMagicGroup, skill.NativeMagicSlot)).Any(group => group.Count() > 1))
                return false;

            for (int slot = 0; slot < progress.Equipment.Length; slot++)
            {
                int itemId = progress.Equipment[slot];
                if (itemId != 0 && !CanEquip(actorId, (EquipmentSlot)slot, itemId))
                    return false;
            }

            return true;
        }

        private static bool ValidBattleMagicSlot(BattleSkill skill) =>
            (skill.NativeMagicGroup == -1 && skill.NativeMagicSlot == -1) ||
            (skill.NativeMagicGroup is >= 0 and < 6 && skill.NativeMagicSlot >= 0 &&
                skill.NativeMagicSlot < (Variant == "PAL3A" ? 9 : 8));

        private bool IsValidSavedWeapon(PlayerSetProgressCommand command) =>
            command.WeaponItemId == 0 || CanEquip(command.ActorId, EquipmentSlot.Weapon, command.WeaponItemId);

        // Debug commands can set a level and weapon directly.
        public void Execute(PlayerSetProgressCommand command)
        {
            if (!TryGetActor(command.ActorId, out _))
                return;
            if (!IsValidSavedWeapon(command))
                throw new ArgumentException("Weapon is not usable by this actor.");

            ApplySavedLevelAndWeapon(command, Get(command.ActorId));
            WeaponChanged?.Invoke(command.ActorId);
        }

        private void ApplySavedLevelAndWeapon(PlayerSetProgressCommand command, ActorProgress progress)
        {
#if PAL3A
            FlushPendingRareChestLevel(command.ActorId);
#endif
            int level = Math.Clamp(command.Level, 1, MaximumLevel);
            if (progress.Level != level)
            {
                progress.Level = level;
                progress.Experience = MinimumExperience(level);
                InvalidateAttributes(progress);
                LearnTechniquesForLevel(command.ActorId, progress);
            }
            // Reinitialize current vitals from the new loadout.
            progress.Equipment[(int)EquipmentSlot.Weapon] = command.WeaponItemId;
            InvalidateAttributes(progress);
            Array.Clear(progress.AttributeOverrides, 0, 3);
        }

        public void Execute(PlayerSetActorLevelCommand command)
        {
            if (!TryGetActor(command.ActorId, out _) || _team == null)
                return;
#if PAL3A
            FlushPendingRareChestLevel(command.ActorId);
#endif

            int[] otherLevels = _team.GetActorsInTeam().Where(id => (int)id != command.ActorId && TryGetActor((int)id, out _))
                .Select(id => GetLevel((int)id)).ToArray();
            if (otherLevels.Length == 0)
                return;

            long target = (long)otherLevels.Sum() / otherLevels.Length;
#if PAL3
            target += command.LevelIncrease;
#endif
            ActorProgress progress = Get(command.ActorId);
            int level = (int)Math.Clamp(target, progress.Level, MaximumLevel);
            progress.Level = level;
            InvalidateAttributes(progress);
#if PAL3A
            progress.Experience = MinimumExperience(level);
#elif PAL3
            progress.Experience = Math.Max(progress.Experience, MinimumExperience(level));
#endif
            Array.Clear(progress.AttributeOverrides, 0, progress.AttributeOverrides.Length);
            LearnTechniquesForLevel(command.ActorId, progress);
        }

        internal int MinimumExperience(int level)
        {
            if (level < _experienceThresholds.Length)
                return Math.Max(0, _experienceThresholds[level]);

            // The table ends at level 99. The battle definition uses int.MaxValue for level 100.
            return level == MaximumLevel && _experienceThresholds.Length == MaximumLevel ? int.MaxValue : 0;
        }

        internal void LearnTechniquesForLevel(int actorId, ActorProgress progress)
        {
            foreach ((int id, SkillInfo skill) in _skills)
            {
                if (id > 0 && skill.Type == SkillType.Technique &&
                    skill.LearningActorLevel > 0 && skill.LearningActorLevel <= progress.Level &&
                    skill.ApplicableActors?.Contains((PlayerActorId)actorId) == true)
                    progress.SkillUses.TryAdd(id, 0);
            }
        }

        internal void AddPermanentAttribute(int actorId, int attribute, int amount)
        {
            if (attribute is < 3 or >= 12 || amount <= 0 || !TryGetActor(actorId, out _))
                throw new ArgumentOutOfRangeException();
            ActorProgress progress = Get(actorId);
            int[] current = GetCurrentAttributes(actorId);
            int[] adjustments = progress.BaseAttributeAdjustments ??= new int[12];
            adjustments[attribute] = (int)Math.Min(MaximumBaseAttributeAdjustment, (long)adjustments[attribute] + amount);
            InvalidateAttributes(progress);
            for (int i = 0; i < 3; i++)
                progress.AttributeOverrides[i] = current[i];
        }

        public void Execute(ActorAddAttributeValueCommand command)
        {
            if (command.AttributeType is >= 0 and < 12 && TryGetActor(command.ActorId, out _))
                Execute(new ActorSetAttributeValueCommand(command.ActorId, command.AttributeType,
                    unchecked(GetCurrentAttributes(command.ActorId)[command.AttributeType] + command.Value)));
        }

        public void Execute(ActorEquipStorySwordCommand command)
        {
            if (command.Mode is < 0 or > 1 || _inventory == null || !TryGetActor(0, out _))
                return;
            int weapon = command.Mode == 0 ? 6603 : 6602;
            if ((Variant != "PAL3" && weapon == BattleMagicSwordRules.WeaponId) ||
                !_items.TryGetValue(weapon, out var item) || item.Type != ItemType.Weapon)
                return;
            ActorProgress progress = Get(0);
            int previous = progress.Equipment[(int)EquipmentSlot.Weapon];
            if (previous != 0 && !_inventory.TryAdd(previous, 1))
                return;
            int[] current = GetCurrentAttributes(0);
            int[] maximum = GetMaximumAttributes(0);
            // Native 84 replaces only the equipment record, leaving all current attributes intact.
            progress.Equipment[(int)EquipmentSlot.Weapon] = weapon;
            progress.StorySwordAttributes = maximum;
            for (int attribute = 0; attribute < current.Length; attribute++)
                progress.AttributeOverrides[attribute] = current[attribute];
            WeaponChanged?.Invoke(0);
        }

        public void Execute(ActorSetAttributeValueCommand command)
        {
            if (command.AttributeType is < 0 or >= 12 || !TryGetActor(command.ActorId, out _))
                return;

            ActorProgress progress = Get(command.ActorId);
            progress.AttributeOverrides[command.AttributeType] = command.Value;
        }

        public void Execute(ActorSetAttributeToFullCommand command)
        {
            if (command.AttributeType is < 0 or >= 12)
                return;

            if (command.ActorId == WholeTeamActorId)
            {
                if (_team == null)
                    return;

                foreach (PlayerActorId actorId in _team.GetActorsInTeam())
                    RestoreAttribute((int)actorId, command.AttributeType);
            }
            else
            {
                RestoreAttribute(command.ActorId, command.AttributeType);
            }
        }

        public void Execute(TeamSetAttributeToFullCommand command)
        {
            if (_team == null)
                return;

            foreach (PlayerActorId actorId in _team.GetActorsInTeam())
            {
                for (int i = 0; i < 3; i++)
                    RestoreAttribute((int)actorId, i);
            }
        }

        private void RestoreAttribute(int actorId, int attribute)
        {
            if (_progress.TryGetValue(actorId, out ActorProgress progress))
                progress.AttributeOverrides[attribute] = null;
        }

        public void Execute(ActorAddSkillCommand command)
        {
            if (!TryGetActor(command.ActorId, out CombatActorInfo actor) ||
                !_skills.TryGetValue(command.SkillId, out SkillInfo skill))
            {
                return;
            }

            if (Get(command.ActorId).SkillUses.TryAdd(command.SkillId, 0))
            {
                NotifySkillLearned(actor.Name, skill.Name);
            }
        }

        internal void NotifySkillLearned(string actorName, string skillName) =>
            _notifySkillLearned?.Invoke(actorName, skillName);

        public void Execute(ResetGameStateCommand command)
        {
#if PAL3A
            _pendingRareChestLevels.Clear();
#endif
            _progress.Clear();
        }
    }
}
