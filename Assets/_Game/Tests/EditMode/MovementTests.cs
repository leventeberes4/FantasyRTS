using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class MovementTests
    {
        private UnitRegistry units;
        private SimulationClock clock;
        private MoveCommandQueue commands;

        [SetUp]
        public void SetUp()
        {
            Initialize(20);
        }

        private void Initialize(int rate)
        {
            units = new UnitRegistry();
            clock = new SimulationClock(rate);
            commands = new MoveCommandQueue(units, clock);
            new MovementSystem(units, clock);
        }

        private int Spawn(float speed) => units.Register(1, Vector3.Zero, 42, 100, speed);

        private UnitState Read(int id)
        {
            Assert.That(units.TryGet(id, out var unit), Is.True);
            return unit;
        }

        [TestCase(7, 20)]
        [TestCase(60, 20)]
        [TestCase(144, 20)]
        [TestCase(30, 40)]
        public void TravelsAtConfiguredSpeedForOneSecond(int frames, int rate)
        {
            Initialize(rate);
            int id = Spawn(5);
            commands.TrySubmit(new MoveCommand(1, new[] { id }, new Vector3(30, 0, 40)));
            for (int i = 0; i < frames; i++)
                clock.Advance(1.0 / frames);

            Assert.That(Vector3.Distance(Read(id).Position, new Vector3(3, 0, 4)), Is.LessThan(0.0001f));
        }

        [Test]
        public void SameTickMovesMultipleUnitsAtIndividualSpeeds()
        {
            // These deliberately co-located units isolate speed from local separation.
            int slow = units.Register(1, Vector3.Zero, 42, 100, 2, collisionRadius: 0);
            int fast = units.Register(1, Vector3.Zero, 42, 100, 8, collisionRadius: 0);
            int idle = units.Register(1, Vector3.Zero, 42, 100, 5, collisionRadius: 0);
            commands.TrySubmit(new MoveCommand(1, new[] { slow, fast }, Vector3.UnitX));
            clock.Advance(0.04);
            Assert.That(Read(fast).Position, Is.EqualTo(Vector3.Zero));
            clock.Advance(0.01);
            Assert.That(Read(slow).Position.X, Is.EqualTo(0.1f));
            Assert.That(Read(fast).Position.X, Is.EqualTo(0.4f));
            Assert.That(Read(idle).Position, Is.EqualTo(Vector3.Zero));
            Assert.That(Read(fast).CurrentHealth, Is.EqualTo(42));
        }

        [TestCase(0f)]
        [TestCase(0.1f)]
        [TestCase(0.25f)]
        [TestCase(0.6f)]
        public void StopsExactlyAtDestinationAndClearsOrder(float x)
        {
            int id = Spawn(5);
            var target = new Vector3(x, 0, 0);
            commands.TrySubmit(new MoveCommand(1, new[] { id }, target));
            for (int i = 0; i < 10; i++)
            {
                clock.Advance(0.05);
                Assert.That(Read(id).Position.X, Is.LessThanOrEqualTo(x));
            }
            Assert.That(Read(id).Position, Is.EqualTo(target));
            Assert.That(Read(id).Destination, Is.Null);
        }
    }
}
