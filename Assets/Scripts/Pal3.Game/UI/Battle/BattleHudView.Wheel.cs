// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;
    using static Game.UI.Field.FieldHud;

    public sealed partial class BattleHudView
    {
        private static readonly (string Id, string Label, string Action, string TraditionalLabel, string TraditionalAction)[] Compass =
        {
            ("skills", "技", "特技", "技", "特技"), ("protection", "护", "援护", "護", "援護"), ("defend", "防", "防御", "防", "防禦"),
            ("flee", "逃", "逃跑", "逃", "逃跑"), ("items", "物", "物品", "物", "物品"), ("formation", "阵", "阵型", "陣", "陣型"),
            ("magic", "术", "仙术", "術", "仙術"), ("ai", "策", "战斗策略", "策", "戰鬥策略"), ("attack", "击", "普通攻击", "擊", "普通攻擊"),
            ("repeat", "复", "重复上次行动", "複", "重複上次行動")
        };

        private static readonly Color Dim = new(.76f, .78f, .84f, .58f);

        // Clockwise from the top, then attack and repeat, in the 656 x 606 wheel.
        private static readonly Vector2[] Petals =
        {
            new(309, 150), new(424, 219), new(487, 333), new(424, 448),
            new(309, 514), new(197, 449), new(136, 333), new(194, 219), new(310, 333), new(120, 546)
        };

        private int _petalStart = -1;

        private Rect _repeatKeyBounds;
        private bool _hoveringDisabledPetal;

        private string PreviewPetal(Vector2 point)
        {
            string petal = PetalHit(point);
            _hoveringDisabledPetal = petal != null && !IsRenderFocusEnabled(petal);
            return petal;
        }

        // The focus rectangles overlap at the corners. Resolve the nearest petal
        // before checking availability so disabled petals cannot redirect a tap.
        private string PetalHit(Vector2 point, float padding = 0)
        {
            if (_repeatKeyBounds.Contains(point))
                return "repeat";
            string hit = null;
            float best = 1;
            for (int i = 0; i < Petals.Length; i++)
            {
                var control = _hitControls[_petalStart + i];
                Vector2 delta = point - control.Rect.center;
                if (i is 0 or 4)
                    delta.y *= .8f;
                // Repeat commits immediately. Extra touch padding would overlap the sword gauge.
                float radius = control.Rect.width * .5f + (control.Id == "repeat" ? 0 : padding);
                float distance = delta.sqrMagnitude / (radius * radius);
                if (distance <= best)
                {
                    best = distance;
                    hit = control.Id;
                }
            }
            return hit;
        }

        private void ShowCommands()
        {
            float scale = _interaction.Touch ? .396f : _viewport.CanvasSize.x < 900 ? .342f : .37f;
            float t = Entrance;
            float pulse = Mathf.Sin(Time.unscaledTime * 4);
            Vector2 origin = new(_viewport.BottomControls.x + 12, _viewport.CanvasSize.y - 131 - 606 * scale);
            Vector2 center = origin + Petals[8] * scale;
            // Grow the assembled wheel around the attack command without reflowing the glyphs.
            float growth = .8f + t * .2f;
            Rect wheel = new(origin, new Vector2(656, 606) * scale);
            _sheet.BeginZoom(wheel, center, growth);
            var shadow = wheel;
            shadow.position += new Vector2(2, 6);
            _sheet.Lotus(new Rect(center.x - wheel.width * .61f, center.y - wheel.height * .55f,
                wheel.width * 1.22f, wheel.height * 1.22f), 1848, 222, 192, 192, new Color(0, 0, 0, .64f));
            _sheet.Lotus(shadow, 0, 0, 656, 606, new Color(0, 0, 0, .24f));
            _sheet.Lotus(wheel, 0, 0, 656, 606);
            float hitScale = _interaction.Touch ? .417f : scale; // Keep the original touch radius.
            string repeatKey = RepeatButtonLabel;
            _repeatKeyBounds = default;
            _petalStart = _hitControls.Count;
            for (int i = 0; i < Petals.Length; i++)
            {
                Vector2 hit = center + (Petals[i] - Petals[8]) * (scale * growth);
                float radius = Compass[i].Id switch
                {
                    "attack" => 98,
                    "repeat" => 76, // Include the lower tip of the leaf.
                    _ => 67
                };
                _hitControls.Add((Compass[i].Id, Circle(hit, hitScale * growth * radius)));
                if (Compass[i].Id == "repeat" && repeatKey != null)
                {
                    Vector2 badge = hit + new Vector2(56, 44) * (scale * growth);
                    _repeatKeyBounds = new Rect(badge.x - 10, badge.y - 8, 20, 16);
                }
            }
            string hovered = PreviewPetal(_pointer);
            // An opening wheel can move under a stationary mouse. Only actual input moves focus.
            if (!_hoveringDisabledPetal && hovered != "repeat" && hovered != _renderFocusedId)
                hovered = null;
            string hint = null;
            // Hovering Repeat previews a click shortcut. Keep the command that Confirm will execute lit.
            string selected = _hoveringDisabledPetal ? hovered : _renderFocusedId;
            int highlighted = -1;
            for (int i = 0; i < Compass.Length; i++)
            {
                if (Compass[i].Id == selected)
                    highlighted = i;
                else
                    DrawPetal(i, false);
            }
            // Keep the enlarged rim above adjacent buttons without changing hit order.
            if (highlighted >= 0)
                DrawPetal(highlighted, true);

            void DrawPetal(int i, bool selectedPetal)
            {
                var command = Compass[i];
                string id = command.Id;
                string label = T(command.Label, command.TraditionalLabel);
                string action = T(command.Action, command.TraditionalAction);
                bool primary = i == 8;
                bool cardinal = i is 0 or 2 or 4 or 6;
                Vector2 position = origin + Petals[i] * scale;
                bool enabled = IsRenderFocusEnabled(id);
                bool hover = hovered == id;
                bool focus = selectedPetal && (enabled || _navigationInput);
                if (id == "repeat")
                {
                    if (hover && !focus)
                        hint = enabled ? T("点击重复上次行动", "點擊重複上次行動") : T("暂无可重复的行动", "暫無可重複的行動");
                    else if (focus)
                        hint = action;
                    DrawRepeat(position, label, scale, enabled, focus, hover);
                    return;
                }
                if (hover || _navigationInput && focus && !primary)
                    hint = enabled ? action : action + T(" · 暂不可用", " · 暫不可用");
                float zoom = _presenter.PressedControlId == id ? .92f : focus ? 1.045f : 1;
                float unit = scale * zoom;
                if (focus && enabled)
                {
                    _sheet.Lotus(Circle(position, unit * (primary ? 151 : 111)), 1848, 222, 192, 192,
                        new Color(1, .67f, .2f, .48f + .18f * pulse));
                }
                int column = i switch
                {
                    0 => 0, // Top bud
                    4 => 1, // Bottom bud
                    8 => 4, // Attack
                    _ => cardinal ? 2 : 3
                };
                // Dim the enamel without letting the wheel rim show through.
                Color enamel = enabled ? Color.white : new Color(.67f, .70f, .76f);
                _sheet.Petal(Circle(position, 112 * unit), column, focus, enamel);
                Color ink = cardinal ? new Color(Ink.r, Ink.g, Ink.b) : Color.white;
                if (!enabled)
                    ink = cardinal && !focus ? Ink : Dim;
                else if (focus)
                    ink = new Color32(255, 239, 183, 255);
                _sheet.Text(Circle(position, (primary ? 98 : 63) * unit), label, (primary ? 88 : 59) * unit, ink);
            }
            _sheet.EndLayer();
            if (repeatKey != null)
                CommandKey(_repeatKeyBounds, repeatKey);
            _menuBounds = Rect.MinMaxRect(wheel.x, wheel.y - 30, wheel.xMax, wheel.yMax);
            if (IsRenderFocusEnabled("sword"))
            {
                // The gauge and the command both open the existing sword confirmation page.
                Vector2 sword = origin + new Vector2(715, 458) * scale;
                Rect button = Circle(sword, 30);
                _hitControls.Add(("sword", button));
                _menuBounds.xMax = button.xMax;
                bool focus = selected == "sword";
                if (focus && hint == null && _battle.Definitions.Skills.TryGetValue(_battle.MagicSwordAbilityId(_presenter.Controller), out var skill))
                    hint = skill.Name;
                float radius = _presenter.PressedControlId == "sword" ? 25 : focus ? 30 : 28;
                _sheet.SwordCommand(Circle(sword, radius), focus);
                _sheet.Text(button, "魔", 21, focus ? Gold : Paper);
                if (LeftTriggerLabel is { } trigger)
                    CommandKey(new Rect(sword.x + 9, sword.y + 8, 24, 20), trigger);
            }
            if (hint == null && _renderFocusedId != "attack" && AttackButtonLabel is { } key && IsRenderFocusEnabled("attack"))
                hint = key + T("  回到「击」", "  回到「擊」");
            if (hint != null)
            {
                float width = Mathf.Clamp(hint.Length * 15 + 38, 94, 188);
                Rect caption = new(center.x - width / 2, origin.y - 30, width, 29);
                _sheet.Fill(caption, Ink, Line, 15);
                _sheet.Text(caption, hint, 15, Gold);
            }
        }

        private void DrawRepeat(Vector2 center, string label, float scale, bool enabled, bool focus, bool hover)
        {
            // Hover lifts the leaf. Reserve the gold glow for the command bound to Confirm.
            bool raised = focus || hover && enabled;
            float zoom = _presenter.PressedControlId == "repeat" ? .92f : raised ? 1.045f : 1;
            if (focus && enabled)
                _sheet.Lotus(Circle(center, 110 * scale), 1848, 222, 192, 192, new Color(1, .67f, .2f, .58f));
            _sheet.RepeatPetal(Circle(center, 146 * scale), Circle(center, 146 * scale * zoom),
                enabled ? Color.white : new Color(.67f, .70f, .76f));
            Color ink = enabled ? new Color(Ink.r, Ink.g, Ink.b) : Ink;
            if (focus && enabled)
                ink = new Color32(124, 56, 13, 255);
            _sheet.Text(Circle(center, 63 * scale), label, 64 * scale * zoom, ink);
        }

        private void CommandKey(Rect badge, string label)
        {
            _sheet.Fill(badge, Ink, Accent, 4);
            _sheet.Text(badge, label, 11, Paper);
        }

        private bool ShowTargetBack => (_touchPointer || _interaction.Touch) && TouchCanConfirmAllies;

        private Rect TargetBackBounds => new(_viewport.BottomControls.x + 18, _viewport.CanvasSize.y - 184, 84, 52);

        private void ShowTargetHint(IReadOnlyList<BattleActorSnapshot> actors)
        {
            var target = FindActor(actors, _presenter.Target);
            if (target == null)
                return;
            var command = _presenter.Command;
            var definitions = command.Action == BattleAction.Item ? _battle.Definitions.Items : _battle.Definitions.Skills;
            definitions.TryGetValue(command.AbilityId, out var ability);
            var r = new Rect(_viewport.BottomControls.x + 18, _viewport.CanvasSize.y - 184, 368, 52);
            if (ShowTargetBack)
            {
                var back = TargetBackBounds;
                _sheet.Fill(back, Ink, Line, 8);
                _sheet.Text(back, "‹ 返回", 17, Gold);
                r.x = back.xMax + 10;
            }
            _sheet.Backdrop(r, .24f, rightOnly: true);
            _sheet.Gradient(new Rect(r.x, r.yMax - 1, r.width, 1), Gold, Color.clear);
            if (ability != null)
                AbilityIcon(Circle(new Vector2(r.x + 23, r.center.y), 21), ability, Color.white);
            else
                _sheet.Spell(Circle(new Vector2(r.x + 23, r.center.y), 13), 48, Accent);
            var label = ability?.Name ?? "普攻";
            float width = Mathf.Min(130, label.Length * 17 + 8);
            _sheet.Text(new Rect(r.x + 48, r.y, width, r.height), label, 17, Paper, TextAnchor.MiddleLeft);
            _sheet.Text(new Rect(r.x + 48 + width, r.y, 28, r.height), "›", 22, Gold);
            _sheet.Text(new Rect(r.x + 83 + width, r.y, 158, r.height), SelectingAll ? Scope(_presenter.Range) : ActorName(target),
                18, Gold, TextAnchor.MiddleLeft);
        }

        private static readonly string[] SpiritControls = { "wheel:264", "wheel:265", "wheel:266", "wheel:267", "wheel:268" };
        private static readonly string[] SpiritNames = { "水", "火", "雷", "风", "土" };

        private string _fanSelection;

        private bool FanExpanded => _fanSelection != null || _navigationInput &&
            (_renderFocusedId == "transform" || System.Array.IndexOf(SpiritControls, _renderFocusedId) >= 0);

        // In shortcut mode L/R follow the visible blades, wrapping through the center seal.
        private BattleHudIntent StepSpirit(int step)
        {
            int index = System.Array.IndexOf(SpiritControls, _presenter.FocusedId);
            int count = SpiritControls.Length + 1;
            int next = (index + step + count) % count;
            return new BattleHudIntent(BattleHudIntentKind.SelectSpirit,
                next == SpiritControls.Length ? "transform" : SpiritControls[next]);
        }

        private SpiritFan _fan;

        // Keep the pivot and the angular touch sectors fixed throughout the unfolding motion.
        private Vector2 FanPivot => new(_viewport.CanvasSize.x - SpiritFan.Inset, SpiritFan.Inset);

        internal Vector2 SpiritTarget(int element) =>
            _viewport.ToViewport(FanPivot + _fan.GemOffset(SpiritIndex(element)));

        internal static int SpiritIndex(int index) => index switch
        {
            2 => 3,
            3 => 2,
            _ => index
        };

        private string FanHit(Vector2 point)
        {
            Vector2 offset = point - FanPivot;
            if (offset.sqrMagnitude <= SpiritFan.SealRadius * SpiritFan.SealRadius)
                return "transform";

            float radius = SpiritFan.Reach * (FanExpanded ? 1 : SpiritFan.Compact);
            int index = Mathf.FloorToInt((Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg - SpiritFan.FirstAngle) / SpiritFan.Step + .5f);
            return index >= 0 && index < SpiritControls.Length && offset.sqrMagnitude <= radius * radius
                ? SpiritControls[index] : null;
        }

        private (string Element, int Charge, bool Traditional) _spiritHintKey;
        private string _spiritHint;

        private string SpiritHint(string element, int charge)
        {
            var key = (element, charge, Traditional);
            if (_spiritHintKey != key)
            {
                _spiritHintKey = key;
                _spiritHint = $"{(element == "风" ? T("风", "風") : element)}{T("灵气", "靈氣")}  {charge}/9";
            }
            return _spiritHint;
        }

        private void FanHint(Rect rect, string text)
        {
            float progress = _fan.HintProgress;
            rect.y += 3 * (1 - progress);
            _sheet.BeginZoom(rect, rect.center, 1, progress);
            _sheet.Art(rect, _fan.Atlas, Color.white, SpiritFan.Region(644, 852, 376, 72));
            Rect star = SpiritFan.Region(256, 416, 64, 64);
            _sheet.Art(Circle(rect.center - Vector2.right * 58, 4.25f), _fan.Atlas, _fan.HintColor, star);
            _sheet.Art(Circle(rect.center + Vector2.right * 58, 4.25f), _fan.Atlas, _fan.HintColor, star);
            _sheet.Text(rect, text, 15, new Color32(255, 240, 206, 255));
            _sheet.EndLayer();
        }

        private void ShowSpiritWheel()
        {
            if (!_layout.IsPal3A)
                return;
            bool open = ElementWheelVisible(_battle, _presenter);
            if (!open || _navigationInput)
                _fanSelection = null;
            Vector2 pivot = FanPivot;
            if (_battle.HasSpiritWheel)
            {
                // A dedicated section keeps the fan alive when enemy health labels change.
                _sheet.NextSection();
                _fan = _sheet.Fan(pivot);
                string hover = open ? FanHit(_pointer) : null;
                bool expanded = open && FanExpanded;
                string choice = expanded ? hover ?? _fanSelection ?? _renderFocusedId : null;
                int selected = choice == "transform" ? 5 : System.Array.IndexOf(SpiritControls, choice);
                _fan.Advance(_battle, selected, !open || IsRenderFocusEnabled("transform"));

                if (open)
                {
                    for (int i = 0; i < SpiritControls.Length; i++)
                        _hitControls.Add((SpiritControls[i], Circle(pivot + _fan.GemOffset(i), 17)));
                    _hitControls.Add(("transform", Circle(pivot, SpiritFan.SealRadius)));

                    string hint = selected switch
                    {
                        5 => T("炎兽变身", "炎獸變身"),
                        >= 0 => SpiritHint(SpiritNames[selected], _battle.SpiritCharge(SpiritIndex(selected))),
                        _ => hover != null ? T("展开五灵轮", "展開五靈輪") : null
                    };
                    if (hint != null)
                    {
                        Rect caption = new(pivot.x - 25, pivot.y + 39, 166, 32);
                        FanHint(caption, hint);
                    }
                    if (LeftTriggerLabel is { } trigger)
                    {
                        if (_spiritShortcut)
                        {
                            CommandKey(new Rect(pivot.x - 16, pivot.y + 45, 27, 20), HintPad?.leftShoulder.shortDisplayName ?? "LB");
                            CommandKey(new Rect(pivot.x + 105, pivot.y + 45, 27, 20), HintPad?.rightShoulder.shortDisplayName ?? "RB");
                        }
                        else
                            CommandKey(new Rect(pivot.x - 28, pivot.y + 13, 26, 20), trigger);
                    }
                }
            }
            if (SceneFieldSprite() is string sprite)
                Icon(sprite, new Rect(_viewport.CanvasSize.x - 56, pivot.y + 73, 45, 60), Color.white);
        }
    }
}
