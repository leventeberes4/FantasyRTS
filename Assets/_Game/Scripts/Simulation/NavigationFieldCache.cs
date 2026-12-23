using System;
using System.Collections.Generic;

namespace FantasyRTS.Simulation
{
    public enum NavigationCacheState : byte { Invalid, Waiting, Pending, Ready, Negative }
    public enum NavigationCacheRequest : byte { Pending, Ready, Negative, Waiting, CapacityWait, TooLarge }

    public readonly struct NavigationCacheHandle
    {
        internal readonly NavigationFieldCache Owner;
        internal readonly int Slot;
        internal readonly ulong Generation;
        internal readonly bool Policy;

        internal NavigationCacheHandle(NavigationFieldCache owner, int slot, ulong generation, bool policy)
        {
            Owner = owner;
            Slot = slot;
            Generation = generation;
            Policy = policy;
        }

        public bool IsValid => Owner != null;
    }

    public readonly struct NavigationCacheDiagnostics
    {
        public readonly long BudgetBytes, BytesUsed, PeakBytes, RetiredBytes, PeakRetiredBytes, ScratchBytes;
        public readonly long Hits, Misses, DeduplicatedSubscriptions, Builds, Invalidations, Evictions, NegativeHits, CapacityWaits;
        public readonly int ActivePins, Waiting, ReservedEntries;

        internal NavigationCacheDiagnostics(long budget, long used, long peak, long retired, long peakRetired,
            long hits, long misses, long deduplicated, long builds, long invalidations, long evictions,
            long negativeHits, long capacityWaits, int pins, int waiting, int reserved)
        {
            BudgetBytes = budget;
            BytesUsed = used;
            PeakBytes = peak;
            RetiredBytes = retired;
            PeakRetiredBytes = peakRetired;
            ScratchBytes = 0; // Build workspaces belong to the separate scheduler/builder.
            Hits = hits;
            Misses = misses;
            DeduplicatedSubscriptions = deduplicated;
            Builds = builds;
            Invalidations = invalidations;
            Evictions = evictions;
            NegativeHits = negativeHits;
            CapacityWaits = capacityWaits;
            ActivePins = pins;
            Waiting = waiting;
            ReservedEntries = reserved;
        }
    }

    /// <summary>Simulation-thread-owned bounded result storage. All reads are checked by handle.</summary>
    public sealed class NavigationFieldCache
    {
        public const int DefaultFieldBudget = 4 * 1024 * 1024;
        public const int DefaultPolicyBudget = 8 * 1024 * 1024;
        public const int DefaultEntryLimit = 4096;
        private readonly Pool fields, policies;

        public NavigationFieldCache(long fieldBudget = DefaultFieldBudget, int fieldLimit = DefaultEntryLimit,
            long policyBudget = DefaultPolicyBudget, int policyLimit = DefaultEntryLimit, int waitingLimit = 64)
        {
            fields = new Pool(this, false, fieldBudget, fieldLimit, waitingLimit);
            policies = new Pool(this, true, policyBudget, policyLimit, waitingLimit);
        }

        public NavigationCacheDiagnostics Fields => fields.Diagnostics;
        public NavigationCacheDiagnostics Policies => policies.Diagnostics;

        public NavigationCacheRequest RequestField(NavigationCacheKey key, NavigationProfileSnapshot snapshot,
            SectorLayout layout, long tick, out NavigationCacheHandle handle, bool prefetch = false,
            bool admitWaiting = true)
        {
            if (key == null || snapshot == null || layout == null) throw new ArgumentNullException();
            if (key.Kind == NavigationCacheKind.Policy || key.ProfileId != snapshot.Profile.Id ||
                key.NavigationRevision != snapshot.Revision || layout.Width != snapshot.Width ||
                layout.Depth != snapshot.Depth)
                throw new ArgumentException("Field key does not match the profile snapshot.");
            var bounds = layout.GetSector(key.SectorId);
            ValidateCells(key, layout, bounds);
            long payload = 128L + (key.Kind == NavigationCacheKind.SectorField ? 5L : 4L) * layout.LocalCapacity;
            return fields.Request(key, snapshot, layout, null, payload, tick, prefetch, out handle, admitWaiting);
        }

