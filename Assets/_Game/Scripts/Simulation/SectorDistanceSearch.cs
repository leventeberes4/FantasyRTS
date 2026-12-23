using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    // Reusable sector-local Dijkstra, forward for start connectors and reverse
    // for goal connectors and topology edge weights.
    internal sealed class SectorDistanceSearch
    {
        private readonly SectorLayout layout;
        private readonly uint[] distances;
        private readonly PathfindingHeap heap;

        public SectorDistanceSearch(SectorLayout layout)
        {
            this.layout = layout;
            distances = new uint[layout.LocalCapacity];
            heap = new PathfindingHeap(layout.LocalCapacity);
        }

        public static int SignedPriority(uint cost) => unchecked((int)(cost ^ 0x80000000u));

        public uint GetDistance(SectorBounds bounds, int cell) =>
            distances[LocalIndex(bounds, cell % layout.Width, cell / layout.Width)];

        public void Search(NavigationProfileSnapshot snapshot, SectorBounds bounds, int seed, bool reverse)
        {
            Reset();
            AddSeed(bounds, seed % layout.Width, seed / layout.Width, 0);
            Propagate(snapshot, bounds, reverse);
        }

        public void Search(NavigationProfileSnapshot snapshot, SectorBounds bounds, IReadOnlyList<IntegrationSeed> seeds)
        {
            foreach (var operation in SearchSlices(snapshot, bounds, seeds)) { }
        }

        internal IEnumerable<NavigationWorkKind> SearchSlices(NavigationProfileSnapshot snapshot,
            SectorBounds bounds, IReadOnlyList<IntegrationSeed> seeds)
        {
            while (heap.Count > 0)
            {
                yield return NavigationWorkKind.Sector;
                heap.ClearOne();
            }
            for (int i = 0; i < distances.Length; i++)
            {
                yield return NavigationWorkKind.Sector;
                distances[i] = NavigationProfileSnapshot.Unreachable;
            }
            for (int i = 0; i < seeds.Count; i++)
            {
                yield return NavigationWorkKind.Sector;
                var seed = seeds[i];
                if (snapshot.IsWalkable(seed.X, seed.Z))
                    AddSeed(bounds, seed.X, seed.Z, seed.Cost);
            }
            foreach (var operation in PropagateSlices(snapshot, bounds, true))
                yield return operation;
        }

        public void CopyDistancesTo(uint[] output) => Array.Copy(distances, output, distances.Length);

        private void Reset()
        {
            Array.Fill(distances, NavigationProfileSnapshot.Unreachable);
            heap.Clear();
        }

        private void AddSeed(SectorBounds bounds, int x, int z, uint cost)
        {
            int root = LocalIndex(bounds, x, z);
            if (cost >= distances[root]) return;
            distances[root] = cost;
            int priority = SignedPriority(cost);
            heap.InsertOrUpdate(root, priority, priority);
        }

        private void Propagate(NavigationProfileSnapshot snapshot, SectorBounds bounds, bool reverse)
        {
            foreach (var operation in PropagateSlices(snapshot, bounds, reverse)) { }
        }

        private IEnumerable<NavigationWorkKind> PropagateSlices(NavigationProfileSnapshot snapshot,
            SectorBounds bounds, bool reverse)
        {
            while (heap.Count > 0)
            {
                yield return NavigationWorkKind.Sector;
                heap.TryExtractMin(out var node);
                int x = bounds.MinX + node.Cell % layout.SectorWidth;
                int z = bounds.MinZ + node.Cell / layout.SectorWidth;
                for (int d = 0; d < 8; d++)
                {
                    yield return NavigationWorkKind.Sector;
                    var direction = (NavigationDirection)d;
                    NavigationDirections.TryOffset(direction, out int dx, out int dz);
                    int nx = reverse ? x - dx : x + dx;
                    int nz = reverse ? z - dz : z + dz;
                    if (!bounds.Contains(nx, nz)) continue;
                    if (!snapshot.TryGetTransitionCost(reverse ? nx : x, reverse ? nz : z, direction, out uint edge))
                        continue;
                    int next = LocalIndex(bounds, nx, nz);
                    ulong cost = (ulong)distances[node.Cell] + edge;
                    if (cost >= distances[next]) continue;
                    distances[next] = (uint)cost;
                    int priority = SignedPriority((uint)cost);
                    heap.InsertOrUpdate(next, priority, priority);
                }
            }
        }

        private int LocalIndex(SectorBounds bounds, int x, int z) =>
            (z - bounds.MinZ) * layout.SectorWidth + x - bounds.MinX;
    }
}
