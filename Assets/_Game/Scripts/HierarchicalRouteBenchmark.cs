#if NAV_004C
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using FantasyRTS.Simulation;
using Unity.Profiling;
using UnityEngine;
using Point = System.Numerics.Vector3;

public sealed class HierarchicalRouteBenchmark : MonoBehaviour
{
    private const int Repetitions = 100;
    private static readonly string[] Names = { "same_sector", "open_field", "obstacle", "reverse", "local_detour", "blocked_goal" };
    private static readonly Point[] Starts =
    {
        new Point(-65,0,-65), new Point(-65,0,-63), new Point(-65,0,24), new Point(65,0,24),
        new Point(-45,0,22), new Point(-65,0,24)
    };
    private static readonly Point[] Goals =
    {
        new Point(-55,0,-55), new Point(65,0,-63), new Point(65,0,24), new Point(-65,0,24),
        new Point(-20,0,22), new Point(-32,0,22)
    };

    private readonly SectorTopology[] topologies = new SectorTopology[2];
    private readonly HierarchicalRoutePlanner[] planners = new HierarchicalRoutePlanner[2];
    private readonly List<GatewayTransition>[] paths = new List<GatewayTransition>[2];
    private readonly Sample[] samples = new Sample[2 * Names.Length * Repetitions];
    private ProfilerRecorder gc;
    private int index, frame;
    private bool pending;
    private long controlBytes;
    private string prefix;

    private struct Sample
    {
        public HierarchicalRouteResult Result;
        public long Duration, Bytes, ControlBytes;
        public int Transitions;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        Application.runInBackground = true;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        var host = FindFirstObjectByType<SimulationDriver>().gameObject;
        host.GetComponent<DevelopmentUnitSpawner>().enabled = false;
        host.GetComponent<SimulationDriver>().enabled = false;
        host.GetComponent<UnitPresentation>().enabled = false;
        host.GetComponent<UnitSelection>().enabled = false;
        host.GetComponent<MoveCommandInput>().enabled = false;
        Camera.main.GetComponent<RtsCamera>().enabled = false;
        host.AddComponent<HierarchicalRouteBenchmark>();
    }

    private void Start()
    {
        var grid = FindFirstObjectByType<DevelopmentNavigation>().Grid;
        var world = new NavigationWorld(grid, new[] { MovementProfile.DefaultLand, new MovementProfile(1, 1.5f, 1) });
        var builder = new SectorTopologyBuilder(new SectorLayout(grid.Width, grid.Depth));
        prefix = Path.Combine(Path.GetDirectoryName(Application.dataPath), "hierarchy-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        using (var file = File.CreateText(prefix + "-graph.csv"))
        {
            file.WriteLine($"# {Application.unityVersion}, {SystemInfo.processorType.Trim()}, {SystemInfo.graphicsDeviceName}, {SystemInfo.operatingSystem}, {Screen.width}x{Screen.height}");
            file.WriteLine("profile,radius,sectors,portals,pairs,gateways,edges,graphPayloadBytes,profilePayloadBytes,build_ms");
            for (int p = 0; p < topologies.Length; p++)
            {
                var snapshot = world.BuildProfileSnapshot(p);
                long started = Stopwatch.GetTimestamp();
                var t = builder.Build(snapshot);
                double buildMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
                topologies[p] = t;
                planners[p] = new HierarchicalRoutePlanner(t);
                paths[p] = new List<GatewayTransition>(planners[p].MaxTransitions);
                long bytes = (long)t.SectorCount * Marshal.SizeOf<SectorDescriptor>() +
                    (long)t.PortalCount * Marshal.SizeOf<SectorPortal>() +
                    (long)t.PairCount * Marshal.SizeOf<GatewayPair>() +
                    (long)t.GatewayCount * Marshal.SizeOf<GatewayNode>() +
                    2L * t.EdgeCount * Marshal.SizeOf<SectorGraphEdge>() +
                    2L * grid.Width * grid.Depth * sizeof(int);
                file.WriteLine(FormattableString.Invariant($"{p},{snapshot.Profile.Radius},{t.SectorCount},{t.PortalCount},{t.PairCount},{t.GatewayCount},{t.EdgeCount},{bytes},{6L * grid.Width * grid.Depth},{buildMs:F3}"));
                for (int s = 0; s < Names.Length; s++)
                    planners[p].FindRoute(snapshot, Starts[s], Goals[s], paths[p]);
            }
        }
        gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
    }

    private void Update()
    {
        frame++;
        if (frame < 10) return;
        if (frame == 10)
        {
            GC.KeepAlive(new byte[262144]);
            return;
        }
        if (frame == 11)
        {
            UnityEngine.Debug.Log($"NAV-004C allocation probe: {gc.LastValue} bytes");
            if (!gc.Valid || gc.LastValue < 262144)
            {
                Application.Quit(2);
                enabled = false;
            }
            return;
        }
        if (frame < 16) return;

        if (pending)
        {
            samples[index].Bytes = gc.LastValue;
            index++;
            pending = false;
            if (index == samples.Length)
            {
                WriteResults();
                enabled = false;
                Application.Quit();
            }
            return; // idle control frame, measured by next Update
        }

        controlBytes = gc.LastValue;
        int profile = index / (Names.Length * Repetitions);
        int scenario = index / Repetitions % Names.Length;
        long start = Stopwatch.GetTimestamp();
        var result = planners[profile].FindRoute(topologies[profile].Snapshot, Starts[scenario], Goals[scenario], paths[profile]);
        samples[index] = new Sample
        {
            Result = result, Duration = Stopwatch.GetTimestamp() - start,
            ControlBytes = controlBytes, Transitions = paths[profile].Count
        };
        pending = true;
    }

    private void WriteResults()
    {
        using (var file = File.CreateText(prefix + "-requests.csv"))
        {
            file.WriteLine("profile,scenario,iteration,status,cost,transitions,nodes,edges,search_us,frame_bytes,control_bytes");
            for (int i = 0; i < samples.Length; i++)
            {
                var s = samples[i];
                int profile = i / (Names.Length * Repetitions), scenario = i / Repetitions % Names.Length;
                file.WriteLine(FormattableString.Invariant($"{profile},{Names[scenario]},{i % Repetitions + 1},{s.Result.Status},{s.Result.Cost},{s.Transitions},{s.Result.NodesVisited},{s.Result.EdgesVisited},{s.Duration * 1000000.0 / Stopwatch.Frequency:F3},{s.Bytes},{s.ControlBytes}"));
            }
        }
    }

    private void OnDestroy() => gc.Dispose();
}
#endif
