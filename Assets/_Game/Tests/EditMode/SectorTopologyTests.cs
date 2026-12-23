using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class SectorTopologyTests
    {
        private static NavigationWorld World(int width, int depth, float size = 1) =>
            new NavigationWorld(new NavigationGrid(width, depth, size, Vector3.Zero),
                new[] { new MovementProfile(0, 0, MovementProfile.LandTerrain) });

        private static SectorTopology Build(NavigationWorld world, int sx, int sz, int profile = 0) =>
            new SectorTopologyBuilder(new SectorLayout(world.Width, world.Depth, sx, sz))
                .Build(world.BuildProfileSnapshot(profile));

        [Test]
        public void DefaultLayoutPartitionsEveryCellIncludingPartialSectors()
        {
            var layout = new SectorLayout(100, 100);
            Assert.That(layout.SectorCount, Is.EqualTo(49));
            Assert.That(layout.GetSector(48).Width, Is.EqualTo(4));
            Assert.That(layout.GetSector(48).Depth, Is.EqualTo(4));
            int total = 0;
            for (int id = 0; id < layout.SectorCount; id++)
            {
                var b = layout.GetSector(id);
                total += b.Width * b.Depth;
                for (int z = b.MinZ; z < b.MaxZExclusive; z++)
                for (int x = b.MinX; x < b.MaxXExclusive; x++)
                {
                    Assert.That(layout.TryGetLocalCell(x, z, out int sector, out int local), Is.True);
                    Assert.That(sector, Is.EqualTo(id));
                    Assert.That(layout.TryGetWorldCell(sector, local, out int rx, out int rz), Is.True);
                    Assert.That((rx, rz), Is.EqualTo((x, z)));
                }
            }
            Assert.That(total, Is.EqualTo(10000));
            Assert.That(layout.TryGetWorldCell(48, 4, out _, out _), Is.False);
            Assert.That(layout.TryGetWorldCell(48, 64, out _, out _), Is.False);
            Assert.That(layout.TryGetSectorId(100, 99, out _), Is.False);
            Assert.That(layout.TryGetSectorId(-1, 0, out _), Is.False);
        }

        [Test]
        public void NonSquareAndOneCellSectorsRoundTrip()
        {
            var layout = new SectorLayout(7, 5, 3, 1);
            Assert.That(layout.SectorCount, Is.EqualTo(15));
            Assert.That(layout.TryGetLocalCell(6, 4, out int id, out int local), Is.True);
            Assert.That(id, Is.EqualTo(14));
            Assert.That(local, Is.Zero);
            Assert.That(layout.TryGetWorldCell(id, local, out int x, out int z), Is.True);
            Assert.That((x, z), Is.EqualTo((6, 4)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new SectorLayout(5, 5, 0, 1));
            var topology = Build(World(3, 2), 1, 1);
            Assert.That(topology.GatewayCount, Is.EqualTo(6));
            Assert.That(topology.PortalCount, Is.EqualTo(7));
            Assert.That(topology.EdgeCount, Is.EqualTo(14));
        }

        [Test]
        public void OpenBoundariesProduceContiguousSpansAndUniqueGatewayIds()
        {
            var topology = Build(World(5, 5), 3, 3);
            Assert.That(topology.PortalCount, Is.EqualTo(4));
            Assert.That(topology.PairCount, Is.EqualTo(10));
            var first = topology.GetPortal(0);
            Assert.That((first.SectorA, first.SectorB, first.PairCount), Is.EqualTo((0, 1, 3)));
            Assert.That(first.BoundarySide, Is.EqualTo(NavigationDirection.East));
            for (int i = first.FirstPair; i < first.FirstPair + first.PairCount; i++)
            {
                var pair = topology.GetPair(i);
                Assert.That(pair.BCell, Is.EqualTo(pair.ACell + 1));
                Assert.That(pair.CostAB, Is.EqualTo(10u));
                Assert.That(pair.CostBA, Is.EqualTo(10u));
            }
            // The corner cell of a sector belongs to both its north and east portals.
            int shared = topology.GetGatewayId(2, 2);
            int references = 0;
            for (int i = 0; i < topology.PairCount; i++)
                if (topology.GetPair(i).ANode == shared || topology.GetPair(i).BNode == shared)
                    references++;
            Assert.That(references, Is.EqualTo(2));
            var seen = new HashSet<int>();
            for (int i = 0; i < topology.GatewayCount; i++)
                Assert.That(seen.Add(topology.GetGateway(i).Cell), Is.True);
        }

        [Test]
        public void ObstacleInterruptionsSplitPortalsAndBlockedBoundaryHasNone()
        {
            var world = World(6, 5);
            world.TrySetStaticBlocked(2, 2);
            var topology = Build(world, 3, 5);
            Assert.That(topology.PortalCount, Is.EqualTo(2));
            Assert.That(topology.GetPortal(0).PairCount, Is.EqualTo(2));
            Assert.That(topology.GetPortal(1).PairCount, Is.EqualTo(2));
            Assert.That(topology.GetPair(2).ACell, Is.EqualTo(3 * 6 + 2));
            for (int z = 0; z < 5; z++) world.TrySetStaticBlocked(2, z);
            var blocked = Build(world, 3, 5);
            Assert.That(blocked.PortalCount, Is.Zero);
            Assert.That(blocked.GatewayCount, Is.Zero);
            Assert.That(blocked.EdgeCount, Is.Zero);
        }

        [Test]
        public void PortalAccessibilityDependsOnClearanceProfile()
        {
            var grid = new NavigationGrid(6, 3, 2, Vector3.Zero);
            for (int x = 0; x < 6; x++)
            {
                grid.TrySetBlocked(x, 0);
                grid.TrySetBlocked(x, 2);
            }
            var world = new NavigationWorld(grid, new[]
            {
                new MovementProfile(0, 0.5f, 1),
                new MovementProfile(1, 1f, 1)
            });
            var builder = new SectorTopologyBuilder(new SectorLayout(6, 3, 3, 3));
            var small = builder.Build(world.BuildProfileSnapshot(0));
            var large = builder.Build(world.BuildProfileSnapshot(1));
            Assert.That(small.PortalCount, Is.EqualTo(1));
            Assert.That(small.GetPortal(0).PairCount, Is.EqualTo(1));
            Assert.That(large.PortalCount, Is.Zero);
            Assert.That(large.GetComponent(2, 1), Is.EqualTo(-1));
            Assert.That(small.GetGateway(0).Id, Is.Zero);
            Assert.That(small.Profile.Id, Is.Zero);
            Assert.That(large.Profile.Id, Is.EqualTo(1));
        }

        [Test]
        public void ComponentsExcludeFalseIntraSectorConnectionsAndDiagonalCorners()
        {
            var world = World(9, 5);
            for (int x = 3; x < 6; x++) world.TrySetStaticBlocked(x, 2);
            var topology = Build(world, 3, 5);
            Assert.That(topology.GetSector(1).ComponentCount, Is.EqualTo(2));
            int upper = topology.GetGatewayId(3, 0);
            int lower = topology.GetGatewayId(5, 4);
            Assert.That(topology.GetGateway(upper).ComponentId, Is.Not.EqualTo(topology.GetGateway(lower).ComponentId));
            Assert.That(HasEdge(topology, upper, lower), Is.False);
            Assert.That(HasEdge(topology, lower, upper), Is.False);
            Assert.That(HasEdge(topology, upper, topology.GetGatewayId(5, 0)), Is.True);

            var corners = World(2, 2);
            corners.TrySetStaticBlocked(1, 0);
            corners.TrySetStaticBlocked(0, 1);
            var isolated = Build(corners, 2, 2);
            Assert.That(isolated.GetSector(0).ComponentCount, Is.EqualTo(2));
            Assert.That(isolated.GetComponent(0, 0), Is.Not.EqualTo(isolated.GetComponent(1, 1)));
        }

        [Test]
        public void DirectedPortalAndIntraSectorCostsMatchSnapshotAndReverseAdjacency()
        {
            var world = World(6, 3);
            world.TrySetTraversalCost(2, 0, 4);
            world.TrySetTraversalCost(2, 1, 2);
            world.TrySetTraversalCost(3, 1, 3);
            var snapshot = world.BuildProfileSnapshot(0);
            var topology = new SectorTopologyBuilder(new SectorLayout(6, 3, 3, 3)).Build(snapshot);
            var pair = topology.GetPair(1);
            Assert.That(pair.CostAB, Is.EqualTo(30u));
            Assert.That(pair.CostBA, Is.EqualTo(20u));
            Assert.That(EdgeCost(topology, pair.ANode, pair.BNode), Is.EqualTo(30u));
            Assert.That(EdgeCost(topology, pair.BNode, pair.ANode), Is.EqualTo(20u));
            int a = topology.GetGatewayId(2, 0), b = topology.GetGatewayId(2, 1);
            Assert.That(EdgeCost(topology, a, b), Is.EqualTo(20u));
            Assert.That(EdgeCost(topology, b, a), Is.EqualTo(40u));
            int counted = 0;
            for (int i = 0; i < topology.GatewayCount; i++)
            {
                var node = topology.GetGateway(i);
                for (int j = node.FirstIncoming; j < node.FirstIncoming + node.IncomingCount; j++)
                {
                    var edge = topology.GetIncomingEdge(j);
                    Assert.That(edge.To, Is.EqualTo(i));
                    Assert.That(EdgeCost(topology, edge.From, edge.To), Is.EqualTo(edge.Cost));
                    counted++;
                }
            }
            Assert.That(counted, Is.EqualTo(topology.EdgeCount));
        }

        [Test]
        public void RebuildReusesScratchWithoutMutatingPriorTopologyAndIdsAreStable()
        {
            var world = World(6, 4);
            var builder = new SectorTopologyBuilder(new SectorLayout(6, 4, 3, 2));
            var snapshot = world.BuildProfileSnapshot(0);
            var first = builder.Build(snapshot);
            var again = builder.Build(snapshot);
            Assert.That(first.EdgeCount, Is.EqualTo(again.EdgeCount));
            for (int i = 0; i < first.GatewayCount; i++)
                Assert.That(first.GetGateway(i).Cell, Is.EqualTo(again.GetGateway(i).Cell));
            for (int i = 0; i < first.PortalCount; i++)
                Assert.That(first.GetPortal(i), Is.EqualTo(again.GetPortal(i)));
            world.TrySetStaticBlocked(2, 0);
            var changed = builder.Build(world.BuildProfileSnapshot(0));
            Assert.That(changed.Revision, Is.GreaterThan(first.Revision));
            Assert.That(changed.GetGatewayId(2, 0), Is.EqualTo(-1));
            Assert.That(first.GetGatewayId(2, 0), Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void GatewayWeightsMatchIndependentLocalShortestPathReference()
        {
            var random = new Random(747);
            var world = World(9, 7);
            for (int z = 0; z < world.Depth; z++)
            for (int x = 0; x < world.Width; x++)
            {
                world.TrySetStaticBlocked(x, z, random.NextDouble() < 0.18);
                world.TrySetTraversalCost(x, z, (ushort)random.Next(1, 5));
            }
            var snapshot = world.BuildProfileSnapshot(0);
            var topology = new SectorTopologyBuilder(new SectorLayout(9, 7, 4, 3)).Build(snapshot);
            Assert.That(topology.GatewayCount, Is.GreaterThan(0));
            for (int from = 0; from < topology.GatewayCount; from++)
            {
                var source = topology.GetGateway(from);
                var sector = topology.GetSector(source.SectorId);
                for (int to = sector.FirstGateway; to < sector.FirstGateway + sector.GatewayCount; to++)
                {
                    if (from == to) continue;
                    uint expected = ReferenceDistance(snapshot, sector.Bounds, source.Cell, topology.GetGateway(to).Cell);
                    Assert.That(EdgeCost(topology, from, to), Is.EqualTo(expected));
                }
            }
        }

        private static bool HasEdge(SectorTopology topology, int from, int to) =>
            EdgeCost(topology, from, to) != NavigationProfileSnapshot.Unreachable;

        private static uint EdgeCost(SectorTopology topology, int from, int to)
        {
            var node = topology.GetGateway(from);
            for (int i = node.FirstOutgoing; i < node.FirstOutgoing + node.OutgoingCount; i++)
            {
                var edge = topology.GetOutgoingEdge(i);
                if (edge.To == to) return edge.Cost;
            }
            return NavigationProfileSnapshot.Unreachable;
        }

        // Independent, linear-scan forward Dijkstra over just the sector.
        private static uint ReferenceDistance(NavigationProfileSnapshot snapshot, SectorBounds b, int start, int end)
        {
            var distances = new Dictionary<int, uint> { [start] = 0 };
            var visited = new HashSet<int>();
            while (true)
            {
                int current = -1;
                uint best = uint.MaxValue;
                foreach (var pair in distances)
                    if (!visited.Contains(pair.Key) && pair.Value < best)
                    {
                        current = pair.Key;
                        best = pair.Value;
                    }
                if (current < 0 || current == end) return best;
                visited.Add(current);
                int x = current % snapshot.Width, z = current / snapshot.Width;
                for (int d = 0; d < 8; d++)
                {
                    var direction = (NavigationDirection)d;
                    NavigationDirections.TryOffset(direction, out int dx, out int dz);
                    if (!b.Contains(x + dx, z + dz) ||
                        !snapshot.TryGetTransitionCost(x, z, direction, out uint cost)) continue;
                    int next = (z + dz) * snapshot.Width + x + dx;
                    uint candidate = best + cost;
                    if (!distances.TryGetValue(next, out uint existing) || candidate < existing)
                        distances[next] = candidate;
                }
            }
        }
    }
}
