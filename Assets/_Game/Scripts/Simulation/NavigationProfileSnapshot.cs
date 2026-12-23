using System.Numerics;

namespace FantasyRTS.Simulation
{
    /// <summary>Immutable derived navigation data for a profile at one world revision.</summary>
    public sealed class NavigationProfileSnapshot
    {
        public const uint Unreachable = uint.MaxValue;

        private readonly byte[] walkable;
        private readonly byte[] transitions;
        private readonly uint[] enteringCosts;

        public int Width { get; }
        public int Depth { get; }
        public float CellSize { get; }
        public Vector3 Origin { get; }
        public ulong Revision { get; }
        public MovementProfile Profile { get; }

        internal NavigationProfileSnapshot(NavigationWorld world, MovementProfile profile,
            byte[] walkable, byte[] transitions, uint[] enteringCosts)
        {
            Width = world.Width;
            Depth = world.Depth;
            CellSize = world.CellSize;
            Origin = world.Origin;
            Revision = world.Revision;
            Profile = profile;
            this.walkable = walkable;
            this.transitions = transitions;
            this.enteringCosts = enteringCosts;
        }

        public bool Contains(int x, int z) => x >= 0 && x < Width && z >= 0 && z < Depth;
        public bool TryWorldToCell(Vector3 position, out int x, out int z)
        {
            double column = ((double)position.X - Origin.X) / CellSize;
            double row = ((double)position.Z - Origin.Z) / CellSize;
            if (column >= 0 && column < Width && row >= 0 && row < Depth)
            {
                x = (int)column;
                z = (int)row;
                return true;
            }
            x = z = -1;
            return false;
        }
        public bool IsWalkable(int x, int z) => Contains(x, z) && walkable[z * Width + x] != 0;
        public byte GetTransitionMask(int x, int z) => Contains(x, z) ? transitions[z * Width + x] : (byte)0;

        public bool TryGetTransitionCost(int x, int z, NavigationDirection direction, out uint cost)
        {
            cost = Unreachable;
            if (!NavigationDirections.TryOffset(direction, out int dx, out int dz) ||
                (GetTransitionMask(x, z) & (1 << (int)direction)) == 0)
                return false;

            // An enabled transition always has an in-bounds successor.
            uint weight = enteringCosts[(z + dz) * Width + x + dx];
            cost = weight * (dx != 0 && dz != 0 ? 14u : 10u);
            return true;
        }
    }
}
