// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.GameSystems.Team
{
    using System;
    using Scene.SceneObjects.Common;

    public sealed partial class PlayerProgressManager
    {
        internal int AwardMechanismExperience(int actor, int percent)
        {
            const int maximumLevel = 99;
            ActorProgress progress = Get(actor);
            if (progress.Level >= maximumLevel)
                return 0;
            int interval = unchecked(MinimumExperience(progress.Level + 1) - MinimumExperience(progress.Level));
            int gained = ElementMechanismRules.ExperienceGain(interval, percent);
            if (gained < 0)
                return 0;
            progress.Experience = (int)Math.Min(int.MaxValue, (long)progress.Experience + gained);
            int previous = progress.Level;
            while (progress.Level < maximumLevel && progress.Experience >= MinimumExperience(progress.Level + 1))
                progress.Level++;
            if (progress.Level > previous)
            {
                InvalidateAttributes(progress);
                Array.Clear(progress.AttributeOverrides, 0, progress.AttributeOverrides.Length);
                LearnTechniquesForLevel(actor, progress);
            }
            return gained;
        }
    }
}
#endif
