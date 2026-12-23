namespace FantasyRTS.Simulation
{
    public enum SectorEdgeKind : byte { IntraSector, CrossSector }

    public readonly struct SectorPortal
    {
        public readonly int Id, SectorA, SectorB, ProfileId, FirstPair, PairCount;
        public readonly NavigationDirection BoundarySide;

        internal SectorPortal(int id, int a, int b, int profileId, NavigationDirection side, int first, int count)
        {
            Id = id; SectorA = a; SectorB = b; ProfileId = profileId;
            BoundarySide = side; FirstPair = first; PairCount = count;
        }
    }

    public readonly struct GatewayPair
    {
        public readonly int ACell, BCell, ANode, BNode;
        public readonly uint CostAB, CostBA;

        internal GatewayPair(int aCell, int bCell, int aNode, int bNode, uint ab, uint ba)
        {
            ACell = aCell; BCell = bCell; ANode = aNode; BNode = bNode;
            CostAB = ab; CostBA = ba;
        }
    }

    public readonly struct SectorDescriptor
    {
        public readonly SectorBounds Bounds;
        public readonly ulong Revision;
        public readonly int ComponentCount, FirstGateway, GatewayCount;

        internal SectorDescriptor(SectorBounds bounds, ulong revision, int components, int first, int count)
        {
            Bounds = bounds; Revision = revision; ComponentCount = components;
            FirstGateway = first; GatewayCount = count;
        }
    }

    public readonly struct GatewayNode
    {
        public readonly int Id, SectorId, Cell, ComponentId;
        public readonly int FirstOutgoing, OutgoingCount, FirstIncoming, IncomingCount;

        internal GatewayNode(int id, int sectorId, int cell, int componentId,
            int firstOutgoing, int outgoingCount, int firstIncoming, int incomingCount)
        {
            Id = id; SectorId = sectorId; Cell = cell; ComponentId = componentId;
            FirstOutgoing = firstOutgoing; OutgoingCount = outgoingCount;
            FirstIncoming = firstIncoming; IncomingCount = incomingCount;
        }
    }

    public readonly struct SectorGraphEdge
    {
        public readonly int From, To;
        public readonly uint Cost;
        public readonly SectorEdgeKind Kind;

        internal SectorGraphEdge(int from, int to, uint cost, SectorEdgeKind kind)
        {
            From = from; To = to; Cost = cost; Kind = kind;
        }
    }

    /// <summary>Immutable topology for one movement profile and navigation revision.</summary>
    public sealed class SectorTopology
    {
        private readonly SectorDescriptor[] sectors;
        private readonly SectorPortal[] portals;
        private readonly GatewayPair[] pairs;
        private readonly GatewayNode[] gateways;
        private readonly SectorGraphEdge[] outgoing, incoming;
        private readonly int[] components, gatewayByCell;

        public SectorLayout Layout { get; }
        public NavigationProfileSnapshot Snapshot { get; }
        public ulong Revision { get; }
        public MovementProfile Profile { get; }
        public int SectorCount => sectors.Length;
        public int PortalCount => portals.Length;
        public int PairCount => pairs.Length;
        public int GatewayCount => gateways.Length;
        public int EdgeCount => outgoing.Length;

        internal SectorTopology(SectorLayout layout, NavigationProfileSnapshot snapshot, SectorDescriptor[] sectors,
            SectorPortal[] portals, GatewayPair[] pairs, GatewayNode[] gateways, SectorGraphEdge[] outgoing,
            SectorGraphEdge[] incoming, int[] components, int[] gatewayByCell)
        {
            Layout = layout; Snapshot = snapshot; Revision = snapshot.Revision; Profile = snapshot.Profile;
            this.sectors = sectors; this.portals = portals; this.pairs = pairs; this.gateways = gateways;
            this.outgoing = outgoing; this.incoming = incoming;
            this.components = components; this.gatewayByCell = gatewayByCell;
        }

        public SectorDescriptor GetSector(int id) => sectors[id];
        public SectorPortal GetPortal(int id) => portals[id];
        public GatewayPair GetPair(int index) => pairs[index];
        public GatewayNode GetGateway(int id) => gateways[id];
        public SectorGraphEdge GetOutgoingEdge(int index) => outgoing[index];
        public SectorGraphEdge GetIncomingEdge(int index) => incoming[index];

        public int GetComponent(int x, int z) =>
            Layout.TryGetSectorId(x, z, out _) ? components[z * Layout.Width + x] : -1;

        public int GetGatewayId(int x, int z) =>
            Layout.TryGetSectorId(x, z, out _) ? gatewayByCell[z * Layout.Width + x] : -1;
    }
}
