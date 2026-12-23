# OPT-002 · Reusable pathfinding storage

## Result

Reusing grid-indexed search bookkeeping removed **67.2% of search allocations at 250 units** and **67.3% at 1,000 units**. In three standalone repetitions, 250-unit orders completed within the 50 ms simulation tick interval. The 1,000-unit peak averaged 96.00 ms.

## Implementation

`GridPathfinder` allocates three integer arrays at construction, each with one entry per navigation cell.

- Costs store the best known movement cost.
- Parents store the preceding cell for path reconstruction.
- Signed generation stamps record discovered and expanded nodes. A positive stamp marks a discovered node and a negative stamp marks an expanded node. A lower cost can reopen a node as in the original implementation.

Each A* request advances the generation and initializes its start cell. Cost and parent entries belong to the current request only if their stamps match its generation. On counter exhaustion, the implementation clears the stamp array and restarts the counter. Direct routes and invalid endpoints return without starting an A* generation.

The existing SortedSet frontier, tuple ordering, neighbor iteration, costs, corner checks, waypoint reconstruction and public method signatures are preserved. Each result owns its waypoint list. The storage belongs to a pathfinder instance and is designed for sequential main-thread searches.

### Memory overhead

The Development grid has 10,000 cells. Three arrays of 32-bit integers require 120,000 bytes (117.19 KiB) of persistent element storage per pathfinder, plus three managed array headers and object fields. The general cost is 12 bytes per grid cell. This initialization replaces the two dictionaries and their backing arrays per detour. The replay pathfinder has its own independent arrays.

Modified production file: `Assets/_Game/Scripts/Simulation/GridPathfinder.cs`. The build menu gained an OPT-002 entry in `Assets/_Game/Editor/MovementBenchmarkBuild.cs`. Three regression tests were added in `Assets/_Game/Tests/EditMode/PathfindingTests.cs`.

## Benchmark setup

Baseline values come from [OPT-001 analysis](PATHFINDING_ANALYSIS.md) and its CSV evidence. Unity rebuilt the standalone Windows x64 Mono Development player using **Tools → Benchmarks → Build OPT-002**. The build reuses the OPT-001 harness and diagnostic defines. Each of three fresh player launches runs the 250- and 1,000-unit obstacle scenarios, each with 160 measured simulation ticks followed by isolated allocation replay.

All runs used the same Ryzen 5 5600X, RTX 3050, 16 GB RAM workstation, Unity 6000.2.12f1, Windows 11 build 26200, URP PC quality, D3D12, 1280 × 720 windowed, VSync disabled and uncapped rendering. The 20 Hz simulation, starting positions, terrain, spacing, camera and destinations match OPT-001.

Search allocations are the sum of Unity's `GC Allocated In Frame` samples during one search per rendered frame in the isolated replay. Pathfinding duration is the total of live `TryFindPath` timings in the order tick. Peak tick duration includes all simulation subscribers. The existing diagnostic harness still runs a synthetic dictionary storage probe to reproduce the **legacy** allocation cost for the discovered-cell counts. That probe is outside the live and isolated search measurements. Workspace initialization is outside the measured windows.

The OPT-001 comparison has one baseline repetition per scenario, while OPT-002 has three. Timing reductions are comparisons with that recorded baseline and remain subject to run-to-run variation.

## Results

| Units | Run | Search allocations (bytes) | Pathfinding (ms) | Peak tick (ms) |
|---:|---|---:|---:|---:|
| 250 | OPT-001 | 15,959,408 | 61.125 | 61.843 |
| 250 | OPT-002 #1 | 5,237,040 | 44.181 | 45.478 |
| 250 | OPT-002 #2 | 5,237,040 | 44.832 | 45.518 |
| 250 | OPT-002 #3 | 5,237,040 | 43.224 | 47.075 |
| 250 | OPT-002 mean | 5,237,040 | 44.079 | 46.024 |
| 1,000 | OPT-001 | 32,352,784 | 167.975 | 172.613 |
| 1,000 | OPT-002 #1 | 10,575,696 | 92.684 | 95.531 |
| 1,000 | OPT-002 #2 | 10,575,696 | 93.277 | 95.913 |
| 1,000 | OPT-002 #3 | 10,575,696 | 93.949 | 96.558 |
| 1,000 | OPT-002 mean | 10,575,696 | 93.303 | 96.001 |

| Units | Allocation reduction | Mean search time reduction | Mean peak tick reduction |
|---:|---:|---:|---:|
| 250 | 67.19% | 27.89% | 25.58% |
| 1,000 | 67.31% | 44.45% | 44.38% |

### Attribution

| Units | Eliminated dictionary bytes/order | Remaining frontier bytes | Remaining waypoint bytes | Replayed search total |
|---:|---:|---:|---:|---:|
| 250 | 10,722,368 | 4,504,576 | 732,464 | 5,237,040 |
| 1,000 | 21,777,088 | 9,050,768 | 1,524,928 | 10,575,696 |

The measured allocation decrease exactly matches the dictionary storage attribution from OPT-001. The remaining totals equal the measured frontier and waypoint storage in every repetition. These results confirm that per-request search bookkeeping allocations are eliminated after pathfinder initialization.

All requests occurred on the first measured tick, including 224 detours out of 250 orders and 448 detours out of 1,000 orders. For every repetition, the per-request trace matched the OPT-001 trace on tick, unit ID, world endpoints, start/goal cells, waypoint count, discovered cells, frontier insertions/pops, stale entries, peak frontier size and grid crossings. The comparison covers 1,250 requests per repetition.

## Remaining bottlenecks

- The SortedSet frontier accounts for approximately 86% of remaining search allocations. A 1,000-unit order still creates 188,035 frontier entries.
- Waypoint lists account for the rest of search allocations. The subsequent route queue copy is additional.
- All group requests still execute synchronously on one tick. At 1,000 units, the lowest measured peak tick was 95.53 ms, nearly twice the 50 ms interval.

The findings support the next proposed frontier optimization and later request scheduling work from OPT-001.

## Tests and reproduction

Unity Edit Mode tests reported **89 passed, 0 failed, 0 skipped**, including all 86 existing tests and the three new tests for repeated detours, failure/recovery and grid boundary requests. All three measured standalone runs exited with code 0. The allocation calibration succeeded in all three runs.

Build via **Tools → Benchmarks → Build OPT-002**, then execute the following command separately three times, allowing each player to finish before starting the next.

```powershell
.\Builds\OPT-002\MovementBenchmark.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$PWD\Builds\OPT-002\player.log"
```

The build directory contains the live, request and storage CSVs for each launch. [Measured results CSV](OPT-002.csv) records the six completed cases and the source filenames for their detailed traces. An earlier interrupted player launch was excluded because it did not complete its measurement windows.

Status: complete, awaiting review.
