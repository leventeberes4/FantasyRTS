using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    // Sector-constrained A* using the same weighted transition masks as the policy.
    // Each cursor advance performs a reset, heap extraction, edge inspection or reconstruction step.
    internal sealed class RegionalFallbackSearch
    {
        private readonly uint[] costs;
        private readonly int[] parents;
        private readonly PathfindingHeap heap;

        internal RegionalFallbackSearch(int capacity)
        {
            costs = new uint[capacity];
            parents = new int[capacity];
            heap = new PathfindingHeap(capacity);
        }

        internal IEnumerable<int> Search(SectorTopology topology, int sector, int start, int goal,
            List<int> reversedPath)
        {
            var layout = topology.Layout;
            var snapshot = topology.Snapshot;
            int width = layout.Width;
            reversedPath.Clear();
            while (heap.Count > 0)
            {
                yield return 0;
                heap.ClearOne();
            }
            for (int i = 0; i < layout.LocalCapacity; i++)
            {
                yield return 0;
                costs[i] = IntegrationField.Unreachable;
                parents[i] = -1;
            }
            if (!layout.TryGetLocalCell(start % width, start / width, out int sourceSector, out int first) ||
                !layout.TryGetLocalCell(goal % width, goal / width, out int goalSector, out int last) ||
                sourceSector != sector || goalSector != sector) yield break;
            costs[first] = 0;
            parents[first] = first;
            heap.InsertOrUpdate(first, SectorDistanceSearch.SignedPriority(Estimate(start % width, start / width)), 0);
            while (heap.Count > 0)
            {
                yield return 0;
                heap.TryExtractMin(out var current);
                if (current.Cell == last)
                {
                    for (int cell = last; cell != first; cell = parents[cell])
                    {
                        yield return 0;
                        layout.TryGetWorldCell(sector, cell, out int px, out int pz);
                        reversedPath.Add(pz * width + px);
                    }
                    yield break;
                }
                layout.TryGetWorldCell(sector, current.Cell, out int x, out int z);
                for (int d = 0; d < 8; d++)
                {
                    yield return 0;
                    var direction = (NavigationDirection)d;
                    if (!snapshot.TryGetTransitionCost(x, z, direction, out uint edge)) continue;
                    NavigationDirections.TryOffset(direction, out int dx, out int dz);
                    int nx = x + dx, nz = z + dz;
                    if (!layout.TryGetLocalCell(nx, nz, out int nextSector, out int next) || nextSector != sector)
                        continue;
                    ulong cost = (ulong)costs[current.Cell] + edge;
                    if (cost >= costs[next]) continue;
                    costs[next] = (uint)cost;
                    parents[next] = current.Cell;
                    uint score = (uint)Math.Min((ulong)uint.MaxValue - 1, cost + Estimate(nx, nz));
                    heap.InsertOrUpdate(next, SectorDistanceSearch.SignedPriority(score),
                        SectorDistanceSearch.SignedPriority((uint)cost));
                }
            }

            uint Estimate(int x, int z)
            {
                int dx = Math.Abs(goal % width - x), dz = Math.Abs(goal / width - z);
                return (uint)(10L * Math.Max(dx, dz) + 4L * Math.Min(dx, dz));
            }
        }
    }

    public sealed partial class NavigationPlanner
    {
        private sealed class RegionalFallbackRequest
        {
            public Agent Agent;
            public ulong Generation;
            public int Sector, Start;
            public readonly List<int> Path = new();
            public LinkedListNode<RegionalFallbackRequest> Node;
            public IEnumerator<int> Cursor;
            public long PublishTick;
            public bool Completed, Ready;
            public int Next;
        }

        private readonly LinkedList<RegionalFallbackRequest> fallbackQueue = new();
        private RegionalFallbackRequest runningFallback;
        private RegionalFallbackSearch fallbackSearch;
        private int fallbackCapacity;
        public int FallbackOperations { get; private set; }
        public long FallbackCompleted { get; private set; }

        private NavigationStep FollowFallback(Agent agent, Vector3 position, int x, int z, int sector)
        {
            if (agent.Fallback == null)
            {
                var request = new RegionalFallbackRequest
                {
                    Agent = agent, Generation = agent.Order.Generation, Sector = sector,
                    Start = z * agent.Partition.Topology.Layout.Width + x
                };
                agent.Fallback = request;
                request.Node = fallbackQueue.AddLast(request);
            }
            var fallback = agent.Fallback;
            if (!fallback.Ready) return default;
            if (fallback.Next < 0)
                return new NavigationStep(NavigationStepState.Unreachable);
            int next = fallback.Path[fallback.Next];
            var topology = agent.Partition.Topology;
            int nx = next % topology.Layout.Width, nz = next / topology.Layout.Width;
            world.TryGetCellCenter(nx, nz, out var center);
            if (At(position, center))
            {
                fallback.Next--;
                return default;
            }
            if (!world.IsSegmentTraversable(topology.Profile.Id, position, center))
            {
                world.TryGetCellCenter(x, z, out var rejoin);
                return At(position, rejoin) ? default : CommitTarget(agent, position, rejoin, sector, sector);
            }
            return CommitTarget(agent, position, center, sector, sector);
        }

        private void CancelFallback(Agent agent)
        {
            var request = agent.Fallback;
            if (request == null) return;
            if (request.Node != null) fallbackQueue.Remove(request.Node);
            request.Cursor?.Dispose();
            if (runningFallback == request) runningFallback = null;
            agent.Fallback = null;
        }

        private int CommitFallback(long tick, int publications)
        {
            if (publications > 0 && runningFallback != null && runningFallback.Completed &&
                runningFallback.PublishTick <= tick)
            {
                var request = runningFallback;
                runningFallback = null;
                if (request.Agent.Fallback == request && request.Agent.Order.Generation == request.Generation &&
                    request.Agent.Partition.Topology.Revision == world.Revision)
                {
                    request.Ready = true;
                    request.Next = request.Path.Count - 1;
                    FallbackCompleted++;
                }
                return 1;
            }
            return 0;
        }

        private void AdvanceFallback(long tick, int budget, bool scratchAvailable)
        {
            FallbackOperations = 0;
            if (!scratchAvailable || budget <= 0) return;
            if (runningFallback == null && fallbackQueue.First != null)
            {
                runningFallback = fallbackQueue.First.Value;
                fallbackQueue.RemoveFirst();
                runningFallback.Node = null;
                var topology = runningFallback.Agent.Partition.Topology;
                runningFallback.Path.Capacity = topology.Layout.LocalCapacity;
                if (fallbackSearch == null || fallbackCapacity < topology.Layout.LocalCapacity)
                {
                    fallbackCapacity = topology.Layout.LocalCapacity;
                    fallbackSearch = new RegionalFallbackSearch(fallbackCapacity);
                }
                runningFallback.Cursor = fallbackSearch.Search(topology, runningFallback.Sector,
                    runningFallback.Start, runningFallback.Agent.GoalCell, runningFallback.Path).GetEnumerator();
                runningFallback.Completed = !runningFallback.Cursor.MoveNext();
            }
            if (runningFallback == null || runningFallback.Completed) return;
            while (FallbackOperations < budget)
            {
                FallbackOperations++;
                if (runningFallback.Cursor.MoveNext()) continue;
                runningFallback.Cursor.Dispose();
                runningFallback.Cursor = null;
                runningFallback.Completed = true;
                runningFallback.PublishTick = checked(tick + 1);
                break;
            }
        }
    }
}
