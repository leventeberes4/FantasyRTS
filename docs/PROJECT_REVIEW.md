# Project review — 2026-12-23

## Decision summary

The project has a sound simulation/presentation boundary, but navigation currently carries two complete movement implementations and several generations of experimental benchmarking code. The eventual goal should be one production navigation path using hierarchical shared fields and simple local collision avoidance.

Keep Legacy A Star temporarily. The latest hierarchical movement change passed a focused 250-unit simulation regression, but final Play Mode verification was interrupted by the Unity MCP connection failure. Once the new movement feels right in Unity and the necessary regression cases pass, retire the legacy mode. Its per-unit global path searches add maintenance cost and provide limited value once shared navigation is reliable.

This is a static review of source, tests, scene configuration, packages, project settings and architecture documentation. No code, assets or settings were modified, and no new tests or benchmarks were run.

## Priority findings

| Priority | Finding | Action |
| --- | --- | --- |
| High | The repository has no first commit. `git rev-parse --verify HEAD` fails and the project files are untracked. | Establish a recoverable baseline before deleting or consolidating code. The existing `.gitignore` already excludes Unity caches, generated projects and build folders. |
| High | `Development.unity` uses Hierarchical Fields, while newly created `SimulationDriver` components default to Legacy A Star. | After validating the new system, make hierarchical navigation the default and migrate any remaining serialized references as part of retirement. |
| High | The ordinary Unity build scene is still the template `Assets/Scenes/SampleScene.unity`. Only the custom benchmark builder explicitly includes Development. | Configure Development as the regular test build scene, then check whether the template scene is still needed. |
| High | The current physical-contact settlement implementation lacks final visual verification. The local simulation run settled 250 units in approximately 25 simulated seconds and passed 50 focused cases, but slight transient disc penetration was observed. | Verify actual movement, spacing, stability and frame rate before replacing the old movement system. Prioritize visible movement quality over additional navigation features. |
| Medium | `MovementSystem` implements legacy route queuing, direct movement for simulation tests, hierarchical field consumption, staged positions and two separation paths. `SimulationDriver` also maintains separate initialization branches. | Remove the obsolete production branch after validation. Keep direct movement coverage where needed in tests and consolidate only behavior that is genuinely shared. |
| Medium | Old benchmark builds are still available under Tools/Benchmarks. They compile the current source, and the old path counters and OPT-004 assertions assume legacy navigation while the scene now selects hierarchical navigation. | Treat existing CSVs as historical measurements. Explicitly select a navigation mode for any future comparison and retain only benchmark code that supports current questions. |
| Medium | Unity MCP is referenced by `#main` in `Packages/manifest.json`. The lock file currently records a resolved commit. | Keep MCP for development, but consider pinning the manifest to a tested commit once the editor connection is stable. |
| Low | `Assets/script.cs` contains an empty class and its script GUID has no located asset references. `UnitSelection.SelectedUnitId` has no located callers, while the collection-based property serves group commands. | Remove these only after confirming the user is finished with the script and no editor or external code consumes the selection property. |

## Navigation dependencies

| Component | Recommendation |
| --- | --- |
| `GridPathfinder.cs`, legacy `MovementSystem` route queues, `SimulationDriver.LegacyAStar` | Retire together after hierarchical movement is accepted. These support the original per-unit global A* mode. |
| `PathTrace.cs`, `PathReplay.cs`, `MovementBenchmark.cs`, `MovementMetrics.cs`, `MovementBenchmarkBuild.cs` | Review as a group. Most instrumentation is conditionally compiled for old performance tickets. Preserve useful measurement capabilities and historical results. Remove obsolete replay and build variants after deciding how to measure the current system. |
| `PathfindingHeap.cs` | Keep. Shared policy, sector search, hierarchical route planning and regional fallback all use it. It is still part of the current navigation architecture. |
| `RegionalFallbackSearch.cs` | Keep. This is the bounded local search used by the hierarchical planner when terminal fields are unavailable. It is independent of the legacy global pathfinder. |
| `HierarchicalRoutePlanner.cs` | Keep for now. It supports point-to-point route previews, reference tests and NAV-004C benchmarks. The runtime group planner uses shared policies, so the reference route planner could later move into development/test code. |
| `SectorTopology`, `SectorDistanceSearch`, `SharedNavigationPolicy`, `IntegrationField`, `FlowField`, cache and scheduler | Keep. These form the active hierarchical navigation pipeline. Their separate responsibilities are supported by direct runtime dependencies and tests. |
| `SharedDestinationResolver`, `NavigationClearance`, `NavigationWorld`, `NavigationProfileSnapshot` | Keep. They resolve blocked clicks and enforce profile-specific terrain and clearance rules. |
| `SharedGroupSteering`, `NavigationSteering`, `MovementSystem` | Keep. These determine actual movement and contact behavior. Reassess the optional resting clearance gap later, since the current gameplay requirement permits touching units and the saved scene sets it to zero. |

