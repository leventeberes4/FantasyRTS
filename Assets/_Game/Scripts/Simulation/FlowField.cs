using System;

namespace FantasyRTS.Simulation
{
    public enum FlowDirection : byte
    {
        North = 0, NorthEast = 1, East = 2, SouthEast = 3,
        South = 4, SouthWest = 5, West = 6, NorthWest = 7,
        Terminal = 8, Unreachable = 255
    }

    /// <summary>Caller-owned reusable directions for an integration field generation.</summary>
    public sealed class FlowField
    {
        private readonly byte[] directions;
        private IntegrationField source;
        private ulong sourceGeneration;

        public SectorLayout Layout { get; }
        public NavigationProfileSnapshot Snapshot { get; private set; }
        public SectorBounds Bounds { get; private set; }
        public bool IsBuilt => Snapshot != null;

        public FlowField(SectorLayout layout)
        {
            Layout = layout ?? throw new ArgumentNullException(nameof(layout));
            directions = new byte[layout.LocalCapacity];
            Array.Fill(directions, (byte)FlowDirection.Unreachable);
        }

        public bool Matches(NavigationProfileSnapshot snapshot, int sectorId) =>
            IsBuilt && ReferenceEquals(Snapshot, snapshot) && Bounds.Id == sectorId;

        public bool Matches(IntegrationField integration) =>
            IsBuilt && ReferenceEquals(source, integration) && sourceGeneration == integration.Generation;

        public FlowDirection GetDirection(int x, int z) =>
            IsBuilt && Bounds.Contains(x, z)
                ? (FlowDirection)directions[(z - Bounds.MinZ) * Layout.SectorWidth + x - Bounds.MinX]
                : FlowDirection.Unreachable;

        public FlowDirection GetLocalDirection(int localCell) =>
            IsBuilt && Layout.TryGetWorldCell(Bounds.Id, localCell, out _, out _) ?
                (FlowDirection)directions[localCell] : FlowDirection.Unreachable;

        public bool TryGetNextCell(int x, int z, out int nextX, out int nextZ)
        {
            nextX = nextZ = -1;
            if (!NavigationDirections.TryOffset((NavigationDirection)GetDirection(x, z), out int dx, out int dz))
                return false;
            nextX = x + dx;
            nextZ = z + dz;
            return true;
        }

        internal void Publish(IntegrationField integration, byte[] result)
        {
            Array.Copy(result, directions, directions.Length);
            source = integration;
            sourceGeneration = integration.Generation;
            Snapshot = integration.Snapshot;
            Bounds = integration.Bounds;
        }
    }
}
