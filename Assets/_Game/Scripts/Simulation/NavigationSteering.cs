using System;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public enum NavigationStepState { Hold, Move, Unreachable }

    public readonly struct NavigationStep
    {
        public readonly NavigationStepState State;
        public readonly Vector3 Target;
        public readonly bool Final;

        internal NavigationStep(NavigationStepState state, Vector3 target = default, bool final = false)
        {
            State = state;
            Target = target;
            Final = final;
        }
    }

    public sealed partial class NavigationPlanner
    {
        private const float ArrivalToleranceSquared = 0.000001f;

        private static bool At(Vector3 position, Vector3 target) =>
            Vector3.DistanceSquared(position, target) <= ArrivalToleranceSquared;

        public NavigationStep TryGetDesiredStep(int unitId, Vector3 position)
        {
            if (!agents.TryGetValue(unitId, out var agent))
                return new NavigationStep(NavigationStepState.Unreachable);
            if (agent.Trapped) return default;
            if (agent.Partition == null) return new NavigationStep(NavigationStepState.Unreachable);
            if (agent.Slot < 0) return default;
            var topology = agent.Partition.Topology;
            var snapshot = topology.Snapshot;
            int profile = snapshot.Profile.Id;
            if (snapshot.Revision != world.Revision) return default;
            if (!snapshot.TryWorldToCell(position, out int x, out int z) ||
                !world.IsSegmentTraversable(profile, position, position))
                return default; // trapped until a valid relocation
            topology.Layout.TryGetSectorId(x, z, out int sector);
            bool shared = registry.TryGet(unitId, out var unit) && unit.SharedMoveId != 0;

            // Once a group has cleared an obstacle, use open space directly.
            // Stagger the longer visibility probes across simulation ticks.
            if (!agent.DirectChecked || (shared && !agent.Direct &&
                (!agent.HasTarget || agent.SourceSector == agent.TargetSector) &&
                lastTick % 8 == unitId % 8 &&
                Vector3.DistanceSquared(position, agent.Destination) <= 48f * 48f))
            {
                agent.DirectChecked = true;
                agent.Direct = world.IsDefaultCostSegment(profile, position, agent.Destination);
                if (agent.Direct)
                {
                    ReleaseRegion(agent.Current, false);
                    ReleaseRegion(agent.Prefetch, true);
                    ReleaseRegion(agent.Crossing, false);
                    agent.Current = agent.Prefetch = agent.Crossing = null;
                    agent.HasTarget = agent.GatewayReady = false;
                }
            }
            if (agent.Direct)
                return new NavigationStep(NavigationStepState.Move, agent.Destination, true);

            // A committed segment survives changes of the cell containing the unit.
            if (agent.HasTarget)
            {
                if (shared && agent.SourceSector != agent.TargetSector && sector == agent.TargetSector)
                {
                    // Entering the receiving sector is sufficient. There is
                    // no reason to converge on an exact crossing waypoint.
                    RequestRegion(unitId, sector);
                    ReleaseRegion(agent.Crossing, false);
                    agent.Crossing = null;
                    agent.HasTarget = false;
                }
                else if (shared && agent.SourceSector == agent.TargetSector)
                {
                    // Re-sample a crowded local waypoint rather than forcing
                    // every member to reach the same exact point.
                    agent.HasTarget = agent.GatewayReady = false;
                }
                else
                {
                    if (world.IsSegmentTraversable(profile, position, agent.Target))
                        return new NavigationStep(NavigationStepState.Move, agent.Target);
                    agent.HasTarget = false;
                    agent.GatewayReady = false;
                    ReleaseRegion(agent.Crossing, false);
                    agent.Crossing = null;
                }
            }
            if (!snapshot.IsWalkable(x, z)) return default;

            var key = agent.Partition.Policy.Key;
            bool terminal = sector == key.SectorId && topology.GetComponent(x, z) == key.GoalComponent;
            if (terminal && !agent.InTerminal)
            {
                agent.InTerminal = true;
                ReleaseRegion(agent.Current, false);
                ReleaseRegion(agent.Prefetch, true);
                agent.Current = agent.Prefetch = null;
            }
            if (terminal)
            {
                // A direct approach is valid only on default-cost terrain. At the goal cell,
                // the final short segment may use that cell's actual traversal cost.
                if (!agent.TerminalChecked)
                {
                    agent.TerminalChecked = true;
                    if (world.IsDefaultCostSegment(profile, position, agent.Destination))
                    {
                        agent.Direct = true;
                        return new NavigationStep(NavigationStepState.Move, agent.Destination, true);
                    }
                }
                if (z * snapshot.Width + x == agent.GoalCell &&
                    world.IsSegmentTraversable(profile, position, agent.Destination))
                    return new NavigationStep(NavigationStepState.Move, agent.Destination, true);
                if (agent.Terminal == null)
                {
                    RequestTerminal(unitId);
                    agent.TerminalRequestedTick = lastTick;
                }
            }
            else RequestRegion(unitId, sector);

            var state = TryReadField(unitId, x, z, out _, out var direction, terminal);
            if (state == NavigationRequestState.Unreachable)
                return new NavigationStep(NavigationStepState.Unreachable);
            if (state != NavigationRequestState.Ready)
            {
                if (terminal && (state == NavigationRequestState.CapacityWait ||
                    lastTick - agent.TerminalRequestedTick >= 20))
                    return FollowFallback(agent, position, x, z, sector);
                return PendingStep(agent,position,x,z);
            }
            CancelFallback(agent);
            if (!NavigationDirections.TryOffset((NavigationDirection)direction, out int dx, out int dz))
                return default;
            if (!snapshot.TryGetTransitionCost(x, z, (NavigationDirection)direction, out _))
                return new NavigationStep(NavigationStepState.Unreachable);
            int nx = x + dx, nz = z + dz;
            topology.Layout.TryGetSectorId(nx, nz, out int nextSector);
            var bounds = topology.Layout.GetSector(sector);
            if (!terminal && (x - bounds.MinX < 4 || bounds.MaxXExclusive - 1 - x < 4 ||
                z - bounds.MinZ < 4 || bounds.MaxZExclusive - 1 - z < 4))
                PrefetchAlongField(agent, x, z, sector);
            world.TryGetCellCenter(x, z, out var center);
            world.TryGetCellCenter(nx, nz, out var next);
            Vector3 laneTarget = position + new Vector3(dx * snapshot.CellSize, 0, dz * snapshot.CellSize);
            bool laneClear = shared && world.IsSegmentTraversable(profile, position, laneTarget);
            if (nextSector != sector)
            {
                RequestRegion(unitId, nextSector, true);
                if (TryReadField(unitId, nx, nz, out _, out _, prefetch: true) != NavigationRequestState.Ready)
                {
                    agent.GatewayReady = false;
                    var pending=PendingStep(agent,position,x,z);
                    if(pending.State==NavigationStepState.Move) return pending;
                    return shared || At(position, center) ? default : CommitTarget(agent, position, center, sector, sector);
                }
                // A crossing starts at the boundary-side center.
                if (!laneClear && !At(position, center) &&
                    !(shared && world.IsSegmentTraversable(profile, position, next)))
                {
                    agent.GatewayReady = true;
                    return CommitTarget(agent, position, center, sector, sector);
                }
                agent.GatewayReady = false;
                // A committed crossing owns both source and receiving field leases.
                // Speculative eviction cannot remove the receiver halfway across.
                agent.Crossing = SubscribeRegion(agent.Partition, nextSector, false);
                ReleaseRegion(agent.Prefetch, true);
                agent.Prefetch = null;
                if (laneClear) return CommitTarget(agent, position, laneTarget, sector, nextSector);
            }
            else if (laneClear)
            {
                // Sample the flow every tick and keep the unit's own lateral
                // position. Exact cell centers are fallback waypoints only.
                return new NavigationStep(NavigationStepState.Move, laneTarget);
            }
            if (world.IsSegmentTraversable(profile, position, next))
                return CommitTarget(agent, position, next, sector, nextSector);
            ReleaseRegion(agent.Crossing, false);
            agent.Crossing = null;
            return At(position, center) ? default : CommitTarget(agent, position, center, sector, sector);
        }

        internal bool TryGetLocalAlternative(int unitId, Vector3 position, NavigationDirection direction,
            out Vector3 target, out uint cost)
        {
            target = default;
            cost = IntegrationField.Unreachable;
            if (!agents.TryGetValue(unitId, out var agent) || agent.Partition == null || agent.Direct)
                return false;
            var topology = agent.Partition.Topology;
            var snapshot = topology.Snapshot;
            if (snapshot.Revision != world.Revision || !snapshot.TryWorldToCell(position, out int x, out int z) ||
                !snapshot.TryGetTransitionCost(x, z, direction, out _) ||
                !NavigationDirections.TryOffset(direction, out int dx, out int dz)) return false;
            topology.Layout.TryGetSectorId(x, z, out int sector);
            int nx = x + dx, nz = z + dz;
            if (!topology.Layout.TryGetSectorId(nx, nz, out int next) || next != sector) return false;
            if (TryReadField(unitId, x, z, out uint current, out _, agent.InTerminal) != NavigationRequestState.Ready ||
                TryReadField(unitId, nx, nz, out cost, out _, agent.InTerminal) != NavigationRequestState.Ready ||
                (ulong)cost > (ulong)current + 14) return false;
            target = position + new Vector3(dx * snapshot.CellSize, 0, dz * snapshot.CellSize);
            if (world.IsSegmentTraversable(topology.Profile.Id, position, target)) return true;
            world.TryGetCellCenter(nx, nz, out target);
            return world.IsSegmentTraversable(topology.Profile.Id, position, target);
        }

        internal void AbandonLocalStep(int unitId)
        {
            if (!agents.TryGetValue(unitId, out var agent)) return;
            agent.HasTarget = agent.GatewayReady = false;
            ReleaseRegion(agent.Crossing, false);
            agent.Crossing = null;
        }

        private NavigationStep CommitTarget(Agent agent, Vector3 position, Vector3 target, int source, int destination)
        {
            if (!world.IsSegmentTraversable(agent.Partition.Topology.Profile.Id, position, target))
                return default;
            agent.Target = target;
            agent.SourceSector = source;
            agent.TargetSector = destination;
            agent.HasTarget = true;
            return new NavigationStep(NavigationStepState.Move, target);
        }

        private void PrefetchAlongField(Agent agent, int x, int z, int sector)
        {
            // Look ahead at most four field transitions for the next selected gateway.
            var layout = agent.Partition.Topology.Layout;
            for (int i = 0; i < 4; i++)
            {
                if (TryReadField(agent.UnitId, x, z, out _, out var direction) != NavigationRequestState.Ready ||
                    !NavigationDirections.TryOffset((NavigationDirection)direction, out int dx, out int dz))
                    return;
                x += dx;
                z += dz;
                if (!layout.TryGetSectorId(x, z, out int next)) return;
                if (next != sector)
                {
                    RequestRegion(agent.UnitId, next, true);
                    return;
                }
            }
        }

        internal void ReachedTarget(int unitId, Vector3 target)
        {
            if (!agents.TryGetValue(unitId, out var agent) || !agent.HasTarget || !At(target, agent.Target))
                return;
            agent.HasTarget = false;
            if (agent.SourceSector != agent.TargetSector)
            {
                RequestRegion(unitId, agent.TargetSector);
                ReleaseRegion(agent.Crossing, false);
                agent.Crossing = null;
            }
        }

        internal bool CanTraverse(UnitState unit, Vector3 from, Vector3 to)
        {
            if (!world.TryResolveProfile(unit.CollisionRadius, MovementProfile.LandTerrain, 1, out var profile))
                return false;
            return world.IsSegmentTraversable(profile.Id, from, to);
        }

        internal bool CanApplySeparation(UnitState unit, Vector3 candidate)
        {
            if (!CanTraverse(unit, unit.Position, candidate) ||
                !CanTraverse(unit, unit.PreviousPosition, candidate)) return false;
            if (!agents.TryGetValue(unit.UnitId, out var agent) || agent.Partition == null)
                return !unit.Destination.HasValue;
            if (agent.GatewayReady && !agent.HasTarget) return false;
            var topology = agent.Partition.Topology;
            if (!topology.Snapshot.TryWorldToCell(candidate, out int x, out int z) ||
                !topology.Snapshot.IsWalkable(x, z) ||
                !topology.Layout.TryGetSectorId(x, z, out int sector)) return false;
            if (agent.Direct)
                return world.IsDefaultCostSegment(topology.Profile.Id, candidate, agent.Destination);
            if (agent.HasTarget)
            {
                return (sector == agent.SourceSector || sector == agent.TargetSector) &&
                    world.IsSegmentTraversable(topology.Profile.Id, candidate, agent.Target);
            }
            if (!topology.Snapshot.TryWorldToCell(unit.Position, out int px, out int pz) ||
                !topology.Layout.TryGetSectorId(px, pz, out int current) || current != sector)
                return false;
            world.TryGetCellCenter(x, z, out var center);
            return world.IsSegmentTraversable(topology.Profile.Id, candidate, center);
        }

        public bool TryGetActiveFieldBounds(int unitId, out SectorBounds bounds, out bool terminal)
        {
            bounds = default;
            terminal = false;
            if (!agents.TryGetValue(unitId, out var agent) || agent.Partition == null || agent.Direct)
                return false;
            terminal = agent.InTerminal;
            var field = terminal ? agent.Terminal : agent.Current?.Field;
            if (field == null || scheduler.State(field) != NavigationCacheState.Ready) return false;
            bounds = agent.Partition.Topology.Layout.GetSector(field.Key.SectorId);
            return true;
        }
    }
}
