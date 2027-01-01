// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using Engine.Services;
    using Game.GameSystems.Special;
    using Game.UI;
    using UnityEngine;
    using static Game.UI.Field.FieldHud;

    public sealed partial class BattleHudView
    {
        private static readonly Color Jade = new Color32(133, 228, 200, 255);
        private static readonly Color Sky = new Color32(168, 198, 255, 255);
        private static readonly Color Danger = new Color32(255, 156, 141, 255);

        internal Rect? SwordBar
        {
            get; private set;
        }

        private readonly Rect[] _partyTargets = new Rect[5];

        private Rect PartyCard(int i, int count)
        {
            Rect area = _viewport.BottomControls;
            float stride = Mathf.Min(250, (area.width - 24) / count);
            return new Rect(area.center.x + (i - count * .5f) * stride + 4, area.yMax - 94, stride - 8, 87);
        }

        private readonly Dictionary<int, string> _verticalNames = new();

        private void ShowParty(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> selected)
        {
            var canvas = _viewport.CanvasSize;
            var area = _viewport.BottomControls;
            float width = Mathf.Min(canvas.x, canvas.y * 2);
            _sheet.Backdrop(new Rect((canvas.x - width) / 2, canvas.y - 160, width, 160),
                sideFade: width < canvas.x ? .1f : 0, topFade: 94);
            int count = _battle.HudAllyCount;
            int index = 0;
            BattleActorSnapshot swordsman = null;
            float reserve = _layout.IsPal3A ? 0 : 39;
            float stride = Mathf.Min(246, (area.width - 16 - reserve) / Mathf.Max(count, 1));
            float x = area.center.x - (stride * count + reserve) * .5f;
            float scale = Mathf.Min(1, stride / 240);
            float bottom = canvas.y - 16;
            for (int i = 0; i < actors.Count; i++)
            {
                var actor = actors[i];
                if (actor.Side != BattleSide.Ally)
                    continue;
                // State badges vary in count. Keep the next actor's animated bars in stable slots.
                if (index > 0)
                    _sheet.NextSection();
                bool active = _presenter.Controller == actor.Id;
                bool target = _presenter.Page == BattleHudPage.Targets && ContainsActorId(selected, actor.Id);
                if (!_layout.IsPal3A && actor.NativeIndex == 0 && _battle.Definitions.Actors[actor.Id].Identity == 0)
                {
                    swordsman = actor;
                    SwordBar = new Rect(x + 4, canvas.y - 117, 34, 110);
                    x += reserve;
                }
                float height = 104 * scale;
                Rect portrait = new(x + 20 * scale, bottom - height, 88 * scale, height);
                // Keep the whole card clickable as the portrait floats and attribute arrows come and go.
                _partyTargets[index] = Rect.MinMaxRect(x, portrait.y - (active ? 4 : 0), x + stride - 3, canvas.y - 4);
                float pulse = .86f + .14f * Mathf.Sin(Time.unscaledTime * 3);
                Color light = _layout.IsPal3A ? new Color(.98f, .2f, .45f) : new Color(.12f, .55f, 1);
                _sheet.Lotus(Circle(portrait.center, height * .62f), 1848, 222, 192, 192,
                    target ? Jade : active ? light * new Color(1, 1, 1, .66f * pulse) : Color.clear);
                _sheet.Stars(new Rect(x + 10 * scale, portrait.y - 6 * scale, 94 * scale, height),
                    active ? Gold : Color.clear, Time.unscaledTime);
                if (active)
                    portrait.y -= 3 + Mathf.Sin(Time.unscaledTime * 3);
                _sheet.Face(portrait, Portrait(actor), tint: BattleHudLayout.FaceTint(actor));
                Rect plate = new(x, bottom - 91 * scale, 34 * scale, 85 * scale);
                _sheet.Nameplate(plate, active || target);
                if (!_verticalNames.TryGetValue(actor.ActorId, out string name))
                {
                    name = string.Join("\n", ActorName(actor).ToCharArray());
                    _verticalNames.Add(actor.ActorId, name);
                }
                _sheet.Text(plate, name, (name.Length > 3 ? 16 : 19) * scale, target ? Gold : Color.white);
                _sheet.Lotus(new Rect(x, bottom - 19 * scale, 108 * scale, 28 * scale), 1040, active || target ? 330 : 222, 570, 96);
                float left = portrait.xMax - 10 * scale;
                float digitsStart = left + 26 * scale;
                float cardRight = x + stride - 10;
                float right = Mathf.Lerp(digitsStart, cardRight, .8f);
                Gauge(0, "精", actor.Hp, actor.MaxHp, HealthColor);
                Gauge(1, T("气", "氣"), actor.Sp, actor.MaxSp, SpiritColor);
                Gauge(2, "神", actor.Mp, actor.MaxMp, ManaColor);

                void Gauge(int slot, string label, int value, int max, Color color)
                {
                    float fill = Mathf.Clamp01(value / (float)Mathf.Max(1, max));
                    float y = bottom - (75 - slot * 25) * scale;
                    Rect seal = Circle(new Vector2(left + 12 * scale, y), 12 * scale);
                    // Draw from behind the seal. The extra height includes the dry bristles and ink flecks.
                    float brushHeight = (slot == 0 ? 15 : 12.5f) * scale;
                    var track = new Rect(seal.center.x, y + 6 * scale - brushHeight * .5f, right - seal.center.x, brushHeight);
                    bool critical = slot == 0 && value > 0 && value * 4 <= max;
                    _sheet.Gauge(track, actor.Id, slot, color, fill, critical);
                    _sheet.Lotus(seal, 914, 224, 112, 112);
                    _sheet.Text(seal, label, Mathf.Max(10, 13.8f * scale), Color.white);
                    Color tint = critical ? Danger : Color.Lerp(color, Color.white, .52f);
                    float digitHeight = (slot == 0 ? 18 : 16.5f) * scale;
                    _sheet.Vital(new Rect(digitsStart, y + 2 * scale - digitHeight, right - digitsStart, digitHeight), value, tint);
                }

                ShowPartyStatuses(actor, index, left, right, cardRight, bottom, scale);
                x += stride;
                index++;
            }
            // Keep optional sword effects after all retained resource bars.
            if (swordsman != null && SwordBar is { } bar)
                ShowSword(swordsman, bar);
        }

        private readonly List<BattleState> _partyLabels = new();
        private readonly List<BattleState> _partyArrows = new();

        private void ShowPartyStatuses(BattleActorSnapshot actor, int index, float left, float gaugeRight,
            float cardRight, float bottom, float scale)
        {
            _partyLabels.Clear();
            _partyArrows.Clear();
            int cells = 0;
            for (int i = 0; i < actor.States.Count; i++)
            {
                var status = actor.States[i];
                if (!BattleHudLayout.IsVisibleStatus(status) || BattleHudLayout.StatusRect(status.State) == null)
                    continue;
                if (status.State >= BattleState.AttackIncrease && status.State <= BattleState.SpeedDecrease)
                    _partyArrows.Add(status.State);
                else
                {
                    _partyLabels.Add(status.State);
                    cells += BattleSheet.StatusCells(status.State);
                }
            }

            if (_partyLabels.Count == 0 && _partyArrows.Count == 0)
                return;

            // Reserve room for all four attributes below 神 so adding a buff never shrinks the others.
            const float labelSize = 20;
            const float labelGap = 3;
            const float arrowGap = 2;
            float arrowLeft = left + 12 * scale;
            float arrowSize = Mathf.Min(12 + 12 * scale, (cardRight - arrowLeft - 3 * arrowGap) / 4);
            float labelWidth = cells * labelSize + (_partyLabels.Count - 1) * labelGap;
            float arrowWidth = _partyArrows.Count * (arrowSize + arrowGap) - arrowGap;
            float right = Mathf.Clamp(left + Mathf.Max(labelWidth, arrowWidth), gaugeRight, cardRight);
            float center = (left + right) * .5f;
            if (_partyLabels.Count > 0)
            {
                float top = bottom - 93 * scale - labelSize;
                DrawRow(_partyLabels, center + labelWidth * .5f, top, labelSize, labelGap);
                _partyTargets[index].yMin = Mathf.Min(_partyTargets[index].yMin, top);
            }
            if (_partyArrows.Count > 0)
            {
                float end = Mathf.Max(center + arrowWidth * .5f, arrowLeft + arrowWidth);
                DrawRow(_partyArrows, end, _partyTargets[index].yMax - arrowSize, arrowSize, arrowGap);
            }

            void DrawRow(List<BattleState> states, float x, float y, float size, float gap)
            {
                foreach (BattleState state in states)
                {
                    float width = size * BattleSheet.StatusCells(state);
                    x -= width;
                    _sheet.Status(new Rect(x, y, width, size), state, Traditional);
                    x -= gap;
                }
            }
        }

#if PAL3
        private RenderTexture _swordIcon;

        private void DrawSword(Rect bar, float fraction, bool focused, bool pressed)
        {
            if (_swordIcon == null)
            {
                _swordIcon = new RenderTexture(128, 512, 0, RenderTextureFormat.ARGB32)
                {
                    name = "Magic sword gauge",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = true
                };
            }
            if (!_swordIcon.IsCreated())
            {
                var previous = RenderTexture.active;
                int faces = ServiceLocator.GetExisting<CraftingManager>()?.PurifiedSwordFaces ?? 0;
                try
                {
                    MagicSwordArt.RenderIcon(_data.Resources, _swordIcon, faces);
                }
                catch (System.Exception error)
                {
                    // Incomplete data packs can still use the original combat gauge.
                    Debug.LogWarning($"Cannot render the magic sword: {error.Message}");
                    Texture2D barTexture = SpriteTexture("state/swordbar");
                    var uv = BattleHudCanvas.SpriteUv(barTexture, new Vector2(30, 86));
                    Graphics.Blit(barTexture, _swordIcon, uv.size, uv.position);
                }
                finally
                {
                    RenderTexture.active = previous;
                }
            }

            _sheet.Art(bar, _swordIcon, new Color(.49f, .47f, .63f, .86f));
            if (fraction <= 0)
                return;

            // Measure charge on the blade, leaving the grip below the guard lit.
            float guard = bar.y + bar.height * BattleSheet.SwordGuard;
            float level = Mathf.Lerp(guard, bar.y, fraction);
            Rect lit = Rect.MinMaxRect(bar.x, level, bar.xMax, bar.yMax);
            _sheet.Art(lit, _swordIcon, Color.white, new Rect(0, 0, 1, lit.height / bar.height));
            Color core = pressed ? new Color(.94f, .8f, 1) : focused ? new Color(.56f, .78f, 1) : new Color(.55f, .37f, 1);
            float width = bar.width * .45f;
            _sheet.SwordCharge(new Rect(bar.center.x - width / 2, level, width, guard - level), bar.y, core);
        }
#endif

        private void ShowSword(BattleActorSnapshot actor, Rect bar)
        {
#if PAL3
            float fraction = Mathf.Clamp01((actor.MagicSword?.Energy ?? 0) / BattleMagicSwordRules.MaximumEnergy);
            bool current = actor.Id == _presenter.Controller;
            bool enabled = current && _presenter.Page == BattleHudPage.Commands && IsRenderFocusEnabled("sword");
            bool pressed = enabled && _presenter.PressedControlId == "sword";
            bool focused = enabled && _renderFocusedId == "sword";
            bool selected = current && _presenter.Page == BattleHudPage.Sword;
            // Keep the original touch target and anchor the shorter sword at its pommel.
            Rect hit = new(bar.center.x - 23, bar.y - 6, 46, bar.height + 12);
            bar.yMin += 10;
            Vector2 key = new(bar.center.x + 9, bar.y + 5);
            if (enabled)
            {
                _hitControls.Add(("sword", hit));
                if (pressed)
                {
                    Vector2 center = bar.center;
                    bar.size *= .9f;
                    bar.center = center + Vector2.up * 4;
                }
                float pulse = .78f + .22f * Mathf.Sin(Time.unscaledTime * 3.7f);
                Rect aura = new(bar.center.x - 33, bar.y - 22, 66, bar.height + 44);
                _sheet.Lotus(aura, 1848, 222, 192, 192, pressed ? new Color(.59f, .18f, 1, .98f) :
                    new Color(.66f, .4f, 1, .64f * pulse));
                if (pressed)
                {
                    // Wisps climb behind the blade on alternating sides.
                    for (int i = 0; i < 2; i++)
                    {
                        float phase = Time.unscaledTime * 5 + i * Mathf.PI;
                        float x = bar.center.x + (i == 0 ? -1 : 1) * (10 + 4 * Mathf.Cos(phase));
                        float y = bar.center.y + 16 * Mathf.Sin(phase);
                        _sheet.Lotus(new Rect(x - 14, y - 43, 28, 86), 1848, 222, 192, 192, new Color(.79f, .36f, 1, .8f));
                    }
                }
            }
            DrawSword(bar, fraction, focused || selected, pressed);
            if (enabled)
            {
                _sheet.SwordGlow(bar, focused && !pressed);
                if (LeftTriggerLabel is { } trigger)
                    CommandKey(new Rect(key, new Vector2(23, 17)), trigger);
            }
#endif
        }

        private const float TimelineRadius = 15;
        private const float TimelineSpacing = 34;
        private readonly List<(BattleActorSnapshot Actor, float Pin, float Center, bool Lit)> _timeline = new();

        private string _readyActor;
        private float _readyAt;
        private Vector2 _readyPin;

        private float ShowTimeline(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> selected)
        {
            float end = _viewport.CanvasSize.x - (_layout.IsPal3A && _battle.HasSpiritWheel ? SpiritFan.Inset + 49 : 40);
            // Leave room for the widest command panel even before it opens. On narrow
            // screens the spirit wheel takes part of the remaining space on the right.
            float left = Mathf.Max(end - 342, PanelBounds(AbilityPanelWidth, 0).xMax);
            Rect rail = new(left, 43, end + 32 - left, 34);
            _sheet.Lotus(new Rect(left - 160, rail.y - 170, rail.width + 320, 284), 1848, 222, 192, 192, Ink);
            _sheet.Lotus(rail, 672, 482, 1096, 100);
            if (_readyActor != _presenter.Controller)
            {
                _readyActor = _presenter.Controller;
                _readyAt = Time.unscaledTime;
            }
            DrawTimelineRow(actors, selected, BattleSide.Ally, rail);
            DrawTimelineRow(actors, selected, BattleSide.Enemy, rail);
            float age = (Time.unscaledTime - _readyAt) / .72f;
            float flash = _readyActor == null ? 0 : 1 - Mathf.SmoothStep(0, 1, age * 2.5f);
            _sheet.Lotus(Circle(_readyPin, 29), 1848, 222, 192, 192, new Color(1, .63f, .16f, flash));
            _sheet.Spark(new Rect(_readyPin.x - 23, _readyPin.y - 9, 46, 18), new Color(1, 1, .85f, flash));
            _sheet.Stars(new Rect(_readyPin.x - 54, _readyPin.y - 47, 108, 47),
                _readyActor == null ? Color.clear : Gold, age, burst: true, spray: true);

            return (rail.center.y + 38 + TimelineRadius) * CornerScale;
        }

        private void DrawTimelineRow(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> selected, BattleSide side, Rect rail)
        {
            _timeline.Clear();
            bool ally = side == BattleSide.Ally;
            for (int i = 0; i < actors.Count; i++)
            {
                var actor = actors[i];
                if (!actor.Alive || actor.Side != side)
                    continue;
                float pixel = actor.CastSlotActive
                    ? Mathf.Lerp(738, 986, actor.CastGauge / (float)BattleSession.FullCastGauge)
                    : Mathf.Lerp(110, 738, actor.Gauge / (float)BattleSession.FullGauge);
                float anchor = rail.x + pixel * (rail.width / 1096);
                bool lit = ContainsActorId(selected, actor.Id) || actor.Id == _presenter.Controller;
                // Keep the battle order for exact ties, including identical enemies.
                int index = _timeline.Count;
                while (index > 0 && _timeline[index - 1].Pin > anchor)
                    index--;
                _timeline.Insert(index, (actor, anchor, anchor, lit));
            }

            // Center each overlapping group on its pins. For each face, reserve room for
            // all following faces and move left only as far as their average offset requires.
            float left = rail.x + TimelineRadius;
            float right = rail.xMax - TimelineRadius;
            float y = rail.center.y + (ally ? -35 : 38);
            float pinY = rail.center.y + (ally ? -2 : 6);
            Color normal = ally ? Accent : Danger;
            for (int i = 0; i < _timeline.Count; i++)
            {
                var entry = _timeline[i];
                float sum = entry.Pin;
                for (int j = i + 1; j < _timeline.Count; j++)
                {
                    sum += _timeline[j].Pin - (j - i) * TimelineSpacing;
                    entry.Center = Mathf.Min(entry.Center, sum / (j - i + 1));
                }
                entry.Center = Mathf.Clamp(entry.Center, left, right - (_timeline.Count - i - 1) * TimelineSpacing);
                _timeline[i] = entry;
                left = entry.Center + TimelineSpacing;
                var pin = new Vector2(entry.Pin, pinY);
                if (entry.Actor.Id == _readyActor)
                    _readyPin = pin;
                Color color = entry.Lit ? Gold : normal;
                _sheet.TimelineLink(pin, new Vector2(entry.Center, y), color);
                _sheet.Fill(Circle(pin, 2), color, radius: 2);
            }

            foreach (var entry in _timeline)
            {
                if (!entry.Lit)
                    continue;
                Vector2 center = new(entry.Center, y);
                float pulse = .5f + .5f * Mathf.Sin(Time.unscaledTime * 4);
                _sheet.Lotus(Circle(center, TimelineRadius * (1.8f + pulse * .2f)), 1848, 222, 192, 192, new Color(1, .73f, .3f, .6f + .3f * pulse));
            }

            // The number of glows changes when targeting. Keep the portraits in stable slots.
            _sheet.NextSection(scale: CornerScale);
            foreach (var entry in _timeline)
            {
                var actor = entry.Actor;
                Vector2 center = new(entry.Center, y);
                const float radius = TimelineRadius;
                Color color = entry.Lit ? Gold : normal;
                Rect token = Circle(center, radius);
                _sheet.Fill(token, Ink, color, radius, entry.Lit ? 2 : 1);
                _sheet.BeginClip(token, radius);
                if (SequenceSprite(actor) is { } sprite)
                {
                    // Leave the original diamond pin outside the crop. Boss art fills the lower half.
                    Rect crop = ally ? new Rect(.30f, .64f, .42f, .36f) :
                        _battle.Definitions.Actors.TryGetValue(actor.Id, out var def) && def.Boss
                            ? new Rect(.21f, .005f, .58f, .54f)
                            : new Rect(.27f, .11f, .5f, .42f);
                    _sheet.Art(Circle(center, radius - 1), SpriteTexture(sprite), Color.white, crop);
                }
                else
                    _sheet.Text(token, ActorName(actor), 11, color);
                _sheet.EndLayer();
            }
        }

        private void ShowHealth(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> selected)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                string id = selected[i];
                var actor = FindActor(actors, id);
                if (actor == null || !TrySelectedHealthAnchor(_battle, _preview, _viewport.Viewport, id, out Vector2 screen, BattleGui.TimeSeconds))
                    continue;
                bool boss = _battle.Definitions.Actors.TryGetValue(id, out var def) && def.Boss;
                string text = HealthText(actor, boss, _battle.ConcealsHealth(id));
                var layout = BattleHudLayout.LayoutSelectedTarget(_viewport.ToCanvas(screen), _viewport.CanvasSize, text,
                    actor, _selectedEnemyStatusIcons, aboveMarker: true);
                _sheet.Fill(layout.HealthBounds, Ink, Line, 4);
                _sheet.Text(layout.HealthBounds, text, 16, actor.Side == BattleSide.Enemy ? Danger : Paper);
                foreach (var icon in _selectedEnemyStatusIcons)
                    _sheet.Status(icon.Rect, icon.State, Traditional);
            }
        }
    }
}
