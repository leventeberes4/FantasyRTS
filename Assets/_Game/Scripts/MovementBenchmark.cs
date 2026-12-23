#if PERF_001
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FantasyRTS.Simulation;
using Unity.Profiling;
using UnityEngine;
using Position = System.Numerics.Vector3;
using M = FantasyRTS.Simulation.MovementMetrics;

[DefaultExecutionOrder(-500)]
public sealed class MovementBenchmark : MonoBehaviour
{
    private static readonly int[] Counts = { 100, 250, 500, 1000 };
    private static readonly string[] Cases = { "stationary", "open", "obstacle" };
    private SimulationDriver driver;
    private UnitRegistry units;
    private int[] ids = Array.Empty<int>();
    private string output;
    private int scenario = -1;
    private int warmTicks;
    private bool measuring;
    private long started, bytes, peakBytes;
    private ProfilerRecorder allocations;
    private int calibrationFrame;
    private int firstFrame;
#if OPT_004
    private double pathsReadyMs;
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        Application.runInBackground = true;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
        var host = FindFirstObjectByType<SimulationDriver>();
        host.GetComponent<DevelopmentUnitSpawner>().enabled = false;
        host.GetComponent<MoveCommandInput>().enabled = false;
        host.GetComponent<UnitSelection>().enabled = false;
        Camera.main.GetComponent<RtsCamera>().enabled = false;
        host.gameObject.AddComponent<MovementBenchmark>();
    }

    private void Start()
    {
        driver = GetComponent<SimulationDriver>();
        units = GetComponent<UnitPresentation>().Registry;
        output = Path.Combine(Path.GetDirectoryName(Application.dataPath),
            "movement-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv");
        File.WriteAllText(output,
            $"# {Application.unityVersion}, development={UnityEngine.Debug.isDebugBuild}, {SystemInfo.operatingSystem}, " +
            $"{SystemInfo.processorType.Trim()}, {SystemInfo.processorCount} threads, RAM={SystemInfo.systemMemorySize}MB, " +
            $"{SystemInfo.graphicsDeviceName}, VRAM={SystemInfo.graphicsMemorySize}MB, {SystemInfo.graphicsDeviceVersion}, " +
            $"{Screen.width}x{Screen.height}, {Screen.fullScreenMode}, {QualitySettings.names[QualitySettings.GetQualityLevel()]}, " +
            $"vSync={QualitySettings.vSyncCount}, target={Application.targetFrameRate}, Hz={driver.Clock.TickRate}\n" +
            "case,units,frames,ticks,wall_ms,frame_ms,tick_ms,peak_tick_ms,paths,detours,path_total_ms,path_mean_ms," +
            "separation_ms_tick,presentation_ms_frame,managed_bytes,bytes_frame,peak_frame_bytes,active"
#if OPT_004
            + ",budget,p95_tick_ms,p99_tick_ms,paths_ready_ticks,paths_ready_wall_ms,max_pending"
#endif
            + "\n");
        allocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        calibrationFrame = Time.frameCount + 5;
        // Exercise the JIT, route search and renderer before collecting the first row.
        Spawn(10, 24);
        driver.Commands.TrySubmit(new MoveCommand(1, ids, new Position(65, 0, 24)));
        warmTicks = 60;
    }

    private void Spawn(int count, float z)
    {
        foreach (int id in ids)
            units.Remove(id);
        ids = new int[count];
        int width = Mathf.CeilToInt(Mathf.Sqrt(count));
        int rows = (count + width - 1) / width;
        for (int i = 0; i < count; i++)
        {
            int row = i / width;
            int columns = Math.Min(width, count - row * width);
            float x = -65 + (i % width - (columns - 1) * 0.5f) * 1.75f;
            float depth = z + (row - (rows - 1) * 0.5f) * 1.75f;
            ids[i] = units.Register(1, new Position(x, 0, depth), 100, 100);
        }
    }

    private void Update()
    {
        if (Time.frameCount == calibrationFrame)
            GC.KeepAlive(new byte[262144]);
        if (Time.frameCount == calibrationFrame + 1)
        {
            UnityEngine.Debug.Log($"PERF-001 allocation probe: {allocations.LastValue} bytes");
            if (!allocations.Valid || allocations.LastValue < 262144)
            {
                enabled = false;
                Application.Quit(2);
                return;
            }
        }
        if (measuring)
        {
            // LastValue is the previous completed frame, including the first order frame.
            long sample = allocations.LastValue;
            bytes += sample;
            peakBytes = Math.Max(peakBytes, sample);
#if OPT_004
            if (pathsReadyMs == 0 && M.Path.Calls == ids.Length)
                pathsReadyMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
#endif
            if (M.Tick.Calls < 160)
                return;
            Record();
            measuring = false;
        }
        else if (driver.Clock.TickCount < warmTicks)
            return;
        else if (scenario >= 0)
        {
            M.Tick.Reset();
            M.Path.Reset();
            M.Separation.Reset();
            M.Presentation.Reset();
            M.Detours = 0;
#if OPT_001
            PathTrace.Begin(ids.Length, driver.Clock.TickCount);
#endif
            measuring = true;
            firstFrame = Time.frameCount;
            bytes = peakBytes = 0;
#if OPT_004
            pathsReadyMs = 0;
#endif
            started = Stopwatch.GetTimestamp();
            if (scenario % 3 != 0)
                driver.Commands.TrySubmit(new MoveCommand(1, ids, new Position(65, 0, scenario % 3 == 2 ? 24 : -63)));
            return;
        }

#if OPT_001
        scenario = scenario < 0 ? 5 : scenario == 5 ? 11 : 12;
#else
        scenario++;
#endif
        if (scenario == Counts.Length * Cases.Length)
        {
            enabled = false;
#if OPT_001 && !OPT_004
            driver.enabled = false;
            GetComponent<UnitPresentation>().enabled = false;
            gameObject.AddComponent<PathReplay>().Initialize(output, FindFirstObjectByType<DevelopmentNavigation>().Grid);
#else
            Application.Quit();
#endif
            return;
        }
        Spawn(Counts[scenario / 3], scenario % 3 == 2 ? 24 : -63);
        warmTicks = (int)driver.Clock.TickCount + 20;
    }

    private void OnDestroy() => allocations.Dispose();

    private void Record()
    {
        double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        int frames = Time.frameCount - firstFrame;
        int ticks = M.Tick.Calls;
        int active = 0;
        foreach (var unit in units.Units)
            if (unit.Destination.HasValue)
                active++;

        if (units.Count != ids.Length || transform.childCount != ids.Length || active != (scenario % 3 == 0 ? 0 : ids.Length)
            || M.Path.Calls != active || M.Presentation.Calls != frames || (scenario % 3 == 2) != (M.Detours > 0))
            throw new InvalidOperationException($"Unexpected benchmark state in scenario {scenario}");

        string row = string.Format(CultureInfo.InvariantCulture,
            "{0},{1},{2},{3},{4:F3},{5:F5},{6:F5},{7:F5},{8},{9},{10:F5},{11:F6},{12:F5},{13:F5},{14},{15:F2},{16},{17}",
            Cases[scenario % 3], ids.Length, frames, ticks, ms, ms / frames, M.Tick.Milliseconds / ticks,
            M.Tick.PeakMs, M.Path.Calls, M.Detours, M.Path.Milliseconds, M.Path.Milliseconds / Math.Max(1, M.Path.Calls),
            M.Separation.Milliseconds / ticks, M.Presentation.Milliseconds / frames, bytes, (double)bytes / frames,
            peakBytes, active);
#if OPT_004
        if (driver.Movement.PendingRequests != 0 || pathsReadyMs == 0 ||
            PathTrace.LastRequestTick != (ids.Length + driver.Movement.PathfindingBudget - 1) / driver.Movement.PathfindingBudget)
            throw new InvalidOperationException("Unexpected queue completion");
        row += string.Format(CultureInfo.InvariantCulture, ",{0},{1:F5},{2:F5},{3},{4:F3},{5}",
            driver.Movement.PathfindingBudget, M.Tick.Percentile(0.95), M.Tick.Percentile(0.99),
            PathTrace.LastRequestTick, pathsReadyMs, driver.Movement.PeakPendingRequests);
#endif
        File.AppendAllText(output, row + "\n");
    }
}
#endif
