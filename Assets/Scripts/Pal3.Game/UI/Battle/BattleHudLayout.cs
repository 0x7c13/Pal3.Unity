// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.BattleEditor
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Battle;
    using Battle.Presentation;
    using UnityEngine;

    public sealed class BattleHudLayout
    {
        internal const float StateCardContentWidth = 216f;
        internal const float StateCardHeight = 106f;
        internal const float ResultCardSize = 256f;
        // Native PAL3 CBDisplayChain.cpp:110-120 ShowTxt + gbunicodefont.cpp:278-346,477-495:
        // Unicode20 (20px on 800x600 reference canvas) uses the projected pointer point as the
        // text lower-left origin so glyphs extend right and up from the pointer.
        internal const int SelectedHealthFontSize = 20;
        internal const float SelectedHealthMinWidth = 20f;
        internal const float SelectedHealthCharWidth = 9f;
        internal const float SelectedHealthHeight = 24f;
        private const float SelectedSlotWidth = 24f;
        private const float HealthMargin = 8f;
        private const float HealthGap = 4f;
        internal const float SelectedStatusRowGap = 2f;

        // Exact check order from PAL3 combat/cbstagerole.cpp:1575-1723 ShowSpecState.
        // Speed precedes Luck here even though BattleState enum orders Luck before Speed.
        internal static readonly BattleState[] SelectedEnemyStatusOrder =
        {
            BattleState.AttackIncrease,
            BattleState.AttackDecrease,
            BattleState.DefenseIncrease,
            BattleState.DefenseDecrease,
            BattleState.SpeedIncrease,
            BattleState.SpeedDecrease,
            BattleState.LuckIncrease,
            BattleState.LuckDecrease,
            BattleState.Paralysis,
            BattleState.Seal,
            BattleState.Forbidden,
            BattleState.Sleep,
            BattleState.Chaos,
            BattleState.Madness,
            BattleState.Reflection,
            BattleState.Evade,
            BattleState.Barrier,
            BattleState.Invisible,
            BattleState.PoisonResist,
        };

        public readonly struct SelectedStatusIcon
        {
            public BattleState State
            {
                get;
            }

            public Rect Rect
            {
                get;
            }

            public SelectedStatusIcon(BattleState state, Rect rect)
            {
                State = state;
                Rect = rect;
            }
        }

        public readonly struct SelectedTargetLayout
        {
            public Rect HealthBounds
            {
                get;
            }

            public Rect NumberBounds => new(HealthBounds.x, HealthBounds.y, HealthBounds.width - SelectedSlotWidth, HealthBounds.height);

            public Rect SlotBounds => new(HealthBounds.xMax - SelectedSlotWidth, HealthBounds.y, SelectedHealthFontSize, HealthBounds.height);

            public Rect StatusBounds
            {
                get;
            }

            public int StatusCount
            {
                get;
            }

            public SelectedTargetLayout(Rect healthBounds, Rect statusBounds, int statusCount)
            {
                HealthBounds = healthBounds;
                StatusBounds = statusBounds;
                StatusCount = statusCount;
            }
        }

        public bool IsPal3A
        {
            get;
        }

        public float AttackSequenceX => IsPal3A ? 410 : 483;

        public float AttackSequenceY => IsPal3A ? 14 : 10;

        public float ListHeight => IsPal3A ? 226 : 206;

        public BattleHudLayout(string variant)
        {
            if (variant is not ("PAL3" or "PAL3A"))
                throw new ArgumentException("Unknown battle HUD variant.", nameof(variant));
            IsPal3A = variant == "PAL3A";
        }

        public static Rect ContentRect(Rect available)
        {
            float scale = Math.Max(0, Math.Min(available.width / 800, available.height / 600));
            Vector2 size = new(800 * scale, 600 * scale);
            return new Rect(available.center - size / 2, size);
        }

        public static Vector2 ToCanvas(Vector2 point, Rect content) => new((point.x - content.x) * 800 / content.width,
            (point.y - content.y) * 600 / content.height);

        public static Vector2 ToViewport(Vector2 point, Rect content) => new(content.x + point.x * content.width / 800,
            content.y + point.y * content.height / 600);

        public static bool Hit(Rect canvasRect, Vector2 point, Rect content) => content.width > 0 && content.height > 0 &&
            content.Contains(point) && canvasRect.Contains(ToCanvas(point, content));

        private static readonly float[] StateCardOffsets = { 0f, 207, 403, 600 };

        public static Rect StateCard(int index, int page = 0) =>
            new(StateCardOffsets[index - page * 4], 491, 200, StateCardHeight);

        internal Rect StatePortrait(Vector2 origin, bool sword, float scale = 1f) =>
            new(origin.x + (sword ? 43 : 33) * scale, origin.y + 14 * scale, 64 * scale, (IsPal3A ? 93 : 82) * scale);

        internal static Rect ResultCard(int index, int partyCount, double seconds)
        {
            float y = BattleResultStatistics.CardY(index, seconds);
            if (partyCount <= 4)
                return new Rect(index * 200, y, ResultCardSize, ResultCardSize);

            float size = 800f / partyCount;
            return new Rect(index * size, y * size / ResultCardSize, size, size);
        }

        public Vector2 AttackPortrait(int gauge, int castGauge, bool casting)
        {
            float x = AttackSequenceX - 3 - 20;
            x += casting ? 199 + Mathf.Clamp01(castGauge / (float)BattleSession.FullCastGauge) * 90 :
                Mathf.Clamp01(gauge / (float)BattleSession.FullGauge) * 197;
            return new Vector2(x, AttackSequenceY - 2);
        }

        public Vector2 AttackPortrait(BattleActorSnapshot actor)
        {
            if (actor == null)
                throw new ArgumentNullException(nameof(actor));
            return AttackPortrait(actor.Gauge, actor.CastGauge, actor.CastSlotActive);
        }

        // State cards are drawn on every GUI pass. Resolve the variant-specific
        // sprite names once, including the less frequently drawn command panels.
        private static readonly string[] Pal3Names = { "jingtian", "xuejian", "longkui", "zixuan", "changqing" };
        private static readonly string[] Pal3ANames = { "ngh", "wh", "px", "xx", "lyg" };

        private static readonly string[] Faces = Array.ConvertAll(Pal3Names, name => "state/" + name);
        private static readonly string[] FacesA = { "state/tx1", "state/tx2", "state/tx3", "state/tx4", "state/tx5" };
        private static readonly string[] Names = Array.ConvertAll(Faces, face => face + "name");
        private static readonly string[] NamesA = Array.ConvertAll(Pal3ANames, name => "state/wz_" + name);
        private static readonly string[] Lineup = Array.ConvertAll(Pal3Names, name => "control/Lineup/" + name);
        private static readonly string[] DisabledLineup = Array.ConvertAll(Lineup, face => face + "_d");
        private static readonly string[] LineupA = Array.ConvertAll(Pal3ANames, name => "control/Lineup/z" + name + "01");
        private static readonly string[] DisabledLineupA = Array.ConvertAll(Pal3ANames, name => "control/Lineup/z" + name + "02");
        private static readonly string[] AiNames = Array.ConvertAll(Pal3Names, name => "control/AI/" + name);
        private static readonly string[] AiNamesA = { "control/AI/w2", "control/AI/w3", "control/AI/w4", "control/AI/w5", "control/AI/w6" };

        public string StateFace(int identity) => (IsPal3A ? FacesA : Faces)[identity];

        public string StateName(int identity) => (IsPal3A ? NamesA : Names)[identity];

        public string FormationFace(int identity, bool disabled) => IsPal3A
            ? (disabled ? DisabledLineupA : LineupA)[identity]
            : (disabled ? DisabledLineup : Lineup)[identity];

        public string AiName(int identity) => (IsPal3A ? AiNamesA : AiNames)[identity];

        public string ProtectionFace(int identity) => IsPal3A ? identity switch
        {
            1 => "control/Protect/yhwh",
            2 => "control/Protect/yhpx",
            _ => null
        } : identity switch
        {
            1 => "control/Protect/xuejian",
            2 => "control/Protect/longkui",
            3 => "control/Protect/zixuan",
            _ => null
        };

        public static Vector2 FormationPosition(BattleSlot slot) => slot switch
        {
            BattleSlot.Water => new Vector2(104, 188),
            BattleSlot.Fire => new Vector2(46, 148),
            BattleSlot.Wind => new Vector2(136, 87),
            BattleSlot.Thunder => new Vector2(65, 87),
            BattleSlot.Earth => new Vector2(156, 148),
            BattleSlot.Center => new Vector2(104, 131),
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };

        // PAL3 CBUIPos.h and PAL3A released 0x5ebf5c..0x5ebfbc
        // publish the same status rectangles inside each native state card.
        public static Rect? StatusRect(BattleState state) => state switch
        {
            BattleState.AttackIncrease or BattleState.AttackDecrease => new Rect(15, 85, 22, 23),
            BattleState.DefenseIncrease or BattleState.DefenseDecrease => new Rect(39, 85, 22, 23),
            BattleState.SpeedIncrease or BattleState.SpeedDecrease => new Rect(63, 85, 22, 23),
            BattleState.LuckIncrease or BattleState.LuckDecrease => new Rect(87, 85, 22, 23),
            BattleState.Paralysis or BattleState.Seal or BattleState.Forbidden or BattleState.Sleep or BattleState.Chaos or BattleState.Madness => new Rect(111, 88, 16, 16),
            BattleState.Reflection => new Rect(111, 88, 20, 17),
            BattleState.Evade => new Rect(111, 88, 18, 18),
            BattleState.Barrier => new Rect(111, 88, 19, 17),
            BattleState.Invisible => new Rect(111, 88, 18, 17),
            BattleState.PoisonResist => new Rect(131, 88, 37, 17),
            _ => null
        };

        internal static bool IsVisibleStatus(BattleStatusSnapshot state) =>
            state != null &&
            state.LatentRounds == 0 &&
            (state.Permanent || state.RemainingRounds > 0);

        // Horizontal steps from PAL3 cbstagerole.cpp:1579-1715 ShowSpecState
        // (CB_UI_RS_DEFENCEINC_X - CB_UI_RS_ATTACKINC_X = 24, CB_UI_RS_IMMUNITY_X - CB_UI_RS_STABLE_X = 20).
        internal static float SelectedEnemyStatusAdvance(BattleState state) => state switch
        {
            BattleState.AttackIncrease or BattleState.AttackDecrease => 24f,
            BattleState.DefenseIncrease or BattleState.DefenseDecrease => 24f,
            BattleState.SpeedIncrease or BattleState.SpeedDecrease => 24f,
            BattleState.LuckIncrease or BattleState.LuckDecrease => 24f,
            BattleState.Paralysis or BattleState.Seal or BattleState.Forbidden or BattleState.Sleep or
                BattleState.Chaos or BattleState.Madness or BattleState.Reflection or BattleState.Evade or
                BattleState.Barrier or BattleState.Invisible => 20f,
            BattleState.PoisonResist => 37f,
            _ => 0f,
        };

        public static SelectedTargetLayout LayoutSelectedTarget(
            Vector2 canvasPoint,
            Vector2 canvasSize,
            string healthText,
            BattleActorSnapshot actor,
            List<SelectedStatusIcon> statusIcons,
            Vector2? measuredHealthSize = null,
            bool aboveMarker = false)
        {
            statusIcons?.Clear();

            float fallbackWidth = Math.Max(SelectedHealthMinWidth, (healthText?.Length ?? 0) * SelectedHealthCharWidth + 12f);
            float healthWidth = measuredHealthSize is { x: > 0f } measuredWidth
                ? Mathf.Ceil(measuredWidth.x) + 2f
                : fallbackWidth;
            healthWidth += SelectedSlotWidth;
            float healthHeight = measuredHealthSize is { y: > 0f } measuredHeight
                ? Math.Max(SelectedHealthHeight, Mathf.Ceil(measuredHeight.y))
                : SelectedHealthHeight;
            float rowWidth = 0f;
            float rowHeight = 0f;
            int statusCount = 0;

            if (actor != null && actor.Side == BattleSide.Enemy && actor.Alive &&
                actor.States != null && actor.States.Count > 0)
            {
                float offsetX = 0f;
                for (int i = 0; i < SelectedEnemyStatusOrder.Length; i++)
                {
                    BattleState state = SelectedEnemyStatusOrder[i];
                    if (!HasVisibleStatus(actor.States, state) || StatusRect(state) is not { } nativeRect)
                        continue;

                    statusIcons?.Add(new SelectedStatusIcon(state, new Rect(offsetX, 0f, nativeRect.width, nativeRect.height)));
                    rowWidth = Math.Max(rowWidth, offsetX + nativeRect.width);
                    rowHeight = Math.Max(rowHeight, nativeRect.height);
                    statusCount++;
                    offsetX += SelectedEnemyStatusAdvance(state);
                }
            }

            float totalHeight = healthHeight + (rowHeight > 0f ? SelectedStatusRowGap + rowHeight : 0f);
            float margin = aboveMarker ? HealthMargin : 0f;
            float top = aboveMarker ? canvasPoint.y - totalHeight - 18f : canvasPoint.y - healthHeight;
            float left = aboveMarker ? canvasPoint.x - healthWidth * .5f : canvasPoint.x;
            float healthY = Mathf.Clamp(top, margin, Math.Max(margin, canvasSize.y - totalHeight - margin));
            float rightLimit = Math.Max(margin, canvasSize.x - healthWidth - margin);
            float healthX = Mathf.Clamp(left, margin, rightLimit);
            Rect healthBounds = new(healthX, healthY, healthWidth, healthHeight);

            float rowLeft = aboveMarker ? healthBounds.center.x - rowWidth * .5f : healthBounds.x;
            if (statusCount == 0)
                return new SelectedTargetLayout(healthBounds, Rect.zero, 0);

            // Original ShowSpecState(nX, nY, true) starts below the HP text at nX;
            // clamp the row horizontally so multi-icon rows stay inside the right canvas edge.
            float statusX = Mathf.Clamp(rowLeft, margin, Math.Max(margin, canvasSize.x - rowWidth - margin));
            float statusY = healthBounds.yMax + SelectedStatusRowGap;
            if (statusIcons != null)
            {
                for (int i = 0; i < statusIcons.Count; i++)
                {
                    SelectedStatusIcon icon = statusIcons[i];
                    Rect rect = icon.Rect;
                    rect.x += statusX;
                    // Arrow tips extend above the lettering. Align the shorter text badges at the bottom.
                    rect.y += statusY + rowHeight - rect.height;
                    statusIcons[i] = new SelectedStatusIcon(icon.State, rect);
                }
            }

            return new SelectedTargetLayout(healthBounds, new Rect(statusX, statusY, rowWidth, rowHeight), statusCount);
        }

        // Reserve space from right to left, then place each label as close to its marker
        // as possible. Move HP, slot and status icons together, including identical enemies.
        internal static void ArrangeSelectedHealth(
            List<(SelectedTargetLayout Layout, string Text, BattleSlot Slot, int IconStart)> labels,
            List<SelectedStatusIcon> icons, float canvasWidth)
        {
            if (labels.Count < 2)
                return;

            labels.Sort(static (a, b) => a.Layout.HealthBounds.center.x.CompareTo(b.Layout.HealthBounds.center.x));
            Span<float> rightmost = stackalloc float[labels.Count];
            for (int i = labels.Count - 1; i >= 0; i--)
            {
                var layout = labels[i].Layout;
                float limit = Math.Min(canvasWidth - HealthMargin - HalfWidth(layout), layout.HealthBounds.xMax);
                for (int j = i + 1; j < labels.Count; j++)
                {
                    float gap = Separation(layout, labels[j].Layout);
                    if (gap > 0)
                        limit = Math.Min(limit, rightmost[j] - gap);
                }
                rightmost[i] = Math.Max(limit, HealthMargin + HalfWidth(layout));
            }

            for (int i = 0; i < labels.Count; i++)
            {
                var (layout, text, slot, start) = labels[i];
                Rect bounds = layout.HealthBounds;
                float center = Math.Min(bounds.center.x, rightmost[i]);
                for (int j = 0; j < i; j++)
                {
                    var other = labels[j].Layout;
                    float gap = Separation(other, layout);
                    if (gap > 0)
                        center = Math.Max(center, other.HealthBounds.center.x + gap);
                }
                center = Mathf.Clamp(center, HealthMargin + HalfWidth(layout), canvasWidth - HealthMargin - HalfWidth(layout));
                bounds.x = center - bounds.width * .5f;
                Rect row = layout.StatusBounds;
                if (layout.StatusCount > 0)
                {
                    float offset = center - row.center.x;
                    row.x += offset;
                    for (int j = start; j < start + layout.StatusCount; j++)
                    {
                        var icon = icons[j];
                        Rect rect = icon.Rect;
                        rect.x += offset;
                        icons[j] = new SelectedStatusIcon(icon.State, rect);
                    }
                }
                labels[i] = (new SelectedTargetLayout(bounds, row, layout.StatusCount), text, slot, start);
            }

            static float HalfWidth(SelectedTargetLayout target) => Math.Max(target.HealthBounds.width, target.StatusBounds.width) * .5f;

            // Only rows sharing vertical space need horizontal clearance.
            static float Separation(SelectedTargetLayout a, SelectedTargetLayout b) => Math.Max(
                Math.Max(Gap(a.HealthBounds, b.HealthBounds), Gap(a.StatusBounds, b.StatusBounds)),
                Math.Max(Gap(a.HealthBounds, b.StatusBounds), Gap(a.StatusBounds, b.HealthBounds)));

            static float Gap(Rect a, Rect b) => a.yMin < b.yMax && a.yMax > b.yMin ? (a.width + b.width) * .5f + HealthGap : 0f;
        }

        private static bool HasVisibleStatus(IReadOnlyList<BattleStatusSnapshot> states, BattleState target)
        {
            for (int i = 0; i < states.Count; i++)
            {
                BattleStatusSnapshot entry = states[i];
                if (entry != null && entry.State == target && IsVisibleStatus(entry))
                    return true;
            }

            return false;
        }

        public static float StatusLuminance(double seconds) => (200 + Mathf.RoundToInt(MathF.Sin((float)seconds * 12) * 50)) / 255f;

        public static Color FaceTint(BattleActorSnapshot actor, bool darkDead = true)
        {
            // The portrait indicates poisoning as soon as the status is applied.
            // Latency delays the damage tick, not the opportunity to cure it.
            bool Poisoned(BattleState poison)
            {
                for (int i = 0; i < actor.States.Count; i++)
                {
                    var state = actor.States[i];
                    if (state.State == poison && (state.Permanent || state.RemainingRounds > 0))
                        return true;
                }
                return false;
            }

            uint value = darkDead && actor.Hp <= 0 ? 0xff505050 :
                Poisoned(BattleState.PoisonWater) ? 0xff399aad :
                Poisoned(BattleState.PoisonFire) ? 0xffde7531 :
                Poisoned(BattleState.PoisonThunder) ? 0xffa466ea :
                Poisoned(BattleState.PoisonWind) ? 0xff52b66b :
                Poisoned(BattleState.PoisonEarth) ? 0xffd6ae5a : 0xffffffff;
            return new Color((value >> 16 & 255) / 255f, (value >> 8 & 255) / 255f, (value & 255) / 255f, 1);
        }
    }
}
