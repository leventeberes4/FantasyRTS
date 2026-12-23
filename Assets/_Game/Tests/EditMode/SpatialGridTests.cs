using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class SpatialGridTests
    {
        [Test]
        public void RadiusIncludesBoundaryIgnoresHeightAndRejectsSquareCorners()
        {
            var units = new UnitRegistry(2.5f);
            int center = units.Register(1, new Vector3(0, 100, 0), 10, 10);
            int edge = units.Register(2, new Vector3(-3, -20, 4), 10, 10);
            units.Register(1, new Vector3(-4, 0, 4), 10, 10);
            units.Register(1, new Vector3(5.001f, 0, 0), 10, 10);

            CollectionAssert.AreEquivalent(new[] { center }, units.QueryRadius(Vector3.Zero, 0));
            CollectionAssert.AreEquivalent(new[] { center, edge }, units.QueryRadius(Vector3.Zero, 5));
        }

        [Test]
        public void TeleportAndRemovalKeepOtherCellMembersDiscoverable()
        {
            var units = new UnitRegistry(1);
            var start = new Vector3(-0.1f, 0, -0.1f);
            var end = new Vector3(20, 0, -30);
            int id = units.Register(1, start, 10, 10);
            int other = units.Register(1, start, 10, 10);
            units.TrySetPosition(id, end);
            CollectionAssert.AreEquivalent(new[] { other }, units.QueryRadius(start, 0));
            CollectionAssert.AreEquivalent(new[] { id }, units.QueryRadius(end, 0));
            CollectionAssert.AreEquivalent(new[] { other, id }, units.QueryRadius(start, 100));
            units.Remove(id);
            Assert.That(units.QueryRadius(end, 1), Is.Empty);
            CollectionAssert.AreEquivalent(new[] { other }, units.QueryRadius(start, 100));
        }

        [Test]
        public void TickMovementUsesCurrentPositionAcrossCellBoundaries()
        {
            var units = new UnitRegistry(1);
            var clock = new SimulationClock();
            var commands = new MoveCommandQueue(units, clock);
            new MovementSystem(units, clock);
            int id = units.Register(1, -Vector3.UnitX, 10, 10, 20);
            commands.TrySubmit(new MoveCommand(1, new[] { id }, Vector3.UnitX));
            clock.Advance(0.05);
            CollectionAssert.AreEqual(new[] { id }, units.QueryRadius(Vector3.Zero, 0));
            Assert.That(units.QueryRadius(-Vector3.UnitX, 0), Is.Empty);
            clock.Advance(0.05);
            CollectionAssert.AreEqual(new[] { id }, units.QueryRadius(Vector3.UnitX, 0));
            CollectionAssert.AreEqual(new[] { id }, units.QueryRadius(Vector3.Zero, 10));
        }

        [TestCase(0.75f)]
        [TestCase(10f)]
        [TestCase(50f)]
        public void ThousandUnitsMatchHorizontalDistanceChecks(float cellSize)
        {
            var units = new UnitRegistry(cellSize);
            for (int i = 0; i < 1000; i++)
                units.Register(i % 2, new Vector3(i % 40 - 20, i, i / 40 - 12), 10, 10);

            var center = new Vector3(-1.5f, 0, 2);
            foreach (float radius in new[] { 0.5f, 3f, 11.25f, 1000000f })
            {
                var expected = new List<int>();
                foreach (var unit in units.Units)
                {
                    Vector3 delta = unit.Position - center;
                    delta.Y = 0;
                    if (delta.Length() <= radius)
                        expected.Add(unit.UnitId);
                }
                CollectionAssert.AreEquivalent(expected, units.QueryRadius(center, radius));
            }
        }

        [TestCase(-1f)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NaN)]
        public void InvalidSizesAndRadiiAreRejected(float value)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnitRegistry(value));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnitRegistry().QueryRadius(Vector3.Zero, value));
        }

        [Test]
        public void ZeroCellSizeIsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnitRegistry(0));
        }
    }
}
