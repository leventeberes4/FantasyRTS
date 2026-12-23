using System;

namespace FantasyRTS.Simulation
{
    public readonly struct SectorBounds
    {
        public readonly int Id, MinX, MinZ, Width, Depth;
        public int MaxXExclusive => MinX + Width;
        public int MaxZExclusive => MinZ + Depth;

        internal SectorBounds(int id, int minX, int minZ, int width, int depth)
        {
            Id = id;
            MinX = minX;
            MinZ = minZ;
            Width = width;
            Depth = depth;
        }

        public bool Contains(int x, int z) =>
            x >= MinX && x < MaxXExclusive && z >= MinZ && z < MaxZExclusive;
    }

    public sealed class SectorLayout
    {
        public const int DefaultSectorSize = 16;
        public int Width { get; }
        public int Depth { get; }
        public int SectorWidth { get; }
        public int SectorDepth { get; }
        public int SectorsAcross { get; }
        public int SectorsDeep { get; }
        public int SectorCount { get; }
        public int LocalCapacity { get; }

        public SectorLayout(int width, int depth, int sectorWidth = DefaultSectorSize, int sectorDepth = DefaultSectorSize)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (depth <= 0) throw new ArgumentOutOfRangeException(nameof(depth));
            if (sectorWidth <= 0) throw new ArgumentOutOfRangeException(nameof(sectorWidth));
            if (sectorDepth <= 0) throw new ArgumentOutOfRangeException(nameof(sectorDepth));
            _ = checked(width * depth);
            Width = width;
            Depth = depth;
            SectorWidth = sectorWidth;
            SectorDepth = sectorDepth;
            SectorsAcross = 1 + (width - 1) / sectorWidth;
            SectorsDeep = 1 + (depth - 1) / sectorDepth;
            SectorCount = checked(SectorsAcross * SectorsDeep);
            LocalCapacity = checked(sectorWidth * Math.Min(sectorDepth, depth));
        }

        public SectorBounds GetSector(int id)
        {
            if ((uint)id >= (uint)SectorCount) throw new ArgumentOutOfRangeException(nameof(id));
            int x = id % SectorsAcross * SectorWidth;
            int z = id / SectorsAcross * SectorDepth;
            return new SectorBounds(id, x, z, Math.Min(SectorWidth, Width - x), Math.Min(SectorDepth, Depth - z));
        }

        public bool TryGetSectorId(int x, int z, out int id)
        {
            if (x < 0 || x >= Width || z < 0 || z >= Depth)
            {
                id = -1;
                return false;
            }
            id = z / SectorDepth * SectorsAcross + x / SectorWidth;
            return true;
        }

        public bool TryGetLocalCell(int x, int z, out int sectorId, out int localCell)
        {
            localCell = -1;
            if (!TryGetSectorId(x, z, out sectorId)) return false;
            var sector = GetSector(sectorId);
            localCell = (z - sector.MinZ) * SectorWidth + x - sector.MinX;
            return true;
        }

        public bool TryGetWorldCell(int sectorId, int localCell, out int x, out int z)
        {
            x = z = -1;
            if ((uint)sectorId >= (uint)SectorCount || localCell < 0 || localCell >= LocalCapacity)
                return false;
            var sector = GetSector(sectorId);
            int localX = localCell % SectorWidth, localZ = localCell / SectorWidth;
            if (localX >= sector.Width || localZ >= sector.Depth) return false;
            x = sector.MinX + localX;
            z = sector.MinZ + localZ;
            return true;
        }
    }
}
