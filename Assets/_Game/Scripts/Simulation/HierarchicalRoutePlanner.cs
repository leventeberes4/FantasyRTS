using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public enum HierarchicalRouteStatus : byte { Reachable, InvalidEndpoint, Unreachable, SnapshotMismatch }

    public readonly struct GatewayTransition
    {
        public readonly int FromCell, ToCell, FromSector, ToSector, FromGateway, ToGateway;
        public readonly uint Cost;
        public readonly SectorEdgeKind Kind;

        internal GatewayTransition(int fromCell, int toCell, int fromSector, int toSector,
            int fromGateway, int toGateway, uint cost, SectorEdgeKind kind)
        {
            FromCell = fromCell;
            ToCell = toCell;
            FromSector = fromSector;
            ToSector = toSector;
            FromGateway = fromGateway;
            ToGateway = toGateway;
            Cost = cost;
            Kind = kind;
        }
    }

    public readonly struct HierarchicalRouteResult
    {
        public readonly HierarchicalRouteStatus Status;
        public readonly uint Cost;
        public readonly int NodesVisited, EdgesVisited;
        public readonly ulong Revision;
        public readonly int ProfileId;
        public bool Reachable => Status == HierarchicalRouteStatus.Reachable;

        internal HierarchicalRouteResult(HierarchicalRouteStatus status, uint cost, int nodes, int edges,
            SectorTopology topology)
        {
            Status = status;
            Cost = cost;
            NodesVisited = nodes;
            EdgesVisited = edges;
            Revision = topology.Revision;
            ProfileId = topology.Profile.Id;
        }
    }

    /// <summary>Sequential, reusable A* workspace bound to one immutable profile topology.</summary>
    public sealed class HierarchicalRoutePlanner
    {
        private readonly SectorTopology topology;
        private readonly SectorDistanceSearch fromStart, toGoal;
        private readonly PathfindingHeap open;
        private readonly uint[] costs;
        private readonly int[] parents, stamps;
        private int generation;
        private readonly int goalNode;
        public int MaxTransitions => goalNode + 1;

        public HierarchicalRoutePlanner(SectorTopology topology)
        {
            this.topology = topology ?? throw new ArgumentNullException(nameof(topology));
            fromStart = new SectorDistanceSearch(topology.Layout);
            toGoal = new SectorDistanceSearch(topology.Layout);
            goalNode = topology.GatewayCount;
            int capacity = checked(goalNode + 1);
            costs = new uint[capacity];
            parents = new int[capacity];
            stamps = new int[capacity];
            open = new PathfindingHeap(capacity);
        }

        // The caller supplies the current profile snapshot; exact identity prevents
        // accidentally accepting another map/profile with the same revision number.
        // Route transitions join cells, with -1 gateway IDs denoting endpoint connectors.
        // Reserve MaxTransitions in the caller's list to avoid output allocations.
        public HierarchicalRouteResult FindRoute(NavigationProfileSnapshot snapshot, Vector3 start, Vector3 destination,
            List<GatewayTransition> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear();
            if (!ReferenceEquals(snapshot, topology.Snapshot))
                return Failure(HierarchicalRouteStatus.SnapshotMismatch);
            if (!snapshot.TryWorldToCell(start, out int sx, out int sz) || !snapshot.IsWalkable(sx, sz) ||
                !snapshot.TryWorldToCell(destination, out int gx, out int gz) || !snapshot.IsWalkable(gx, gz))
                return Failure(HierarchicalRouteStatus.InvalidEndpoint);

            var layout = topology.Layout;
            int startCell = sz * layout.Width + sx;
            int goalCell = gz * layout.Width + gx;
            layout.TryGetSectorId(sx, sz, out int startSector);
            layout.TryGetSectorId(gx, gz, out int goalSector);
            var startBounds = topology.GetSector(startSector);
            var goalBounds = topology.GetSector(goalSector);

            open.Clear();
            if (generation == int.MaxValue)
            {
                Array.Clear(stamps, 0, stamps.Length);
                generation = 0;
            }
            generation++;

            fromStart.Search(snapshot, startBounds.Bounds, startCell, reverse: false);
            toGoal.Search(snapshot, goalBounds.Bounds, goalCell, reverse: true);

            // Same-sector direct connection competes with any cheaper route via other sectors.
            if (startSector == goalSector)
                Relax(goalNode, -1, fromStart.GetDistance(startBounds.Bounds, goalCell), 0);

            for (int id = startBounds.FirstGateway; id < startBounds.FirstGateway + startBounds.GatewayCount; id++)
            {
                var gateway = topology.GetGateway(id);
                Relax(id, -1, fromStart.GetDistance(startBounds.Bounds, gateway.Cell), Heuristic(gateway.Cell, gx, gz));
            }

            int nodesVisited = 0, edgesVisited = 0;
            while (open.TryExtractMin(out var current))
            {
                int id = current.Cell;
                if (id == goalNode)
                {
                    Reconstruct(output, startCell, goalCell, startSector, goalSector);
                    return new HierarchicalRouteResult(HierarchicalRouteStatus.Reachable, costs[id],
                        nodesVisited, edgesVisited, topology);
                }

                nodesVisited++;
                var gateway = topology.GetGateway(id);
                if (gateway.SectorId == goalSector)
                    Relax(goalNode, id, (ulong)costs[id] + toGoal.GetDistance(goalBounds.Bounds, gateway.Cell), 0);

                for (int e = gateway.FirstOutgoing; e < gateway.FirstOutgoing + gateway.OutgoingCount; e++)
                {
                    var edge = topology.GetOutgoingEdge(e);
                    edgesVisited++;
                    Relax(edge.To, id, (ulong)costs[id] + edge.Cost,
                        Heuristic(topology.GetGateway(edge.To).Cell, gx, gz));
                }
            }

            return Failure(HierarchicalRouteStatus.Unreachable, nodesVisited, edgesVisited);
        }

        private HierarchicalRouteResult Failure(HierarchicalRouteStatus status, int nodes = 0, int edges = 0) =>
            new HierarchicalRouteResult(status, NavigationProfileSnapshot.Unreachable, nodes, edges, topology);

        private ulong Heuristic(int cell, int gx, int gz)
        {
            int dx = Math.Abs(cell % topology.Layout.Width - gx);
            int dz = Math.Abs(cell / topology.Layout.Width - gz);
            // Octile distance with minimum positive weight 1 is admissible and consistent.
            return 10UL * (uint)Math.Max(dx, dz) + 4UL * (uint)Math.Min(dx, dz);
        }

        private void Relax(int node, int parent, ulong nextCost, ulong heuristic)
        {
            if (nextCost >= NavigationProfileSnapshot.Unreachable ||
                (stamps[node] == generation && nextCost >= costs[node]))
                return;
            costs[node] = (uint)nextCost;
            parents[node] = parent;
            stamps[node] = generation;
            uint score = (uint)Math.Min(nextCost + heuristic, uint.MaxValue);
            open.InsertOrUpdate(node, SectorDistanceSearch.SignedPriority(score),
                SectorDistanceSearch.SignedPriority(costs[node]));
        }

        private void Reconstruct(List<GatewayTransition> output, int startCell, int goalCell,
            int startSector, int goalSector)
        {
            int node = goalNode;
            while (node >= 0)
            {
                int parent = parents[node];
                int fromCell = parent < 0 ? startCell : topology.GetGateway(parent).Cell;
                int fromSector = parent < 0 ? startSector : topology.GetGateway(parent).SectorId;
                int toCell = node == goalNode ? goalCell : topology.GetGateway(node).Cell;
                int toSector = node == goalNode ? goalSector : topology.GetGateway(node).SectorId;
                uint cost = costs[node] - (parent < 0 ? 0u : costs[parent]);
                output.Add(new GatewayTransition(fromCell, toCell, fromSector, toSector, parent,
                    node == goalNode ? -1 : node, cost,
                    fromSector == toSector ? SectorEdgeKind.IntraSector : SectorEdgeKind.CrossSector));
                node = parent;
            }
            output.Reverse();
        }
    }
}
