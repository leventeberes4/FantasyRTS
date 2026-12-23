using System;
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    public readonly struct NavigationAssignedSlot
    {
        public readonly int UnitId;
        public readonly Vector3 Destination;

        public NavigationAssignedSlot(int unitId, Vector3 destination)
        {
            UnitId = unitId;
            Destination = destination;
        }
    }

    public enum NavigationRequestState { None, Pending, Ready, Unreachable, CapacityWait, Trapped }

    public readonly struct NavigationOrderIdentity
    {
        public readonly ulong GroupId, Generation;
        public readonly long IssueTick;
        public readonly int PlayerId;

        internal NavigationOrderIdentity(ulong groupId, ulong generation, long issueTick, int playerId)
        {
            GroupId = groupId;
            Generation = generation;
            IssueTick = issueTick;
            PlayerId = playerId;
        }
    }

    /// <summary>Owns group subscriptions and shared regional requests for one immutable map revision.</summary>
    public sealed partial class NavigationPlanner : IDisposable
    {
        private sealed class Partition
        {
            public SectorTopology Topology;
            public NavigationWorkItem Policy;
            public int References;
            public readonly Dictionary<int, Region> Regions = new();
        }

        private sealed class Region
        {
            public Partition Partition;
            public int Sector, References, Demand;
            public NavigationWorkItem Field;
        }

        private sealed class Agent
        {
            public NavigationOrderIdentity Order;
            public Vector3 Destination;
            public int UnitId, GoalCell, OriginSector, Slot = -1;
            public Partition Partition;
            public Region Current, Prefetch, Crossing;
            public NavigationWorkItem Terminal;
            public LinkedListNode<Agent> WaitNode;
            public bool HasTarget, DirectChecked, Direct, TerminalChecked, InTerminal, GatewayReady, Trapped;
            public Vector3 Target;
            public int TargetSector, SourceSector;
            public long TerminalRequestedTick;
            public RegionalFallbackRequest Fallback;
        }

        private readonly UnitRegistry registry;
        private readonly NavigationWorld world;
        private readonly ulong mapId;
        private readonly Dictionary<int, SectorTopology> topologies = new();
        private readonly Dictionary<int, Agent> agents;
        private readonly Agent[] activeAgents;
        private readonly Stack<Agent> freeAgents;
        private readonly LinkedList<Agent> waitingAgents = new();
        private int activeAgentCount;
        private readonly Dictionary<NavigationCacheKey, Partition> sharedPartitions = new();
        private readonly LinkedList<Region> regions = new();
        private readonly NavigationFieldCache cache;
        private readonly NavigationWorkScheduler scheduler;
        private readonly List<IntegrationSeed> seeds;
        private readonly List<GatewayExit> exits;
        private readonly List<NavigationSeedDescriptor> descriptors;
        private ulong generation;
        private ulong groupId;
        private long lastTick = -1;
        private bool disposed;
        private Region deriving;
        private IEnumerator<NavigationWorkKind> seedCursor;
        private int seedOperations;

        public NavigationPlanner(UnitRegistry registry, NavigationWorld world, ulong mapId,
            IEnumerable<SectorTopology> topologies, NavigationFieldCache cache, int agentCapacity = 2048)
        {
            if (agentCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(agentCapacity));
            this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.cache = cache ?? throw new ArgumentNullException(nameof(cache));
            this.mapId = mapId;
            agents = new Dictionary<int, Agent>(agentCapacity);
            activeAgents = new Agent[agentCapacity];
            freeAgents = new Stack<Agent>(agentCapacity);
            for (int i = 0; i < agentCapacity; i++) freeAgents.Push(new Agent());
            int localCapacity = 0;
            foreach (var topology in topologies)
            {
                if (topology.Revision != world.Revision || topology.Layout.Width != world.Width ||
                    topology.Layout.Depth != world.Depth)
                    throw new ArgumentException("Topology must match the current world.", nameof(topologies));
                this.topologies.Add(topology.Profile.Id, topology);
                localCapacity = Math.Max(localCapacity, topology.Layout.LocalCapacity);
            }
            seeds = new List<IntegrationSeed>(localCapacity);
            exits = new List<GatewayExit>(localCapacity);
            descriptors = new List<NavigationSeedDescriptor>(localCapacity);
            scheduler = new NavigationWorkScheduler(cache);
            registry.RouteInvalidated += RemoveUnit;
        }

        public int ActiveRequests => scheduler.RequestCount;
        public int ActiveAgents => activeAgentCount;
        public int WaitingAgents => waitingAgents.Count;
        public int GraphOperations => scheduler.GraphOperations;
        public int SectorOperations => scheduler.SectorOperations + seedOperations;
        public int PublicationRecords { get; private set; }
        public int ActiveScratch => scheduler.ActiveScratch + (deriving == null ? 0 : 1) +
            (runningFallback == null ? 0 : 1);
        public long ReservedScratchBytes => scheduler.ReservedScratchBytes + 60L * seeds.Capacity +
            24L * fallbackCapacity;

        // Call after authoritative command validation and slot assignment. Exact world
        // destinations are retained even when several slots share one grid cell.
        public bool AcceptGroup(int ownerId, IReadOnlyList<NavigationAssignedSlot> slots, long tick)
        {
            if (disposed) throw new ObjectDisposedException(nameof(NavigationPlanner));
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            var ids = new HashSet<int>();
            foreach (var slot in slots)
            {
                if (!ids.Add(slot.UnitId) || !registry.TryGet(slot.UnitId, out var unit) || unit.OwnerId != ownerId)
                    return false;
            }
            ulong acceptedGroup = checked(++groupId);
            var partitions = new SortedDictionary<(int profile, int sector, int component),
                List<Agent>>();
            foreach (var slot in slots)
            {
                RemoveUnit(slot.UnitId);
                registry.TryGet(slot.UnitId, out var unit);
                var agent = freeAgents.Count > 0 ? freeAgents.Pop() : new Agent();
                agent.UnitId = slot.UnitId;
                agent.Order = new NavigationOrderIdentity(acceptedGroup, checked(++generation), tick, ownerId);
                agent.Destination = slot.Destination;
                agents.Add(slot.UnitId, agent);
                if (!world.TryResolveProfile(unit.CollisionRadius, MovementProfile.LandTerrain, 1, out var profile) ||
                    !topologies.TryGetValue(profile.Id, out var topology) || topology.Revision != world.Revision ||
                    !topology.Snapshot.TryWorldToCell(slot.Destination, out int gx, out int gz) ||
                    !topology.Snapshot.IsWalkable(gx, gz) ||
                    !world.IsSegmentTraversable(profile.Id, slot.Destination, slot.Destination))
                    continue;
                if (!topology.Snapshot.TryWorldToCell(unit.Position, out int sx, out int sz) ||
                    !world.IsSegmentTraversable(profile.Id, unit.Position, unit.Position) ||
                    !topology.Snapshot.IsWalkable(sx, sz))
                {
                    agent.Trapped = true;
                    continue;
                }
                topology.Layout.TryGetSectorId(sx, sz, out int origin);
                topology.Layout.TryGetSectorId(gx, gz, out int goal);
                agent.OriginSector = origin;
                agent.GoalCell = gz * topology.Layout.Width + gx;
                var key = (profile.Id, goal, topology.GetComponent(gx, gz));
                if (!partitions.TryGetValue(key, out var members))
                    partitions.Add(key, members = new List<Agent>());
                members.Add(agent);
            }
            foreach (var entry in partitions)
            {
                var topology = topologies[entry.Key.profile];
                var cells = new SortedSet<int>();
                foreach (var member in entry.Value) cells.Add(member.GoalCell);
                var goals = new int[cells.Count];
                cells.CopyTo(goals);
                var key = NavigationCacheKey.ForPolicy(mapId, topology.Revision, topology.Profile.Id,
                    topology.Revision, entry.Key.sector, entry.Key.component, goals);
                if (!sharedPartitions.TryGetValue(key, out var partition))
                {
                    partition = new Partition { Topology = topology, Policy = scheduler.Subscribe(key, topology) };
                    sharedPartitions.Add(key, partition);
                }
                partition.References += entry.Value.Count;
                foreach (var member in entry.Value)
                {
                    member.Partition = partition;
                    if (activeAgentCount < activeAgents.Length && waitingAgents.Count == 0)
                        ActivateAgent(member);
                    else
                        member.WaitNode = waitingAgents.AddLast(member);
                }
            }
            return true;
        }

        private void ActivateAgent(Agent agent)
        {
            agent.Slot = activeAgentCount++;
            activeAgents[agent.Slot] = agent;
            agent.Current = SubscribeRegion(agent.Partition, agent.OriginSector, false);
        }

        private Region SubscribeRegion(Partition partition, int sector, bool prefetch)
        {
            if (!partition.Regions.TryGetValue(sector, out var region))
            {
                region = new Region { Partition = partition, Sector = sector };
                partition.Regions.Add(sector, region);
                regions.AddLast(region);
            }
            region.References++;
            if (!prefetch && region.Demand++ == 0 && region.Field != null)
            {
                scheduler.Subscribe(region.Field.Key, partition.Topology);
                scheduler.Release(region.Field, true);
            }
            return region;
        }

        private void ReleaseRegion(Region region, bool prefetch)
        {
            if (region == null) return;
            if (!prefetch) region.Demand--;
            if (--region.References == 0)
            {
                if (deriving == region) CancelDerivation();
                if (region.Field != null) scheduler.Release(region.Field, prefetch);
                region.Partition.Regions.Remove(region.Sector);
                regions.Remove(region);
            }
            else if (!prefetch && region.Demand == 0 && region.Field != null)
            {
                scheduler.Subscribe(region.Field.Key, region.Partition.Topology, true);
                scheduler.Release(region.Field);
            }
        }

        public void RemoveUnit(int unitId)
        {
            if (!agents.TryGetValue(unitId, out var agent)) return;
            agents.Remove(unitId);
            if (agent.WaitNode != null)
            {
                waitingAgents.Remove(agent.WaitNode);
                agent.WaitNode = null;
            }
            if (agent.Slot >= 0)
            {
                int last = --activeAgentCount;
                if (agent.Slot != last)
                {
                    activeAgents[agent.Slot] = activeAgents[last];
                    activeAgents[agent.Slot].Slot = agent.Slot;
                }
                activeAgents[last] = null;
                agent.Slot = -1;
            }
            ReleaseRegion(agent.Current, false);
            ReleaseRegion(agent.Prefetch, true);
            ReleaseRegion(agent.Crossing, false);
            if (agent.Terminal != null) scheduler.Release(agent.Terminal);
            CancelFallback(agent);
            if (agent.Partition != null && --agent.Partition.References == 0)
            {
                sharedPartitions.Remove(agent.Partition.Policy.Key);
                scheduler.Release(agent.Partition.Policy);
            }
            agent.Partition = null;
            agent.Current = agent.Prefetch = agent.Crossing = null;
            agent.Terminal = null;
            agent.HasTarget = agent.DirectChecked = agent.Direct = agent.TerminalChecked =
                agent.InTerminal = agent.GatewayReady = agent.Trapped = false;
            if (freeAgents.Count < activeAgents.Length) freeAgents.Push(agent);
        }

        public void InvalidateUnit(int unitId) => RemoveUnit(unitId);

        public bool RequestRegion(int unitId, int sectorId, bool prefetch = false)
        {
            if (!agents.TryGetValue(unitId, out var agent) || agent.Partition == null || agent.Slot < 0 ||
                (uint)sectorId >= (uint)agent.Partition.Topology.SectorCount) return false;
            Region old = prefetch ? agent.Prefetch : agent.Current;
            if (old != null && old.Sector == sectorId) return true;
            var region = SubscribeRegion(agent.Partition, sectorId, prefetch);
            ReleaseRegion(old, prefetch);
            if (prefetch) agent.Prefetch = region;
            else
            {
                agent.Current = region;
                if (agent.Prefetch == region)
                {
                    ReleaseRegion(agent.Prefetch, true);
                    agent.Prefetch = null;
                }
            }
            return true;
        }

        public bool RequestTerminal(int unitId)
        {
            if (!agents.TryGetValue(unitId, out var agent) || agent.Partition == null || agent.Slot < 0) return false;
            if (agent.Terminal != null) return true;
            var topology = agent.Partition.Topology;
            var policy = agent.Partition.Policy.Key;
            var key = NavigationCacheKey.ForSectorField(mapId, topology.Revision, topology.Profile.Id,
                topology.Revision, policy.SectorId, new[] { new NavigationSeedDescriptor(agent.GoalCell, 0) });
            agent.Terminal = scheduler.Subscribe(key, topology);
            return true;
        }

        public void Advance(long tick, NavigationWorkBudget budget, int fallbackBudget = 2048)
        {
            if (disposed) throw new ObjectDisposedException(nameof(NavigationPlanner));
            if (tick <= lastTick) throw new ArgumentOutOfRangeException(nameof(tick));
            lastTick = tick;
            // Until dynamic topology publication is implemented, a changed world invalidates
            // every subscription to its retired immutable revision.
            foreach (var topology in topologies.Values)
                if (topology.Revision != world.Revision)
                {
                    ClearAgents();
                    cache.InvalidateWhere(key => key.MapId == mapId && key.NavigationRevision != world.Revision);
                    break;
                }
            scheduler.Commit(tick, budget.Publications);
            seedOperations = 0;
            PublicationRecords = scheduler.PublicationRecords;
            PublicationRecords += CommitFallback(tick, budget.Publications - PublicationRecords);
            while (waitingAgents.Count > 0 && activeAgentCount < activeAgents.Length &&
                PublicationRecords < budget.Publications)
            {
                var agent = waitingAgents.First.Value;
                waitingAgents.RemoveFirst();
                agent.WaitNode = null;
                ActivateAgent(agent);
                PublicationRecords++;
            }
            // Reserve a deterministic part of the sector budget for source-sector seed
            // derivation. One shared cursor survives across ticks and cancellation.
            int seedBudget = Math.Max(1, budget.Sector / 4);
            while (seedOperations < seedBudget && PublicationRecords < budget.Publications)
            {
                if (deriving != null && scheduler.State(deriving.Partition.Policy) != NavigationCacheState.Ready)
                    CancelDerivation();
                if (deriving == null)
                {
                    if (scheduler.ActiveScratch + (runningFallback == null ? 0 : 1) >= budget.Scratch) break;
                    deriving = NextRegion();
                    if (deriving == null) break;
                    var policy = cache.GetReadyPolicy(deriving.Partition.Policy.Handle);
                    seedCursor = policy.GetSectorSeedSlices(deriving.Sector, seeds, exits).GetEnumerator();
                    if (!seedCursor.MoveNext())
                    {
                        FinishRegion();
                        continue;
                    }
                }
                seedOperations++;
                if (!seedCursor.MoveNext()) FinishRegion();
            }
            bool reserveFallback = runningFallback != null || (fallbackQueue.Count > 0 &&
                scheduler.ActiveScratch + (deriving == null ? 0 : 1) < budget.Scratch);
            scheduler.Run(tick, new NavigationWorkBudget(budget.Graph, budget.Sector - seedOperations,
                budget.Publications - PublicationRecords, budget.Scratch - (deriving == null ? 0 : 1) -
                (reserveFallback ? 1 : 0), true),
                Math.Max(0, budget.Publications - (reserveFallback ? 1 : 0)));
            PublicationRecords += scheduler.PublicationRecords;
            AdvanceFallback(tick, fallbackBudget, reserveFallback);
        }

        private Region NextRegion()
        {
            for (int priority = 0; priority < 2; priority++)
            foreach (var region in regions)
                if (region.Field == null && (region.Demand > 0) == (priority == 0) &&
                    scheduler.State(region.Partition.Policy) == NavigationCacheState.Ready)
                    return region;
            return null;
        }

        private void FinishRegion()
        {
            var region = deriving;
            var topology = region.Partition.Topology;
            descriptors.Clear();
            int exitIndex = 0;
            foreach (var seed in seeds)
            {
                int cell = seed.Z * topology.Layout.Width + seed.X;
                if (seed.Cost == 0) descriptors.Add(new NavigationSeedDescriptor(cell, 0));
                else
                {
                    var exit = exits[exitIndex++];
                    NavigationDirections.TryOffset(exit.Direction, out int dx, out int dz);
                    int target = (seed.Z + dz) * topology.Layout.Width + seed.X + dx;
                    descriptors.Add(new NavigationSeedDescriptor(cell, seed.Cost, target, topology.Revision));
                }
            }
            var key = NavigationCacheKey.ForSectorField(mapId, topology.Revision, topology.Profile.Id,
                topology.Revision, region.Sector, descriptors);
            region.Field = scheduler.Subscribe(key, topology, region.Demand == 0);
            PublicationRecords++;
            CancelDerivation();
        }

        private void CancelDerivation()
        {
            seedCursor?.Dispose();
            seedCursor = null;
            deriving = null;
        }

        public bool TryGetAssignment(int unitId, out Vector3 destination, out ulong orderGeneration)
        {
            if (agents.TryGetValue(unitId, out var agent))
            {
                destination = agent.Destination;
                orderGeneration = agent.Order.Generation;
                return true;
            }
            destination = default;
            orderGeneration = 0;
            return false;
        }

        public bool TryGetOrderIdentity(int unitId, out NavigationOrderIdentity order)
        {
            if (agents.TryGetValue(unitId, out var agent))
            {
                order = agent.Order;
                return true;
            }
            order = default;
            return false;
        }

        public NavigationRequestState TryReadField(int unitId, int x, int z, out uint cost,
            out FlowDirection direction, bool terminal = false, bool prefetch = false)
        {
            cost = IntegrationField.Unreachable;
            direction = FlowDirection.Unreachable;
            if (!agents.TryGetValue(unitId, out var agent)) return NavigationRequestState.None;
            if (agent.Trapped) return NavigationRequestState.Trapped;
            if (agent.Partition == null || agent.Partition.Topology.Revision != world.Revision ||
                scheduler.State(agent.Partition.Policy) == NavigationCacheState.Negative)
                return NavigationRequestState.Unreachable;
            if (agent.Slot < 0) return NavigationRequestState.CapacityWait;
            if (!terminal && scheduler.IsCapacityWait(agent.Partition.Policy)) return NavigationRequestState.CapacityWait;
            var field = terminal ? agent.Terminal : (prefetch ? agent.Prefetch : agent.Current)?.Field;
            if (field == null) return NavigationRequestState.Pending;
            if (scheduler.IsCapacityWait(field)) return NavigationRequestState.CapacityWait;
            var state = scheduler.State(field);
            if (state == NavigationCacheState.Negative) return NavigationRequestState.Unreachable;
            if (state != NavigationCacheState.Ready) return NavigationRequestState.Pending;
            return cache.TryReadField(field.Handle, x, z, out cost, out direction) &&
                cost != IntegrationField.Unreachable ? NavigationRequestState.Ready : NavigationRequestState.Unreachable;
        }

        private void ClearAgents()
        {
            while (agents.Count > 0)
            {
                using var enumerator = agents.Keys.GetEnumerator();
                enumerator.MoveNext();
                RemoveUnit(enumerator.Current);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            registry.RouteInvalidated -= RemoveUnit;
            ClearAgents();
            disposed = true;
        }
    }
}
