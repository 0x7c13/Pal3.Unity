// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed partial class BattlePreview
    {
        private const float ImpactDuration = .42f;
        private readonly List<BattleNumberFrame> _numberSamples = new(32);
        private readonly List<NumberLabel> _numberLabels = new(32);
        private readonly List<NumberGroup> _numberGroups = new(16);
        private readonly List<Vector2> _impactCenters = new(8);

        private struct NumberLabel
        {
            internal BattleNumberFrame Frame;
            internal Vector2 Anchor;
            internal int Group;
            internal int Depth;
            internal int Row;
            internal bool Healing;
            internal bool Emit;
            internal float Width;
            internal float Launch;
        }

        internal struct NumberGroup
        {
            internal string Target;
            internal Vector2 Anchor;
            internal Rect Bounds;
            internal bool Damage;
            internal bool Miss;
            private int _hitCount;
            private bool _scattered;
            private float _minLaunch;
            private float _maxLaunch;

            internal int IncludeHit(Vector2 size, float launch, bool scattered)
            {
                _scattered |= scattered;
                Vector2 center = Bounds.center;
                Bounds.size = Vector2.Max(Bounds.size, size);
                Bounds.center = center;
                _minLaunch = _hitCount == 0 ? launch : Mathf.Min(_minLaunch, launch);
                _maxLaunch = _hitCount == 0 ? launch : Mathf.Max(_maxLaunch, launch);
                return _hitCount++;
            }

            // Reserve the full range of individual launches for collision checks.
            // Draw from the shared drift so a new hit never relaunches older hits.
            internal void Place(Rect safe, float scale, List<NumberGroup> placed, int count)
            {
                Bounds = ComboBounds(Bounds, _scattered);
                Bounds.y += _minLaunch;
                Bounds.height += _maxLaunch - _minLaunch;
                Bounds = PlaceNumber(Bounds, Anchor, safe, scale, placed, count);
            }

            // A simultaneous hit rises during the miss's one-second flight. Reserve that
            // sweep so crossing its moving edge can't switch the miss to another row.
            internal Rect DuringMiss(float scale, Rect safe)
            {
                if (_hitCount == 0)
                    return Bounds;
                Rect path = Bounds;
                float top = DamageLift(1) * scale;
                float bottom = (DamageLift(0) - LaunchOffset(0)) * scale;
                path.y = Anchor.y - top - path.height * .5f;
                path.height += top - bottom;
                path.y = Mathf.Clamp(path.y, 8 * scale, safe.height - path.height - 8 * scale);
                return path;
            }

            internal Vector2 HitCenter((float X, float Y) scatter, float launch)
            {
                Rect combo = Bounds;
                combo.height -= _maxLaunch - _minLaunch;
                combo.y += launch - _minLaunch;
                return ComboCenter(combo, scatter);
            }
        }

        private const float BrushAdvance = .81f;
        private const float PeakScale = 1.16f;

        private static float DamageHeight(bool critical) => critical ? 27f : 21f;

        // The short strike belongs to the individual hit, so another hit
        // cannot restart the whole combo's launch. Only the slow drift is shared.
        internal static float LaunchOffset(float age)
        {
            float remaining = 1 - Mathf.Clamp01(age / .22f);
            return 18 * remaining * remaining * remaining;
        }

        internal static float DamageLift(float age)
        {
            float t = Mathf.Clamp01(age / 2f);
            return 56 + 12 * t * (2 - t) + 35 * t * t * t;
        }

        internal static float ImpactScale(float age)
        {
            if (age < .12f)
                return Mathf.SmoothStep(PeakScale, .95f, age / .12f);
            return Mathf.SmoothStep(.95f, 1f, (age - .12f) / .12f);
        }

        internal static Vector2 CaptionOffset(BattleNumberFrame frame) =>
            new(frame.OffsetX * .6f, -32 - frame.StackHeight - frame.Rise);

        private void LayoutNumbers(BattleHudViewport context)
        {
            _numberLabels.Clear();
            _numberGroups.Clear();
            bool enhanced = DamageNumberColorMode == BattleDamageNumberColorMode.ByTarget;
            float scale = context.Scale;
            Rect safe = new(Vector2.zero, context.SafeRect.size);
            Span<char> buffer = stackalloc char[CaptionCapacity];
            int firstMiss = _numberSamples.Count;
            // The newest hit owns the group's position. Older hits share its
            // rise instead of each displacing every other number by one line.
            for (int i = _numberSamples.Count - 1; i >= 0; i--)
            {
                BattleNumberFrame frame = _numberSamples[i];
                if (frame.Alpha == 0 ||
                    !View.Project(BattleAnimationCatalog.UnityPosition(frame.Position), context.Viewport, out Vector2 point))
                    continue;
                if ((enhanced || frame.IsMiss) && !context.Viewport.Contains(point))
                    continue;
                point -= context.SafeRect.position;
                if (frame.IsMiss)
                {
                    firstMiss = Math.Min(firstMiss, _numberLabels.Count);
                    _numberLabels.Add(new NumberLabel { Frame = frame, Anchor = point });
                    continue;
                }
                bool damage = enhanced && frame.Color == 0x3232ffu;
                bool healing = enhanced && frame.Color == 0x00ff00u;
                int row = healing ? BattleNumberAtlas.SilverRow : 0;
                if (damage)
                {
                    bool enemy = frame.Target != null && _actors.TryGetValue(frame.Target, out ActorView actor)
                        && actor.Actor.Side == BattleSide.Enemy;
                    row = !enemy ? BattleNumberAtlas.BlueRow : frame.Critical ? BattleNumberAtlas.CriticalRow : BattleNumberAtlas.SilverRow;
                }
                ReadOnlySpan<char> text = buffer.Slice(0, frame.WriteText(buffer));
                Rect bounds;
                if (row != 0)
                {
                    float peak = DamageHeight(row == BattleNumberAtlas.CriticalRow) * PeakScale * scale;
                    bounds = new Rect(0, 0, (text.Length * BrushAdvance + .2f) * peak, peak);
                    // Recovery lasts 2.5 seconds instead of 2. Keep the same launch
                    // but stretch the drift over the whole lifetime.
                    float age = healing ? frame.AgeSeconds * .8f : frame.AgeSeconds;
                    bounds.center = point + new Vector2(frame.OffsetX * .6f, -DamageLift(age)) * scale;
                }
                else
                {
                    bounds = NumberBounds(frame, point, scale, text);
                    if (enhanced)
                    {
                        bounds.size *= 1.05f;
                        bounds.center = point + CaptionOffset(frame) * scale;
                    }
                }
                int index = _numberGroups.Count;
                if (damage && frame.Target != null)
                {
                    for (int j = 0; j < _numberGroups.Count; j++)
                    {
                        NumberGroup previous = _numberGroups[j];
                        if (previous.Damage && previous.Target == frame.Target &&
                            (previous.Anchor - point).sqrMagnitude < 80 * 80 * scale * scale)
                        {
                            index = j;
                            break;
                        }
                    }
                }
                if (index == _numberGroups.Count)
                    _numberGroups.Add(new NumberGroup { Target = frame.Target, Anchor = point, Bounds = bounds, Damage = damage });
                NumberGroup group = _numberGroups[index];
                float launch = row != 0 ? LaunchOffset(frame.AgeSeconds) * scale : 0;
                int depth = row != 0 ? group.IncludeHit(bounds.size, launch, frame.Scatter != default) : 0;
                _numberLabels.Add(new NumberLabel
                {
                    Frame = frame,
                    Anchor = point,
                    Group = index,
                    Depth = depth,
                    Row = row,
                    Healing = healing,
                    Emit = healing ? text[0] != '0' : damage && text[0] == '-',
                    Launch = launch,
                    Width = bounds.width
                });
                _numberGroups[index] = group;
            }

            if (enhanced)
            {
                for (int i = 0; i < _numberGroups.Count; i++)
                {
                    NumberGroup group = _numberGroups[i];
                    group.Place(safe, scale, _numberGroups, i);
                    _numberGroups[i] = group;
                }
            }

            // Short-lived misses yield to longer hits so numbers stay put when a miss fades.
            int firstGroup = enhanced ? 0 : _numberGroups.Count;
            for (int i = firstMiss; i < _numberLabels.Count; i++)
            {
                NumberLabel label = _numberLabels[i];
                if (!label.Frame.IsMiss)
                    continue;
                label.Group = _numberGroups.Count;
                Rect path = MissPath(label.Anchor, label.Frame.OffsetX, scale);
                path = PlaceNumber(path, label.Anchor, safe, scale, _numberGroups, label.Group, miss: true, first: firstGroup);
                _numberGroups.Add(new NumberGroup { Anchor = label.Anchor, Bounds = path, Miss = true });
                _numberLabels[i] = label;
            }
        }

        // A combo shares one rising anchor. Each hit keeps its own random offset
        // regardless of draw order, including the hit painted on top.
        internal static Rect ComboBounds(Rect front, bool scattered)
        {
            if (!scattered)
                return front;
            Vector2 center = front.center;
            front.size += ComboRadius(front.height) * 2;
            front.center = center;
            return front;
        }

        private const float VerticalScatter = .8f;

        private static Vector2 ComboRadius(float height) => new(.95f * height, VerticalScatter * height);

        internal static Vector2 ComboCenter(Rect bounds, (float X, float Y) scatter)
        {
            if (scatter == default)
                return bounds.center;
            Vector2 radius = ComboRadius(bounds.height / (1 + 2 * VerticalScatter));
            return bounds.center + new Vector2(radius.x * scatter.X, radius.y * scatter.Y);
        }

        internal static Rect PlaceNumber(Rect bounds, Vector2 anchor, Rect safe, float scale, List<NumberGroup> placed,
            int count, bool miss = false, int first = 0)
        {
            float gap = 3 * scale;
            bounds.x = Mathf.Clamp(bounds.x, gap, safe.width - bounds.width - gap);
            float margin = 8 * scale;
            bounds.y = Mathf.Clamp(bounds.y, margin, safe.height - bounds.height - margin);
            // Keep nearby targets in separate columns. Compare the frozen hit
            // anchors, so rising or shrinking digits cannot swap the columns.
            for (int j = first; j < count; j++)
            {
                NumberGroup other = placed[j];
                Vector2 delta = anchor - other.Anchor;
                if (Mathf.Abs(delta.x) < 18 * scale || Mathf.Abs(delta.y) > 100 * scale ||
                    bounds.xMin >= other.Bounds.xMax || bounds.xMax <= other.Bounds.xMin)
                    continue;
                float left = delta.x > 0 ? other.Bounds.xMax + gap : other.Bounds.xMin - gap - bounds.width;
                if (Mathf.Abs(left - bounds.x) <= 44 * scale && left >= gap && left + bounds.width <= safe.width - gap)
                    bounds.x = left;
            }

            // Hits need room to rise. Miss bounds already include the entire flight,
            // so stack older misses upward until the path actually reaches the top.
            bool stackBelow = !miss && anchor.y < 180 * scale;
            Rect original = bounds;
            for (int pass = 0; pass < 2; pass++)
            {
                bounds = original;
                // Each collision moves past at least one more occupied row.
                for (int i = first; i < count; i++)
                {
                    Rect occupied = miss ? placed[i].DuringMiss(scale, safe) : placed[i].Bounds;
                    if (!bounds.Overlaps(occupied))
                        continue;
                    if (miss && placed[i].Miss && placed[i].Anchor == anchor)
                    {
                        // Repeated dodges share a frozen anchor. Space the letters, not their full flight paths.
                        float step = MissSize(scale).y * .6f;
                        // Rect rounds to float. Rechecking a snapped row must not place it again.
                        if (Mathf.Abs(bounds.y - occupied.y) >= step - .01f)
                            continue;
                        bounds.y = stackBelow ? occupied.y + step : occupied.y - step;
                    }
                    else
                        bounds.y = stackBelow ? occupied.yMax + gap : occupied.yMin - gap - bounds.height;
                    if (bounds.yMin < gap || bounds.yMax > safe.height - gap)
                        break;
                    i = first - 1;
                }
                if (bounds.yMin >= gap && bounds.yMax <= safe.height - gap)
                    return bounds;
                stackBelow = !stackBelow;
            }
            return original;
        }

        private static Color32 ColorOf(uint rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        // Reserve the entire path so drifting lettering cannot push a neighbour into another column.
        internal static Rect MissPath(Vector2 anchor, int offset, float scale)
        {
            Vector2 start = anchor + new Vector2(offset * .45f - 12, 13) * scale;
            Vector2 size = MissSize(scale);
            Vector2 travel = MissTravel(1) * scale;
            return new Rect(start - size * .5f - Vector2.up * travel.y, size + travel);
        }

        private static Vector2 MissSize(float scale) =>
            new Vector2(BattleNumberAtlas.Miss.width, BattleNumberAtlas.Miss.height) * (.28f * scale);

        // One simulation second. Dart in from below left, drift while readable, then lift away.
        private static Vector2 MissTravel(float age)
        {
            float remaining = 1 - Mathf.Clamp01(age / .26f);
            float enter = 1 - remaining * remaining * remaining;
            float exit = Mathf.SmoothStep(0, 1, (age - .66f) / .34f);
            return new Vector2(8 * enter + 7 * age + 10 * exit, 6 * enter + 7 * age + 6 * exit);
        }

        internal static Rect MissBounds(Rect path, float age, float scale)
        {
            Vector2 size = MissSize(scale);
            Vector2 travel = MissTravel(age) * scale;
            return new Rect(path.xMin + travel.x, path.yMax - size.y - travel.y, size.x, size.y);
        }

        private void DrawMiss(Rect bounds, float age)
        {
            float alpha = Mathf.SmoothStep(0, 1, age / .08f) * Mathf.SmoothStep(0, 1, (1 - age) / .32f);
            GUI.color = new Color(1, 1, 1, alpha);
            float enter = Mathf.Clamp01(age / .29f);
            Vector2 size = bounds.size * (.88f + .12f * enter + .08f * Mathf.Sin(enter * Mathf.PI));
            float unit = size.x / BattleNumberAtlas.Miss.width;
            GUI.DrawTextureWithTexCoords(new Rect(bounds.center - size * .5f, size), _numberAtlas, BattleNumberAtlas.Uv(BattleNumberAtlas.Miss), true);

            // The feather dots the i. Its delayed hop stays relative to the lettering.
            float hop = Mathf.Sin(Mathf.PI * Mathf.Clamp01((age - .16f) / .42f));
            Vector2 center = bounds.center + new Vector2(26 + 3 * hop, -29 - 8 * hop) * unit;
            float side = BattleNumberAtlas.Feather.width * unit * (1 + .22f * hop);
            GUI.DrawTextureWithTexCoords(new Rect(center.x - side / 2, center.y - side / 2, side, side),
                _numberAtlas, BattleNumberAtlas.Uv(BattleNumberAtlas.Feather), true);
        }

        private void DrawNumberLabels(float scale)
        {
            Span<char> buffer = stackalloc char[CaptionCapacity];
            for (int i = _numberLabels.Count - 1; i >= 0; i--)
            {
                NumberLabel label = _numberLabels[i];
                BattleNumberFrame frame = label.Frame;
                NumberGroup group = _numberGroups[label.Group];
                if (frame.IsMiss)
                {
                    DrawMiss(MissBounds(group.Bounds, frame.AgeSeconds, scale), frame.AgeSeconds);
                    continue;
                }
                int row = label.Row;
                Vector2 center = row != 0 ? group.HitCenter(frame.Scatter, label.Launch) : group.Bounds.center;
                ReadOnlySpan<char> text = buffer.Slice(0, frame.WriteText(buffer));
                float height;
                float width;
                if (row != 0)
                {
                    height = DamageHeight(row == BattleNumberAtlas.CriticalRow) * ImpactScale(frame.AgeSeconds) * scale;
                    if (label.Depth > 0)
                        height *= .87f;
                    width = text.Length * BrushAdvance * height;
                    float opacity = Mathf.SmoothStep(0, 1, frame.Alpha / 120f);
                    // Tint the silver brush so recovery retains the ink and gradient.
                    GUI.color = label.Healing ? new Color(.43f, 1f, .67f, opacity) : new Color(1, 1, 1, opacity);
                }
                else
                {
                    height = group.Bounds.height;
                    width = label.Width;
                    Color32 ink = ColorOf(BattleDamageNumberColors.Resolve(frame.Color, DamageNumberColorMode));
                    ink.a = frame.Alpha;
                    GUI.color = ink;
                }
                float tilt = row == BattleNumberAtlas.CriticalRow ? .11f : .065f;
                float units = height / (row != 0 ? BattleNumberAtlas.BrushEm : BattleNumberAtlas.Em);
                float cursor = center.x - width * .5f;
                foreach (char c in text)
                {
                    float advance = c < 128 ? height * (row != 0 ? BrushAdvance : .5f) : height;
                    if (c != ' ')
                    {
                        RectInt cell = BattleNumberAtlas.Glyph(c, row);
                        float w = cell.width * units;
                        float h = cell.height * units;
                        float x = cursor + advance * .5f;
                        float y = row != 0 ? center.y - (x - center.x) * tilt : center.y;
                        Rect dest = new(x - w * .5f, y - h * .5f, w, h);
                        GUI.DrawTextureWithTexCoords(dest, _numberAtlas, BattleNumberAtlas.Uv(cell), true);
                    }
                    cursor += advance;
                }
            }
        }

        private void DrawHealingCrosses(Rect bounds, float age, float scale)
        {
            const int count = 3;
            const float delay = .13f;
            const float duration = .68f;
            if (age >= duration + (count - 1) * delay)
                return;
            Rect uv = BattleNumberAtlas.Uv(BattleNumberAtlas.HealingCross);
            for (int i = 0; i < count; i++)
            {
                float t = (age - i * delay) / duration;
                if (t < 0 || t >= 1)
                    continue;
                float pulse = 4 * t * (1 - t);
                float side = i == 1 ? -1 : 1;
                float x = side * (bounds.width * .5f + (i == 2 ? 12 : 6) * scale);
                float y = (9 + 5 * i - 30 * t) * scale;
                Vector2 center = bounds.center + new Vector2(x, y);
                float size = (15 - 2 * i) * (.6f + .4f * pulse) * scale;
                GUI.color = new Color(1, 1, 1, pulse);
                GUI.DrawTextureWithTexCoords(new Rect(center.x - size * .5f, center.y - size * .5f, size, size), _numberAtlas, uv, true);
            }
        }

        private void DrawNumberImpacts(float scale)
        {
            // Screen-space sparks stay behind every label. Absolute simulation
            // time makes pause, replay and repeated IMGUI repaints identical.
            const int maxBursts = 8;
            _impactCenters.Clear();
            foreach (NumberLabel label in _numberLabels)
            {
                BattleNumberFrame frame = label.Frame;
                if (!label.Emit)
                    continue;
                if (label.Healing)
                {
                    DrawHealingCrosses(_numberGroups[label.Group].Bounds, frame.AgeSeconds, scale);
                    continue;
                }
                if (_impactCenters.Count >= maxBursts || frame.AgeSeconds >= ImpactDuration)
                    continue;
                // One burst per nearby impact, even when a skill publishes
                // several damage events together. Preserve each individual value.
                bool covered = false;
                foreach (Vector2 previous in _impactCenters)
                    if ((previous - label.Anchor).sqrMagnitude < 16f * 16f * scale * scale)
                    {
                        covered = true;
                        break;
                    }
                if (covered)
                    continue;
                _impactCenters.Add(label.Anchor);
                float t = frame.AgeSeconds / ImpactDuration;
                float travel = t * (2 - t);
                float fade = 1 - t * t;
                Vector2 center = label.Anchor;
                bool critical = label.Row == BattleNumberAtlas.CriticalRow;
                Color ink = ColorOf(label.Row == BattleNumberAtlas.BlueRow ? 0xa0bcffu : critical ? 0xff9a55u : 0xf4dfb5u);
                if (t < .55f)
                {
                    // One sharp diagonal cut, using the same atlas as the sparks.
                    float flash = 1 - t / .55f;
                    Color core = Color.Lerp(ink, Color.white, .65f);
                    core.a = flash;
                    GUI.color = core;
                    RectInt slash = BattleNumberAtlas.Slash;
                    Vector2 size = new Vector2(slash.width, slash.height) * ((critical ? .85f : .55f) * (.65f + travel) * scale);
                    GUI.DrawTextureWithTexCoords(new Rect(center - size * .5f, size), _numberAtlas, BattleNumberAtlas.Uv(slash), true);
                }
                ink.a = fade;
                GUI.color = ink;
                int particles = critical ? 7 : label.Row == BattleNumberAtlas.BlueRow ? 4 : 5;
                for (int i = 0; i < particles; i++)
                {
                    int turn = Mathf.RoundToInt((i * 2.4f + frame.OffsetX * .17f) * BattleNumberAtlas.SparkAngles / Mathf.PI);
                    int tile = (turn % BattleNumberAtlas.SparkAngles + BattleNumberAtlas.SparkAngles) % BattleNumberAtlas.SparkAngles;
                    Rect uv = BattleNumberAtlas.Uv(BattleNumberAtlas.Spark(tile));
                    float angle = turn * Mathf.PI / BattleNumberAtlas.SparkAngles;
                    Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
                    float distance = 10 + (18 + i * 4) * travel;
                    Vector2 delta = direction * distance - Vector2.up * (9 * t);
                    float length = (i % 2 == 0 ? 24 : 17) * (1 - .67f * t) * scale;
                    Vector2 extent = Vector2.one * length;
                    GUI.DrawTextureWithTexCoords(new Rect(center + delta * scale - extent * .5f, extent),
                        _numberAtlas, uv, true);
                }
            }
        }
    }
}
