using System;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public sealed class NavigationGrid
    {
        private readonly bool[] blocked;

        public int Width { get; }
        public int Depth { get; }
        public float CellSize { get; }
        public Vector3 Origin { get; }

        public NavigationGrid(int width, int depth, float cellSize, Vector3 origin)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (depth <= 0) throw new ArgumentOutOfRangeException(nameof(depth));
            if (!(cellSize > 0) || float.IsInfinity(cellSize))
                throw new ArgumentOutOfRangeException(nameof(cellSize));

            Width = width;
            Depth = depth;
            CellSize = cellSize;
            Origin = origin;
            blocked = new bool[checked(width * depth)];
        }

        public bool Contains(int x, int z) => x >= 0 && x < Width && z >= 0 && z < Depth;

        // The lower edges belong to the grid. The upper edges are outside it.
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

        public bool TryGetCellCenter(int x, int z, out Vector3 center)
        {
            center = default;
            if (!Contains(x, z))
                return false;

            center = Origin + new Vector3((x + 0.5f) * CellSize, 0, (z + 0.5f) * CellSize);
            return true;
        }

        public bool IsWalkable(int x, int z) => Contains(x, z) && !blocked[z * Width + x];

        public bool IsWalkable(Vector3 position) =>
            TryWorldToCell(position, out int x, out int z) && IsWalkable(x, z);

        public long Revision { get; private set; }

        public bool TrySetBlocked(int x, int z, bool value = true)
        {
            if (!Contains(x, z))
                return false;

            if(blocked[z*Width+x]!=value) Revision++;
            blocked[z * Width + x] = value;
            return true;
        }

        // Block cells with positive area inside the footprint, excluding edge-only contact.
        public void BlockRectangle(Vector3 min, Vector3 max)
        {
            if (!(min.X < max.X && min.Z < max.Z))
                return;

            int left = (int)Math.Clamp(((double)min.X - Origin.X) / CellSize, 0, Width);
            int bottom = (int)Math.Clamp(((double)min.Z - Origin.Z) / CellSize, 0, Depth);
            int right = (int)Math.Ceiling(Math.Clamp(((double)max.X - Origin.X) / CellSize, 0, Width));
            int top = (int)Math.Ceiling(Math.Clamp(((double)max.Z - Origin.Z) / CellSize, 0, Depth));
            for (int z = bottom; z < top; z++)
                for (int x = left; x < right; x++)
                    TrySetBlocked(x, z);
        }
    }
}
