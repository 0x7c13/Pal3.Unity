// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using Core.Contract.Enums;
    using Core.DataReader.Gdb;
    using GameSystems.Special;
    using NUnit.Framework;
    using global::Pal3.Battle;

    public sealed class TitleAchievementCollectorTests
    {
        private static SkillInfo Magic(int id, ObjectElementType element, int actor = 0) => new()
        {
            Id = (uint)id,
            Type = SkillType.DamageMagic,
            ElementAttributes = new HashSet<ObjectElementType> { element },
            ApplicableActors = new HashSet<PlayerActorId> { (PlayerActorId)actor },
        };

        private static TitleAchievementCollector Collector() => new(new Dictionary<int, GameItemInfo>(),
            new Dictionary<int, SkillInfo>
            {
                [301] = Magic(301, ObjectElementType.Wind),
                [306] = Magic(306, ObjectElementType.Fire),
                [311] = Magic(311, ObjectElementType.Thunder),
                [316] = Magic(316, ObjectElementType.Water),
                [321] = Magic(321, ObjectElementType.Earth),
                [700] = Magic(700, ObjectElementType.Wind, actor: 1),
            });

        private static BattleSkill Learned(int id, int level = 4) => new() { Id = id, Level = level, Mastered = true };

        [Test]
        public void NativeGroupOrderRatherThanIdOrderDeterminesThePrefixBeforeTheFirstLowTier()
        {
            var skills = new[] { Learned(301, 3), Learned(306), Learned(311), Learned(316, 1), Learned(321) };
            Assert.That(Collector().CountMasteredPrefix(skills), Is.EqualTo(2), "Fire and thunder precede wind; water never interrupts the count.");
            skills[0].Level = 4;
            Assert.That(Collector().CountMasteredPrefix(skills), Is.EqualTo(4));
        }

        [Test]
        public void ExplicitImportedSlotsOverrideTheDefaultCatalogueAndUnlearnedSpellsAreIgnored()
        {
            var wind = Learned(301, 3);
            wind.NativeMagicGroup = 0;
            wind.NativeMagicSlot = 0;
            var skills = new[] { wind, Learned(306), Learned(311) };
            Assert.That(Collector().CountMasteredPrefix(skills), Is.Zero);
            wind.Mastered = false;
            Assert.That(Collector().CountMasteredPrefix(skills), Is.EqualTo(2));
        }

        [Test]
        public void OwnedSpellPrefixDoesNotApplyTheDenominatorsActorAvailabilityFilter()
        {
            var extra = Learned(700, 3);
            extra.NativeMagicGroup = 1;
            extra.NativeMagicSlot = 1;
            Assert.That(Collector().CountMasteredPrefix(new[] { Learned(306), Learned(311), extra }), Is.EqualTo(1));
            extra.Level = 4;
            Assert.That(Collector().CountMasteredPrefix(new[] { Learned(306), Learned(311), extra }), Is.EqualTo(3));
        }
    }
}
#endif
