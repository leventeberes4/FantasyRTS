using FantasyRTS.Simulation;
using System.Collections.Generic;
using UnityEngine;
using Position = System.Numerics.Vector3;

public sealed class DevelopmentNavigation : MonoBehaviour
{
    [SerializeField, Min(1)] private int width = 100;
    [SerializeField, Min(1)] private int depth = 100;
    [SerializeField, Min(0.01f)] private float cellSize = 2f;
    [SerializeField] private Vector3 origin = new Vector3(-100, 0, -100);
    [SerializeField] private bool showGrid;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [SerializeField] private bool showSectorsAndPortals;
    [SerializeField] private bool showHierarchicalRoute;
    [SerializeField] private bool showIntegrationCosts;
    [SerializeField] private bool showFlowDirections;
    [SerializeField] private Vector3 integrationDestination = new Vector3(-65, 0, 24);
    [SerializeField, Min(0)] private int integrationDownstreamCost;
    [SerializeField] private bool integrationGatewayExit;
    [SerializeField] private NavigationDirection integrationExitDirection = NavigationDirection.East;
    [SerializeField] private Vector3 routeStart = new Vector3(-65, 0, 24);
    [SerializeField] private Vector3 routeDestination = new Vector3(65, 0, 24);
    [SerializeField, Min(1)] private int sectorWidth = SectorLayout.DefaultSectorSize;
    [SerializeField, Min(1)] private int sectorDepth = SectorLayout.DefaultSectorSize;
    [SerializeField, Min(0f)] private float portalPreviewRadius = UnitState.DefaultCollisionRadius;
    private NavigationGrid previewGrid;
    private SectorTopology previewTopology;
    private SectorTopologyBuilder previewBuilder;
    private float previewRadius;
    private HierarchicalRoutePlanner routePlanner;
    private List<GatewayTransition> routeSteps;
    private HierarchicalRouteResult routeResult;
    private Vector3 lastRouteStart, lastRouteDestination;
    private bool routeCalculated;
    private NavigationGrid integrationPreviewGrid;
    private NavigationProfileSnapshot integrationSnapshot;
    private IntegrationFieldBuilder integrationBuilder;
    private IntegrationField integrationField;
    private float integrationRadius;
    private Vector3 lastIntegrationDestination;
    private int lastDownstreamCost;
    private bool integrationCalculated;
    private readonly IntegrationSeed[] integrationSeeds = new IntegrationSeed[1];
    private FlowFieldBuilder flowBuilder;
    private FlowField flowField;
    private readonly GatewayExit[] flowExits = new GatewayExit[1];
    private bool lastGatewayExit;
    private NavigationDirection lastExitDirection;
#endif

    public NavigationGrid Grid { get; private set; }

    public void UseBattlefield(NavigationGrid grid)
    {
        Grid = grid;
        showGrid = false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        showSectorsAndPortals = showHierarchicalRoute = showIntegrationCosts = showFlowDirections = false;
#endif
        foreach (Transform child in transform) child.gameObject.SetActive(false);
    }

    private void Awake()
    {
        Grid = BuildGrid();
    }

    private NavigationGrid BuildGrid()
    {
        var grid = new NavigationGrid(width, depth, cellSize, ToPosition(origin));
        foreach (var obstacle in GetComponentsInChildren<BoxCollider>())
        {
            var bounds = obstacle.bounds;
            grid.BlockRectangle(ToPosition(bounds.min), ToPosition(bounds.max));
        }
        return grid;
    }

    private static Position ToPosition(Vector3 point) => new Position(point.x, point.y, point.z);

    private void OnDrawGizmos()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (!showGrid && !showSectorsAndPortals && !showHierarchicalRoute && !showIntegrationCosts && !showFlowDirections)
#else
        if (!showGrid)
#endif
            return;

        var grid = Application.isPlaying ? Grid : BuildGrid();
        if (grid == null)
            return;

