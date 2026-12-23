using System.Numerics;
using NUnit.Framework;

namespace FantasyRTS.Simulation.Tests
{
    public sealed class NavigationPlannerTests
    {
        private NavigationWorld world;
        private SectorTopology topology;
        private UnitRegistry registry;
        private NavigationFieldCache cache;
        private NavigationPlanner planner;
        private long tick;

        [SetUp]
        public void SetUp()
        {
            world = new NavigationWorld(new NavigationGrid(12, 8, 1, Vector3.Zero),
                new[] { new MovementProfile(0, 0, 1) });
            registry = new UnitRegistry();
            cache = new NavigationFieldCache(65536, 64, 65536, 16, 16);
            CreatePlanner();
        }

        private void CreatePlanner()
        {
            planner?.Dispose();
            topology = new SectorTopologyBuilder(new SectorLayout(12, 8, 4, 4))
                .Build(world.BuildProfileSnapshot(0));
            planner = new NavigationPlanner(registry, world, 1, new[] { topology }, cache);
        }

        [TearDown]
        public void TearDown() => planner.Dispose();

        private int Unit(int x, int z, int owner = 1) =>
            registry.Register(owner, Center(x, z), 100, 100, collisionRadius: 0);

        private static Vector3 Center(int x, int z) => new Vector3(x + 0.5f, 0, z + 0.5f);
        private NavigationAssignedSlot Slot(int unit, int x, int z) => new NavigationAssignedSlot(unit, Center(x, z));

        private NavigationRequestState State(int unit, int x, int z, bool terminal = false) =>
            planner.TryReadField(unit, x, z, out _, out _, terminal);

        private void Advance(NavigationWorkBudget budget)
        {
            planner.Advance(++tick, budget);
            Assert.That(planner.GraphOperations, Is.LessThanOrEqualTo(budget.Graph));
            Assert.That(planner.SectorOperations, Is.LessThanOrEqualTo(budget.Sector));
            Assert.That(planner.PublicationRecords, Is.LessThanOrEqualTo(budget.Publications));
            Assert.That(planner.ActiveScratch, Is.LessThanOrEqualTo(budget.Scratch));
        }

        private void UntilReady(int unit, int x, int z, bool terminal = false, int maximum = 2000)
        {
            var budget = new NavigationWorkBudget(33, 19, 3, 2);
            for (int i = 0; i < maximum &&
                (State(unit, x, z, terminal) == NavigationRequestState.Pending ||
                 State(unit, x, z, terminal) == NavigationRequestState.CapacityWait); i++)
                Advance(budget);
            Assert.That(State(unit, x, z, terminal), Is.EqualTo(NavigationRequestState.Ready));
        }

        [Test]
        public void GroupSharesPolicyAndOriginFieldsAndRetainsIndividualSlots()
        {
            int a = Unit(1, 1), b = Unit(2, 1), c = Unit(5, 1);
            Assert.That(planner.AcceptGroup(1, new[] { Slot(a, 10, 5), Slot(b, 11, 5), Slot(c, 10, 6) }, tick), Is.True);
            Assert.That(planner.ActiveRequests, Is.EqualTo(1));
            Advance(new NavigationWorkBudget(1, 1, 1, 1));
            Assert.That(State(a, 1, 1), Is.EqualTo(NavigationRequestState.Pending));
            UntilReady(a, 1, 1);
            UntilReady(c, 5, 1);
            Assert.That(State(b, 2, 1), Is.EqualTo(NavigationRequestState.Ready));
            Assert.That(cache.Policies.Builds, Is.EqualTo(1));
            Assert.That(cache.Fields.Builds, Is.EqualTo(2));
            Assert.That(planner.TryGetAssignment(b, out var destination, out _), Is.True);
            Assert.That(destination, Is.EqualTo(Center(11, 5)));
            Assert.That(registry.TryGet(b, out var state), Is.True);
            Assert.That(state.Position, Is.EqualTo(Center(2, 1)));
        }

