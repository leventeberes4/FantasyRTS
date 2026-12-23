#if OPT_001
using System.Collections.Generic;
using System.Numerics;

namespace FantasyRTS.Simulation
{
    // Collect only inputs during the live benchmark. Detailed probes run in isolated replay.
    public static class PathTrace
    {
        public sealed class Request
        {
            public int Unit, Tick, Cells, Adds, Pops, Stale, Points, Crossings, PeakOpen;
            public Vector3 From, To;
            public long Los, Push, Pop, Reconstruct, Total, Bytes;
        }

        public static readonly List<Request[]> Batches = new List<Request[]>();
        public static Request Replay;
        public static int[] Visits;
        private static Request[] batch;
        private static int index;
        private static long start;
        public static int LastRequestTick { get; private set; }

        public static void Begin(int count, long tick)
        {
            batch = new Request[count];
            for (int i = 0; i < count; i++)
                batch[i] = new Request();
            Batches.Add(batch);
            start = tick;
            index = 0;
            LastRequestTick = 0;
        }

        public static void Record(long tick, int unit, Vector3 from, Vector3 to)
        {
            if (batch == null) return;
            var item = batch[index++];
            item.Tick = (int)(tick - start);
            LastRequestTick = item.Tick;
            item.Unit = unit;
            item.From = from;
            item.To = to;
        }
    }
}
#endif
