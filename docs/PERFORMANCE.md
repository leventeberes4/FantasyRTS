# PERF-001 · Movement benchmark

**The biggest hitch was group pathfinding.** The 1,000-unit obstacle order took 122.13 ms in route searches on a 124.75 ms tick. Average frame time was 1.376 ms across that case. The average hides a single tick lasting about 2.5 simulation intervals.

[Raw player CSV](PERF-001.csv) · 21 December 2026, 00:30 Budapest time · 12 cases · 160 ticks per case.

## Results

All times below are milliseconds except the mean per search (µs). Path total is the sum for the single group order. Every moving case issued one search per unit, including straight-line checks. Stationary cases issued none.

| Units | Scenario | Mean frame | Mean tick | Peak tick | Path total | µs/search | Detours |
|---:|---|---:|---:|---:|---:|---:|---:|
| 100 | stationary | 0.642 | 0.144 | 0.23 | 0.00 | — | 0 |
| 100 | open | 0.673 | 0.201 | 0.34 | 0.11 | 1.08 | 0 |
| 100 | obstacle | 0.698 | 0.518 | 32.61 | 32.34 | 323.44 | 100 |
| 250 | stationary | 0.754 | 0.447 | 0.97 | 0.00 | — | 0 |
| 250 | open | 0.812 | 0.547 | 1.23 | 0.25 | 1.02 | 0 |
| 250 | obstacle | 0.790 | 1.216 | 60.63 | 59.44 | 237.76 | 224 |
| 500 | stationary | 0.864 | 0.858 | 1.43 | 0.00 | — | 0 |
| 500 | open | 0.959 | 1.061 | 1.73 | 0.51 | 1.01 | 0 |
| 500 | obstacle | 1.000 | 2.158 | 88.56 | 85.27 | 170.54 | 322 |
| 1000 | stationary | 1.167 | 1.745 | 2.99 | 0.00 | — | 0 |
| 1000 | open | 1.335 | 2.176 | 3.84 | 1.20 | 1.20 | 0 |
| 1000 | obstacle | 1.376 | 3.799 | 124.75 | 122.13 | 122.13 | 448 |

| Units | Scenario | Separation ms/tick | Presentation ms/frame | Managed B/frame | Total MiB | Peak KiB/frame |
|---:|---|---:|---:|---:|---:|---:|
| 100 | stationary | 0.135 | 0.024 | 98 | 1.17 | 0.3 |
| 100 | open | 0.147 | 0.027 | 103 | 1.17 | 44.2 |
| 100 | obstacle | 0.241 | 0.028 | 790 | 8.63 | 7709.3 |
| 250 | stationary | 0.429 | 0.057 | 99 | 1.00 | 0.3 |
| 250 | open | 0.422 | 0.065 | 109 | 1.03 | 80.0 |
| 250 | obstacle | 0.675 | 0.062 | 1697 | 16.39 | 15776.1 |
| 500 | stationary | 0.826 | 0.105 | 99 | 0.88 | 0.3 |
| 500 | open | 0.831 | 0.118 | 122 | 0.97 | 161.1 |
| 500 | obstacle | 1.318 | 0.127 | 3026 | 23.08 | 22826.1 |
| 1000 | stationary | 1.682 | 0.216 | 100 | 0.66 | 0.3 |
| 1000 | open | 1.726 | 0.252 | 163 | 0.93 | 324.3 |
| 1000 | obstacle | 2.512 | 0.245 | 5746 | 31.88 | 32021.7 |

## Where time and allocations went

- **Order processing spike.** Obstacle orders exceeded the 50 ms tick interval at 250, 500 and 1,000 units. At 1,000 units, the first tick's searches accounted for about 98% of peak tick time. The open-field order spent 1.20 ms on 1,000 direct checks. The share of units requiring detours fell as the formation widened, so mean time per search mixes different workloads.
- **Recurring simulation work.** At 1,000 units, separation accounted for 96% of stationary tick time and 79% of open-field tick time. In the obstacle case it averaged 2.512 ms per tick, versus 3.036 ms for the whole tick after subtracting the amortized search time. This measurement includes neighbor lookup, correction calculations and grid checks.
- **Per-frame work.** At 1,000 units presentation took 0.216–0.252 ms every frame. At the uncapped frame rate that adds up to more elapsed CPU time over the run than the 20 Hz simulation. The remaining frame time was not individually attributed.
- **Allocation concentration.** In the 1,000-unit obstacle case, one frame allocated 31.27 MiB of the 31.88 MiB total. The corresponding open-field peak was 324.3 KiB. These frame counters cannot establish which individual methods allocated the memory.
- **Validation.** The player exited successfully. The warm-up probe recorded 262,272 bytes for a 262,144-byte allocation. An earlier diagnostic run returned zero from the Mono per-thread allocation API even during searches. That run was excluded from both tables and the CSV.

