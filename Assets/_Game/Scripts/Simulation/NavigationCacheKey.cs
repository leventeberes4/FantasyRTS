using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    public enum NavigationCacheKind : byte { Policy, DestinationIntegration, SectorField }

    public readonly struct NavigationSeedDescriptor : IEquatable<NavigationSeedDescriptor>, IComparable<NavigationSeedDescriptor>
    {
        public readonly int Cell, TargetCell;
        public readonly uint Cost;
        public readonly ulong BoundaryRevision;
        public bool IsTerminal => TargetCell < 0;

        public NavigationSeedDescriptor(int cell, uint cost, int targetCell = -1, ulong boundaryRevision = 0)
        {
            if (cell < 0 || targetCell < -1 || cost == IntegrationField.Unreachable ||
                (targetCell == -1 && (cost != 0 || boundaryRevision != 0)) ||
                (targetCell >= 0 && (targetCell == cell || cost == 0)))
                throw new ArgumentException("Invalid finite navigation seed.");
            Cell = cell;
            Cost = cost;
            TargetCell = targetCell;
            BoundaryRevision = boundaryRevision;
        }

        public int CompareTo(NavigationSeedDescriptor other)
        {
            int order = Cell.CompareTo(other.Cell);
            if (order != 0) return order;
            order = Cost.CompareTo(other.Cost);
            if (order != 0) return order;
            order = TargetCell.CompareTo(other.TargetCell);
            return order != 0 ? order : BoundaryRevision.CompareTo(other.BoundaryRevision);
        }

        public bool Equals(NavigationSeedDescriptor other) => CompareTo(other) == 0;
        public override bool Equals(object obj) => obj is NavigationSeedDescriptor other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Cell, Cost, TargetCell, BoundaryRevision);
    }

    /// <summary>Immutable keys compare all canonical inputs, irrespective of hash collisions.</summary>
    public sealed class NavigationCacheKey : IEquatable<NavigationCacheKey>, IComparable<NavigationCacheKey>
    {
        private readonly int[] goals;
        private readonly NavigationSeedDescriptor[] seeds;
        private readonly int hash;

        public NavigationCacheKind Kind { get; }
        public ulong MapId { get; }
        public ulong NavigationRevision { get; }
        public int ProfileId { get; }
        public ulong ProfileRevision { get; }
        public int SectorId { get; }
        public int GoalComponent { get; }
        public int GoalCount => goals.Length;
        public int SeedCount => seeds.Length;
        // Includes key object, array headers and conservative alignment allowance.
        internal long ReservedBytes => 128L + 4L * goals.Length + 32L * seeds.Length;

        private NavigationCacheKey(NavigationCacheKind kind, ulong mapId, ulong revision, int profileId,
            ulong profileRevision, int sector, int component, int[] goals, NavigationSeedDescriptor[] seeds)
        {
            if (profileId < 0 || sector < 0) throw new ArgumentOutOfRangeException();
            Kind = kind;
            MapId = mapId;
            NavigationRevision = revision;
            ProfileId = profileId;
            ProfileRevision = profileRevision;
            SectorId = sector;
            GoalComponent = component;
            this.goals = goals;
            this.seeds = seeds;
            var h = new HashCode();
            h.Add(kind); h.Add(mapId); h.Add(revision); h.Add(profileId); h.Add(profileRevision);
            h.Add(sector); h.Add(component);
            foreach (int goal in goals) h.Add(goal);
            foreach (var seed in seeds) h.Add(seed);
            hash = h.ToHashCode();
        }

        public static NavigationCacheKey ForPolicy(ulong mapId, ulong graphEpoch, int profileId,
            ulong profileRevision, int sector, int component, IReadOnlyList<int> cells)
        {
            if (component < 0) throw new ArgumentOutOfRangeException(nameof(component));
            return new NavigationCacheKey(NavigationCacheKind.Policy, mapId, graphEpoch, profileId, profileRevision,
                sector, component, CanonicalGoals(cells), Array.Empty<NavigationSeedDescriptor>());
        }

        public static NavigationCacheKey ForDestinationIntegration(ulong mapId, ulong localRevision, int profileId,
            ulong profileRevision, int sector, IReadOnlyList<int> cells) =>
            new NavigationCacheKey(NavigationCacheKind.DestinationIntegration, mapId, localRevision, profileId,
                profileRevision, sector, -1, CanonicalGoals(cells), Array.Empty<NavigationSeedDescriptor>());

        public static NavigationCacheKey ForSectorField(ulong mapId, ulong localRevision, int profileId,
            ulong profileRevision, int sector, IReadOnlyList<NavigationSeedDescriptor> descriptors)
        {
            if (descriptors == null) throw new ArgumentNullException(nameof(descriptors));
            var sorted = new NavigationSeedDescriptor[descriptors.Count];
            for (int i = 0; i < sorted.Length; i++)
            {
                var seed = descriptors[i];
                // Also validates a default-initialized descriptor.
                sorted[i] = new NavigationSeedDescriptor(seed.Cell, seed.Cost, seed.TargetCell, seed.BoundaryRevision);
            }
            Array.Sort(sorted);
            int count = 0;
            for (int i = 0; i < sorted.Length; i++)
            {
                var seed = sorted[i];
                if (count > 0 && sorted[count - 1].Cell == seed.Cell)
                {
                    var first = sorted[count - 1];
                    if (first.Cost == seed.Cost && first.TargetCell == seed.TargetCell &&
                        first.BoundaryRevision != seed.BoundaryRevision)
                        throw new ArgumentException("Conflicting revisions for one gateway seed.", nameof(descriptors));
                    continue;
                }
                sorted[count++] = seed;
            }
            Array.Resize(ref sorted, count);
            return new NavigationCacheKey(NavigationCacheKind.SectorField, mapId, localRevision, profileId,
                profileRevision, sector, -1, Array.Empty<int>(), sorted);
        }

        private static int[] CanonicalGoals(IReadOnlyList<int> cells)
        {
            if (cells == null) throw new ArgumentNullException(nameof(cells));
            if (cells.Count == 0) throw new ArgumentException("At least one destination is required.", nameof(cells));
            var sorted = new int[cells.Count];
            for (int i = 0; i < sorted.Length; i++)
            {
                if (cells[i] < 0) throw new ArgumentOutOfRangeException(nameof(cells));
                sorted[i] = cells[i];
            }
            Array.Sort(sorted);
            int count = 0;
            foreach (int cell in sorted)
                if (count == 0 || sorted[count - 1] != cell) sorted[count++] = cell;
            Array.Resize(ref sorted, count);
            return sorted;
        }

        public int GetGoal(int index) => goals[index];
        public NavigationSeedDescriptor GetSeed(int index) => seeds[index];
        public bool Equals(NavigationCacheKey other) => other != null && CompareTo(other) == 0;
        public override bool Equals(object obj) => Equals(obj as NavigationCacheKey);
        public override int GetHashCode() => hash;

        public int CompareTo(NavigationCacheKey other)
        {
            if (other == null) return 1;
            int c = Kind.CompareTo(other.Kind);
            if (c != 0) return c;
            c = MapId.CompareTo(other.MapId); if (c != 0) return c;
            c = NavigationRevision.CompareTo(other.NavigationRevision); if (c != 0) return c;
            c = ProfileId.CompareTo(other.ProfileId); if (c != 0) return c;
            c = ProfileRevision.CompareTo(other.ProfileRevision); if (c != 0) return c;
            c = SectorId.CompareTo(other.SectorId); if (c != 0) return c;
            c = GoalComponent.CompareTo(other.GoalComponent); if (c != 0) return c;
            c = goals.Length.CompareTo(other.goals.Length); if (c != 0) return c;
            for (int i = 0; i < goals.Length; i++)
            {
                c = goals[i].CompareTo(other.goals[i]);
                if (c != 0) return c;
            }
            c = seeds.Length.CompareTo(other.seeds.Length); if (c != 0) return c;
            for (int i = 0; i < seeds.Length; i++)
            {
                c = seeds[i].CompareTo(other.seeds[i]);
                if (c != 0) return c;
            }
            return 0;
        }
    }
}
