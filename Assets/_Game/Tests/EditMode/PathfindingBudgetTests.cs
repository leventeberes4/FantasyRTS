using System;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class PathfindingBudgetTests
    {
        private UnitRegistry units;
        private SimulationClock clock;
        private MoveCommandQueue commands;
        private MovementSystem movement;

        [SetUp]
        public void SetUp()
        {
            units = new UnitRegistry();
            clock = new SimulationClock();
            commands = new MoveCommandQueue(units, clock);
            movement = new MovementSystem(units, clock, new NavigationGrid(40, 40, 1, Vector3.Zero), 2);
        }

        private int Spawn(int owner = 1) =>
            units.Register(owner, new Vector3(1, 0, 1), 100, 100, collisionRadius: 0);

        private UnitState Read(int id)
        {
            Assert.That(units.TryGet(id, out var unit), Is.True);
            return unit;
        }

        private void Order(int id, Vector3 destination) =>
            Assert.That(commands.TrySubmit(new MoveCommand(1, new[] { id }, destination)), Is.True);

        [Test]
        public void BudgetLimitsSearchesAndQueueDrainsInOrder()
        {
            int[] ids = { Spawn(), Spawn(), Spawn(), Spawn(), Spawn() };
            foreach (int id in ids)
                Order(id, new Vector3(10, 0, 1));
            for (int tick = 1; tick <= 3; tick++)
            {
                clock.Advance(0.05);
                int processed = Math.Min(5, tick * 2);
                Assert.That(movement.ProcessedRequests, Is.EqualTo(processed));
                Assert.That(movement.PendingRequests, Is.EqualTo(5 - processed));
                for (int i = 0; i < ids.Length; i++)
                    Assert.That(Read(ids[i]).Position.X > 1, Is.EqualTo(i < processed));
            }
            Assert.That(movement.PeakPendingRequests, Is.EqualTo(5));
            clock.Advance(3);
            foreach (int id in ids)
                Assert.That(Read(id).Position, Is.EqualTo(new Vector3(10, 0, 1)));
            Assert.That(movement.ProcessedRequests, Is.EqualTo(5));
        }

        [Test]
        public void RepeatedOrdersReplacePendingRequestWithoutGrowingQueue()
        {
            Order(Spawn(), new Vector3(10, 0, 1));
            Order(Spawn(), new Vector3(10, 0, 1));
            int id = Spawn();
            Order(id, new Vector3(10, 0, 1));
            clock.Advance(0.05);
            Assert.That(movement.PendingRequests, Is.EqualTo(1));
            for (int i = 0; i < 100; i++)
                Order(id, new Vector3(1, 0, 10 + i % 2));
            clock.Advance(0.05);
            Assert.That(movement.SupersededRequests, Is.EqualTo(100));
            Assert.That(movement.PeakPendingRequests, Is.EqualTo(3));
            Assert.That(movement.PendingRequests, Is.Zero);
            Assert.That(Read(id).Position.X, Is.EqualTo(1));
            Assert.That(Read(id).Destination, Is.EqualTo(new Vector3(1, 0, 11)));
            clock.Advance(3);
            Assert.That(Read(id).Position, Is.EqualTo(new Vector3(1, 0, 11)));
        }

        [Test]
        public void RemovedPendingUnitDoesNotConsumeBudget()
        {
            int[] ids = { Spawn(), Spawn(), Spawn(), Spawn() };
            foreach (int id in ids)
                Order(id, new Vector3(10, 0, 1));
            clock.Advance(0.05);
            units.Remove(ids[2]);
            Assert.That(movement.PendingRequests, Is.EqualTo(1));
            Assert.That(movement.DiscardedRequests, Is.EqualTo(1));
            clock.Advance(0.05);
            Assert.That(movement.ProcessedRequests, Is.EqualTo(3));
            Assert.That(movement.PendingRequests, Is.Zero);
            Assert.That(units.TryGet(ids[2], out _), Is.False);
        }

        [Test]
        public void NewOrderInvalidatesAnAlreadyProcessedRoute()
        {
            int id = Spawn();
            Order(id, new Vector3(10, 0, 1));
            clock.Advance(0.05);
            var before = Read(id).Position;
            Order(Spawn(), new Vector3(10, 0, 1));
            Order(Spawn(), new Vector3(10, 0, 1));
            var goal = new Vector3(before.X, 0, 10);
            Order(id, goal);
            clock.Advance(0.05);
            Assert.That(Read(id).Position, Is.EqualTo(before));
            Assert.That(movement.PendingRequests, Is.EqualTo(1));
            clock.Advance(0.05);
            Assert.That(Read(id).Position.X, Is.EqualTo(before.X));
            Assert.That(Read(id).Position.Z, Is.GreaterThan(before.Z));
            clock.Advance(3);
            Assert.That(Read(id).Position, Is.EqualTo(goal));
        }

        [Test]
        public void UnauthorizedAndUnreachableOrdersDoNotLeavePendingWork()
        {
            int enemy = Spawn(2);
            Assert.That(commands.TrySubmit(new MoveCommand(1, new[] { enemy }, Vector3.One)), Is.False);
            int id = Spawn();
            Order(id, new Vector3(100, 0, 100));
            clock.Advance(0.05);
            Assert.That(Read(id).Destination, Is.Null);
            Assert.That(movement.PendingRequests, Is.Zero);
            Assert.That(movement.ProcessedRequests, Is.EqualTo(1));
            clock.Advance(1);
            Assert.That(movement.ProcessedRequests, Is.EqualTo(1));
        }

        [Test]
        public void InvalidBudgetIsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new MovementSystem(units, clock, pathfindingBudget: 0));
        }
    }
}