        Color previous = Gizmos.color;
        var corner = new Vector3(grid.Origin.X, grid.Origin.Y + 0.05f, grid.Origin.Z);
        Vector3 across = Vector3.right * grid.CellSize;
        Vector3 forward = Vector3.forward * grid.CellSize;
        if (showGrid)
        {
            Gizmos.color = new Color(0.4f, 1f, 0.7f, 0.45f);
            for (int x = 0; x <= grid.Width; x++)
                Gizmos.DrawLine(corner + x * across, corner + x * across + grid.Depth * forward);
            for (int z = 0; z <= grid.Depth; z++)
                Gizmos.DrawLine(corner + z * forward, corner + z * forward + grid.Width * across);

            Gizmos.color = new Color(1f, 0.3f, 0.1f, 0.65f);
            for (int z = 0; z < grid.Depth; z++)
                for (int x = 0; x < grid.Width; x++)
                    if (!grid.IsWalkable(x, z))
                        Gizmos.DrawCube(corner + (x + 0.5f) * across + (z + 0.5f) * forward,
                            new Vector3(grid.CellSize, 0.02f, grid.CellSize));
        }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (showSectorsAndPortals || showHierarchicalRoute)
            EnsureTopology(grid);
        if (showSectorsAndPortals)
            DrawTopology(grid, corner, across, forward);
        if (showHierarchicalRoute)
            DrawRoute(grid, corner, across, forward);
        if (showIntegrationCosts || showFlowDirections)
            DrawIntegrationCosts(grid, corner, across, forward);
#endif
        Gizmos.color = previous;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    private void DrawIntegrationCosts(NavigationGrid grid, Vector3 corner, Vector3 across, Vector3 forward)
    {
        int sx = Mathf.Max(1, sectorWidth), sz = Mathf.Max(1, sectorDepth);
        float radius = Mathf.Max(0, portalPreviewRadius);
        bool differentLayout = integrationField == null || integrationField.Layout.Width != grid.Width ||
            integrationField.Layout.Depth != grid.Depth || integrationField.Layout.SectorWidth != sx ||
            integrationField.Layout.SectorDepth != sz;
        if (differentLayout)
        {
            var layout = new SectorLayout(grid.Width, grid.Depth, sx, sz);
            integrationBuilder = new IntegrationFieldBuilder(layout);
            integrationField = new IntegrationField(layout);
            flowBuilder = new FlowFieldBuilder(layout);
            flowField = new FlowField(layout);
            integrationCalculated = false;
        }
        if (integrationSnapshot == null || integrationRadius != radius || !SameGrid(integrationPreviewGrid, grid))
        {
            var world = new NavigationWorld(grid, new[] { new MovementProfile(0, radius, MovementProfile.LandTerrain) });
            integrationSnapshot = world.BuildProfileSnapshot(0);
            integrationPreviewGrid = grid;
            integrationRadius = radius;
            integrationCalculated = false;
        }

        corner.y += 0.1f;
        var marker = new Vector3(integrationDestination.x, corner.y, integrationDestination.z);
        if (!integrationSnapshot.TryWorldToCell(ToPosition(integrationDestination), out int x, out int z))
        {
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(marker, grid.CellSize * 0.3f);
#if UNITY_EDITOR
            UnityEditor.Handles.Label(marker, "Integration destination outside grid");
#endif
            return;
        }

        int downstream = Mathf.Max(0, integrationDownstreamCost);
        integrationField.Layout.TryGetSectorId(x, z, out int sector);
        if (!integrationCalculated || integrationDestination != lastIntegrationDestination || downstream != lastDownstreamCost ||
            lastGatewayExit != integrationGatewayExit || lastExitDirection != integrationExitDirection)
        {
            if (integrationGatewayExit)
            {
                flowExits[0] = new GatewayExit(x, z, integrationExitDirection, (uint)downstream);
                if (!flowExits[0].TryGetSeed(integrationSnapshot, integrationField.Layout.GetSector(sector),
                    out integrationSeeds[0]))
                {
                    Gizmos.color = Color.red;
                    Gizmos.DrawWireSphere(marker, grid.CellSize * 0.3f);
#if UNITY_EDITOR
                    UnityEditor.Handles.Label(marker, "Choose a valid cardinal sector exit");
#endif
                    integrationCalculated = false;
                    return;
                }
            }
            else
                integrationSeeds[0] = new IntegrationSeed(x, z, (uint)downstream);

            integrationBuilder.Build(integrationSnapshot, sector, integrationSeeds, integrationField);
            lastIntegrationDestination = integrationDestination;
            lastDownstreamCost = downstream;
            lastGatewayExit = integrationGatewayExit;
            lastExitDirection = integrationExitDirection;
            integrationCalculated = true;
        }

        var bounds = integrationField.Bounds;
        if (showFlowDirections)
        {
            if (integrationGatewayExit || downstream == 0)
            {
                if (!flowField.Matches(integrationField))
                    flowBuilder.Build(integrationField,
                        integrationGatewayExit ? flowExits : System.Array.Empty<GatewayExit>(), flowField);
                DrawFlowDirections(corner + Vector3.up * 0.15f, across, forward, grid.CellSize);
            }
#if UNITY_EDITOR
            else
                UnityEditor.Handles.Label(marker, "Flow requires a zero-cost destination or a valid gateway exit");
#endif
        }

        if (!showIntegrationCosts) return;
        uint max = 0;
        for (int row = bounds.MinZ; row < bounds.MaxZExclusive; row++)
        for (int col = bounds.MinX; col < bounds.MaxXExclusive; col++)
        {
            uint cost = integrationField.GetCost(col, row);
            if (cost != IntegrationField.Unreachable) max = System.Math.Max(max, cost);
        }
        for (int row = bounds.MinZ; row < bounds.MaxZExclusive; row++)
        for (int col = bounds.MinX; col < bounds.MaxXExclusive; col++)
        {
            uint cost = integrationField.GetCost(col, row);
            var center = corner + (col + 0.5f) * across + (row + 0.5f) * forward;
            Gizmos.color = cost == IntegrationField.Unreachable ? new Color(0.7f, 0.15f, 0.15f, 0.5f) :
                Color.Lerp(new Color(0.1f, 0.8f, 0.3f, 0.45f), new Color(1f, 0.7f, 0.1f, 0.45f),
                    max == 0 ? 0f : (float)cost / max);
            Gizmos.DrawCube(center, new Vector3(grid.CellSize * 0.94f, 0.02f, grid.CellSize * 0.94f));
#if UNITY_EDITOR
            UnityEditor.Handles.Label(center, cost == IntegrationField.Unreachable ? "∞" : cost.ToString());
#endif
        }
        Gizmos.color = integrationField.GetCost(x, z) == IntegrationField.Unreachable ? Color.red : Color.cyan;
        Gizmos.DrawWireSphere(marker + Vector3.up * 0.1f, grid.CellSize * 0.35f);
    }

