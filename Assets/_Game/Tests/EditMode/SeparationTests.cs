using System;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class SeparationTests
    {
        private UnitRegistry units;
        private SimulationClock clock;
        private MoveCommandQueue commands;

        [SetUp]
        public void SetUp()
        {
            units = new UnitRegistry(0.5f);
            clock = new SimulationClock();
            commands = new MoveCommandQueue(units, clock);
            new MovementSystem(units, clock);
        }

        private int Spawn(float x, float radius = 0.5f) =>
            units.Register(1, new Vector3(x, 0, 0), 100, 100, collisionRadius: radius);

        private UnitState Read(int id)
        {
            Assert.That(units.TryGet(id, out var state), Is.True);
            return state;
        }

        private void Move(int id, Vector3 target)
        {
            Assert.That(commands.TrySubmit(new MoveCommand(1, new[] { id }, target)), Is.True);
        }

        [Test]
        public void CoincidentUnitsSeparateWithBoundedStepsAndSettle()
        {
            int a = Spawn(0);
            int b = Spawn(0);
            clock.Advance(0.05);
            Assert.That(Read(a).Position.Length(), Is.InRange(0.001f, 0.20001f));
            Assert.That(Read(a).PreviousPosition, Is.EqualTo(Vector3.Zero));
            clock.Advance(1);
            var first = Read(a).Position;
            var second = Read(b).Position;
            Assert.That(Vector3.Distance(first, second), Is.EqualTo(1f).Within(0.0002f));
            clock.Advance(5);
            Assert.That(Read(a).Position, Is.EqualTo(first));
            Assert.That(Read(b).Position, Is.EqualTo(second));
            Assert.That(Read(a).PreviousPosition, Is.EqualTo(first));
        }

        [Test]
        public void DifferentRadiiWorkAcrossCellsAndSurvivePositionChanges()
        {
            int a = Spawn(-0.2f, 0.25f);
            int b = Spawn(1f, 1.25f);
            clock.Advance(0.1);
            Assert.That(Vector3.Distance(Read(a).Position, Read(b).Position), Is.EqualTo(1.5f).Within(0.0002f));
            Assert.That(Read(b).CollisionRadius, Is.EqualTo(1.25f));
            CollectionAssert.Contains(units.QueryRadius(Read(a).Position, 0), a);
        }

        [Test]
        public void HeadOnUnitsSeparateLaterallyAndFinishTheirOrders()
        {
            int a = Spawn(-2);
            int b = Spawn(2);
            Move(a, Vector3.UnitX * 2);
            Move(b, -Vector3.UnitX * 2);
            float lateralGap = 0;
            for (int i = 0; i < 60; i++)
            {
                var previous = Read(a).Position;
                clock.Advance(0.05);
                var current = Read(a);
                Assert.That(current.PreviousPosition, Is.EqualTo(previous));
                Assert.That(Vector3.Distance(previous, current.Position), Is.LessThanOrEqualTo(0.45001f));
                lateralGap = Math.Max(lateralGap, Math.Abs(current.Position.Z - Read(b).Position.Z));
            }
            Assert.That(lateralGap, Is.GreaterThan(0.1f));
            Assert.That(Read(a).Position, Is.EqualTo(Vector3.UnitX * 2));
            Assert.That(Read(b).Position, Is.EqualTo(-Vector3.UnitX * 2));
            Assert.That(Read(a).Destination, Is.Null);
        }

        [Test]
        public void PassingUnitLeavesStationaryNeighborInPlace()
        {
            int idle = Spawn(0);
            int mover = Spawn(-2);
            Move(mover, Vector3.UnitX * 2);
            clock.Advance(2);
            Assert.That(Read(idle).Position, Is.EqualTo(Vector3.Zero));
            Assert.That(Read(mover).Position, Is.EqualTo(Vector3.UnitX * 2));
        }

        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void InvalidRadiusIsRejected(float radius)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Spawn(0, radius));
        }
    }
}
