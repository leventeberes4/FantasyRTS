# OPT-003 · Array-backed pathfinding priority queue

## Result

The reusable binary heap reduced frontier-operation time by approximately 50% and search allocations by 86% compared with OPT-002. The 1,000-unit obstacle order now averages 58.48 ms on its peak tick, approaching the 50 ms interval.

## Implementation

`PathfindingHeap` uses an array of nodes, each containing its grid cell ID, total A* score and movement cost. A second array maps cell IDs to heap indices in constant time. A zero position denotes an absent cell. Every insertion and priority update repairs the binary heap in logarithmic time, and minimum extraction removes the cell's position mapping. The comparator preserves the previous lexicographic ordering of total score, movement cost and cell ID.

An improved cost updates the existing frontier node in place. Extracted cells can be reinserted if a better route is discovered. The original cost, heuristic, corner restrictions, neighbor ordering and parent reconstruction remain in use. Each new A* search clears the outstanding position mappings by iterating over only the remaining heap entries. The fixed capacity equals the number of grid cells, and each valid cell can occupy at most one entry. Out-of-range cell IDs are rejected, and empty extraction returns false.

Both storage arrays are allocated during pathfinder construction. Successful heap operations reuse those arrays and operate on value-type nodes. They create no managed collection objects or nodes.

### Persistent memory

| Storage | Bytes per cell | 100 × 100 grid |
|---|---:|---:|
| OPT-002 cost, parent and generation arrays | 12 | 120,000 |
| New heap node array (three integers) | 12 | 120,000 |
| New cell-to-position array | 4 | 40,000 |
| Total | 28 | 280,000 |

The heap adds 160,000 bytes (156.25 KiB) of persistent element storage per pathfinder. Total element storage is 273.44 KiB, plus managed array and object headers/fields. The isolated benchmark replay owns its own pathfinder.

Modified production files are `PathfindingHeap.cs` and `GridPathfinder.cs`. Tests are in `PathfindingHeapTests.cs`, and the benchmark menu entry is in `MovementBenchmarkBuild.cs`.

## Benchmark setup

Three fresh standalone Windows x64 Mono Development player launches each measured the existing 250- and 1,000-unit obstacle scenarios. The hardware and settings matched OPT-001 and OPT-002 (Ryzen 5 5600X, RTX 3050, 16 GB RAM, Windows 11 build 26200, Unity 6000.2.12f1, URP PC quality, D3D12, 1280 × 720 windowed, VSync off, uncapped rendering, 20 simulation ticks per second). Each scenario measures 160 ticks following warm-up.

Live pathfinding time sums the synchronous route searches in the command tick. Peak tick includes every simulation subscriber. Search allocations are summed from the isolated per-request replay using Unity's calibrated frame allocation counter. The separate synthetic collection phases retain the old dictionary and SortedSet probes for reference. Those phases allocate legacy collections outside the measured live and isolated searches. Frontier timing uses the actual search replay insertion/update and extraction spans, including timestamp overhead. Because the instrumentation measures fine-grained operations, live search totals are the best measure of the order hitch.

OPT-001 supplies one baseline run per size. OPT-002 and OPT-003 each provide three runs per size. [OPT-001 analysis](PATHFINDING_ANALYSIS.md) and [OPT-002 results](OPT-002_RESULTS.md) contain the earlier data.

## Measured results

| Units | Run | Search allocations (bytes) | Pathfinding (ms) | Peak tick (ms) | Replay frontier (ms) |
|---:|---|---:|---:|---:|---:|
| 250 | OPT-001 | 15,959,408 | 61.125 | 61.843 | 47.013 |
| 250 | OPT-002 mean | 5,237,040 | 44.079 | 46.024 | 41.037 |
| 250 | OPT-003 #1 | 732,464 | 25.845 | 26.542 | 20.262 |
| 250 | OPT-003 #2 | 732,464 | 24.757 | 26.259 | 20.941 |
| 250 | OPT-003 #3 | 732,464 | 25.731 | 26.407 | 20.139 |
| 250 | OPT-003 mean | 732,464 | 25.444 | 26.403 | 20.448 |
| 1,000 | OPT-001 | 32,352,784 | 167.975 | 172.613 | 97.017 |
| 1,000 | OPT-002 mean | 10,575,696 | 93.303 | 96.001 | 81.556 |
| 1,000 | OPT-003 #1 | 1,524,928 | 55.954 | 59.589 | 41.011 |
| 1,000 | OPT-003 #2 | 1,524,928 | 53.629 | 58.986 | 41.068 |
| 1,000 | OPT-003 #3 | 1,524,928 | 53.600 | 56.876 | 39.517 |
| 1,000 | OPT-003 mean | 1,524,928 | 54.394 | 58.484 | 40.532 |

| Units | Comparison | Allocation reduction | Pathfinding reduction | Peak tick reduction | Frontier time reduction |
|---:|---|---:|---:|---:|---:|
| 250 | vs OPT-001 | 95.41% | 58.37% | 57.31% | 56.50% |
| 250 | vs OPT-002 | 86.01% | 42.28% | 42.63% | 50.17% |
| 1,000 | vs OPT-001 | 95.29% | 67.62% | 66.12% | 58.22% |
| 1,000 | vs OPT-002 | 85.58% | 41.70% | 39.08% | 50.30% |

The eliminated allocation equals the prior frontier allocation (4,504,576 bytes for 250 units and 9,050,768 bytes for 1,000 units). All six isolated replay totals exactly match the waypoint list and backing-array costs recorded by OPT-002. The heap storage is allocated before the search measurement.

Every repetition preserves the original 250 or 1,000 requests on the first measured tick and 224 or 448 detours, respectively. Comparing individual requests with OPT-001 yielded identical world endpoints, start/goal cells, waypoint counts, discovered cells, additions/updates and direct-traversal crossings. Stale popped entries fell from 64 and 192 per group order to zero.

## Verification

Unity Edit Mode tests reported **93 passed, 0 failed, 0 skipped**, including all 89 previous tests. The four added tests cover score/cost/cell ordering, increases and decreases in priority, reinsertions, invalid capacity and cell IDs, empty behavior, 100 reset cycles, and exact waypoint sequence comparison against the previous SortedSet A* algorithm on 480 seeded requests over 12 generated maps. All three standalone runs exited successfully.

## Remaining bottlenecks

Waypoint list storage represents the remaining measured search allocation. Route queue copies and other frame allocations are additional. A thousand requests still run within a single simulation tick, which exceeds 50 ms in all three repetitions.

## Reproduce

Build through **Tools → Benchmarks → Build OPT-003** and run the standalone player three times sequentially.

```powershell
.\Builds\OPT-003\MovementBenchmark.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$PWD\Builds\OPT-003\player.log"
```

[Measured CSV](OPT-003.csv) records the six cases and their source request trace filenames. The detailed trace, live timing and collection-probe CSVs are in `Builds/OPT-003`. Status: complete, awaiting review.
