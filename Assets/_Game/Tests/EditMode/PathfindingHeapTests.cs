using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class PathfindingHeapTests
    {
        [Test]
        public void ExtractsByScoreThenCostThenCell()
        {
            var heap = new PathfindingHeap(5);
            heap.InsertOrUpdate(3, 10, 4);
            heap.InsertOrUpdate(2, 10, 4);
            heap.InsertOrUpdate(1, 10, 2);
            heap.InsertOrUpdate(4, 8, 7);
            heap.InsertOrUpdate(0, 12, 1);
            foreach (int expected in new[] { 4, 1, 2, 3, 0 })
            {
                Assert.That(heap.TryExtractMin(out var node), Is.True);
                Assert.That(node.Cell, Is.EqualTo(expected));
            }
            Assert.That(heap.TryExtractMin(out _), Is.False);
        }

        [Test]
        public void UpdatesPrioritiesInBothDirectionsAndReinsertsExtractedCells()
        {
            var heap = new PathfindingHeap(3);
            heap.InsertOrUpdate(0, 4, 0);
            heap.InsertOrUpdate(1, 6, 1);
            heap.InsertOrUpdate(2, 8, 2);
            heap.InsertOrUpdate(2, 2, 2);
            heap.InsertOrUpdate(2, 10, 2);
            heap.InsertOrUpdate(1, 1, 1);
            Assert.That(heap.Count, Is.EqualTo(3));
            Assert.That(heap.TryExtractMin(out var node), Is.True);
            Assert.That(node.Cell, Is.EqualTo(1));
            heap.InsertOrUpdate(1, 20, 1);
            foreach (int expected in new[] { 0, 2, 1 })
            {
                Assert.That(heap.TryExtractMin(out node), Is.True);
                Assert.That(node.Cell, Is.EqualTo(expected));
            }
        }

        [Test]
        public void EmptyAndCapacityLimitsAreSafeAcrossReuse()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new PathfindingHeap(0));
            var heap = new PathfindingHeap(5);
            Assert.Throws<ArgumentOutOfRangeException>(() => heap.InsertOrUpdate(-1, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => heap.InsertOrUpdate(5, 0, 0));
            for (int round = 0; round < 100; round++)
            {
                Assert.That(heap.TryExtractMin(out _), Is.False);
                for (int cell = 4; cell >= 0; cell--)
                    heap.InsertOrUpdate(cell, round, 0);
                Assert.That(heap.Count, Is.EqualTo(5));
                Assert.That(heap.TryExtractMin(out var node), Is.True);
                Assert.That(node.Cell, Is.Zero);
                heap.Clear();
                Assert.That(heap.Count, Is.Zero);
            }
        }

        [Test]
        public void RepeatedPathsMatchPreviousSortedSetImplementation()
        {
            var random = new Random(317);
            for (int map = 0; map < 12; map++)
            {
                var grid = new NavigationGrid(13, 9, 1, Vector3.Zero);
                for (int z = 0; z < grid.Depth; z++)
                    for (int x = 0; x < grid.Width; x++)
                        grid.TrySetBlocked(x, z, random.NextDouble() < 0.25);
                var finder = new GridPathfinder(grid);
                for (int order = 0; order < 40; order++)
                {
                    var start = new Vector3(random.Next(grid.Width) + 0.5f, 0, random.Next(grid.Depth) + 0.5f);
                    var goal = new Vector3(random.Next(grid.Width) + 0.5f, 0, random.Next(grid.Depth) + 0.5f);
                    bool expected = Legacy(grid, finder, start, goal, out var oldPath);
                    Assert.That(finder.TryFindPath(start, goal, out var path), Is.EqualTo(expected));
                    CollectionAssert.AreEqual(oldPath, path);
                }
            }
        }

        // Reference implementation of the former frontier semantics, including stale entries.
        private static bool Legacy(NavigationGrid grid, GridPathfinder finder, Vector3 start, Vector3 goal,
            out List<Vector3> waypoints)
        {
            waypoints = new List<Vector3>();
            if (!grid.TryWorldToCell(start, out int sx, out int sz) || !grid.IsWalkable(sx, sz)
                || !grid.TryWorldToCell(goal, out int gx, out int gz) || !grid.IsWalkable(gx, gz))
                return false;
            if (finder.CanTraverse(start, goal))
            {
                waypoints.Add(goal);
                return true;
            }

            int width = grid.Width, first = sz * width + sx, last = gz * width + gx;
            var open = new SortedSet<(int score, int cost, int cell)>();
            var costs = new Dictionary<int, int> { [first] = 0 };
            var parents = new Dictionary<int, int>();
            open.Add((Estimate(sx, sz), 0, first));
            while (open.Count > 0)
            {
                var current = open.Min;
                open.Remove(current);
                if (current.cost != costs[current.cell])
                    continue;
                if (current.cell == last)
                {
                    waypoints.Add(goal);
                    for (int id = parents[last]; id != first; id = parents[id])
                    {
                        grid.TryGetCellCenter(id % width, id / width, out var center);
                        waypoints.Add(center);
                    }
                    waypoints.Reverse();
                    return true;
                }
                int x = current.cell % width, z = current.cell / width;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if ((dx == 0 && dz == 0) || !grid.IsWalkable(nx, nz))
                        continue;
                    bool diagonal = dx != 0 && dz != 0;
                    if (diagonal && (!grid.IsWalkable(nx, z) || !grid.IsWalkable(x, nz)))
                        continue;
                    int next = nz * width + nx;
                    int cost = current.cost + (diagonal ? 14 : 10);
                    if (costs.TryGetValue(next, out int known) && cost >= known)
                        continue;
                    costs[next] = cost;
                    parents[next] = current.cell;
                    open.Add((cost + Estimate(nx, nz), cost, next));
                }
            }
            return false;

            int Estimate(int x, int z)
            {
                int dx = Math.Abs(gx - x), dz = Math.Abs(gz - z);
                return 10 * Math.Max(dx, dz) + 4 * Math.Min(dx, dz);
            }
        }
    }
}
