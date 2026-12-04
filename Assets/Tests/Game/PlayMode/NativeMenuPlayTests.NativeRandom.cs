// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using System.Collections;
    using System.Linq;
    using Command.Extensions;
    using Core.Command.SceCommands;
    using GamePlay;
    using GameSystems.Battle;
    using NUnit.Framework;
    using Scene;
    using Scene.SceneObjects;
    using Settings;
    using State;
    using UnityEngine;
    using UnityEngine.TestTools;
#if PAL3A
    using Core.DataReader.Scn;
    using global::Pal3.Game.MiniGames;
#endif

    public sealed partial class NativeMenuPlayTests
    {
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRandomFormalCollisionBattleReseedsOnlyTheCustomProcessStream()
        {
            yield return BootAndEnter();
            GameScene scene = LoadSavingPointScene();
            var enemy = scene.GetAllActors().Values
                .Where(actor => actor.Info.Type == Core.Contract.Enums.ActorType.CombatNpc && actor.Info.MonsterIds[0] != 0)
                .OrderBy(actor => actor.Id).FirstOrDefault();
            Assert.That(enemy, Is.Not.Null, "Use an actual authored combat actor and its original encounter definitions.");
            var settings = Get<GameSettings>();
            var coordinator = Get<BattleCoordinator>();
            bool combatEnabled = settings.IsTurnBasedCombatEnabled;
            bool enemyActive = enemy.IsActive;
            try
            {
                settings.IsTurnBasedCombatEnabled = true;
                settings.MusicVolume = settings.SfxVolume = 0f;
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, 1));
                Assert.That(coordinator.HasActiveBattle, Is.False);
                NativeBattleRandom.Restore(0xd0c0b0a0u, 41u);
                Assert.That(NativeBattleRandom.CallCount, Is.GreaterThan(0u));
                uint crt = NativeType17Random.State;

                // This is the production collision notification, not a physical
                // chase. No yield separates the two clocks or either stream.
                uint before = unchecked((uint)Environment.TickCount);
                Pal3.Instance.Execute(new BattleActorCollideWithPlayerActorNotification(enemy.Id,
                    Get<PlayerActorManager>().GetPlayerActorId()));
                uint after = unchecked((uint)Environment.TickCount);
                Assert.That(coordinator.HasActiveBattle, Is.True);
                Assert.That(Get<GameStateManager>().GetCurrentState(), Is.EqualTo(GameState.Combat));
                Assert.That(Get<SceneManager>().IsOverworldSuspendedForBattle, Is.True);
                Assert.That(NativeBattleRandom.CallCount, Is.Zero, "BattleManager.EnterBattle clears the custom call count.");
                Assert.That(unchecked(NativeBattleRandom.State - before), Is.LessThanOrEqualTo(unchecked(after - before)),
                    "The actual EnterBattle seed is inside this synchronous uint uptime interval, including wraparound.");
                Assert.That(NativeType17Random.State, Is.EqualTo(crt), "Entering battle does not reseed or consume EXE CRT rand.");
            }
            finally
            {
                Call(coordinator, "CancelActiveBattle", true, false);
                Get<BattleManager>().ExitBattle();
                settings.IsTurnBasedCombatEnabled = combatEnabled;
                settings.MusicVolume = settings.SfxVolume = 0f;
                Pal3.Instance.Execute(new ActorActivateCommand(enemy.Id, enemyActive ? 1 : 0));
                Get<GameStateManager>().TryGoToState(GameState.Gameplay);
                AssertQaAudioMuted();
            }
        }

#if PAL3A
        [UnityTest, Category("LocalGameData")]
        public IEnumerator NativeRandomBothFixedOwnerContactsConsumeCustomScatterWithoutLifecycleReseeding()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            foreach (int type in new[] { 57, 58 })
            {
                NativeBattleRandom.Restore(0x76543210u, 31u);
                var round = OpenTitleGhost(0);
                try
                {
                    NativeRandomAssertCustom(0x76543210u, 31u, "formal Host open and controlled same-screen Begin");
                    yield return ReadyTitleGhost(round);
                    NativeRandomAssertCustom(0x76543210u, 31u, "ready editing callbacks");
                    object trap = GhostMechanicsList(round, "_fixed").Cast<object>()
                        .First(value => (int)((ScnObjectInfo)Field(value, "Info")).Type == type);
                    Vector3 contact = GhostMechanicsFixedPoint(round, trap);
                    GhostMechanicsSet(trap, "CompletedAt", (float)((double)Field(round, "_absoluteClock") - 11d));
                    yield return null;
                    GhostFixtureStartAndPark(round, contact);
                    NativeRandomAssertCustom(0x76543210u, 31u, "formal Next starts the level without custom reseeding");
                    GhostMechanicsSet(round, "_position", contact);
                    yield return TitleGhostFrame(round);
                    Assert.That((bool)Field(trap, "Busy"), Is.True, "Real owner contact queues the actual fixed mechanism.");
                    Assert.That((bool)Field(trap, "Started"), Is.False, "The queued action starts on the subsequent action callback.");
                    NativeRandomAssertCustom(0x76543210u, 31u, "contact admission precedes scatter generation");

                    // Isolate precisely one production callback. Unity/CG frames
                    // outside this window may legitimately consume the CRT stream.
                    NativeBattleRandom.SeedForBattle(123u);
                    uint crt = NativeType17Random.State;
                    Call(round, "AdvanceFixedAction", trap, 0f);
                    object work = ((IList)Field(round, "_fixedWork"))[type - 57];
                    Assert.That((bool)Field(trap, "Started"), Is.True);
                    Assert.That(((Vector3[])Field(work, "Points")).Length, Is.EqualTo(7));
                    // Independent raw CUtil vector: seed123 -> first rand440,
                    // 440%6+5=7 points, then three draws per point. After22
                    // modulo-2^32 LCG steps the state is 0x8aaebd71.
                    NativeRandomAssertCustom(0x8aaebd71u, 22u, $"type{type} actual fixed-action scatter");
                    Assert.That(NativeType17Random.State, Is.EqualTo(crt));

                    Call(round, "Begin", 0);
                    NativeRandomAssertCustom(0x8aaebd71u, 22u, "same-screen Begin retry discards work without replaying random draws");
                    GhostScreen(round).Dispose();
                    NativeRandomAssertCustom(0x8aaebd71u, 22u, "Host disposal does not reseed the process custom stream");
                }
                finally
                {
                    GhostScreen(round).Dispose();
                }
                AssertQaAudioMuted();
            }
        }

        private static void NativeRandomAssertCustom(uint state, uint calls, string boundary)
        {
            Assert.That(NativeBattleRandom.State, Is.EqualTo(state), boundary);
            Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(calls), boundary);
        }
#endif
    }
}
