using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class HierarchicalMovementTests
    {
        private sealed class Simulation : IDisposable
        {
            public readonly UnitRegistry Registry = new();
            public readonly SimulationClock Clock = new();
            public readonly MoveCommandQueue Commands;
            public readonly NavigationWorld World;
            public readonly NavigationPlanner Planner;
            public readonly NavigationFieldCache Cache;
            public readonly MovementSystem Movement;

            public Simulation(NavigationGrid grid, bool hierarchical = true, int sectorSize = 4,
                NavigationWorkBudget? budget = null, int fallback = 2048, float radius = 0,
                Action<NavigationWorld> configure = null)
            {
                World = new NavigationWorld(grid, new[] { new MovementProfile(0, radius, 1) });
                configure?.Invoke(World);
                Commands = new MoveCommandQueue(Registry, Clock, subscribeToClock: false);
                var layout = new SectorLayout(grid.Width, grid.Depth, sectorSize, sectorSize);
                var snapshot = World.BuildProfileSnapshot(0);
                var resolver = new SharedDestinationResolver(World, layout, new[] { snapshot });
                Commands.ConfigureSharedDestinations(resolver);
                if (hierarchical)
                {
                    var topology = new SectorTopologyBuilder(layout).Build(snapshot);
                    Cache = new NavigationFieldCache();
                    Planner = new NavigationPlanner(Registry, World, 1, new[] { topology }, Cache);
                    Commands.GroupAccepted += (owner, slots, tick) => Planner.AcceptGroup(owner, slots, tick);
                    Movement = new MovementSystem(Registry, Clock, Planner, budget ?? NavigationWorkBudget.Default,
                        fallback, subscribeToClock: false);
                }
                else Movement = new MovementSystem(Registry, Clock, grid, subscribeToClock: false,
                    sharedDestinations: resolver);
                Clock.Ticked += tick =>
                {
                    Commands.ProcessTick(tick);
                    Movement.ProcessTick(tick);
                };
            }

            public int Unit(Vector3 position, float radius = 0, float speed = 8) =>
                Registry.Register(1, position, 100, 100, speed, radius);
            public UnitState Read(int unit)
            {
                Assert.That(Registry.TryGet(unit, out var state), Is.True);
                return state;
            }
            public void Order(Vector3 destination, params int[] units) =>
                Assert.That(Commands.TrySubmit(new MoveCommand(1, units, destination)), Is.True);
            public void Tick() => Clock.Advance(0.05);
            public void Dispose()
            {
                Movement.Dispose();
                Planner?.Dispose();
            }
        }

        private static Vector3 Cell(int x, int z) => new Vector3(x + 0.5f, 0, z + 0.5f);

        private static NavigationGrid WallGrid()
        {
            var grid = new NavigationGrid(16, 12, 1, Vector3.Zero);
            for (int z = 0; z < 8; z++) grid.TrySetBlocked(7, z);
            return grid;
        }

        private static void RunToArrival(Simulation sim, IReadOnlyDictionary<int, Vector3> goals, int maxTicks = 1500)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                sim.Tick();
                bool complete = true;
                foreach (var entry in goals)
                {
                    var state = sim.Read(entry.Key);
                    Assert.That(sim.World.IsSegmentTraversable(0, state.PreviousPosition, state.Position),
                        Is.True, $"Unsafe interpolation at tick {i}, unit {entry.Key}.");
                    if (state.Destination.HasValue) complete = false;
                }
                if (complete) break;
            }
            foreach (var entry in goals)
            {
                var state = sim.Read(entry.Key);
                Assert.That(state.Destination.HasValue, Is.False, $"Unit {entry.Key} did not finish at {state.Position}.");
                Assert.That(state.Position, Is.EqualTo(entry.Value), $"Unit {entry.Key} did not reach its slot.");
            }
        }

        [Test]
        public void GroupCrossesSectorsAroundObstacleAndSettles()
        {
            using var sim = new Simulation(WallGrid(), radius: 0.5f);
            int a = sim.Unit(Cell(1, 2), 0.5f), b = sim.Unit(Cell(1, 4), 0.5f);
            var target = new Vector3(13.6f, 0, 3.4f);
            sim.Order(target, a, b);
            RunToSettlement(sim, target, new[] { a, b }, 2);
            Assert.That(sim.Cache.Policies.Builds, Is.EqualTo(1));
            Assert.That(sim.Cache.Fields.Builds, Is.GreaterThan(1));
            Assert.That(sim.Planner.ActiveAgents, Is.Zero);
            Assert.That(sim.Cache.Fields.ActivePins, Is.Zero);
            sim.Tick();
            Assert.That(sim.Read(a).PreviousPosition, Is.EqualTo(sim.Read(a).Position));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LegacyAndHierarchicalReachSameUnobstructedExactSlot(bool hierarchical)
        {
            using var sim = new Simulation(new NavigationGrid(12, 12, 1, Vector3.Zero), hierarchical);
            int id = sim.Unit(Cell(1, 1));
            var goal = new Vector3(10.2f, 0, 7.7f);
            sim.Order(goal, id, id);
            sim.Tick();
            Assert.That(sim.Read(id).Destination, Is.EqualTo(goal));
            RunToArrival(sim, new Dictionary<int, Vector3> { [id] = goal });
        }

        [Test]
        public void WeightedTerrainPreventsDirectShortcut()
        {
            using var sim = new Simulation(new NavigationGrid(8, 8, 1, Vector3.Zero),
                sectorSize: 8, configure: world =>
                {
                    for (int x = 2; x < 6; x++) world.TrySetTraversalCost(x, 3, 25);
                });
            int id = sim.Unit(Cell(1, 3));
            var goal = Cell(6, 3);
            sim.Order(goal, id);
            bool leftRow = false;
            for (int i = 0; i < 500; i++)
            {
                sim.Tick();
                var unit = sim.Read(id);
                leftRow |= Math.Abs(unit.Position.Z - 3.5f) > 0.6f;
                if (!unit.Destination.HasValue) break;
            }
            Assert.That(leftRow, Is.True);
            Assert.That(sim.Read(id).Position, Is.EqualTo(goal));
        }

        [Test]
        public void RegionalFallbackIsBoundedAndFollowsValidTerminalRoute()
        {
            var grid = new NavigationGrid(8, 8, 1, Vector3.Zero);
            for (int z = 0; z < 5; z++) grid.TrySetBlocked(3, z);
            using var sim = new Simulation(grid, sectorSize: 8,
                budget: new NavigationWorkBudget(1, 1, 4, 2), fallback: 8);
            int id = sim.Unit(Cell(1, 2));
            var goal = new Vector3(6.7f, 0, 2.4f);
            sim.Order(goal, id);
            for (int i = 0; i < 1500; i++)
            {
                sim.Tick();
                Assert.That(sim.Planner.FallbackOperations, Is.LessThanOrEqualTo(8));
                Assert.That(sim.Planner.ActiveScratch, Is.LessThanOrEqualTo(2));
                var unit = sim.Read(id);
                Assert.That(sim.World.IsSegmentTraversable(0, unit.PreviousPosition, unit.Position), Is.True);
                if (!unit.Destination.HasValue) break;
            }
            Assert.That(sim.Planner.FallbackCompleted, Is.GreaterThan(0));
            Assert.That(sim.Read(id).Position, Is.EqualTo(goal));
        }

        [Test]
        public void ReplacementAndTeleportPreserveNewestExactOrder()
        {
            using var sim = new Simulation(WallGrid(), budget: new NavigationWorkBudget(32, 32, 4, 2));
            int id = sim.Unit(Cell(1, 2));
            sim.Order(Cell(13, 2), id);
            for (int i = 0; i < 12; i++) sim.Tick();
            var target = new Vector3(5.2f, 0, 6.7f);
            sim.Order(target, id);
            sim.Tick();
            sim.Registry.TrySetPosition(id, Cell(2, 9));
            RunToArrival(sim, new Dictionary<int, Vector3> { [id] = target });
            Assert.That(sim.Planner.ActiveRequests, Is.Zero);
        }

        [Test]
        public void UnreachableGoalClearsDestinationWithoutMovingThroughWall()
        {
            var grid = WallGrid();
            for (int z = 0; z < grid.Depth; z++) grid.TrySetBlocked(7, z);
            using var sim = new Simulation(grid);
            int id = sim.Unit(Cell(1, 2));
            sim.Order(Cell(13, 2), id);
            for (int i = 0; i < 200; i++) sim.Tick();
            Assert.That(sim.Read(id).Destination, Is.Null);
            Assert.That(sim.Read(id).Position, Is.EqualTo(Cell(1, 2)));
            Assert.That(sim.Planner.ActiveRequests, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BothModesReachSameDestinationAroundWall(bool hierarchical)
        {
            using var sim = new Simulation(WallGrid(), hierarchical);
            int id = sim.Unit(Cell(1, 2));
            var target = new Vector3(13.2f, 0, 2.8f);
            sim.Order(target, id);
            RunToArrival(sim, new Dictionary<int, Vector3> { [id] = target });
        }

        [Test]
        public void ReplacingPendingRegionalFallbackCancelsItsOldResult()
        {
            var grid = new NavigationGrid(8, 8, 1, Vector3.Zero);
            for (int z = 0; z < 5; z++) grid.TrySetBlocked(3, z);
            using var sim = new Simulation(grid, sectorSize: 8,
                budget: new NavigationWorkBudget(1, 1, 4, 2), fallback: 1);
            int id = sim.Unit(Cell(1, 2));
            sim.Order(Cell(6, 2), id);
            for (int i = 0; i < 1500 && sim.Planner.FallbackOperations == 0; i++) sim.Tick();
            Assert.That(sim.Planner.FallbackOperations, Is.EqualTo(1));
            Assert.That(sim.Planner.FallbackCompleted, Is.Zero);
            var target = Cell(1, 4);
            sim.Order(target, id);
            RunToArrival(sim, new Dictionary<int, Vector3> { [id] = target });
            Assert.That(sim.Planner.FallbackCompleted, Is.Zero);
            Assert.That(sim.Planner.ActiveRequests, Is.Zero);
        }

        [Test]
        public void InvalidExactEndpointFailsEvenWhenGoalCellCenterIsWalkable()
        {
            var grid = new NavigationGrid(8, 8, 2, Vector3.Zero);
            grid.TrySetBlocked(3, 3);
            using var sim = new Simulation(grid, radius: 0.5f);
            var start = new Vector3(3, 0, 3);
            var destination = new Vector3(8.05f, 0, 7);
            int id = sim.Unit(start, 0.5f);
            Assert.That(sim.World.BuildProfileSnapshot(0).IsWalkable(4, 3), Is.True);
            sim.Order(destination, id);
            sim.Tick();
            Assert.That(sim.Read(id).Destination, Is.Null);
            Assert.That(sim.Read(id).Position, Is.EqualTo(start));
        }

        [Test]
        public void SeparationAndInterpolationStayOutsideObstacleClearance()
        {
            var grid = new NavigationGrid(12, 12, 2, Vector3.Zero);
            for (int z = 0; z < 8; z++) grid.TrySetBlocked(5, z);
            using var sim = new Simulation(grid, radius: 0.5f);
            int a = sim.Unit(new Vector3(8.9f, 0, 3), 0.5f);
            int b = sim.Unit(new Vector3(8.9f, 0, 3.3f), 0.5f);
            sim.Order(new Vector3(18, 0, 19), a, b);
            RunToSettlement(sim, new Vector3(18, 0, 19), new[] { a, b }, 2);
        }

        [Test]
        public void SixteenFriendlyUnitsSettleAroundSharedDestinationAcrossSectors()
        {
            var grid = new NavigationGrid(24, 20, 1, Vector3.Zero);
            for (int z = 5; z < 12; z++)
                for (int x = 10; x < 13; x++) grid.TrySetBlocked(x, z);
            using var sim = new Simulation(grid, sectorSize: 8, radius: 0.5f);
            var ids = new int[16];
            var center = new Vector3(19, 0, 10);
            for (int i = 0; i < ids.Length; i++)
            {
                var offset = new Vector3((i % 4 - 1.5f) * 2, 0, (i / 4 - 1.5f) * 2);
                ids[i] = sim.Unit(new Vector3(5, 0, 7) + offset, 0.5f);
            }
            sim.Order(center, ids);
            RunToSettlement(sim, center, ids, 10.5f, 2000);
            Assert.That(sim.Planner.ActiveAgents, Is.Zero);
            Assert.That(sim.Cache.Policies.Builds, Is.LessThan(ids.Length));
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            foreach (int id in ids)
            {
                var p = sim.Read(id).Position;
                minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z);
            }
            Assert.That(maxX - minX, Is.GreaterThan(2.5f));
            Assert.That(maxZ - minZ, Is.GreaterThan(2.5f));
        }

        private static void RunToSettlement(Simulation sim, Vector3 target, int[] ids, float maxDistance,
            int maxTicks = 1500)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                sim.Tick();
                bool complete = true;
                foreach (int id in ids)
                {
                    var unit = sim.Read(id);
                    Assert.That(sim.World.IsSegmentTraversable(0, unit.PreviousPosition, unit.Position), Is.True,
                        $"Unsafe interpolation at tick {i}, unit {id}.");
                    if (unit.Destination.HasValue) complete = false;
                }
                if (complete) break;
            }
            foreach (int id in ids)
            {
                var unit = sim.Read(id);
                Assert.That(unit.Destination, Is.Null, $"Unit {id} at {unit.Position}");
                Assert.That(unit.SharedMoveId, Is.GreaterThan(0), $"Unit {id} failed rather than settled.");
                Assert.That(Vector3.Distance(unit.Position, target), Is.LessThanOrEqualTo(maxDistance));
                foreach (int otherId in ids)
                {
                    if (otherId <= id) continue;
                    var other = sim.Read(otherId);
                    Assert.That(Vector3.Distance(unit.Position, other.Position),
                        Is.GreaterThanOrEqualTo(unit.CollisionRadius + other.CollisionRadius +
                            MovementSystem.DefaultSettlementGap - 0.002f),
                        $"Units {id} ({unit.Position}, goal {unit.Destination}) and {otherId} " +
                        $"({other.Position}, goal {other.Destination})");
                }
            }
        }

        [Test]
        public void LargeGroupPacksAroundOneClickAfterCrossingAnObstacle()
        {
            var grid = new NavigationGrid(100, 100, 2, new Vector3(-100, 0, -100));
            grid.BlockRectangle(new Vector3(-38, 0, 10), new Vector3(-26, 0, 34));
            using var sim = new Simulation(grid, sectorSize: 16, radius: 0.5f);
            var ids = new int[250];
            for (int i = 0; i < ids.Length; i++)
                ids[i] = sim.Unit(new Vector3(-74 + i % 16 * 1.75f, 0, 4 + i / 16 * 1.75f), 0.5f, 5);
            var target = new Vector3(8, 0, 22);
            sim.Order(target, ids);
            RunToSettlement(sim, target, ids, 19, 600);
            var resting = new Vector3[ids.Length];
            for (int i = 0; i < ids.Length; i++) resting[i] = sim.Read(ids[i]).Position;
            sim.Order(target, ids);
            sim.Clock.Advance(1);
            for (int i = 0; i < ids.Length; i++)
            {
                Assert.That(sim.Read(ids[i]).Destination, Is.Null);
                Assert.That(sim.Read(ids[i]).Position, Is.EqualTo(resting[i]));
            }
        }

        [Test]
        public void TrappedUnitHoldsItsOrderUntilExplicitRelocation()
        {
            var grid = new NavigationGrid(8, 8, 1, Vector3.Zero);
            grid.TrySetBlocked(2, 2);
            using var sim = new Simulation(grid);
            int id = sim.Unit(Cell(2, 2));
            var goal = Cell(6, 6);
            sim.Order(goal, id);
            for (int i = 0; i < 10; i++) sim.Tick();
            Assert.That(sim.Read(id).Position, Is.EqualTo(Cell(2, 2)));
            Assert.That(sim.Read(id).Destination, Is.EqualTo(goal));
            sim.Registry.TrySetPosition(id, Cell(1, 1));
            RunToArrival(sim, new Dictionary<int, Vector3> { [id] = goal });
        }

        [TestCase(true)]
        [TestCase(false)]
        public void GroupClickBesideObstacleDoesNotGenerateBlockedSlots(bool hierarchical)
        {
            var grid = new NavigationGrid(12, 12, 2, Vector3.Zero);
            for (int z = 2; z < 9; z++) grid.TrySetBlocked(5, z);
            using var sim = new Simulation(grid, hierarchical, radius: 0.5f);
            int[] ids =
            {
                sim.Unit(new Vector3(3, 0, 7), 0.5f), sim.Unit(new Vector3(3, 0, 9), 0.5f),
                sim.Unit(new Vector3(3, 0, 11), 0.5f), sim.Unit(new Vector3(3, 0, 13), 0.5f)
            };
            var goal = new Vector3(9.2f, 0, 11);
            sim.Order(goal, ids);
            RunToSettlement(sim, goal, ids, 5);
        }

        [Test]
        public void BlockedGroupClickResolvesToOneReachableClearAnchor()
        {
            var grid = new NavigationGrid(12, 12, 2, Vector3.Zero);
            for (int z = 3; z < 8; z++) grid.TrySetBlocked(5, z);
            using var sim = new Simulation(grid, radius: 0.5f);
            int a = sim.Unit(new Vector3(3, 0, 5), 0.5f);
            int b = sim.Unit(new Vector3(3, 0, 9), 0.5f);
            sim.Order(new Vector3(11, 0, 11), a, b);
            sim.Tick();
            var anchor = sim.Read(a).Destination.Value;
            Assert.That(sim.Read(b).Destination, Is.EqualTo(anchor));
            Assert.That(sim.World.IsSegmentTraversable(0, anchor, anchor), Is.True);
            Assert.That(Vector3.Distance(anchor, new Vector3(11, 0, 11)), Is.LessThanOrEqualTo(2.1f));
            RunToSettlement(sim, anchor, new[] { a, b }, 3);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RepeatedIdenticalGroupOrdersKeepRestingPositions(bool hierarchical)
        {
            using var sim = new Simulation(new NavigationGrid(32, 24, 2, Vector3.Zero),
                hierarchical, radius: 0.5f);
            var ids = new int[10];
            var target = new Vector3(30, 0, 25);
            for (int i = 0; i < ids.Length; i++)
                ids[i] = sim.Unit(new Vector3(5 + (i % 5) * 2, 0, 15 + i / 5 * 2), 0.5f);
            sim.Order(target, ids);
            RunToSettlement(sim, target, ids, 8.5f);
            var resting = new Vector3[ids.Length];
            for (int i = 0; i < ids.Length; i++) resting[i] = sim.Read(ids[i]).Position;
            for (int order = 0; order < 12; order++)
            {
                sim.Order(target, ids);
                sim.Tick();
                for (int i = 0; i < ids.Length; i++)
                {
                    Assert.That(sim.Read(ids[i]).Position, Is.EqualTo(resting[i]));
                    Assert.That(sim.Read(ids[i]).Destination, Is.Null);
                }
            }
        }

        [Test]
        public void TravelingGroupGoesAroundStationaryUnit()
        {
            using var sim = new Simulation(new NavigationGrid(32, 16, 1, Vector3.Zero), radius: 0.5f);
            int idle = sim.Unit(new Vector3(8, 0, 7), 0.5f);
            int a = sim.Unit(new Vector3(4, 0, 7), 0.5f);
            int b = sim.Unit(new Vector3(2, 0, 7), 0.5f);
            var goal = new Vector3(24, 0, 7);
            sim.Order(goal, a, b);
            float lateral = 0;
            for (int i = 0; i < 500; i++)
            {
                sim.Tick();
                foreach (int id in new[] { a, b })
                {
                    var unit = sim.Read(id);
                    Assert.That(Vector3.Distance(unit.Position, sim.Read(idle).Position), Is.GreaterThanOrEqualTo(0.998f));
                    if (unit.Position.X < 10) lateral = Math.Max(lateral, Math.Abs(unit.Position.Z - 7));
                }
                if (!sim.Read(a).Destination.HasValue && !sim.Read(b).Destination.HasValue) break;
            }
            Assert.That(lateral, Is.GreaterThan(0.5f));
            Assert.That(sim.Read(a).Destination, Is.Null);
            Assert.That(sim.Read(b).Destination, Is.Null);
            Assert.That(sim.Read(idle).Position, Is.EqualTo(new Vector3(8, 0, 7)));
        }
    }
}
