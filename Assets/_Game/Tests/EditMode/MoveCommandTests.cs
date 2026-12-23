using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class MoveCommandTests
    {
        private UnitRegistry units;
        private SimulationClock clock;
        private MoveCommandQueue commands;
        private int first;
        private int second;

        [SetUp]
        public void SetUp()
        {
            units = new UnitRegistry();
            clock = new SimulationClock();
            commands = new MoveCommandQueue(units, clock);
            first = units.Register(1, Vector3.Zero, 50, 100);
            second = units.Register(1, Vector3.UnitX, 100, 100);
        }

        private UnitState Read(int id)
        {
            Assert.That(units.TryGet(id, out var unit), Is.True);
            return unit;
        }

        [Test]
        public void SelectionSnapshotAppliesOnlyOnTickWithoutMovingUnits()
        {
            var ids = new List<int> { first, second };
            Assert.That(commands.TrySubmit(new MoveCommand(1, ids, Vector3.One)), Is.True);
            ids.Clear();
            clock.Advance(0.04);
            Assert.That(Read(first).Destination, Is.Null);
            clock.Advance(0.01);
            Assert.That(Read(first).Destination, Is.EqualTo(Vector3.One));
            Assert.That(Read(second).Destination, Is.EqualTo(Vector3.One));
            Assert.That(Read(first).SharedMoveId, Is.GreaterThan(0));
            Assert.That(Read(second).SharedMoveId, Is.EqualTo(Read(first).SharedMoveId));
            Assert.That(Read(first).Position, Is.EqualTo(Vector3.Zero));
            Assert.That(Read(second).Position, Is.EqualTo(Vector3.UnitX));
            Assert.That(Read(first).CurrentHealth, Is.EqualTo(50));
        }

        [Test]
        public void InvalidTargetsRejectTheEntireOrder()
        {
            int enemy = units.Register(2, Vector3.Zero, 100, 100);
            Assert.That(commands.TrySubmit(new MoveCommand(1, new int[0], Vector3.One)), Is.False);
            Assert.That(commands.TrySubmit(new MoveCommand(1, new[] { first, enemy }, Vector3.One)), Is.False);
            Assert.That(commands.TrySubmit(new MoveCommand(1, new[] { first, 999 }, Vector3.One)), Is.False);
            clock.Advance(1);
            Assert.That(Read(first).Destination, Is.Null);
            Assert.That(Read(enemy).Destination, Is.Null);
        }

        [Test]
        public void RemovalBeforeTickInvalidatesOrder()
        {
            commands.TrySubmit(new MoveCommand(1, new[] { first, second }, Vector3.One));
            units.Remove(second);
            clock.Advance(0.05);
            Assert.That(Read(first).Destination, Is.Null);
        }

        [Test]
        public void LatestOrderWinsAndPositionUpdatesPreserveDestination()
        {
            commands.TrySubmit(new MoveCommand(1, new[] { first }, Vector3.One));
            commands.TrySubmit(new MoveCommand(1, new[] { first }, Vector3.UnitZ));
            clock.Advance(0.05);
            units.TrySetPosition(first, Vector3.UnitX);
            Assert.That(Read(first).Destination, Is.EqualTo(Vector3.UnitZ));
        }
    }
}
