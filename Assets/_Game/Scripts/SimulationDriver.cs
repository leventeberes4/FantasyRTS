using FantasyRTS.Simulation;
using UnityEngine;

[RequireComponent(typeof(UnitPresentation))]
public sealed class SimulationDriver : MonoBehaviour
{
    public enum NavigationMode { LegacyAStar, HierarchicalFields }

    [SerializeField] private DevelopmentNavigation navigation;
    [SerializeField, Min(1)] private int pathfindingBudget = MovementSystem.DefaultPathfindingBudget;
    [SerializeField] private NavigationMode navigationMode = NavigationMode.LegacyAStar;
    [SerializeField, Min(1)] private int sectorSize = SectorLayout.DefaultSectorSize;
    [SerializeField] private float[] clearanceRadii = { UnitState.DefaultCollisionRadius };
    [SerializeField, Min(1)] private int graphBudget = 32768;
    [SerializeField, Min(1)] private int sectorBudget = 16384;
    [SerializeField, Min(1)] private int publicationBudget = 64;
    [SerializeField, Min(1)] private int scratchTasks = 8;
    [SerializeField, Min(1)] private int regionalFallbackBudget = 2048;
    [SerializeField, Min(0f)] private float restingClearanceGap = MovementSystem.DefaultSettlementGap;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [SerializeField] private bool showActiveNavigationField;
    [SerializeField, Min(1)] private int debugUnitId = 1;
#endif

    public SimulationClock Clock { get; } = new SimulationClock();
    public MoveCommandQueue Commands { get; private set; }
    public MovementSystem Movement { get; private set; }
    public NavigationPlanner Planner { get; private set; }
    public FrontierMap Battlefield { get; set; }
    public event System.Action AfterMovement;
    static readonly Unity.Profiling.ProfilerMarker RebuildMarker = new("RTS.RebuildRoutes");
    static readonly Unity.Profiling.ProfilerMarker TopologyMarker = new("RTS.BuildSectorTopologies");

    public void RebuildRoutes()
    {
        if (Movement == null) return;
        using var sample = RebuildMarker.Auto();
        Commands.GroupAccepted -= AcceptGroup;
        Movement.Dispose();
        Planner?.Dispose();
        CreateMovement();
        // The hierarchical planner picks up retained destinations on its next
        // tick. Re-submitting each unit separately would split shared groups.
        if (Planner != null) return;
        foreach (var u in GetComponent<UnitPresentation>().Registry.Units)
            if (u.Destination.HasValue)
                Commands.TrySubmit(new MoveCommand(u.OwnerId, new[] {u.UnitId}, u.Destination.Value));
    }

    private void Awake()
    {
        var registry = GetComponent<UnitPresentation>().Registry;
        Commands = new MoveCommandQueue(registry, Clock, subscribeToClock: false);
    }

    private void Start()
    {
        CreateMovement();
        Clock.Ticked += ProcessTick;
    }

