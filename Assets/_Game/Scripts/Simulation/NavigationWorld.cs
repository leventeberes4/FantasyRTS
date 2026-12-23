using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    /// <summary>Simulation-owned map data. Profile snapshots are independent of later edits.</summary>
    public sealed class NavigationWorld
    {
        public const int MaxProfiles = 4;
        private readonly NavigationGrid coordinates;
        private readonly byte[] blocked;
        private readonly uint[] occupancy;
        private readonly ushort[] costs;
        private readonly uint[] terrain;
        private readonly MovementProfile[] profiles;

        public int Width => coordinates.Width;
        public int Depth => coordinates.Depth;
        public float CellSize => coordinates.CellSize;
        public Vector3 Origin => coordinates.Origin;
        public int CellCount => blocked.Length;
        public ulong Revision { get; private set; }

        public NavigationWorld(NavigationGrid grid) : this(grid, new[] { MovementProfile.DefaultLand }) { }

        public NavigationWorld(NavigationGrid grid, IReadOnlyList<MovementProfile> profiles)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            if (profiles == null) throw new ArgumentNullException(nameof(profiles));
            if (profiles.Count == 0 || profiles.Count > MaxProfiles)
                throw new ArgumentOutOfRangeException(nameof(profiles));
            if (!IsFinite(grid.Origin.X) || !IsFinite(grid.Origin.Y) || !IsFinite(grid.Origin.Z))
                throw new ArgumentException("Navigation origin must be finite.", nameof(grid));

            coordinates = grid;
            int count = checked(grid.Width * grid.Depth);
            this.profiles = new MovementProfile[profiles.Count];
            for (int i = 0; i < profiles.Count; i++)
            {
                MovementProfile profile = profiles[i];
                if (profile.AllowedTerrain == 0 || profile.CostMultiplier == 0)
                    throw new ArgumentException("Invalid movement profile.", nameof(profiles));
                for (int j = 0; j < i; j++)
                    if (this.profiles[j].Id == profile.Id)
                        throw new ArgumentException("Duplicate movement profile ID.", nameof(profiles));
                if (!CostFits(count, 1, profile.CostMultiplier))
                    throw new ArgumentException("Profile costs can exceed the finite path cost range.", nameof(profiles));
                this.profiles[i] = profile;
            }

            blocked = new byte[count];
            occupancy = new uint[count];
            costs = new ushort[count];
            terrain = new uint[count];
            for (int z = 0; z < Depth; z++)
            for (int x = 0; x < Width; x++)
            {
                int index = z * Width + x;
                blocked[index] = grid.IsWalkable(x, z) ? (byte)0 : (byte)1;
                costs[index] = 1;
                terrain[index] = MovementProfile.LandTerrain;
            }
        }

        public bool Contains(int x, int z) => coordinates.Contains(x, z);
        public bool TryWorldToCell(Vector3 position, out int x, out int z) =>
            coordinates.TryWorldToCell(position, out x, out z);
        public bool TryGetCellCenter(int x, int z, out Vector3 center) =>
            coordinates.TryGetCellCenter(x, z, out center);

        public bool TryGetProfile(int profileId, out MovementProfile profile)
        {
            foreach (var candidate in profiles)
                if (candidate.Id == profileId)
                {
                    profile = candidate;
                    return true;
                }
            profile = default;
            return false;
        }

        public bool TryResolveProfile(float requiredRadius, uint allowedTerrain, ushort costMultiplier,
            out MovementProfile profile)
        {
            profile = default;
            if (requiredRadius < 0 || !IsFinite(requiredRadius) || allowedTerrain == 0 || costMultiplier == 0)
                return false;
            double radius = Math.Ceiling((double)requiredRadius / MovementProfile.ClearanceIncrement) *
                MovementProfile.ClearanceIncrement;
            bool found = false;
            foreach (var candidate in profiles)
            {
                if (candidate.Radius < radius || candidate.AllowedTerrain != allowedTerrain ||
                    candidate.CostMultiplier != costMultiplier)
                    continue;
                if (!found || candidate.Radius < profile.Radius ||
                    (candidate.Radius == profile.Radius && candidate.Id < profile.Id))
                {
                    profile = candidate;
                    found = true;
                }
            }
            return found;
        }

        public bool TrySetStaticBlocked(int x, int z, bool value = true)
        {
            if (!Contains(x, z)) return false;
            int cell = z * Width + x;
            byte flag = value ? (byte)1 : (byte)0;
            if (blocked[cell] != flag)
            {
                AdvanceRevision();
                blocked[cell] = flag;
            }
            return true;
        }

        public bool TrySetTraversalCost(int x, int z, ushort cost)
        {
            if (!Contains(x, z) || cost == 0) return false;
            foreach (var profile in profiles)
                if (!CostFits(CellCount, cost, profile.CostMultiplier)) return false;
            int cell = z * Width + x;
            if (costs[cell] != cost)
            {
                AdvanceRevision();
                costs[cell] = cost;
            }
            return true;
        }

        public bool TrySetTerrain(int x, int z, uint flags)
        {
            if (!Contains(x, z)) return false;
            int cell = z * Width + x;
            if (terrain[cell] != flags)
            {
                AdvanceRevision();
                terrain[cell] = flags;
            }
            return true;
        }

        // Footprint transactions will build on these checked reference-count operations.
        public bool TryAddOccupancy(int x, int z)
        {
            if (!Contains(x, z)) return false;
            int cell = z * Width + x;
            if (occupancy[cell] == uint.MaxValue) return false;
            AdvanceRevision();
            occupancy[cell]++;
            return true;
        }

        public bool TryRemoveOccupancy(int x, int z)
        {
            if (!Contains(x, z)) return false;
            int cell = z * Width + x;
            if (occupancy[cell] == 0) return false;
            AdvanceRevision();
            occupancy[cell]--;
            return true;
        }

        private void AdvanceRevision() => Revision = checked(Revision + 1);

        private static bool CostFits(int count, ushort cost, ushort multiplier)
        {
            ulong edge = 14UL * cost * multiplier;
            return edge <= (uint.MaxValue - 1UL) / (ulong)Math.Max(1, count - 1);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private bool Eligible(int cell, MovementProfile profile) =>
            blocked[cell] == 0 && occupancy[cell] == 0 && (terrain[cell] & profile.AllowedTerrain) != 0;

        public bool IsSegmentTraversable(int profileId, Vector3 start, Vector3 end) =>
            TryGetProfile(profileId, out var profile) && IsSegmentTraversable(profile, start, end);

        public bool IsDefaultCostSegment(int profileId, Vector3 start, Vector3 end) =>
            TryGetProfile(profileId, out var profile) && profile.CostMultiplier == 1 &&
            IsSegmentTraversable(profile, start, end, true);

        public NavigationProfileSnapshot BuildProfileSnapshot(int profileId)
        {
            if (!TryGetProfile(profileId, out var profile))
                throw new ArgumentOutOfRangeException(nameof(profileId));
            var walkable = new byte[CellCount];
            var masks = new byte[CellCount];
            var weights = new uint[CellCount];
            for (int z = 0; z < Depth; z++)
            for (int x = 0; x < Width; x++)
            {
                int cell = z * Width + x;
                TryGetCellCenter(x, z, out var center);
                if (IsSegmentTraversable(profile, center, center))
                {
                    walkable[cell] = 1;
                    weights[cell] = (uint)costs[cell] * profile.CostMultiplier;
                }
            }
            for (int z = 0; z < Depth; z++)
            for (int x = 0; x < Width; x++)
            {
                int cell = z * Width + x;
                if (walkable[cell] == 0) continue;
                TryGetCellCenter(x, z, out var from);
                for (int d = 0; d < 8; d++)
                {
                    NavigationDirections.TryOffset((NavigationDirection)d, out int dx, out int dz);
                    int nx = x + dx, nz = z + dz;
                    if (!Contains(nx, nz) || walkable[nz * Width + nx] == 0) continue;
                    if (dx != 0 && dz != 0 &&
                        (walkable[z * Width + nx] == 0 || walkable[nz * Width + x] == 0)) continue;
                    TryGetCellCenter(nx, nz, out var to);
                    if (IsSegmentTraversable(profile, from, to))
                        masks[cell] |= (byte)(1 << d);
                }
            }
            return new NavigationProfileSnapshot(this, profile, walkable, masks, weights);
        }

        private bool IsSegmentTraversable(MovementProfile profile, Vector3 from, Vector3 to,
            bool requireDefaultCost = false)
        {
            if (!TryWorldToCell(from, out _, out _) || !TryWorldToCell(to, out _, out _))
                return false;

            // Calculate in local world units with double precision. A touching obstacle
            // is blocked, including a cell corner touched by a zero-radius profile.
            double ax = (double)from.X - Origin.X, az = (double)from.Z - Origin.Z;
            double bx = (double)to.X - Origin.X, bz = (double)to.Z - Origin.Z;
            double radius = profile.Radius;
            double minX = Math.Min(ax, bx) - radius, maxX = Math.Max(ax, bx) + radius;
            double minZ = Math.Min(az, bz) - radius, maxZ = Math.Max(az, bz) + radius;
            if (minX < 0 || minZ < 0 || maxX > (double)Width * CellSize || maxZ > (double)Depth * CellSize)
                return false;

            double tolerance = CellSize * 1e-6;
            double threshold = (radius + tolerance) * (radius + tolerance);
            int left = (int)Math.Clamp(Math.Floor((minX - tolerance) / CellSize), 0, Width - 1);
            int right = (int)Math.Clamp(Math.Floor((maxX + tolerance) / CellSize), 0, Width - 1);
            int bottom = (int)Math.Clamp(Math.Floor((minZ - tolerance) / CellSize), 0, Depth - 1);
            int top = (int)Math.Clamp(Math.Floor((maxZ + tolerance) / CellSize), 0, Depth - 1);
            for (int z = bottom; z <= top; z++)
            for (int x = left; x <= right; x++)
            {
                int cell = z * Width + x;
                if (Eligible(cell, profile) && (!requireDefaultCost || costs[cell] == 1)) continue;
                double x0 = x * (double)CellSize, z0 = z * (double)CellSize;
                if (NavigationClearance.SegmentRectangleDistanceSquared(
                    ax, az, bx, bz, x0, z0, x0 + CellSize, z0 + CellSize) <= threshold)
                    return false;
            }
            return true;
        }
    }
}