The previous radial resting-point allocation and `ArrivalDetour` implementation have already been removed. Restoring them would reintroduce the behavior rejected during manual testing.

## How our movement systems work together

There are three distinct decisions in a movement order: what the player wants, how the unit can reach that area through the terrain, and how the unit can physically move through nearby traffic. The first is handled by commands, the second by navigation, and the third by movement and collision handling. This distinction matters because a correct field can still produce bad-looking crowd movement.

### Map initialization and navigation data

```mermaid
flowchart TD
    A[Development scene ground and obstacle colliders] --> B[NavigationGrid]
    B --> C[NavigationWorld and movement profiles]
    C --> D[Immutable profile snapshot: clearance and transition costs]
    D --> E[Sector topology: regions, portals, weighted gateway graph]
    D --> F[Shared destination resolver: reachable regions]
    E --> G[NavigationPlanner]
    F --> H[MoveCommandQueue]
    G --> I[Shared policies and regional fields]
```

`DevelopmentNavigation` converts the scene obstacles into blocked cells when the scene starts. `SimulationDriver` creates a `NavigationWorld`, one snapshot per configured movement profile, and the sector topology. The 200 × 200 map currently uses 100 × 100 cells, each two units wide. The default 16 × 16-cell sectors therefore cover 32 × 32 world units, with smaller sectors at the map edges.

A snapshot describes which cells and directed transitions a unit of a particular clearance profile may use. A sector can contain several disconnected regions. The topology connects its valid boundary crossings through weighted gateway edges, accounting for those disconnected regions. In effect, the graph answers which entrances and exits can be reached from one another. It can describe connectivity across the whole map without requiring a full grid search whenever an individual unit starts moving. This is currently built synchronously at initialization. Rebuilding and publishing topology after a live obstacle changes is planned in NAV-004H.

### A right-click order, from input to route

Consider 250 selected units west of an obstacle and a right-click east of it.

1. `UnitSelection` supplies the selected entity IDs. `MoveCommandInput` obtains the ground hit and submits a `MoveCommand` to `MoveCommandQueue`. The queue validates ownership and entity existence and repeats validation when it processes the command on a simulation tick.
2. The queue writes the common destination and shared move identity to `UnitRegistry`. If a group click is physically blocked, `SharedDestinationResolver` can resolve a nearby reachable eligible position for compatible units. A valid but disconnected destination retains its failure semantics. An ordinary order has no array of rectangular or radial resting positions.
3. `NavigationPlanner.AcceptGroup` creates an individual navigation agent for each unit and groups agents by movement profile, goal sector and goal component. A new accepted order replaces the unit's previous assignment and releases its old subscriptions. The actual destination cells form part of the shared policy's cache key.
4. `SharedNavigationPolicyBuilder` first calculates the cost from gateway cells in the destination sector to the destination. It then performs reverse Dijkstra propagation across the gateway graph. The result gives each gateway its downstream cost and next gateway toward the goal. Compatible agents reuse this policy even when approaching from different origin sectors. This is the high-level shared route information used in gameplay. `HierarchicalRoutePlanner` is the earlier point-to-point gateway A* implementation used by previews and reference tests.
5. The planner requests a regional field for the sector a unit occupies. The gateway policy supplies exit cells and their remaining costs to the goal. `IntegrationFieldBuilder` propagates these costs through the sector by reverse Dijkstra. `FlowFieldBuilder` chooses valid outgoing directions using transition cost plus downstream integration cost. All compatible units consuming that sector field can sample the direction for their respective cells. As they approach a sector boundary, the planner can prefetch the receiving field.

The relationship is therefore **one shared policy per compatible goal partition, one reusable field per required regional key, one agent per unit**. A group can use different regions and different gateway crossings despite sharing a destination. The actual count of policies and fields depends on movement profiles, goal components, requested sectors, cache keys and previous cached work. The group count alone does not determine it.

