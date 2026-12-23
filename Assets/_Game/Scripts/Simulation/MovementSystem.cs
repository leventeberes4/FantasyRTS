using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed partial class MovementSystem : IDisposable
    {
        public const int DefaultPathfindingBudget = 64;
        private const float MaxSeparationSpeed = 4f;
        private const float ContactTolerance = 0.0001f;
        private readonly UnitRegistry registry;
        private readonly int tickRate;
        private readonly SimulationClock clock;
        private readonly NavigationPlanner planner;
        private readonly NavigationWorkBudget navigationBudget;
        private readonly int regionalFallbackBudget;
        private readonly SharedDestinationResolver sharedDestinations;
        private readonly float settlementGap;
        private readonly NavigationAssignedSlot[] relocatedSlot = new NavigationAssignedSlot[1];
        private readonly List<int> correctionOrder = new List<int>();
        private readonly Dictionary<int, UnitState> stagedMotion = new Dictionary<int, UnitState>(2048);
        private readonly List<UnitState> moving = new List<UnitState>();
        private readonly List<UnitState> separationUnits = new List<UnitState>(2048);
        private readonly List<int> neighbors = new List<int>();
        private readonly Dictionary<int, Vector3> corrections = new Dictionary<int, Vector3>();
        private readonly GridPathfinder pathfinder;
        private readonly Dictionary<int, Queue<Vector3>> routes = new Dictionary<int, Queue<Vector3>>();
        private readonly LinkedList<int> pending = new LinkedList<int>();
        private readonly Dictionary<int, LinkedListNode<int>> pendingByUnit = new Dictionary<int, LinkedListNode<int>>();
        public int PathfindingBudget { get; }
        public int PendingRequests => pending.Count;
        public int PeakPendingRequests { get; private set; }
        public long ProcessedRequests { get; private set; }
        public long SupersededRequests { get; private set; }
        public long DiscardedRequests { get; private set; }

        public MovementSystem(UnitRegistry registry, SimulationClock clock, NavigationGrid grid = null,
            int pathfindingBudget = DefaultPathfindingBudget, bool subscribeToClock = true,
            SharedDestinationResolver sharedDestinations = null, float settlementGap = DefaultSettlementGap)
        {
            if (pathfindingBudget <= 0)
                throw new ArgumentOutOfRangeException(nameof(pathfindingBudget));
            PathfindingBudget = pathfindingBudget;
            this.registry = registry;
            this.clock = clock;
            this.sharedDestinations = sharedDestinations;
            this.settlementGap = ValidateSettlementGap(settlementGap);
            tickRate = clock.TickRate;
            if (grid != null)
            {
                pathfinder = new GridPathfinder(grid);
                registry.RouteInvalidated += InvalidateRoute;
            }
            if (subscribeToClock) clock.Ticked += ProcessTick;
        }

        public MovementSystem(UnitRegistry registry, SimulationClock clock, NavigationPlanner planner,
            NavigationWorkBudget navigationBudget, int regionalFallbackBudget = 2048, bool subscribeToClock = true,
            float settlementGap = DefaultSettlementGap)
        {
            this.registry = registry;
            this.clock = clock;
            this.planner = planner ?? throw new ArgumentNullException(nameof(planner));
            this.navigationBudget = navigationBudget;
            if (regionalFallbackBudget <= 0) throw new ArgumentOutOfRangeException(nameof(regionalFallbackBudget));
            this.regionalFallbackBudget = regionalFallbackBudget;
            this.settlementGap = ValidateSettlementGap(settlementGap);
            tickRate = clock.TickRate;
            if (subscribeToClock) clock.Ticked += ProcessTick;
        }

        private void InvalidateRoute(int id)
        {
            routes.Remove(id);
            bool exists = registry.TryGet(id, out var unit);
            if (pendingByUnit.TryGetValue(id, out var node))
            {
                if (exists && unit.Destination.HasValue)
                {
                    // Keep the original FIFO position and read the newest destination at execution.
                    SupersededRequests++;
                    return;
                }
                pending.Remove(node);
                pendingByUnit.Remove(id);
                DiscardedRequests++;
            }
            if (exists && unit.Destination.HasValue)
                Enqueue(id);
        }

        private void Enqueue(int id)
        {
            if (pendingByUnit.ContainsKey(id))
                return;
            pendingByUnit.Add(id, pending.AddLast(id));
            PeakPendingRequests = Math.Max(PeakPendingRequests, pending.Count);
        }

        private void ProcessPaths(long tick)
        {
            int processed = 0;
            while (processed < PathfindingBudget && pending.First != null)
            {
                int id = pending.First.Value;
                pending.RemoveFirst();
                pendingByUnit.Remove(id);
                if (!registry.TryGet(id, out var unit) || !unit.Destination.HasValue)
                {
                    DiscardedRequests++;
                    continue;
                }

                // This search is synchronous. No command or registry change can interleave with it.
                Vector3 target = unit.Destination.Value;
#if OPT_001
                PathTrace.Record(tick, id, unit.Position, target);
#endif
#if PERF_001
                MovementMetrics.Path.Begin();
#endif
                bool found = pathfinder.TryFindPath(unit.Position, target, out var points);
#if PERF_001
                MovementMetrics.Path.End();
                if (points.Count > 1)
                    MovementMetrics.Detours++;
#endif
                processed++;
                ProcessedRequests++;
                if (found)
                    routes.Add(id, new Queue<Vector3>(points));
                else
                    registry.SetMotion(id, unit.Position, null);
            }
        }

        public void ProcessTick(long tick)
        {
            PrepareSettlement(tick);
            if (planner != null)
            {
                // Orders accepted before initialization and explicit teleports retain the
                // authoritative destination and need a fresh navigation generation.
                foreach (var unit in registry.Units)
                    if (unit.Destination.HasValue && !planner.TryGetAssignment(unit.UnitId, out _, out _))
                    {
                        relocatedSlot[0] = new NavigationAssignedSlot(unit.UnitId, unit.Destination.Value);
                        planner.AcceptGroup(unit.OwnerId, relocatedSlot, tick);
                    }
                planner.Advance(tick, navigationBudget, regionalFallbackBudget);
                ProcessFieldMovement();
                return;
            }
            if (pathfinder != null)
            {
                // Also support units with orders assigned before this movement system was created.
                foreach (var unit in registry.Units)
                    if (unit.Destination.HasValue && !routes.ContainsKey(unit.UnitId))
                        Enqueue(unit.UnitId);
                ProcessPaths(tick);
            }
            // Snapshot moving units before replacing values in the registry.
            moving.Clear();
            float maxRadius = 0;
            foreach (var unit in registry.Units)
            {
                maxRadius = Math.Max(maxRadius, unit.CollisionRadius);
                if (unit.Destination.HasValue || unit.PreviousPosition != unit.Position)
                    moving.Add(unit);
            }
            foreach (var unit in moving)
            {
                // Collapse the final segment one tick after arrival so it cannot replay.
                if (!unit.Destination.HasValue)
                {
                    registry.SetMotion(unit.UnitId, unit.Position, null);
                    continue;
                }

                if (TryMoveToSettlement(unit, maxRadius, 0, out var restingPosition, out bool arrived))
                {
                    if (arrived) routes.Remove(unit.UnitId);
                    registry.SetMotion(unit.UnitId, restingPosition, arrived ? null : unit.Destination,
                        sharedMoveId: unit.SharedMoveId);
                    continue;
                }

                Vector3 target = unit.Destination.Value;
                Queue<Vector3> route = null;
                if (pathfinder != null)
                {
                    if (!routes.TryGetValue(unit.UnitId, out route))
                    {
                        registry.SetMotion(unit.UnitId, unit.Position, unit.Destination);
                        continue;
                    }
                    target = route.Peek();
                }

                Vector3 offset = target - unit.Position;
                float distance = offset.Length();
                float step = unit.MovementSpeed / tickRate;
                bool reached = distance <= step;
                Vector3 candidate = reached ? target : unit.Position + offset * (step / distance);
                bool final = route == null || route.Count == 1;
                if (unit.SharedMoveId != 0 && unit.CollisionRadius > 0 && reached && final)
                {
                    registry.SetMotion(unit.UnitId, unit.Position, unit.Destination);
                    continue;
                }
                if (unit.SharedMoveId != 0 && !SharedTravelStep(unit, candidate, target, maxRadius, 0,
                    out candidate))
                {
                    registry.SetMotion(unit.UnitId, candidate, unit.Destination);
                    continue;
                }

                if (reached)
                {
                    // End a tick at the turn so interpolation cannot cut across the corner.
                    route?.Dequeue();
                    bool finished = route == null || route.Count == 0;
                    if (finished)
                        routes.Remove(unit.UnitId);
                    registry.SetMotion(unit.UnitId, target, finished ? null : unit.Destination,
                        sharedMoveId: unit.SharedMoveId);
                }
                else
                    registry.SetMotion(unit.UnitId, candidate, unit.Destination);
            }

            if (maxRadius > 0)
            {
#if PERF_001
                MovementMetrics.Separation.Begin();
#endif
                Separate(maxRadius);
#if PERF_001
                MovementMetrics.Separation.End();
#endif
            }
        }

        private void ProcessFieldMovement()
        {
            stagedMotion.Clear();
            moving.Clear();
            float maxRadius = 0, maxStep = 0;
            foreach (var unit in registry.Units)
            {
                maxRadius = Math.Max(maxRadius, unit.CollisionRadius);
                if (unit.Destination.HasValue)
                    maxStep = Math.Max(maxStep, unit.MovementSpeed / tickRate);
                if (unit.Destination.HasValue || unit.PreviousPosition != unit.Position)
                    moving.Add(unit);
            }
            moving.Sort((a, b) => a.UnitId.CompareTo(b.UnitId));
            // Rotate the deterministic processing order so shared per-tick
            // steering and settlement budgets cannot starve later unit IDs.
            int first = moving.Count == 0 ? 0 : (int)(settlementTick % moving.Count);
            for (int i = 0; i < moving.Count; i++)
            {
                var unit = moving[(first + i) % moving.Count];
                if (unit.Destination.HasValue) MoveWithField(unit, maxRadius, maxStep);
                else Stage(unit, unit.Position, null, unit.Position);
            }
            if (maxRadius > 0)
            {
                // Query the authoritative pre-tick grid with a conservative displacement
                // allowance, then evaluate each pair against its staged positions.
                for (int pass = 0; pass < 3; pass++)
                {
                    CollectSeparation(maxRadius, maxStep + MaxSeparationSpeed / tickRate, true);
                    if (corrections.Count == 0) break;
                    correctionOrder.Clear();
                    correctionOrder.AddRange(corrections.Keys);
                    correctionOrder.Sort();
                    foreach (int id in correctionOrder) ApplyFieldSeparation(id, corrections[id], maxRadius, maxStep);
                }
            }
            correctionOrder.Clear();
            correctionOrder.AddRange(stagedMotion.Keys);
            correctionOrder.Sort();
            foreach (int id in correctionOrder)
            {
                var unit = stagedMotion[id];
                registry.SetMotion(id, unit.Position, unit.Destination, unit.PreviousPosition, unit.SharedMoveId);
            }
        }

        private void Stage(UnitState unit, Vector3 position, Vector3? destination, Vector3 previous,
            bool settled = false)
        {
            stagedMotion[unit.UnitId] = new UnitState(unit.UnitId, unit.OwnerId, position,
                unit.CurrentHealth, unit.MaxHealth, unit.MovementSpeed, unit.CollisionRadius,
                destination, previous, destination.HasValue || !unit.Destination.HasValue || settled
                    ? unit.SharedMoveId : 0);
        }

        private UnitState Staged(UnitState unit) =>
            stagedMotion.TryGetValue(unit.UnitId, out var value) ? value : unit;

        private void MoveWithField(UnitState unit, float maxRadius, float maxStep)
        {
            if (TryMoveToSettlement(unit, maxRadius, maxStep, out var restingPosition, out bool arrived))
            {
                Stage(unit, restingPosition, arrived ? null : unit.Destination, unit.Position, arrived);
                if (arrived) planner.RemoveUnit(unit.UnitId);
                return;
            }
            var desired = planner.TryGetDesiredStep(unit.UnitId, unit.Position);
            if (desired.State == NavigationStepState.Unreachable)
            {
                Stage(unit, unit.Position, null, unit.Position);
                planner.RemoveUnit(unit.UnitId);
                return;
            }
            if (desired.State != NavigationStepState.Move)
            {
                Stage(unit, unit.Position, unit.Destination, unit.Position);
                return;
            }
            Vector3 offset = desired.Target - unit.Position;
            float distance = offset.Length();
            float step = unit.MovementSpeed / tickRate;
            bool reached = distance <= step;
            Vector3 candidate = reached ? desired.Target : unit.Position + offset * (step / distance);
            if (!planner.CanTraverse(unit, unit.Position, candidate))
            {
                Stage(unit, unit.Position, unit.Destination, unit.Position);
                return;
            }
            bool finished = reached && desired.Final;
            if (unit.SharedMoveId != 0 && unit.CollisionRadius > 0 && finished)
            {
                Stage(unit, unit.Position, unit.Destination, unit.Position);
                return;
            }
            if (unit.SharedMoveId != 0 && !SharedTravelStep(unit, candidate, desired.Target, maxRadius,
                maxStep, out candidate))
            {
                Stage(unit, candidate, unit.Destination, unit.Position);
                return;
            }
            if (finished && unit.CollisionRadius > 0 && GoalOccupied(unit, desired.Target, maxRadius, maxStep,
                stationaryOnly: unit.SharedMoveId != 0))
            {
                Stage(unit, unit.Position, unit.Destination, unit.Position);
                return;
            }
            Stage(unit, candidate, finished ? null : unit.Destination, unit.Position, finished);
            if (finished) planner.RemoveUnit(unit.UnitId);
            else if (reached) planner.ReachedTarget(unit.UnitId, candidate);
        }

        private bool GoalOccupied(UnitState unit, Vector3 target, float maxRadius, float maxStep,
            bool stationaryOnly = false)
        {
            if (unit.CollisionRadius <= 0) return false;
            registry.QueryRadius(target, unit.CollisionRadius + maxRadius + maxStep, neighbors);
            foreach (int id in neighbors)
            {
                if (id == unit.UnitId || !registry.TryGet(id, out var other) || other.CollisionRadius <= 0)
                    continue;
                other = Staged(other);
                if (stationaryOnly && other.Destination.HasValue) continue;
                Vector3 delta = target - other.Position;
                delta.Y = 0;
                float radius = unit.CollisionRadius + other.CollisionRadius +
                    (stationaryOnly ? ContactTolerance : -ContactTolerance);
                if (delta.LengthSquared() < radius * radius) return true;
            }
            return false;
        }

        private bool CanSettle(UnitState unit, Vector3 from, Vector3 to)
        {
            if (planner != null) return planner.CanTraverse(unit, from, to);
            return (pathfinder == null || pathfinder.CanTraverse(from, to)) &&
                (sharedDestinations == null || sharedDestinations.CanTraverse(unit, from, to));
        }

        private void CollectSeparation(float maxRadius, float maxStep, bool useStaged)
        {
            corrections.Clear();
            IEnumerable<UnitState> units = registry.Units;
            if (useStaged)
            {
                separationUnits.Clear();
                separationUnits.AddRange(units);
                separationUnits.Sort((a, b) => a.UnitId.CompareTo(b.UnitId));
                units = separationUnits;
            }
            foreach (var original in units)
            {
                var unit = useStaged ? Staged(original) : original;
                if (unit.CollisionRadius == 0)
                    continue;

                registry.QueryRadius(unit.Position, unit.CollisionRadius + maxRadius + maxStep, neighbors);
                if (useStaged) neighbors.Sort();
                foreach (int id in neighbors)
                {
                    if (id <= unit.UnitId || !registry.TryGet(id, out var other) || other.CollisionRadius == 0)
                        continue;
                    if (useStaged) other = Staged(other);

                    Vector3 delta = unit.Position - other.Position;
                    delta.Y = 0;
                    float distance = delta.Length();
                    float overlap = unit.CollisionRadius + other.CollisionRadius - distance;
                    if (overlap <= ContactTolerance)
                        continue;

                    // Coincident centers need a stable direction. Both units use opposite normals.
                    Vector3 normal = distance > 0 ? delta / distance : Vector3.UnitX;
                    bool bothIdle = !unit.Destination.HasValue && !other.Destination.HasValue;
                    float share = unit.Destination.HasValue == other.Destination.HasValue ? 0.5f : 1f;
                    if (bothIdle || unit.Destination.HasValue)
                        Accumulate(unit, normal, overlap * share);
                    if (bothIdle || other.Destination.HasValue)
                        Accumulate(other, -normal, overlap * share);
                }
            }
        }

        private void Separate(float maxRadius)
        {
            // Read the same post-movement grid for every pair before applying corrections.
            CollectSeparation(maxRadius, 0, false);
            foreach (var pair in corrections)
            {
                if (!registry.TryGet(pair.Key, out var unit))
                    continue;
                if (unit.SharedMoveId != 0 && !unit.Destination.HasValue) continue;

                float limit = MaxSeparationSpeed / tickRate;
                if (unit.Destination.HasValue)
                    limit = Math.Min(limit, 0.8f * unit.MovementSpeed / tickRate);

                Vector3 correction = pair.Value;
                float length = correction.Length();
                if (length > limit)
                    correction *= limit / length;

                // Interpolate once from the start of this tick, including the separation step.
                Vector3 candidate = unit.Position + correction;
                if (pathfinder != null && (!pathfinder.CanTraverse(unit.Position, candidate)
                    || !pathfinder.CanTraverse(unit.PreviousPosition, candidate)
                    || (routes.TryGetValue(unit.UnitId, out var route) &&
                        !pathfinder.CanTraverse(candidate, route.Peek()))))
                    continue;
                if (unit.SharedMoveId != 0 &&
                    (!CanSettle(unit, unit.Position, candidate) || !CanSettle(unit, unit.PreviousPosition, candidate)))
                    continue;

                registry.SetMotion(unit.UnitId, candidate, unit.Destination, unit.PreviousPosition);
            }
        }

        private void ApplyFieldSeparation(int id, Vector3 correction, float maxRadius, float maxStep)
        {
            if (!registry.TryGet(id, out var unit)) return;
            unit = Staged(unit);
            if (unit.SharedMoveId != 0 && !unit.Destination.HasValue) return;
            float limit = MaxSeparationSpeed / tickRate / 3;
            if (unit.Destination.HasValue)
                limit = Math.Min(limit, 0.8f * unit.MovementSpeed / tickRate / 3);
            float length = correction.Length();
            if (length > limit) correction *= limit / length;
            // Preserve a just-completed exact slot and the final interpolation sample.
            if (!unit.Destination.HasValue && unit.Position != unit.PreviousPosition) return;
            if (TryCorrection(correction)) return;
            if (TryCorrection(new Vector3(correction.X, 0, 0))) return;
            if (TryCorrection(new Vector3(0, 0, correction.Z))) return;
            if (TryCorrection(correction * 0.5f)) return;
            TryCorrection(correction * 0.25f);

            bool TryCorrection(Vector3 delta)
            {
                if (delta.LengthSquared() <= ContactTolerance * ContactTolerance) return false;
                Vector3 candidate = unit.Position + delta;
                if (!planner.CanApplySeparation(unit, candidate)) return false;
                if (unit.SharedMoveId != 0 && !ImprovesSharedSeparation(unit, candidate, maxRadius, maxStep))
                    return false;
                Stage(unit, candidate, unit.Destination, unit.PreviousPosition);
                return true;
            }
        }

        private bool ImprovesSharedSeparation(UnitState unit, Vector3 candidate, float maxRadius, float maxStep)
        {
            registry.QueryRadius(unit.Position, Vector3.Distance(unit.Position, candidate) +
                unit.CollisionRadius + maxRadius + maxStep + MaxSeparationSpeed / tickRate, neighbors);
            float before = 0, after = 0;
            foreach (int id in neighbors)
            {
                if (id == unit.UnitId || !registry.TryGet(id, out var other) || other.CollisionRadius <= 0)
                    continue;
                other = Staged(other);
                float radius = unit.CollisionRadius + other.CollisionRadius;
                float oldOverlap = Math.Max(0, radius - (float)Math.Sqrt(HorizontalDistanceSquared(unit.Position, other.Position)));
                float newOverlap = Math.Max(0, radius - (float)Math.Sqrt(HorizontalDistanceSquared(candidate, other.Position)));
                if (!other.Destination.HasValue && newOverlap > oldOverlap + ContactTolerance) return false;
                before += oldOverlap;
                after += newOverlap;
            }
            return after < before - ContactTolerance;
        }

        public void Dispose()
        {
            clock.Ticked -= ProcessTick;
            if (pathfinder != null) registry.RouteInvalidated -= InvalidateRoute;
        }

        private void Accumulate(UnitState unit, Vector3 normal, float amount)
        {
            // Bias head-on encounters to the right instead of only braking both units.
            if (unit.Destination.HasValue)
            {
                Vector3 travel = unit.Position - unit.PreviousPosition;
                travel.Y = 0;
                if (Vector3.Dot(travel, normal) < -0.9f * travel.Length())
                    normal += new Vector3(-normal.Z, 0, normal.X);
            }

            corrections.TryGetValue(unit.UnitId, out var sum);
            corrections[unit.UnitId] = sum + normal * amount;
        }
    }
}
