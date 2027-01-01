// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Battle
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public static class BattleResultStatistics
    {
        // Both shipped UI callbacks publish float task time, retain the
        // gravity product through x87 and truncate the final MoveWindow pixel.
        public static int CardY(int column, double seconds)
        {
            if (column < 0 || column > 4 || !double.IsFinite(seconds) || seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            float now = (float)seconds;
            float start = column * .08f;
            if (now <= start)
                return -256;
            double elapsed = (double)now - start;
            return (int)Math.Min(0, elapsed * elapsed * 1500d - 256d);
        }

        public static IReadOnlyList<int> MagicUseCounts(string variant, BattleDefinitions definitions, int identity, IReadOnlyList<BattleSkillSnapshot> skills)
        {
            IReadOnlyList<BattleMagicSlot> slots = BattleMagicSlots.Capture(variant, definitions, identity, skills);
            return Array.AsReadOnly(Enumerable.Range(0, 6).Select(group => slots.Where(slot => slot.Group == group)
                .Sum(slot => skills.FirstOrDefault(skill => skill.Id == slot.SkillId)?.Uses ?? 0)).ToArray());
        }

        // Reserve a short full-bar hold for every crossed level. Keep all segments
        // inside the statistics step, including the partial bar after the last level.
        public static (int Level, int Gained, int Remaining, float Fill, float Flash) ExperienceBar(
            IReadOnlyList<int> thresholds, int startLevel, int endLevel, int initial, int gain, float progress)
        {
            const int cap = 99;
            const float fillTime = .76f;
            float t = Math.Clamp(progress, 0, 1);
            int rises = endLevel - startLevel;
            float phase = t * (rises + 1);
            int segment = Math.Min((int)phase, rises);
            int level = startLevel + segment;
            float local = phase - segment;
            bool crossing = level < endLevel;
            float fraction = Math.Min(1, local / (crossing ? fillTime : 1));
            float eased = fraction * fraction * (3 - 2 * fraction);
            if (thresholds == null || thresholds.Count <= level)
                return (level, t >= 1 ? gain : Experience(gain, 2 * t), -1, 0, 0);

            int floor = thresholds[level];
            int from = segment == 0 ? initial : Math.Max(initial, floor);
            // As on the party screen, 99 is the last level with a real table entry.
            bool capped = level >= cap || level + 1 == thresholds.Count;
            int next = capped ? floor : thresholds[level + 1];
            float flash = crossing && local >= fillTime ? (1 - local) / (1 - fillTime) : 0;
            // Field rewards can fill a level before battle applies the level-up.
            // Show that full bar without counting previously earned EXP as a loss.
            if (crossing && initial >= next)
                return (level, 0, 0, 1, flash);

            int target = crossing ? next : initial + gain;
            int current = fraction >= 1 ? target : from + Experience(target - from, 2 * eased);
            if (capped)
                return (level, current - initial, 0, 1, 0);
            // Interpolate the strip independently of the rounded counter. Even a
            // single point of experience should move it smoothly at low levels.
            float earned = from - floor + (target - from) * eased;
            float fill = next > floor ? Math.Clamp(earned / (next - floor), 0, 1) : 1;
            if (crossing && fraction < 1)
                current = Math.Min(current, next - 1);
            return (level, current - initial, Math.Max(0, next - current), fill, flash);
        }

        // Native reward accumulation can wrap to a negative signed int32 gain.
        // Animate that committed value without changing the settlement result.
        public static int Experience(int gained, double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0)
                throw new ArgumentOutOfRangeException(nameof(seconds));
            float ratio = Math.Clamp((float)seconds / 2f, 0, 1);
            return BattleBasicRules.Round(gained * ratio);
        }
    }
}
