using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class PathfindingTests
    {
        private NavigationGrid grid;
        private GridPathfinder pathfinder;
        private UnitRegistry units;
        private SimulationClock clock;
        private MoveCommandQueue commands;
        private int id;

        private static Vector3 Cell(int x, int z) => new Vector3(x + 0.5f, 0, z + 0.5f);

        [SetUp]
        public void SetUp()
        {
            grid = new NavigationGrid(7, 5, 1, Vector3.Zero);
            pathfinder = new GridPathfinder(grid);
            units = new UnitRegistry();
            clock = new SimulationClock();
            commands = new MoveCommandQueue(units, clock);
            new MovementSystem(units, clock, grid);
            id = units.Register(1, Cell(0, 2), 100, 100);
        }

        private void Order(Vector3 goal) => commands.TrySubmit(new MoveCommand(1, new[] { id }, goal));

        private UnitState Read()
        {
            Assert.That(units.TryGet(id, out var unit), Is.True);
            return unit;
        }

        [Test]
        public void OpenRoutePreservesExactWorldDestination()
        {
            var goal = new Vector3(5.2f, 0, 3.8f);
            Assert.That(pathfinder.TryFindPath(Cell(0, 0), goal, out var path), Is.True);
            CollectionAssert.AreEqual(new[] { goal }, path);
        }

        [Test]
        public void DiagonalRequiresBothAdjacentCells()
        {
            grid.TrySetBlocked(1, 0);
            Assert.That(pathfinder.CanTraverse(Cell(0, 0), Cell(1, 1)), Is.False);
            Assert.That(pathfinder.TryFindPath(Cell(0, 0), Cell(1, 1), out var path), Is.True);
            CollectionAssert.AreEqual(new[] { Cell(0, 1), Cell(1, 1) }, path);
            grid.TrySetBlocked(0, 1);
            Assert.That(pathfinder.TryFindPath(Cell(0, 0), Cell(1, 1), out path), Is.False);
            Assert.That(path, Is.Empty);
        }

        [Test]
        public void InvalidEndpointsReturnNoPath()
        {
            grid.TrySetBlocked(2, 2);
            Assert.That(pathfinder.TryFindPath(Cell(0, 0), Cell(2, 2), out _), Is.False);
            Assert.That(pathfinder.TryFindPath(Cell(2, 2), Cell(0, 0), out _), Is.False);
            Assert.That(pathfinder.TryFindPath(Cell(0, 0), Cell(7, 0), out _), Is.False);
        }

        [Test]
        public void ConsecutiveDetoursMatchFreshSearchesAndKeepReturnedPaths()
        {
            grid.TrySetBlocked(3, 2);
            grid.TrySetBlocked(3, 3);
            Assert.That(pathfinder.TryFindPath(Cell(0, 2), Cell(6, 2), out var first), Is.True);
            var original = first.ToArray();
            for (int i = 0; i < 30; i++)
            {
                var start = Cell(i % 2 == 0 ? 0 : 6, i % 2 + 2);
                var goal = Cell(i % 2 == 0 ? 6 : 0, i % 2 + 2);
                Assert.That(pathfinder.TryFindPath(start, goal, out var reused), Is.True);
                Assert.That(new GridPathfinder(grid).TryFindPath(start, goal, out var fresh), Is.True);
                CollectionAssert.AreEqual(fresh, reused);
            }
            CollectionAssert.AreEqual(original, first);
        }

        [Test]
        public void FailedSearchDoesNotContaminateNextDetour()
        {
            for (int z = 0; z < grid.Depth; z++)
                grid.TrySetBlocked(3, z);
            Assert.That(pathfinder.TryFindPath(Cell(0, 2), Cell(6, 2), out var failed), Is.False);
            Assert.That(failed, Is.Empty);
            grid.TrySetBlocked(3, 4, false);
            Assert.That(pathfinder.TryFindPath(Cell(0, 2), Cell(6, 2), out var path), Is.True);
            Assert.That(path[path.Count - 1], Is.EqualTo(Cell(6, 2)));
            grid.TrySetBlocked(3, 4);
            Assert.That(pathfinder.TryFindPath(Cell(0, 2), Cell(6, 2), out failed), Is.False);
            Assert.That(failed, Is.Empty);
        }

        [Test]
        public void BoundaryRequestsDoNotReuseInvalidState()
        {
            grid.TrySetBlocked(3, 0);
            var first = Cell(0, 0);
            var last = new Vector3(6.999f, 0, 0.001f);
            Assert.That(pathfinder.TryFindPath(first, last, out var before), Is.True);
            Assert.That(pathfinder.TryFindPath(first, new Vector3(7, 0, 0), out var invalid), Is.False);
            Assert.That(invalid, Is.Empty);
            Assert.That(pathfinder.TryFindPath(new Vector3(-0.001f, 0, 0), last, out invalid), Is.False);
            Assert.That(invalid, Is.Empty);
            Assert.That(pathfinder.TryFindPath(first, last, out var after), Is.True);
            CollectionAssert.AreEqual(before, after);
        }

        [Test]
        public void DetourPassesThroughGapAndInterpolatesOnWalkableCells()
        {
            for (int z = 0; z < 4; z++)
                grid.TrySetBlocked(3, z);
            var goal = new Vector3(6.7f, 0, 2.2f);
            Order(goal);
            bool crossed = false;
            for (int i = 0; i < 300; i++)
            {
                clock.Advance(0.0125);
                var unit = Read();
                Assert.That(grid.IsWalkable(unit.InterpolatePosition(clock.TickFraction)), Is.True);
                Assert.That(pathfinder.CanTraverse(unit.PreviousPosition, unit.Position), Is.True);
                crossed |= unit.Position.Z >= 4;
            }
            Assert.That(crossed, Is.True);
            Assert.That(Read().Position, Is.EqualTo(goal));
            Assert.That(Read().Destination, Is.Null);
        }

        [Test]
        public void UnreachableOrderStopsAndDoesNotRetry()
        {
            for (int z = 0; z < 5; z++)
                grid.TrySetBlocked(3, z);
            Order(Cell(6, 2));
            clock.Advance(0.05);
            Assert.That(Read().Destination, Is.Null);
            grid.TrySetBlocked(3, 2, false);
            clock.Advance(2);
            Assert.That(Read().Position, Is.EqualTo(Cell(0, 2)));
            Order(Cell(6, 2));
            clock.Advance(2);
            Assert.That(Read().Position, Is.EqualTo(Cell(6, 2)));
        }

        [Test]
        public void NewOrderReplacesDetour()
        {
            grid.TrySetBlocked(2, 2);
            Order(Cell(6, 2));
            clock.Advance(0.1);
            Order(Cell(0, 0));
            clock.Advance(1);
            Assert.That(Read().Position, Is.EqualTo(Cell(0, 0)));
        }

        [Test]
        public void TeleportInvalidatesOldRoute()
        {
            for (int z = 0; z < 5; z++)
                grid.TrySetBlocked(3, z);
            Order(Cell(2, 2));
            clock.Advance(0.05);
            units.TrySetPosition(id, Cell(5, 2));
            clock.Advance(1);
            Assert.That(Read().Position, Is.EqualTo(Cell(5, 2)));
            Assert.That(Read().Destination, Is.Null);
        }

        [Test]
        public void SeparationCannotPushUnitIntoWall()
        {
            grid.TrySetBlocked(1, 2);
            units.TrySetPosition(id, new Vector3(0.98f, 0, 2.5f));
            units.Register(1, Cell(0, 2), 100, 100);
            clock.Advance(0.1);
            Assert.That(Read().Position.X, Is.LessThan(1));
        }
    }
}
