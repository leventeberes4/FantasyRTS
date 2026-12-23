using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class HierarchicalRouteTests
    {
        private readonly List<GatewayTransition> steps = new List<GatewayTransition>();
        private static Vector3 Cell(int x, int z) => new Vector3(x + 0.5f, 0, z + 0.5f);
        private static NavigationWorld World(int width, int depth) =>
            new NavigationWorld(new NavigationGrid(width, depth, 1, Vector3.Zero),
                new[] { new MovementProfile(0, 0, 1) });

        private static HierarchicalRoutePlanner Planner(NavigationProfileSnapshot snapshot, int sx, int sz) =>
            new HierarchicalRoutePlanner(new SectorTopologyBuilder(new SectorLayout(snapshot.Width, snapshot.Depth, sx, sz))
                .Build(snapshot));

        [Test]
        public void SameSectorRouteHasExactWeightedCellCost()
        {
            var snapshot = World(8, 8).BuildProfileSnapshot(0);
            var planner = Planner(snapshot, 4, 4);
            var result = planner.FindRoute(snapshot, Cell(0, 0), Cell(3, 2), steps);
            Assert.That(result.Reachable, Is.True);
            Assert.That(result.Cost, Is.EqualTo(38u));
            Assert.That(steps.Count, Is.EqualTo(1));
            Assert.That(steps[0].FromGateway, Is.EqualTo(-1));
            Assert.That(steps[0].ToGateway, Is.EqualTo(-1));
            Assert.That(planner.FindRoute(snapshot, Cell(1, 1), Cell(1, 1), steps).Cost, Is.Zero);
        }

        [Test]
        public void MultiSectorRouteContainsOrderedValidCrossings()
        {
            var snapshot = World(12, 4).BuildProfileSnapshot(0);
            var result = Planner(snapshot, 4, 4).FindRoute(snapshot, Cell(0, 1), Cell(11, 1), steps);
            Assert.That(result.Reachable, Is.True);
            Assert.That(result.Cost, Is.EqualTo(110u));
            int crossings = 0;
            uint cost = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (i > 0) Assert.That(step.FromCell, Is.EqualTo(steps[i - 1].ToCell));
                cost += step.Cost;
                if (step.Kind != SectorEdgeKind.CrossSector) continue;
                crossings++;
                Assert.That(step.ToCell, Is.EqualTo(step.FromCell + 1));
                Assert.That(snapshot.TryGetTransitionCost(step.FromCell % 12, step.FromCell / 12,
                    NavigationDirection.East, out uint edge), Is.True);
                Assert.That(step.Cost, Is.EqualTo(edge));
            }
            Assert.That(crossings, Is.EqualTo(2));
            Assert.That(cost, Is.EqualTo(result.Cost));
        }

        [Test]
        public void DetourAndDisconnectedSameSectorCanUseExternalConnections()
        {
            var world = World(8, 8);
            for (int x = 0; x < 4; x++) world.TrySetStaticBlocked(x, 2);
            var snapshot = world.BuildProfileSnapshot(0);
            var result = Planner(snapshot, 4, 4).FindRoute(snapshot, Cell(1, 1), Cell(1, 3), steps);
            Assert.That(result.Reachable, Is.True);
            Assert.That(result.Cost, Is.EqualTo(Reference(snapshot, new SectorLayout(8, 8, 4, 4), 9, 25)));
            Assert.That(steps.Exists(step => step.Kind == SectorEdgeKind.CrossSector), Is.True);
        }

        [Test]
        public void DisconnectedWorldAndInvalidEndpointsClearOutput()
        {
            var world = World(8, 4);
            for (int z = 0; z < 4; z++) world.TrySetStaticBlocked(3, z);
            var snapshot = world.BuildProfileSnapshot(0);
            var planner = Planner(snapshot, 4, 4);
            Assert.That(planner.FindRoute(snapshot, Cell(0, 0), Cell(1, 1), steps).Reachable, Is.True);
            Assert.That(planner.FindRoute(snapshot, Cell(0, 0), Cell(7, 0), steps).Status,
                Is.EqualTo(HierarchicalRouteStatus.Unreachable));
            Assert.That(steps, Is.Empty);
            Assert.That(planner.FindRoute(snapshot, Cell(3, 0), Cell(7, 0), steps).Status,
                Is.EqualTo(HierarchicalRouteStatus.InvalidEndpoint));
            Assert.That(planner.FindRoute(snapshot, Cell(0, 0), Cell(8, 0), steps).Status,
                Is.EqualTo(HierarchicalRouteStatus.InvalidEndpoint));
        }

        [Test]
        public void ProfilesCannotShareIncompatibleTopologyOrNarrowCrossings()
        {
            var grid = new NavigationGrid(6, 3, 2, Vector3.Zero);
            // Block boundary-adjacent cells on its two sides, leaving wide endpoints.
            foreach (int x in new[] { 2, 3 })
            {
                grid.TrySetBlocked(x, 0);
                grid.TrySetBlocked(x, 2);
            }
            var world = new NavigationWorld(grid, new[] { new MovementProfile(0, 0.5f, 1),
                new MovementProfile(1, 1, 1) });
            var small = world.BuildProfileSnapshot(0);
            var large = world.BuildProfileSnapshot(1);
            var from = new Vector3(1, 0, 3);
            var to = new Vector3(11, 0, 3);
            var planner = Planner(small, 3, 3);
            Assert.That(planner.FindRoute(small, from, to, steps).Reachable, Is.True);
            Assert.That(planner.FindRoute(large, from, to, steps).Status, Is.EqualTo(HierarchicalRouteStatus.SnapshotMismatch));
            Assert.That(Planner(large, 3, 3).FindRoute(large, from, to, steps).Status,
                Is.EqualTo(HierarchicalRouteStatus.Unreachable));
        }

        [Test]
        public void WeightedRoutePrefersLongerLowCostMovement()
        {
            var world = World(9, 6);
            for (int x = 2; x < 8; x++)
                for (int z = 0; z < 3; z++)
                    world.TrySetTraversalCost(x, z, 20);
            var snapshot = world.BuildProfileSnapshot(0);
            var layout = new SectorLayout(9, 6, 3, 3);
            var result = Planner(snapshot, 3, 3).FindRoute(snapshot, Cell(0, 1), Cell(8, 1), steps);
            Assert.That(result.Reachable, Is.True);
            Assert.That(result.Cost, Is.EqualTo(Reference(snapshot, layout, 9, 17)));
            Assert.That(result.Cost, Is.LessThan(8u * 10u * 20u));
            Assert.That(steps.Exists(step => step.FromSector >= 3 || step.ToSector >= 3), Is.True);
        }

        [Test]
        public void SnapshotIdentityAndRevisionPreventStaleRoutes()
        {
            var world = World(8, 4);
            var snapshot = world.BuildProfileSnapshot(0);
            var planner = Planner(snapshot, 4, 4);
            Assert.That(planner.FindRoute(snapshot, Cell(0, 0), Cell(7, 0), steps).Reachable, Is.True);
            var unrelated = World(8, 4).BuildProfileSnapshot(0);
            Assert.That(planner.FindRoute(unrelated, Cell(0, 0), Cell(7, 0), steps).Status,
                Is.EqualTo(HierarchicalRouteStatus.SnapshotMismatch));
            world.TrySetStaticBlocked(2, 0);
            var changed = world.BuildProfileSnapshot(0);
            Assert.That(planner.FindRoute(changed, Cell(0, 0), Cell(7, 0), steps).Status,
                Is.EqualTo(HierarchicalRouteStatus.SnapshotMismatch));
            Assert.That(steps, Is.Empty);
            Assert.That(Planner(changed, 4, 4).FindRoute(changed, Cell(0, 0), Cell(7, 0), steps).Revision,
                Is.EqualTo(world.Revision));
        }

        [Test]
        public void ReusedPlannerMatchesFullGridReferenceAcrossWeightedMaps()
        {
            var random = new Random(41);
            for (int map = 0; map < 6; map++)
            {
                var world = World(9, 7);
                for (int z = 0; z < 7; z++)
                for (int x = 0; x < 9; x++)
                {
                    world.TrySetStaticBlocked(x, z, random.NextDouble() < 0.2);
                    world.TrySetTraversalCost(x, z, (ushort)random.Next(1, 5));
                }
                var snapshot = world.BuildProfileSnapshot(0);
                var layout = new SectorLayout(9, 7, 4, 3);
                var planner = Planner(snapshot, 4, 3);
                for (int i = 0; i < 40; i++)
                {
                    int a = random.Next(63), b = random.Next(63);
                    uint expected = Reference(snapshot, layout, a, b);
                    var result = planner.FindRoute(snapshot, Cell(a % 9, a / 9), Cell(b % 9, b / 9), steps);
                    Assert.That(result.Cost, Is.EqualTo(expected), $"map {map}, {a} -> {b}");
                    Assert.That(result.Reachable, Is.EqualTo(expected != uint.MaxValue));
                    if (!result.Reachable) Assert.That(steps, Is.Empty);
                }
            }
        }

        // Full-grid forward Dijkstra using the same cardinal-only sector boundary rule.
        private static uint Reference(NavigationProfileSnapshot snapshot, SectorLayout layout, int start, int end)
        {
            if (!snapshot.IsWalkable(start % snapshot.Width, start / snapshot.Width) ||
                !snapshot.IsWalkable(end % snapshot.Width, end / snapshot.Width))
                return uint.MaxValue;
            var costs = new Dictionary<int, uint> { [start] = 0 };
            var visited = new HashSet<int>();
            while (true)
            {
                uint best = uint.MaxValue;
                int current = -1;
                foreach (var pair in costs)
                    if (!visited.Contains(pair.Key) && pair.Value < best)
                    {
                        best = pair.Value;
                        current = pair.Key;
                    }
                if (current < 0 || current == end) return best;
                visited.Add(current);
                int x = current % snapshot.Width, z = current / snapshot.Width;
                layout.TryGetSectorId(x, z, out int sector);
                for (int d = 0; d < 8; d++)
                {
                    var direction = (NavigationDirection)d;
                    NavigationDirections.TryOffset(direction, out int dx, out int dz);
                    if (!snapshot.TryGetTransitionCost(x, z, direction, out uint edge)) continue;
                    layout.TryGetSectorId(x + dx, z + dz, out int nextSector);
                    if (sector != nextSector && dx != 0 && dz != 0) continue;
                    int next = (z + dz) * snapshot.Width + x + dx;
                    uint candidate = best + edge;
                    if (!costs.TryGetValue(next, out uint known) || candidate < known)
                        costs[next] = candidate;
                }
            }
        }
    }
}
