using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class SimulationClockTests
    {
        [Test]
        public void DefaultClockProducesTwentyTicksPerSecond()
        {
            var clock = new SimulationClock();
            Assert.That(clock.TickCount, Is.Zero);
            clock.Advance(1.0);
            Assert.That(clock.TickCount, Is.EqualTo(20));
        }

        [TestCase(7)]
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void EqualElapsedTimeProducesEqualCounts(int framesPerSecond)
        {
            var clock = new SimulationClock();
            for (int i = 0; i < framesPerSecond * 60; i++)
                clock.Advance(1.0 / framesPerSecond);

            Assert.That(clock.TickCount, Is.EqualTo(1200));
        }

        [Test]
        public void UnevenFramesCarryRemaindersAcrossStalls()
        {
            var clock = new SimulationClock();
            clock.Advance(0.049);
            clock.Advance(0);
            Assert.That(clock.TickCount, Is.Zero);
            clock.Advance(0.702);
            Assert.That(clock.TickCount, Is.EqualTo(15));
            clock.Advance(0.249);
            Assert.That(clock.TickCount, Is.EqualTo(20));
        }

        [Test]
        public void CustomRateNotifiesInOrderIncludingCatchUpTicks()
        {
            var clock = new SimulationClock(4);
            var received = new List<long>();
            clock.Ticked += tick =>
            {
                Assert.That(clock.TickCount, Is.EqualTo(tick));
                received.Add(tick);
            };
            clock.Advance(0.25);
            clock.Advance(0.75);
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4 }, received);
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void RejectsInvalidRates(int rate)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SimulationClock(rate));
        }

        [TestCase(-1.0)]
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void InvalidTimeDoesNotChangeAccumulation(double seconds)
        {
            var clock = new SimulationClock();
            clock.Advance(0.025);
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(seconds));
            clock.Advance(0.025);
            Assert.That(clock.TickCount, Is.EqualTo(1));
        }
    }
}