```text
Common destination
    ↓
Gateway costs toward destination (shared policy)
    ↓
Weighted exit seeds in each requested sector
    ↓
Integration costs at cells → Flow direction at cells
    ↓
Individual unit samples its local direction and steers
```

The cache deduplicates compatible requests and retains reusable results within bounded storage. The scheduler uses resumable scalar C# work on the simulation thread. In Development it has per-tick budgets of 32,768 graph operations, 16,384 sector operations, 64 publication records and eight scratch tasks. These numbers limit logical work, with actual execution time depending on the operation and hardware. Results become available on scheduled publication boundaries, and a unit may hold while waiting for a required field. Jobs and Burst execution remain future possibilities. `RegionalFallbackSearch` handles certain terminal-field waits using a bounded local search. It has a separate role from legacy global A*.

There is a direct-movement fast path in `NavigationSteering`. If the actual segment to the destination is traversable and uses default-cost terrain, the unit can travel directly and release its regional field subscriptions. An obstructed group can switch to this path after clearing the obstacle, using staggered visibility probes. One opportunity worth inspecting later is that `AcceptGroup` subscribes to policies and regions before the direct-movement check, and `MovementSystem` advances the scheduler before consuming desired steps. Consequently an entirely clear move can still initiate navigation work. Whether that work is material should be measured before changing it.

### A simulation tick, from route to actual unit movement

```mermaid
flowchart TD
    A[20 Hz simulation clock] --> B[Process commands and advance navigation work]
    B --> C{Group can settle at physical contact?}
    C -->|Yes| D[Clear unit destination and retain resting identity]
    C -->|Continue| E[Desired navigation step: direct or field direction]
    E --> F[Validate terrain and gateway crossing]
    F --> G[Predict neighbor motion and choose local steering step]
    G --> H[Stage authoritative proposed positions]
    H --> I[Bounded pairwise disc separation]
    D --> J[Commit states in UnitRegistry]
    I --> J
    J --> K[Interpolate previous/current positions each rendered frame]
```

`MovementSystem` owns the physical motion. For a shared move, `SharedGroupSteering` checks whether a unit has reached the compact occupied area around the destination. The allowable contact area grows with the settling group. A unit can finish at its current physically clear position if close enough and its final approach is obstructed by the nearby group. Its destination is then cleared and the common resting anchor recorded. Reissuing the same click preserves that resting position. Exact single-unit destinations follow the terminal arrival rules instead.

For units still moving, `NavigationPlanner.TryGetDesiredStep` provides a direct segment, a field-derived segment, or a hold/failure state. Shared field movement tries to preserve the unit's lateral position. Validated cell-center waypoints are available when the continuous segment cannot be traversed. Gateway crossing checks ensure that the receiving field is available. `MovementSystem` limits the displacement to movement speed divided by the tick rate, verifies the swept segment and applies local steering before staging the position.

Local steering queries the unit spatial grid and compares relative motion against nearby collision discs. It tries a short-horizon forward step, then alternate headings scored by goal progress and the previous movement direction. It can slow, hold, or try a legal alternate field transition. The previous displacement provides a degree of heading continuity. The current implementation uses a global limit of 4,096 steering alternatives per tick and rotates processing order deterministically to distribute access to it. Once positions have been staged, up to three bounded separation passes correct residual overlaps. Terrain and field compatibility constrain those corrections. Settled shared units are held in place, so moving units normally have to go around them. Authoritative previous and current positions are committed to the registry and `UnitPresentation` interpolates them every rendered frame.

### Why a valid route can still look wrong

- **A sector field has one preferred direction per cell.** Many approaching units can naturally choose the same gateway or obstacle corner. Maintaining lateral positions helps, but the field knows terrain costs and clearance, while nearby-unit traffic is handled separately by steering. A low-cost route is no guarantee of wide or orderly traffic flow.
- **Forward steering and separation can fight each other.** If the desired step repeatedly points into a crowded neighbor, a correction can cancel much of the intended movement. Short-horizon avoidance and heading continuity reduce this effect. They cannot guarantee an escape from every packed configuration.
- **Resting groups can obstruct later arrivals.** Our current arrival rule holds settled units fixed. If the remaining approach is surrounded by settled units, the later unit must find a way around them. The recent radial allocation experiments attempted to solve this by choosing resting places, but introduced excessive complexity, slow completion and undesired spreading.
- **A budget can reduce responsiveness.** During the 250-unit investigation, the earlier 512-alternative steering cap greatly delayed crowded agents. Increasing it and simplifying completion allowed the focused case to settle in approximately 25 simulated seconds. This is evidence that local steering throughput and arrival behavior were important in that case, with final visual verification and actual frame-time measurements still pending.

