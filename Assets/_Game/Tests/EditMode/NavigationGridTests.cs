using System;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class NavigationGridTests
    {
        private readonly NavigationGrid map = new NavigationGrid(100, 100, 2, new Vector3(-100, 0, -100));

        [TestCase(-100f, -100f, 0, 0)]
        [TestCase(-98f, -98.01f, 1, 0)]
        [TestCase(-0.001f, 0f, 49, 50)]
        [TestCase(99.99f, 99.99f, 99, 99)]
        public void ResolvesXZIgnoringHeight(float x, float z, int column, int row)
        {
            Assert.That(map.TryWorldToCell(new Vector3(x, 500, z), out int cx, out int cz), Is.True);
            Assert.That(cx, Is.EqualTo(column));
            Assert.That(cz, Is.EqualTo(row));
        }

        [Test]
        public void AllCentersRoundTripOnOffsetRectangularGrid()
        {
            var grid = new NavigationGrid(7, 3, 0.75f, new Vector3(-5, 2, 4));
            for (int z = 0; z < grid.Depth; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                Assert.That(grid.TryGetCellCenter(x, z, out var center), Is.True);
                Assert.That(center.Y, Is.EqualTo(2));
                Assert.That(grid.TryWorldToCell(center, out int cx, out int cz), Is.True);
                Assert.That((cx, cz), Is.EqualTo((x, z)));
            }
        }

        [TestCase(-100.01f, 0f)]
        [TestCase(100f, 0f)]
        [TestCase(0f, -100.01f)]
        [TestCase(0f, 100f)]
        [TestCase(float.NaN, 0f)]
        [TestCase(0f, float.PositiveInfinity)]
        public void OutsidePositionsAreNotWalkable(float x, float z)
        {
            var position = new Vector3(x, 0, z);
            Assert.That(map.TryWorldToCell(position, out _, out _), Is.False);
            Assert.That(map.IsWalkable(position), Is.False);
        }

        [Test]
        public void InvalidCoordinatesCannotWrapIntoAdjacentRows()
        {
            Assert.That(map.TrySetBlocked(100, 0), Is.False);
            Assert.That(map.TrySetBlocked(-1, 1), Is.False);
            Assert.That(map.TryGetCellCenter(0, 100, out _), Is.False);
            Assert.That(map.IsWalkable(0, -1), Is.False);
            Assert.That(map.IsWalkable(0, 1), Is.True);
            Assert.That(map.IsWalkable(99, 0), Is.True);
        }

        [Test]
        public void CanBlockAndReopenAnIndividualCell()
        {
            var grid = new NavigationGrid(2, 2, 1, Vector3.Zero);
            Assert.That(grid.TrySetBlocked(0, 0), Is.True);
            Assert.That(grid.IsWalkable(Vector3.Zero), Is.False);
            Assert.That(grid.IsWalkable(1, 0), Is.True);
            Assert.That(grid.TrySetBlocked(0, 0, false), Is.True);
            Assert.That(grid.IsWalkable(Vector3.Zero), Is.True);
        }

        [Test]
        public void FootprintClipsToMapAndOnlyBlocksOverlappingCells()
        {
            var grid = new NavigationGrid(4, 3, 2, Vector3.Zero);
            grid.BlockRectangle(new Vector3(-3, 0, 1.5f), new Vector3(4, 5, 4));
            grid.BlockRectangle(new Vector3(6, 0, 2), new Vector3(6, 0, 5));
            for (int z = 0; z < 3; z++)
            for (int x = 0; x < 4; x++)
                Assert.That(grid.IsWalkable(x, z), Is.EqualTo(x >= 2 || z >= 2));
        }

        [TestCase(0, 1, 1f)]
        [TestCase(1, -1, 1f)]
        [TestCase(1, 1, 0f)]
        [TestCase(1, 1, float.NaN)]
        public void RejectsInvalidConfiguration(int width, int depth, float size)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new NavigationGrid(width, depth, size, Vector3.Zero));
        }
    }
}