        [Test]
        public void ReplacementAndRemovalCancelPendingGenerations()
        {
            int a = Unit(1, 1), b = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6), Slot(b, 11, 6) }, tick);
            planner.TryGetAssignment(a, out _, out ulong previous);
            Advance(new NavigationWorkBudget(1, 1, 1, 1));
            planner.AcceptGroup(1, new[] { Slot(a, 2, 2) }, tick);
            registry.Remove(b);
            Assert.That(planner.ActiveRequests, Is.EqualTo(1));
            Assert.That(State(b, 2, 1), Is.EqualTo(NavigationRequestState.None));
            planner.TryGetAssignment(a, out var target, out ulong current);
            Assert.That(current, Is.GreaterThan(previous));
            Assert.That(target, Is.EqualTo(Center(2, 2)));
            UntilReady(a, 1, 1);
            Assert.That(cache.Policies.Builds, Is.EqualTo(1));
            Assert.That(cache.Policies.ActivePins, Is.EqualTo(1));
            registry.TrySetPosition(a, Center(3, 3));
            Assert.That(planner.ActiveRequests, Is.Zero);
            Assert.That(cache.Policies.ActivePins, Is.Zero);
            Assert.That(cache.Fields.ActivePins, Is.Zero);
        }

        [Test]
        public void RegionPrefetchAndTerminalRequestsShareAndRelease()
        {
            int a = Unit(1, 1), b = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6), Slot(b, 10, 6) }, tick);
            UntilReady(a, 1, 1);
            Assert.That(planner.RequestRegion(a, 1, true), Is.True);
            Assert.That(planner.RequestRegion(a, 1), Is.True);
            UntilReady(a, 5, 1);
            Assert.That(planner.RequestTerminal(a), Is.True);
            Assert.That(planner.RequestTerminal(b), Is.True);
            UntilReady(a, 10, 6, true);
            Assert.That(planner.TryReadField(b, 10, 6, out var cost, out var direction, true),
                Is.EqualTo(NavigationRequestState.Ready));
            Assert.That(cost, Is.Zero);
            Assert.That(direction, Is.EqualTo(FlowDirection.Terminal));
            Assert.That(cache.Fields.Builds, Is.EqualTo(3));
            planner.RemoveUnit(a);
            planner.RemoveUnit(b);
            Assert.That(planner.ActiveRequests, Is.Zero);
            Assert.That(cache.Fields.ActivePins, Is.Zero);
        }

        [Test]
        public void DisconnectedAndUnauthorizedOrdersAreHandledSafely()
        {
            for (int z = 0; z < world.Depth; z++) world.TrySetStaticBlocked(4, z);
            CreatePlanner();
            int a = Unit(1, 1), enemy = Unit(2, 1, 2);
            Assert.That(planner.AcceptGroup(1, new[] { Slot(a, 10, 6), Slot(enemy, 10, 6) }, tick), Is.False);
            Assert.That(planner.ActiveRequests, Is.Zero);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6) }, tick);
            for (int i = 0; i < 2000 && State(a, 1, 1) == NavigationRequestState.Pending; i++)
                Advance(NavigationWorkBudget.Default);
            Assert.That(State(a, 1, 1), Is.EqualTo(NavigationRequestState.Unreachable));
        }

        [Test]
        public void OldestDemandCompletesDespiteRepeatedNewOrders()
        {
            int old = Unit(1, 1), repeated = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(old, 10, 6) }, tick);
            var budget = new NavigationWorkBudget(9, 9, 2, 1);
            for (int i = 0; i < 2000 && State(old, 1, 1) == NavigationRequestState.Pending; i++)
            {
                planner.AcceptGroup(1, new[] { Slot(repeated, 5 + i % 2, 5) }, tick);
                Advance(budget);
            }
            Assert.That(State(old, 1, 1), Is.EqualTo(NavigationRequestState.Ready));
        }

        [Test]
        public void ChangedSnapshotRejectsInFlightResults()
        {
            int a = Unit(1, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6) }, tick);
            Advance(new NavigationWorkBudget(1, 1, 1, 1));
            world.TrySetStaticBlocked(6, 5);
            Assert.That(State(a, 1, 1), Is.EqualTo(NavigationRequestState.Unreachable));
            Advance(NavigationWorkBudget.Default);
            Assert.That(planner.ActiveRequests, Is.Zero);
            Assert.That(cache.Policies.Builds, Is.Zero);
            Assert.That(cache.Policies.ActivePins, Is.Zero);
        }

        [Test]
        public void CompletedSlicesBecomeVisibleOnlyOnFollowingTick()
        {
            int a = Unit(1, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 2, 2) }, tick);
            Advance(NavigationWorkBudget.Default);
            Assert.That(cache.Policies.Builds, Is.Zero);
            Advance(NavigationWorkBudget.Default);
            Assert.That(cache.Policies.Builds, Is.EqualTo(1));
            Assert.That(State(a, 1, 1), Is.EqualTo(NavigationRequestState.Pending));
            for (int i = 0; i < 5 && State(a, 1, 1) == NavigationRequestState.Pending; i++)
                Advance(NavigationWorkBudget.Default);
            Assert.That(State(a, 1, 1), Is.EqualTo(NavigationRequestState.Ready));
        }

        [Test]
        public void CompletedButUnpublishedOrderCannotResurrectAfterReplacement()
        {
            int a = Unit(1, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6) }, tick);
            Advance(NavigationWorkBudget.Default);
            Assert.That(cache.Policies.Builds, Is.Zero);
            planner.AcceptGroup(1, new[] { Slot(a, 2, 2) }, tick);
            Advance(NavigationWorkBudget.Default);
            Assert.That(cache.Policies.Builds, Is.Zero);
            UntilReady(a, 1, 1);
            Assert.That(cache.Policies.Builds, Is.EqualTo(1));
            Assert.That(planner.TryGetAssignment(a, out var destination, out _), Is.True);
            Assert.That(destination, Is.EqualTo(Center(2, 2)));
        }

        [Test]
        public void CapacityWaitRecoversAfterOlderSubscriptionReleases()
        {
            planner.Dispose();
            cache = new NavigationFieldCache(65536, 16, 65536, 1, 2);
            CreatePlanner();
            int a = Unit(1, 1), b = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6) }, tick);
            UntilReady(a, 1, 1);
            planner.AcceptGroup(1, new[] { Slot(b, 5, 5) }, tick);
            for (int i = 0; i < 10; i++) Advance(NavigationWorkBudget.Default);
            Assert.That(State(b, 2, 1), Is.EqualTo(NavigationRequestState.CapacityWait));
            Assert.That(cache.Policies.CapacityWaits, Is.GreaterThan(0));
            planner.RemoveUnit(a);
            UntilReady(b, 2, 1);
        }

        [Test]
        public void FifoPublicationUsesStableSequence()
        {
            int a = Unit(1, 1), b = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6) }, tick);
            planner.AcceptGroup(1, new[] { Slot(b, 2, 2) }, tick);
            var budget = new NavigationWorkBudget(32768, 16384, 1, 2);
            Advance(budget);
            Assert.That(cache.Policies.Builds, Is.Zero);
            Advance(budget);
            Assert.That(cache.Policies.Builds, Is.EqualTo(1));
            UntilReady(a, 1, 1);
            UntilReady(b, 2, 1);
            Assert.That(cache.Policies.Builds, Is.EqualTo(2));
        }

        [Test]
        public void EquivalentSeparateGroupsShareOnePolicyAndOneRegion()
        {
            int a = Unit(1, 1), b = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6) }, tick);
            planner.AcceptGroup(1, new[] { Slot(b, 10, 6) }, tick);
            planner.TryGetOrderIdentity(a, out var first);
            planner.TryGetOrderIdentity(b, out var second);
            Assert.That(second.GroupId, Is.GreaterThan(first.GroupId));
            UntilReady(a, 1, 1);
            Assert.That(State(b, 2, 1), Is.EqualTo(NavigationRequestState.Ready));
            Assert.That(cache.Policies.Builds, Is.EqualTo(1));
            Assert.That(cache.Fields.Builds, Is.EqualTo(1));
            planner.RemoveUnit(a);
            Assert.That(State(b, 2, 1), Is.EqualTo(NavigationRequestState.Ready));
        }

        [Test]
        public void AgentCapacityPreservesWaitingOrderAndAdmitsWhenSlotIsReleased()
        {
            planner.Dispose();
            planner = new NavigationPlanner(registry, world, 1, new[] { topology }, cache, agentCapacity: 1);
            int a = Unit(1, 1), b = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6), Slot(b, 11, 6) }, tick);
            Assert.That(planner.ActiveAgents, Is.EqualTo(1));
            Assert.That(planner.WaitingAgents, Is.EqualTo(1));
            Assert.That(State(b, 2, 1), Is.EqualTo(NavigationRequestState.CapacityWait));
            Assert.That(planner.TryGetAssignment(b, out var destination, out var generation), Is.True);
            UntilReady(a, 1, 1);
            planner.RemoveUnit(a);
            UntilReady(b, 2, 1);
            planner.TryGetAssignment(b, out var admittedDestination, out var admittedGeneration);
            Assert.That(admittedDestination, Is.EqualTo(destination));
            Assert.That(admittedGeneration, Is.EqualTo(generation));
            Assert.That(planner.ActiveAgents, Is.EqualTo(1));
            Assert.That(planner.WaitingAgents, Is.Zero);
        }

        [Test]
        public void ReadyPrefetchYieldsCapacityToCurrentDemand()
        {
            planner.Dispose();
            cache = new NavigationFieldCache(65536, 2, 65536, 16, 16);
            CreatePlanner();
            int a = Unit(1, 1), b = Unit(2, 1);
            planner.AcceptGroup(1, new[] { Slot(a, 10, 6), Slot(b, 10, 6) }, tick);
            UntilReady(a, 1, 1);
            planner.RequestRegion(a, 1, true);
            for (int i = 0; i < 100 &&
                planner.TryReadField(a, 5, 1, out _, out _, prefetch: true) != NavigationRequestState.Ready; i++)
                Advance(NavigationWorkBudget.Default);
            Assert.That(planner.TryReadField(a, 5, 1, out _, out _, prefetch: true),
                Is.EqualTo(NavigationRequestState.Ready));
            planner.RequestRegion(b, 3);
            UntilReady(b, 1, 5);
            Assert.That(State(a, 1, 1), Is.EqualTo(NavigationRequestState.Ready));
            Assert.That(planner.TryReadField(a, 5, 1, out _, out _, prefetch: true),
                Is.Not.EqualTo(NavigationRequestState.Ready));
        }
    }
}