    private void DrawFlowDirections(Vector3 corner, Vector3 across, Vector3 forward, float size)
    {
        var bounds = flowField.Bounds;
        for (int z = bounds.MinZ; z < bounds.MaxZExclusive; z++)
        for (int x = bounds.MinX; x < bounds.MaxXExclusive; x++)
        {
            var center = corner + (x + 0.5f) * across + (z + 0.5f) * forward;
            var direction = flowField.GetDirection(x, z);
            if (direction == FlowDirection.Terminal)
            {
                Gizmos.color = Color.cyan;
                Gizmos.DrawWireSphere(center, size * 0.2f);
            }
            else if (flowField.TryGetNextCell(x, z, out int nx, out int nz))
            {
                bool crossing = !bounds.Contains(nx, nz);
                Gizmos.color = crossing ? Color.yellow : Color.green;
                var heading = ((nx - x) * across + (nz - z) * forward).normalized;
                var perpendicular = Vector3.Cross(Vector3.up, heading);
                var tip = center + heading * size * 0.38f;
                var tail = center - heading * size * 0.24f;
                Gizmos.DrawLine(tail, tip);
                Gizmos.DrawLine(tip, tip - heading * size * 0.2f + perpendicular * size * 0.12f);
                Gizmos.DrawLine(tip, tip - heading * size * 0.2f - perpendicular * size * 0.12f);
            }
            else
            {
                Gizmos.color = new Color(0.8f, 0.2f, 0.2f, 0.6f);
                Gizmos.DrawLine(center - across * 0.12f - forward * 0.12f, center + across * 0.12f + forward * 0.12f);
                Gizmos.DrawLine(center - across * 0.12f + forward * 0.12f, center + across * 0.12f - forward * 0.12f);
            }
        }
    }

    private void EnsureTopology(NavigationGrid grid)
    {
        int sx = Mathf.Max(1, sectorWidth), sz = Mathf.Max(1, sectorDepth);
        float radius = Mathf.Max(0, portalPreviewRadius);
        bool differentLayout = previewTopology == null || previewTopology.Layout.Width != grid.Width ||
            previewTopology.Layout.Depth != grid.Depth || previewTopology.Layout.SectorWidth != sx ||
            previewTopology.Layout.SectorDepth != sz;
        if (differentLayout || previewRadius != radius || !SameGrid(previewGrid, grid))
        {
            if (differentLayout)
                previewBuilder = new SectorTopologyBuilder(new SectorLayout(grid.Width, grid.Depth, sx, sz));
            var world = new NavigationWorld(grid, new[] { new MovementProfile(0, radius, MovementProfile.LandTerrain) });
            previewTopology = previewBuilder.Build(world.BuildProfileSnapshot(0));
            previewGrid = grid;
            previewRadius = radius;
            routePlanner = null;
            routeCalculated = false;
        }
    }

