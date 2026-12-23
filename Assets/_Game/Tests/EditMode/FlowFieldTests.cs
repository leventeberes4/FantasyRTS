using System;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class FlowFieldTests
    {
        private static NavigationWorld World(int width, int depth) =>
            new NavigationWorld(new NavigationGrid(width, depth, 1, Vector3.Zero),
                new[] { new MovementProfile(0, 0, 1) });

        private static IntegrationField Integrate(NavigationProfileSnapshot snapshot, SectorLayout layout, int sector,
            params IntegrationSeed[] seeds)
        {
            var field = new IntegrationField(layout);
            new IntegrationFieldBuilder(layout).Build(snapshot, sector, seeds, field);
            return field;
        }

        private static FlowField Flow(IntegrationField integration, params GatewayExit[] exits)
        {
            var result = new FlowField(integration.Layout);
            new FlowFieldBuilder(integration.Layout).Build(integration, exits, result);
            return result;
        }

        [Test]
        public void ObstacleDirectionsAreLegalDescendingAndReachTerminal()
        {
            var world = World(7, 5);
            for (int z = 0; z < 4; z++) world.TrySetStaticBlocked(3, z);
            var snapshot = world.BuildProfileSnapshot(0);
            var integration = Integrate(snapshot, new SectorLayout(7, 5), 0, new IntegrationSeed(6, 2));
            var flow = Flow(integration);
            Assert.That(flow.GetDirection(6, 2), Is.EqualTo(FlowDirection.Terminal));
            Assert.That(flow.GetDirection(3, 2), Is.EqualTo(FlowDirection.Unreachable));
            for (int z = 0; z < 5; z++)
            for (int x = 0; x < 7; x++)
            {
                if (integration.GetCost(x, z) == IntegrationField.Unreachable) continue;
                int cx = x, cz = z, steps = 0;
                while (flow.TryGetNextCell(cx, cz, out int nx, out int nz))
                {
                    Assert.That(snapshot.TryGetTransitionCost(cx, cz,
                        (NavigationDirection)flow.GetDirection(cx, cz), out uint cost), Is.True);
                    Assert.That(integration.GetCost(cx, cz), Is.EqualTo(cost + integration.GetCost(nx, nz)));
                    Assert.That(integration.GetCost(nx, nz), Is.LessThan(integration.GetCost(cx, cz)));
                    cx = nx;
                    cz = nz;
                    Assert.That(++steps, Is.LessThanOrEqualTo(35));
                }
                Assert.That(flow.GetDirection(cx, cz), Is.EqualTo(FlowDirection.Terminal));
                Assert.That((cx, cz), Is.EqualTo((6, 2)));
            }
        }

        [Test]
        public void WeightedChoiceMinimizesTransitionPlusCostNotNeighborCostAlone()
        {
            var world = World(3, 3);
            world.TrySetTraversalCost(1, 1, 20);
            var integration = Integrate(world.BuildProfileSnapshot(0), new SectorLayout(3, 3), 0,
                new IntegrationSeed(2, 1));
            Assert.That(integration.GetCost(1, 1), Is.EqualTo(10u));
            Assert.That(integration.GetCost(1, 0), Is.EqualTo(14u));
            Assert.That(integration.GetCost(0, 1), Is.EqualTo(28u));
            // Both diagonals cost 28; the lower row-major successor wins.
            Assert.That(Flow(integration).GetDirection(0, 1), Is.EqualTo(FlowDirection.SouthEast));
        }

        [Test]
        public void MultipleDestinationsTerminateAndTiesAreDeterministic()
        {
            var snapshot = World(5, 1).BuildProfileSnapshot(0);
            var layout = new SectorLayout(5, 1);
            var flow = Flow(Integrate(snapshot, layout, 0,
                new IntegrationSeed(4, 0), new IntegrationSeed(0, 0)));
            Assert.That(flow.GetDirection(0, 0), Is.EqualTo(FlowDirection.Terminal));
            Assert.That(flow.GetDirection(4, 0), Is.EqualTo(FlowDirection.Terminal));
            Assert.That(flow.GetDirection(2, 0), Is.EqualTo(FlowDirection.West));
            Assert.That(flow.GetDirection(3, 0), Is.EqualTo(FlowDirection.East));
        }

        [Test]
        public void GatewayExitDecreasesIntoNeighborSectorWithDirectionalCost()
        {
            var world = World(6, 3);
            world.TrySetTraversalCost(3, 1, 3);
            var snapshot = world.BuildProfileSnapshot(0);
            var layout = new SectorLayout(6, 3, 3, 3);
            var neighbor = Integrate(snapshot, layout, 1, new IntegrationSeed(5, 1));
            var exit = new GatewayExit(2, 1, NavigationDirection.East, neighbor.GetCost(3, 1));
            Assert.That(exit.TryGetSeed(snapshot, layout.GetSector(0), out var seed), Is.True);
            Assert.That(seed.Cost, Is.EqualTo(50u));
            var integration = Integrate(snapshot, layout, 0, seed);
            var flow = Flow(integration, exit);
            Assert.That(flow.GetDirection(2, 1), Is.EqualTo(FlowDirection.East));
            Assert.That(flow.TryGetNextCell(2, 1, out int nx, out int nz), Is.True);
            Assert.That((nx, nz), Is.EqualTo((3, 1)));
            Assert.That(integration.GetCost(2, 1) - neighbor.GetCost(nx, nz), Is.EqualTo(30u));
            Assert.That(flow.GetDirection(1, 1), Is.EqualTo(FlowDirection.East));
            Assert.That(Flow(neighbor).GetDirection(nx, nz), Is.EqualTo(FlowDirection.East));
        }

        [Test]
        public void CompetingGatewayExitsChooseLowestCostThenLowestTargetCell()
        {
            var snapshot = World(6, 6).BuildProfileSnapshot(0);
            var layout = new SectorLayout(6, 6, 3, 3);
            var north = new GatewayExit(2, 2, NavigationDirection.North, 5);
            var east = new GatewayExit(2, 2, NavigationDirection.East, 5);
            var costly = new GatewayExit(2, 2, NavigationDirection.East, 10);
            north.TryGetSeed(snapshot, layout.GetSector(0), out var n);
            east.TryGetSeed(snapshot, layout.GetSector(0), out var e);
            costly.TryGetSeed(snapshot, layout.GetSector(0), out var c);
            var integration = Integrate(snapshot, layout, 0, n, c, e);
            Assert.That(Flow(integration, north, costly, east).GetDirection(2, 2), Is.EqualTo(FlowDirection.East));
            var preferredNorth = Integrate(snapshot, layout, 0, n, c);
            Assert.That(Flow(preferredNorth, costly, north).GetDirection(2, 2), Is.EqualTo(FlowDirection.North));
        }

        [Test]
        public void UnreachablePaddingAndInvalidGatewayMetadataAreHandledSafely()
        {
            var world = World(5, 3);
            world.TrySetStaticBlocked(3, 1);
            var snapshot = world.BuildProfileSnapshot(0);
            var layout = new SectorLayout(5, 3, 3, 3);
            Assert.That(new GatewayExit(2, 1, NavigationDirection.East, 0)
                .TryGetSeed(snapshot, layout.GetSector(0), out _), Is.False);
            Assert.That(new GatewayExit(2, 0, NavigationDirection.NorthEast, 0)
                .TryGetSeed(snapshot, layout.GetSector(0), out _), Is.False);
            Assert.That(new GatewayExit(2, 0, NavigationDirection.East, uint.MaxValue)
                .TryGetSeed(snapshot, layout.GetSector(0), out _), Is.False);
            var field = Integrate(snapshot, layout, 1, new IntegrationSeed(4, 2));
            var flow = Flow(field);
            Assert.That(flow.GetDirection(3, 1), Is.EqualTo(FlowDirection.Unreachable));
            Assert.That(flow.GetLocalDirection(2), Is.EqualTo(FlowDirection.Unreachable));
            Assert.That(flow.TryGetNextCell(3, 1, out _, out _), Is.False);
            var nonterminal = Integrate(snapshot, layout, 0, new IntegrationSeed(2, 0, 10));
            Assert.Throws<ArgumentException>(() => Flow(nonterminal));
        }

        [Test]
        public void RebuildInvalidatesIntegrationGenerationAndDoesNotMutateOtherOutput()
        {
            var world = World(4, 4);
            var snapshot = world.BuildProfileSnapshot(0);
            var layout = new SectorLayout(4, 4);
            var integration = Integrate(snapshot, layout, 0, new IntegrationSeed(3, 3));
            var builder = new FlowFieldBuilder(layout);
            var field = new FlowField(layout);
            builder.Build(integration, Array.Empty<GatewayExit>(), field);
            Assert.That(field.Matches(integration), Is.True);
            Assert.That(field.Matches(snapshot, 0), Is.True);
            var before = field.GetDirection(0, 0);
            var updated = world.BuildProfileSnapshot(0);
            new IntegrationFieldBuilder(layout).Build(updated, 0, new[] { new IntegrationSeed(0, 0) }, integration);
            Assert.That(field.Matches(integration), Is.False);
            Assert.That(field.Matches(updated, 0), Is.False);
            Assert.That(field.GetDirection(0, 0), Is.EqualTo(before));
            builder.Build(integration, Array.Empty<GatewayExit>(), field);
            Assert.That(field.Matches(integration), Is.True);
            Assert.That(field.GetDirection(0, 0), Is.EqualTo(FlowDirection.Terminal));
            Assert.That(field.GetDirection(3, 3), Is.Not.EqualTo(FlowDirection.Terminal));
            new IntegrationFieldBuilder(layout).Build(updated, 0, new[] { new IntegrationSeed(3, 3) }, integration);
            Assert.That(field.Matches(updated, 0), Is.True);
            Assert.That(field.Matches(integration), Is.False);
        }
    }
}
