# OPT-004 · Per-tick pathfinding budget

## Result

All three budgets distribute requests as intended. Across nine standalone launches (18 scenarios), the largest measured simulation tick was 21.28 ms, below the 50 ms interval. With the provisional 64-request default, the 1,000-unit scenario had a mean peak tick of 14.86 ms, compared with 58.48 ms in OPT-003. The last of its paths was ready after 16 ticks (about 0.80 seconds).

## Results

Each row summarizes three measured runs. Timing columns are milliseconds. Peak is the mean of the three run peaks, and worst is the largest individual tick across those runs.

| Units | Budget | Mean tick | Mean peak | Worst tick | Mean p95 | Mean p99 | Total search time (mean) |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 250 | 32 | 1.011 | 5.498 | 5.752 | 1.649 | 4.794 | 26.628 |
| 250 | 64 | 0.988 | 9.412 | 9.478 | 1.257 | 8.245 | 25.899 |
| 250 | 128 | 1.016 | 14.932 | 16.803 | 1.261 | 13.636 | 26.834 |
| 1,000 | 32 | 3.376 | 8.342 | 8.824 | 6.205 | 8.011 | 56.976 |
| 1,000 | 64 | 3.396 | 14.864 | 15.563 | 4.709 | 12.703 | 60.965 |
| 1,000 | 128 | 3.406 | 20.842 | 21.280 | 4.164 | 17.790 | 54.600 |

| Units | Budget | Ticks until all paths ready | Mean wall time to ready (ms) | Max pending | Mean managed bytes per case | Worst allocated bytes/frame |
|---:|---:|---:|---:|---:|---:|---:|
| 250 | 32 | 8 | 400.601 | 250 | 2,129,784 | 144,248 |
| 250 | 64 | 4 | 204.956 | 250 | 2,155,240 | 269,408 |
| 250 | 128 | 2 | 113.944 | 250 | 2,104,856 | 538,400 |
| 1,000 | 32 | 32 | 1,600.457 | 1,000 | 3,063,392 | 233,544 |
| 1,000 | 64 | 16 | 800.045 | 1,000 | 3,087,968 | 289,816 |
| 1,000 | 128 | 8 | 399.972 | 1,000 | 3,076,672 | 553,600 |

The precise measurements for every repetition, including frame counts, aggregate allocation bytes, tick timings, percentiles and source CSV names, are in [OPT-004.csv](OPT-004.csv). All 18 cases completed with the expected number of active units, path searches and empty pending queues. The number of ticks needed exactly matched the ceiling of unit count divided by budget.

### Comparison with OPT-003

| Units | OPT-003 mean peak (ms) | OPT-004 budget 64 mean peak (ms) | Reduction | OPT-003 worst allocation (bytes/frame) | OPT-004 budget 64 worst allocation (bytes/frame) |
|---:|---:|---:|---:|---:|---:|
| 250 | 26.403 | 9.412 | 64.4% | 980,120 | 269,408 |
| 1,000 | 58.484 | 14.864 | 74.6% | 2,140,712 | 289,816 |

The allocation peak is distributed across frames. At 1,000 units with a budget of 64, peak frame allocation fell by 86.5% compared with OPT-003. Total search time remained similar in magnitude to OPT-003, which averaged 25.444 ms for 250 units and 54.394 ms for 1,000 units. Scheduling spreads work across multiple ticks and introduces queue storage and processing overhead. These runs do not establish that total CPU or managed allocation volume decreases.

### Budget decision

- **32** gives the smallest peak tick and frame allocation, with a 1.60-second delay until the final 1,000-unit request completes.
- **64** keeps all measured peaks below 16 ms at 1,000 units and reduces the last-path delay to 0.80 seconds.
- **128** halves the 64-request completion delay again, with all peaks below 22 ms in the measured workload.

Smaller budgets spread work across more ticks, which raises the p95 when enough of the measured ticks contain search work. The p99 and peak generally increase with budget. This is visible in the 1,000-unit measurements.

Keep the requested provisional default of 64. The 128-request configuration provides better responsiveness on this specific map, and 32 provides extra peak-tick headroom. A request-count budget cannot guarantee a fixed CPU-time limit when individual paths become more expensive. Further tuning should use representative maps.

