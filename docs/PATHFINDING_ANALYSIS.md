# OPT-001 · Pathfinding performance investigation

## Summary

The largest cost is synchronous per-unit A* search. One group order schedules all of its searches in one simulation tick. In the 1,000-unit reproduction, that tick lasted **172.61 ms**, of which 167.98 ms was pathfinding. The 20 Hz simulation has a 50 ms tick interval.

Every detour allocates a fresh frontier, cost dictionary, parent dictionary and waypoint list. The isolated replay attributes approximately 67% of search allocations to the two dictionaries and 28% to the tree-based frontier. Frontier insertion and removal account for about 55–56% of instrumented replay time. Group members repeat searches across a small region of the grid, including requests with identical start and goal cells.

## Standalone reproduction

The baseline is [PERF-001](PERFORMANCE.md) and its [raw results](PERF-001.csv). The investigation used the same Development scene, static obstacles, 2-unit navigation cells, 20 Hz clock, 1.75-unit formation spacing, and 5-unit/second movement. Units start around (−65, 24) and receive a group order around (65, 24). Each live case measures 160 ticks after warm-up.

The player ran on 21 December 2026 on the same Ryzen 5 5600X, RTX 3050, 16 GB RAM workstation, with Windows 11 build 26200. Unity 6000.2.12f1 built a Windows x64 Mono Development player using URP PC quality, D3D12, 1280 × 720 windowed, VSync disabled and uncapped rendering. No external profiler was attached.

| Units | Run | Mean frame (ms) | Mean tick (ms) | Peak tick (ms) | Search total (ms) | Peak managed allocation (MiB/frame) |
|---:|---|---:|---:|---:|---:|---:|
| 250 | PERF-001 | 0.790 | 1.216 | 60.63 | 59.44 | 15.41 |
| 250 | OPT-001 | 0.766 | 1.235 | 61.84 | 61.13 | 15.46 |
| 1,000 | PERF-001 | 1.376 | 3.799 | 124.75 | 122.13 | 31.27 |
| 1,000 | OPT-001 | 1.655 | 4.472 | 172.61 | 167.98 | 31.44 |

Both runs confirm the hitch and allocation burst. The 1,000-unit timing differs between runs, so performance comparisons should use repeated runs with the same instrumentation. The allocation probe recorded 262,648 bytes around a known 262,144-byte allocation. Both live cases passed the existing benchmark checks for visual counts, active orders and search counts. The player exited with code 0.

## Requests per tick and redundant work

`MoveCommandQueue.ProcessTick` assigns each unit its own slot. `MovementSystem.ProcessTick` calls `TryFindPath` when a unit has a destination and no cached route. It processes the whole group synchronously. A route is cached per unit and discarded on arrival, removal, new destination or teleport. The existing straight-line check avoids A* where the direct segment is clear.

| Quantity | 250 units | 1,000 units |
|---|---:|---:|
| Requests on first measured tick | 250 | 1,000 |
| Requests on remaining 159 ticks | 0 | 0 |
| Direct routes | 26 | 552 |
| A* detours | 224 | 448 |
| Unique world-space start/goal pairs | 250 | 1,000 |
| Unique start/goal cell pairs (all requests) | 204 | 790 |
| Unique start/goal cell pairs (detours) | 180 | 348 |
| Detours beyond the first request for each cell pair | 44 | 100 |
| Non-stale frontier pops | 60,864 | 122,602 |
| Distinct cells popped | 1,012 | 1,280 |
| Max pops of any single cell across requests | 128 | 257 |

There are no duplicate unit IDs or identical world-space requests in either order. The 44 and 100 repeated detour cell pairs account for 19.6% and 22.3% of detours respectively. They are evidence of redundant grid search work. Exact endpoints and the direct traversal check are still relevant for each unit. A future route-sharing implementation would need to validate endpoint connectors and preserve the individual formation slots.

The much larger overlap is across different cell pairs. A* repeatedly visits the same area around the obstacles. The sum of non-stale pops is about 60× and 96× the number of distinct popped cells. This identifies reuse potential, although cells shared by different endpoints do not establish that the same complete route is valid.

## Allocation attribution

After both live measurements, the player suspends simulation and presentation and replays the captured requests against the same navigation data. It runs one search per rendered frame and reads Unity's `GC Allocated In Frame` counter, then probes the same collection types with the observed element counts. The control frame measured zero bytes in each batch. The live peak frame counter is player-wide, while the isolated replay reduces unrelated managed work.

| Collection or operation | 250 units (bytes) | 1,000 units (bytes) | Share of 1,000-unit search |
|---|---:|---:|---:|
| `Dictionary<int,int>` costs and parents | 10,722,368 | 21,777,088 | 67.3% |
| `SortedSet<(int,int,int)>` frontier | 4,504,576 | 9,050,768 | 28.0% |
| `List<Vector3>` waypoints | 732,464 | 1,524,928 | 4.7% |
| Total measured search allocations | **15,959,408** | **32,352,784** | 100% |
| `Queue<Vector3>` route copies (additional) | 195,032 | 437,120 | — |

The first three storage probes sum exactly to the isolated search allocation totals in both batches. These probes reproduce container sizes and growth, using synthetic keys for storage attribution. The timing table below uses the actual search inputs.