    private void CreateMovement()
    {
        // All scene grids have completed Awake before the first simulation tick.
        int budget = pathfindingBudget;
#if OPT_004
        var args = System.Environment.GetCommandLineArgs();
        int index = System.Array.IndexOf(args, "-path-budget");
        if (index >= 0)
            budget = int.Parse(args[index + 1], System.Globalization.CultureInfo.InvariantCulture);
#elif PERF_001
        budget = int.MaxValue;
#endif
        var registry = GetComponent<UnitPresentation>().Registry;
        SharedDestinationResolver sharedDestinations = null;
        NavigationWorld world = null;
        SectorLayout layout = null;
        NavigationProfileSnapshot[] snapshots = null;
        if (navigation != null && navigation.Grid != null)
        {
            var profiles = new MovementProfile[clearanceRadii.Length];
            for (int i = 0; i < profiles.Length; i++)
                profiles[i] = new MovementProfile(i, clearanceRadii[i], MovementProfile.LandTerrain);
            world = new NavigationWorld(navigation.Grid, profiles);
            Battlefield?.ApplyCosts(world);
            layout = new SectorLayout(world.Width, world.Depth, sectorSize, sectorSize);
            snapshots = new NavigationProfileSnapshot[profiles.Length];
            for (int i = 0; i < profiles.Length; i++)
                snapshots[i] = world.BuildProfileSnapshot(profiles[i].Id);
            sharedDestinations = new SharedDestinationResolver(world, layout, snapshots);
            Commands.ConfigureSharedDestinations(sharedDestinations);
        }
        if (navigationMode == NavigationMode.HierarchicalFields)
        {
            if (world == null)
                throw new System.InvalidOperationException("Hierarchical movement requires Development Navigation.");
            var topologies = new SectorTopology[snapshots.Length];
            var builder = new SectorTopologyBuilder(layout);
            using (TopologyMarker.Auto())
                for (int i = 0; i < snapshots.Length; i++)
                    topologies[i] = builder.Build(snapshots[i]);
            Planner = new NavigationPlanner(registry, world, 1, topologies, new NavigationFieldCache());
            Commands.ConfigurePlanner(Planner);
            if(world.CellCount<=10000) Planner.EnableFirstStep(4096);
            Commands.GroupAccepted += AcceptGroup;
            Movement = new MovementSystem(registry, Clock, Planner,
                new NavigationWorkBudget(graphBudget, sectorBudget, publicationBudget, scratchTasks),
                regionalFallbackBudget, subscribeToClock: false, settlementGap: restingClearanceGap);
        }
        else
            Movement = new MovementSystem(registry, Clock, navigation != null ? navigation.Grid : null,
                budget, subscribeToClock: false, sharedDestinations: sharedDestinations,
                settlementGap: restingClearanceGap);
    }

    private void AcceptGroup(int ownerId, System.Collections.Generic.IReadOnlyList<NavigationAssignedSlot> slots, long tick)
        => Planner.AcceptGroup(ownerId, slots, tick);

    private void ProcessTick(long tick)
    {
        Commands.ProcessTick(tick);
        Movement.ProcessTick(tick);
        AfterMovement?.Invoke();
    }

    private void OnDestroy()
    {
        Clock.Ticked -= ProcessTick;
        if (Commands != null) Commands.GroupAccepted -= AcceptGroup;
        Movement?.Dispose();
        Planner?.Dispose();
    }

    private void Update()
    {
        Clock.Advance(Time.deltaTime);
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void OnDrawGizmos()
    {
        if (!Application.isPlaying || !showActiveNavigationField || Planner == null || navigation == null ||
            !Planner.TryGetActiveFieldBounds(debugUnitId, out var bounds, out bool terminal))
            return;
        var grid = navigation.Grid;
        Color previous = Gizmos.color;
        for (int z = bounds.MinZ; z < bounds.MaxZExclusive; z++)
        for (int x = bounds.MinX; x < bounds.MaxXExclusive; x++)
        {
            if (Planner.TryReadField(debugUnitId, x, z, out _, out var direction, terminal) !=
                NavigationRequestState.Ready) continue;
            grid.TryGetCellCenter(x, z, out var center);
            var start = new Vector3(center.X, center.Y + 0.18f, center.Z);
            if (direction == FlowDirection.Terminal)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireSphere(start, grid.CellSize * 0.18f);
                continue;
            }
            if ((int)direction >= 8) continue;
            float angle = (int)direction * Mathf.PI / 4f;
            var forward = new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle));
            var end = start + forward * grid.CellSize * 0.38f;
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(start, end);
            var right = new Vector3(forward.z, 0, -forward.x);
            Gizmos.DrawLine(end, end - (forward + right) * grid.CellSize * 0.12f);
            Gizmos.DrawLine(end, end - (forward - right) * grid.CellSize * 0.12f);
        }
        Gizmos.color = previous;
    }
#endif
}
