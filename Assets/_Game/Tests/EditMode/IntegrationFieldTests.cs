using System;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class IntegrationFieldTests
    {
        private static NavigationWorld World(int width, int depth) =>
            new NavigationWorld(new NavigationGrid(width, depth, 1, Vector3.Zero),
                new[] { new MovementProfile(0, 0, 1) });

        private static IntegrationField Generate(NavigationProfileSnapshot snapshot, SectorLayout layout,
            int sector, params IntegrationSeed[] seeds)
        {
            var field = new IntegrationField(layout);
            new IntegrationFieldBuilder(layout).Build(snapshot, sector, seeds, field);
            return field;
        }

        [Test]
        public void ReversePropagationIncludesDiagonalsAndDetoursWithoutCornerCutting()
        {
            var world = World(4, 4);
            world.TrySetStaticBlocked(1, 0);
            var field = Generate(world.BuildProfileSnapshot(0), new SectorLayout(4, 4), 0,
                new IntegrationSeed(2, 0));
            Assert.That(field.GetCost(2, 0), Is.Zero);
            Assert.That(field.GetCost(1, 0), Is.EqualTo(IntegrationField.Unreachable));
            // Both diagonals across the blocked corner are forbidden.
            Assert.That(field.GetCost(0, 0), Is.EqualTo(40u));
            Assert.That(field.GetCost(1, 2), Is.EqualTo(24u));
        }

        [Test]
        public void WeightedTerrainUsesCostsOfEnteringSuccessorRatherThanPredecessor()
        {
            var world = World(3, 1);
            world.TrySetTraversalCost(1, 0, 3);
            world.TrySetTraversalCost(2, 0, 2);
            var snapshot = world.BuildProfileSnapshot(0);
            var layout = new SectorLayout(3, 1);
            var right = Generate(snapshot, layout, 0, new IntegrationSeed(2, 0));
            Assert.That(right.GetCost(0, 0), Is.EqualTo(50u));
            Assert.That(right.GetCost(1, 0), Is.EqualTo(20u));
            var left = Generate(snapshot, layout, 0, new IntegrationSeed(0, 0));
            Assert.That(left.GetCost(2, 0), Is.EqualTo(40u));
            Assert.That(left.GetCost(1, 0), Is.EqualTo(10u));
        }

        [Test]
        public void MultipleGatewaySeedsUseLowestTotalDownstreamCost()
        {
            var snapshot = World(7, 1).BuildProfileSnapshot(0);
            var field = Generate(snapshot, new SectorLayout(7, 1), 0,
                new IntegrationSeed(0, 0, 40), new IntegrationSeed(6, 0, 5),
                new IntegrationSeed(6, 0, 60), new IntegrationSeed(3, 0, uint.MaxValue));
            Assert.That(field.GetCost(0, 0), Is.EqualTo(40u));
            Assert.That(field.GetCost(1, 0), Is.EqualTo(50u));
            Assert.That(field.GetCost(2, 0), Is.EqualTo(45u));
            Assert.That(field.GetCost(6, 0), Is.EqualTo(5u));
            var improved = Generate(snapshot, field.Layout, 0,
                new IntegrationSeed(6, 0, 5), new IntegrationSeed(0, 0, 100));
            Assert.That(improved.GetCost(0, 0), Is.EqualTo(65u));
        }

        [Test]
        public void UnreachableCellsAndClippedSectorPaddingNeverGetFiniteCosts()
        {
            var world = World(7, 5);
            for (int z = 0; z < 5; z++) world.TrySetStaticBlocked(5, z);
            var layout = new SectorLayout(7, 5, 4, 5);
            var field = Generate(world.BuildProfileSnapshot(0), layout, 1,
                new IntegrationSeed(6, 2), new IntegrationSeed(5, 1));
            Assert.That(field.GetCost(6, 0), Is.EqualTo(20u));
            Assert.That(field.GetCost(4, 2), Is.EqualTo(IntegrationField.Unreachable));
            Assert.That(field.GetCost(5, 1), Is.EqualTo(IntegrationField.Unreachable));
            Assert.That(field.GetCost(3, 2), Is.EqualTo(IntegrationField.Unreachable));
            Assert.That(field.GetLocalCost(3), Is.EqualTo(IntegrationField.Unreachable));
        }

        [Test]
        public void ProfilesRespectClearanceAndTerrainMasks()
        {
            var grid = new NavigationGrid(5, 3, 2, Vector3.Zero);
            for (int x = 0; x < 5; x++)
            {
                grid.TrySetBlocked(x, 0);
                grid.TrySetBlocked(x, 2);
            }
            var world = new NavigationWorld(grid, new[] { new MovementProfile(0, 0.5f, 1),
                new MovementProfile(1, 1, 1) });
            var layout = new SectorLayout(5, 3);
            var small = Generate(world.BuildProfileSnapshot(0), layout, 0, new IntegrationSeed(4, 1));
            var large = Generate(world.BuildProfileSnapshot(1), layout, 0, new IntegrationSeed(4, 1));
            Assert.That(small.GetCost(0, 1), Is.EqualTo(40u));
            Assert.That(large.GetCost(0, 1), Is.EqualTo(IntegrationField.Unreachable));
            Assert.That(large.GetCost(4, 1), Is.EqualTo(IntegrationField.Unreachable));
            world.TrySetTerrain(2, 1, 2);
            var disallowed = Generate(world.BuildProfileSnapshot(0), layout, 0, new IntegrationSeed(4, 1));
            Assert.That(disallowed.GetCost(0, 1), Is.EqualTo(IntegrationField.Unreachable));
        }

        [Test]
        public void SaturatingCostsAndEmptySeedsDoNotWrapOrRetainOldData()
        {
            var layout = new SectorLayout(3, 1);
            var snapshot = World(3, 1).BuildProfileSnapshot(0);
            var field = new IntegrationField(layout);
            var builder = new IntegrationFieldBuilder(layout);
            builder.Build(snapshot, 0, new[] { new IntegrationSeed(2, 0, uint.MaxValue - 10) }, field);
            Assert.That(field.GetCost(2, 0), Is.EqualTo(uint.MaxValue - 10));
            Assert.That(field.GetCost(1, 0), Is.EqualTo(IntegrationField.Unreachable));
            builder.Build(snapshot, 0, new[] { new IntegrationSeed(1, 0) }, field);
            Assert.That(field.GetCost(2, 0), Is.EqualTo(10u));
            builder.Build(snapshot, 0, Array.Empty<IntegrationSeed>(), field);
            for (int x = 0; x < 3; x++)
                Assert.That(field.GetCost(x, 0), Is.EqualTo(IntegrationField.Unreachable));
        }

        [Test]
        public void RebuiltOutputMatchesOnlyExactSnapshotAndInvalidInputLeavesOutputIntact()
        {
            var world = World(4, 4);
            var layout = new SectorLayout(4, 4, 2, 2);
            var builder = new IntegrationFieldBuilder(layout);
            var field = new IntegrationField(layout);
            var original = world.BuildProfileSnapshot(0);
            builder.Build(original, 0, new[] { new IntegrationSeed(1, 1) }, field);
            Assert.That(field.GetCost(0, 0), Is.EqualTo(14u));
            Assert.That(field.Matches(original, 0), Is.True);
            Assert.That(field.Matches(original, 1), Is.False);
            world.TrySetStaticBlocked(1, 0);
            var changed = world.BuildProfileSnapshot(0);
            Assert.That(field.Matches(changed, 0), Is.False);
            Assert.That(field.Matches(World(4, 4).BuildProfileSnapshot(0), 0), Is.False);
            Assert.Throws<ArgumentException>(() => builder.Build(changed, 0,
                new[] { new IntegrationSeed(2, 0) }, field));
            Assert.That(field.Matches(original, 0), Is.True);
            Assert.That(field.GetCost(0, 0), Is.EqualTo(14u));
            builder.Build(changed, 0, new[] { new IntegrationSeed(1, 1) }, field);
            Assert.That(field.Matches(changed, 0), Is.True);
            Assert.That(field.GetCost(0, 0), Is.EqualTo(20u));
            builder.Build(changed, 1, new[] { new IntegrationSeed(3, 1) }, field);
            Assert.That(field.GetCost(0, 0), Is.EqualTo(IntegrationField.Unreachable));
            Assert.That(field.GetLocalCost(0), Is.EqualTo(14u));
        }
    }
}
