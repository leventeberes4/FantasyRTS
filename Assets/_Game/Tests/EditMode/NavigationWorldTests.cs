using System;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class NavigationWorldTests
    {
        private static Vector3 P(float x, float z) => new Vector3(x, 0, z);

        [Test]
        public void WorldCopiesGridAndPreservesCoordinateContract()
        {
            var grid = new NavigationGrid(7, 3, 0.75f, new Vector3(-5, 2, 4));
            grid.TrySetBlocked(3, 1);
            var world = new NavigationWorld(grid, new[] { new MovementProfile(0, 0, 1) });
            grid.TrySetBlocked(3, 1, false);
            for (int z = 0; z < grid.Depth; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                Assert.That(world.TryGetCellCenter(x, z, out var center), Is.True);
                Assert.That(center.Y, Is.EqualTo(2));
                Assert.That(world.TryWorldToCell(center, out int cx, out int cz), Is.True);
                Assert.That((cx, cz), Is.EqualTo((x, z)));
            }
            Assert.That(world.BuildProfileSnapshot(0).IsWalkable(3, 1), Is.False);
            Assert.That(world.TryWorldToCell(P(0.25f, 4), out _, out _), Is.False);
        }

        [Test]
        public void ProfileClearanceDistinguishesNarrowAndWideUnits()
        {
            var grid = new NavigationGrid(5, 5, 2, Vector3.Zero);
            for (int z = 0; z < 5; z++)
            {
                grid.TrySetBlocked(1, z);
                grid.TrySetBlocked(3, z);
            }
            var world = new NavigationWorld(grid, new[]
            {
                new MovementProfile(0, 0.5f, 1),
                new MovementProfile(1, 1f, 1),
                new MovementProfile(2, 1.5f, 1)
            });
            Assert.That(world.BuildProfileSnapshot(0).IsWalkable(2, 2), Is.True);
            Assert.That(world.BuildProfileSnapshot(1).IsWalkable(2, 2), Is.False);
            Assert.That(world.BuildProfileSnapshot(2).IsWalkable(2, 2), Is.False);
            Assert.That(world.IsSegmentTraversable(0, P(5, 3), P(5, 7)), Is.True);
            Assert.That(world.TryResolveProfile(0.51f, 1, 1, out var resolved), Is.True);
            Assert.That(resolved.Id, Is.EqualTo(1));
            Assert.That(world.TryResolveProfile(1.51f, 1, 1, out _), Is.False);
        }

        [Test]
        public void SweptDiscRejectsObstacleBetweenClearEndpointsAndCornerContact()
        {
            var grid = new NavigationGrid(6, 6, 1, Vector3.Zero);
            grid.TrySetBlocked(2, 2);
            var world = new NavigationWorld(grid, new[]
            {
                new MovementProfile(0, 0, 1),
                new MovementProfile(1, 0.5f, 1)
            });
            Assert.That(world.IsSegmentTraversable(1, P(1, 2.5f), P(1, 2.5f)), Is.True);
            Assert.That(world.IsSegmentTraversable(1, P(4, 2.5f), P(4, 2.5f)), Is.True);
            Assert.That(world.IsSegmentTraversable(1, P(1, 2.5f), P(4, 2.5f)), Is.False);
            Assert.That(world.IsSegmentTraversable(1, P(1, 1.4f), P(4, 1.4f)), Is.True);
            Assert.That(world.IsSegmentTraversable(1, P(1, 1.6f), P(4, 1.6f)), Is.False);
            // Genuine circular clearance, not a square expansion of the blocked rectangle.
            Assert.That(world.IsSegmentTraversable(1, P(1.6f, 1.6f), P(1.6f, 1.6f)), Is.True);
            Assert.That(world.IsSegmentTraversable(0, P(1.5f, 2.5f), P(2.5f, 1.5f)), Is.False);
            var snapshot = world.BuildProfileSnapshot(0);
            Assert.That(snapshot.TryGetTransitionCost(1, 2, NavigationDirection.SouthEast, out _), Is.False);
            Assert.That(snapshot.TryGetTransitionCost(1, 2, NavigationDirection.South, out uint cost), Is.True);
            Assert.That(cost, Is.EqualTo(10u));
        }

        [Test]
        public void MapBoundariesRejectDiscsOutsideAndInvalidInputs()
        {
            var world = new NavigationWorld(new NavigationGrid(5, 3, 1, new Vector3(-2, 0, -3)));
            Assert.That(world.IsSegmentTraversable(0, P(-1.5f, -2.5f), P(2.5f, -0.5f)), Is.True);
            Assert.That(world.IsSegmentTraversable(0, P(-1.6f, -2.5f), P(0, -2)), Is.False);
            Assert.That(world.IsSegmentTraversable(0, P(3, -1), P(2, -1)), Is.False);
            Assert.That(world.IsSegmentTraversable(0, P(float.NaN, -1), P(2, -1)), Is.False);
            Assert.That(world.IsSegmentTraversable(99, P(0, -1), P(1, -1)), Is.False);
            Assert.That(world.BuildProfileSnapshot(0).GetTransitionMask(0, 0) & 0b11110000, Is.Zero);
        }

        [Test]
        public void WeightedDirectedTransitionsAndTerrainEligibilityAreProfileSpecific()
        {
            var world = new NavigationWorld(new NavigationGrid(4, 4, 2, Vector3.Zero), new[]
            {
                new MovementProfile(0, 0, 1),
                new MovementProfile(1, 0, 3, 2)
            });
            Assert.That(world.TrySetTerrain(2, 1, 2), Is.True);
            Assert.That(world.TrySetTraversalCost(2, 1, 3), Is.True);
            var land = world.BuildProfileSnapshot(0);
            var mixed = world.BuildProfileSnapshot(1);
            Assert.That(land.IsWalkable(2, 1), Is.False);
            Assert.That(land.TryGetTransitionCost(1, 1, NavigationDirection.East, out uint blocked), Is.False);
            Assert.That(blocked, Is.EqualTo(NavigationProfileSnapshot.Unreachable));
            Assert.That(mixed.TryGetTransitionCost(1, 1, NavigationDirection.East, out uint into), Is.True);
            Assert.That(into, Is.EqualTo(60u));
            Assert.That(mixed.TryGetTransitionCost(2, 1, NavigationDirection.West, out uint back), Is.True);
            Assert.That(back, Is.EqualTo(20u));
            Assert.That(mixed.TryGetTransitionCost(1, 0, NavigationDirection.NorthEast, out uint diagonal), Is.True);
            Assert.That(diagonal, Is.EqualTo(84u));
        }

        [Test]
        public void OccupancyReferenceCountsAndImmutableSnapshotsSurviveEdits()
        {
            var world = new NavigationWorld(new NavigationGrid(4, 4, 2, Vector3.Zero));
            var original = world.BuildProfileSnapshot(0);
            Assert.That(world.TryAddOccupancy(1, 1), Is.True);
            Assert.That(world.TryAddOccupancy(1, 1), Is.True);
            Assert.That(world.TryRemoveOccupancy(1, 1), Is.True);
            var occupied = world.BuildProfileSnapshot(0);
            Assert.That(occupied.IsWalkable(1, 1), Is.False);
            Assert.That(world.TryRemoveOccupancy(1, 1), Is.True);
            Assert.That(world.TryRemoveOccupancy(1, 1), Is.False);
            Assert.That(world.Revision, Is.EqualTo(4UL));
            Assert.That(world.BuildProfileSnapshot(0).IsWalkable(1, 1), Is.True);
            Assert.That(original.IsWalkable(1, 1), Is.True);
            Assert.That(occupied.IsWalkable(1, 1), Is.False);
            world.TrySetStaticBlocked(1, 1);
            world.TryAddOccupancy(1, 1);
            world.TryRemoveOccupancy(1, 1);
            Assert.That(world.BuildProfileSnapshot(0).IsWalkable(1, 1), Is.False);
        }

        [Test]
        public void InvalidConfigurationAndMutationsLeaveDataUnchanged()
        {
            var grid = new NavigationGrid(100, 100, 2, Vector3.Zero);
            var world = new NavigationWorld(grid);
            Assert.Throws<ArgumentException>(() => new NavigationWorld(grid, new[] { default(MovementProfile) }));
            Assert.Throws<ArgumentException>(() => new NavigationWorld(grid,
                new[] { MovementProfile.DefaultLand, MovementProfile.DefaultLand }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MovementProfile(1, float.NaN, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => world.BuildProfileSnapshot(99));
            Assert.That(world.TrySetTraversalCost(0, 0, 0), Is.False);
            Assert.That(world.TrySetTraversalCost(0, 0, ushort.MaxValue), Is.False);
            Assert.That(world.TrySetTerrain(-1, 0, 1), Is.False);
            Assert.That(world.TryAddOccupancy(100, 0), Is.False);
            Assert.That(world.TrySetStaticBlocked(0, 0, false), Is.True);
            Assert.That(world.Revision, Is.Zero);
        }
    }
}