        public NavigationCacheRequest RequestPolicy(NavigationCacheKey key, SectorTopology topology,
            long tick, out NavigationCacheHandle handle, bool prefetch = false, bool admitWaiting = true)
        {
            if (key == null || topology == null) throw new ArgumentNullException();
            if (key.Kind != NavigationCacheKind.Policy || key.ProfileId != topology.Profile.Id ||
                key.NavigationRevision != topology.Revision)
                throw new ArgumentException("Policy key does not match topology.");
            var sector = topology.GetSector(key.SectorId);
            if (key.GoalComponent < 0 || key.GoalComponent >= sector.ComponentCount)
                throw new ArgumentException("Invalid destination component.");
            ValidateCells(key, topology.Layout, sector.Bounds);
            for (int i = 0; i < key.GoalCount; i++)
            {
                int cell = key.GetGoal(i);
                if (topology.GetComponent(cell % topology.Layout.Width, cell / topology.Layout.Width) != key.GoalComponent)
                    throw new ArgumentException("Goal cell is not in the destination component.");
            }
            long payload = 192L + 8L * topology.GatewayCount + 4L * topology.Layout.LocalCapacity;
            return policies.Request(key, topology.Snapshot, topology.Layout, topology, payload, tick, prefetch,
                out handle, admitWaiting);
        }

        private static void ValidateCells(NavigationCacheKey key, SectorLayout layout, SectorBounds bounds)
        {
            for (int i = 0; i < key.GoalCount; i++)
                if (!bounds.Contains(key.GetGoal(i) % layout.Width, key.GetGoal(i) / layout.Width))
                    throw new ArgumentException("Goal outside sector.");
            for (int i = 0; i < key.SeedCount; i++)
                if (!bounds.Contains(key.GetSeed(i).Cell % layout.Width, key.GetSeed(i).Cell / layout.Width))
                    throw new ArgumentException("Seed outside sector.");
        }

        private Pool For(NavigationCacheHandle handle) => handle.Policy ? policies : fields;
        public NavigationCacheState GetState(NavigationCacheHandle handle) => For(handle).GetState(handle);
        public bool TryPin(NavigationCacheHandle handle, long tick) => For(handle).TryPin(handle, tick);
        public bool Touch(NavigationCacheHandle handle, long tick) => For(handle).Touch(handle, tick);
        internal void MarkDemand(NavigationCacheHandle handle) => For(handle).MarkDemand(handle);
        public bool Release(NavigationCacheHandle handle) => For(handle).Release(handle);
        public bool TryBeginBuild(NavigationCacheHandle handle) => For(handle).TryBeginBuild(handle);
        public bool CancelBuild(NavigationCacheHandle handle) => For(handle).CancelBuild(handle);
        internal SharedNavigationPolicy GetPolicyBuildOutput(NavigationCacheHandle handle) =>
            policies.GetPolicyBuildOutput(handle);
        internal SharedNavigationPolicy GetReadyPolicy(NavigationCacheHandle handle) =>
            policies.GetReadyPolicy(handle);
        public bool PublishNegative(NavigationCacheHandle handle, long tick) => For(handle).PublishNegative(handle, tick);
        public bool PublishPolicy(NavigationCacheHandle handle, SharedNavigationPolicy result, long tick) =>
            policies.PublishPolicy(handle, result, tick);
        public bool PublishField(NavigationCacheHandle handle, IntegrationField integration, FlowField flow, long tick) =>
            fields.PublishField(handle, integration, flow, tick);
        public bool TryReadField(NavigationCacheHandle handle, int x, int z, out uint cost, out FlowDirection direction) =>
            fields.TryReadField(handle, x, z, out cost, out direction);
        public bool TryReadPolicy(NavigationCacheHandle handle, int gateway, out uint cost, out int successor) =>
            policies.TryReadPolicy(handle, gateway, out cost, out successor);
        public bool TryGetSectorSeeds(NavigationCacheHandle handle, int sectorId, List<IntegrationSeed> seeds,
            List<GatewayExit> exits) => policies.TryGetSectorSeeds(handle, sectorId, seeds, exits);
        public bool Invalidate(NavigationCacheKey key) =>
            (key.Kind == NavigationCacheKind.Policy ? policies : fields).Invalidate(key);
        public int InvalidateWhere(Predicate<NavigationCacheKey> obsolete) =>
            fields.InvalidateWhere(obsolete) + policies.InvalidateWhere(obsolete);
        public int AdmitWaiting(long tick, int limit = int.MaxValue)
        {
            int count = policies.AdmitWaiting(tick, limit);
            return count + fields.AdmitWaiting(tick, limit - count);
        }

