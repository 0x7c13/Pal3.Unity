// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle.Presentation
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;

    public enum BattleHudPage
    {
        Commands, Skills, Magic, Items, Targets, Formation, Protection, Ai, Sword
    }

    public sealed class BattleHudAbility
    {
        public BattleAbilityDefinition Definition
        {
            get; internal set;
        }

        public string ControlId
        {
            get; internal set;
        }

        public string Denied
        {
            get; internal set;
        }

        public int Count
        {
            get; internal set;
        }

        public int Uses
        {
            get; internal set;
        }

        public int Level
        {
            get; internal set;
        }
    }

    public readonly struct BattleHudAbilityMemoryKey : IEquatable<BattleHudAbilityMemoryKey>
    {
        public string Controller
        {
            get;
        }

        public BattleHudPage Page
        {
            get;
        }

        public int Category
        {
            get;
        }

        public BattleHudAbilityMemoryKey(string controller, BattleHudPage page, int category)
        {
            Controller = controller;
            Page = page;
            Category = category;
        }

        public bool Equals(BattleHudAbilityMemoryKey other) =>
            Page == other.Page &&
            Category == other.Category &&
            string.Equals(Controller, other.Controller, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is BattleHudAbilityMemoryKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(
            Controller != null ? StringComparer.Ordinal.GetHashCode(Controller) : 0,
            (int)Page,
            Category);
    }

    public sealed class BattleHudMenuMemory
    {
        public Dictionary<string, int> MagicCategories
        {
            get;
        }

        public Dictionary<BattleHudAbilityMemoryKey, int> AbilityRows
        {
            get;
        }

        public BattleHudMenuMemory() : this(null, null)
        {
        }

        public BattleHudMenuMemory(IReadOnlyDictionary<string, int> magicCategories,
            IReadOnlyDictionary<BattleHudAbilityMemoryKey, int> abilityRows)
        {
            MagicCategories = new Dictionary<string, int>(StringComparer.Ordinal);
            if (magicCategories != null)
                foreach (KeyValuePair<string, int> category in magicCategories)
                    if (!string.IsNullOrEmpty(category.Key) && category.Value is >= 0 and <= 5)
                        MagicCategories[category.Key] = category.Value;

            AbilityRows = new Dictionary<BattleHudAbilityMemoryKey, int>();
            if (abilityRows != null)
                foreach (KeyValuePair<BattleHudAbilityMemoryKey, int> row in abilityRows)
                    if (IsPersistentAbilityMemoryEntry(row.Key, row.Value))
                        AbilityRows[row.Key] = row.Value;
        }

        internal static bool IsPersistentAbilityMemoryEntry(BattleHudAbilityMemoryKey key, int abilityId) =>
            !string.IsNullOrEmpty(key.Controller) &&
            abilityId > 0 &&
            (key.Page == BattleHudPage.Skills && key.Category == 0 ||
                key.Page == BattleHudPage.Magic && key.Category is >= 0 and <= 5);
    }

    // Selection is local to the view. Reading this presenter never submits a
    // command, advances time, pays a resource, or chooses a random recipient.
    public sealed partial class BattleHudPresenter
    {
        private readonly struct AbilitiesCacheKey : IEquatable<AbilitiesCacheKey>
        {
            public readonly BattleSession Session;
            public readonly BattleHudStateStamp Stamp;
            public readonly string Controller;
            public readonly BattleHudPage Page;
            public readonly int Category;

            public AbilitiesCacheKey(BattleSession session, BattleHudStateStamp stamp, string controller, BattleHudPage page, int category)
            {
                Session = session;
                Stamp = stamp;
                Controller = controller;
                Page = page;
                Category = category;
            }

            public bool Equals(AbilitiesCacheKey other) =>
                ReferenceEquals(Session, other.Session) &&
                Page == other.Page &&
                Category == other.Category &&
                string.Equals(Controller, other.Controller, StringComparison.Ordinal) &&
                Stamp.Equals(other.Stamp);
        }

        private readonly struct FocusCacheKey : IEquatable<FocusCacheKey>
        {
            public readonly BattleSession Session;
            public readonly BattleHudStateStamp Stamp;
            public readonly string Controller;
            public readonly BattleHudPage Page;
            public readonly int Category;
            public readonly int BlockedMagicCategory;
            public readonly string FormationActor;
            public readonly bool AllowToolAiEditing;
            public readonly bool AllowRepeatControl;
            public readonly BattleAction Action;
            public readonly int Ability;

            public FocusCacheKey(BattleSession session, BattleHudStateStamp stamp, string controller, BattleHudPage page,
                int category, int blockedMagicCategory, string formationActor, bool allowToolAiEditing, bool allowRepeatControl,
                BattleAction action, int ability)
            {
                Session = session;
                Stamp = stamp;
                Controller = controller;
                Page = page;
                Category = category;
                BlockedMagicCategory = blockedMagicCategory;
                FormationActor = formationActor;
                AllowToolAiEditing = allowToolAiEditing;
                AllowRepeatControl = allowRepeatControl;
                Action = action;
                Ability = ability;
            }

            public bool Equals(FocusCacheKey other) =>
                ReferenceEquals(Session, other.Session) &&
                Page == other.Page &&
                Category == other.Category &&
                BlockedMagicCategory == other.BlockedMagicCategory &&
                AllowToolAiEditing == other.AllowToolAiEditing &&
                AllowRepeatControl == other.AllowRepeatControl &&
                Action == other.Action &&
                Ability == other.Ability &&
                string.Equals(Controller, other.Controller, StringComparison.Ordinal) &&
                string.Equals(FormationActor, other.FormationActor, StringComparison.Ordinal) &&
                Stamp.Equals(other.Stamp);
        }

        private readonly Dictionary<string, int> _magicCategories = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _itemCategories = new(StringComparer.Ordinal);
        private readonly Dictionary<BattleHudAbilityMemoryKey, int> _abilityRows = new();
        private readonly List<BattleHudItemEntry> _itemBuffer = new();
        private readonly List<BattleHudSkillEntry> _skillBuffer = new();
        private readonly HashSet<int> _seenAbilityIds = new();
        private readonly Dictionary<int, BattleHudSkillEntry> _skillLookup = new();
        private readonly List<BattleHudFocus> _navBuffer = new();
        private bool _abilitiesCacheValid;
        private AbilitiesCacheKey _abilitiesCacheKey;
        private IReadOnlyList<BattleHudAbility> _abilitiesCache = Array.Empty<BattleHudAbility>();
        private bool _focusCacheValid;
        private FocusCacheKey _focusCacheKey;
        private IReadOnlyList<BattleHudFocus> _focusCache = Array.Empty<BattleHudFocus>();
        private BattleSession _session;
        private BattleHudPage _returnPage;
        private BattleAction _action;
        private int _ability;
        private int _menuViewRevision;
        private long? _protectionDeathTick;
        private (string Actor, long? DeathTick) _protectionPreview;

        private void InvalidateMenuCache()
        {
            _abilitiesCacheValid = false;
            _abilitiesCacheKey = default;
            _abilitiesCache = Array.Empty<BattleHudAbility>();
            _focusCacheValid = false;
            _focusCacheKey = default;
            _focusCache = Array.Empty<BattleHudFocus>();
        }

        public string Controller
        {
            get; private set;
        }

        public BattleHudPage Page
        {
            get; private set;
        }

        public int Category
        {
            get; private set;
        }

        public string Target
        {
            get; private set;
        }

        public string ProtectionConfirmation => ProtectionSelection == null && _session.ProtectionTarget != null
            ? "取消援护 · 消耗本回合" : "确认援护";

        public string ProtectionSelection
        {
            get; private set;
        }

        public string Message
        {
            get; private set;
        }

        public int MenuViewRevision => _menuViewRevision;

        public BattleCommand Command => new(Controller, _action, Target, _ability);

        public bool TargetingMagic => Page == BattleHudPage.Targets && _action == BattleAction.Skill &&
            _session?.Definitions?.Skills.TryGetValue(_ability, out var ability) == true && IsMagicMenu(ability);

        public BattleTargetRange Range => _session?.GetActionTargetRange(Command) ?? BattleTargetRange.None;

        public IReadOnlyList<BattleActorSnapshot> Targets => _session?.GetTargetCandidates(Command) ?? Array.Empty<BattleActorSnapshot>();

        public IReadOnlyList<BattleActorSnapshot> Affected => _session?.GetPotentialAffectedTargets(Command) ?? Array.Empty<BattleActorSnapshot>();

        public IReadOnlyList<BattleCostEstimate> Costs => _session?.GetCostEstimate(Command) ?? Array.Empty<BattleCostEstimate>();

        public void Synchronize(BattleSession session) => Synchronize(session, out _);

        private readonly BattleSession.ActorPresentationBuffer _targetBuffer = new();

        // The HUD uses these targets synchronously until the next update.
        // Targets still returns a snapshot for callers that retain it.
        public void Synchronize(BattleSession session, out IReadOnlyList<BattleActorSnapshot> targets)
        {
            targets = Array.Empty<BattleActorSnapshot>();
            string waiting = session?.Status == BattleSessionStatus.Running ? session.WaitingActor : null;
            if (ReferenceEquals(_session, session) && Controller != null &&
                (Controller == session?.PendingInputActor || waiting == null && session?.IsInputPending(Controller) == true))
                waiting = Controller;
            if (_session != session || Controller != waiting)
            {
                if (_session != session)
                {
                    _magicCategories.Clear();
                    _itemCategories.Clear();
                    _abilityRows.Clear();
                }
                _session = session;
                Controller = waiting;
                Reset();
            }
            else if (Controller != null && session?.WaitingActor != Controller)
            {
                CancelPointer();
            }
            if (session?.ActiveFormationController != null)
            {
                if (Page != BattleHudPage.Formation)
                {
                    Reset();
                    Page = BattleHudPage.Formation;
                }
            }
            else if (Page == BattleHudPage.Formation)
                Reset();
            if (AbilityMenuBlocked())
                Reset();
            ResetInvalidProtectionInput();
            if (Page == BattleHudPage.Targets)
            {
                if (PressedTargetReplaced)
                    CancelPointer();
                targets = _targetBuffer.CaptureTargets(session, Command);
                if (targets.Count == 0)
                    Back();
                else if (!ContainsTarget(targets, Target))
                    FocusDefaultTarget();
            }
        }

        private bool AbilityMenuBlocked()
        {
            BattleState state;
            if (Page == BattleHudPage.Items || Page == BattleHudPage.Targets && _action == BattleAction.Item)
                state = BattleState.Forbidden;
            else if (Page == BattleHudPage.Magic || TargetingMagic)
                state = BattleState.Seal;
            else
                return false;
            return _session?.HasActiveState(Controller, state) == true;
        }

        private int _blockedMagicCategory = -1;

        public Dictionary<string, int> CaptureMagicCategories() => new(_magicCategories, StringComparer.Ordinal);

        public void RestoreMagicCategories(IReadOnlyDictionary<string, int> categories)
        {
            _magicCategories.Clear();
            if (categories != null)
                foreach (var category in categories)
                    if (!string.IsNullOrEmpty(category.Key) && category.Value is >= 0 and <= 5)
                        _magicCategories[category.Key] = category.Value;
        }

        public BattleHudMenuMemory CaptureMenuMemory() => new(_magicCategories, _abilityRows);

        public void RestoreMenuMemory(BattleHudMenuMemory memory)
        {
            _magicCategories.Clear();
            _itemCategories.Clear();
            _abilityRows.Clear();
            if (memory == null)
                return;
            if (memory.MagicCategories != null)
                foreach (KeyValuePair<string, int> category in memory.MagicCategories)
                    if (!string.IsNullOrEmpty(category.Key) && category.Value is >= 0 and <= 5)
                        _magicCategories[category.Key] = category.Value;
            if (memory.AbilityRows != null)
                foreach (KeyValuePair<BattleHudAbilityMemoryKey, int> row in memory.AbilityRows)
                    if (BattleHudMenuMemory.IsPersistentAbilityMemoryEntry(row.Key, row.Value))
                        _abilityRows[row.Key] = row.Value;
        }

        public void Reset()
        {
            _blockedMagicCategory = -1;
            Page = BattleHudPage.Commands;
            Category = 0;
            Target = null;
            Message = null;
            _action = BattleAction.Attack;
            _ability = 0;
            InvalidateMenuCache();
            ClearInput();
            _menuViewRevision++;
        }

        public void Open(BattleHudPage page)
        {
            if (Controller == null)
                return;
            string target = page == BattleHudPage.Protection ? _session.ProtectionTarget : null;
            SetProtectionDraft(target != null && _session.TryGetHudVitals(target, out var vitals) && vitals.Hp > 0 ? target : null);
            if (page == BattleHudPage.Ai)
                BeginAiDraft();
            else if (Page == BattleHudPage.Ai)
                _aiDraft.Clear();
            Page = page;
            Category = page == BattleHudPage.Magic ? _magicCategories.GetValueOrDefault(Controller) :
                page == BattleHudPage.Items ? _itemCategories.GetValueOrDefault(Controller) : 0;
            Target = null;
            Message = null;
            ResetFocus();
            if (page == BattleHudPage.Ai)
                _focusId = "flag:0";
            if (ProtectionSelection != null)
                _focusId = "protect:" + ProtectionSelection;
            RefreshMagicCategoryGate();
            RestoreAbilityFocus();
            _menuViewRevision++;
        }

        public void SetCategory(int category)
        {
            if (!CategoryEnabled(category))
                return;
            Category = Math.Max(0, category);
            RememberCategory();
            Message = null;
            ResetFocus();
            RestoreAbilityFocus();
            _menuViewRevision++;
        }

        private bool CategoryEnabled(int category) => Page != BattleHudPage.Magic || category != _blockedMagicCategory;

        private bool IsPal3AMagicPage => Page == BattleHudPage.Magic && _session?.Definitions?.Variant == "PAL3A";

        private void RememberCategory()
        {
            if (Controller == null)
                return;
            if (Page == BattleHudPage.Magic && Category is >= 0 and <= 5)
                _magicCategories[Controller] = Category;
            else if (Page == BattleHudPage.Items && Category is >= 0 and <= 2)
                _itemCategories[Controller] = Category;
        }

        private void RememberAbilityRow(string controller, BattleHudPage page, int category, int abilityId)
        {
            if (string.IsNullOrEmpty(controller) || abilityId <= 0)
                return;
            if (page == BattleHudPage.Skills)
            {
                if (category != 0)
                    return;
            }
            else if (page == BattleHudPage.Magic)
            {
                if (category is < 0 or > 5)
                    return;
            }
            else if (page == BattleHudPage.Items)
            {
                if (category is < 0 or > 2)
                    return;
            }
            else
            {
                return;
            }
            _abilityRows[new BattleHudAbilityMemoryKey(controller, page, category)] = abilityId;
        }

        private static bool TryParseAbilityControlId(string id, out int abilityId)
        {
            abilityId = 0;
            if (id == null || id.Length <= 8 || !id.StartsWith("ability:", StringComparison.Ordinal))
                return false;
            int value = 0;
            for (int i = 8; i < id.Length; i++)
            {
                char ch = id[i];
                if (ch is < '0' or > '9')
                    return false;
                if (value > (int.MaxValue - (ch - '0')) / 10)
                    return false;
                value = value * 10 + (ch - '0');
            }
            if (value <= 0)
                return false;
            abilityId = value;
            return true;
        }

        private static bool ContainsAbilityId(IReadOnlyList<BattleHudAbility> abilities, int abilityId)
        {
            for (int i = 0; i < abilities.Count; i++)
                if (abilities[i].Definition.Id == abilityId)
                    return true;
            return false;
        }

        private bool TryFocusAbilityId(int abilityId)
        {
            if (Controller == null || abilityId <= 0 || Page is not (BattleHudPage.Skills or BattleHudPage.Magic or BattleHudPage.Items))
                return false;
            IReadOnlyList<BattleHudAbility> abilities = Abilities();
            for (int i = 0; i < abilities.Count; i++)
            {
                if (abilities[i].Definition.Id == abilityId)
                {
                    _focusId = abilities[i].ControlId;
                    return true;
                }
            }
            return false;
        }

        private void RestoreAbilityFocus()
        {
            if (Controller == null || Page is not (BattleHudPage.Skills or BattleHudPage.Magic or BattleHudPage.Items))
                return;
            if (_abilityRows.TryGetValue(new BattleHudAbilityMemoryKey(Controller, Page, Category), out int abilityId))
                TryFocusAbilityId(abilityId);
        }

        // PAL3A configures tab availability when entering the magic menu
        // (0x4D09AA–0x4D0A5E). Individual spells use the live field when checked.
        private void RefreshMagicCategoryGate()
        {
            _blockedMagicCategory = -1;
            if (IsPal3AMagicPage && _session.FiveSpiritForce == 2 && _session.FiveSpiritElement != 0 &&
                _session.TryGetHudActor(Controller, out BattleHudActorInfo actorInfo) && actorInfo.Side == BattleSide.Ally)
            {
                _blockedMagicCategory = BattleMagicSlots.Group(1 << (_session.FiveSpiritElement - 1));
                if (Category == _blockedMagicCategory)
                    Category = (_blockedMagicCategory + 1) % 5;
            }
            RememberCategory();
        }

        public bool InspectAbilityRow(string id)
        {
            if (!IsPal3AMagicPage || Controller == null || _session.FiveSpiritElement == 0 ||
                id?.StartsWith("ability:", StringComparison.Ordinal) != true || !int.TryParse(id[8..], out int abilityId))
                return false;
            IReadOnlyList<BattleHudAbility> abilities = Abilities();
            for (int i = 0; i < abilities.Count; i++)
                if (abilities[i].Definition.Id == abilityId)
                    return _session.InspectMagicMenuAbility(Controller, abilityId);
            return false;
        }

        public IReadOnlyList<BattleHudAbility> Abilities()
        {
            if (_session?.Definitions == null || Controller == null)
                return Array.Empty<BattleHudAbility>();
            return GetAbilities(_session.CaptureHudStateStamp());
        }

        private IReadOnlyList<BattleHudAbility> GetAbilities(BattleHudStateStamp stamp)
        {
            if (_session?.Definitions == null || Controller == null)
                return Array.Empty<BattleHudAbility>();
            var key = new AbilitiesCacheKey(_session, stamp, Controller, Page, Category);
            if (_abilitiesCacheValid && _abilitiesCacheKey.Equals(key))
                return _abilitiesCache;
            IReadOnlyList<BattleHudAbility> built = BuildAbilities();
            _abilitiesCacheKey = key;
            _abilitiesCache = built;
            _abilitiesCacheValid = true;
            return built;
        }

        // Both the recovery and status tabs draw from type 1. A mixed item can appear on both.
        private static bool MatchesItemCategory(BattleAbilityDefinition ability, int category)
        {
            return category switch
            {
                0 => ability.ItemType == 1 && (ability.Revives || ability.Attributes.Any(effect =>
                    effect.Attribute <= 2 && (effect.Mode == BattleValueMode.RecoverToMax || effect.Value > 0))),
                1 => ability.ItemType == 2 || ability.IsEquipmentThrow,
                2 => ability.ItemType == 1 && ability.States.Any(effect =>
                    effect.State <= BattleState.PoisonResist && effect.State is not (BattleState.Dying or BattleState.Death)),
                _ => false
            };
        }

        private IReadOnlyList<BattleHudAbility> BuildAbilities()
        {
            bool item = Page == BattleHudPage.Items;
            if (item)
            {
                if (!_session.TryGetHudActor(Controller, out _))
                    return Array.Empty<BattleHudAbility>();
                _itemBuffer.Clear();
                _session.CopyHudInventoryEntries(_itemBuffer);
                _seenAbilityIds.Clear();
                IReadOnlyDictionary<int, BattleAbilityDefinition> itemTable = _session.Definitions.Items;
                var itemRows = new List<BattleHudAbility>();
                for (int i = 0; i < _itemBuffer.Count; i++)
                {
                    BattleHudItemEntry entry = _itemBuffer[i];
                    if (entry.Count <= 0 || !_seenAbilityIds.Add(entry.Id) ||
                        !itemTable.TryGetValue(entry.Id, out BattleAbilityDefinition ability) ||
                        !MatchesItemCategory(ability, Category))
                        continue;
                    itemRows.Add(new BattleHudAbility
                    {
                        Definition = ability,
                        ControlId = "ability:" + ability.Id,
                        Denied = _session.CanChooseAction(Controller, BattleAction.Item, ability.Id),
                        Count = entry.Count,
                        Uses = 0,
                        Level = 0
                    });
                }
                // Match the inventory's function order without reordering the bag or the theft pool.
                itemRows.Sort(static (a, b) => a.Definition.Id.CompareTo(b.Definition.Id));
                return itemRows.Count == 0 ? Array.Empty<BattleHudAbility>() : Array.AsReadOnly(itemRows.ToArray());
            }

            if (!_session.TryGetHudActor(Controller, out BattleHudActorInfo actorInfo))
                return Array.Empty<BattleHudAbility>();
            _skillBuffer.Clear();
            _session.CopyHudActorSkills(Controller, _skillBuffer);
            _skillLookup.Clear();
            for (int i = 0; i < _skillBuffer.Count; i++)
            {
                BattleHudSkillEntry skill = _skillBuffer[i];
                if (_skillLookup.TryGetValue(skill.Id, out BattleHudSkillEntry existing))
                {
                    if (!existing.Mastered && skill.Mastered)
                        _skillLookup[skill.Id] = new BattleHudSkillEntry(existing.Id, existing.Level, existing.Uses, true);
                }
                else
                {
                    _skillLookup.Add(skill.Id, skill);
                }
            }

            _seenAbilityIds.Clear();
            IReadOnlyDictionary<int, BattleAbilityDefinition> skillTable = _session.Definitions.Skills;
            var skillRows = new List<BattleHudAbility>();
            if (Page == BattleHudPage.Magic && actorInfo.Side == BattleSide.Ally)
            {
                IReadOnlyList<BattleMagicSlot> slots = _session.CaptureAllyMagicSlots(Controller);
                for (int i = 0; i < slots.Count; i++)
                {
                    BattleMagicSlot slot = slots[i];
                    if (slot.Group != Category)
                        continue;
                    if (!_skillLookup.TryGetValue(slot.SkillId, out BattleHudSkillEntry learned) || !learned.Mastered)
                        continue;
                    if (!_seenAbilityIds.Add(slot.SkillId) || !skillTable.TryGetValue(slot.SkillId, out BattleAbilityDefinition ability) || !IsMagicMenu(ability))
                        continue;
                    skillRows.Add(new BattleHudAbility
                    {
                        Definition = ability,
                        ControlId = "ability:" + ability.Id,
                        Denied = _session.CanChooseAction(Controller, BattleAction.Skill, ability.Id),
                        Count = 0,
                        Uses = learned.Uses,
                        Level = learned.Level
                    });
                }
            }
            else
            {
                for (int i = 0; i < _skillBuffer.Count; i++)
                {
                    BattleHudSkillEntry skill = _skillBuffer[i];
                    if (actorInfo.Side != BattleSide.Enemy && !skill.Mastered)
                        continue;
                    if (!_seenAbilityIds.Add(skill.Id) || !skillTable.TryGetValue(skill.Id, out BattleAbilityDefinition ability))
                        continue;
                    bool match = Page == BattleHudPage.Skills
                        ? !IsMagicMenu(ability)
                        : IsMagicMenu(ability) && (actorInfo.Side == BattleSide.Ally || MagicCategory(ability.ElementMask) == Category);
                    if (!match)
                        continue;
                    BattleHudSkillEntry firstSkill = _skillLookup[skill.Id];
                    skillRows.Add(new BattleHudAbility
                    {
                        Definition = ability,
                        ControlId = "ability:" + ability.Id,
                        Denied = _session.CanChooseAction(Controller, BattleAction.Skill, ability.Id),
                        Count = 0,
                        Uses = firstSkill.Uses,
                        Level = firstSkill.Level
                    });
                }
            }
            return skillRows.Count == 0 ? Array.Empty<BattleHudAbility>() : Array.AsReadOnly(skillRows.ToArray());
        }

        public static bool IsMagicMenu(BattleAbilityDefinition ability) => ability.SkillTypeId is 1 or 2 or 3 ||
            ability.SkillTypeId == -1 && ability.IsMagic;

        public static int MagicCategory(int mask) => Math.Min(5, BattleMagicSlots.Group(mask));

        public string Reason(BattleAction action, int ability = 0)
        {
            if (_session == null || Controller == null)
                return "等待角色就绪";
            return _session.CanChooseAction(Controller, action, ability);
        }

        public bool ChooseAbility(int ability)
        {
            if (Page is not (BattleHudPage.Skills or BattleHudPage.Magic or BattleHudPage.Items))
                return false;
            string controller = Controller;
            BattleHudPage page = Page;
            int category = Category;
            bool inCurrentList = ContainsAbilityId(Abilities(), ability);
            bool chosen = ChooseAction(page == BattleHudPage.Items ? BattleAction.Item : BattleAction.Skill, ability);
            if (chosen && inCurrentList)
                RememberAbilityRow(controller, page, category, ability);
            return chosen;
        }

        public bool ChooseAction(BattleAction action, int ability = 0)
        {
            Message = Reason(action, ability);
            if (Message != null)
                return false;
            _returnPage = Page;
            _action = action;
            _ability = ability;
            Target = null;
            if (action is BattleAction.Defend or BattleAction.Flee or BattleAction.Transform ||
                action == BattleAction.Skill && ability != 0 && ability == _session.MagicSwordAbilityId(Controller))
                return Submit();
            Page = BattleHudPage.Targets;
            FocusDefaultTarget();
            return true;
        }

        private void FocusDefaultTarget()
        {
            ResetFocus();
            Target = _session.GetDefaultTarget(Command);
            _focusId = Target == null ? null : "target:" + Target;
        }

        private static bool ContainsTarget(IReadOnlyList<BattleActorSnapshot> targets, string id)
        {
            for (int i = 0; i < targets.Count; i++)
                if (targets[i].Id == id)
                    return true;
            return false;
        }

        public bool HoverTarget(string target)
        {
            if (Page != BattleHudPage.Targets || !_session.IsTargetCandidate(Command, target))
                return false;
            Target = target;
            _focusId = "target:" + target;
            return true;
        }

        public bool SelectTarget(string target)
        {
            if (!HoverTarget(target))
                return false;
            return Submit();
        }

        public bool Submit()
        {
            if (_session == null || Controller == null || _session.WaitingActor != Controller)
                return false;
            if (Page == BattleHudPage.Targets && Target == null)
                return false;
            BattleTargetRange range = Range;
            BattleCommand command = (_action is BattleAction.Skill or BattleAction.Item) && (range is BattleTargetRange.OwnAll or BattleTargetRange.OpponentAll) ?
                new BattleCommand(Controller, _action, abilityId: _ability) : Command;
            Message = _session.CanSubmit(command);
            if (Message != null)
                return false;
            _session.Submit(command);
            Synchronize(_session);
            return true;
        }

        public bool BeginFormation()
        {
            if (Controller == null || !_session.BeginFormation(Controller))
                return false;
            Synchronize(_session);
            return true;
        }

        public bool CommitFormation() => CloseFormation(cancel: false);

        private bool CloseFormation(bool cancel)
        {
            if (Page != BattleHudPage.Formation || Controller == null || _session.WaitingActor != Controller)
                return false;
            bool ended = _session.EndFormation(Controller, cancel);
            Reset();
            Synchronize(_session);
            return ended;
        }

        public bool MoveFormation(string actor, BattleSlot slot)
        {
            Message = _session?.CanSwapFormation(actor, slot);
            bool moved = Message == null && _session?.SwapFormation(actor, slot) == true;
            if (moved)
            {
                FormationActor = null;
                ResetFocus();
            }
            return moved;
        }

        private void SetProtectionDraft(string target)
        {
            ProtectionSelection = target;
            _protectionDeathTick = _session.LastDeathTick(target);
        }

        private bool ProtectionTargetExpired(string actor, long? deathTick) =>
            actor != null && (!_session.TryGetHudVitals(actor, out var vitals) || vitals.Hp <= 0 ||
                _session.LastDeathTick(actor) != deathTick);

        private bool ResetInvalidProtectionInput()
        {
            if (Page != BattleHudPage.Protection)
                return false;
            if (ProtectionTargetExpired(ProtectionSelection, _protectionDeathTick))
            {
                // The draft itself expired. Restore the current session choice.
                Open(BattleHudPage.Protection);
                return true;
            }
            if (!ProtectionTargetExpired(_protectionPreview.Actor, _protectionPreview.DeathTick))
                return false;

            // Only the hover, first tap or press expired. Keep a different valid draft.
            ResetFocus();
            if (ProtectionSelection != null)
                _focusId = "protect:" + ProtectionSelection;
            _menuViewRevision++;
            return true;
        }

        public bool SetProtection(string target)
        {
            if (Page != BattleHudPage.Protection || Controller == null)
                return false;
            Message = _session.CanSetProtection(Controller, target);
            if (Message != null)
                return false;
            SetProtectionDraft(ProtectionSelection == target ? null : target);
            return true;
        }

        public bool CommitProtection()
        {
            if (Controller == null || Page != BattleHudPage.Protection || _session.WaitingActor != Controller)
                return false;
            // Touch release can arrive before the next repaint synchronizes the HUD.
            if (ResetInvalidProtectionInput())
                return false;
            Message = _session.CanSetProtection(Controller, ProtectionSelection);
            if (Message != null)
                return false;
            if (_session.ProtectionTarget != ProtectionSelection && !_session.SetProtection(Controller, ProtectionSelection))
                return false;
            ProtectionSelection = null;
            Page = BattleHudPage.Commands;
            ResetFocus();
            _menuViewRevision++;
            Synchronize(_session);
            return true;
        }

        public string WheelReason(int skillId) => Controller == null ? "等待角色就绪" : _session.CanSubmitElementWheel(Controller, skillId);

        public bool ChooseWheel(int skillId)
        {
            Message = WheelReason(skillId);
            if (Message != null || !_session.SubmitElementWheel(Controller, skillId))
                return false;
            Synchronize(_session);
            return true;
        }

        public bool RequestAi(bool repeat)
        {
            if (Controller == null || Page == BattleHudPage.Formation)
                return false;
            bool submitted = repeat ? _session.RequestAiRepeat(Controller) : _session.RequestAiNormal(Controller);
            Synchronize(_session);
            return submitted;
        }

        public bool Back()
        {
            if (Page == BattleHudPage.Formation)
                return CloseFormation(cancel: true);
            _aiDraft.Clear();
            ProtectionSelection = null;
            Page = Page == BattleHudPage.Targets ? _returnPage : BattleHudPage.Commands;
            Target = null;
            Message = null;
            ResetFocus();
            RefreshMagicCategoryGate();
            if (Page is BattleHudPage.Magic or BattleHudPage.Skills or BattleHudPage.Items)
            {
                if (!TryFocusAbilityId(_ability))
                    RestoreAbilityFocus();
            }
            _menuViewRevision++;
            return false;
        }
    }
}
