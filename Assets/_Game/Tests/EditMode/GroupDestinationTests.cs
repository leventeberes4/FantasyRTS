using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class GroupDestinationTests
    {
        [TestCase(1)]
        [TestCase(10)]
        [TestCase(100)]
        [TestCase(1000)]
        public void NormalCommandSharesDestinationWithoutAllocatingOffsets(int count)
        {
            var registry = new UnitRegistry();
            var clock = new SimulationClock();
            var queue = new MoveCommandQueue(registry, clock);
            var ids = new int[count];
            var center = new Vector3(12, 3, 25);
            for (int i = 0; i < count; i++)
                ids[i] = registry.Register(1, new Vector3(i, 3, -60), 100, 100);

            Assert.That(queue.TrySubmit(new MoveCommand(1, ids, center)), Is.True);
            clock.Advance(0.05);
            long group = 0;
            foreach (var unit in registry.Units)
            {
                Assert.That(unit.Destination, Is.EqualTo(center));
                if (group == 0) group = unit.SharedMoveId;
                Assert.That(unit.SharedMoveId, Is.EqualTo(group));
            }
            Assert.That(group > 0, Is.EqualTo(count > 1));
        }

        [Test]
        public void UnitsConvergeAndSettleAtPhysicalClearance()
        {
            var registry = new UnitRegistry();
            var clock = new SimulationClock();
            var queue = new MoveCommandQueue(registry, clock);
            using var movement = new MovementSystem(registry, clock);
            var ids = new int[10];
            var center = new Vector3(12, 0, 25);
            for (int i = 0; i < ids.Length; i++)
                ids[i] = registry.Register(1, new Vector3(i * 2, 0, 5), 100, 100, 8);
            queue.TrySubmit(new MoveCommand(1, ids, center));
            clock.Advance(25);
            foreach (int id in ids)
            {
                registry.TryGet(id, out var unit);
                Assert.That(unit.Destination, Is.Null, $"Unit {id} at {unit.Position}");
                Assert.That(Vector3.Distance(unit.Position, center), Is.LessThan(7));
                Assert.That(unit.SharedMoveId, Is.GreaterThan(0));
                foreach (int otherId in ids)
                {
                    if (otherId <= id) continue;
                    registry.TryGet(otherId, out var other);
                    Assert.That(Vector3.Distance(unit.Position, other.Position),
                        Is.GreaterThanOrEqualTo(1 + MovementSystem.DefaultSettlementGap - 0.002f));
                }
            }
        }

        [TestCase(36, 6)]
        [TestCase(100, 10)]
        public void RepeatedChangingOrdersStillProduceACompactRestingGroup(int count, int columns)
        {
            var registry = new UnitRegistry();
            var clock = new SimulationClock();
            var queue = new MoveCommandQueue(registry, clock);
            using var movement = new MovementSystem(registry, clock);
            var ids = new int[count];
            for (int i = 0; i < ids.Length; i++)
                ids[i] = registry.Register(1, new Vector3(i % columns * 2, 0, i / columns * 2), 100, 100, 8);
            for (int i = 0; i < 10; i++)
            {
                queue.TrySubmit(new MoveCommand(1, ids, new Vector3(30 + i % 2 * 4, 0, 25 + i % 3 * 3)));
                clock.Advance(0.25);
            }
            var goal = new Vector3(35, 0, 30);
            queue.TrySubmit(new MoveCommand(1, ids, goal));
            for (int tick = 0; tick < 1800; tick++)
            {
                clock.Advance(0.05);
                Assert.That(movement.SteeringAlternativeChecks, Is.LessThanOrEqualTo(4096));
            }
            foreach (int id in ids)
            {
                registry.TryGet(id, out var unit);
                Assert.That(unit.Destination, Is.Null, $"Unit {id} at {unit.Position}");
                float compactRadius = (1 + MovementSystem.DefaultSettlementGap) *
                    ((float)System.Math.Sqrt(count) + 1) * 0.85f +
                    (1 + MovementSystem.DefaultSettlementGap) * 0.5f;
                Assert.That(Vector3.Distance(unit.Position, goal), Is.LessThanOrEqualTo(compactRadius));
            }
            foreach (int id in ids)
            {
                registry.TryGet(id, out var unit);
                foreach (int otherId in ids)
                {
                    if (otherId <= id) continue;
                    registry.TryGet(otherId, out var other);
                    Assert.That(Vector3.Distance(unit.Position, other.Position),
                        Is.GreaterThanOrEqualTo(1 + MovementSystem.DefaultSettlementGap - 0.002f),
                        $"Units {id} ({unit.Position}) and {otherId} ({other.Position})");
                }
            }
        }
    }
}
