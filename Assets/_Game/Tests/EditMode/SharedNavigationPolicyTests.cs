using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class SharedNavigationPolicyTests
    {
        private static NavigationWorld World(int width, int depth) =>
            new NavigationWorld(new NavigationGrid(width, depth, 1, Vector3.Zero),
                new[] { new MovementProfile(0, 0, 1) });

        private static SectorTopology Topology(NavigationWorld world, int sx, int sz, int profile = 0) =>
            new SectorTopologyBuilder(new SectorLayout(world.Width, world.Depth, sx, sz))
                .Build(world.BuildProfileSnapshot(profile));

        private static SharedNavigationPolicy Policy(SectorTopology topology, int sector, int component,
            params int[] goals)
        {
            var policy = new SharedNavigationPolicy(topology);
            new SharedNavigationPolicyBuilder(topology).Build(topology.Snapshot, sector, component, goals, policy);
            return policy;
        }

        [Test]
        public void MultipleOriginsShareOnePolicyAndCostsMatchPointToPointRoutes()
        {
            var world = World(10, 7);
            for (int z = 0; z < 5; z++) world.TrySetStaticBlocked(4, z);
            world.TrySetTraversalCost(8, 5, 3);
            world.TrySetTraversalCost(7, 5, 4);
            var topology = Topology(world, 4, 4);
            int[] goals = { 6 * 10 + 9, 5 * 10 + 8 };
            int destinationSector = topology.Layout.SectorCount - 1;
            var policy = Policy(topology, destinationSector, topology.GetComponent(9, 6), goals);
            var route = new HierarchicalRoutePlanner(topology);
            var steps = new List<GatewayTransition>(route.MaxTransitions);
            for (int id = 0; id < topology.GatewayCount; id++)
            {
                var node = topology.GetGateway(id);
                uint expected = IntegrationField.Unreachable;
                foreach (int goal in goals)
                {
                    world.TryGetCellCenter(node.Cell % world.Width, node.Cell / world.Width, out var from);
                    world.TryGetCellCenter(goal % world.Width, goal / world.Width, out var to);
                    expected = Math.Min(expected, route.FindRoute(topology.Snapshot, from, to, steps).Cost);
                }
                Assert.That(policy.GetGatewayCost(id), Is.EqualTo(expected), $"Gateway {id}");
            }
            Assert.That(policy.GoalCount, Is.EqualTo(2));
            Assert.That(policy.GetGoalCell(0), Is.EqualTo(goals[1]));
        }

        [Test]
        public void SectorSeedsProduceConnectedDescendingFieldsAcrossGatewayTransitions()
        {
            var topology = Topology(World(12, 8), 4, 4);
            var layout = topology.Layout;
            var policy = Policy(topology, 5, 0, 7 * 12 + 11, 6 * 12 + 10);
            var integrationBuilder = new IntegrationFieldBuilder(layout);
            var flowBuilder = new FlowFieldBuilder(layout);
            var seeds = new List<IntegrationSeed>();
            var exits = new List<GatewayExit>();
            var integrations = new IntegrationField[layout.SectorCount];
            var flows = new FlowField[layout.SectorCount];
            for (int sector = 0; sector < layout.SectorCount; sector++)
            {
                Assert.That(policy.GetSectorSeeds(sector, seeds, exits), Is.True);
                integrations[sector] = new IntegrationField(layout);
                integrationBuilder.Build(topology.Snapshot, sector, seeds, integrations[sector]);
                flows[sector] = new FlowField(layout);
                flowBuilder.Build(integrations[sector], exits, flows[sector]);
                var descriptor = topology.GetSector(sector);
                for (int id = descriptor.FirstGateway; id < descriptor.FirstGateway + descriptor.GatewayCount; id++)
                {
                    int cell = topology.GetGateway(id).Cell;
                    Assert.That(integrations[sector].GetCost(cell % layout.Width, cell / layout.Width),
                        Is.EqualTo(policy.GetGatewayCost(id)));
                }
            }

            foreach (var origin in new[] { (0, 0), (1, 6), (9, 1), (10, 5) })
            {
                int x = origin.Item1, z = origin.Item2;
                int count = 0, crossings = 0;
                while (true)
                {
                    layout.TryGetSectorId(x, z, out int sector);
                    if (!flows[sector].TryGetNextCell(x, z, out int nx, out int nz))
                    {
                        Assert.That(flows[sector].GetDirection(x, z), Is.EqualTo(FlowDirection.Terminal));
                        break;
                    }
                    layout.TryGetSectorId(nx, nz, out int nextSector);
                    if (nextSector != sector) crossings++;
                    Assert.That(integrations[nextSector].GetCost(nx, nz), Is.LessThan(integrations[sector].GetCost(x, z)));
                    Assert.That(++count, Is.LessThanOrEqualTo(layout.Width * layout.Depth));
                    x = nx;
                    z = nz;
                }
                if (origin != (10, 5)) Assert.That(crossings, Is.GreaterThan(0));
                Assert.That(x == 11 && z == 7 || x == 10 && z == 6, Is.True);
            }
        }

        [Test]
        public void DirectionalGraphWeightsAreUsedInReverseAndDoNotCreateCycles()
        {
            var world = World(6, 3);
            world.TrySetTraversalCost(3, 1, 3);
            world.TrySetTraversalCost(2, 1, 2);
            var topology = Topology(world, 3, 3);
            var policy = Policy(topology, 1, 0, 1 * 6 + 5);
            for (int id = 0; id < topology.GatewayCount; id++)
            {
                int successor = policy.GetNextGateway(id);
                if (successor < 0) continue;
                var node = topology.GetGateway(id);
                bool found = false;
                for (int e = node.FirstOutgoing; e < node.FirstOutgoing + node.OutgoingCount; e++)
                {
                    var edge = topology.GetOutgoingEdge(e);
                    if (edge.To != successor) continue;
                    Assert.That(policy.GetGatewayCost(id), Is.EqualTo(edge.Cost + policy.GetGatewayCost(successor)));
                    Assert.That(policy.GetGatewayCost(successor), Is.LessThan(policy.GetGatewayCost(id)));
                    found = true;
                }
                Assert.That(found, Is.True);
            }
            var seeds = new List<IntegrationSeed>();
            var exits = new List<GatewayExit>();
            policy.GetSectorSeeds(0, seeds, exits);
            foreach (var exit in exits)
            {
                Assert.That(exit.TryGetSeed(topology.Snapshot, topology.Layout.GetSector(0), out var seed), Is.True);
                Assert.That(seeds.Exists(s => s.X == seed.X && s.Z == seed.Z && s.Cost == seed.Cost), Is.True);
            }
        }

        [Test]
        public void DisconnectedOriginsHaveNoRouteOrRegionalSeeds()
        {
            var world = World(9, 4);
            for (int z = 0; z < 4; z++) world.TrySetStaticBlocked(3, z);
            var topology = Topology(world, 3, 2);
            int goal = 2 * world.Width + 8;
            int sector = topology.Layout.SectorCount - 1;
            var policy = Policy(topology, sector, topology.GetComponent(8, 2), goal);
            var seeds = new List<IntegrationSeed>();
            var exits = new List<GatewayExit>();
            Assert.That(policy.GetSectorSeeds(0, seeds, exits), Is.False);
            Assert.That(seeds, Is.Empty);
            Assert.That(exits, Is.Empty);
            var descriptor = topology.GetSector(0);
            Assert.That(descriptor.GatewayCount, Is.GreaterThan(0));
            for (int id = descriptor.FirstGateway; id < descriptor.FirstGateway + descriptor.GatewayCount; id++)
            {
                Assert.That(policy.GetGatewayCost(id), Is.EqualTo(IntegrationField.Unreachable));
                Assert.That(policy.GetNextGateway(id), Is.EqualTo(SharedNavigationPolicy.NoRoute));
            }
        }

        [Test]
        public void CanonicalGoalSetsAndTieBreaksAreStableAcrossRebuilds()
        {
            var topology = Topology(World(6, 6), 3, 3);
            var builder = new SharedNavigationPolicyBuilder(topology);
            var first = new SharedNavigationPolicy(topology);
            var second = new SharedNavigationPolicy(topology);
            builder.Build(topology.Snapshot, 3, 0, new[] { 35, 28, 35, 28 }, first);
            builder.Build(topology.Snapshot, 3, 0, new[] { 28, 35 }, second);
            Assert.That(first.GoalCount, Is.EqualTo(2));
            Assert.That(first.GetGoalCell(0), Is.EqualTo(28));
            Assert.That(first.GetGoalCell(1), Is.EqualTo(35));
            for (int id = 0; id < topology.GatewayCount; id++)
            {
                Assert.That(first.GetGatewayCost(id), Is.EqualTo(second.GetGatewayCost(id)));
                Assert.That(first.GetNextGateway(id), Is.EqualTo(second.GetNextGateway(id)));
                var node = topology.GetGateway(id);
                int chosen = first.GetNextGateway(id);
                if (chosen < 0) continue;
                for (int e = node.FirstOutgoing; e < node.FirstOutgoing + node.OutgoingCount; e++)
                {
                    var edge = topology.GetOutgoingEdge(e);
                    if ((ulong)edge.Cost + first.GetGatewayCost(edge.To) == first.GetGatewayCost(id))
                        Assert.That(chosen, Is.LessThanOrEqualTo(edge.To));
                }
            }
        }

        [Test]
        public void InvalidGoalComponentAndSnapshotMismatchLeaveExistingOutputIntact()
        {
            var world = World(8, 4);
            for (int x = 4; x < 8; x++) world.TrySetStaticBlocked(x, 2);
            var topology = Topology(world, 4, 4);
            var builder = new SharedNavigationPolicyBuilder(topology);
            var output = new SharedNavigationPolicy(topology);
            builder.Build(topology.Snapshot, 1, 0, new[] { 7 }, output);
            Assert.That(output.Matches(topology), Is.True);
            Assert.Throws<ArgumentException>(() => builder.Build(topology.Snapshot, 1, 0, new[] { 7, 31 }, output));
            Assert.Throws<ArgumentException>(() => builder.Build(topology.Snapshot, 1, 0, new[] { 0 }, output));
            Assert.Throws<ArgumentException>(() => builder.Build(topology.Snapshot, 1, 0, Array.Empty<int>(), output));
            world.TrySetStaticBlocked(6, 0);
            var changed = Topology(world, 4, 4);
            Assert.Throws<ArgumentException>(() => builder.Build(changed.Snapshot, 1, 0, new[] { 7 }, output));
            Assert.That(output.Matches(changed), Is.False);
            Assert.That(output.Generation, Is.EqualTo(1UL));
            Assert.That(output.GetGoalCell(0), Is.EqualTo(7));
        }

        [Test]
        public void SingleSectorWorksWithoutAnyGatewayNodes()
        {
            var topology = Topology(World(4, 4), 16, 16);
            Assert.That(topology.GatewayCount, Is.Zero);
            var policy = Policy(topology, 0, 0, 15, 0);
            var seeds = new List<IntegrationSeed>();
            var exits = new List<GatewayExit>();
            Assert.That(policy.GetSectorSeeds(0, seeds, exits), Is.True);
            Assert.That(seeds.Count, Is.EqualTo(2));
            Assert.That(exits, Is.Empty);
            var field = new IntegrationField(topology.Layout);
            new IntegrationFieldBuilder(topology.Layout).Build(topology.Snapshot, 0, seeds, field);
            Assert.That(field.GetCost(0, 0), Is.Zero);
            Assert.That(field.GetCost(3, 3), Is.Zero);
        }
    }
}
