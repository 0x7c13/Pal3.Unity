// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text.RegularExpressions;
    using Newtonsoft.Json;
    using UnityEngine.Scripting;

    [Preserve]
    internal sealed class PawnshopState
    {
        public int Investment;
        // Historical amount only. The global script variable authorizes the next payment.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public int LastDividend;
        public int Manage;
        public int Period = 1;
        public int Accrual = 1;
        public int Unhock = 1;
        public Dictionary<int, List<int>> Stock = new();
        // Kept for migration of early phase-five checkpoints; new purchases are per policy.
        public HashSet<int> Bought = new();
        public Dictionary<int, HashSet<int>> Purchased = new();
        public Dictionary<int, List<int>> Visible = new();

        internal const int GradeCost = 125000;
        internal const int MaximumInvestment = GradeCost * 4;

        internal static int LevelFor(int investment) => Math.Min(4, investment / GradeCost);

        internal int Level => LevelFor(Investment);

        internal bool IsValid() => Investment is >= 0 and <= MaximumInvestment && LastDividend >= 0 && Manage is >= 0 and <= 3 &&
            Period is >= 0 and <= 2 && Accrual is >= 0 and <= 2 && Unhock is >= 0 and <= 2 &&
            Stock != null && Stock.All(pair => pair.Key is >= 0 and <= 3 && pair.Value != null &&
                pair.Value.Count <= 50 && pair.Value.Count == pair.Value.Distinct().Count()) && Bought != null && Purchased != null && Visible != null &&
            Purchased.All(pair => pair.Key is >= 0 and <= 3 && pair.Value != null && Stock.TryGetValue(pair.Key, out var stock) && pair.Value.IsSubsetOf(stock)) &&
            Visible.All(pair => pair.Key is >= 0 and <= 3 && pair.Value != null && pair.Value.Distinct().Count() == pair.Value.Count &&
                Stock.TryGetValue(pair.Key, out var stock) && pair.Value.All(stock.Contains));

        internal PawnshopState Copy() => new()
        {
            Investment = Investment,
            LastDividend = LastDividend,
            Manage = Manage,
            Period = Period,
            Accrual = Accrual,
            Unhock = Unhock,
            Stock = Stock.ToDictionary(pair => pair.Key, pair => new List<int>(pair.Value)),
            Bought = new HashSet<int>(Bought),
            Purchased = Purchased.ToDictionary(pair => pair.Key, pair => new HashSet<int>(pair.Value)),
            Visible = Visible.ToDictionary(pair => pair.Key, pair => new List<int>(pair.Value)),
        };
    }

    internal sealed class PawnshopRules
    {
        private static readonly string[] Modes = { "ANY", "CATHOLICON", "CHANDLERY", "JEWELLERY" };
        private readonly Dictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);

        internal static int ModeCount => Modes.Length;

        internal PawnshopRules(string text)
        {
            string level = null, section = null;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Split(';')[0].Trim();
                if (Regex.IsMatch(line, @"^HL_[EDCBA]$"))
                {
                    level = line;
                    section = null;
                }
                else if (Modes.Contains(line) || Modes.Any(mode => line == "DIVIDEND_" + mode))
                    section = line;
                else if (line is "&" or "*")
                    section = null;
                else if (level != null && Regex.Match(line, @"^(\w+)\s*\$([^&]+)&") is { Success: true } field &&
                    double.TryParse(field.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                {
                    _values[$"{level}/{section}/{field.Groups[1].Value}"] = value;
                }
            }
        }

        internal double Get(int level, string key, string section = null) =>
            _values.GetValueOrDefault($"HL_{"EDCBA"[level]}/{section}/{key}");

        internal int Dividend(PawnshopState state)
        {
            int basis = global::Pal3.Battle.BattleBasicRules.Round(state.Investment * (float)Get(state.Level, "BaseDividend"));
            string[] adjustment = { "hi", "mi", "lo" };
            string section = "DIVIDEND_" + Modes[state.Manage];
            double weight = Get(state.Level, adjustment[state.Period] + "_PeriodPlus", section) +
                Get(state.Level, adjustment[state.Accrual] + "_AccrualPlus", section) +
                Get(state.Level, adjustment[state.Unhock] + "_UnHockPlus", section);
            return (int)(basis * (1 + weight));
        }

        internal double Proportion(int level, int manage, int kind) => Get(level,
            new[] { "RESUME", "ATTACK", "ANCIENT" }[kind], Modes[manage]);
    }
}
#endif
