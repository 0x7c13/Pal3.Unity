// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

namespace Pal3.Game.Tests
{
    using System;
    using NUnit.Framework;
    using Scene.SceneObjects;

    public sealed class NativeRandomStreamsTests
    {
        [Test]
        public void CrtSeedOnePreservesTheOriginalEightValueSequence()
        {
            WithIsolatedStreams(() =>
            {
                NativeType17Random.Seed(1u);
                int[] expected = { 41, 18467, 6334, 26500, 19169, 15724, 11478, 29358 };
                foreach (int value in expected)
                    Assert.That(NativeType17Random.Next(), Is.EqualTo(value));
                Assert.That(NativeType17Random.State, Is.EqualTo(1924036713u));
            });
        }

        [Test]
        public void BattleSeed123PreservesItsIndependentEightValuesAndDrawCount()
        {
            WithIsolatedStreams(() =>
            {
                NativeBattleRandom.SeedForBattle(123u);
                int[] expected = { 440, 19053, 23075, 13104, 32363, 3265, 30749, 32678 };
                uint[] states = { 28854610u, 3396176589u, 1512272476u, 3006314415u,
                    4268487606u, 2361465761u, 4162654176u, 4289130275u };
                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.That(NativeBattleRandom.Next(), Is.EqualTo(expected[i]));
                    Assert.That(NativeBattleRandom.State, Is.EqualTo(states[i]));
                    Assert.That(NativeBattleRandom.CallCount, Is.EqualTo((uint)i + 1u));
                }
            });
        }

        [Test]
        public void FourFixedMechanismDrawsDoNotChangeTheType17ThirdDrawOrThreshold()
        {
            WithIsolatedStreams(() =>
            {
                NativeType17Random.Seed(1u);
                NativeBattleRandom.SeedForBattle(123u);
                Assert.That(NativeType17Random.Next(), Is.EqualTo(41));
                Assert.That(NativeType17Random.Next(), Is.EqualTo(18467));

                int[] fixedValues = { 440, 19053, 23075, 13104 };
                foreach (int value in fixedValues)
                    Assert.That(NativeBattleRandom.Next(), Is.EqualTo(value));

                Assert.That(NativeType17Random.State, Is.EqualTo(3357800067u));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(3006314415u));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(4u));
                int type17Draw = NativeType17Random.Next();
                Assert.That(type17Draw, Is.EqualTo(6334), "A merged stream would consume the CRT seventh value11478.");
                Assert.That(type17Draw % 10, Is.EqualTo(4), "The type17 threshold must not change to8 after fixed scatter.");
            });
        }

        [Test]
        public void BattleReseedingClearsItsCounterWithoutReseedingTheCrt()
        {
            WithIsolatedStreams(() =>
            {
                NativeType17Random.Seed(1u);
                NativeType17Random.Next();
                NativeType17Random.Next();
                NativeBattleRandom.SeedForBattle(123u);
                NativeBattleRandom.Next();
                NativeBattleRandom.Next();

                NativeBattleRandom.SeedForBattle(9000u);

                Assert.That(NativeBattleRandom.State, Is.EqualTo(9000u));
                Assert.That(NativeBattleRandom.CallCount, Is.Zero);
                Assert.That(NativeType17Random.State, Is.EqualTo(3357800067u));
                Assert.That(NativeBattleRandom.Next(), Is.EqualTo(29428));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(1928648011u));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(1u));
                Assert.That(NativeType17Random.Next(), Is.EqualTo(6334));
            });
        }

        [TestCase(0u, 2531011u, 38)]
        [TestCase(4294967295u, 2316998u, 35)]
        public void BothStreamsPreserveZeroAndUnsignedOverflowSeeds(uint seed, uint expectedState, int expectedValue)
        {
            WithIsolatedStreams(() =>
            {
                NativeType17Random.Seed(seed);
                NativeBattleRandom.SeedForBattle(seed);

                Assert.That(NativeType17Random.Next(), Is.EqualTo(expectedValue));
                Assert.That(NativeType17Random.State, Is.EqualTo(expectedState));
                Assert.That(NativeBattleRandom.Next(), Is.EqualTo(expectedValue));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(expectedState));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(1u));
            });
        }

        [Test]
        public void BattleCallCountWrapsWithoutChangingTheRandomSequence()
        {
            WithIsolatedStreams(() =>
            {
                NativeType17Random.Seed(1u);
                NativeBattleRandom.Restore(123u, uint.MaxValue);

                Assert.That(NativeBattleRandom.Next(), Is.EqualTo(440));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(28854610u));
                Assert.That(NativeBattleRandom.CallCount, Is.Zero);
                Assert.That(NativeType17Random.State, Is.EqualTo(1u));
                Assert.That(NativeType17Random.Next(), Is.EqualTo(41));
            });
        }

        [Test]
        public void RestoringBothStreamsResumesTheirExactStatesAndIndependentCounter()
        {
            WithIsolatedStreams(() =>
            {
                NativeType17Random.Seed(1u);
                NativeType17Random.Next();
                NativeType17Random.Next();
                NativeBattleRandom.SeedForBattle(123u);
                for (int i = 0; i < 3; i++)
                    NativeBattleRandom.Next();
                uint crt = NativeType17Random.State;
                uint battle = NativeBattleRandom.State;
                uint count = NativeBattleRandom.CallCount;

                NativeType17Random.Seed(0u);
                NativeType17Random.Next();
                NativeBattleRandom.SeedForBattle(9000u);
                NativeBattleRandom.Next();
                NativeType17Random.Restore(crt);
                NativeBattleRandom.Restore(battle, count);

                Assert.That(NativeType17Random.State, Is.EqualTo(3357800067u));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(1512272476u));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(3u));
                Assert.That(NativeType17Random.Next(), Is.EqualTo(6334));
                Assert.That(NativeType17Random.State, Is.EqualTo(415139642u));
                Assert.That(NativeBattleRandom.Next(), Is.EqualTo(13104));
                Assert.That(NativeBattleRandom.State, Is.EqualTo(3006314415u));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(4u));
            });
        }

        [Test]
        public void ExplicitCrtSeedingDoesNotResetTheBattleStateOrCount()
        {
            WithIsolatedStreams(() =>
            {
                NativeBattleRandom.SeedForBattle(123u);
                for (int i = 0; i < 4; i++)
                    NativeBattleRandom.Next();

                NativeType17Random.Seed(0u);

                Assert.That(NativeType17Random.State, Is.Zero);
                Assert.That(NativeBattleRandom.State, Is.EqualTo(3006314415u));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(4u));
                Assert.That(NativeBattleRandom.Next(), Is.EqualTo(32363));
                Assert.That(NativeBattleRandom.CallCount, Is.EqualTo(5u));
                Assert.That(NativeType17Random.State, Is.Zero);
            });
        }

        private static void WithIsolatedStreams(Action verification)
        {
            uint crt = NativeType17Random.State;
            uint battle = NativeBattleRandom.State;
            uint count = NativeBattleRandom.CallCount;
            try
            {
                verification();
            }
            finally
            {
                NativeType17Random.Restore(crt);
                NativeBattleRandom.Restore(battle, count);
            }
        }
    }
}