        private sealed class Entry
        {
            public NavigationCacheKey Key;
            public NavigationProfileSnapshot Snapshot;
            public SectorLayout Layout;
            public SectorTopology Topology;
            public NavigationCacheState State;
            public ulong Generation;
            public long LastTick, Order, PayloadBytes, Bytes;
            public int Pins;
            public bool Building, WaitingSlot, Prefetch;
            public uint[] Integration;
            public byte[] Directions;
            public SharedNavigationPolicy Policy;
        }

        private sealed class Pool
        {
            // Conservative reserved metadata per slot covers preallocated entries, references,
            // dictionary buckets/entries, and managed object headers on the target x64 player.
            private const int SlotMetadataBytes = 256;
            private readonly NavigationFieldCache owner;
            private readonly bool policy;
            private readonly Entry[] entries;
            private readonly Dictionary<NavigationCacheKey, int> lookup;
            private readonly long budget, metadata, waitBudget, usable;
            private readonly int limit, waitingLimit;
            private long reservedBytes, waitingBytes, peak, peakRetired, sequence;
            private int reservedCount, waitingCount;
            private long hits, misses, dedup, builds, invalidations, evictions, negativeHits, capacityWaits;

            public Pool(NavigationFieldCache owner, bool policy, long budget, int limit, int waitingLimit)
            {
                if (budget <= 0 || limit <= 0 || waitingLimit < 0) throw new ArgumentOutOfRangeException();
                this.owner = owner;
                this.policy = policy;
                this.budget = budget;
                this.limit = limit;
                this.waitingLimit = waitingLimit;
                int slots = checked(limit + waitingLimit);
                metadata = SlotMetadataBytes * (long)slots + 256;
                waitBudget = waitingLimit == 0 ? 0 : budget / 16;
                usable = budget - metadata - waitBudget;
                if (usable <= 0) throw new ArgumentException("Cache budget cannot hold reserved metadata.");
                entries = new Entry[slots];
                for (int i = 0; i < slots; i++) entries[i] = new Entry();
                lookup = new Dictionary<NavigationCacheKey, int>(slots);
                peak = metadata;
            }

            public NavigationCacheDiagnostics Diagnostics
            {
                get
                {
                    int pins = 0, waits = 0;
                    long retired = 0;
                    foreach (var e in entries)
                    {
                        if (e.Key == null) continue;
                        pins += e.Pins + (e.Building ? 1 : 0);
                        if (e.State == NavigationCacheState.Waiting) waits++;
                        if (e.State == NavigationCacheState.Invalid) retired += e.Bytes;
                    }
                    return new NavigationCacheDiagnostics(budget, metadata + reservedBytes + waitingBytes, peak,
                        retired, peakRetired, hits, misses, dedup, builds, invalidations, evictions,
                        negativeHits, capacityWaits, pins, waits, reservedCount);
                }
            }