The navigation layers therefore have a defensible purpose for static obstacle traversal and shared computation. The largest unresolved gameplay question is the behavior of nearby units after they have obtained a valid desired direction. Improving the gateway graph or adding more elaborate destination allocation would address a different problem unless traces show that the terrain route itself is wrong.

## Comparison with Beyond All Reason

This comparison examines BAR's public game Lua and Recoil engine source on their upstream `master` branches as reviewed on 2026-12-23. BAR is a mature RTS built on Recoil, and the game and engine are separate repositories. The configuration chooses QTPFS on sufficiently recent engines and an older alternative otherwise. The discussion below concerns the QTPFS and ground-movement paths visible in the reviewed source. It is not a benchmark of the user's installed BAR version or a claim that every engine option is active in every match. [BAR modrules](https://github.com/beyond-all-reason/Beyond-All-Reason/blob/master/gamedata/modrules.lua#L1-L5) and [pathfinder selection](https://github.com/beyond-all-reason/Beyond-All-Reason/blob/master/gamedata/modrules.lua#L65-L89).

### How BAR turns orders into movement

BAR's custom formations widget distinguishes a short click from a drawn multi-unit arrangement. The click submits a regular move command with a world position. For a drawn line or curve, the widget interpolates positions along its cumulative length, matches units to endpoints (Hungarian matching for smaller groups, another algorithm for larger groups) and issues the individual orders in batches. This is separate from route following. BAR also supports certain single-unit drawn-path behavior, which is outside the proposed MOV-004 arrangement command. [Custom formations widget, order dispatch](https://github.com/beyond-all-reason/Beyond-All-Reason/blob/master/luaui/Widgets/cmd_customformations2.lua#L635-L706) and [position interpolation](https://github.com/beyond-all-reason/Beyond-All-Reason/blob/master/luaui/Widgets/cmd_customformations2.lua#L291-L320).

```text
BAR player command / custom formation endpoints
    ↓
Per-unit command execution (MobileCAI)
    ↓
Per-unit movement goal and path request
    ↓
Direct/raw path check or QTPFS route search
    ↓
Waypoints → desired heading/speed → local obstacle avoidance
    ↓
Collision response and admissible position update
    ↓
Arrived, failed, or continue/repath
```

`MobileCAI` processes move orders and asks the movement component to pursue a destination. It completes an order when its goal criteria are met and handles failures. `GroundMoveType` carries waypoint, heading, speed and arrival state. For path requests, QTPFS uses a quadtree-based navigation representation and per-unit paths, with raw/direct checks before more involved searches. Deferred searches can share full or partial paths through search hashes, and the engine batches search work with threaded execution. This is substantial reuse of route work, but it does not establish a shared destination-centered flow field like ours. [MobileCAI move execution](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/Units/CommandAI/MobileCAI.cpp#L363-L398), [QTPFS path manager](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/Path/QTPFS/PathManager.cpp#L864-L908) and [batched path searches](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/Path/QTPFS/PathManager.cpp#L1022-L1052).

### Where BAR is most different from our unit movement

| Area | FantasyRTS | BAR / Recoil | Architectural implication |
| --- | --- | --- | --- |
| Map routing | Fixed sectors, weighted gateway graph, shared reverse cost policy, on-demand regional fields. | QTPFS computes waypoint paths, including compatible full and partial path reuse. | Both are legitimate approaches to avoiding repeated expensive searches. Keeping the current field implementation avoids a major rewrite. Source review alone cannot establish which is faster for our scenarios. |
| Open space | Direct default-cost segment check, then tick-clamped position steps. | Raw path checks and direct movement are part of the pathing system. | Direct movement should remain cheap. Avoiding unnecessary eager field generation is worth investigating if measurements identify it. |
| Steering | Samples alternate step directions and checks relative disc motion, with previous-displacement preference. | Uses a weighted lateral avoidance vector, taking account of nearby units, orientation and distance. Blends with prior avoidance direction and staggers updates across unit IDs. | A stable passing direction can make movement feel less indecisive. Persisting a useful heading and evaluating avoidance at a controlled cadence may be preferable to repeated exhaustive direction trials if the current controller is shown to oscillate. |
| Physical movement | Configured constant speed per tick, with shortening or waiting and positional separation. | Has persistent heading, turning and acceleration/deceleration state in its ground mover. | Navigation and locomotion are separable. We could improve continuity without replacing routing. Detailed vehicle locomotion is unnecessary unless desired for gameplay. |
| Unit contact | Disc overlap correction, terrain validation, shared settled units held fixed. | Footprint-based collisions, push eligibility, mass/speed-aware response, separate static and mobile forces, and terrain-aware application. Mobile units can yield unless protected by push-resistance rules. | This is especially relevant to dense groups. Making every settled unit immovable can create a wall that late arrivals cannot navigate. Controlled passive yielding could reduce this problem if needed, while keeping idle groups stable. |
| Arrival | Group contact completion within a size-dependent area, and exact arrival for individual commands. | Per-unit goal tolerance adapts to idling for movement orders, with separate handling for other command types and failure. | Completion deserves a simple policy that matches gameplay intent. A packed group may accept contact near the click. Exact commands need their own completion criteria. There is no reason to recreate compulsory resting formations. |
| Recovery | Limited alternate steps, terminal regional fallback and revision-safe hold. General congestion recovery and dynamic topology publication are pending. | Tracks progress, schedules/rate-limits repathing, and invalidates affected shared paths when the map changes. | Detect lack of progress explicitly before requesting work. Repeatedly regenerating the same route when a local unit blocks it would waste processing. |
| Execution and scale | Centralized 20 Hz scalar C# simulation with bounded field and steering work, Unity GameObjects for rendering. | Mature threaded search and engine movement systems, with scheduled work and cached data. | BAR's large-battle performance is the product of its whole engine. It does not show that our current bottleneck is pathfinding, or that introducing threading now would improve movement quality. |

Ground-mover evidence for this table: [avoidance computation and update staggering](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/MoveTypes/GroundMoveType.cpp#L1681-L1832), [goal handling](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/MoveTypes/GroundMoveType.cpp#L1042-L1069), [collision application](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/MoveTypes/GroundMoveType.cpp#L2288-L2342), [push eligibility and response](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/MoveTypes/GroundMoveType.cpp#L2654-L2722). Path sharing and dirty-path handling are visible in [QTPFS](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/Path/QTPFS/PathManager.cpp#L811-L845) and [shared-search handling](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/Path/QTPFS/PathManager.cpp#L1191-L1238). The game configures minimum intervals for progress checking and repath requests in [modrules](https://github.com/beyond-all-reason/Beyond-All-Reason/blob/master/gamedata/modrules.lua#L83-L89).

### Architectural assessment and decisions for review

The main lesson from BAR is to keep routing, individual motion, collision response and completion coherent but separately testable. It uses sophisticated pathfinding, yet much of the behavior that players observe close to another unit comes from its local movement controller. Our shared fields constitute a different viable choice for resolving terrain routes. The approved objective is BAR-like gameplay behavior, so compatibility with that behavior is more important than matching BAR's internal pathfinder.

I would retain the current navigation pipeline for now and make the following decisions before approving additional architecture work:

1. **Validate the controller independently of advanced navigation.** In Development, issue the same open-field group move, a crossing around a static obstacle, a head-on encounter, a move through an idle friendly group and several rapid replacement orders. Observe motion and capture time to first movement, time to completion, prolonged holds, overlap severity and actual tick/frame times. An open-field failure occurs even when the direct path is available and points toward local movement rather than a need for more hierarchical pathfinding.
2. **Agree on contact behavior.** The current user preference is dense, natural grouping with touching allowed and no visible penetration or continuous jitter. Whether idle friendlies may yield briefly to passing units is a specific remaining gameplay choice. BAR demonstrates one possible controlled-push approach. If our current controller is satisfactory, leave it alone. If dense blockage remains, investigate that bounded local behavior with a regression scenario before extending the routing architecture.
3. **Keep one route solution once accepted.** Legacy grid A* is neither BAR's QTPFS nor a necessary fallback of our active shared-field planner. Its temporary role is comparison/debugging. After visual acceptance and relevant regressions, CLEAN-002 can remove it while preserving the local fallback, shared heap and active hierarchy.
4. **Review future navigation work against actual needs.** NAV-004H is needed for buildings and other changing blockers. NAV-004I is the planned location for meaningful congestion detection and bounded recovery. Neither requires making the ordinary move order into a formation allocation system. Benchmarking or parallel execution should be considered only when the current measured bottleneck warrants it and according to the agreed testing policy.

The result to approve is a stable path from the player's command to authoritative movement in the registry, with terrain safety, responsive local steering and visible natural grouping. No additional implementation is proposed for approval by this review alone.

## Other project areas

- Simulation clock, registry, spatial grid, authoritative unit state, command ownership validation and interpolation are all necessary foundations. Keep the existing assembly boundary between simulation and Unity presentation.
- Selection rings are deliberately pooled and disabled on deselection. Retaining those objects is useful for repeated selection and avoids repeated creation/destruction. Their presence in the Hierarchy alone is insufficient reason to remove the pool.
- Development spawning, camera controls, input, unit prefab, obstacle markers and the frame-rate limiter are active development features. Preserve them.
- `UnitPresentation` iterates all units and visuals each rendered frame, while movement scans units and gathers separation neighbors on simulation ticks. These are possible future performance targets, particularly with many stationary units, but there is currently insufficient measurement to justify changing them. Measure the actual bottleneck first.
- The Unity template's `Readme.asset`, `TutorialInfo` and SampleScene are cleanup candidates. `SampleSceneProfile.asset` is referenced by both PC and Mobile URP assets, so retain it or migrate those references before removing it. Keep the active rendering assets and input configuration.
- Unity AI Navigation, Multiplayer Center, Visual Scripting and Timeline have no located gameplay C# usage. Review their serialized asset references, dependencies and planned use before uninstalling. Do not remove Unity modules or IDE integrations merely because a script search finds no references. Input System, URP, Test Framework and MCP are in active use.
- The performance documents and CSVs record past work and should remain available. The navigation architecture contains superseded movement experiments as historical implementation notes. A later documentation cleanup could distinguish the current rules more prominently while preserving the original ticket history and measurements.

## Proposed cleanup tickets (pending review)

### CLEAN-001 — Project baseline and template cleanup

Establish the Git baseline, correct the regular build scene, check asset references and remove confirmed unused template assets and empty development scripts. Review package dependencies separately. Verify Development opens, compiles and runs, and its visual and input assets remain functional. No navigation refactoring.

### CLEAN-002 — Retire legacy global A Star movement

Dependencies: acceptance of current hierarchical movement, including Play Mode review. Review the existing NAV-004I and PERF-002 requirements before retiring the comparison mode; update the agreed benchmark scope if an old/new comparison is no longer desired.

- Verify single-unit and 100–250-unit orders, obstacle traversal, blocked or unreachable clicks, replacement orders, repeated identical clicks, collision stability, interpolation and the bounded regional fallback. Exercise a 1,000-unit case when investigating scale.
- Make hierarchical navigation the default and sole production movement path.
- Remove the legacy mode, global `GridPathfinder`, pending path requests, legacy-only diagnostics and obsolete tests. Migrate tests that cover behavior shared by both modes; preserve simulation-only direct movement coverage as appropriate.
- Preserve the shared heap, reference route planner and hierarchical local fallback. Review public and serialized references before deleting enum values or changing constructors.
- Update the architecture, run directly relevant tests, and manually verify Development. Preserve the historical performance data. Standalone benchmarking remains subject to the approved testing policy.

### CLEAN-003 — Consolidate obsolete benchmarking and development diagnostics

After the decision in CLEAN-002, retain a small benchmark entry point that measures current navigation and presentation, with explicit scenario and navigation configuration. Remove historical replay/build variants that cannot reproduce their original implementation. Retain the useful route and active-field Gizmos, automated regression coverage and measurement CSVs. Avoid speculative optimization or unrelated gameplay changes.

## Recommended sequence

1. Establish the baseline and complete the outstanding final movement check in Unity.
2. Resolve remaining ordinary movement issues before advancing navigation functionality. NAV-004H and NAV-004I remain the next approved architecture tickets; MOV-004 remains a future drawn-arrangement feature.
3. Decide whether the legacy comparison is still wanted, then retire it once the hierarchical implementation satisfies gameplay needs. Consolidate obsolete tooling afterward.

There is no reason to maintain two full production movement implementations permanently. Equally, deleting the working fallback before validating the replacement would add avoidable debugging risk. The cleanup decision should be based on actual gameplay and regression results.
