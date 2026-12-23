using System.Collections.Generic;
using FantasyRTS.Simulation;
using UnityEngine;

public sealed class UnitPresentation : MonoBehaviour
{
    [SerializeField] private UnitVisual prefab;

    [SerializeField, Min(0.01f)] private float spatialCellSize = UnitRegistry.DefaultCellSize;

    // SimulationDriver can request the registry before this component's Awake.
    private UnitRegistry registry;
    public UnitRegistry Registry => registry ??= new UnitRegistry(spatialCellSize);

    private readonly Dictionary<int, UnitVisual> visuals = new Dictionary<int, UnitVisual>();
    private readonly List<int> removed = new List<int>();

    private SimulationDriver driver;

    private void Awake()
    {
        driver = GetComponent<SimulationDriver>();
    }

    private void LateUpdate()
    {
#if PERF_001
        MovementMetrics.Presentation.Begin();
#endif
        double fraction = driver != null ? driver.Clock.TickFraction : 1.0;
        foreach (var unit in Registry.Units)
        {
            if (!visuals.TryGetValue(unit.UnitId, out var visual) || visual == null)
            {
                visual = Instantiate(prefab, transform);
                visual.Bind(unit.UnitId);
                visuals[unit.UnitId] = visual;
            }

            visual.ApplyPosition(unit.InterpolatePosition(fraction));
        }

        removed.Clear();
        foreach (var pair in visuals)
        {
            if (!Registry.TryGet(pair.Key, out _))
            {
                if (pair.Value != null)
                    Destroy(pair.Value.gameObject);
                removed.Add(pair.Key);
            }
        }

        foreach (int id in removed)
            visuals.Remove(id);
#if PERF_001
        MovementMetrics.Presentation.End();
#endif
    }
}
