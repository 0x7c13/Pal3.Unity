// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle.Presentation
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public enum BattleHudIntentKind
    {
        Navigate, Confirm, Back, Normal, Repeat, PointerDown, PointerMove, PointerUp, PointerCancel, CyclePrevious, CycleNext, Primary, SelectSword, SelectSpirit
    }

    public enum BattleHudDirection
    {
        Up, Down, Left, Right, UpRight, DownRight, DownLeft, UpLeft, Neutral
    }

    public readonly struct BattleHudIntent
    {
        public BattleHudIntentKind Kind
        {
            get;
        }

        public BattleHudDirection Direction
        {
            get;
        }

        public int PointerId
        {
            get;
        }

        public string ControlId
        {
            get;
        }

        public BattleHudIntent(BattleHudIntentKind kind, string controlId = null, int pointerId = 0, BattleHudDirection direction = BattleHudDirection.Down)
        {
            Kind = kind;
            ControlId = controlId;
            PointerId = pointerId;
            Direction = direction;
        }
    }

    public readonly struct BattleHudFocus
    {
        public string Id
        {
            get;
        }

        public string Label
        {
            get;
        }

        public bool Enabled
        {
            get;
        }

        public int Column
        {
            get;
        }

        public int Row
        {
            get;
        }

        internal string ActorId
        {
            get;
        }

        internal BattleHudFocus(string id, string label, string actorId) : this(id, label)
        {
            ActorId = actorId;
        }

        public BattleHudFocus(string id, string label, bool enabled = true, int column = 0, int row = 0)
        {
            ActorId = null;
            Id = id;
            Label = label;
            Enabled = enabled;
            Column = column;
            Row = row;
        }
    }

    public sealed partial class BattleHudPresenter
    {
        private static readonly string[] MagicCategoryLabels = { "水", "火", "雷", "风", "土", "双系" };
        private static readonly string[] ItemCategoryLabels = { "恢复", "攻击", "状态" };
        private static readonly string[] CategoryControlIds = { "category:0", "category:1", "category:2", "category:3", "category:4", "category:5" };
        private static readonly string[] AiFlagLabels = { "普攻", "仙术", "特技", "物品", "全力／万全", "AI自动" };
        private static readonly string[] AiFlagControlIds = { "flag:0", "flag:1", "flag:2", "flag:3", "flag:4", "flag:5" };
        private static readonly string[] WheelControlIds = { "wheel:264", "wheel:265", "wheel:266", "wheel:267", "wheel:268" };

        private string _focusId;
        private int? _pointerId;
        private string _pressedControl;
        private (string Id, int Generation)? _pressedTarget;
        private bool _allowToolAiEditing = true;

        public bool ConfirmSwordUse
        {
            get; set;
        }

        private bool _allowRepeatControl = true;

        public bool AllowRepeatControl
        {
            get => _allowRepeatControl;
            set
            {
                _allowRepeatControl = value;
                if (!value)
                {
                    if (_pressedControl == "repeat")
                        CancelPointer();
                    if (_focusId == "repeat")
                        _focusId = null;
                }
            }
        }

        private bool PressedTargetReplaced => _pressedTarget is { } target && _session != null &&
            _session.MonsterGeneration(target.Id) != target.Generation;

        // Editor authoring permits selecting any combatant and writing debug AI
        // profiles; live gameplay restricts the AI panel to the acting controller.
        public bool AllowToolAiEditing
        {
            get => _allowToolAiEditing;
            set
            {
                if (_allowToolAiEditing == value)
                {
                    return;
                }

                _allowToolAiEditing = value;
                if (!value)
                {
                    if (AiActor != Controller)
                    {
                        AiActor = Controller;
                    }

                    foreach (string key in _aiDraft.Keys.Where(id => id != Controller).ToArray())
                    {
                        _aiDraft.Remove(key);
                    }

                    if (_focusId?.StartsWith("ai-actor:", StringComparison.Ordinal) == true)
                    {
                        _focusId = Page == BattleHudPage.Ai ? "flag:0" : null;
                    }
                }
            }
        }

        public string FormationActor
        {
            get; private set;
        }

        public string AiActor
        {
            get; private set;
        }

        public string FocusedId => ResolveFocusedId(FocusItems(), out _);

        // World previews use the actor from the same enabled fallback as the control.
        public string FocusedActorId
        {
            get
            {
                ResolveFocusedId(FocusItems(), out string actorId);
                return actorId;
            }
        }

        private string ResolveFocusedId(IReadOnlyList<BattleHudFocus> items, out string actorId)
        {
            actorId = null;
            if (_focusId != null)
            {
                for (int i = 0; i < items.Count; i++)
                    if (string.Equals(items[i].Id, _focusId, StringComparison.Ordinal))
                    {
                        actorId = items[i].ActorId;
                        return _focusId;
                    }
            }
            string first = null;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Enabled)
                {
                    first = items[i].Id;
                    actorId = items[i].ActorId;
                    break;
                }
            }
            if (first?.StartsWith("category:", StringComparison.Ordinal) == true)
                return Category >= 0 && Category < CategoryControlIds.Length ? CategoryControlIds[Category] : "category:" + Category;
            return first;
        }

        public int? CapturedPointerId => _pointerId;

        public string PressedControlId => _pressedControl;

        public string PressedTargetId => _pressedTarget?.Id;

        // The control actually activated by the latest input. A cancelled or
        // stray release never produces activation feedback.
        public string ActivatedControl
        {
            get; private set;
        }

        public (IReadOnlyList<BattleHudFocus> Focus, string FocusedId, IReadOnlyList<BattleHudAbility> Abilities) CaptureMenuView()
        {
            if (_session == null || Controller == null)
                return (Array.Empty<BattleHudFocus>(), null, Array.Empty<BattleHudAbility>());

            BattleHudStateStamp stamp = _session.CaptureHudStateStamp();
            IReadOnlyList<BattleHudFocus> focus = GetFocusItems(stamp);
            IReadOnlyList<BattleHudAbility> abilities = Page is BattleHudPage.Skills or BattleHudPage.Magic or BattleHudPage.Items
                ? GetAbilities(stamp)
                : Array.Empty<BattleHudAbility>();
            return (focus, ResolveFocusedId(focus, out _), abilities);
        }

        public IReadOnlyList<BattleHudFocus> FocusItems()
        {
            if (_session == null || Controller == null)
                return Array.Empty<BattleHudFocus>();
            return GetFocusItems(_session.CaptureHudStateStamp());
        }

        private IReadOnlyList<BattleHudFocus> GetFocusItems(BattleHudStateStamp stamp)
        {
            var key = new FocusCacheKey(_session, stamp, Controller, Page, Category, _blockedMagicCategory,
                FormationActor, _allowToolAiEditing, _allowRepeatControl, _action, _ability);
            if (_focusCacheValid && _focusCacheKey.Equals(key))
                return _focusCache;
            IReadOnlyList<BattleHudFocus> built = BuildFocusItems(stamp);
            _focusCacheKey = key;
            _focusCache = built;
            _focusCacheValid = true;
            return built;
        }

        private IReadOnlyList<BattleHudFocus> BuildFocusItems(BattleHudStateStamp stamp)
        {
            if (Page == BattleHudPage.Commands)
            {
                if (!_session.TryGetHudActor(Controller, out BattleHudActorInfo actor))
                    return Array.Empty<BattleHudFocus>();
                BattleDefinitions definitions = _session.Definitions;
                // Offer the same entries as the lists below. PAL3 FillSkillList
                // (cbrolestate.cpp) skips ally skills that have not been mastered.
                bool hasSkill = false;
                bool hasMagic = false;
                if (definitions != null)
                {
                    _skillBuffer.Clear();
                    _session.CopyHudActorSkills(Controller, _skillBuffer);
                    for (int i = 0; i < _skillBuffer.Count && (!hasSkill || !hasMagic); i++)
                    {
                        BattleHudSkillEntry skill = _skillBuffer[i];
                        if (actor.Side != BattleSide.Enemy && !skill.Mastered)
                            continue;
                        if (!definitions.Skills.TryGetValue(skill.Id, out BattleAbilityDefinition ability))
                            continue;
                        if (IsMagicMenu(ability))
                            hasMagic = true;
                        else
                            hasSkill = true;
                    }
                }
                bool seal = _session.HasActiveState(Controller, BattleState.Seal);
                bool forbidden = _session.HasActiveState(Controller, BattleState.Forbidden);
                var items = new List<BattleHudFocus>(16)
                {
                    new("attack", "击", Reason(BattleAction.Attack) == null, 1, 1),
                    new("skills", "技", hasSkill && _session.FormActionDenial(Controller, BattleAction.Skill) == null, 1, 0),
                    new("magic", "术", hasMagic && !seal && _session.FormActionDenial(Controller, BattleAction.Skill, magic: true) == null, 0, 1),
                    new("items", "物", definitions != null && actor.Side == BattleSide.Ally && !forbidden && _session.FormActionDenial(Controller, BattleAction.Item) == null, 1, 2),
                    new("defend", "防", Reason(BattleAction.Defend) == null, 2, 1),
                    new("formation", "阵", _session.CanBeginFormation(Controller) == null, 0, 2),
                    new("flee", "逃", Reason(BattleAction.Flee) == null, 2, 2),
                    new("ai", "AI", definitions != null && !_session.IsPal3ATransformed(Controller), 0, 0),
                    new("protection", "护", _session.CanSetProtection(Controller, null) == null, 2, 0)
                };
                if (actor.MagicSword is { SkillId: > 0 } sword && sword.Energy > 199.9f)
                    items.Add(new BattleHudFocus("sword", "魔剑技", Reason(BattleAction.Skill, sword.SkillId) == null, 0, 3));
                if (AllowRepeatControl && actor.Side == BattleSide.Ally)
                    items.Add(new BattleHudFocus("repeat", "重复上次", _session.CanRequestAiRepeat(Controller), 2, 3));
                if (definitions?.Variant == "PAL3A" && actor.NativeIndex == 0)
                {
                    if (actor.ActorId == 101)
                        items.Add(new BattleHudFocus("transform", "炎兽变身", Reason(BattleAction.Transform) == null, 6, 0));
                    for (int offset = 0; offset < 5; offset++)
                    {
                        int id = 264 + offset;
                        string label = definitions.Skills.TryGetValue(id, out BattleAbilityDefinition ability) ? ability.Name : "五灵轮" + id;
                        items.Add(new BattleHudFocus(WheelControlIds[offset], label, WheelReason(id) == null,
                            id is 264 or 265 ? 5 : 6, id switch
                            {
                                265 => 0,
                                264 or 266 => 1,
                                267 => 2,
                                _ => 3
                            }));
                    }
                }
                return Array.AsReadOnly(items.ToArray());
            }
            if (Page == BattleHudPage.Sword)
            {
                int skill = _session.MagicSwordAbilityId(Controller);
                return new BattleHudFocus[]
                {
                    new("cast-sword", "施放", skill > 0 && Reason(BattleAction.Skill, skill) == null, 0, 0),
                    new("cancel-sword", "取消", true, 1, 0)
                };
            }
            if (Page is BattleHudPage.Skills or BattleHudPage.Magic or BattleHudPage.Items)
            {
                IReadOnlyList<BattleHudAbility> abilities = GetAbilities(stamp);
                string[] categories = Page == BattleHudPage.Magic ? MagicCategoryLabels :
                    Page == BattleHudPage.Items ? ItemCategoryLabels : Array.Empty<string>();
                var rows = new BattleHudFocus[abilities.Count + categories.Length];
                for (int i = 0; i < abilities.Count; i++)
                {
                    BattleHudAbility row = abilities[i];
                    rows[i] = new BattleHudFocus(row.ControlId, row.Definition.Name, row.Denied == null);
                }
                for (int i = 0; i < categories.Length; i++)
                    rows[abilities.Count + i] = new BattleHudFocus(CategoryControlIds[i], categories[i], CategoryEnabled(i));
                return Array.AsReadOnly(rows);
            }
            if (Page == BattleHudPage.Targets)
                return Array.AsReadOnly(Targets.Select(target => new BattleHudFocus("target:" + target.Id, target.Id)).ToArray());
            if (Page == BattleHudPage.Formation)
            {
                var items = _targetBuffer.Capture(_session).Where(value => value.Side == BattleSide.Ally).Select(value =>
                    new BattleHudFocus("actor:" + value.Id, value.Id, _session.CanSwapFormation(value.Id, value.Slot) == null && FormationActor == null)).ToList();
                items.AddRange(Enum.GetValues(typeof(BattleSlot)).Cast<BattleSlot>().Select(slot =>
                    new BattleHudFocus("slot:" + (int)slot, slot switch
                    {
                        BattleSlot.Water => "水",
                        BattleSlot.Fire => "火",
                        BattleSlot.Wind => "风",
                        BattleSlot.Thunder => "雷",
                        BattleSlot.Earth => "土",
                        _ => "中"
                    }, FormationActor != null && _session.CanSwapFormation(FormationActor, slot) == null)));
                items.Add(new BattleHudFocus("end", "确认阵型"));
                return Array.AsReadOnly(items.ToArray());
            }
            if (Page == BattleHudPage.Protection)
                return Array.AsReadOnly(_targetBuffer.Capture(_session).Where(value => value.Side == BattleSide.Ally && _session.CanSetProtection(Controller, value.Id) == null)
                    .Select(value => new BattleHudFocus("protect:" + value.Id, value.Id, value.Id))
                    .Append(new BattleHudFocus("end", ProtectionConfirmation)).ToArray());
            if (Page == BattleHudPage.Ai)
            {
                var flags = new BattleHudFocus[7];
                for (int bit = 0; bit < 6; bit++)
                    flags[bit] = new BattleHudFocus(AiFlagControlIds[bit], AiFlagLabels[bit]);
                flags[6] = new BattleHudFocus("end", "确认AI");
                if (!AllowToolAiEditing)
                    return Array.AsReadOnly(flags);

                return Array.AsReadOnly(_targetBuffer.Capture(_session).Select(value => new BattleHudFocus("ai-actor:" + value.Id, value.Id + (value.Id == Controller && value.Side == BattleSide.Ally ? "（操作者）" : "（工具／免费）"), value.Id))
                    .Concat(flags).ToArray());
            }
            return Array.Empty<BattleHudFocus>();
        }

        public bool FocusPointerHover(string id)
        {
            if (id != "repeat" && SetFocus(id))
                return true;
            // Blank space and disabled rows both end a tab preview. Do not
            // lose an inspectable disabled row by changing the ability preview.
            if (_focusId?.StartsWith("category:", StringComparison.Ordinal) != true ||
                Category < 0 || Category >= CategoryControlIds.Length || _focusId == CategoryControlIds[Category])
                return false;
            _focusId = CategoryControlIds[Category];
            return true;
        }

        public bool SetFocus(string id) => SetFocus(id, fromPointer: false);

        private bool SetFocus(string id, bool fromPointer)
        {
            if (id == null)
                return false;
            IReadOnlyList<BattleHudFocus> items = FocusItems();
            BattleHudFocus focus = default;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Enabled && string.Equals(items[i].Id, id, StringComparison.Ordinal))
                {
                    focus = items[i];
                    break;
                }
            }
            if (focus.Id == null)
                return false;
            // The portrait is a shortcut on release, never a latent repeat
            // command after a cancelled tap or a drag across the portrait.
            if (fromPointer && id == "repeat")
                return true;
            // While captured, keep the original press even if a drag changes focus.
            if (Page == BattleHudPage.Protection && !_pointerId.HasValue)
            {
                _protectionPreview = (focus.ActorId, _session.LastDeathTick(focus.ActorId));
            }
            _focusId = id;
            if (Page == BattleHudPage.Targets && id.StartsWith("target:", StringComparison.Ordinal))
                HoverTarget(id[7..]);
            return true;
        }

        public bool Handle(BattleHudIntent input)
        {
            ActivatedControl = null;
            if (input.Kind == BattleHudIntentKind.PointerUp && ResetInvalidProtectionInput())
                return false;
            if (PressedTargetReplaced)
            {
                CancelPointer();
            }

            if (input.Kind == BattleHudIntentKind.PointerCancel)
            {
                if (_pointerId != input.PointerId)
                {
                    return false;
                }

                CancelPointer();
                return true;
            }

            if (Controller == null || _session?.WaitingActor != Controller)
            {
                if (input.Kind == BattleHudIntentKind.PointerUp && _pointerId == input.PointerId)
                {
                    CancelPointer();
                }

                return false;
            }
            if (input.Kind == BattleHudIntentKind.PointerDown)
            {
                if (_pointerId.HasValue || !SetFocus(input.ControlId, fromPointer: true))
                    return false;
                _pointerId = input.PointerId;
                _pressedControl = input.ControlId;
                if (Page == BattleHudPage.Targets)
                {
                    string id = input.ControlId[7..];
                    _pressedTarget = (id, _session.MonsterGeneration(id));
                }
                if (Page == BattleHudPage.Formation && input.ControlId.StartsWith("actor:", StringComparison.Ordinal))
                    FormationActor = input.ControlId[6..];
                return true;
            }
            if (input.Kind is BattleHudIntentKind.PointerMove or BattleHudIntentKind.PointerUp)
            {
                if (_pointerId != input.PointerId)
                    return false;
                if (input.ControlId != null)
                    SetFocus(input.ControlId, fromPointer: true);
                if (input.Kind == BattleHudIntentKind.PointerMove)
                    return true;
                string pressed = _pressedControl;
                CancelPointer();
                if (Page == BattleHudPage.Formation && pressed?.StartsWith("actor:", StringComparison.Ordinal) == true)
                    return input.ControlId?.StartsWith("slot:", StringComparison.Ordinal) == true &&
                        int.TryParse(input.ControlId[5..], out int slot) && MoveFormation(pressed[6..], (BattleSlot)slot);
                return pressed == input.ControlId && ExecuteFocus(input.ControlId);
            }
            if (!_pointerId.HasValue)
                return HandleNavigation(input);

            // Resolve navigation without the temporary actor selection made by a formation drag.
            // A rejected button must leave the pending release bound to its original target.
            var gesture = (_pointerId, _pressedControl, _pressedTarget, FormationActor, _focusId);
            input = CaptureCategoryOrigin(input);
            CancelPointer();
            bool accepted = HandleNavigation(input);
            if (!accepted && ActivatedControl == null)
            {
                (_pointerId, _pressedControl, _pressedTarget, FormationActor, _focusId) = gesture;
            }
            return accepted;
        }

        // Keyboard and gamepad cancel the press at different stages. Preserve
        // the focused tab for relative navigation only, never for a direct confirm.
        public BattleHudIntent CaptureCategoryOrigin(BattleHudIntent input)
        {
            if (_pointerId.HasValue && Page is BattleHudPage.Magic or BattleHudPage.Items &&
                _focusId?.StartsWith("category:", StringComparison.Ordinal) == true &&
                (input.ControlId == null || input.ControlId.StartsWith("ability:", StringComparison.Ordinal)) &&
                (input.Kind is BattleHudIntentKind.CycleNext or BattleHudIntentKind.CyclePrevious ||
                    input.Kind == BattleHudIntentKind.Navigate && input.Direction is BattleHudDirection.Left or BattleHudDirection.Right))
                return new BattleHudIntent(input.Kind, _focusId, direction: input.Direction);
            return input;
        }

        private bool HandleNavigation(BattleHudIntent input)
        {
            switch (input.Kind)
            {
                case BattleHudIntentKind.Navigate:
                    return Navigate(input.Direction, input.ControlId);
                case BattleHudIntentKind.Confirm:
                    return ExecuteFocus(input.ControlId ?? FocusedId);
                case BattleHudIntentKind.CyclePrevious:
                    return CycleSection(-1, input.ControlId);
                case BattleHudIntentKind.CycleNext:
                    return CycleSection(1, input.ControlId);
                case BattleHudIntentKind.SelectSpirit:
                    // Inspect uncharged elements too. ExecuteFocus still requires an enabled choice.
                    return Page == BattleHudPage.Commands && _session.HasSpiritWheel &&
                        (input.ControlId == "transform" || Array.IndexOf(WheelControlIds, input.ControlId) >= 0) &&
                        FocusNavigation(input.ControlId);
                case BattleHudIntentKind.SelectSword:
                    return Page == BattleHudPage.Commands && SetFocus("sword");
                case BattleHudIntentKind.Primary:
                    return Page == BattleHudPage.Protection ? SetProtection(null) : Page == BattleHudPage.Commands && SetFocus("attack");
                case BattleHudIntentKind.Back:
                    Back();
                    return true;
                case BattleHudIntentKind.Normal:
                    return RequestAi(false);
                case BattleHudIntentKind.Repeat:
                    return RequestAi(true);
                default:
                    return false;
            }
        }

        private readonly Dictionary<string, (float X, float Y)> _focusLayout = new(StringComparer.Ordinal);

        public void SetFocusLayout(IEnumerable<(string Id, float X, float Y)> positions)
        {
            _focusLayout.Clear();
            // The HUD reuses a list every repaint. Avoid boxing its enumerator.
            if (positions is IReadOnlyList<(string Id, float X, float Y)> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var position = list[i];
                    _focusLayout[position.Id] = (position.X, position.Y);
                }
                return;
            }
            foreach (var position in positions)
                _focusLayout[position.Id] = (position.X, position.Y);
        }

        public static (int X, int Y) DirectionVector(BattleHudDirection direction) => direction switch
        {
            BattleHudDirection.Up => (0, -1),
            BattleHudDirection.Down => (0, 1),
            BattleHudDirection.Left => (-1, 0),
            BattleHudDirection.Right => (1, 0),
            BattleHudDirection.UpRight => (1, -1),
            BattleHudDirection.DownRight => (1, 1),
            BattleHudDirection.DownLeft => (-1, 1),
            BattleHudDirection.UpLeft => (-1, -1),
            _ => (0, 0)
        };

        private bool FocusNavigation(string id)
        {
            // Disabled list entries remain inspectable, but ExecuteFocus still
            // checks their enabled state before any command can be issued.
            if (id == null)
                return false;
            IReadOnlyList<BattleHudFocus> items = FocusItems();
            bool found = false;
            for (int i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Id, id, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }
            if (!found)
                return false;
            _protectionPreview = default;
            _focusId = id;
            if (Page == BattleHudPage.Targets && id.StartsWith("target:", StringComparison.Ordinal))
                HoverTarget(id[7..]);
            else if (Page is BattleHudPage.Skills or BattleHudPage.Magic or BattleHudPage.Items &&
                TryParseAbilityControlId(id, out int abilityId))
                RememberAbilityRow(Controller, Page, Category, abilityId);
            InspectAbilityRow(id);
            return true;
        }

        private bool CycleSection(int step, string navigationOrigin = null)
        {
            if (Page is BattleHudPage.Magic or BattleHudPage.Items)
            {
                int count = Page == BattleHudPage.Magic ? 6 : 3;
                // Relative navigation starts at the focused tab, even before it is opened.
                int origin = Array.IndexOf(CategoryControlIds, navigationOrigin ?? _focusId);
                if (origin < 0 || origin >= count || !CategoryEnabled(origin))
                    origin = Category;
                int next = (origin + count + step) % count;
                if (!CategoryEnabled(next))
                    next = (next + count + step) % count;
                SetCategory(next);
                return true;
            }
            if (Page == BattleHudPage.Ai)
            {
                if (!AllowToolAiEditing)
                {
                    return false;
                }

                var actors = _session.Actors.ToArray();
                int index = Math.Max(0, Array.FindIndex(actors, actor => actor.Id == AiActor));
                AiActor = actors[(index + step + actors.Length) % actors.Length].Id;
                _focusId = "flag:0";
                return true;
            }
            IReadOnlyList<BattleHudFocus> allItems = FocusItems();
            // A preview may itself be disabled. Count from its physical row,
            // then skip unavailable destinations in the requested direction.
            string current = Page == BattleHudPage.Skills && navigationOrigin != null ? navigationOrigin : FocusedId;
            int at = 0;
            for (int i = 0; i < allItems.Count; i++)
            {
                if (string.Equals(allItems[i].Id, current, StringComparison.Ordinal))
                {
                    at = i;
                    break;
                }
            }
            for (int i = 0; i < allItems.Count; i++)
            {
                at = (at + step + allItems.Count) % allItems.Count;
                if (allItems[at].Enabled)
                    return FocusNavigation(allItems[at].Id);
            }
            return false;
        }

        private bool Navigate(BattleHudDirection direction, string navigationOrigin)
        {
            if (direction == BattleHudDirection.Neutral)
                return Page == BattleHudPage.Commands && FocusNavigation("attack");
            var (dx, dy) = DirectionVector(direction);
            if (Page is BattleHudPage.Magic or BattleHudPage.Items && dy == 0)
                return CycleSection(dx, navigationOrigin);
            IReadOnlyList<BattleHudFocus> allItems = FocusItems();
            if (Page == BattleHudPage.Commands)
            {
                for (int i = 0; i < allItems.Count; i++)
                {
                    BattleHudFocus candidate = allItems[i];
                    if (candidate.Column == 1 + dx && candidate.Row == 1 + dy)
                        return candidate.Id != null && FocusNavigation(candidate.Id);
                }
                return false;
            }
            bool allowDisabled = Page is BattleHudPage.Skills or BattleHudPage.Magic or BattleHudPage.Items;
            bool abilityOnly = Page is BattleHudPage.Magic or BattleHudPage.Items;
            bool skipAiActors = Page == BattleHudPage.Ai;
            _navBuffer.Clear();
            for (int i = 0; i < allItems.Count; i++)
            {
                BattleHudFocus item = allItems[i];
                if (!allowDisabled && !item.Enabled)
                    continue;
                if (abilityOnly && !item.Id.StartsWith("ability:", StringComparison.Ordinal))
                    continue;
                if (skipAiActors && item.Id.StartsWith("ai-actor:", StringComparison.Ordinal))
                    continue;
                _navBuffer.Add(item);
            }
            if (_navBuffer.Count == 0)
                return false;
            string current = allowDisabled && navigationOrigin != null ? navigationOrigin : FocusedId;
            int index = -1;
            for (int i = 0; i < _navBuffer.Count; i++)
            {
                if (string.Equals(_navBuffer[i].Id, current, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }
            if (index < 0)
                return FocusNavigation(_navBuffer[dy < 0 || dy == 0 && dx < 0 ? _navBuffer.Count - 1 : 0].Id);
            if (Page is BattleHudPage.Targets or BattleHudPage.Formation or BattleHudPage.Ai &&
                _focusLayout.TryGetValue(_navBuffer[index].Id, out var origin))
            {
                string bestId = null;
                double bestScore = double.PositiveInfinity;
                string originId = _navBuffer[index].Id;
                for (int i = 0; i < _navBuffer.Count; i++)
                {
                    string candidateId = _navBuffer[i].Id;
                    if (string.Equals(candidateId, originId, StringComparison.Ordinal) || !_focusLayout.TryGetValue(candidateId, out var pos))
                        continue;
                    float x = pos.X - origin.X;
                    float y = pos.Y - origin.Y;
                    if (x * dx + y * dy <= .001f)
                        continue;
                    double score = Math.Abs(x * dy - y * dx) * 2 + Math.Sqrt(x * x + y * y);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestId = candidateId;
                    }
                }
                if (bestId != null)
                    return FocusNavigation(bestId);
            }
            int step = dy < 0 || dy == 0 && dx < 0 ? -1 : 1;
            return FocusNavigation(_navBuffer[(index + step + _navBuffer.Count) % _navBuffer.Count].Id);
        }

        private BattleSlot FormationOrigin => _targetBuffer.Capture(_session).First(actor => actor.Id == FormationActor).Slot;

        private bool ExecuteFocus(string id)
        {
            if (!SetFocus(id))
                return false;
            ActivatedControl = id;
            Message = null;
            if (id.StartsWith("category:", StringComparison.Ordinal))
            {
                SetCategory(int.Parse(id[9..]));
                return true;
            }
            if (id.StartsWith("ability:", StringComparison.Ordinal))
                return ChooseAbility(int.Parse(id[8..]));
            if (id.StartsWith("target:", StringComparison.Ordinal))
                return SelectTarget(id[7..]);
            if (id.StartsWith("actor:", StringComparison.Ordinal))
            {
                FormationActor = id[6..];
                _focusId = "slot:" + (int)FormationOrigin;
                return true;
            }
            if (id.StartsWith("slot:", StringComparison.Ordinal))
            {
                var slot = (BattleSlot)int.Parse(id[5..]);
                if (slot != FormationOrigin)
                    return MoveFormation(FormationActor, slot);

                // Tapping the selected portrait again cancels the pick without ending formation.
                string source = "actor:" + FormationActor;
                FormationActor = null;
                ResetFocus();
                _focusId = source;
                return true;
            }
            if (id.StartsWith("protect:", StringComparison.Ordinal))
                return SetProtection(id[8..]);
            if (id.StartsWith("wheel:", StringComparison.Ordinal))
                return ChooseWheel(int.Parse(id[6..]));
            if (id.StartsWith("ai-actor:", StringComparison.Ordinal))
            {
                if (!AllowToolAiEditing)
                {
                    return false;
                }

                AiActor = id[9..];
                _focusId = "flag:0";
                return true;
            }
            if (id.StartsWith("flag:", StringComparison.Ordinal))
            {
                return ToggleAiDraft(int.Parse(id[5..]));
            }
            switch (id)
            {
                case "attack":
                    return ChooseAction(BattleAction.Attack);
                case "skills":
                    Open(BattleHudPage.Skills);
                    return true;
                case "magic":
                    Open(BattleHudPage.Magic);
                    return true;
                case "items":
                    Open(BattleHudPage.Items);
                    return true;
                case "defend":
                    return ChooseAction(BattleAction.Defend);
                case "flee":
                    return ChooseAction(BattleAction.Flee);
                case "formation":
                    return BeginFormation();
                case "ai":
                    AiActor = Controller;
                    Open(BattleHudPage.Ai);
                    return true;
                case "protection":
                    Open(BattleHudPage.Protection);
                    return true;
                case "transform":
                    return ChooseAction(BattleAction.Transform);
                case "end" when Page == BattleHudPage.Ai:
                    return CommitAiDraft();
                case "end" when Page == BattleHudPage.Protection:
                    return CommitProtection();
                case "end" when Page == BattleHudPage.Formation:
                    return CommitFormation();
                case "sword" when ConfirmSwordUse:
                    int skill = _session.MagicSwordAbilityId(Controller);
                    Message = Reason(BattleAction.Skill, skill);
                    if (skill == 0 || Message != null)
                        return false;
                    Open(BattleHudPage.Sword);
                    return true;
                case "cancel-sword":
                    Back();
                    return true;
                case "sword":
                case "cast-sword":
                    return ChooseAction(BattleAction.Skill, _session.MagicSwordAbilityId(Controller));
                case "repeat":
                    return AllowRepeatControl && RequestAi(true);
                default:
                    return false;
            }
        }

        private void ResetFocus()
        {
            _protectionPreview = default;
            _focusId = null;
            CancelPointer();
        }

        private void CancelPointer()
        {
            // PointerDown selects an actor only for this drag.
            if (_pressedControl?.StartsWith("actor:", StringComparison.Ordinal) == true)
            {
                FormationActor = null;
                _focusId = null;
            }
            // A tab changes the active category only on a matching release.
            // Never leave a cancelled press or drag focused on a different tab.
            if (_pointerId.HasValue && _focusId != null && Category >= 0 && Category < CategoryControlIds.Length &&
                (_focusId.StartsWith("category:", StringComparison.Ordinal) ||
                    _pressedControl?.StartsWith("category:", StringComparison.Ordinal) == true))
                _focusId = CategoryControlIds[Category];
            _pointerId = null;
            _pressedControl = null;
            _pressedTarget = null;
        }

        private void ClearInput()
        {
            ResetFocus();
            FormationActor = AiActor = ProtectionSelection = null;
            _aiDraft.Clear();
        }
    }
}
