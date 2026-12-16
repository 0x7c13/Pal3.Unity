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
            internal bool Damage;
            internal bool Enemy;
            internal bool Sparks;
            internal float Width;
        }

        internal struct NumberGroup
        {
            internal string Target;
            internal Vector2 Anchor;
            internal Rect Bounds;
            internal int Count;
            internal bool Damage;
            internal bool Scattered;
        }

        private static float DamageSize(bool enemy, float pop) =>
            enemy ? 1.19f * (1 + .05f * pop) : 1.24f * (1 + .06f * pop);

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
            // The newest hit owns the group's position. Older hits share its
            // rise instead of each displacing every other number by one line.
            for (int i = _numberSamples.Count - 1; i >= 0; i--)
            {
                BattleNumberFrame frame = _numberSamples[i];
                if (frame.Alpha == 0 ||
                    !View.Project(BattleAnimationCatalog.UnityPosition(frame.Position), context.Viewport, out Vector2 point))
                    continue;
                if (enhanced && !context.Viewport.Contains(point))
                    continue;
                point -= context.SafeRect.position;
                bool damage = enhanced && frame.Color == 0x3232ffu;
                bool enemy = damage && frame.Target != null && _actors.TryGetValue(frame.Target, out ActorView actor)
                    && actor.Actor.Side == BattleSide.Enemy;
                ReadOnlySpan<char> text = buffer.Slice(0, frame.WriteText(buffer));
                Rect bounds = NumberBounds(frame, point, scale, text);
                if (damage)
                {
                    float peak = DamageSize(enemy, 1);
                    float width = text.Length * 12 + 2;
                    bounds.size = new Vector2(width, 20) * (peak * scale);
                    float lift = 44f + frame.AgeSeconds * 30f + 5f * Mathf.Clamp01(frame.AgeSeconds * 5f);
                    bounds.center = point + new Vector2(frame.OffsetX * .6f, -lift) * scale;
                }
                else if (enhanced)
                {
                    bounds.size *= 1.05f;
                    bounds.center = point + CaptionOffset(frame) * scale;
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
                _numberLabels.Add(new NumberLabel
                {
                    Frame = frame,
                    Anchor = point,
                    Group = index,
                    Depth = group.Count,
                    Enemy = enemy,
                    Damage = damage,
                    Sparks = damage && text[0] == '-',
                    Width = bounds.width
                });
                group.Count++;
                group.Scattered |= damage && frame.Scatter != default;
                if (bounds.width > group.Bounds.width)
                {
                    float center = group.Bounds.center.x;
                    group.Bounds.width = bounds.width;
                    group.Bounds.center = new Vector2(center, group.Bounds.center.y);
                }
                _numberGroups[index] = group;
            }

            if (!enhanced)
                return;
            for (int i = 0; i < _numberGroups.Count; i++)
            {
                NumberGroup group = _numberGroups[i];
                group.Bounds = PlaceNumber(ComboBounds(group.Bounds, group.Scattered), group.Anchor, safe, scale, _numberGroups, i);
                _numberGroups[i] = group;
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

        internal static Rect PlaceNumber(Rect bounds, Vector2 anchor, Rect safe, float scale, List<NumberGroup> placed, int count)
        {
            float gap = 3 * scale;
            bounds.x = Mathf.Clamp(bounds.x, gap, safe.width - bounds.width - gap);
            float margin = 8 * scale;
            bounds.y = Mathf.Clamp(bounds.y, margin, safe.height - bounds.height - margin);
            // Keep nearby targets in separate columns. Compare the frozen hit
            // anchors, so rising or shrinking digits cannot swap the columns.
            for (int j = 0; j < count; j++)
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

            // Select the stacking direction before applying the animated rise.
            // A row near the top must never jump to the opposite side mid-flight.
            bool stackBelow = anchor.y < 180 * scale;
            Rect original = bounds;
            for (int pass = 0; pass < 2; pass++)
            {
                bounds = original;
                // Each collision moves past at least one more occupied row.
                for (int i = 0; i < count; i++)
                {
                    Rect occupied = placed[i].Bounds;
                    if (!bounds.Overlaps(occupied))
                        continue;
                    bounds.y = stackBelow ? occupied.yMax + gap : occupied.yMin - gap - bounds.height;
                    if (bounds.yMin < gap || bounds.yMax > safe.height - gap)
                        break;
                    i = -1;
                }
                if (bounds.yMin >= gap && bounds.yMax <= safe.height - gap)
                    return bounds;
                stackBelow = !stackBelow;
            }
            return original;
        }

        private static Color32 ColorOf(uint rgb) => new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        private void DrawNumberLabels(float scale)
        {
            Span<char> buffer = stackalloc char[CaptionCapacity];
            for (int i = _numberLabels.Count - 1; i >= 0; i--)
            {
                NumberLabel label = _numberLabels[i];
                BattleNumberFrame frame = label.Frame;
                NumberGroup group = _numberGroups[label.Group];
                Vector2 center = ComboCenter(group.Bounds, group.Scattered ? frame.Scatter : default);
                ReadOnlySpan<char> text = buffer.Slice(0, frame.WriteText(buffer));
                int row = 0;
                float height;
                float width;
                if (label.Damage)
                {
                    row = label.Enemy ? 2 : 1;
                    float pop = 1 - Mathf.Clamp01(frame.AgeSeconds / .2f);
                    float size = DamageSize(label.Enemy, pop * pop) * scale;
                    if (label.Depth > 0)
                        size *= .87f;
                    height = 20 * size;
                    width = text.Length * 12 * size;
                    float opacity = Mathf.SmoothStep(0, 1, frame.Alpha / 120f);
                    GUI.color = new Color(1, 1, 1, opacity);
                }
                else
                {
                    height = group.Bounds.height;
                    width = label.Width;
                    Color32 ink = ColorOf(BattleDamageNumberColors.Resolve(frame.Color, DamageNumberColorMode));
                    ink.a = frame.Alpha;
                    GUI.color = ink;
                }
                float cursor = center.x - width * .5f;
                foreach (char c in text)
                {
                    float advance = c < 128 ? height * (label.Damage ? .6f : .5f) : height;
                    if (c != ' ')
                    {
                        RectInt cell = BattleNumberAtlas.Glyph(c, row);
                        float w = cell.width * height / BattleNumberAtlas.Em;
                        float h = cell.height * height / BattleNumberAtlas.Em;
                        Rect dest = new(cursor + (advance - w) * .5f, center.y - h * .5f, w, h);
                        GUI.DrawTextureWithTexCoords(dest, _numberAtlas, BattleNumberAtlas.Uv(cell), true);
                    }
                    cursor += advance;
                }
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
                if (!label.Sparks || frame.AgeSeconds >= ImpactDuration)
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
                Color ink = label.Enemy ? ColorOf(0xffe8a1u) : ColorOf(0xb1ddffu);
                ink.a = fade;
                GUI.color = ink;
                int particles = label.Enemy ? 5 : 4;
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
                if (_impactCenters.Count == maxBursts)
                    break;
            }
        }
    }
}