    private void DrawTopology(NavigationGrid grid, Vector3 corner, Vector3 across, Vector3 forward)
    {
        corner.y += 0.05f;
        Gizmos.color = new Color(0.1f, 0.65f, 1f, 0.9f);
        for (int id = 0; id < previewTopology.SectorCount; id++)
        {
            var bounds = previewTopology.GetSector(id).Bounds;
            var center = corner + (bounds.MinX + bounds.Width * 0.5f) * across +
                (bounds.MinZ + bounds.Depth * 0.5f) * forward;
            Gizmos.DrawWireCube(center, new Vector3(bounds.Width * grid.CellSize, 0.02f, bounds.Depth * grid.CellSize));
        }

        Gizmos.color = new Color(1f, 0.8f, 0.1f);
        for (int i = 0; i < previewTopology.PairCount; i++)
        {
            var pair = previewTopology.GetPair(i);
            Vector3 a = corner + (pair.ACell % grid.Width + 0.5f) * across +
                (pair.ACell / grid.Width + 0.5f) * forward;
            Vector3 b = corner + (pair.BCell % grid.Width + 0.5f) * across +
                (pair.BCell / grid.Width + 0.5f) * forward;
            Gizmos.DrawLine(a, b);
            Gizmos.DrawSphere((a + b) * 0.5f, grid.CellSize * 0.08f);
        }
    }

    private void DrawRoute(NavigationGrid grid, Vector3 corner, Vector3 across, Vector3 forward)
    {
        if (routePlanner == null)
        {
            routePlanner = new HierarchicalRoutePlanner(previewTopology);
            routeSteps = new List<GatewayTransition>(routePlanner.MaxTransitions);
        }
        if (!routeCalculated || routeStart != lastRouteStart || routeDestination != lastRouteDestination)
        {
            routeResult = routePlanner.FindRoute(previewTopology.Snapshot,
                ToPosition(routeStart), ToPosition(routeDestination), routeSteps);
            lastRouteStart = routeStart;
            lastRouteDestination = routeDestination;
            routeCalculated = true;
        }

        corner.y += 0.25f;
        var start = new Vector3(routeStart.x, corner.y, routeStart.z);
        var destination = new Vector3(routeDestination.x, corner.y, routeDestination.z);
        Gizmos.color = Color.cyan;
        Gizmos.DrawSphere(start, grid.CellSize * 0.3f);
        Gizmos.color = routeResult.Reachable ? Color.green : Color.red;
        Gizmos.DrawWireSphere(destination, grid.CellSize * 0.4f);
        if (routeResult.Reachable)
        {
            foreach (var step in routeSteps)
            {
                var a = CellCenter(step.FromCell);
                var b = CellCenter(step.ToCell);
                Gizmos.color = step.Kind == SectorEdgeKind.CrossSector ? Color.green : new Color(1f, 0.65f, 0.1f);
                Gizmos.DrawLine(a, b);
                if (step.ToGateway >= 0)
                    Gizmos.DrawSphere(b, grid.CellSize * 0.15f);
            }
        }
        else
        {
            Gizmos.DrawLine(destination - across * 0.25f - forward * 0.25f,
                destination + across * 0.25f + forward * 0.25f);
            Gizmos.DrawLine(destination - across * 0.25f + forward * 0.25f,
                destination + across * 0.25f - forward * 0.25f);
        }
#if UNITY_EDITOR
        UnityEditor.Handles.Label(start, "Route start");
        UnityEditor.Handles.Label(destination, routeResult.Reachable
            ? $"Reachable | cost {routeResult.Cost}, {routeSteps.Count} links"
            : routeResult.Status.ToString());
#endif

        Vector3 CellCenter(int cell) => corner + (cell % grid.Width + 0.5f) * across +
            (cell / grid.Width + 0.5f) * forward;
    }

    private static bool SameGrid(NavigationGrid a, NavigationGrid b)
    {
        if (a == null || a.Width != b.Width || a.Depth != b.Depth ||
            a.Origin != b.Origin || a.CellSize != b.CellSize)
            return false;
        if (ReferenceEquals(a, b)) return true;
        for (int z = 0; z < a.Depth; z++)
        for (int x = 0; x < a.Width; x++)
            if (a.IsWalkable(x, z) != b.IsWalkable(x, z)) return false;
        return true;
    }
#endif
}
