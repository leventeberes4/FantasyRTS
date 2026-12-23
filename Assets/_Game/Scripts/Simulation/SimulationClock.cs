using System;

namespace FantasyRTS.Simulation
{
    public sealed class SimulationClock
    {
        public const int DefaultTickRate = 20;

        public int TickRate { get; }
        public long TickCount { get; private set; }
        public event Action<long> Ticked;

        // Tick boundary rounding can leave a tiny negative remainder.
        public double TickFraction => Math.Max(0.0, fractionalTicks);

        private double fractionalTicks;

        public SimulationClock(int tickRate = DefaultTickRate)
        {
            if (tickRate <= 0)
                throw new ArgumentOutOfRangeException(nameof(tickRate));

            TickRate = tickRate;
        }

        /// <summary>Advance by elapsed seconds and notify subscribers once per complete tick.</summary>
        public void Advance(double elapsedSeconds)
        {
            if (elapsedSeconds < 0 || double.IsNaN(elapsedSeconds) || double.IsInfinity(elapsedSeconds))
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));

            double total = fractionalTicks + elapsedSeconds * TickRate;
            // Carry rounding error forward when a frame ends just short of a tick boundary.
            long wholeTicks = checked((long)Math.Floor(total + 1e-10));
            long endTick = checked(TickCount + wholeTicks);
            fractionalTicks = total - wholeTicks;

            while (TickCount < endTick)
            {
                if (Ticked == null)
                {
                    TickCount = endTick;
                    break;
                }

                TickCount++;
#if PERF_001
                MovementMetrics.Tick.Begin();
#endif
                Ticked?.Invoke(TickCount);
#if PERF_001
                MovementMetrics.Tick.End();
#endif
            }
        }
    }
}