- **Dictionaries.** Each detour creates two dictionaries without initial capacity. Growth allocates successive bucket and entry arrays. Costs record every discovered cell and parents record one entry for each discovered cell except the start. There are 92,384 discovered cells across the 250-unit detours and 185,633 across the 1,000-unit detours.
- **Frontier.** `SortedSet` creates a node for each successful insertion. Replacing a better cost leaves the old tuple in the tree to be removed later. Across the two batches there were 93,584 and 188,035 insertions, respectively. Only 64 and 192 popped entries were stale, so stale pops alone explain little of the measured cost.
- **Waypoints and route copying.** A list is allocated even for a clear direct route. A detour reconstructs about 65 points on average, grows the list multiple times and reverses it. Movement copies the completed list into a new queue. The list and queue arrays account for a smaller but measurable share of the burst.
- **Per-request amounts.** A direct route allocated 120 bytes in each replay. A detour averaged 71,233 bytes at 250 units and 72,068 bytes at 1,000 units. The largest observed request allocated 103,688 bytes.
- **Grid traversal.** `NavigationGrid` owns one persistent boolean array. Its world-to-cell conversion, walkability queries and segment traversal do not create per-cell managed objects. The measured search storage is dominated by temporary collections rather than navigation grid construction.

## CPU attribution

Detailed timing uses `Stopwatch` inside the isolated replay and is expressed in milliseconds. Frontier time includes insertion (including heuristic evaluation inside the measured add interval) and minimum/removal operations. The timing spans are nested within search time. The remaining time includes neighbor iteration, walkability checks, dictionary lookups and writes, initialization and probe overhead.

| Phase | 250 units (ms) | 1,000 units (ms) |
|---|---:|---:|
| Instrumented replay search total | 85.326 | 172.938 |
| Initial direct traversal check | 0.181 | 1.021 |
| Frontier insertion | 32.627 | 67.829 |
| Frontier minimum/removal | 14.385 | 29.187 |
| Path reconstruction | 2.131 | 3.529 |
| Remaining search work | 36.002 | 71.372 |
| Frontier share | 55.1% | 56.1% |

The fine-grained timings include timer and counter overhead. An empty timestamp pair cost about 26 ns in the calibration loop. Use the live search totals for the order hitch and the replay totals for relative attribution. The direct-check counts include 5,882 and 44,264 grid-boundary crossings, respectively. Despite those crossings, the initial direct traversal check consumed less than 1.1 ms in either replay. Actual A* neighbor expansion and dictionary access are included in the remaining work, so these data do not establish a separate time for each of those operations. Reconstruction was about 2–3% of replay search time.

The frontier is a balanced search tree with logarithmic insertion and removal, tuple comparisons and per-node allocation. It reached 166 and 168 entries at its largest. The frontier and dictionary work repeats for each detour, explaining why a relatively small static grid produces a large burst of CPU time and allocation traffic.

## Prioritized optimization recommendations

| Priority | Proposal for review | Measurement supporting it |
|---|---|---|
| 1 | Reuse indexed search storage for costs and parents, including a way to reset only visited entries. | These dictionaries account for 21.78 MB and 67% of allocated search bytes in the 1,000-unit replay. |
| 2 | Evaluate a reusable array-backed binary heap for the open frontier. Benchmark tie handling and stale-entry behavior against existing corner and path validity tests. | Tree storage accounts for 9.05 MB and frontier operations occupy 56% of replay time. |
| 3 | Introduce a deterministic per-tick route-work budget and queue pending requests. Measure command-to-movement latency as well as worst tick duration. | The entire group runs on a single tick, exceeding 50 ms in both reproductions. Distributing work addresses the peak even before total search cost is reduced. |
| 4 | Investigate sharing grid paths for repeated start/goal cell pairs, with validated connectors to exact requested endpoints. | 100 of 448 detours at 1,000 units repeat a previously seen cell pair in the same order. Many different pairs also expand overlapping areas. |
| 5 | Reduce waypoint buffer growth and route copying after measuring the first changes. | List storage accounts for 4.7% of search bytes, and copying the lists into route queues adds another 437 KB at 1,000 units. |

For comparison, repeat PERF-001 and OPT-001 on the same hardware using multiple runs. Track peak tick duration, search time, allocated bytes per order, valid routes and arrival behavior. Target a peak tick below 50 ms while preserving the navigation and interpolation tests.

## Reproducibility and evidence

1. In Unity choose **Tools → Benchmarks → Build OPT-001**. It builds the Development scene using the extra scripting defines `PERF_001` and `OPT_001`.
2. From the repository root, run the Windows player.

   ```powershell
   .\Builds\OPT-001\MovementBenchmark.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$PWD\Builds\OPT-001\player.log"
   ```

3. Wait for the player to exit. It writes the two live cases and the per-request and collection replay CSVs in the build directory.

Saved evidence from this run

- [Live benchmark](OPT-001.csv)
- [1,250 captured and replayed requests](OPT-001-requests.csv) (timing fields are raw Stopwatch ticks at 10,000,000 ticks/second)
- [Collection storage and cell-visit probes](OPT-001-storage.csv)

`GridPathfinder.cs` and `MovementSystem.cs` contain conditional tracing probes. `PathTrace.cs` stores the captured inputs and counters. `PathReplay.cs` includes the targeted Unity profiler markers `OPT-001.TryFindPath`, `OPT-001.CollectionProbe` and `OPT-001.RouteCopy`. The benchmark build menu and automatic runner provide the two investigation scenarios. Instrumentation uses the extra investigation define and the normal build executes the existing search and movement logic.

## Regression results and status

All 86 existing simulation tests passed (0 failed, 0 skipped, 0 inconclusive). Unity's compiled simulation and Edit Mode test assemblies were executed with its bundled Mono and NUnit 3.5 runner because the local Unity MCP server was unavailable. The investigation player also built and completed successfully. The recommendations above are pending review.
