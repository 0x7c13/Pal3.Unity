// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle.Presentation
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    public readonly struct BattleNumberFrame
    {
        private readonly string _literal;
        private readonly string _prefix;
        private readonly string _suffix;
        private readonly int _value;

        // Only diagnostics and callers that explicitly request a string pay
        // for formatting it. The HUD uses a reusable buffer for all captions.
        public string Text => _literal ?? _prefix + _value.ToString(CultureInfo.InvariantCulture) + _suffix;

        public bool IsMiss => _literal == "MISS";

        public int WriteText(Span<char> destination)
        {
            if (_literal != null)
            {
                _literal.AsSpan().CopyTo(destination);
                return _literal.Length;
            }
            int offset = _prefix?.Length ?? 0;
            _prefix.AsSpan().CopyTo(destination);
            if (!_value.TryFormat(destination.Slice(offset), out int count, provider: CultureInfo.InvariantCulture))
                throw new ArgumentException("Number buffer is too small.", nameof(destination));
            _suffix.AsSpan().CopyTo(destination.Slice(offset + count));
            return offset + count + (_suffix?.Length ?? 0);
        }

        public BattleMovementPoint Position
        {
            get;
        }

        public (float X, float Y) Scatter
        {
            get;
        }

        public int OffsetX
        {
            get;
        }

        // Original labels stack below their anchor. The enhanced layout stacks
        // above it. Both move upward as the animation progresses.
        public int OffsetY => StackHeight - Rise;

        public int StackHeight
        {
            get;
        }

        public int Rise
        {
            get;
        }

        public uint Color
        {
            get;
        }

        public bool Critical
        {
            get;
        }

        public byte Alpha
        {
            get;
        }

        public string Target
        {
            get;
        }

        public float AgeSeconds
        {
            get;
        }

        public BattleNumberFrame(string text, BattleMovementPoint position, int offsetX, int offsetY, uint color, byte alpha, float ageSeconds = 0, string target = null)
        {
            _literal = text;
            _prefix = _suffix = null;
            _value = 0;
            Position = position;
            Scatter = default;
            OffsetX = offsetX;
            StackHeight = offsetY;
            Rise = 0;
            Color = color;
            Alpha = alpha;
            Critical = false;
            AgeSeconds = ageSeconds;
            Target = target;
        }

        internal BattleNumberFrame(BattleEvent entry, int x, int stack, int rise, uint color, byte alpha, float age, string guPrefix, string moneyUnit, (float X, float Y) scatter)
            : this(entry.NumberIsMiss ? "MISS" : null, entry.NumberPosition, x, stack, color, alpha, age, entry.Target)
        {
            Rise = rise;
            Critical = entry.Critical;
            Scatter = scatter;
            _value = entry.RequestedDelta;
            _prefix = entry.Resource == 16 ? guPrefix : null;
            _suffix = entry.Resource == 10 ? moneyUnit : null;
        }
    }

    // A read-only projection of published number activations. It owns neither
    // battle tasks nor random draws, and survives batched stepping and replay.
    public sealed class BattleNumberProjection
    {
        private struct Number
        {
            public BattleEvent Event;
            public int Stack;
            public (float X, float Y) Scatter;
            public bool InCombo;
        }

        private struct Stack
        {
            public long Tick;
            public float Height;
        }

        private readonly List<Number> _numbers = new(32);
        private readonly Dictionary<string, Stack> _stacks = new(12, StringComparer.Ordinal);
        private readonly string _guPrefix;
        private readonly string _moneyUnit;
        private int _eventCursor;
        private long _tick;

        public BattleNumberProjection(string guName = "蛊", string moneyUnit = "文钱")
        {
            _guPrefix = guName + " ";
            _moneyUnit = moneyUnit;
        }

        public void Synchronize(IReadOnlyList<BattleEvent> events, long simulationTick)
        {
            if (events == null)
                throw new ArgumentNullException(nameof(events));
            if (simulationTick < _tick || events.Count < _eventCursor)
                Clear();
            for (; _eventCursor < events.Count; _eventCursor++)
            {
                BattleEvent entry = events[_eventCursor];
                if (entry.Kind != BattleEventKind.NumberShown)
                    continue;
                // Replay may deliver many ticks at once. Expire old labels before
                // each new tick so they never crowd live hits out of the scatter window.
                AdvanceTo(entry.NumberActivationTick);
                int stack = 16;
                if (!entry.NumberIsMiss)
                {
                    if (!_stacks.TryGetValue(entry.Target, out Stack state))
                        state.Tick = entry.NumberActivationTick;
                    // The native stage decays once before each simulation pass.
                    // The loop is bounded by the 160-pixel reset and zero floor.
                    for (long tick = state.Tick; tick < entry.NumberActivationTick && state.Height > 0; tick++)
                        state.Height = state.Height > 160 ? 160 : Math.Max(0, state.Height - .6f);
                    state.Tick = entry.NumberActivationTick;
                    state.Height += 10;
                    _stacks[entry.Target] = state;
                    stack = Round(state.Height);
                }
                if (Expired(entry, BattleStageScheduler.TimeAt(_tick)))
                    continue;
                var number = new Number { Event = entry, Stack = stack };
                if (IsDamage(entry))
                    number.Scatter = ChooseScatter(entry, out number.InCombo);
                _numbers.Add(number);
            }
            AdvanceTo(simulationTick);
        }

        private static bool Expired(BattleEvent entry, float now) =>
            (double)now - entry.NumberStartedTime > entry.DurationSeconds;

        private void AdvanceTo(long simulationTick)
        {
            if (simulationTick <= _tick)
                return;
            _tick = simulationTick;
            if (_numbers.Count == 0)
                return;

            // Compact in publication order. A capturing RemoveAll predicate
            // would allocate even on ticks where no number is visible.
            float now = BattleStageScheduler.TimeAt(simulationTick);
            int kept = 0;
            for (int i = 0; i < _numbers.Count; i++)
            {
                Number number = _numbers[i];
                if (Expired(number.Event, now))
                    continue;
                if (kept != i)
                    _numbers[kept] = number;
                kept++;
            }
            if (kept < _numbers.Count)
                _numbers.RemoveRange(kept, _numbers.Count - kept);
        }

        private static bool IsDamage(BattleEvent entry) =>
            !entry.NumberIsMiss && !entry.NumberIsRecovery && entry.Resource is not (1 or 2 or 10 or 16);

        // Pick a stable offset at activation, without consuming any gameplay randomness.
        // Prefer some separation from recent hits while allowing the glyphs to overlap.
        private (float X, float Y) ChooseScatter(BattleEvent entry, out bool inCombo)
        {
            uint seed = unchecked(entry.RandomState ^ (uint)(_eventCursor + 1) * 0x9e3779b9u);
            const int window = 12;
            Span<(float X, float Y)> nearby = stackalloc (float, float)[window];
            int count = 0;
            float now = BattleStageScheduler.TimeAt(_tick);
            int firstNearby = _numbers.Count - window;
            // Once grouped, keep the offset even when the other hits fade first.
            inCombo = false;
            if (AlphaAt(entry, now, out _, out _) == 0)
                return default;
            for (int i = _numbers.Count - 1; i >= 0; i--)
            {
                if (inCombo && i < firstNearby)
                    break;
                Number other = _numbers[i];
                if (other.Event.Target != entry.Target || !IsDamage(other.Event) || AlphaAt(other.Event, now, out _, out _) == 0)
                    continue;
                inCombo = true;
                if (!other.InCombo)
                {
                    other.InCombo = true;
                    _numbers[i] = other;
                }
                if (i >= firstNearby)
                    nearby[count++] = other.Scatter;
            }

            float bestDistance = -1;
            (float X, float Y) best = default;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                seed = unchecked(seed * 1664525u + 1013904223u);
                float x = (seed >> 16) / 32767.5f - 1;
                float y = (seed & 65535) / 32767.5f - 1;
                float nearest = float.MaxValue;
                for (int i = 0; i < count; i++)
                {
                    float dx = x - nearby[i].X;
                    float dy = y - nearby[i].Y;
                    nearest = Math.Min(nearest, dx * dx + dy * dy);
                }
                if (nearest > bestDistance)
                {
                    best = (x, y);
                    bestDistance = nearest;
                }
                if (nearest == float.MaxValue)
                    break;
            }
            return best;
        }

        public IReadOnlyList<BattleNumberFrame> Sample()
        {
            var result = new List<BattleNumberFrame>(_numbers.Count);
            SampleInto(result);
            return result;
        }

        public void SampleInto(List<BattleNumberFrame> result)
        {
            result.Clear();
            float now = BattleStageScheduler.TimeAt(_tick);
            foreach (Number number in _numbers)
            {
                BattleEvent entry = number.Event;
                byte alpha = AlphaAt(entry, now, out double elapsed, out double ratio);
                int rise = Round((float)(entry.NumberIsMiss ? ratio * 32 : elapsed * 30));
                bool cost = entry.Resource is 10 or 16;
                uint color = entry.NumberIsMiss || cost ? 0x32ffffu : entry.Resource switch
                {
                    1 => 0xfbe0a2u,
                    2 => 0xfaa8d5u,
                    _ => entry.NumberIsRecovery ? 0x00ff00u : 0x3232ffu
                };
                result.Add(new BattleNumberFrame(entry,
                    entry.NumberOffset - (cost ? 32 : 16), number.Stack, rise, color, alpha, (float)elapsed, _guPrefix, _moneyUnit, number.InCombo ? number.Scatter : default));
            }
        }

        private static byte AlphaAt(BattleEvent entry, float now, out double elapsed, out double ratio)
        {
            elapsed = Math.Max(0, (double)now - entry.NumberStartedTime);
            ratio = entry.DurationSeconds > 0 ? Math.Min(1, elapsed / entry.DurationSeconds) : 1;
            return (byte)Math.Clamp(Round((float)((1 - ratio) * 255)), 0, 255);
        }

        private static int Round(float value) => (int)Math.Round(value, MidpointRounding.ToEven);

        public void Clear()
        {
            _numbers.Clear();
            _stacks.Clear();
            _eventCursor = 0;
            _tick = 0;
        }
    }
}
