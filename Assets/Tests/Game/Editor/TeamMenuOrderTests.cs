// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.Serialization;
    using Core.Contract.Enums;
    using GameSystems.Battle;
    using GameSystems.Team;
    using NUnit.Framework;
    using Scene;

    public sealed class TeamMenuOrderTests
    {
#if PAL3
        private const PlayerActorId Actor0 = PlayerActorId.JingTian;
        private const PlayerActorId Actor1 = PlayerActorId.XueJian;
        private const PlayerActorId Actor2 = PlayerActorId.LongKui;
        private const PlayerActorId Actor3 = PlayerActorId.ZiXuan;
        private const PlayerActorId Actor4 = PlayerActorId.ChangQing;
        private const PlayerActorId NonPartyCompanion = PlayerActorId.HuaYing;
#elif PAL3A
        private const PlayerActorId Actor0 = PlayerActorId.NanGongHuang;
        private const PlayerActorId Actor1 = PlayerActorId.WenHui;
        private const PlayerActorId Actor2 = PlayerActorId.WangPengXu;
        private const PlayerActorId Actor3 = PlayerActorId.XingXuan;
        private const PlayerActorId Actor4 = PlayerActorId.LeiYuanGe;
        private const PlayerActorId NonPartyCompanion = PlayerActorId.TaoZi;
#endif

        [Test]
        public void NewGameOpeningJoinDecouplesMenuOrderFromFormationSlot()
        {
            TeamManager team = CreateTeam();

            // Matches MainMenu.StartNewGame: protagonist enters AllyWind (2), next ally fills AllyWater (0).
            team.AddActor(Actor0);
            Assert.That(team.TrySetFormationPosition(Actor0, ElementPosition.AllyWind), Is.True);
            team.AddActor(Actor1);

            Assert.That(team.GetFormationPosition(Actor0), Is.EqualTo(ElementPosition.AllyWind));
            Assert.That(team.GetFormationPosition(Actor1), Is.EqualTo(ElementPosition.AllyWater));
            Assert.That(team.GetActorsInTeam(), Is.EqualTo(new[] { Actor1, Actor0 }),
                "Formation-sorted API must preserve battle/formation slot semantics.");
            Assert.That(team.GetActorsInMenuOrder(), Is.EqualTo(new[] { Actor0, Actor1 }),
                "Menu display order must follow fixed original identity order rather than formation slot.");
        }

        [Test]
        public void FormationSwapAndRepositionKeepCanonicalMenuOrderIncludingFifthActor()
        {
            TeamManager team = CreateTeam();
            team.AddActor(Actor0);
            team.AddActor(Actor1);
            team.AddActor(Actor2);
            team.AddActor(Actor4);

            Assert.That(team.TrySetFormationPosition(Actor4, ElementPosition.AllyWater), Is.True);
            Assert.That(team.TrySetFormationPosition(Actor2, ElementPosition.AllyFire), Is.True);
            Assert.That(team.TrySetFormationPosition(Actor1, ElementPosition.AllyWind), Is.True);
            Assert.That(team.TrySetFormationPosition(Actor0, ElementPosition.AllyCenter), Is.True);

            Assert.That(team.GetActorsInTeam(), Is.EqualTo(new[] { Actor4, Actor2, Actor1, Actor0 }));
            Assert.That(team.GetActorsInMenuOrder(), Is.EqualTo(new[] { Actor0, Actor1, Actor2, Actor4 }));

            // Swap actor 0 and actor 4 in battle formation; menu order must remain unchanged.
            Assert.That(team.TrySetFormationPosition(Actor0, ElementPosition.AllyWater), Is.True);
            Assert.That(team.GetFormationPosition(Actor0), Is.EqualTo(ElementPosition.AllyWater));
            Assert.That(team.GetFormationPosition(Actor4), Is.EqualTo(ElementPosition.AllyCenter));
            Assert.That(team.GetActorsInTeam(), Is.EqualTo(new[] { Actor0, Actor2, Actor1, Actor4 }));
            Assert.That(team.GetActorsInMenuOrder(), Is.EqualTo(new[] { Actor0, Actor1, Actor2, Actor4 }));
        }

        [Test]
        public void LeaveAndRejoinPreserveCanonicalIdentityOrderRatherThanJoinOrder()
        {
            TeamManager team = CreateTeam();
            team.AddActor(Actor0);
            Assert.That(team.TrySetFormationPosition(Actor0, ElementPosition.AllyWind), Is.True);
            team.AddActor(Actor1); // Water (0)
            team.AddActor(Actor2); // Fire (1)

            team.RemoveActor(Actor1);
            team.AddActor(Actor3); // Fills Water (0)
            team.AddActor(Actor1); // Rejoins into Thunder (3)

            Assert.That(team.GetFormationPosition(Actor3), Is.EqualTo(ElementPosition.AllyWater));
            Assert.That(team.GetFormationPosition(Actor1), Is.EqualTo(ElementPosition.AllyThunder));
            Assert.That(team.GetActorsInTeam(), Is.EqualTo(new[] { Actor3, Actor2, Actor0, Actor1 }));
            Assert.That(team.GetActorsInMenuOrder(), Is.EqualTo(new[] { Actor0, Actor1, Actor2, Actor3 }));

            // Even when protagonist leaves and rejoins after the 5th actor, canonical order holds.
            team.RemoveActor(Actor0);
            team.RemoveActor(Actor2);
            team.AddActor(Actor4);
            team.AddActor(Actor0);

            Assert.That(team.GetActorsInMenuOrder(), Is.EqualTo(new[] { Actor0, Actor1, Actor3, Actor4 }));
        }

        [Test]
        public void RestoreFormationPreservesSavedBattleSlotsAndCanonicalMenuOrder()
        {
            TeamManager team = CreateTeam();
            var savedFormation = new Dictionary<int, int>
            {
                [(int)Actor4] = (int)ElementPosition.AllyWater,
                [(int)Actor3] = (int)ElementPosition.AllyFire,
                [(int)Actor1] = (int)ElementPosition.AllyThunder,
                [(int)Actor0] = (int)ElementPosition.AllyCenter,
            };

            team.RestoreFormation(savedFormation);

            Assert.That(team.GetFormationPosition(Actor4), Is.EqualTo(ElementPosition.AllyWater));
            Assert.That(team.GetFormationPosition(Actor3), Is.EqualTo(ElementPosition.AllyFire));
            Assert.That(team.GetFormationPosition(Actor1), Is.EqualTo(ElementPosition.AllyThunder));
            Assert.That(team.GetFormationPosition(Actor0), Is.EqualTo(ElementPosition.AllyCenter));
            Assert.That(team.GetActorsInTeam(), Is.EqualTo(new[] { Actor4, Actor3, Actor1, Actor0 }));
            Assert.That(team.GetActorsInMenuOrder(), Is.EqualTo(new[] { Actor0, Actor1, Actor3, Actor4 }));
        }

        [Test]
        public void EmptyTeamAndNonPlayableCompanionIdentityAreHandledSafely()
        {
            TeamManager team = CreateTeam();
            Assert.That(team.GetActorsInMenuOrder(), Is.Empty);

            team.AddActor(NonPartyCompanion);
            Assert.That(team.IsActorInTeam(NonPartyCompanion), Is.False);
            Assert.That(team.GetActorsInMenuOrder(), Is.Empty);

            // Defensive guard if corrupt/legacy state ever injects non-playable identity 5.
            team.RestoreFormation(new Dictionary<int, int>
            {
                [(int)NonPartyCompanion] = (int)ElementPosition.AllyWater,
                [(int)Actor4] = (int)ElementPosition.AllyFire,
                [(int)Actor0] = (int)ElementPosition.AllyWind,
            });
            Assert.That(team.GetActorsInMenuOrder(), Is.EqualTo(new[] { Actor0, Actor4 }));
        }

        private static TeamManager CreateTeam()
        {
            var team = (TeamManager)FormatterServices.GetUninitializedObject(typeof(TeamManager));
            FieldInfo formationField = typeof(TeamManager).GetField("_formation", BindingFlags.Instance | BindingFlags.NonPublic);
            formationField.SetValue(team, new Dictionary<PlayerActorId, ElementPosition>());
            FieldInfo sceneManagerField = typeof(TeamManager).GetField("_sceneManager", BindingFlags.Instance | BindingFlags.NonPublic);
            sceneManagerField.SetValue(team, (SceneManager)FormatterServices.GetUninitializedObject(typeof(SceneManager)));
            return team;
        }
    }
}
