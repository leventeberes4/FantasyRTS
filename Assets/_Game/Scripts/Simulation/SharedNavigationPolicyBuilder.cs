using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    /// <summary>Scalar reverse Dijkstra workspace for compatible destination partitions.</summary>
    public sealed class SharedNavigationPolicyBuilder
    {
        private readonly SectorTopology topology;
        private readonly IntegrationFieldBuilder integrationBuilder;
        private readonly IntegrationField goalIntegration;
        private readonly PathfindingHeap heap;
        private readonly uint[] costs;
        private readonly int[] next;
        private readonly int[] canonicalGoals;
        private readonly bool[] goalMarks;
        private readonly List<IntegrationSeed> goalSeeds;

        public SharedNavigationPolicyBuilder(SectorTopology topology)
        {
            this.topology = topology ?? throw new ArgumentNullException(nameof(topology));
            integrationBuilder = new IntegrationFieldBuilder(topology.Layout);
            goalIntegration = new IntegrationField(topology.Layout);
            heap = new PathfindingHeap(Math.Max(1, topology.GatewayCount));
            costs = new uint[topology.GatewayCount];
            next = new int[topology.GatewayCount];
            canonicalGoals = new int[topology.Layout.LocalCapacity];
            goalMarks = new bool[topology.Layout.LocalCapacity];
            goalSeeds = new List<IntegrationSeed>(topology.Layout.LocalCapacity);
        }

        public void Build(NavigationProfileSnapshot snapshot, int goalSector, int goalComponent,
            IReadOnlyList<int> goalCells, SharedNavigationPolicy output)
        {
            foreach (var operation in BuildSlices(snapshot, goalSector, goalComponent, goalCells, output)) { }
        }

        internal IEnumerable<NavigationWorkKind> BuildSlices(NavigationProfileSnapshot snapshot, int goalSector,
            int goalComponent, IReadOnlyList<int> goalCells, SharedNavigationPolicy output)
        {
            if (goalCells == null) throw new ArgumentNullException(nameof(goalCells));
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (!ReferenceEquals(snapshot, topology.Snapshot) || !ReferenceEquals(output.Topology, topology))
                throw new ArgumentException("Profile snapshot and output must match the builder's exact topology.");
            var sector = topology.GetSector(goalSector);
            if (goalComponent < 0 || goalComponent >= sector.ComponentCount)
                throw new ArgumentOutOfRangeException(nameof(goalComponent));
            if (goalCells.Count == 0)
                throw new ArgumentException("At least one destination cell is required.", nameof(goalCells));

            int width = topology.Layout.Width, stride = topology.Layout.SectorWidth;
            var b = sector.Bounds;
            for (int i = 0; i < goalMarks.Length; i++)
            {
                yield return NavigationWorkKind.Sector;
                goalMarks[i] = false;
            }
            for (int i = 0; i < goalCells.Count; i++)
            {
                yield return NavigationWorkKind.Sector;
                int cell = goalCells[i];
                int x = cell % width, z = cell / width;
                if (cell < 0 || !b.Contains(x, z) || topology.GetComponent(x, z) != goalComponent)
                    throw new ArgumentException("Destination cells must be in the same traversable sector component.", nameof(goalCells));
                goalMarks[(z - b.MinZ) * stride + x - b.MinX] = true;
            }

            int count = 0;
            goalSeeds.Clear();
            for (int z = b.MinZ; z < b.MaxZExclusive; z++)
            for (int x = b.MinX; x < b.MaxXExclusive; x++)
            {
                yield return NavigationWorkKind.Sector;
                if (!goalMarks[(z - b.MinZ) * stride + x - b.MinX]) continue;
                canonicalGoals[count++] = z * width + x;
                goalSeeds.Add(new IntegrationSeed(x, z));
            }

            foreach (var operation in integrationBuilder.BuildSlices(snapshot, goalSector, goalSeeds, goalIntegration))
                yield return operation;
            while (heap.Count > 0)
            {
                yield return NavigationWorkKind.Graph;
                heap.ClearOne();
            }
            for (int i = 0; i < costs.Length; i++)
            {
                yield return NavigationWorkKind.Graph;
                costs[i] = IntegrationField.Unreachable;
                next[i] = SharedNavigationPolicy.NoRoute;
            }
            for (int id = sector.FirstGateway; id < sector.FirstGateway + sector.GatewayCount; id++)
            {
                yield return NavigationWorkKind.Graph;
                var node = topology.GetGateway(id);
                uint cost = goalIntegration.GetCost(node.Cell % width, node.Cell / width);
                if (cost != IntegrationField.Unreachable)
                    Relax(id, SharedNavigationPolicy.GoalConnector, cost);
            }

            while (heap.Count > 0)
            {
                yield return NavigationWorkKind.Graph;
                heap.TryExtractMin(out var current);
                var node = topology.GetGateway(current.Cell);
                for (int i = node.FirstIncoming; i < node.FirstIncoming + node.IncomingCount; i++)
                {
                    yield return NavigationWorkKind.Graph;
                    var edge = topology.GetIncomingEdge(i);
                    ulong total = (ulong)edge.Cost + costs[node.Id];
                    if (total < IntegrationField.Unreachable)
                        Relax(edge.From, node.Id, (uint)total);
                }
            }

            foreach (var operation in output.PublishSlices(goalSector, goalComponent, canonicalGoals, count, costs, next))
                yield return operation;
        }

        private void Relax(int id, int successor, uint cost)
        {
            if (cost > costs[id]) return;
            if (cost == costs[id])
            {
                // Goal connectors win ties, then lowest successor gateway ID.
                if (successor < next[id]) next[id] = successor;
                return;
            }
            costs[id] = cost;
            next[id] = successor;
            int priority = SectorDistanceSearch.SignedPriority(cost);
            heap.InsertOrUpdate(id, priority, priority);
        }
    }
}
