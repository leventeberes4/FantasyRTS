using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class InterpolationTests
    {
        private UnitRegistry units;
        private SimulationClock clock;
        private MoveCommandQueue commands;

        [SetUp]
        public void SetUp()
        {
            units = new UnitRegistry();
            clock = new SimulationClock();
            commands = new MoveCommandQueue(units, clock);
            new MovementSystem(units, clock);
        }

        private UnitState Read(int id)
        {
            Assert.That(units.TryGet(id, out var unit), Is.True);
            return unit;
        }

        private int MoveTo(float x)
        {
            int id = units.Register(1, Vector3.Zero, 100, 100, 5f);
            commands.TrySubmit(new MoveCommand(1, new[] { id }, new Vector3(x, 0, 0)));
            return id;
        }

        [TestCase(7)]
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void SamplesLastTickAtDifferentFrameRates(int fps)
        {
            int id = MoveTo(100f);
            for (int frame = 1; frame <= fps * 2; frame++)
            {
                clock.Advance(1.0 / fps);
                var unit = Read(id);
                var sample = unit.InterpolatePosition(clock.TickFraction);
                double expected = System.Math.Max(0, frame * 5.0 / fps - 0.25);
                Assert.That(sample.X, Is.EqualTo(expected).Within(0.00001));
                Assert.That(Read(id).Position.X, Is.EqualTo(clock.TickCount * 0.25f));
            }
        }

        [Test]
        public void SpawnAndTeleportSnapEvenBetweenTicks()
        {
            clock.Advance(0.025);
            var spawn = new Vector3(12.3f, 0, 21.7f);
            int id = units.Register(1, spawn, 100, 100);
            Assert.That(Read(id).InterpolatePosition(clock.TickFraction), Is.EqualTo(spawn));
            commands.TrySubmit(new MoveCommand(1, new[] { id }, Vector3.Zero));
            clock.Advance(0.05);
            var target = new Vector3(-80, 0, -50);
            units.TrySetPosition(id, target);
            Assert.That(Read(id).InterpolatePosition(clock.TickFraction), Is.EqualTo(target));
            clock.Advance(0.05);
            Assert.That(Read(id).PreviousPosition, Is.EqualTo(target));
        }

        [Test]
        public void FinalPartialStepSettlesWithoutReplaying()
        {
            int id = MoveTo(0.375f);
            clock.Advance(0.125);
            Assert.That(Read(id).Destination, Is.Null);
            Assert.That(Read(id).InterpolatePosition(clock.TickFraction).X, Is.EqualTo(0.3125f));
            clock.Advance(0.025);
            for (int i = 0; i < 20; i++)
            {
                Assert.That(Read(id).InterpolatePosition(clock.TickFraction).X, Is.EqualTo(0.375f));
                clock.Advance(0.013);
            }
        }
    }
}
