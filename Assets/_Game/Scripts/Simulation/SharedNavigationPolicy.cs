using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    /// <summary>Caller-owned reusable output of a reverse search on one immutable topology.</summary>
    public sealed class SharedNavigationPolicy
    {
        public const int GoalConnector = -1;
        public const int NoRoute = -2;
        private readonly uint[] labels;
        private readonly int[] successors;
        private readonly int[] goals;

        public SectorTopology Topology { get; }
        public bool IsBuilt { get; private set; }
        public int GoalSector { get; private set; } = -1;
        public int GoalComponent { get; private set; } = -1;
        public int GoalCount { get; private set; }
        public ulong Generation { get; private set; }

        public SharedNavigationPolicy(SectorTopology topology)
        {
            Topology = topology ?? throw new ArgumentNullException(nameof(topology));
            labels = new uint[topology.GatewayCount];
            successors = new int[topology.GatewayCount];
            goals = new int[topology.Layout.LocalCapacity];
        }

        public bool Matches(SectorTopology topology) => IsBuilt && ReferenceEquals(Topology, topology);
        public uint GetGatewayCost(int gatewayId) =>
            IsBuilt && (uint)gatewayId < (uint)labels.Length ? labels[gatewayId] : IntegrationField.Unreachable;
        public int GetNextGateway(int gatewayId) =>
            IsBuilt && (uint)gatewayId < (uint)successors.Length ? successors[gatewayId] : NoRoute;

        public int GetGoalCell(int index)
        {
            if ((uint)index >= (uint)GoalCount) throw new ArgumentOutOfRangeException(nameof(index));
            return goals[index];
        }

        /// <summary>
        /// Writes canonical local seeds and crossing descriptors for any sector. Pass lists
        /// with reserved capacity to reuse their backing storage. Empty output means unreachable.
        /// </summary>
        public bool GetSectorSeeds(int sectorId, List<IntegrationSeed> seeds, List<GatewayExit> exits)
        {
            foreach (var operation in GetSectorSeedSlices(sectorId, seeds, exits)) { }
            return seeds.Count > 0;
        }

        internal IEnumerable<NavigationWorkKind> GetSectorSeedSlices(int sectorId, List<IntegrationSeed> seeds,
            List<GatewayExit> exits)
        {
            if (seeds == null) throw new ArgumentNullException(nameof(seeds));
            if (exits == null) throw new ArgumentNullException(nameof(exits));
            if (!IsBuilt) throw new InvalidOperationException("Policy has not been built.");

            var sector = Topology.GetSector(sectorId);
            var snapshot = Topology.Snapshot;
            int width = Topology.Layout.Width;
            seeds.Clear();
            exits.Clear();
            int goalIndex = 0;
            int goalLimit = sectorId == GoalSector ? GoalCount : 0;
            int gatewayIndex = sector.FirstGateway;
            int gatewayLimit = gatewayIndex + sector.GatewayCount;

            // Both inputs are in row-major cell order. Merge terminal and crossing seeds,
            // giving zero-cost terminal seeds priority at their own cells.
            while (goalIndex < goalLimit || gatewayIndex < gatewayLimit)
            {
                yield return NavigationWorkKind.Sector;
                int goal = goalIndex < goalLimit ? goals[goalIndex] : int.MaxValue;
                int cell = gatewayIndex < gatewayLimit ? Topology.GetGateway(gatewayIndex).Cell : int.MaxValue;
                if (goal <= cell)
                {
                    seeds.Add(new IntegrationSeed(goal % width, goal / width));
                    goalIndex++;
                    if (goal == cell) gatewayIndex++;
                    continue;
                }

                int gateway = gatewayIndex++;
                var node = Topology.GetGateway(gateway);
                uint best = IntegrationField.Unreachable;
                int bestCell = int.MaxValue;
                GatewayExit bestExit = default;
                for (int i = node.FirstOutgoing; i < node.FirstOutgoing + node.OutgoingCount; i++)
                {
                    yield return NavigationWorkKind.Sector;
                    var edge = Topology.GetOutgoingEdge(i);
                    if (edge.Kind != SectorEdgeKind.CrossSector) continue;
                    uint downstream = labels[edge.To];
                    ulong total = (ulong)edge.Cost + downstream;
                    if (total >= IntegrationField.Unreachable) continue;
                    int target = Topology.GetGateway(edge.To).Cell;
                    if (total > best || (total == best && target >= bestCell)) continue;

                    int x = cell % width, z = cell / width;
                    int dx = target % width - x, dz = target / width - z;
                    NavigationDirection direction;
                    if (dx == 1 && dz == 0) direction = NavigationDirection.East;
                    else if (dx == -1 && dz == 0) direction = NavigationDirection.West;
                    else if (dx == 0 && dz == 1) direction = NavigationDirection.North;
                    else if (dx == 0 && dz == -1) direction = NavigationDirection.South;
                    else throw new InvalidOperationException("Topology contains an invalid sector crossing.");

                    var exit = new GatewayExit(x, z, direction, downstream);
                    if (!exit.TryGetSeed(snapshot, sector.Bounds, out var validated) || validated.Cost != total)
                        throw new InvalidOperationException("Gateway cost does not match the profile snapshot.");
                    best = (uint)total;
                    bestCell = target;
                    bestExit = exit;
                }

                if (best != IntegrationField.Unreachable)
                {
                    seeds.Add(new IntegrationSeed(cell % width, cell / width, best));
                    exits.Add(bestExit);
                }
            }

        }

        internal void Publish(int goalSector, int goalComponent, int[] goalCells, int goalCount,
            uint[] costs, int[] next)
        {
            ulong nextGeneration = checked(Generation + 1);
            Array.Copy(goalCells, goals, goalCount);
            Array.Copy(costs, labels, labels.Length);
            Array.Copy(next, successors, successors.Length);
            GoalSector = goalSector;
            GoalComponent = goalComponent;
            GoalCount = goalCount;
            Generation = nextGeneration;
            IsBuilt = true;
        }

        internal void CopyFrom(SharedNavigationPolicy source)
        {
            if (!source.Matches(Topology))
                throw new ArgumentException("Policy topology mismatch.", nameof(source));
            Publish(source.GoalSector, source.GoalComponent, source.goals, source.GoalCount,
                source.labels, source.successors);
        }

        internal IEnumerable<NavigationWorkKind> PublishSlices(int goalSector, int goalComponent,
            int[] goalCells, int goalCount, uint[] costs, int[] next)
        {
            for (int i = 0; i < goalCount; i++)
            {
                yield return NavigationWorkKind.Sector;
                goals[i] = goalCells[i];
            }
            for (int i = 0; i < labels.Length; i++)
            {
                yield return NavigationWorkKind.Graph;
                labels[i] = costs[i];
                successors[i] = next[i];
            }
            GoalSector = goalSector;
            GoalComponent = goalComponent;
            GoalCount = goalCount;
            Generation = checked(Generation + 1);
            IsBuilt = true;
        }
    }
}
