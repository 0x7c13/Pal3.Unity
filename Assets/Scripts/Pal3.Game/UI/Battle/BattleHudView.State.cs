// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Runtime.CompilerServices;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattleHudView
    {
        // Measured white-plate inner cavities strictly inside the black inner borders of
        // StatePanel / StatePanel0 drawn at (0, 0, 157, 106) in logical card coordinates.
        private const float StateNameInnerMargin = 1f;
        private static readonly Rect Pal3StateNameCavity = new(24f, 39f, 18f, 37f);
        private static readonly Rect Pal3SwordStateNameCavity = new(39f, 37f, 18f, 37f);
        private static readonly Rect Pal3AStateNameCavity = new(23f, 35f, 19f, 50f);
        private static readonly ConditionalWeakTable<Texture2D, StateNameGlyphBounds> StateNameBoundsCache = new();
        private readonly List<BattleHudLayout.SelectedStatusIcon> _selectedEnemyStatusIcons = new(19);

        private readonly List<(BattleHudLayout.SelectedTargetLayout Layout, string Text, BattleSlot Slot, int IconStart)> _healthLabels = new(6);
        private readonly List<BattleHudLayout.SelectedStatusIcon> _healthIcons = new(12);

        private static readonly GUIContent RepeatTooltip = new("", "重复上次行动 (R)");
        private readonly List<BattleHudCanvas.VitalLabel> _vitalLabels = new();
        private int _vitalIndex;
        private readonly Dictionary<(string Prefix, string Actor), string> _actorControls = new();

        private string ActorControl(string prefix, string actor)
        {
            var key = (prefix, actor);
            if (!_actorControls.TryGetValue(key, out string control))
                _actorControls.Add(key, control = prefix + actor);
            return control;
        }

        private void DrawStateCards(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> selected)
        {
            _vitalIndex = 0;
            int partyCount = _battle.HudAllyCount;
            int index = 0;
            for (int i = 0; i < actors.Count; i++)
            {
                BattleActorSnapshot actor = actors[i];
                if (actor.Side != BattleSide.Ally)
                    continue;

                Rect card = _viewport.StateCard(index, partyCount);
                bool sword = !_layout.IsPal3A && index == 0;
                float scale = card.height / BattleHudLayout.StateCardHeight;
                bool targeted = _presenter.Page == BattleHudPage.Targets && ContainsActorId(selected, actor.Id);
                if (scale < 1f)
                {
                    Rect drawArea = card;
                    // The portrait and status icons extend below the panel.
                    drawArea.height += 2 * scale;
                    using var group = new GUI.GroupScope(drawArea);
                    DrawStateCard(actor, Vector2.zero, sword, scale, targeted);
                }
                else
                {
                    DrawStateCard(actor, card.position, sword, 1f, targeted);
                }

                GUI.Label(card, Event.current.type == EventType.Repaint && card.Contains(Event.current.mousePosition)
                    ? new GUIContent("", $"{ActorName(actor)} · {actor.Slot} · {actor.Pose}\n精 {actor.Hp}/{actor.MaxHp} · 气 {actor.Sp}/{actor.MaxSp} · 神 {actor.Mp}/{actor.MaxMp}\n状态：" + string.Join("、", actor.States.Select(state => state.State.ToString())))
                    : GUIContent.none);
                RegisterControl(ActorControl("inspect:", actor.Id), card);
                if (_presenter.Page == BattleHudPage.Commands && _presenter.Controller == actor.Id)
                {
                    Rect portrait = _layout.StatePortrait(card.position, sword, scale);
                    RegisterControl("repeat", portrait);
                    GUI.Label(portrait, RepeatTooltip, GUIStyle.none);
                }
                index++;
            }
        }

        private void DrawStateCard(BattleActorSnapshot actor, Vector2 position, bool sword, float scale, bool targeted)
        {
            Sprite(sword ? "state/StatePanel0" : "state/StatePanel", new Rect(position.x, position.y, 157, 106), scale);
            int identity = BattleData.PlayerIdentity(actor.ActorId);
            if (identity is >= 0 and < 5)
            {
                Color previous = GUI.color;
                GUI.color *= BattleHudLayout.FaceTint(actor);
                bool repeatFocused = _navigationInput && _renderFocusedId == "repeat" &&
                    _presenter.Page == BattleHudPage.Commands && _presenter.Controller == actor.Id &&
                    IsRenderFocusEnabled("repeat") && _inputEnabled;
                if (targeted || repeatFocused)
                {
                    float pulse = .7f + .3f * Mathf.Sin((float)BattleGui.TimeSeconds * 7.8f);
                    GUI.color *= new Color(1f, .92f, .65f, pulse);
                }
                Sprite(_layout.StateFace(identity), _layout.StatePortrait(position, sword), scale);
                GUI.color = previous;
                DrawStateName(_layout.StateName(identity), position, sword, scale);
            }
            else
            {
                Rect name = new(position.x + 8, position.y + 7, 105, 20);
                GUI.Label(BattleHudCanvas.ScaleRect(name, scale), ActorName(actor),
                    BattleHudCanvas.LabelStyle(Mathf.Max(1, Mathf.RoundToInt(11 * scale)), Color.white));
            }
            float offset = sword ? 12 : 0;
            DrawVital(position.x + 107 + offset, position.y + 28, actor.Hp, actor.MaxHp, "HP", scale, _vitalDisplay.Get(actor.Id, 0));
            DrawVital(position.x + 116 + offset, position.y + 54, actor.Sp, actor.MaxSp, "GP", scale, _vitalDisplay.Get(actor.Id, 1));
            DrawVital(position.x + 109 + offset, position.y + 82, actor.Mp, actor.MaxMp, "MP", scale, _vitalDisplay.Get(actor.Id, 2));
            if (sword)
            {
                Rect bar = new(position.x + 12, position.y + 17, 30, 86);
                Sprite("state/swordbar", bar, scale);
                Rect fill = BattleHudCanvas.SwordChargeFill(bar, (actor.MagicSword?.Energy ?? 0) / 200);
                if (fill.height > 0)
                    Sprite("state/sword", fill, scale);
            }
            for (int i = 0; i < actor.States.Count; i++)
            {
                BattleStatusSnapshot state = actor.States[i];
                if (!BattleHudLayout.IsVisibleStatus(state))
                    continue;
                string spritePath = StateSpritePath(state.State);
                if (spritePath == null || BattleHudLayout.StatusRect(state.State) is not { } icon)
                    continue;
                icon.position += position;
                Color previous = GUI.color;
                float luminance = BattleHudLayout.StatusLuminance(_battle.SimulationTick * BattleSession.StepSeconds);
                GUI.color *= new Color(luminance, luminance, luminance, 1);
                Sprite(spritePath, icon, scale);
                GUI.color = previous;
                Rect bounds = BattleHudCanvas.ScaleRect(icon, scale);
                GUI.Label(bounds, Event.current.type == EventType.Repaint && bounds.Contains(Event.current.mousePosition)
                    ? new GUIContent("", state.State + (state.Permanent ? "" : $" · {state.RemainingRounds}回合"))
                    : GUIContent.none);
            }
        }

        private void DrawStateName(string name, Vector2 position, bool sword, float scale)
        {
            Texture2D texture = SpriteTexture(name);
            if (texture == null || texture.width <= 0 || texture.height <= 0)
            {
                return;
            }

            bool isPal3A = _layout.IsPal3A;
            StateNameGlyphBounds glyph = StateNameBoundsCache.GetValue(texture,
                isPal3A ? Pal3ANameBounds : Pal3NameBounds);
            Rect cavity = isPal3A
                ? Pal3AStateNameCavity
                : sword ? Pal3SwordStateNameCavity : Pal3StateNameCavity;

            float availableWidth = Mathf.Max(1f, cavity.width - StateNameInnerMargin * 2f);
            float availableHeight = Mathf.Max(1f, cavity.height - StateNameInnerMargin * 2f);
            float fitScale = Mathf.Min(1f, Mathf.Min(availableWidth / glyph.Width, availableHeight / glyph.Height));
            float drawWidth = glyph.Width * fitScale;
            float drawHeight = glyph.Height * fitScale;
            Rect drawRect = new(
                position.x + cavity.x + (cavity.width - drawWidth) * 0.5f,
                position.y + cavity.y + (cavity.height - drawHeight) * 0.5f,
                drawWidth,
                drawHeight);
            Rect uv = new(
                glyph.X / (float)texture.width,
                glyph.Y / (float)texture.height,
                glyph.Width / (float)texture.width,
                glyph.Height / (float)texture.height);
            GUI.DrawTextureWithTexCoords(BattleHudCanvas.ScaleRect(drawRect, scale), texture, uv, true);
        }

        private static readonly ConditionalWeakTable<Texture2D, StateNameGlyphBounds>.CreateValueCallback Pal3NameBounds =
            texture => ComputeStateNameGlyphBounds(texture, false);

        private static readonly ConditionalWeakTable<Texture2D, StateNameGlyphBounds>.CreateValueCallback Pal3ANameBounds =
            texture => ComputeStateNameGlyphBounds(texture, true);

        private static StateNameGlyphBounds ComputeStateNameGlyphBounds(Texture2D texture, bool isPal3A)
        {
            int width = texture.width;
            int height = texture.height;
            if (!texture.isReadable)
            {
                return new StateNameGlyphBounds(0, 0, Math.Min(20, width), Math.Min(isPal3A ? 50 : 32, height));
            }

            Color32[] pixels = texture.GetPixels32();
            int minX = width;
            int minY = height;
            int maxX = -1;
            int maxY = -1;
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (pixels[rowOffset + x].a == 0)
                    {
                        continue;
                    }

                    if (x < minX)
                    {
                        minX = x;
                    }

                    if (x > maxX)
                    {
                        maxX = x;
                    }

                    if (y < minY)
                    {
                        minY = y;
                    }

                    if (y > maxY)
                    {
                        maxY = y;
                    }
                }
            }

            if (maxX < minX || maxY < minY)
            {
                return new StateNameGlyphBounds(0, 0, width, height);
            }

            return new StateNameGlyphBounds(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        private void DrawVital(float x, float y, int value, int maximum, string name, float scale, VitalProgress display = null)
        {
            Rect track = new(x, y, 85, 12);
            Sprite("state/ProgBar", track, scale);
            float fraction = display?.Fraction ?? (maximum > 0 ? Mathf.Clamp01(value / (float)maximum) : 0);
            if (fraction > 0)
                Sprite(name == "HP" ? "state/ProgBar_HP" : name == "MP" ? "state/ProgBar_MP" : "state/ProgBar_GP", BattleHudCanvas.ProgressFill(track, fraction, false), scale);
            int number = display?.Value ?? value;
            int slot = _vitalIndex++;
            if (slot == _vitalLabels.Count)
                _vitalLabels.Add(new BattleHudCanvas.VitalLabel());
            BattleHudCanvas.DrawVitalNumber(track, number, name, scale, _vitalLabels[slot]);
        }

        private void DrawSequence(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> pointerActors)
        {
            float extraWidth = _viewport.CanvasSize.x - 800;
            Sprite("AttackSequen/Back", new Rect(_layout.AttackSequenceX + extraWidth, _layout.AttackSequenceY, 320, 32));
            string controllerId = _presenter.Controller;
            for (int tier = 0; tier < 3; tier++)
            {
                for (int i = 0; i < actors.Count; i++)
                {
                    BattleActorSnapshot actor = actors[i];
                    if (!actor.Alive || actor.Escaped)
                        continue;

                    bool isPointerActor = ContainsActorId(pointerActors, actor.Id);
                    int actorTier = isPointerActor
                        ? 2
                        : string.Equals(actor.Id, controllerId, StringComparison.Ordinal)
                            ? 1
                            : 0;
                    if (actorTier != tier)
                        continue;

                    DrawSequencePortrait(actor, extraWidth, isPointerActor);
                }
            }
        }

        private string SequenceSprite(BattleActorSnapshot actor)
        {
            string model = _preview.ActorModel(actor.Id);
            if (model != null && !_sequenceSprites.TryGetValue(model, out _))
            {
                string path = $"basedata.cpk\\ui\\combat\\attacksequen\\{model}.tga";
                _sequenceSprites[model] = _data.Resources.Find(path) != null ? "attacksequen/" + model : null;
            }
            return model != null ? _sequenceSprites[model] : null;
        }

        private const float SequencePortraitSize = 64f;

        private void DrawSequencePortrait(BattleActorSnapshot actor, float extraWidth, bool isPointerActor)
        {
            Vector2 point = _layout.AttackPortrait(actor);
            point.x += extraWidth;
            Rect rect = new(point.x, point.y, SequencePortraitSize, SequencePortraitSize);
            Color previous = GUI.color;
            if (isPointerActor)
            {
                float wave = Mathf.Sin((float)BattleGui.TimeSeconds * 16f);
                GUI.color *= actor.Side == BattleSide.Enemy ? new Color(1, (126 + wave * 125) / 255f, (126 + wave * 125) / 255f, 1) :
                    new Color((200 + wave * 50) / 255f, (200 + wave * 50) / 255f, (200 + wave * 50) / 255f, 1);
            }
            if (SequenceSprite(actor) is { } sprite)
                Sprite(sprite, rect);
            else
                GUI.Label(new Rect(point.x + 8, point.y + 9, 48, 28), ActorName(actor), Small);
            GUI.color = previous;
            GUI.Label(rect, Event.current.type == EventType.Repaint && rect.Contains(Event.current.mousePosition)
                ? new GUIContent("", $"{ActorName(actor)} · 第一槽 {actor.Gauge}/{BattleSession.FullGauge} · 第二槽 {actor.CastGauge}/{BattleSession.FullCastGauge}")
                : GUIContent.none);
            RegisterControl(ActorControl("inspect:", actor.Id), rect);
        }

        private static bool ContainsActorId(IReadOnlyList<string> actorIds, string actorId)
        {
            if (actorIds == null)
                return false;
            for (int i = 0; i < actorIds.Count; i++)
            {
                if (string.Equals(actorIds[i], actorId, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static readonly Dictionary<(int Current, int Maximum), string> VisibleHealthLabels = new();
        private static readonly GUIContent SelectedHealthContent = new();
        private static readonly Dictionary<(GUIStyle Style, string Text), Vector2> SelectedHealthMeasuredSizes = new();

        internal static string HealthText(BattleActorSnapshot actor, bool boss, bool mustFailBoss = false)
        {
            if (!mustFailBoss && (!boss || actor.Hp <= actor.MaxHp / 4))
            {
                var key = (actor.Hp, actor.MaxHp);
                if (!VisibleHealthLabels.TryGetValue(key, out string text))
                {
                    if (VisibleHealthLabels.Count >= 64)
                        VisibleHealthLabels.Clear();
                    VisibleHealthLabels.Add(key, text = $"{actor.Hp}/{actor.MaxHp}");
                }
                return text;
            }

            // The native HP sign uses the enemy's full health for both halves.
            // Taking damage must not reveal a digit boundary before the HP is visible.
            return actor.MaxHp switch
            {
                < 1_000 => "???/???",
                < 10_000 => "????/????",
                < 100_000 => "?????/?????",
                _ => "??????/??????"
            };
        }

        internal static GUIStyle SelectedHealthStyle() =>
            BattleHudCanvas.LabelStyle(BattleHudLayout.SelectedHealthFontSize, Color.white, tight: true, alignment: TextAnchor.LowerLeft);

        private static Vector2 MeasureSelectedHealthSize(string text, GUIStyle style)
        {
            text ??= string.Empty;
            var key = (style, text);
            if (SelectedHealthMeasuredSizes.TryGetValue(key, out Vector2 cached))
                return cached;
            if (SelectedHealthMeasuredSizes.Count >= 64)
                SelectedHealthMeasuredSizes.Clear();
            SelectedHealthContent.text = text;
            Vector2 measured = style.CalcSize(SelectedHealthContent);
            SelectedHealthMeasuredSizes[key] = measured;
            return measured;
        }

        internal static bool TryGetMeasuredSelectedHealthSize(string text, out Vector2 measured)
        {
            text ??= string.Empty;
            return SelectedHealthMeasuredSizes.TryGetValue((SelectedHealthStyle(), text), out measured);
        }

        internal bool TrySelectedHealthAnchor(
            BattleSession combat,
            BattlePreview preview,
            Rect viewport,
            string id,
            out Vector2 screenPoint,
            double? fallbackSeconds = null,
            bool group = false)
        {
            screenPoint = default;
            if (combat == null || preview?.View?.Root == null || string.IsNullOrEmpty(id))
                return false;

            double seconds = TryGetPreparedPointerSeconds(combat, preview, out double preparedSeconds)
                ? preparedSeconds
                : fallbackSeconds ?? BattleGui.TimeSeconds;
            if (!preview.TryHudPointerPose(combat, id, out Vector3 worldPosition, out _, seconds, atPeak: group))
                return false;

            if (viewport.width >= 1f && viewport.height >= 1f)
                preview.View.SetViewportContext(viewport);
            return preview.View.Project(worldPosition, viewport, out screenPoint);
        }

        private void PrepareSelectedHealth(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> selected, GUIStyle nativeStyle = null)
        {
            _healthLabels.Clear();
            _healthIcons.Clear();
            bool group = selected.Count > 1;
            double? seconds = nativeStyle == null ? null : BattleGui.TimeSeconds;
            for (int i = 0; i < selected.Count; i++)
            {
                string id = selected[i];
                var actor = FindActor(actors, id);
                if (actor == null || !TrySelectedHealthAnchor(_battle, _preview, _viewport.Viewport, id, out Vector2 screen, seconds, group))
                    continue;
                bool boss = _battle.Definitions?.Actors.TryGetValue(id, out var def) == true && def.Boss;
                string text = HealthText(actor, boss, _battle.ConcealsHealth(id));
                Vector2? size = nativeStyle != null ? MeasureSelectedHealthSize(text, nativeStyle) : null;
                Vector2 point = _viewport.ToCanvas(screen);
                // The editor draws unbacked text from its lower left. Keep groups below the native timeline.
                if (group && size is { } measured)
                {
                    float top = _layout.AttackPortrait(0, 0, false).y + SequencePortraitSize;
                    point.y = Math.Max(point.y, top + Math.Max(BattleHudLayout.SelectedHealthHeight, Mathf.Ceil(measured.y)));
                }
                var layout = BattleHudLayout.LayoutSelectedTarget(point, _viewport.CanvasSize, text,
                    actor, _selectedEnemyStatusIcons, size, aboveMarker: nativeStyle == null);
                _healthLabels.Add((layout, text, actor.Slot, _healthIcons.Count));
                _healthIcons.AddRange(_selectedEnemyStatusIcons);
            }
            BattleHudLayout.ArrangeSelectedHealth(_healthLabels, _healthIcons, _viewport.CanvasSize.x);
        }

        private void DrawSelectedHealth(IReadOnlyList<BattleActorSnapshot> actors, IReadOnlyList<string> selectedIds)
        {
            if (_preview == null || selectedIds.Count == 0 || Event.current.type != EventType.Repaint)
                return;

            GUIStyle style = SelectedHealthStyle();
            PrepareSelectedHealth(actors, selectedIds, style);
            foreach (var (layout, text, slot, _) in _healthLabels)
            {
                GUI.Label(layout.NumberBounds, text, style);
                GUI.Label(layout.SlotBounds, SlotName(slot), BattleHudCanvas.LabelStyle(
                    BattleHudLayout.SelectedHealthFontSize, HealthSlotColor(slot), tight: true, alignment: TextAnchor.LowerCenter));
            }
            foreach (var icon in _healthIcons)
            {
                string spritePath = StateSpritePath(icon.State);
                if (spritePath != null)
                    Sprite(spritePath, icon.Rect);
            }
        }

        private static BattleActorSnapshot FindActor(IReadOnlyList<BattleActorSnapshot> actors, string id)
        {
            for (int i = 0; i < actors.Count; i++)
            {
                BattleActorSnapshot actor = actors[i];
                if (actor.Id == id)
                    return actor;
            }

            return null;
        }

        internal static string StateSpritePath(BattleState state) => state switch
        {
            BattleState.AttackIncrease => "state/specstate/attackinc",
            BattleState.AttackDecrease => "state/specstate/attackdec",
            BattleState.DefenseIncrease => "state/specstate/defenceinc",
            BattleState.DefenseDecrease => "state/specstate/defencedec",
            BattleState.SpeedIncrease => "state/specstate/speedinc",
            BattleState.SpeedDecrease => "state/specstate/speeddec",
            BattleState.LuckIncrease => "state/specstate/luckinc",
            BattleState.LuckDecrease => "state/specstate/luckdec",
            BattleState.Paralysis => "state/specstate/stable",
            BattleState.Seal => "state/specstate/blank",
            BattleState.Forbidden => "state/specstate/forbid",
            BattleState.Sleep => "state/specstate/sleep",
            BattleState.Chaos => "state/specstate/chaos",
            BattleState.Madness => "state/specstate/mad",
            BattleState.Reflection => "state/specstate/mirror",
            BattleState.Evade => "state/specstate/wall",
            BattleState.Barrier => "state/specstate/bound",
            BattleState.Invisible => "state/specstate/hermit",
            BattleState.PoisonResist => "state/specstate/immunity",
            _ => null
        };

        private sealed class StateNameGlyphBounds
        {
            public readonly int X;
            public readonly int Y;
            public readonly int Width;
            public readonly int Height;

            public StateNameGlyphBounds(int x, int y, int width, int height)
            {
                X = x;
                Y = y;
                Width = width;
                Height = height;
            }
        }
    }
}