## Verification

Unity Edit Mode reported **99 passed, 0 failed, 0 skipped**, including all 93 existing tests. The six new tests cover per-tick enforcement, completion and FIFO order, repeated pending orders, removal, invalidation of already-computed routes, ownership rejection, unreachable destinations and invalid configuration.

Unity built the OPT-004 standalone development player successfully. Each of the nine launches exited with code 0, and every allocation calibration captured at least the known 262,144-byte allocation. The queue completion checks validated the last search tick and zero pending requests for every scenario.

## Implementation

The centralized movement system owns a FIFO list of pending unit IDs and a dictionary mapping each pending ID to its list node. The maximum number of searches per simulation tick is configurable through `SimulationDriver` in the Inspector. The provisional default is 64.

- A move command still passes the existing existence and ownership validation before the registry assigns its destination.
- A new order or teleport invalidates the cached route. An existing pending entry retains its FIFO position and uses the latest authoritative position and destination at execution. Repeated orders therefore occupy at most one queue entry per registered unit.
- Removing a unit removes its pending entry immediately, without spending search budget. The search loop also checks existence and destination before processing.
- A pending unit waits for its route before performing directed movement. Other units and local separation continue to update. An unreachable request clears its destination.
- Each search completes synchronously on the simulation thread. Processing reads the current destination and installs its result in that operation, so commands cannot interleave with a search. New commands invalidate routes even when repeating the same destination.
- The final commanded destination is retained throughout waypoint following, including across route invalidation or teleportation.

`MovementSystem` exposes the configured budget, current pending count, lifetime peak pending count, cumulative processed searches (including failed searches), superseded pending requests and discarded pending requests. `SimulationDriver.Movement` exposes that instance.

Changed runtime files are `MovementSystem.cs`, `UnitRegistry.cs` and `SimulationDriver.cs`. The benchmark files add tick percentiles, time-to-path completion and budget configuration. Six regression tests were added in `PathfindingBudgetTests.cs`.

## Benchmark methodology

The standalone Windows x64 Mono Development player uses the same scene, camera, starting positions, group slots, 20 Hz simulation clock, URP PC quality, D3D12, 1280 × 720 windowed resolution and uncapped rendering as OPT-003. The workstation has a Ryzen 5 5600X, RTX 3050, 16 GB RAM and Windows 11 build 26200. Unity version is 6000.2.12f1.

Each launch measures the 250- and 1,000-unit obstacle scenarios after warm-up, with at least 160 simulation ticks per case. Three repetitions each run budgets 32, 64 and 128 in that order. The budget limits all route requests, including direct routes, so request count is a reliable bound on the number of searches, rather than a fixed CPU-time budget.

Tick timings include all simulation subscribers. Percentiles use nearest-rank samples within each measured scenario. The mean reported for each percentile averages the three per-run percentiles. Peak is the maximum individual tick time in a run. Total pathfinding time sums search timings across ticks. Path readiness is measured from the order submission boundary until the first rendered frame that observes all searches complete, and the final search's simulation tick is recorded separately. Readiness is distinct from arrival at the destination.

Managed allocation totals and peak frame allocation use Unity's calibrated `GC Allocated In Frame` counter, covering the whole player during each measurement window. They include temporary route and queue storage and rendering work. The original OPT-003 baseline was measured with the same live benchmark instrumentation, aside from the added percentile and readiness measurements. Its per-request isolated allocation breakdown is available in [OPT-003 results](OPT-003_RESULTS.md).

## Reproduce

Choose **Tools → Benchmarks → Build OPT-004** in Unity. From the project root, launch the player for each budget, waiting for each to exit before proceeding. Repeat the three-budget sequence three times.

```powershell
foreach ($budget in 32,64,128) {
    & .\Builds\OPT-004\MovementBenchmark.exe -path-budget $budget -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$PWD\Builds\OPT-004\player-$budget.log" | Out-Null
}
```

The player writes timestamped CSVs under `Builds/OPT-004`. The normal Development scene uses the Inspector setting. Earlier benchmark menu entries continue to use an unlimited budget for their historical workload comparison.
