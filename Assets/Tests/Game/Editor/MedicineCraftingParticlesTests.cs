// ------------------------------------------------------------------------
//  Copyright (c) 2026, Jiaqi (0x7c13) Liu. All rights reserved.
//  See LICENSE file in the project root for license information.
// ------------------------------------------------------------------------

#if PAL3
namespace Pal3.Game.Tests
{
    using GameSystems.Special;
    using NUnit.Framework;

    public sealed class MedicineCraftingParticlesTests
    {
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void MedicineSparksUseTheSameReferenceTicksAcrossDisplayRates(int rate)
        {
            var expected = new MedicineCraftingParticles(100);
            expected.Advance(5);
            var actual = new MedicineCraftingParticles(100);
            for (int i = 0; i < rate * 5; i++)
                actual.Advance(1d / rate);
            Assert.That(actual.Ticks, Is.EqualTo(300));
            for (int i = 0; i < MedicineCraftingParticles.Count; i++)
            {
                Assert.That(actual.Particles[i].X, Is.EqualTo(expected.Particles[i].X));
                Assert.That(actual.Particles[i].Y, Is.EqualTo(expected.Particles[i].Y));
                Assert.That(actual.Particles[i].Color, Is.EqualTo(expected.Particles[i].Color));
                Assert.That(actual.Particles[i].Direction, Is.EqualTo(expected.Particles[i].Direction));
                Assert.That(actual.Particles[i].Active, Is.EqualTo(expected.Particles[i].Active));
            }
        }

        [Test]
        public void FirstNativeRiseStepUsesIntegerHorizontalMoveAndAuthoredVerticalDirection()
        {
            var particles = new MedicineCraftingParticles(100);
            particles.Advance(1d / 60);
            foreach (var particle in particles.Particles)
            {
                Assert.That(particle.X, Is.EqualTo(46));
                Assert.That(particle.Y, Is.EqualTo(78));
                Assert.That(particle.Visible, Is.True);
            }
            long ticks = particles.Ticks;
            particles.Advance(double.NaN);
            particles.Advance(double.PositiveInfinity);
            particles.Advance(-1);
            Assert.That(particles.Ticks, Is.EqualTo(ticks));
        }
    }
}
#endif