## Machine and build

| Setting | Recorded value |
|---|---|
| OS | Windows 11 x64, build 26200 |
| CPU | AMD Ryzen 5 5600X, 6 cores, 12 logical processors |
| Memory | 16,309 MB system RAM reported by Unity |
| GPU | NVIDIA GeForce RTX 3050, 8,042 MB reported VRAM, driver 32.0.16.1088 |
| Player | Unity 6000.2.12f1, Windows x64, Mono, standalone Development Build |
| Rendering | URP, PC quality, Direct3D 12 feature level 12.1, 1280 × 720 windowed |
| Timing | 20 Hz simulation, VSync off, uncapped rendering, no attached profiler or deep profiling |

This is a single instrumented run on one workstation with the Unity Editor also open. Treat small differences between cases as run-to-run noise until repeated. The timing probes add overhead. Frame time includes work beyond the measured systems, so these results do not isolate GPU time or predict release-build throughput.

## Reproduce the run

1. Open the project in Unity 6000.2.12f1 with Windows Build Support, Windows x64 active and the Mono scripting backend.
2. Choose **Tools → Benchmarks → Build PERF-001**. This builds only `Assets/_Game/Scenes/Development.unity` with `BuildOptions.Development` and the extra build define `PERF_001`. The timing probes and automatic runner compile only with this define.
3. From the project root, launch the standalone player in PowerShell. Keep the window visible and avoid competing work until it exits.

   ```powershell
   .\Builds\PERF-001\MovementBenchmark.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$PWD\Builds\PERF-001\player.log"
   ```

4. Read the new `Builds/PERF-001/movement-<UTC timestamp>.csv`. The first line describes the machine and player. Check that there are 12 data rows and inspect the player log for exceptions. Repeat the launch for independent runs. The benchmark overrides the game's 60 FPS cap and disables VSync only in this player.

## Workloads

The player renders the Development scene from the fixed overview. It disables the development spawner and interactive camera, selection and order input. The runner registers friendly units, submits one group order through the production queue for moving cases, and leaves the clock, movement, separation, navigation, interpolation and capsule rendering active.

Units start in centered rows at X = −65, with 1.75-unit spacing and a centered partial final row. The number of columns is the ceiling of the square root of the group size. Units use speed 5 and radius 0.5. The spatial grid uses 10-unit cells and the navigation grid uses 2-unit cells.

| Case | Start center (X, Z) | Order center (X, Z) |
|---|---|---|
| Stationary | (−65, −63) | None |
| Open field | (−65, −63) | (65, −63) |
| Obstacles | (−65, 24) | (65, 24) |

After a 60-tick warm-up with ten units on the obstacle course, the player runs the three cases in table order for each of 100, 250, 500 and 1,000 units. Each case waits 20 ticks after spawning, then measures complete frames covering at least 160 ticks (about eight simulated seconds at 20 Hz). Moving cases include initial route planning and early travel. They end before arrival. The obstacle lane crosses two obstacles, but outer rows can have clear paths. The detour count records searches returning more than one waypoint.

## Measurement definitions

- **Frame** is elapsed wall time between the first and last benchmark Update boundaries divided by completed frames. This includes rendering waits and engine overhead.
- **Tick** measures the complete clock subscriber dispatch with `Stopwatch`. Peak tick is the longest individual dispatch. Each tick has a 50 ms simulation interval.
- **Path** measures `GridPathfinder.TryFindPath`, including direct traversal checks and A* where required. It excludes queue construction and waypoint following. Search counts include direct routes.
- **Separation** measures `MovementSystem.Separate`, including spatial queries and correction validation. Both separation and path timings are included in tick duration.
- **Presentation** measures `UnitPresentation.LateUpdate` on the main thread. This excludes GPU drawing. Component timings overlap with frame time and should not be added to it.
- **Allocations** sum the Unity Memory counter `GC Allocated In Frame` over completed frames. These are player-wide managed bytes, including the command snapshot and rendering work. They exclude spawn, warm-up and CSV output. The counter measures allocation volume. It cannot attribute bytes to specific methods or measure GC pauses, retained memory or native allocations. A 256 KiB test allocation during warm-up must appear in the next sample or the player exits with code 2.