            public NavigationCacheRequest Request(NavigationCacheKey key, NavigationProfileSnapshot snapshot,
                SectorLayout layout, SectorTopology topology, long payload, long tick, bool prefetch,
                out NavigationCacheHandle handle, bool admitWaiting)
            {
                handle = default;
                if (lookup.TryGetValue(key, out int existing))
                {
                    var e = entries[existing];
                    if (!ReferenceEquals(snapshot, e.Snapshot) || !ReferenceEquals(layout, e.Layout) ||
                        !ReferenceEquals(topology, e.Topology))
                        throw new ArgumentException("Equivalent cache key used for a different immutable input.");
                    e.Pins = checked(e.Pins + 1);
                    e.Prefetch &= prefetch;
                    e.LastTick = Math.Max(e.LastTick, tick);
                    handle = Handle(existing);
                    switch (e.State)
                    {
                        case NavigationCacheState.Ready: hits++; return NavigationCacheRequest.Ready;
                        case NavigationCacheState.Negative: negativeHits++; return NavigationCacheRequest.Negative;
                        case NavigationCacheState.Waiting: dedup++; return NavigationCacheRequest.Waiting;
                        default: dedup++; return NavigationCacheRequest.Pending;
                    }
                }

                misses++;
                long reservation = checked(key.ReservedBytes + payload);
                if (reservation > usable) return NavigationCacheRequest.TooLarge;

                // Older active waiting requests have first claim on new capacity.
                if (admitWaiting) AdmitWaiting(tick, int.MaxValue);
                bool admitted = !HasWaiting() && MakeRoom(reservation, prefetch);
                if (!admitted)
                {
                    capacityWaits++;
                    if (prefetch || waitingCount >= waitingLimit || key.ReservedBytes > waitBudget - waitingBytes)
                        return NavigationCacheRequest.CapacityWait;
                }

                int slot = FindFree();
                if (slot < 0) return NavigationCacheRequest.CapacityWait;
                var entry = entries[slot];
                entry.Generation = checked(entry.Generation + 1);
                entry.Key = key;
                entry.Snapshot = snapshot;
                entry.Layout = layout;
                entry.Topology = topology;
                entry.Pins = 1;
                entry.Prefetch = prefetch;
                entry.LastTick = tick;
                entry.Order = checked(++sequence);
                entry.PayloadBytes = payload;
                lookup.Add(key, slot);
                if (admitted)
                    Reserve(entry);
                else
                {
                    entry.State = NavigationCacheState.Waiting;
                    entry.WaitingSlot = true;
                    entry.Bytes = key.ReservedBytes;
                    waitingBytes += entry.Bytes;
                    waitingCount++;
                    UpdatePeaks();
                }
                handle = Handle(slot);
                return admitted ? NavigationCacheRequest.Pending : NavigationCacheRequest.Waiting;
            }

            private NavigationCacheHandle Handle(int slot) =>
                new NavigationCacheHandle(owner, slot, entries[slot].Generation, policy);

            private Entry Find(NavigationCacheHandle h)
            {
                if (!ReferenceEquals(h.Owner, owner) || h.Policy != policy ||
                    (uint)h.Slot >= (uint)entries.Length) return null;
                var e = entries[h.Slot];
                return e.Key != null && e.Generation == h.Generation ? e : null;
            }

            public NavigationCacheState GetState(NavigationCacheHandle h) =>
                Find(h)?.State ?? NavigationCacheState.Invalid;

            public bool TryPin(NavigationCacheHandle h, long tick)
            {
                var e = Find(h);
                if (e == null || e.State == NavigationCacheState.Invalid) return false;
                e.Pins = checked(e.Pins + 1);
                e.LastTick = Math.Max(e.LastTick, tick);
                return true;
            }

            public bool Touch(NavigationCacheHandle h, long tick)
            {
                var e = Find(h);
                if (e == null || e.State == NavigationCacheState.Invalid || e.Pins == 0) return false;
                e.LastTick = Math.Max(e.LastTick, tick);
                return true;
            }

            public void MarkDemand(NavigationCacheHandle h)
            {
                var e = Find(h);
                if (e != null) e.Prefetch = false;
            }

