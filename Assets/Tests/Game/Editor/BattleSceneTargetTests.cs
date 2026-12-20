// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System.Collections.Generic;
    using System.Reflection;
    using GameSystems.Battle;
    using GameSystems.Battle.Actor.Controllers;
    using GameSystems.Battle.Scene;
    using NUnit.Framework;
    using UnityEngine;

    public sealed class BattleSceneTargetTests
    {
        [TestCase(false, false, 200)]
        [TestCase(true, false, 0)]
        [TestCase(false, true, 0)]
        public void NormalEncounterSwapsAllSixSlotsBeforeBattleCapture(bool script, bool mustFail, int expectedDraws)
        {
            var context = new BattleContext
            {
                EnemyIds = new uint[] { 701, 702, 0, 0, 0, 0 },
                IsScriptTriggeredBattle = script,
                IsUnbeatable = mustFail
            };
            int draws = 0;
            int Range(int start, int end)
            {
                Assert.That((start, end), Is.EqualTo((0, 6)));
                // First swap puts 701 in the center. Remaining draws swap a slot with itself.
                return draws++ == 1 ? 5 : 0;
            }

            BattleCoordinator.RandomizeEnemySlots(context, Range);
            Assert.That(draws, Is.EqualTo(expectedDraws));
            Assert.That(context.EnemyIds, Is.EqualTo(expectedDraws == 0
                ? new uint[] { 701, 702, 0, 0, 0, 0 }
                : new uint[] { 0, 702, 0, 0, 0, 701 }));
        }

        [TestCase(ElementPosition.AllyCenter, ElementPosition.EnemyEarth)]
        [TestCase(ElementPosition.EnemyWind, ElementPosition.AllyCenter)]
        public void RandomOpponentUsesOccupiedSlotsOnTheOtherSide(ElementPosition from, ElementPosition to)
        {
            var root = new GameObject();
            try
            {
                var scene = root.AddComponent<BattleScene>();
                scene.LoadActors(new(), default);
                var actors = (Dictionary<ElementPosition, BattleActorController>)typeof(BattleScene)
                    .GetField("_battleActorControllers", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(scene);
                actors[from] = root.AddComponent<BattleActorController>();
                Assert.That(scene.GetRandomOpponent(from), Is.Null);

                var target = root.AddComponent<BattleActorController>();
                actors[to] = target;
                Assert.That(scene.GetRandomOpponent(from), Is.SameAs(target));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
