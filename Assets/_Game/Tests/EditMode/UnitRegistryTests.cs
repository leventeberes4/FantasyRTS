using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class UnitRegistryTests
    {
        [Test]
        public void PositionUpdatePreservesOtherFieldsAndDoesNotRecreateRemovedUnits()
        {
            var registry = new UnitRegistry();
            int id = registry.Register(3, Vector3.Zero, 42, 100);
            Assert.That(registry.TrySetPosition(id, Vector3.One), Is.True);
            Assert.That(registry.TryGet(id, out var unit), Is.True);
            Assert.That(unit.Position, Is.EqualTo(Vector3.One));
            Assert.That(unit.UnitId, Is.EqualTo(id));
            Assert.That(unit.OwnerId, Is.EqualTo(3));
            Assert.That(unit.CurrentHealth, Is.EqualTo(42));
            Assert.That(unit.MaxHealth, Is.EqualTo(100));
            registry.Remove(id);
            Assert.That(registry.TrySetPosition(id, Vector3.Zero), Is.False);
            Assert.That(registry.Count, Is.Zero);
        }

        [Test]
        public void IdenticalUnitsReceiveDistinctIds()
        {
            var registry = new UnitRegistry();
            int first = registry.Register(2, Vector3.Zero, 50, 100);
            int second = registry.Register(2, Vector3.Zero, 50, 100);

            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(registry.Count, Is.EqualTo(2));
        }

        [Test]
        public void RemovalOnlyAffectsTheRequestedUnitAndRetiresItsId()
        {
            var registry = new UnitRegistry();
            int first = registry.Register(1, Vector3.Zero, 20, 30);
            int second = registry.Register(2, Vector3.One, 30, 30);

            Assert.That(registry.Remove(first), Is.True);
            Assert.That(registry.Remove(first), Is.False);
            Assert.That(registry.Count, Is.EqualTo(1));
            Assert.That(registry.TryGet(second, out var remaining), Is.True);
            Assert.That(remaining.UnitId, Is.EqualTo(second));

            int third = registry.Register(1, Vector3.Zero, 20, 30);
            Assert.That(third, Is.Not.EqualTo(first));
            Assert.That(registry.TryGet(first, out _), Is.False);
        }

        [Test]
        public void ThousandUnitsRetainAllFieldsAfterRegistration()
        {
            var registry = new UnitRegistry();
            var ids = new int[1000];
            var unique = new HashSet<int>();

            for (int i = 0; i < ids.Length; i++)
            {
                ids[i] = registry.Register(i % 4, new Vector3(i, 0.5f, -i), i + 1, i + 100);
                Assert.That(unique.Add(ids[i]), Is.True);
            }

            Assert.That(registry.Count, Is.EqualTo(ids.Length));
            for (int i = 0; i < ids.Length; i++)
            {
                Assert.That(registry.TryGet(ids[i], out var unit), Is.True);
                Assert.That(unit.UnitId, Is.EqualTo(ids[i]));
                Assert.That(unit.OwnerId, Is.EqualTo(i % 4));
                Assert.That(unit.Position, Is.EqualTo(new Vector3(i, 0.5f, -i)));
                Assert.That(unit.CurrentHealth, Is.EqualTo(i + 1));
                Assert.That(unit.MaxHealth, Is.EqualTo(i + 100));
            }
        }
    }
}
