using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class NavigationFieldCacheTests
    {
        private NavigationWorld world;
        private NavigationProfileSnapshot snapshot;
        private SectorLayout layout;

        [SetUp]
        public void SetUp()
        {
            world = new NavigationWorld(new NavigationGrid(6, 4, 2, Vector3.Zero));
            snapshot = world.BuildProfileSnapshot(0);
            layout = new SectorLayout(6, 4, 2, 2);
        }

        private static NavigationFieldCache Cache(int limit = 2, int waiting = 4) =>
            new NavigationFieldCache(16384, limit, 32768, 2, waiting);

        private NavigationCacheKey Key(int cell, int sector = 0, ulong profileRevision = 0) =>
            NavigationCacheKey.ForSectorField(1, snapshot.Revision, 0, profileRevision, sector,
                new[] { new NavigationSeedDescriptor(cell, 0) });

        private NavigationCacheHandle Request(NavigationFieldCache cache, NavigationCacheKey key, long tick = 0)
        {
            Assert.That(cache.RequestField(key, snapshot, layout, tick, out var h), Is.EqualTo(NavigationCacheRequest.Pending));
            return h;
        }

        private IntegrationField Integration(int cell, int sector = 0)
        {
            var integration = new IntegrationField(layout);
            new IntegrationFieldBuilder(layout).Build(snapshot, sector,
                new[] { new IntegrationSeed(cell % layout.Width, cell / layout.Width) }, integration);
            return integration;
        }

        private void Publish(NavigationFieldCache cache, NavigationCacheHandle handle, int cell, long tick = 0)
        {
            Assert.That(cache.TryBeginBuild(handle), Is.True);
            var integration = Integration(cell);
            var flow = new FlowField(layout);
            new FlowFieldBuilder(layout).Build(integration, Array.Empty<GatewayExit>(), flow);
            Assert.That(cache.PublishField(handle, integration, flow, tick), Is.True);
        }

        [Test]
        public void CanonicalKeysUseStructuralEqualityEvenOnHashCollision()
        {
            var a = NavigationCacheKey.ForPolicy(7, 2, 0, 3, 0, 0, new[] { 6, 1, 6 });
            var b = NavigationCacheKey.ForPolicy(7, 2, 0, 3, 0, 0, new[] { 1, 6 });
            var revised = NavigationCacheKey.ForPolicy(7, 3, 0, 3, 0, 0, new[] { 1, 6 });
            Assert.That(a, Is.EqualTo(b));
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            var dictionary = new Dictionary<NavigationCacheKey, int>(new ConstantHashComparer());
            dictionary.Add(a, 1);
            dictionary.Add(revised, 2);
            Assert.That(dictionary[b], Is.EqualTo(1));
            Assert.That(dictionary[revised], Is.EqualTo(2));

            var exit = new NavigationSeedDescriptor(1, 40, 2, 9);
            var expensive = new NavigationSeedDescriptor(1, 50, 7, 9);
            var goal = new NavigationSeedDescriptor(0, 0);
            var x = NavigationCacheKey.ForSectorField(1, 0, 0, 0, 0, new[] { expensive, exit, goal, exit });
            var y = NavigationCacheKey.ForSectorField(1, 0, 0, 0, 0, new[] { goal, exit });
            var z = NavigationCacheKey.ForSectorField(1, 0, 0, 0, 0,
                new[] { goal, new NavigationSeedDescriptor(1, 40, 2, 10) });
            Assert.That(x, Is.EqualTo(y));
            Assert.That(x, Is.Not.EqualTo(z));
            Assert.That(x.SeedCount, Is.EqualTo(2));
        }

        private sealed class ConstantHashComparer : IEqualityComparer<NavigationCacheKey>
        {
            public bool Equals(NavigationCacheKey x, NavigationCacheKey y) => x.Equals(y);
            public int GetHashCode(NavigationCacheKey key) => 0;
        }

        [Test]
        public void EquivalentPendingRequestsDeduplicateAndPublishedFieldIsIndependent()
        {
            var cache = Cache();
            var handle = Request(cache, Key(0));
            Assert.That(cache.RequestField(Key(0), snapshot, layout, 1, out var second), Is.EqualTo(NavigationCacheRequest.Pending));
            Assert.That(cache.Fields.DeduplicatedSubscriptions, Is.EqualTo(1));
            Assert.That(cache.TryBeginBuild(handle), Is.True);
            Assert.That(cache.TryBeginBuild(second), Is.False);
            var integration = Integration(0);
            var flow = new FlowField(layout);
            var builder = new FlowFieldBuilder(layout);
            builder.Build(integration, Array.Empty<GatewayExit>(), flow);
            Assert.That(cache.PublishField(handle, integration, flow, 2), Is.True);
            new IntegrationFieldBuilder(layout).Build(snapshot, 0, new[] { new IntegrationSeed(1, 0) }, integration);
            builder.Build(integration, Array.Empty<GatewayExit>(), flow);
            Assert.That(cache.TryReadField(second, 0, 0, out uint cost, out var direction), Is.True);
            Assert.That(cost, Is.Zero);
            Assert.That(direction, Is.EqualTo(FlowDirection.Terminal));
            Assert.That(cache.RequestField(Key(0), snapshot, layout, 3, out var third), Is.EqualTo(NavigationCacheRequest.Ready));
            Assert.That(cache.Fields.Hits, Is.EqualTo(1));
            Assert.That(cache.Fields.Builds, Is.EqualTo(1));
            Assert.That(cache.Release(handle), Is.True);
            Assert.That(cache.Release(second), Is.True);
            Assert.That(cache.Release(third), Is.True);
            Assert.That(cache.Fields.ActivePins, Is.Zero);
        }

        [Test]
        public void PinnedEntriesWaitAndAdmissionPreservesFifoOrder()
        {
            var cache = Cache(1);
            var held = Request(cache, Key(0));
            Publish(cache, held, 0);
            Assert.That(cache.RequestField(Key(1), snapshot, layout, 1, out var first), Is.EqualTo(NavigationCacheRequest.Waiting));
            Assert.That(cache.RequestField(Key(6), snapshot, layout, 2, out var second), Is.EqualTo(NavigationCacheRequest.Waiting));
            Assert.That(cache.RequestField(Key(1), snapshot, layout, 3, out var duplicate), Is.EqualTo(NavigationCacheRequest.Waiting));
            Assert.That(cache.Fields.Waiting, Is.EqualTo(2));
            Assert.That(cache.AdmitWaiting(4), Is.Zero);
            Assert.That(cache.TryReadField(held, 0, 0, out _, out _), Is.True);
            cache.Release(held);
            Assert.That(cache.AdmitWaiting(5), Is.EqualTo(1));
            Assert.That(cache.GetState(first), Is.EqualTo(NavigationCacheState.Pending));
            Assert.That(cache.GetState(second), Is.EqualTo(NavigationCacheState.Waiting));
            Assert.That(cache.GetState(held), Is.EqualTo(NavigationCacheState.Invalid));
            cache.Release(first);
            cache.Release(duplicate); // unowned queued work cancels without a build
            Assert.That(cache.AdmitWaiting(6), Is.EqualTo(1));
            Assert.That(cache.GetState(second), Is.EqualTo(NavigationCacheState.Pending));
            Assert.That(cache.Fields.BytesUsed, Is.LessThanOrEqualTo(cache.Fields.BudgetBytes));
        }

        [Test]
        public void LruTieBreakIsCanonicalAndStaleHandleCannotReadReusedSlot()
        {
            var cache = Cache(2);
            var b = Request(cache, Key(1));
            var a = Request(cache, Key(0));
            Publish(cache, b, 1, 2);
            Publish(cache, a, 0, 2);
            cache.Release(a);
            cache.Release(b);
            var next = Request(cache, Key(6), 3);
            Assert.That(cache.GetState(a), Is.EqualTo(NavigationCacheState.Invalid));
            Assert.That(cache.GetState(b), Is.EqualTo(NavigationCacheState.Ready));
            Assert.That(cache.GetState(next), Is.EqualTo(NavigationCacheState.Pending));
            Assert.That(cache.TryPin(a, 4), Is.False);
            Assert.That(cache.Release(a), Is.False);
            Assert.That(cache.Fields.Evictions, Is.EqualTo(1));
        }

        [Test]
        public void TouchUpdatesLruWithoutAcquiringAnotherPin()
        {
            var cache = Cache(2);
            var a = Request(cache, Key(0));
            var b = Request(cache, Key(1));
            Publish(cache, a, 0, 1);
            Publish(cache, b, 1, 2);
            Assert.That(cache.Touch(a, 3), Is.True);
            Assert.That(cache.Fields.ActivePins, Is.EqualTo(2));
            cache.Release(a);
            cache.Release(b);
            Request(cache, Key(6), 4);
            Assert.That(cache.GetState(a), Is.EqualTo(NavigationCacheState.Ready));
            Assert.That(cache.GetState(b), Is.EqualTo(NavigationCacheState.Invalid));
            Assert.That(cache.Touch(b, 5), Is.False);
        }

        [Test]
        public void InvalidationRetiresPinnedAndInFlightStorageUntilLastRelease()
        {
            var cache = Cache(1);
            var pending = Request(cache, Key(0));
            Assert.That(cache.TryBeginBuild(pending), Is.True);
            long reserved = cache.Fields.BytesUsed;
            Assert.That(cache.Invalidate(Key(0)), Is.True);
            Assert.That(cache.GetState(pending), Is.EqualTo(NavigationCacheState.Invalid));
            cache.Release(pending);
            Assert.That(cache.Fields.BytesUsed, Is.EqualTo(reserved));
            Assert.That(cache.Fields.RetiredBytes, Is.GreaterThan(0));
            Assert.That(cache.PublishNegative(pending, 2), Is.False);
            Assert.That(cache.Fields.RetiredBytes, Is.Zero);
            var next = Request(cache, Key(0), 3);
            Publish(cache, next, 0);
            Assert.That(cache.InvalidateWhere(k => k.MapId == 1), Is.EqualTo(1));
            Assert.That(cache.TryReadField(next, 0, 0, out _, out _), Is.False);
            Assert.That(cache.Fields.RetiredBytes, Is.GreaterThan(0));
            cache.Release(next);
            Assert.That(cache.Fields.RetiredBytes, Is.Zero);
            Assert.That(cache.Fields.PeakRetiredBytes, Is.GreaterThan(0));
        }

        [Test]
        public void NegativeHitAndRevisionInvalidationAreExplicit()
        {
            var cache = Cache();
            var h = Request(cache, Key(0));
            Assert.That(cache.TryBeginBuild(h), Is.True);
            Assert.That(cache.PublishNegative(h, 1), Is.True);
            Assert.That(cache.RequestField(Key(0), snapshot, layout, 2, out var same), Is.EqualTo(NavigationCacheRequest.Negative));
            Assert.That(cache.Fields.NegativeHits, Is.EqualTo(1));
            var changedKey = Key(0, profileRevision: 1);
            var changed = Request(cache, changedKey, 3);
            Assert.That(cache.InvalidateWhere(k => k.ProfileRevision == 0), Is.EqualTo(1));
            Assert.That(cache.GetState(h), Is.EqualTo(NavigationCacheState.Invalid));
            Assert.That(cache.GetState(changed), Is.EqualTo(NavigationCacheState.Pending));
            cache.Release(h);
            cache.Release(same);
        }

        [Test]
        public void SpeculationYieldsAndWaitingStorageIsBounded()
        {
            var cache = Cache(1, 1);
            Assert.That(cache.RequestField(Key(0), snapshot, layout, 0, out var speculative, prefetch: true),
                Is.EqualTo(NavigationCacheRequest.Pending));
            Assert.That(cache.RequestField(Key(1), snapshot, layout, 1, out var active),
                Is.EqualTo(NavigationCacheRequest.Waiting));
            Assert.That(cache.GetState(speculative), Is.EqualTo(NavigationCacheState.Invalid));
            Assert.That(cache.RequestField(Key(6), snapshot, layout, 2, out var refused),
                Is.EqualTo(NavigationCacheRequest.CapacityWait));
            Assert.That(refused.IsValid, Is.False);
            cache.Release(speculative);
            Assert.That(cache.AdmitWaiting(3), Is.EqualTo(1));
            Assert.That(cache.GetState(active), Is.EqualTo(NavigationCacheState.Pending));
            Assert.That(cache.Fields.PeakBytes, Is.LessThanOrEqualTo(cache.Fields.BudgetBytes));
        }

        [Test]
        public void TooLargeReservationAndMismatchedSeedPublicationAreRejected()
        {
            var bigLayout = new SectorLayout(6, 4, 16, 16);
            var small = new NavigationFieldCache(1024, 1, 8192, 1, 0);
            Assert.That(small.RequestField(Key(0), snapshot, bigLayout, 0, out var denied),
                Is.EqualTo(NavigationCacheRequest.TooLarge));
            Assert.That(denied.IsValid, Is.False);
            var cache = Cache();
            var h = Request(cache, Key(0));
            Assert.That(cache.TryBeginBuild(h), Is.True);
            var integration = Integration(1);
            var flow = new FlowField(layout);
            new FlowFieldBuilder(layout).Build(integration, Array.Empty<GatewayExit>(), flow);
            Assert.That(cache.PublishField(h, integration, flow, 0), Is.False);
            Assert.That(cache.GetState(h), Is.EqualTo(NavigationCacheState.Pending));
            Assert.That(cache.CancelBuild(h), Is.True);
            cache.Release(h);
            Assert.That(cache.Fields.ReservedEntries, Is.Zero);
        }

        [Test]
        public void PolicyUsesIndependentBudgetAndCopiesResultsWithoutExposingMutablePayload()
        {
            var topology = new SectorTopologyBuilder(layout).Build(snapshot);
            var cache = Cache();
            var key = NavigationCacheKey.ForPolicy(1, snapshot.Revision, 0, 0, 0, 0, new[] { 0 });
            Assert.That(cache.RequestPolicy(key, topology, 0, out var handle), Is.EqualTo(NavigationCacheRequest.Pending));
            Assert.That(cache.TryBeginBuild(handle), Is.True);
            var policy = new SharedNavigationPolicy(topology);
            var builder = new SharedNavigationPolicyBuilder(topology);
            builder.Build(snapshot, 0, 0, new[] { 0 }, policy);
            int gateway = topology.GetGatewayId(1, 0);
            uint before = policy.GetGatewayCost(gateway);
            Assert.That(cache.PublishPolicy(handle, policy, 1), Is.True);
            builder.Build(snapshot, 0, 0, new[] { 1 }, policy);
            Assert.That(cache.TryReadPolicy(handle, gateway, out uint cost, out _), Is.True);
            Assert.That(cost, Is.EqualTo(before));
            var seeds = new List<IntegrationSeed>();
            var exits = new List<GatewayExit>();
            Assert.That(cache.TryGetSectorSeeds(handle, 0, seeds, exits), Is.True);
            Assert.That(seeds.Exists(s => s.X == 0 && s.Z == 0 && s.Cost == 0), Is.True);
            Assert.That(cache.Fields.ReservedEntries, Is.Zero);
            Assert.That(cache.Policies.ReservedEntries, Is.EqualTo(1));
        }

        [Test]
        public void GatewayFieldsAndDestinationIntegrationPublishWithDistinctKeys()
        {
            var cache = Cache(3);
            var exit = new GatewayExit(1, 0, NavigationDirection.East, 25);
            Assert.That(exit.TryGetSeed(snapshot, layout.GetSector(0), out var seed), Is.True);
            var gatewayKey = NavigationCacheKey.ForSectorField(1, snapshot.Revision, 0, 0, 0,
                new[] { new NavigationSeedDescriptor(1, seed.Cost, 2, 0) });
            var destinationKey = NavigationCacheKey.ForDestinationIntegration(1, snapshot.Revision, 0, 0, 0,
                new[] { 1 });
            Assert.That(cache.RequestField(gatewayKey, snapshot, layout, 0, out var gateway),
                Is.EqualTo(NavigationCacheRequest.Pending));
            Assert.That(cache.RequestField(destinationKey, snapshot, layout, 0, out var terminal),
                Is.EqualTo(NavigationCacheRequest.Pending));
            var integration = new IntegrationField(layout);
            var builder = new IntegrationFieldBuilder(layout);
            var flow = new FlowField(layout);
            builder.Build(snapshot, 0, new[] { seed }, integration);
            new FlowFieldBuilder(layout).Build(integration, new[] { exit }, flow);
            Assert.That(cache.TryBeginBuild(gateway), Is.True);
            Assert.That(cache.PublishField(gateway, integration, flow, 1), Is.True);
            Assert.That(cache.TryBeginBuild(terminal), Is.True);
            builder.Build(snapshot, 0, new[] { new IntegrationSeed(1, 0) }, integration);
            Assert.That(cache.PublishField(terminal, integration, null, 2), Is.True);
            Assert.That(cache.TryReadField(gateway, 1, 0, out uint cost, out var direction), Is.True);
            Assert.That(cost, Is.EqualTo(35u));
            Assert.That(direction, Is.EqualTo(FlowDirection.East));
            Assert.That(cache.TryReadField(terminal, 1, 0, out cost, out direction), Is.True);
            Assert.That(cost, Is.Zero);
        }

        [Test]
        public void ByteCapCanPreventAdmissionBeforeEntryLimit()
        {
            var cache = new NavigationFieldCache(1250, 2, 8192, 1, 0);
            var held = Request(cache, Key(0));
            Publish(cache, held, 0);
            Assert.That(cache.Fields.ReservedEntries, Is.EqualTo(1));
            Assert.That(cache.RequestField(Key(1), snapshot, layout, 0, out _),
                Is.EqualTo(NavigationCacheRequest.CapacityWait));
            cache.Release(held);
            var next = Request(cache, Key(1));
            Assert.That(cache.GetState(held), Is.EqualTo(NavigationCacheState.Invalid));
            Assert.That(cache.GetState(next), Is.EqualTo(NavigationCacheState.Pending));
            Assert.That(cache.Fields.PeakBytes, Is.LessThanOrEqualTo(cache.Fields.BudgetBytes));
        }
    }
}