            public bool Release(NavigationCacheHandle h)
            {
                var e = Find(h);
                if (e == null || e.Pins == 0) return false;
                e.Pins--;
                if (e.Pins == 0)
                {
                    if (e.State == NavigationCacheState.Waiting || e.State == NavigationCacheState.Pending)
                        Retire(e);
                    else if (e.State == NavigationCacheState.Invalid && !e.Building)
                        Free(e);
                }
                return true;
            }

            public bool TryBeginBuild(NavigationCacheHandle h)
            {
                var e = Find(h);
                if (e == null || e.State != NavigationCacheState.Pending || e.Building || e.Pins == 0)
                    return false;
                e.Building = true;
                return true;
            }

            public bool CancelBuild(NavigationCacheHandle h)
            {
                var e = Find(h);
                if (e == null || !e.Building) return false;
                e.Building = false;
                Retire(e);
                return true;
            }

            private Entry FindBuild(NavigationCacheHandle h)
            {
                var e = Find(h);
                if (e == null || !e.Building) return null;
                if (e.State == NavigationCacheState.Invalid)
                {
                    e.Building = false;
                    if (e.Pins == 0) Free(e);
                    return null;
                }
                return e.State == NavigationCacheState.Pending ? e : null;
            }

            public SharedNavigationPolicy GetPolicyBuildOutput(NavigationCacheHandle h)
            {
                var e = Find(h);
                return e != null && e.Building && e.State == NavigationCacheState.Pending ? e.Policy : null;
            }

            public bool PublishNegative(NavigationCacheHandle h, long tick)
            {
                var e = FindBuild(h);
                if (e == null) return false;
                e.Integration = null;
                e.Directions = null;
                e.Policy = null;
                reservedBytes -= e.PayloadBytes;
                e.Bytes -= e.PayloadBytes;
                e.PayloadBytes = 0;
                Complete(e, NavigationCacheState.Negative, tick);
                return true;
            }

            public bool PublishPolicy(NavigationCacheHandle h, SharedNavigationPolicy result, long tick)
            {
                var e = FindBuild(h);
                if (e == null) return false;
                if (result == null || !result.Matches(e.Topology) || result.GoalSector != e.Key.SectorId ||
                    result.GoalComponent != e.Key.GoalComponent || result.GoalCount != e.Key.GoalCount)
                    return false;
                for (int i = 0; i < result.GoalCount; i++)
                    if (result.GetGoalCell(i) != e.Key.GetGoal(i)) return false;
                if (!ReferenceEquals(e.Policy, result)) e.Policy.CopyFrom(result);
                Complete(e, NavigationCacheState.Ready, tick);
                return true;
            }

            public bool PublishField(NavigationCacheHandle h, IntegrationField integration, FlowField flow, long tick)
            {
                var e = FindBuild(h);
                if (e == null) return false;
                if (integration == null || !ReferenceEquals(integration.Layout, e.Layout) ||
                    !integration.Matches(e.Snapshot, e.Key.SectorId) ||
                    (e.Directions != null && (flow == null || !flow.Matches(integration))))
                    return false;

                // Check the effective seed set, including downstream gateway costs, before copying.
                int seedIndex = 0;
                var b = integration.Bounds;
                for (int z = b.MinZ; z < b.MaxZExclusive; z++)
                for (int x = b.MinX; x < b.MaxXExclusive; x++)
                {
                    int cell = z * e.Layout.Width + x;
                    uint expected = IntegrationField.Unreachable;
                    if (e.Key.Kind == NavigationCacheKind.DestinationIntegration)
                    {
                        if (seedIndex < e.Key.GoalCount && e.Key.GetGoal(seedIndex) == cell)
                        {
                            expected = 0;
                            seedIndex++;
                        }
                    }
                    else if (seedIndex < e.Key.SeedCount && e.Key.GetSeed(seedIndex).Cell == cell)
                    {
                        var seed = e.Key.GetSeed(seedIndex++);
                        expected = seed.Cost;
                        if (!seed.IsTerminal)
                        {
                            int tx = seed.TargetCell % e.Layout.Width, tz = seed.TargetCell / e.Layout.Width;
                            if (!TryCardinalDirection(tx - x, tz - z, out var direction) ||
                                !e.Snapshot.TryGetTransitionCost(x, z, direction, out uint edge) || edge > seed.Cost)
                                return false;
                            var exit = new GatewayExit(x, z, direction, seed.Cost - edge);
                            if (!exit.TryGetSeed(e.Snapshot, b, out _)) return false;
                        }
                    }
                    if (integration.GetSeedCost(x, z) != expected) return false;
                    if (e.Directions != null && flow.TryGetNextCell(x, z, out int nx, out int nz) &&
                        !b.Contains(nx, nz))
                    {
                        if (seedIndex == 0 || e.Key.GetSeed(seedIndex - 1).Cell != cell ||
                            e.Key.GetSeed(seedIndex - 1).TargetCell != nz * e.Layout.Width + nx) return false;
                    }
                }

                for (int i = 0; i < e.Integration.Length; i++)
                {
                    e.Integration[i] = integration.GetLocalCost(i);
                    if (e.Directions != null) e.Directions[i] = (byte)flow.GetLocalDirection(i);
                }
                Complete(e, NavigationCacheState.Ready, tick);
                return true;
            }

