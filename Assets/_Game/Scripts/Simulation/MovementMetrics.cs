#if PERF_001
using System;
using System.Diagnostics;
#if OPT_004
using System.Collections.Generic;
#endif

namespace FantasyRTS.Simulation
{
    // Benchmark player only. All measured work runs on the main thread.
    public sealed class MovementMetrics
    {
        public static readonly MovementMetrics Tick = new MovementMetrics();
        public static readonly MovementMetrics Path = new MovementMetrics();
        public static readonly MovementMetrics Separation = new MovementMetrics();
        public static readonly MovementMetrics Presentation = new MovementMetrics();
        public static int Detours;

        private long started, elapsed;
        public int Calls { get; private set; }
        public double Milliseconds => elapsed * 1000.0 / Stopwatch.Frequency;
        public double PeakMs { get; private set; }
#if OPT_004
        private readonly List<double> samples = new List<double>(256);
        public double Percentile(double percentile)
        {
            samples.Sort();
            return samples[Math.Max(0, (int)Math.Ceiling(samples.Count * percentile) - 1)];
        }
#endif

        public void Reset()
        {
            elapsed = Calls = 0;
            PeakMs = 0;
#if OPT_004
            samples.Clear();
#endif
        }

        public void Begin()
        {
            started = Stopwatch.GetTimestamp();
        }

        public void End()
        {
            long duration = Stopwatch.GetTimestamp() - started;
            elapsed += duration;
            Calls++;
            PeakMs = Math.Max(PeakMs, duration * 1000.0 / Stopwatch.Frequency);
#if OPT_004
            if (ReferenceEquals(this, Tick))
                samples.Add(duration * 1000.0 / Stopwatch.Frequency);
#endif
        }
    }
}
#endif
