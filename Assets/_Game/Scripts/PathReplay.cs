#if OPT_001
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using FantasyRTS.Simulation;
using Unity.Profiling;
using UnityEngine;
using Point = System.Numerics.Vector3;
using Request = FantasyRTS.Simulation.PathTrace.Request;

// Runs only after the two standalone timing windows. No gameplay objects are moved here.
public sealed class PathReplay : MonoBehaviour
{
    private static readonly ProfilerMarker Search = new ProfilerMarker("OPT-001.TryFindPath");
    private static readonly ProfilerMarker Storage = new ProfilerMarker("OPT-001.CollectionProbe");
    private static readonly ProfilerMarker QueueCopy = new ProfilerMarker("OPT-001.RouteCopy");
    private enum Phase { Control, Search, Dictionaries, Frontier, Waypoints, Routes, Timer, End }
    private readonly long[] samples = new long[(int)Phase.End];
    private ProfilerRecorder gc;
    private GridPathfinder finder;
    private NavigationGrid grid;
    private string prefix;
    private int batch, index;
    private Phase phase;
    private bool pending;
    private Request[] requests;
    private List<Point>[] paths;
    private int skip;
    private long timerTicks;

    public void Initialize(string output, NavigationGrid map)
    {
        prefix = Path.ChangeExtension(output, null);
        grid = map;
        finder = new GridPathfinder(grid);
        gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        File.WriteAllText(prefix + "-requests.csv",
            "units,tick,id,x,z,gx,gz,startCell,endCell,points,cells,adds,pops,stale,peakOpen,crossings,frameBytes,total,los,push,pop,reconstruct\n");
        File.WriteAllText(prefix + "-storage.csv",
            "units,control,dictionaries,frontier,waypoints,routes,uniqueVisits,maxVisits,timerTicks,frequency\n");
        BeginBatch();
    }

    private void BeginBatch()
    {
        requests = PathTrace.Batches[batch];
        paths = new List<Point>[requests.Length];
        PathTrace.Visits = new int[grid.Width * grid.Depth];
        phase = Phase.Control;
        index = 0;
        skip = 4;
    }

    private void Update()
    {
        if (skip-- > 0) return;
        if (pending)
        {
            long bytes = gc.LastValue;
            if (phase == Phase.Search)
                requests[index].Bytes = bytes;
            else
                samples[(int)phase] = bytes;
            if (phase != Phase.Search || ++index == requests.Length)
                phase++;
            pending = false;
        }
        if (phase == Phase.End)
        {
            WriteBatch();
            if (++batch < PathTrace.Batches.Count)
                BeginBatch();
            else
            {
                enabled = false;
                Application.Quit();
            }
            return;
        }

        pending = true;
        if (phase == Phase.Control) return;
        if (phase == Phase.Search)
        {
            // One production search per rendered frame isolates its allocation counter.
            var r = requests[index];
            PathTrace.Replay = r;
            using (Search.Auto())
            {
                long start = Stopwatch.GetTimestamp();
                bool found = finder.TryFindPath(r.From, r.To, out paths[index]);
                r.Total = Stopwatch.GetTimestamp() - start;
                if (!found) throw new InvalidOperationException("Replay route missing");
            }
            r.Points = paths[index].Count;
            PathTrace.Replay = null;
            return;
        }
        if (phase == Phase.Timer)
        {
            timerTicks = 0;
            for (int i = 0; i < 100000; i++)
            {
                long start = Stopwatch.GetTimestamp();
                timerTicks += Stopwatch.GetTimestamp() - start;
            }
            return;
        }

        // Isolate storage costs by reproducing the observed element counts with the same
        // collection types and default capacities. Synthetic keys are not a CPU benchmark.
        using (Storage.Auto())
        for (int i = 0; i < requests.Length; i++)
        {
            var r = requests[i];
            if (phase == Phase.Dictionaries && r.Cells > 0)
            {
                var costs = new Dictionary<int, int>();
                var parents = new Dictionary<int, int>();
                for (int j = 0; j < r.Cells; j++)
                {
                    costs[j] = j;
                    if (j != 0) parents[j] = j;
                }
            }
            if (phase == Phase.Frontier && r.Adds > 0)
            {
                var open = new SortedSet<(int, int, int)>();
                for (int j = 0; j < r.Adds; j++) open.Add((j, j, j));
                for (int j = 0; j < r.Pops; j++) open.Remove(open.Min);
            }
            if (phase == Phase.Waypoints)
            {
                var list = new List<Point>();
                for (int j = 0; j < r.Points; j++) list.Add(paths[i][j]);
                if (list.Count > 1) list.Reverse();
            }
            if (phase == Phase.Routes)
                using (QueueCopy.Auto())
                    GC.KeepAlive(new Queue<Point>(paths[i]));
        }
    }

    private int Cell(Point p)
    {
        grid.TryWorldToCell(p, out int x, out int z);
        return z * grid.Width + x;
    }

    private void WriteBatch()
    {
        using (var file = File.AppendText(prefix + "-requests.csv"))
            foreach (var r in requests)
                file.WriteLine(FormattableString.Invariant($"{requests.Length},{r.Tick},{r.Unit},{r.From.X},{r.From.Z},{r.To.X},{r.To.Z},{Cell(r.From)},{Cell(r.To)},{r.Points},{r.Cells},{r.Adds},{r.Pops},{r.Stale},{r.PeakOpen},{r.Crossings},{r.Bytes},{r.Total},{r.Los},{r.Push},{r.Pop},{r.Reconstruct}"));
        File.AppendAllText(prefix + "-storage.csv", string.Format(CultureInfo.InvariantCulture,
            "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9}\n", requests.Length, samples[0], samples[2],
            samples[3], samples[4], samples[5], PathTrace.Visits.Count(n => n > 0), PathTrace.Visits.Max(),
            timerTicks, Stopwatch.Frequency));
    }

    private void OnDestroy() => gc.Dispose();
}
#endif
