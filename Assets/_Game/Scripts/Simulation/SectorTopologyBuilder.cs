using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    /// <summary>Scalar topology builder. Scratch storage is reused across profile builds.</summary>
    public sealed class SectorTopologyBuilder
    {
        private readonly SectorLayout layout;
        private readonly int[] cellQueue;
        private readonly SectorDistanceSearch distanceSearch;
        private readonly List<SectorPortal> portals = new List<SectorPortal>();
        private readonly List<GatewayPair> pairs = new List<GatewayPair>();
        private readonly List<GatewayNode> gateways = new List<GatewayNode>();
        private readonly List<SectorGraphEdge> edges = new List<SectorGraphEdge>();

        public SectorTopologyBuilder(SectorLayout layout)
        {
            this.layout = layout ?? throw new ArgumentNullException(nameof(layout));
            cellQueue = new int[layout.LocalCapacity];
            distanceSearch = new SectorDistanceSearch(layout);
        }

        public SectorTopology Build(NavigationProfileSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (snapshot.Width != layout.Width || snapshot.Depth != layout.Depth)
                throw new ArgumentException("Profile grid does not match the sector layout.", nameof(snapshot));

            portals.Clear();
            pairs.Clear();
            gateways.Clear();
            edges.Clear();
            int cellCount = checked(layout.Width * layout.Depth);
            var components = new int[cellCount];
            var gatewayByCell = new int[cellCount];
            Array.Fill(components, -1);
            Array.Fill(gatewayByCell, -1);
            var sectors = new SectorDescriptor[layout.SectorCount];

            for (int id = 0; id < layout.SectorCount; id++)
            {
                var bounds = layout.GetSector(id);
                int componentCount = LabelComponents(snapshot, bounds, components);
                sectors[id] = new SectorDescriptor(bounds, snapshot.Revision, componentCount, 0, 0);

                if (bounds.MaxXExclusive < layout.Width)
                    ScanBoundary(snapshot, bounds, id + 1, NavigationDirection.East, gatewayByCell);
                if (bounds.MaxZExclusive < layout.Depth)
                    ScanBoundary(snapshot, bounds, id + layout.SectorsAcross, NavigationDirection.North, gatewayByCell);
            }

            // Assign canonical IDs in sector order and then row-major cell order.
            for (int id = 0; id < sectors.Length; id++)
            {
                var sector = sectors[id];
                var bounds = sector.Bounds;
                int first = gateways.Count;
                for (int z = bounds.MinZ; z < bounds.MaxZExclusive; z++)
                for (int x = bounds.MinX; x < bounds.MaxXExclusive; x++)
                {
                    int cell = z * layout.Width + x;
                    if (gatewayByCell[cell] != -2) continue;
                    int node = gateways.Count;
                    gatewayByCell[cell] = node;
                    gateways.Add(new GatewayNode(node, id, cell, components[cell], 0, 0, 0, 0));
                }
                sectors[id] = new SectorDescriptor(bounds, snapshot.Revision, sector.ComponentCount,
                    first, gateways.Count - first);
            }

            for (int i = 0; i < pairs.Count; i++)
            {
                var pair = pairs[i];
                int a = gatewayByCell[pair.ACell], b = gatewayByCell[pair.BCell];
                pairs[i] = new GatewayPair(pair.ACell, pair.BCell, a, b, pair.CostAB, pair.CostBA);
                edges.Add(new SectorGraphEdge(a, b, pair.CostAB, SectorEdgeKind.CrossSector));
                edges.Add(new SectorGraphEdge(b, a, pair.CostBA, SectorEdgeKind.CrossSector));
            }

            foreach (var sector in sectors)
                AddIntraSectorEdges(snapshot, sector);

            edges.Sort(CompareOutgoing);
            var outgoing = edges.ToArray();
            var incoming = edges.ToArray();
            Array.Sort(incoming, CompareIncoming);
            int outIndex = 0, inIndex = 0;
            for (int id = 0; id < gateways.Count; id++)
            {
                int firstOut = outIndex, firstIn = inIndex;
                while (outIndex < outgoing.Length && outgoing[outIndex].From == id) outIndex++;
                while (inIndex < incoming.Length && incoming[inIndex].To == id) inIndex++;
                var node = gateways[id];
                gateways[id] = new GatewayNode(id, node.SectorId, node.Cell, node.ComponentId,
                    firstOut, outIndex - firstOut, firstIn, inIndex - firstIn);
            }

            return new SectorTopology(layout, snapshot, sectors, portals.ToArray(), pairs.ToArray(),
                gateways.ToArray(), outgoing, incoming, components, gatewayByCell);
        }

        private int LabelComponents(NavigationProfileSnapshot snapshot, SectorBounds bounds, int[] components)
        {
            int count = 0;
            for (int z = bounds.MinZ; z < bounds.MaxZExclusive; z++)
            for (int x = bounds.MinX; x < bounds.MaxXExclusive; x++)
            {
                int cell = z * layout.Width + x;
                if (!snapshot.IsWalkable(x, z) || components[cell] >= 0) continue;
                int read = 0, write = 1;
                cellQueue[0] = cell;
                components[cell] = count;
                while (read < write)
                {
                    int current = cellQueue[read++];
                    int cx = current % layout.Width, cz = current / layout.Width;
                    byte mask = snapshot.GetTransitionMask(cx, cz);
                    for (int d = 0; d < 8; d++)
                    {
                        if ((mask & (1 << d)) == 0) continue;
                        NavigationDirections.TryOffset((NavigationDirection)d, out int dx, out int dz);
                        int nx = cx + dx, nz = cz + dz;
                        if (!bounds.Contains(nx, nz)) continue;
                        int next = nz * layout.Width + nx;
                        if (components[next] >= 0) continue;
                        components[next] = count;
                        cellQueue[write++] = next;
                    }
                }
                count++;
            }
            return count;
        }

        private void ScanBoundary(NavigationProfileSnapshot snapshot, SectorBounds bounds, int neighbor,
            NavigationDirection side, int[] gatewayByCell)
        {
            bool east = side == NavigationDirection.East;
            var reverse = east ? NavigationDirection.West : NavigationDirection.South;
            int length = east ? bounds.Depth : bounds.Width;
            int first = -1;
            for (int index = 0; index < length; index++)
            {
                int x = east ? bounds.MaxXExclusive - 1 : bounds.MinX + index;
                int z = east ? bounds.MinZ + index : bounds.MaxZExclusive - 1;
                int nx = x + (east ? 1 : 0), nz = z + (east ? 0 : 1);
                if (snapshot.TryGetTransitionCost(x, z, side, out uint ab) &&
                    snapshot.TryGetTransitionCost(nx, nz, reverse, out uint ba))
                {
                    if (first < 0) first = pairs.Count;
                    int a = z * layout.Width + x, b = nz * layout.Width + nx;
                    gatewayByCell[a] = gatewayByCell[b] = -2;
                    pairs.Add(new GatewayPair(a, b, -1, -1, ab, ba));
                }
                else if (first >= 0)
                {
                    FinishPortal(first);
                    first = -1;
                }
            }
            if (first >= 0) FinishPortal(first);

            void FinishPortal(int start)
            {
                portals.Add(new SectorPortal(portals.Count, bounds.Id, neighbor,
                    snapshot.Profile.Id, side, start, pairs.Count - start));
            }
        }

        private void AddIntraSectorEdges(NavigationProfileSnapshot snapshot, SectorDescriptor sector)
        {
            int end = sector.FirstGateway + sector.GatewayCount;
            for (int targetId = sector.FirstGateway; targetId < end; targetId++)
            {
                var target = gateways[targetId];
                distanceSearch.Search(snapshot, sector.Bounds, target.Cell, reverse: true);
                for (int sourceId = sector.FirstGateway; sourceId < end; sourceId++)
                {
                    var source = gateways[sourceId];
                    if (sourceId == targetId || source.ComponentId != target.ComponentId) continue;
                    uint cost = distanceSearch.GetDistance(sector.Bounds, source.Cell);
                    if (cost != NavigationProfileSnapshot.Unreachable)
                        edges.Add(new SectorGraphEdge(sourceId, targetId, cost, SectorEdgeKind.IntraSector));
                }
            }
        }

        private static int CompareOutgoing(SectorGraphEdge a, SectorGraphEdge b)
        {
            int compare = a.From.CompareTo(b.From);
            return compare != 0 ? compare : a.To.CompareTo(b.To);
        }

        private static int CompareIncoming(SectorGraphEdge a, SectorGraphEdge b)
        {
            int compare = a.To.CompareTo(b.To);
            return compare != 0 ? compare : a.From.CompareTo(b.From);
        }
    }
}
