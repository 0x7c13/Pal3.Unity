// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Core.Contract.Constants;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using Dev;
    using GameSystems.Team;
    using NUnit.Framework;
    using global::Pal3.Battle;

    public sealed class NativeSkillProgressTextTests
    {
#if PAL3
        [TestCase(3, 0, "距 Lv.4 还需 45 次")]
        [TestCase(3, 16, "距 Lv.4 还需 29 次")]
        [TestCase(2, 0, "距 Lv.3 还需 30 次")]
#elif PAL3A
        [TestCase(3, 0, "距 Lv.4 还需 30 次")]
        [TestCase(3, 11, "距 Lv.4 还需 19 次")]
        [TestCase(2, 0, "距 Lv.3 还需 20 次")]
#endif
        [TestCase(4, 0, "已达最高熟练等级")]
        [TestCase(4, 5, "已达最高熟练等级")]
        public void RestoredStoredMagicRankOwnsItsNextThresholdEvenWhenUsesAreLower(int storedRank, int uses, string expected)
        {
            var info = new SkillInfo
            {
                Id = 301,
                Name = "Healing magic",
                Type = SkillType.RecoverMagic,
                ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)0 },
#if PAL3
                CumulativeUseThresholds = new byte[] { 0, 15, 30, 45 },
#elif PAL3A
                CumulativeUseThresholds = new byte[] { 0, 10, 20, 30 },
#endif
            };
            using var progress = new PlayerProgressManager(new Dictionary<int, CombatActorInfo>
            {
                [ActorConstants.MainActorCombatActorIdMap[(PlayerActorId)0]] = new()
                {
                    Level = 1,
                    AttributeValues = new Dictionary<ActorAttributeType, int>(),
                },
            }, new Dictionary<int, GameItemInfo>(), null,
                skills: new Dictionary<int, SkillInfo> { [301] = info });
            var restored = progress.CreateInitialProgress(0);
            restored.SkillUses[301] = uses;
            restored.BattleSkills[301] = new BattleSkill { Id = 301, Mastered = true, Level = storedRank, Uses = uses };
            Assert.That(progress.IsValidProgress(0, restored), Is.True);
            progress.RestoreProgress(new Dictionary<int, PlayerProgressManager.ActorProgress> { [0] = restored });
            var learned = progress.GetSkills(0).Single(skill => skill.Id == 301);
            Assert.That(learned.Proficiency, Is.EqualTo(storedRank));

            string formatted = (string)typeof(MainMenu).GetMethod("FormatNativeSkillNextRank", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { learned.Uses, learned.Proficiency, info });
            Assert.That(formatted, Is.EqualTo(expected));
            Assert.That(progress.GetSkills(0).Single(skill => skill.Id == 301).Uses, Is.EqualTo(uses), "Formatting cannot rewrite progression.");
        }
    }
}
