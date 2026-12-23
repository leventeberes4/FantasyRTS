using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    internal enum NavigationWorkKind { Graph, Sector }

    public readonly struct NavigationWorkBudget
    {
        public readonly int Graph, Sector, Publications, Scratch;

        public NavigationWorkBudget(int graph, int sector, int publications, int scratch)
            : this(graph, sector, publications, scratch, false) { }

        internal NavigationWorkBudget(int graph, int sector, int publications, int scratch, bool allowZero)
        {
            int minimum = allowZero ? 0 : 1;
            if (graph < minimum || sector < minimum || publications < minimum || scratch < minimum)
                throw new ArgumentOutOfRangeException();
            Graph = graph;
            Sector = sector;
            Publications = publications;
            Scratch = scratch;
        }

        public static NavigationWorkBudget Default => new NavigationWorkBudget(32768, 16384, 64, 8);
    }

    internal interface INavigationExecutor
    {
        int RunSlice(NavigationWorkItem work, NavigationWorkKind kind, int maxOperations);
    }

    internal sealed class ReferenceNavigationExecutor : INavigationExecutor
    {
        public int RunSlice(NavigationWorkItem work, NavigationWorkKind kind, int maxOperations)
        {
            int used = 0;
            while (!work.Completed && work.Cursor.Current == kind && used < maxOperations)
            {
                used++;
                work.Completed = !work.Cursor.MoveNext();
            }
            return used;
        }
    }

    internal sealed class NavigationWorkItem
    {
        internal readonly NavigationCacheKey Key;
        internal readonly SectorTopology Topology;
        internal NavigationCacheHandle Handle;
        internal int Demand, Prefetch;
        internal IEnumerator<NavigationWorkKind> Cursor;
        internal bool Completed, Negative, TooLarge, CapacityWait;
        internal long PublishTick;
        internal SharedNavigationPolicy Policy;
        internal IntegrationField Integration;
        internal FlowField Flow;
        internal NavigationScratch Scratch;

        internal NavigationWorkItem(NavigationCacheKey key, SectorTopology topology)
        {
            Key = key;
            Topology = topology;
        }

        internal void Start()
        {
            Cursor = Build().GetEnumerator();
            Completed = !Cursor.MoveNext();
        }

        private IEnumerable<NavigationWorkKind> Build()
        {
            yield return NavigationWorkKind.Sector;
            var layout = Topology.Layout;
            var snapshot = Topology.Snapshot;
            if (Key.Kind == NavigationCacheKind.Policy)
            {
                var goals = Scratch.Goals;
                goals.Clear();
                for (int i = 0; i < Key.GoalCount; i++)
                {
                    yield return NavigationWorkKind.Sector;
                    goals.Add(Key.GetGoal(i));
                }
                foreach (var op in Scratch.PolicyBuilder.BuildSlices(snapshot, Key.SectorId, Key.GoalComponent, goals, Policy))
                    yield return op;
                yield break;
            }

            var seeds = Scratch.Seeds;
            var exits = Scratch.Exits;
            seeds.Clear();
            exits.Clear();
            for (int i = 0; i < Key.SeedCount; i++)
            {
                yield return NavigationWorkKind.Sector;
                var seed = Key.GetSeed(i);
                int x = seed.Cell % layout.Width, z = seed.Cell / layout.Width;
                seeds.Add(new IntegrationSeed(x, z, seed.Cost));
                if (seed.IsTerminal) continue;
                int dx = seed.TargetCell % layout.Width - x, dz = seed.TargetCell / layout.Width - z;
                for (int d = 0; d < 8; d += 2)
                {
                    var direction = (NavigationDirection)d;
                    NavigationDirections.TryOffset(direction, out int nx, out int nz);
                    if (nx != dx || nz != dz) continue;
                    if (!snapshot.TryGetTransitionCost(x, z, direction, out uint edge) || edge > seed.Cost)
                        throw new InvalidOperationException("Invalid cached gateway seed.");
                    exits.Add(new GatewayExit(x, z, direction, seed.Cost - edge));
                    break;
                }
            }
            for (int i = 0; i < Key.GoalCount; i++)
            {
                yield return NavigationWorkKind.Sector;
                int cell = Key.GetGoal(i);
                seeds.Add(new IntegrationSeed(cell % layout.Width, cell / layout.Width));
            }
            if (seeds.Count == 0)
            {
                Negative = true;
                yield break;
            }
            Integration = Scratch.Integration;
            foreach (var op in Scratch.IntegrationBuilder.BuildSlices(snapshot, Key.SectorId, seeds, Integration))
                yield return op;
            if (Key.Kind == NavigationCacheKind.DestinationIntegration) yield break;
            Flow = Scratch.Flow;
            foreach (var op in Scratch.FlowBuilder.BuildSlices(Integration, exits, Flow))
                yield return op;
        }

        internal void ClearScratch()
        {
            Cursor?.Dispose();
            Cursor = null;
            Policy = null;
            Integration = null;
            Flow = null;
            Completed = false;
            Negative = false;
            Scratch.InUse = false;
            Scratch = null;
        }
    }

    internal sealed class NavigationScratch
    {
        internal readonly SectorTopology Topology;
        internal readonly List<int> Goals;
        internal readonly List<IntegrationSeed> Seeds;
        internal readonly List<GatewayExit> Exits;
        internal readonly SharedNavigationPolicyBuilder PolicyBuilder;
        internal readonly IntegrationFieldBuilder IntegrationBuilder;
        internal readonly FlowFieldBuilder FlowBuilder;
        internal readonly IntegrationField Integration;
        internal readonly FlowField Flow;
        internal bool InUse;

        internal NavigationScratch(SectorTopology topology)
        {
            Topology = topology;
            var layout = topology.Layout;
            Goals = new List<int>(layout.LocalCapacity);
            Seeds = new List<IntegrationSeed>(layout.LocalCapacity);
            Exits = new List<GatewayExit>(layout.LocalCapacity);
            PolicyBuilder = new SharedNavigationPolicyBuilder(topology);
            IntegrationBuilder = new IntegrationFieldBuilder(layout);
            FlowBuilder = new FlowFieldBuilder(layout);
            Integration = new IntegrationField(layout);
            Flow = new FlowField(layout);
        }
    }

    /// <summary>Single-thread reference scheduler, with one active cache reservation per canonical request.</summary>
    internal sealed class NavigationWorkScheduler
    {
        private readonly NavigationFieldCache cache;
        private readonly INavigationExecutor executor = new ReferenceNavigationExecutor();
        private readonly Dictionary<NavigationCacheKey, NavigationWorkItem> byKey = new(4096);
        private readonly LinkedList<NavigationWorkItem> work = new();
        private readonly List<NavigationScratch> scratch = new();
        private int active;

        public int GraphOperations { get; private set; }
        public int SectorOperations { get; private set; }
        public int PublicationRecords { get; private set; }
        public int ActiveScratch => active;
        public int RequestCount => byKey.Count;
        public long ReservedScratchBytes
        {
            get
            {
                long bytes = 0;
                foreach (var slot in scratch)
                    bytes += 24L * Math.Max(1, slot.Topology.GatewayCount) +
                        128L * slot.Topology.Layout.LocalCapacity + 2048;
                return bytes;
            }
        }

        internal NavigationWorkScheduler(NavigationFieldCache cache) => this.cache = cache;

        internal NavigationWorkItem Subscribe(NavigationCacheKey key, SectorTopology topology, bool prefetch = false)
        {
            if (!byKey.TryGetValue(key, out var item))
            {
                item = new NavigationWorkItem(key, topology);
                byKey.Add(key, item);
                work.AddLast(item);
            }
            if (prefetch) item.Prefetch++;
            else
            {
                item.Demand++;
                if (item.Handle.IsValid) cache.MarkDemand(item.Handle);
            }
            return item;
        }

        internal void Release(NavigationWorkItem item, bool prefetch = false)
        {
            if (prefetch) item.Prefetch--;
            else item.Demand--;
            if (item.Demand != 0 || item.Prefetch != 0) return;
            byKey.Remove(item.Key);
            work.Remove(item);
            ReleaseReservation(item);
        }

        private void ReleaseReservation(NavigationWorkItem item)
        {
            if (item.Cursor != null)
            {
                cache.CancelBuild(item.Handle);
                item.ClearScratch();
                active--;
            }
            if (item.Handle.IsValid) cache.Release(item.Handle);
            item.Handle = default;
        }

        internal NavigationCacheState State(NavigationWorkItem item) =>
            item.Handle.IsValid ? cache.GetState(item.Handle) : NavigationCacheState.Waiting;

        internal bool IsCapacityWait(NavigationWorkItem item) =>
            item.TooLarge || (item.Handle.IsValid
                ? cache.GetState(item.Handle) == NavigationCacheState.Waiting : item.CapacityWait);

        internal void Commit(long tick, int publications)
        {
            GraphOperations = SectorOperations = PublicationRecords = 0;
            // Commit completed work in subscription order, before issuing new slices.
            foreach (var item in work)
            {
                if (item.Handle.IsValid && cache.GetState(item.Handle) == NavigationCacheState.Invalid)
                    ReleaseReservation(item);
                if (!item.Completed || item.PublishTick > tick || PublicationRecords >= publications)
                    continue;
                bool published = item.Negative ? cache.PublishNegative(item.Handle, tick) :
                    item.Policy != null ? cache.PublishPolicy(item.Handle, item.Policy, tick) :
                    cache.PublishField(item.Handle, item.Integration, item.Flow, tick);
                if (!published) ReleaseReservation(item);
                else
                {
                    item.ClearScratch();
                    active--;
                }
                PublicationRecords++;
            }
        }

        internal void Run(long tick, NavigationWorkBudget budget, int completionLimit)
        {
            PublicationRecords = 0;
            PublicationRecords += cache.AdmitWaiting(tick, budget.Publications);
            int completions = 0;
            bool demandCapacityWait = false;
            // Demand is served ahead of speculative work. Within each class FIFO is stable.
            for (int priority = 0; priority < 2; priority++)
            foreach (var item in work)
            {
                if ((item.Demand > 0) != (priority == 0) || item.TooLarge) continue;
                if (priority != 0 && demandCapacityWait) continue;
                if (!item.Handle.IsValid && PublicationRecords < budget.Publications)
                {
                    var request = item.Key.Kind == NavigationCacheKind.Policy
                        ? cache.RequestPolicy(item.Key, item.Topology, tick, out item.Handle, priority != 0, false)
                        : cache.RequestField(item.Key, item.Topology.Snapshot, item.Topology.Layout,
                            tick, out item.Handle, priority != 0, false);
                    item.TooLarge = request == NavigationCacheRequest.TooLarge;
                    item.CapacityWait = request == NavigationCacheRequest.CapacityWait ||
                        request == NavigationCacheRequest.Waiting;
                    PublicationRecords++;
                }
                if (priority == 0 && IsCapacityWait(item) && !demandCapacityWait)
                {
                    demandCapacityWait = true;
                    DropPrefetchReservations();
                }
                if (item.Cursor == null && State(item) == NavigationCacheState.Pending && priority == 0 &&
                    active >= budget.Scratch)
                    PreemptPrefetch();
                if (item.Cursor == null && active < budget.Scratch && State(item) == NavigationCacheState.Pending &&
                    cache.TryBeginBuild(item.Handle))
                {
                    item.Scratch = AcquireScratch(item.Topology, budget.Scratch);
                    if (item.Key.Kind == NavigationCacheKind.Policy)
                        item.Policy = cache.GetPolicyBuildOutput(item.Handle);
                    item.Start();
                    active++;
                    if (item.Completed) item.PublishTick = checked(tick + 1);
                }
                if (item.Cursor == null || item.Completed || completions >= completionLimit) continue;
                while (!item.Completed)
                {
                    var kind = item.Cursor.Current;
                    int remaining = kind == NavigationWorkKind.Graph
                        ? budget.Graph - GraphOperations : budget.Sector - SectorOperations;
                    if (remaining <= 0) break;
                    int used = executor.RunSlice(item, kind, remaining);
                    if (kind == NavigationWorkKind.Graph) GraphOperations += used;
                    else SectorOperations += used;
                }
                if (item.Completed)
                {
                    item.PublishTick = checked(tick + 1);
                    completions++;
                }
            }
        }

        private void DropPrefetchReservations()
        {
            foreach (var candidate in work)
                if (candidate.Demand == 0 && candidate.Handle.IsValid)
                    ReleaseReservation(candidate);
        }

        private void PreemptPrefetch()
        {
            for (var node = work.Last; node != null; node = node.Previous)
            {
                var candidate = node.Value;
                if (candidate.Cursor == null || candidate.Completed || candidate.Demand > 0) continue;
                ReleaseReservation(candidate);
                return;
            }
        }

        private NavigationScratch AcquireScratch(SectorTopology topology, int limit)
        {
            for (int i = 0; i < scratch.Count; i++)
                if (!scratch[i].InUse && ReferenceEquals(scratch[i].Topology, topology))
                {
                    scratch[i].InUse = true;
                    return scratch[i];
                }
            var result = new NavigationScratch(topology) { InUse = true };
            if (scratch.Count < limit) scratch.Add(result);
            else
                for (int i = 0; i < scratch.Count; i++)
                    if (!scratch[i].InUse)
                    {
                        scratch[i] = result;
                        break;
                    }
            return result;
        }
    }
}
