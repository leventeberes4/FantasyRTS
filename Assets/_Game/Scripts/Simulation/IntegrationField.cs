using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    /// <summary>A destination cell and its initial cost-to-go, including any downstream portal cost.</summary>
    public readonly struct IntegrationSeed
    {
        public readonly int X, Z;
        public readonly uint Cost;

        public IntegrationSeed(int x, int z, uint cost = 0)
        {
            X = x;
            Z = z;
            Cost = cost;
        }
    }

    /// <summary>Caller-owned reusable output for one sector and profile snapshot.</summary>
    public sealed class IntegrationField
    {
        public const uint Unreachable = NavigationProfileSnapshot.Unreachable;
        private readonly uint[] costs;
        private readonly uint[] seedCosts;

        public SectorLayout Layout { get; }
        public NavigationProfileSnapshot Snapshot { get; private set; }
        public SectorBounds Bounds { get; private set; }
        public bool IsBuilt => Snapshot != null;
        public ulong Generation { get; private set; }

        public IntegrationField(SectorLayout layout)
        {
            Layout = layout ?? throw new ArgumentNullException(nameof(layout));
            costs = new uint[layout.LocalCapacity];
            seedCosts = new uint[layout.LocalCapacity];
            Array.Fill(costs, Unreachable);
            Array.Fill(seedCosts, Unreachable);
        }

        public bool Matches(NavigationProfileSnapshot snapshot, int sectorId) =>
            IsBuilt && ReferenceEquals(Snapshot, snapshot) && Bounds.Id == sectorId;

        public uint GetCost(int x, int z) =>
            IsBuilt && Bounds.Contains(x, z)
                ? costs[(z - Bounds.MinZ) * Layout.SectorWidth + x - Bounds.MinX]
                : Unreachable;

        public uint GetLocalCost(int localCell) =>
            IsBuilt && Layout.TryGetWorldCell(Bounds.Id, localCell, out _, out _) ? costs[localCell] : Unreachable;

        public uint GetSeedCost(int x, int z) =>
            IsBuilt && Bounds.Contains(x, z)
                ? seedCosts[(z - Bounds.MinZ) * Layout.SectorWidth + x - Bounds.MinX]
                : Unreachable;

        internal void Publish(NavigationProfileSnapshot snapshot, SectorBounds bounds, SectorDistanceSearch search,
            IReadOnlyList<IntegrationSeed> seeds)
        {
            ulong nextGeneration = checked(Generation + 1);
            Array.Fill(seedCosts, Unreachable);
            for (int i = 0; i < seeds.Count; i++)
            {
                var seed = seeds[i];
                if (!snapshot.IsWalkable(seed.X, seed.Z)) continue;
                int local = (seed.Z - bounds.MinZ) * Layout.SectorWidth + seed.X - bounds.MinX;
                seedCosts[local] = Math.Min(seedCosts[local], seed.Cost);
            }
            search.CopyDistancesTo(costs);
            Bounds = bounds;
            Snapshot = snapshot;
            Generation = nextGeneration;
        }
    }
}
