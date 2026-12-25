using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    /// <summary>Resolves an obstructed group click to a common reachable anchor per profile and region.</summary>
    public sealed class SharedDestinationResolver
    {
        private sealed class ProfileRegions
        {
            public readonly NavigationProfileSnapshot Snapshot;
            public readonly int[] Regions;
            public readonly Dictionary<int, Vector3> Resolved = new();
            public Vector3 LastClick;
            public bool HasClick;

            public ProfileRegions(NavigationProfileSnapshot snapshot, SectorLayout layout)
            {
                Snapshot = snapshot;
                int width = snapshot.Width;
                Regions = new int[checked(width * snapshot.Depth)];
                Array.Fill(Regions, -1);
                var queue = new int[Regions.Length];
                int region = 0;
                for (int cell = 0; cell < Regions.Length; cell++)
                {
                    if (Regions[cell] >= 0 || !snapshot.IsWalkable(cell % width, cell / width)) continue;
                    int first = 0, last = 0;
                    queue[last++] = cell;
                    Regions[cell] = region;
                    while (first < last)
                    {
                        int current = queue[first++];
                        int x = current % width, z = current / width;
                        layout.TryGetSectorId(x, z, out int sector);
                        for (int d = 0; d < 8; d++)
                        {
                            var direction = (NavigationDirection)d;
                            if (!snapshot.TryGetTransitionCost(x, z, direction, out _)) continue;
                            NavigationDirections.TryOffset(direction, out int dx, out int dz);
                            int nx = x + dx, nz = z + dz;
                            layout.TryGetSectorId(nx, nz, out int nextSector);
                            if (nextSector != sector && dx != 0 && dz != 0) continue;
                            int next = nz * width + nx;
                            if (Regions[next] >= 0) continue;
                            Regions[next] = region;
                            queue[last++] = next;
                        }
                    }
                    region++;
                }
            }
        }

        private readonly NavigationWorld world;
        private readonly Dictionary<int, ProfileRegions> profiles = new();

        public SharedDestinationResolver(NavigationWorld world, SectorLayout layout,
            IEnumerable<NavigationProfileSnapshot> snapshots)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            foreach (var snapshot in snapshots)
                profiles.Add(snapshot.Profile.Id, new ProfileRegions(snapshot, layout));
        }

        internal bool CanReachExact(Vector3 from,Vector3 to)
        {
            var data=profiles[MovementProfile.DefaultLand.Id];
            var snapshot=data.Snapshot;
            if(!snapshot.TryWorldToCell(from,out int x,out int z) ||
                !snapshot.TryWorldToCell(to,out int u,out int v)) return false;
            int region=data.Regions[z*snapshot.Width+x];
            return region>=0 && region==data.Regions[v*snapshot.Width+u] &&
                world.IsSegmentTraversable(snapshot.Profile.Id,to,to);
        }

        public bool TryResolve(UnitState unit, Vector3 clicked, out Vector3 destination)
        {
            destination = clicked;
            if (!world.TryResolveProfile(unit.CollisionRadius, MovementProfile.LandTerrain, 1, out var profile) ||
                !profiles.TryGetValue(profile.Id, out var data) || data.Snapshot.Revision != world.Revision ||
                !data.Snapshot.TryWorldToCell(clicked, out int gx, out int gz))
                return false;
            var snapshot = data.Snapshot;
            if (snapshot.IsWalkable(gx, gz) && world.IsSegmentTraversable(profile.Id, clicked, clicked))
                return true; // A valid but disconnected destination retains its explicit failure semantics.
            if (!snapshot.TryWorldToCell(unit.Position, out int sx, out int sz)) return true;
            int region = data.Regions[sz * snapshot.Width + sx];
            if (region < 0) return true; // The planner handles trapped origins.
            if (!data.HasClick || data.LastClick != clicked)
            {
                data.LastClick = clicked;
                data.HasClick = true;
                data.Resolved.Clear();
            }
            if (data.Resolved.TryGetValue(region, out destination)) return true;

            float best = float.PositiveInfinity;
            for (int cell = 0; cell < data.Regions.Length; cell++)
            {
                if (data.Regions[cell] != region) continue;
                world.TryGetCellCenter(cell % snapshot.Width, cell / snapshot.Width, out var center);
                float distance = Vector3.DistanceSquared(center, clicked);
                if (distance >= best) continue;
                best = distance;
                destination = center;
            }
            if (float.IsPositiveInfinity(best)) return false;
            data.Resolved.Add(region, destination);
            return true;
        }

        public bool CanTraverse(UnitState unit, Vector3 from, Vector3 to) =>
            world.TryResolveProfile(unit.CollisionRadius, MovementProfile.LandTerrain, 1, out var profile) &&
            world.IsSegmentTraversable(profile.Id, from, to);
    }
}
