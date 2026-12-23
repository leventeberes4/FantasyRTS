namespace FantasyRTS.Simulation
{
    /// <summary>A cardinal crossing and the cost-to-go at its receiving cell.</summary>
    public readonly struct GatewayExit
    {
        public readonly int X, Z;
        public readonly NavigationDirection Direction;
        public readonly uint DownstreamCost;

        public GatewayExit(int x, int z, NavigationDirection direction, uint downstreamCost)
        {
            X = x;
            Z = z;
            Direction = direction;
            DownstreamCost = downstreamCost;
        }

        // The same exact cardinal crossing validity rule as SectorTopologyBuilder.
        public bool TryGetSeed(NavigationProfileSnapshot snapshot, SectorBounds bounds, out IntegrationSeed seed)
        {
            seed = default;
            if (snapshot == null || !bounds.Contains(X, Z) ||
                !NavigationDirections.TryOffset(Direction, out int dx, out int dz) ||
                (dx != 0 && dz != 0) || bounds.Contains(X + dx, Z + dz) ||
                !snapshot.TryGetTransitionCost(X, Z, Direction, out uint cost))
                return false;

            var reverse = (NavigationDirection)(((int)Direction + 4) % 8);
            if (!snapshot.TryGetTransitionCost(X + dx, Z + dz, reverse, out _))
                return false;
            ulong total = (ulong)cost + DownstreamCost;
            if (total >= IntegrationField.Unreachable) return false;
            seed = new IntegrationSeed(X, Z, (uint)total);
            return true;
        }
    }
}
