// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Special
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text.RegularExpressions;

    internal sealed class TitleAchievementFacts
    {
        internal int[] Levels = new int[5];
        internal int[][] BaseVitals = Enumerable.Range(0, 5).Select(_ => new int[3]).ToArray();
        internal int Money;
        internal int[] NativeFavor = new int[4];
        internal int CollectedItemKinds;
        internal int CollectibleItemKinds;
        internal bool AllCrafted;
        internal double PlayTimeSeconds;
        internal int EligibleSpells;
        // Count the owned matching spell prefix before native's first raw-level
        // < 3 break; it does not subsequently veto a sufficient prefix count.
        internal int MasteredSpells;
    }

    // Native 403D86/403FEA/404091. Storage and event collection are separate:
    // loading a title item never reconstructs its counters or achievement bits.
    internal sealed class TitleAchievementRules
    {
        internal const int CollectionReward = 8159;

        private static readonly int[] TitleItems =
        {
            0, 6601, 6604, 6605, 6606, 6607, 6608, 6609,
            6610, 6610, 6610, 6610, 6610, 6611, 6611, 6611,
            6611, 6611, 6612, 6618, 6619, 6620, 6623, 6624,
            6625, 6626, 6627, 6617, 0, 6630, 6631, 6632,
            6633, 6634, 6635, 6636, 6637, 6638, 6602, 6603,
            6613, 6614, 6615, 6616, 6621, 6622, 6628, 6629,
        };

        private readonly int[] _parameters;

        private TitleAchievementRules(int[] parameters) => _parameters = parameters;

        internal static TitleAchievementRules Parse(string text)
        {
            var parameters = new List<int>();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Split(';')[0];
                foreach (Match value in Regex.Matches(line, @"\$\s*([+-]?\d+)\s*&"))
                {
                    if (!int.TryParse(value.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) || number < 0)
                        throw new InvalidDataException("Invalid NameSys parameter.");
                    parameters.Add(number);
                }
            }
            if (parameters.Count != 37)
                throw new InvalidDataException("NameSys requires 27 event parameters and 10 derived parameters.");
            return new TitleAchievementRules(parameters.ToArray());
        }

        internal static int ItemForTitle(int index) => TitleItems[index];

        internal int EventThreshold(int index) => _parameters[index - 1];

        internal static bool HasTitle(TitleAchievementProgress progress, int index) => (progress.MainFlags & (1UL << index)) != 0;

        internal int Increment(TitleAchievementProgress progress, int index)
        {
            if (index is < 1 or > 27)
                throw new ArgumentOutOfRangeException(nameof(index));
            if (HasTitle(progress, index))
                return 0;
            // Native INC keeps the signed Int32 bit pattern, including imported
            // counters outside ordinary gameplay's threshold range.
            progress.Counters[index] = unchecked(progress.Counters[index] + 1);
            bool earned = index == 27 || (index is >= 8 and <= 12
                ? progress.Counters[index] == EventThreshold(index)
                : progress.Counters[index] >= EventThreshold(index));
            if (!earned)
                return 0;
            progress.MainFlags |= TitleMask(index);
            return Award(progress, index);
        }

        internal static ulong TitleMask(int index) => index switch
        {
            >= 8 and <= 12 => 0x1FUL << 8,
            >= 13 and <= 17 => 0x1FUL << 13,
            _ => 1UL << index,
        };

        internal static void ResetCounter(TitleAchievementProgress progress, int index)
        {
            if (index is < 1 or > 27)
                throw new ArgumentOutOfRangeException(nameof(index));
            progress.Counters[index] = 0;
        }

        internal static int RecordCombinedAttack(TitleAchievementProgress progress, int index)
        {
            if (index is < 0 or >= 10)
                throw new ArgumentOutOfRangeException(nameof(index));
            if ((progress.CombinedAttackFlags & (1U << index)) != 0)
                return 0;
            progress.CombinedAttackFlags |= 1U << index;
            // Native bitset::count includes retained padding bits. Do not
            // normalize an imported record into a different achievement state.
            return !HasTitle(progress, 29) && CountBits(progress.CombinedAttackFlags) == 10 ? Award(progress, 29) : 0;
        }

        internal IReadOnlyList<int> Evaluate(TitleAchievementProgress progress, TitleAchievementFacts facts)
        {
            var items = new List<int>();
            void Grant(int index, bool condition)
            {
                if (!HasTitle(progress, index) && condition)
                    items.Add(Award(progress, index));
            }

            Grant(38, facts.Levels.All(level => unchecked((uint)level) >= (uint)_parameters[27]));
            Grant(39, facts.Levels.All(level => unchecked((uint)level) >= (uint)_parameters[28]) &&
                facts.BaseVitals.All(values => values.All(value => unchecked((uint)value) >= (uint)_parameters[29])));
            Grant(40, unchecked((uint)facts.Money) >= (uint)_parameters[30]);
            Grant(41, unchecked((uint)facts.NativeFavor[0]) > (uint)_parameters[31] &&
                unchecked((uint)facts.NativeFavor[1]) > (uint)_parameters[31]);
            Grant(42, facts.NativeFavor.All(value => unchecked((uint)value) >= (uint)_parameters[32]));
            Grant(43, unchecked((uint)facts.NativeFavor[0]) < (uint)_parameters[33] &&
                unchecked((uint)facts.NativeFavor[1]) < (uint)_parameters[33]);
            // Native FCOM/JA accepts the unordered result too (e.g. a zero
            // denominator in altered resources), so preserve that comparison.
            bool collection = !HasTitle(progress, 44) &&
                !(_parameters[34] > 100.0 * facts.CollectedItemKinds / facts.CollectibleItemKinds);
            Grant(44, collection);
            if (collection)
                items.Add(CollectionReward);
            Grant(45, facts.AllCrafted);
            // Native truncates to Int64, then CDQ discards the high word before
            // signed IDIV; its final threshold comparison is unsigned.
            long nativeSeconds = facts.PlayTimeSeconds >= -9223372036854775808d && facts.PlayTimeSeconds < 9223372036854775808d
                ? (long)facts.PlayTimeSeconds : long.MinValue;
            uint nativeHours = unchecked((uint)(unchecked((int)nativeSeconds) / 3600));
            Grant(46, nativeHours >= (uint)_parameters[36]);
            Grant(47, facts.MasteredSpells >= facts.EligibleSpells);

            EvaluateDerived(progress, items.Add);
            return items;
        }

        internal static void EvaluateDerived(TitleAchievementProgress progress, Action<int> awardItem)
        {
            void Grant(int index, bool condition)
            {
                if (!HasTitle(progress, index) && condition)
                    awardItem(Award(progress, index));
            }

            // Native evaluates these after the direct rules, in ascending order;
            // one visit can grant several titles and the final one owns Latest.
            Grant(30, HasTitle(progress, 2) && HasTitle(progress, 3));
            Grant(31, HasTitle(progress, 4) && HasTitle(progress, 5));
            Grant(32, HasTitle(progress, 6) && HasTitle(progress, 7));
            Grant(33, HasTitle(progress, 8) && HasTitle(progress, 13) && HasTitle(progress, 18));
            Grant(34, HasTitle(progress, 40) && HasTitle(progress, 45) && HasTitle(progress, 44));
            Grant(35, HasTitle(progress, 25) && HasTitle(progress, 41) && HasTitle(progress, 42));
            Grant(36, HasTitle(progress, 26) && HasTitle(progress, 1) && HasTitle(progress, 46));
            Grant(37, HasTitle(progress, 22) && HasTitle(progress, 27) && HasTitle(progress, 23) && HasTitle(progress, 24));

            if (CountBits(progress.MainFlags) == 46 && !HasTitle(progress, 0) && !HasTitle(progress, 28))
                progress.GoldenStatue = 0x10;
        }

        private static int Award(TitleAchievementProgress progress, int index)
        {
            progress.MainFlags |= 1UL << index;
            progress.LatestTitleIndex = index;
            return ItemForTitle(index);
        }

        private static int CountBits(ulong bits)
        {
            int count = 0;
            while (bits != 0)
            {
                bits &= bits - 1;
                count++;
            }
            return count;
        }
    }
}
#endif