            private static bool TryCardinalDirection(int dx, int dz, out NavigationDirection direction)
            {
                direction = default;
                if (dx == 1 && dz == 0) direction = NavigationDirection.East;
                else if (dx == -1 && dz == 0) direction = NavigationDirection.West;
                else if (dx == 0 && dz == 1) direction = NavigationDirection.North;
                else if (dx == 0 && dz == -1) direction = NavigationDirection.South;
                else return false;
                return true;
            }

            private void Complete(Entry e, NavigationCacheState state, long tick)
            {
                e.Building = false;
                e.State = state;
                e.LastTick = Math.Max(e.LastTick, tick);
                builds++;
            }

            private Entry Ready(NavigationCacheHandle h)
            {
                var e = Find(h);
                return e != null && e.State == NavigationCacheState.Ready && e.Pins > 0 ? e : null;
            }

            public SharedNavigationPolicy GetReadyPolicy(NavigationCacheHandle h) => Ready(h)?.Policy;

            public bool TryReadField(NavigationCacheHandle h, int x, int z, out uint cost, out FlowDirection direction)
            {
                cost = IntegrationField.Unreachable;
                direction = FlowDirection.Unreachable;
                var e = Ready(h);
                if (e == null || e.Integration == null ||
                    !e.Layout.TryGetLocalCell(x, z, out int sector, out int local) || sector != e.Key.SectorId)
                    return false;
                cost = e.Integration[local];
                if (e.Directions != null) direction = (FlowDirection)e.Directions[local];
                return true;
            }

            public bool TryReadPolicy(NavigationCacheHandle h, int gateway, out uint cost, out int successor)
            {
                cost = IntegrationField.Unreachable;
                successor = SharedNavigationPolicy.NoRoute;
                var e = Ready(h);
                if (e == null || e.Policy == null || (uint)gateway >= (uint)e.Topology.GatewayCount) return false;
                cost = e.Policy.GetGatewayCost(gateway);
                successor = e.Policy.GetNextGateway(gateway);
                return true;
            }

            public bool TryGetSectorSeeds(NavigationCacheHandle h, int sector, List<IntegrationSeed> seeds,
                List<GatewayExit> exits)
            {
                seeds.Clear();
                exits.Clear();
                var e = Ready(h);
                return e != null && e.Policy != null && e.Policy.GetSectorSeeds(sector, seeds, exits);
            }

            public bool Invalidate(NavigationCacheKey key)
            {
                if (!lookup.TryGetValue(key, out int id)) return false;
                invalidations++;
                Retire(entries[id]);
                return true;
            }

            public int InvalidateWhere(Predicate<NavigationCacheKey> obsolete)
            {
                if (obsolete == null) throw new ArgumentNullException(nameof(obsolete));
                int count = 0;
                foreach (var e in entries)
                    if (e.Key != null && e.State != NavigationCacheState.Invalid && obsolete(e.Key))
                    {
                        Retire(e);
                        count++;
                        invalidations++;
                    }
                return count;
            }

