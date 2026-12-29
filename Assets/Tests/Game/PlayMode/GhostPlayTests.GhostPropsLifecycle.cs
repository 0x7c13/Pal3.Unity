// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3A
namespace Pal3.Game.Tests
{
    using System.Collections;
    using global::Pal3.Game.MiniGames;
    using NUnit.Framework;
    using Scene.SceneObjects;
    using UnityEngine;
    using UnityEngine.TestTools;

    public sealed partial class GhostPlayTests : PlayTestBase
    {
        private static void GhostPropsLifecycleSeededInput(GhostHuntRound round, MiniGameInput input, uint expectedCrt)
        {
            // The caller already yielded a fresh Unity frame. Keep seeding,
            // actual Screen input/update and both observations synchronous, so
            // unrelated overworld callbacks cannot consume the CRT in between.
            NativeType17Random.Seed(1u);
            NativeBattleRandom.Restore(0xa1b2c3d4u, 29u);
            GhostScreen(round).Advance(0f, input);
            Assert.That(NativeType17Random.State, Is.EqualTo(expectedCrt));
            Assert.That(NativeBattleRandom.State, Is.EqualTo(0xa1b2c3d4u));
            Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(29u));
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsLifecycleActualLifeConsumesOneCrtDrawWhileRejectedUseAndMirrorConsumeNeitherStream()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            Vector2 pointer = GhostPropsPointer(round, Vector2.zero);
            yield return null;
            GhostPropsLifecycleSeededInput(round, new MiniGameInput { Primary = true, PointerPosition = pointer }, 2745024u);
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            var blood = (GhostHuntPropState)GhostPropsStates(round)[0];
            // Independent CRT seed1 vector: uint state2745024, output41.
            // Original CreateNativeProp Life is41%10+5=6, exactly one draw.
            Assert.That(blood.Life, Is.EqualTo(6f));
            GhostPropsAssertModel(round, blood, "DJ01");
            GhostMechanicsSet(round, "_hp", 1); // controlled rejected-blood precondition
            yield return null;
            GhostPropsLifecycleSeededInput(round, new MiniGameInput { Secondary = true, PointerPosition = pointer }, 1u);
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            Assert.That((int)Field(round, "_hp"), Is.EqualTo(1));
            GhostMechanicsSet(round, "_hp", 5000);
            GhostPropsSetStock(1, 0);
            yield return GhostPropsSelect(round, 1);
            yield return null;
            GhostPropsLifecycleSeededInput(round, new MiniGameInput { Primary = true, PointerPosition = pointer }, 1u);
            Assert.That(GhostPropsStock(1), Is.Zero);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            GhostPropsSetStock(4, 1);
            yield return GhostPropsSelect(round, 4);
            yield return null;
            GhostPropsLifecycleSeededInput(round, new MiniGameInput { Secondary = true, PointerPosition = pointer }, 1u);
            Assert.That(GhostPropsStock(4), Is.Zero);
            Assert.That((float)Field(round, "_mirror"), Is.EqualTo(2.5f));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1), "Mirror creates no fifth prop or Life draw.");
            Assert.That(GhostPropsModels(round).Count, Is.EqualTo(1));
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsLifecycleActualActionExitReleasesPendingThrowWithoutAWorkMessage()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(1, 2);
            yield return GhostPropsSelect(round, 1);
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Secondary = true,
                PointerPosition = GhostPropsPointer(round, new Vector2(.25f, -.25f))
            });
            MiniGameModelStage.Character player = GhostRecoveryPlayer(round);
            Assert.That(player.Action, Is.EqualTo("z10"));
            Assert.That(player.PlaybackTime, Is.LessThan(player.EventTime("work")));
            Assert.That(player.ConsumeEvent("work"), Is.False);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(1));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);
            // Controlled external action replacement on the actual Character;
            // no fabricated work event and no simulated natural interruption.
            player.SetAction("c01", restart: true);
            Assert.That(player.ConsumeEvent("work"), Is.False);
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1));
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            GhostPropsAssertModel(round, (GhostHuntPropState)GhostPropsStates(round)[0], "DJ02");
            Assert.That(GhostPropsStock(1), Is.EqualTo(1), "Work/action-exit completion must not consume UI stock a second time.");
            yield return TitleGhostFrame(round);
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1), "The same action-exit cannot release pending twice.");
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsLifecycleFailedResultKeepsActualPendingWorkAndPropGUpdatesAlive()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(2, 1);
            yield return GhostPropsSelect(round, 2);
            yield return TitleGhostFrame(round, input: new MiniGameInput
            {
                Primary = true,
                PointerPosition = GhostPropsPointer(round, Vector2.zero)
            });
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(2));
            MiniGameModelStage.Character player = GhostRecoveryPlayer(round);
            float untilWork = player.EventTime("work") - player.PlaybackTime;
            Assert.That(untilWork, Is.GreaterThan(0f));
            GhostMechanicsSet(round, "_hp", 0); // controlled loss; real outcome branch runs before F
            yield return TitleGhostFrame(round, untilWork + .001f);
            Assert.That((bool)Field(round, "_finished"), Is.True);
            Assert.That((bool)Field(round, "_won"), Is.False);
            Assert.That(GhostScreen(round).IsOpen, Is.True);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(2));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);
            yield return TitleGhostFrame(round);
            Assert.That((int)Field(round, "_pendingProp"), Is.EqualTo(-1), "Result Tick must still execute F's actual work poll.");
            Assert.That(GhostPropsStates(round).Count, Is.EqualTo(1));
            var fire = (GhostHuntPropState)GhostPropsStates(round)[0];
            GhostPropsAssertModel(round, fire, "DJ03");
            for (int frame = 0; frame < 120 && fire.InFlight; frame++)
                yield return TitleGhostFrame(round, .05f);
            Assert.That(fire.InFlight, Is.False, "The real thrown model continues its G trajectory while result owns the live Host.");
            Assert.That(fire.AgeEnabled, Is.True);
            float age = fire.Age;
            yield return TitleGhostFrame(round, .25f);
            Assert.That(fire.Age, Is.EqualTo(age + .25f).Within(.00001f));
            GameObject model = GhostPropsModel(round, fire);
            // Controlled finite strict-expiry probe of this real thrown state;
            // no replacement prop/model or naturally played lifetime claim.
            fire.Age = fire.Life;
            yield return TitleGhostFrame(round);
            Assert.That(GhostPropsStates(round).Contains(fire), Is.True, "Age==Life is retained by G's remove-before-update phase.");
            yield return TitleGhostFrame(round, .001f);
            Assert.That(fire.Age, Is.GreaterThan(fire.Life));
            Assert.That(GhostPropsStates(round).Contains(fire), Is.True);
            yield return TitleGhostFrame(round);
            Assert.That(GhostPropsStates(round).Contains(fire), Is.False);
            Assert.That(GhostPropsModels(round).Contains(fire), Is.False);
            yield return null; // Unity destroys the released root at the frame boundary.
            Assert.That(model == null, Is.True);
            Assert.That((bool)Field(round, "_finished"), Is.True);
            AssertQaAudioMuted();
        }

        [UnityTest, Category("LocalGameData")]
        public IEnumerator GhostPropsLifecycleMirrorConsumesOneStockAndExpiresWithoutAnEpsilonOrDj05()
        {
            yield return BootAndEnter();
            using var scope = new TitleGhostScope();
            GhostHuntRound round = OpenTitleGhost(0);
            yield return ReadyTitleGhost(round);
            yield return GhostPropsStart(round);
            GhostPropsSetStock(4, 2);
            yield return GhostPropsSelect(round, 4);
            yield return TitleGhostFrame(round, input: new MiniGameInput { Primary = true, Secondary = true });
            Assert.That(GhostPropsStock(4), Is.EqualTo(1));
            Assert.That((float)Field(round, "_mirror"), Is.EqualTo(2.5f));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);
            Assert.That(GhostPropsModels(round).Count, Is.Zero, "Mirror has no DJ05 model branch.");
            yield return TitleGhostFrame(round);
            Assert.That((float)Field(round, "_mirror"), Is.EqualTo(2.5f));
            yield return TitleGhostFrame(round, .5f);
            Assert.That((float)Field(round, "_mirror"), Is.EqualTo(2f));
            // Exactly2 minus the predecessor Single of2 remains positive:
            // an epsilon-based expiry would incorrectly discard this tail.
            const float previousTwo = 1.99999988079071044921875f;
            const float tail = .00000011920928955078125f;
            yield return TitleGhostFrame(round, previousTwo);
            Assert.That((float)Field(round, "_mirror"), Is.EqualTo(tail));
            yield return TitleGhostFrame(round, tail);
            Assert.That((float)Field(round, "_mirror"), Is.Zero);
            yield return TitleGhostFrame(round, .01f);
            Assert.That((float)Field(round, "_mirror"), Is.Zero);
            Assert.That(GhostPropsStock(4), Is.EqualTo(1));
            Assert.That(GhostPropsStates(round).Count, Is.Zero);
            Assert.That(GhostPropsModels(round).Count, Is.Zero);
            AssertQaAudioMuted();
        }
    }
}
#endif
