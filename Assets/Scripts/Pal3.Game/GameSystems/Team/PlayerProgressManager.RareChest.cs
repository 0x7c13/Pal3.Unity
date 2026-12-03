// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Team
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    public sealed partial class PlayerProgressManager
    {
        internal readonly struct RareChestExperience
        {
            internal readonly int Gained, PreviousLevel, Level;
            internal readonly RareChestLevel PendingLevel;

            internal RareChestExperience(int gained, int previousLevel, int level, RareChestLevel pendingLevel)
            {
                Gained = gained;
                PreviousLevel = previousLevel;
                Level = level;
                PendingLevel = pendingLevel;
            }
        }

        // A scene callback holds this exact award, never just an actor/level
        // pair that could refer to a replacement actor after loading a save.
        internal sealed class RareChestLevel
        {
            internal readonly int Actor, Level;
            internal readonly ActorProgress Progress;

            internal RareChestLevel(int actor, int level, ActorProgress progress)
            {
                Actor = actor;
                Level = level;
                Progress = progress;
            }
        }

        private readonly Dictionary<int, RareChestLevel> _pendingRareChestLevels = new();

        // Award first; original4330CA applies the level/attributes later.
        internal RareChestExperience AwardRareChestExperience(int actor)
        {
            ActorProgress progress = Get(actor);
            int previous = progress.Level;
            // Preserve old attribute values until the delayed native refresh.
            _ = MaximumAttributes(actor, progress);
            int gained = previous * 50;
            progress.Experience = (int)Math.Min(int.MaxValue, (long)progress.Experience + gained);
            int next = previous;
            for (int level = previous + 1; level < MaximumLevel; level++)
                if (progress.Experience >= MinimumExperience(level))
                    next = level;
            // The original reward caller writes the new level before queuing
            // its two delayed callbacks; the attribute refresh is separate.
            progress.Level = next;
            RareChestLevel pending = null;
            if (next > previous)
                _pendingRareChestLevels[actor] = pending = new RareChestLevel(actor, next, progress);
            return new RareChestExperience(gained, previous, next, pending);
        }

        internal int[] ApplyRareChestLevel(RareChestLevel pending)
        {
            if (pending == null || !_pendingRareChestLevels.TryGetValue(pending.Actor, out var current) ||
                !ReferenceEquals(current, pending))
                return Array.Empty<int>();
            _pendingRareChestLevels.Remove(pending.Actor);
            if (!_progress.TryGetValue(pending.Actor, out ActorProgress progress) ||
                !ReferenceEquals(progress, pending.Progress) || progress.Level != pending.Level)
                return Array.Empty<int>();
            int[] before = progress.SkillUses.Keys.ToArray();
            InvalidateAttributes(progress);
            Array.Clear(progress.AttributeOverrides, 0, progress.AttributeOverrides.Length);
            LearnTechniquesForLevel(pending.Actor, progress);
            return progress.SkillUses.Keys.Except(before).ToArray();
        }

        internal void FlushPendingRareChestLevels()
        {
            foreach (RareChestLevel pending in _pendingRareChestLevels.Values.ToArray())
                ApplyRareChestLevel(pending);
        }

        internal void FlushPendingRareChestLevel(int actorId)
        {
            if (_pendingRareChestLevels.TryGetValue(actorId, out RareChestLevel pending))
                ApplyRareChestLevel(pending);
        }

        internal string RareChestSkillName(int skill) => _skills[skill].Name;
    }
}
#endif