            public int AdmitWaiting(long tick, int limit)
            {
                int count = 0;
                while (count < limit)
                {
                    Entry oldest = null;
                    foreach (var e in entries)
                        if (e.State == NavigationCacheState.Waiting && (oldest == null || e.Order < oldest.Order))
                            oldest = e;
                    if (oldest == null || !MakeRoom(oldest.Key.ReservedBytes + oldest.PayloadBytes, false))
                        return count;
                    waitingBytes -= oldest.Bytes;
                    waitingCount--;
                    oldest.WaitingSlot = false;
                    oldest.LastTick = Math.Max(oldest.LastTick, tick);
                    Reserve(oldest);
                    count++;
                }
                return count;
            }

            private bool HasWaiting()
            {
                foreach (var e in entries)
                    if (e.State == NavigationCacheState.Waiting) return true;
                return false;
            }

            private int FindFree()
            {
                for (int i = 0; i < entries.Length; i++)
                    if (entries[i].Key == null) return i;
                return -1;
            }

            private bool MakeRoom(long bytes, bool prefetch)
            {
                while (reservedCount >= limit || bytes > usable - reservedBytes)
                {
                    if (prefetch) return false; // Speculative requests never displace active demand.
                    // Pending speculative work has not started, so cancel it before
                    // evicting ready results. Its subscriber releases the retired handle.
                    foreach (var e in entries)
                        if (e.Prefetch && !e.Building && e.State == NavigationCacheState.Pending)
                            Retire(e);
                    Entry oldest = null;
                    foreach (var e in entries)
                    {
                        if (e.Pins != 0 || e.Building ||
                            (e.State != NavigationCacheState.Ready && e.State != NavigationCacheState.Negative)) continue;
                        if (oldest == null || e.LastTick < oldest.LastTick ||
                            (e.LastTick == oldest.LastTick && e.Key.CompareTo(oldest.Key) < 0)) oldest = e;
                    }
                    if (oldest == null) return false;
                    evictions++;
                    Retire(oldest);
                }
                return true;
            }

            private void Reserve(Entry e)
            {
                e.Bytes = e.Key.ReservedBytes + e.PayloadBytes;
                reservedBytes += e.Bytes;
                reservedCount++;
                e.State = NavigationCacheState.Pending;
                if (policy)
                    e.Policy = new SharedNavigationPolicy(e.Topology);
                else
                {
                    e.Integration = new uint[e.Layout.LocalCapacity];
                    if (e.Key.Kind == NavigationCacheKind.SectorField)
                        e.Directions = new byte[e.Layout.LocalCapacity];
                }
                UpdatePeaks();
            }

            private void Retire(Entry e)
            {
                if (e.State != NavigationCacheState.Invalid)
                {
                    lookup.Remove(e.Key);
                    e.State = NavigationCacheState.Invalid;
                }
                if (e.Pins == 0 && !e.Building) Free(e);
                else UpdatePeaks();
            }

            private void Free(Entry e)
            {
                if (e.WaitingSlot)
                {
                    waitingCount--;
                    waitingBytes -= e.Bytes;
                }
                else
                {
                    reservedCount--;
                    reservedBytes -= e.Bytes;
                }
                e.Key = null;
                e.Snapshot = null;
                e.Layout = null;
                e.Topology = null;
                e.Policy = null;
                e.Integration = null;
                e.Directions = null;
                e.State = NavigationCacheState.Invalid;
                e.WaitingSlot = false;
                e.Bytes = e.PayloadBytes = 0;
            }

            private void UpdatePeaks()
            {
                peak = Math.Max(peak, metadata + reservedBytes + waitingBytes);
                long retired = 0;
                foreach (var e in entries)
                    if (e.Key != null && e.State == NavigationCacheState.Invalid) retired += e.Bytes;
                peakRetired = Math.Max(peakRetired, retired);
            }
        }
    }
}
