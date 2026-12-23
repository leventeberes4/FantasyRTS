# NAV-003 · Hierarchical flow-field navigation architecture

**Status:** Approved (21 December 2026)  
**Dependency:** OPT-004  
**Scope:** Technical specification for subsequent implementation tickets

The navigation system calculates a shared high-level policy for compatible units and generates sector-local integration and flow fields on demand. A normal right-click sends selected units toward a common destination area, where they settle in available traversable space according to clearance and separation. Explicit individual final positions belong to the future drawn-arrangement command. Static navigation data, topology updates, route planning, field generation and local steering have separate responsibilities.

The initial configuration retains the 20 Hz simulation clock, 2-unit navigation cells and 16 × 16-cell sectors. It targets at least 1,000 active units. All numerical budgets and capacities below are provisional engineering settings for validation. Gameplay-specific movement profiles and future building rules remain design decisions.

## 1. System architecture and responsibilities

### Existing repository integration

| Existing file or class | Current responsibility | Planned integration |
|---|---|---|
| [NavigationGrid.cs](../Assets/_Game/Scripts/Simulation/NavigationGrid.cs) | XZ indexing, origin, cell centers, contiguous blocked flags, rectangle marking | Keep the coordinate contract and extend navigation data and mutation APIs. |
| [DevelopmentNavigation.cs](../Assets/_Game/Scripts/DevelopmentNavigation.cs) | Creates the grid from scene obstacle bounds in Awake and draws Gizmos | Scene adapter supplies initial footprints and optional debugging. Runtime topology data comes from simulation changes. |
| [GridPathfinder.cs](../Assets/_Game/Scripts/Simulation/GridPathfinder.cs), [PathfindingHeap.cs](../Assets/_Game/Scripts/Simulation/PathfindingHeap.cs) | Grid A*, reusable indexed costs/parents/stamps, reusable heap, corner checks and segment traversal | Retain for compatibility, individual/regional fallback and correctness comparisons. Reuse its heap/storage principles in new searches. |
| [MoveCommandInput.cs](../Assets/_Game/Scripts/MoveCommandInput.cs), [MoveCommand.cs](../Assets/_Game/Scripts/Simulation/MoveCommand.cs) | Input produces an immutable snapshot of player, unit IDs and order destination | Preserve public command semantics. Navigation consumes validated simulation orders. |
| [MoveCommandQueue.cs](../Assets/_Game/Scripts/Simulation/MoveCommandQueue.cs) | Validates ownership and existence at submission and execution, publishes the shared destination for normal group movement | Preserve validation and shared group intent. Publish exact per-unit destinations only for explicit arrangement orders. |
| [UnitRegistry.cs](../Assets/_Game/Scripts/Simulation/UnitRegistry.cs), [UnitState.cs](../Assets/_Game/Scripts/Simulation/UnitState.cs) | Authoritative unit ID, owner, position history, speed, radius, destination and spatial index | Retain authority. Associate a movement profile and navigation order generation with each navigation state. Publish command, removal and teleport invalidations. |
| [MovementSystem.cs](../Assets/_Game/Scripts/Simulation/MovementSystem.cs) | Budgeted per-unit route cache, directed movement, local separation and swept segment checks | Delegate global navigation to a navigation service. Consume directions and retain local steering and position updates. |
| [SimulationClock.cs](../Assets/_Game/Scripts/Simulation/SimulationClock.cs), [SimulationDriver.cs](../Assets/_Game/Scripts/SimulationDriver.cs) | 20 Hz tick dispatch, scene wiring and input-before-movement subscription order | Own explicit navigation tick phases, configuration, executor and disposal. |
| [UnitPresentation.cs](../Assets/_Game/Scripts/UnitPresentation.cs), [UnitVisual.cs](../Assets/_Game/Scripts/UnitVisual.cs) | Per-frame read-only interpolation and visual lifecycle | Continue reading registry positions using TickFraction. |
| [MovementBenchmark.cs](../Assets/_Game/Scripts/MovementBenchmark.cs), [MovementMetrics.cs](../Assets/_Game/Scripts/Simulation/MovementMetrics.cs) | Standalone benchmarks and tick/search measurements | Add hierarchy, field, scheduling, cache, latency and allocation measurements. |

The simulation assembly `FantasyRTS.Simulation.asmdef` currently has `noEngineReferences: true`. Keep the initial implementation testable as plain C# without scene objects. Future Unity Jobs/Burst execution belongs behind a simulation-owned interface in a separate adapter assembly. Actual package/API choices belong to that implementation ticket.

Proposed new types (names are intentional interfaces for implementation, not existing classes):

| Proposed type | Responsibility |
|---|---|
| NavigationWorld | Own grid data, movement profiles, revisions, dirty regions and obstacle transactions. |
| SectorTopology | Build sector components, portals, gateway graph and local transition data from a navigation snapshot. |
| NavigationPlanner | Own accepted navigation requests, shared high-level policies, unit/group subscriptions and recovery. |
| SectorFieldBuilder | Generate a sector integration and direction field from canonical seeds. |
| NavigationFieldCache | Own bounded field storage, deduplication, handles, pins and eviction. |
| NavigationWorkScheduler | Manage bounded work slices, scratch reservations, jobs and publication. |
| NavigationAgentState | Store per-unit navigation references, final slot, order generation, progress and recovery state. |

Logical tick flow:

```text
validated commands -> order subscriptions and shared destination or explicit final positions
navigation edits -> revisioned topology
topology + destinations -> shared high-level policy
policy + sector -> cached integration/direction field
unit state + field -> desired displacement -> local steering + terrain validation
                                       -> UnitRegistry.SetMotion
                                       -> UnitPresentation interpolation
```

Only the simulation thread commits orders, edits, route/field handles and positions. Worker inputs are value data and immutable navigation snapshots.

## 2. Concrete data structures and ownership

Use dense row-major indices `cell = z * width + x`, following NavigationGrid. World positions retain the existing half-open map bounds and XZ convention. The map origin supplies the navigation plane Y.

### NavigationWorld data

| Data | Representation | Ownership |
|---|---|---|
| Static walkability | byte flags per cell | NavigationWorld, loaded from map adapter |
| Dynamic occupancy | uint footprint reference count per cell | NavigationWorld, updated by obstacle transactions |
| Traversal cost | ushort per cell, positive values, default 1 | NavigationWorld |
| Terrain/profile eligibility | bit flags per cell and immutable profile table | NavigationWorld |
| Profile center walkability | byte per cell/profile | Derived topology snapshot |
| Allowed transitions | byte 8-direction mask per cell/profile | Derived topology snapshot |
| Component ID | int per cell/profile, -1 for unreachable/blocked | SectorTopology |
| Sector descriptors | contiguous array of bounds, revisions and graph ranges | SectorTopology |

Blocked cells are represented separately from positive costs. The initial land profile uses the current default capsule radius of 0.5 units. Round a unit's required clearance upward to a supported profile radius (initial clearance increment 0.5 units). Profiles contain a stable ID, radius, allowed terrain flags and integer traversal-cost multipliers. Movement speed stays on UnitState and does not change profile compatibility. Provision for four concurrent profiles initially; profile selection and future terrain meanings are configuration, with unsupported profiles failing explicitly or using an existing compatible larger-clearance profile. Do not silently use a profile with inadequate clearance.

Build center walkability by testing a disc of the profile radius at each cell center against blocked cell footprints and map edges. Build directed edges by testing the swept disc between eligible neighboring centers. For diagonals, require both orthogonal side cells to be eligible as well. Use deterministic geometric comparisons with a documented small tolerance consistent between bake and runtime. A blocked square is treated as its full XZ footprint. Out-of-map is blocked. Live steering uses the same swept-disc rule for arbitrary world positions. Center sampling alone is insufficient for world positions or movement between cells.

Initial transition cost uses the existing 10/14 cardinal/diagonal metric multiplied by the positive traversal cost of the cell being entered, including the movement profile multiplier. Quantize multiplier to positive integers; cost 1 with multiplier 1 reproduces the existing standard terrain metric. Use directed edges because entering cells of different costs can make reverse costs unequal. Use unsigned 32-bit integration/edge cost with `uint.MaxValue` reserved for infinity, and calculate sums in wider integers before saturating. Validate configuration so supported maps have finite path costs below the sentinel.

### Agent and shared state

Store navigation state in a reusable dense array of slots, indexed by a reusable mapping from the registry's monotonic UnitId to slot. Registry remains owner of physical unit state. An agent record contains:

```text
UnitId, OrderGeneration (ulong), ProfileId
GroupHandle, PolicyHandle, FieldHandle
AssignedDestination (shared anchor or exact XZ + map Y), GoalCell, GoalSector, GoalComponent
CurrentSector, next crossing (when committed), state enum
last progress tick/cost/position, recovery attempts, retry tick
```

Group records own a stable GroupId, issue tick, player ID, shared anchor or explicit per-unit destinations, and a list of compatibility partitions. Policy and field handles are generation-checked indices into reusable pools. Removing an agent releases all its subscriptions and pins. Identical world positions, reused pool slots and repeated commands cannot identify a request by themselves. Monotonic order generations reject stale results.

Provision initial pools for 2,048 registered agents and at least 1,000 active movers. Grow only at explicit scene/load capacity changes. If a runtime capacity is reached, preserve the unit registry and accepted destination, expose a resource-wait state and resume when space becomes available. Do not silently drop orders. Reuse indexed arrays, lists with reserved capacity, ring-buffer work queues, scratch heaps and result buffers. Allocate cache/graph/scratch storage before steady movement. Managed dictionaries, if used by the plain C# reference, must be pre-sized and kept out of per-cell and per-unit per-tick allocation paths.

## 3. Navigation request lifecycle

One validated MoveCommand results in a single group navigation request. MoveCommandQueue maintains whole-order ownership/existence validation both at submission and execution. Duplicate target IDs are canonicalized at acceptance (stable first occurrence). Normal right-click movement assigns a shared destination to the group; there are no rectangular destination offsets or fixed formation spacing. Single-unit commands retain the exact clicked location when valid.

Resolve a group click that lacks clearance or lies inside an obstacle to the closest eligible center in the reachable profile region, sharing that anchor across compatible units. A valid but disconnected destination remains unreachable. The intended clicked point determines the destination area; resolved anchors can differ across incompatible profiles or disconnected origin regions. Arrival uses physical occupancy and clearance within a compact area around the common click. Units may touch at rest. No artificial resting gap is required. A moving unit can complete its order at a clear position when nearby group traffic obstructs its final approach within that area. Reissuing the same anchor preserves settled positions. Individual final destinations remain available for explicit arrangement commands.

For each agent:

1. Advance order generation and release old subscriptions, route and field pins. A repeated same-destination command is also a new generation.
2. Record the shared anchor or explicitly assigned position in registry and agent state. Resolve its goal cell and verify live profile eligibility and endpoint clearance. Invalid/out-of-map explicit destinations fail; an obstructed normal group click can resolve to nearby reachable space as described above.
3. Partition by movement profile, destination sector and goal component within that sector. Each partition contains a canonical sorted, deduplicated set of goal cells. Source sectors are collected from all member positions. Different origins subscribe to the same partition policy.
4. Request a high-level policy for the partition key. Deduplicate identical requests across groups and agents. A unit already in its assigned sector and component may begin its terminal approach immediately if the exact segment is valid.
5. Request the required local sector field for each occupied source sector, deduplicating by content key. Assign the ready field only when its key, navigation revisions and current sector match the latest order. Pre-request the next sector only when the unit is nearing a selected portal (within four navigation cells).
6. Follow the field toward the destination sector/component. Normal group movement settles at the anchor or in available reachable space around already settled units. Explicit arrangements use terminal navigation to each assigned exact position. Release shared references after arrival.

Use one pending agent subscription per unit and one pending work item per canonical policy/field key. A group can contain several compatible partitions but cannot create per-unit full-map routes. Keep subscribers in reusable index lists with removal links. Drop queued work with no subscribers unless an explicit prewarm request owns it. In-flight orphan results may complete into scratch and are rejected or retained only if their keys remain valid and cache admission permits it.

```text
AcceptGroup(validatedOrder, slots):
    for (unitId, exactSlot) in slots in original allocation order:
        invalidatePreviousGeneration(unitId)
        if registry still contains unitId and exactSlot is eligible:
            add unit to partition(profile, goalSector, goalComponent)
        else mark invalidDestination for this unit
    for partition in stable key order:
        policy = findOrRequest(canonicalPolicyKey(partition))
        attach current-generation agents
        request fields for distinct occupied source sectors

Publish(result, tick):
    if result.key revisions != current required revisions: discard
    for subscriber in stable unit/group ID order:
        if registry missing or subscriber.generation != agent.generation: detach
        else if result matches current sector, destination partition and dependencies:
            acquire result and replace old handle
```

When a policy or field is unavailable, the agent holds directed movement. It may take a direct path to its assigned exact slot only if the entire segment is valid for its profile and crosses only default-cost terrain. This is a safe fast path, shared with the legacy A* direct-check concept. No partial unverified straight-line movement toward an obstacle is permitted. Local separation continues under the terrain constraints below.

## 4. Sector and portal representation

Divide the grid into 16 × 16 cells by default. Allow positive configurable sector dimensions; start with square sectors. Edge sectors are clipped to the actual grid size, without phantom walkable cells. The current 100 × 100 grid has 7 × 7 = 49 sectors, including clipped 4-cell edge strips.

```text
sectorX = x / sectorWidth
sectorZ = z / sectorDepth
sectorId = sectorZ * sectorsAcross + sectorX
localCell = (z - sectorMinZ) * sectorStride + (x - sectorMinX)
```

Use the configured sector width as stride and flag unused cells in clipped sectors blocked.

For each movement profile, connected components within a sector follow its valid directed transition mask. The initial costs and eligibility permit symmetric traversability even when directed costs differ. A component labels cells connected by valid transitions within sector bounds.

At each shared cardinal sector boundary, group contiguous traversable crossing pairs into portal spans. Record each exact gateway pair within the span. One gateway node is one eligible boundary cell in its sector. Deduplicate by cell if a cell participates in several portals. Store cross-sector connections as directed edges with the original traversal cost. V1 permits cardinal crossings across sector boundaries; diagonal transitions remain available inside sectors. This avoids ambiguous four-sector corner transitions. With the no-corner-cut rule, valid cross-boundary diagonal connections have an orthogonal alternative, so this choice preserves connectivity, though some routes may cost more than unrestricted full-grid A*.

Proposed data:

```text
Sector { id, minX, minZ, width, depth, revision, componentRange, gatewayRange }
Portal { sectorA, sectorB, profileId, boundarySide, firstPair, pairCount }
GatewayPair { aCell, bCell, aNode, bNode, costAB, costBA }
GatewayNode { id, sectorId, cell, componentId, edgeRange }
Edge { destinationNode, cost, kind (IntraSector/CrossSector) }
```

Gateway IDs are stable for a topology snapshot and derived deterministically by sector and cell order. Portal IDs are handles scoped to the snapshot. Never retain bare indices across graph revisions.

Build directed intra-sector edges between all reachable distinct gateways in the same component, weighted by the shortest sector-constrained path cost. Run one bounded reverse integration per destination gateway and retain its distances to the other gateways, then release scratch. Use the same profile transitions and integer costs as field generation. Store a contiguous adjacency table (forward and reverse) per sector, with offsets and counts. Keep topology segments in sector-owned buffers so an edit replaces only affected segments. Reserve compact per-sector storage for worst-case boundary nodes `2 * width + 2 * depth - 4` (handle 1-cell dimensions using distinct boundary cells). A full 16 × 16 sector has at most 60 boundary nodes. Each profile may require up to 3,540 directed intra-sector edges in a full sector; actual edge count depends on topology. Graph memory grows with sectors and profiles and is explicitly tracked.

### Shared high-level route policies

A policy is a reverse shortest-path solution over the gateway graph. Its goal is a destination sector/component and canonical set of goal cells inside that component. Seed the destination sector with a local multi-source integration from its goals; use the resulting distances at its gateways as graph seeds. Reverse Dijkstra over incoming graph edges then computes cost-to-go labels for gateway nodes. A high-level route is the descending sequence of gateway transitions according to these labels. Store the chosen next gateway for diagnostics and optional route extraction. The policy covers every reachable origin sector and is shared by compatible agents. Early termination is allowed only after all needed source-sector gateway labels are final; the initial implementation computes the complete reverse policy to support new origins and field seeds consistently.

```text
BuildPolicy(goalSector, goalCells, profile, graph):
    goalDistances = reverseSectorDijkstra(goalSector, goalCells at cost 0)
    graphLabels = Infinity
    for gateway in goalSector sorted by id:
        seed graphLabels[gateway] with goalDistances[gateway.cell]
    while heap has unprocessed node:
        v = extract lowest (cost, nodeId)
        for incoming edge u -> v in stable order:
            relax graphLabels[u] using edge.cost + graphLabels[v]
    return immutable labels and deterministic next-hop choices
```

Break equal-cost choices by target node ID, then stable edge order. Use the reusable indexed heap pattern with graph node count capacity. Unreachable gateway labels remain infinity. A high-level policy may be queried from any source sector; no independent full-map A* is required per unit to reach that policy's goal sector.

## 5. Integration and flow field algorithms

### Sector integration

For a sector relevant to a policy, seed all eligible gateways leading out of it with the lowest cross-edge cost plus the adjacent gateway's finite policy label. For the destination sector also seed its goal cells at zero. Each gateway seed records the exact cross-sector transition that attains the lowest cost (tie by adjacent cell ID). If a cell has multiple seeds choose the lowest cost and tie by canonical seed order. Omit infinite seeds. Computing all exit seeds gives units within a sector the best local decision for their own position without individually routing to one portal center.

Run reverse Dijkstra inside the sector. Use reusable contiguous `uint distance[sectorCapacity]`, byte directions and a heap, initialized only over the local sector cells. Store infinity for blocked and unreachable cells. Use eight neighbors within the sector. For incoming edge `u -> v`, relax using the cost of entering `v`, not entering `u`.

```text
BuildSectorField(sector, seeds, profile, snapshot):
    initialize local distances to Infinity and directions to Unreachable
    insert finite seeds into indexed heap
    while heap not empty:
        v = extractMin()
        for each legal incoming transition u -> v inside sector:
            candidate = saturatedAdd(distance[v], edgeCost(u, v))
            if candidate < distance[u]:
                distance[u] = candidate
                decreaseOrInsert(u, candidate)
    for each eligible local cell u with finite distance:
        choose legal successor v minimizing edgeCost(u,v) + distance[v]
        include valid external seed transitions and terminal seed candidates
        require chosen total == distance[u]
        on ties choose terminal if its cost is zero, else lowest canonical successor cell
        set direction to chosen successor or Terminal
    publish immutable distance/direction arrays
```

For terminal fields used entirely inside a destination sector, restrict transitions to that sector and seed only the assigned cell. For an eligible cell choose a successor only when the equation above holds; positive edge costs force the policy distance to decrease strictly across both intra-sector and crossing edges. No directions exist from unreachable cells or blocked cells.

Direction codes are fixed: 0=N (+Z), 1=NE, 2=E (+X), 3=SE, 4=S, 5=SW, 6=W, 7=NW, 8=Terminal, 255=Unreachable. An external direction is legal only for a valid gateway pair in the published snapshot. The crossing target is the neighboring cell center.

Because local integration seeds use actual adjacent policy labels and transition costs, crossing yields the same decreasing global cost as a local successor. At the receiving sector, continue from its matching field; hold at the boundary-side center if the neighbor field is still pending. Validate the crossing itself before moving, and prefetch the neighbor field while approaching the crossing. Seed generation and local transition masks must agree with the topology epoch. A field that cannot reproduce a finite gateway label is a topology-consistency error, not a cue to guess a direction.

### Shared settlement and explicit final destinations

Normal movement uses a common destination policy. Units move toward the click, anticipate nearby disc collisions, pass or slow when necessary, and settle at physical contact within the compact goal area. The area may grow as members arrive to accommodate the group and terrain. Resting positions follow from actual movement and occupancy. There is no radial candidate placement, resting-slot reservation, or per-unit arrival search. Settled units hold their positions. The local steering checks relative neighbor motion over a short horizon and uses the previous heading to reduce repeated direction changes.

Future [MOV-004 — Drawn destination arrangements](../tickets/MOV-004_DRAWN_ARRANGEMENT.md) introduces right-click-and-drag line or curve input. Sample positions by arc length according to drawn length, unit count and physical clearance. Validate the individual endpoints and share policies among compatible assignments. The drawing determines the final arrangement; each unit's travel route is still determined by navigation. The exact-position terminal machinery below supports that future command.

The following exact-position handling applies to single-unit orders and the future explicit drawn-arrangement command.

The shared policy guides toward a viable component of the assigned goal sector. It may lead two units toward the same portal or goal seed. As soon as an agent reaches its assigned goal sector/component, it uses terminal navigation to its own slot:

1. If a straight segment to the exact slot is clear and default-cost, move toward it directly.
2. Otherwise request a sector-local integration field keyed by the assigned goal cell, sharing with agents assigned to that cell. If an initial field-generation backlog exists, use a budgeted regional A* route within that sector for a rare individual fallback, with the same profile edge rules. Prefer the already-ready reusable solution.
3. At the assigned goal cell center, validate the final short segment to the exact world coordinate, approach it and clamp the final step. Mark arrived and clear Destination only at the exact slot within the existing arrival tolerance (initially 0.001 units). No popularity-based reassignment of formation slots.

If the exact slot is blocked, report invalid/unreachable instead of snapping to a different cell. An agent in a different local component must continue its high-level policy until it reaches the correct component. One field can guide through many sectors, but a destination cell field is generated only when terminal navigation requires it. This avoids eagerly building hundreds of terminal fields for a large group.

## 6. Cache keys, invalidation and memory management

Use structural keys, with hashes for lookup and equality checks to prevent hash collisions from merging different fields.

| Cache object | Canonical key |
|---|---|
| High-level policy | Map instance ID, graph epoch, profile ID/revision, goal sector/component, sorted distinct goal cells |
| Destination seed integration | Map ID, goal sector, local revision, profile ID/revision, sorted distinct goal cells |
| Sector field | Map ID, sector ID, local navigation revision, profile ID/revision, sorted seed descriptors (local cell, initial cost, terminal/crossing, crossing target cell and relevant boundary revision) |
| Terminal field | Same sector field key with single goal cell and zero-cost terminal seed |

The field key includes every destination/portal input and revision that affects its contents. Two policy handles with identical canonical local seeds can use the same local field. Portal identity uses cell pairs and boundary revision, rather than a transient graph index. If a profile or sector revision changes, a previous key cannot be treated as valid. Unreachable/no-path results can be negatively cached using the same policy key, and their validity expires on the relevant revision change.

Use a bounded pool of immutable field blocks. Initial 4 MiB total field cache budget and 4,096 maximum entries. Each 16 × 16 field stores 256 uint integration values and 256 byte directions (1,280 bytes), so the byte budget permits 3,276 full fields before descriptor overhead. Account actual allocated payload, key, seed and handle storage against the cap, and reduce the admissible entry count accordingly. Permit an independently bounded initial 8 MiB high-level policy cache (including graph labels/next-hop arrays per key). Topology, profile arrays and work scratch have separate capacity accounting. Provision from grid dimensions/profile count and expose memory counters; refuse configurations exceeding reserved capacities with a clear error before activation.

Cache behavior:

- A key is either missing, pending, ready, negative or invalid. Deduplicate pending builders and allow multiple subscribers.
- Ready fields have pin counts for active agents, scheduled crossing prefetch and active worker references. Policy handles are similarly pinned by active partitions. Cache evicts unpinned ready/negative entries deterministically by least-recently-used simulation tick, then canonical key. Cancel unowned queued work before evicting ready storage.
- On invalidation, remove key from lookup immediately. Retire its handle and release its memory only when no readers/workers own it. Invalid handles cannot be sampled. Handle generation changes on reuse.
- If all entries are pinned, queue admission under the memory budget. Release no-longer-current fields on transitions, terminal arrival and invalidation. Do not allocate outside the cap or evict referenced data. Drop speculative prefetch before active requests and grant waiting admissions fairly in order. If a configuration cannot accommodate the active working set, report memory-pressure wait and use a bounded direct/regional fallback where valid.
- Temporary work buffers come from bounded scratch slots. Publication copies or transfers ownership into a reserved cache slot; do not retain hidden duplicate field arrays. Reserve result storage before issuing work. Include peak retired/scratch bytes in diagnostics.

Report hits, misses, deduplicated subscriptions, builds, invalidations, evictions, negative hits, active pins, bytes used, scratch bytes and capacity waits.

## 7. Dynamic obstacle update lifecycle

NavigationWorld will support simulation-owned footprint transactions. Future building/wall/gate systems supply obstacle ID, cell rectangle or cell list, enable/remove operation and optional traversal-cost changes. Obstacle ownership is tracked by stable ID and occupied-cell reference counts, so destroying one of two overlapping obstacles cannot open the cell until both are removed. Scene colliders only supply initial map geometry through DevelopmentNavigation.

All changes apply at a tick boundary after accepted gameplay mutations and before planning/steering. Reject duplicate obstacle IDs on add; removal uses the stored footprint; a move/gate state change is an atomic replace. Walkability, cost, profile eligibility and live safety checks immediately reflect committed edits. For newly blocked cells currently occupied by units, do not invent building placement rules. Report trapped/obstructed agents and stop movement until a legal egress or explicit simulation relocation is available. The building ticket must decide whether to forbid placement over occupants.

```text
ApplyEdits(edits):
    sort edits by authoritative sequence
    validate and apply each footprint transaction
    affected = edited cells expanded by maximum profile radius + one transition
    mark overlapping sectors and incident borders dirty
    increment affected local/boundary revisions
    invalidate affected local fields and cancel obsolete work
    publish immediate blocked/cost overlay for live movement checks
    enqueue bounded profile masks, components, gateways and local edge rebuild

CommitTopology(result):
    if input revisions still match:
        replace the rebuilt sector/boundary graph segments atomically
        increment graph epoch and publish new immutable graph directory
        invalidate old policy lookup keys and enqueue active partitions for replan
    else discard result and resume rebuild for latest revision
```

Dirty sectors and incident portals are removed from available navigation immediately. Agents in them may only use a fully validated direct path or hold; agents elsewhere may follow their unaffected current finite field to a safe cell but cannot cross a dirty boundary. All arbitrary steps are validated against the live edit overlay. Cost changes also mark sectors dirty so the old integration is not consumed as if it represented the new costs.

Rebuild profile masks in the expanded region, components and intra-sector edges only for affected sectors, and gateway pairs on incident boundaries. If a shared boundary changes, both endpoints' intra-sector topology is replaced. Publish the connected set of dirty sector replacements atomically for that transaction batch. Unchanged topology segments are reused. Overlapping edits coalesce to the latest revision and obsolete results are discarded. Keep a memory-bounded active snapshot and in-flight staging blocks; never mutate job-readable arrays in place.

On graph publication, conservatively invalidate all high-level policy keys by graph epoch because a newly opened shortcut may improve remote routes. Refresh active partitions lazily, sharing by updated key. Unaffected sector fields remain cached and can be reused when the new policy yields identical canonical seed descriptors and revisions. While a new policy is pending, an old-epoch agent may use its current unaffected field only within its current sector and stop before crossing; never use it to enter a different sector. Once a new matching policy/field is available, release the old handles and resume. This is a conservative V1 dependency strategy: local topology is rebuilt locally, while high-level policies are recalculated only on demand. A future optimization can prove unaffected route dependencies more precisely.

## 8. Local steering and destination handling

MovementSystem remains the sole owner of authoritative motion writes. It samples a direction from the current valid field, preserves the lateral position of a shared mover along a valid field direction, computes `speed / TickRate` displacement and applies existing spatial-index neighbor separation. Global navigation does not include moving units in the integration grid. Separate transient crowd congestion from static topology changes.

Shared movers sample the valid field direction from their actual position each tick. A swept-disc test validates the resulting segment. Exact cell centers remain safe fallback targets if the continuous segment cannot be traversed. Gateway crossings retain sender and receiving field leases until the receiving sector is reached. Single-unit exact and terminal movement remain segment-clamped, with no unsafe corner cuts.

```text
for unit in stable UnitId order:
    desired = planner.SampleDesiredStep(unitId, currentPosition, tick)
    proposed = clampToSpeedAndSegment(desired)
    if liveSweptDiscValid(currentPosition, proposed, profile):
        stage directed step
    else stage hold and request bounded local recovery

collect pairwise separation corrections using staged/current spatial positions
for unit in stable UnitId order:
    correction = clampMagnitude(sum, separationLimitPerTick)
    candidate = stagedPosition + correction
    accept correction only if live swept disc is valid for the movement,
        full previous-to-candidate interpolation segment is valid,
        and candidate can legally rejoin the current waypoint/field
    commit one position sample and destination via UnitRegistry.SetMotion
```

Retain the current separation caps as starting values (4 units/second and at most 80% of directed movement speed per moving unit). Keep steering constrained to walkable profile cells and avoid crossing non-committed sector boundaries. If full correction is invalid, try deterministic components X then Z and smaller magnitudes (1/2 and 1/4) within the same cap, then hold. No teleport through a wall or unrestricted push. Use the existing XZ spatial partition for neighbor discovery, pre-size reusable result buffers and retain previous/current authoritative position history exactly once per tick.

Congestion handling:

- Track best descending integration cost or distance to committed local target and last tick of meaningful progress. After 20 ticks without progress (initially progress of at least 0.25 cell of travel toward target, or a decrease in field cost), mark congested. Paused agents waiting for a field or topology are tracked separately and excluded from stuck checks.
- Retry a safe alternate legal neighbor only within the current sector/component. Choose the lowest finite integration value among viable neighbors with a valid swept segment, tie by cell ID, and reject a move that increases cost beyond one cardinal default-cost step. Enforce a short cooldown (10 ticks) before changing local recovery direction again.
- If still congested after two such attempts, request one bounded regional fallback using the static profile grid and rejoin the shared policy. A region can include the current sector and one adjacent sector. Any transient crowd penalty used for that unit is local scratch, and the shared topology/cache remains unchanged. Initially use static costs plus the deterministic local step choices. Reserve temporary congestion costs for review if the tests require them.
- After three unsuccessful recovery attempts or 100 ticks without useful progress, report Stuck and hold; retry once after a 40-tick cooldown if topology or local occupancy changed materially, otherwise require a new order. Detect change by sector revision or fewer overlapping neighbors at the blocked step. Limit outstanding recovery requests to one per agent. A new accepted order resets the recovery counter.

These are bounded local recovery heuristics. The architecture does not guarantee overlap-free motion in dense bottlenecks. A normal group order can settle in reachable vacant space around its shared destination. An explicitly assigned exact position remains authoritative; if occupied by another unit, allow waiting and separation using the stated limits and expose stuck status.

## 9. Job scheduling and synchronization strategy

Use the existing SimulationClock as the authority for timing. Define explicit orchestration in SimulationDriver instead of relying on arbitrary subscriber registration timing:

1. Apply validated commands, authoritative footprint edits and unit removals.
2. Commit eligible completed navigation work in stable sequence order, after checking revisions and subscriber generations.
3. Build/admit bounded navigation work and run reference slices.
4. Sample ready policies/fields, move units, validate and apply separation.
5. Finish state changes, update diagnostics and expose immutable snapshots for presentation.

All expensive operations are expressed as resumable, bounded slices. Scratch state stores cursors, queues, heaps, labels and output buffers. Each iteration counts actual operations (including heap/edge/neighborhood work). No single slice may hide an unbounded sort, full-map reset, graph rebuild or monolithic fallback. The existing per-tick count of 64 individual searches remains the legacy mode default. The new scheduler budgets actual work:

| Provisional budget per simulation tick | Initial cap |
|---|---:|
| Profile/clearance transition tests | 4,096 |
| High-level graph edge inspections | 32,768 |
| Sector integration and topology edge inspections | 16,384 |
| Regional-fallback edge inspections | 2,048 |
| Publication/admission records | 64 |
| Concurrent scratch tasks | 8 |

Each cap counts operations cumulatively across all tasks of that category in the tick. Initialization and result publishing use their own bounded cursors and preallocated buffers. Tune via measured standalone workloads; these are not guarantees of wall-clock duration. If a slice exhausts budget, preserve its cursor for the next tick. Use stable priority classes (safety rebuild, demanded current policies/fields, recovery, prefetch) and FIFO sequence within class. Reserve at least one quarter of each applicable work budget for oldest active gameplay demand when it exists, excluding invalid input; unused reserve returns to the oldest valid queue. Thus continuous edits or repeated commands do not permanently starve unrelated runnable requests. Cancel obsolete tasks instead of leaving them in the queue.

### Reference and future parallel executor

Define a plain C# interface with equivalent behavior in both execution modes:

```text
NavigationWorkItem { sequence, kind, key, immutableInputHandle,
                     inputRevisions, cursor, reservedScratch, reservedOutput }

INavigationExecutor:
    RunSlice(workItem, maxOperations) -> SliceResult
    ScheduleSlice(workItemSnapshot, maxOperations) -> ExecutionToken
    TryCollect(token) -> SliceResult or NotReady
    Release(token) after completion

NavigationPlanner:
    AcceptGroup(group, slots, tick)
    InvalidateUnit(unitId, reason, tick)
    OnNavigationEdits(editBatch, tick)
    Advance(tick, budgets)
    TryGetDesiredStep(unitId, position, maxStep) -> StepResult
    RemoveUnit(unitId)
```

Initial driver runs slices synchronously through RunSlice using integer costs, stable IDs, reusable managed arrays and deterministic priority. Stage each result for publication at the next tick's commit phase, matching the future parallel schedule. Future Jobs/Burst adapter owns NativeArray-style contiguous buffers, independent scratch per job and immutable input views. No ECS conversion is required. Do not introduce Unity engine references into the current plain C# simulation core. Avoid managed collections and callbacks inside kernels; only the adapter handles job scheduling and lifetime. Keep a scalar reference for tests and comparisons.

For deterministic simulation application, schedule a logical slice with sequence and a predetermined publication tick (initially issue at tick T, publish at T+1). A future worker computes the slice from an immutable input/scratch checkpoint into exclusive result storage. At its publication tick collect completed results in sequence order. If a job misses its logical deadline, execute the same already-budgeted bounded slice using reserved main-thread scratch, publish that result and retire the late job output when it is safe to release. Never block the simulation waiting for an arbitrary job. If no worker slots are available, execute the slice on the reference path at its logical deadline. Never execute duplicate slices against shared mutable state. Reserve enough reference scratch for this fallback and cap orphaned worker slots. Synchronous reference and job mode must use the same logical slice schedule and commit order, giving the same application tick and output for the same orders and world changes. No time-based priority or worker completion order affects authoritative decisions.

Each result includes its key, sequence, input revision set and order/handle generations. Discard invalid results before publication. Jobs never write UnitRegistry, live revisions or published arrays. Slot eviction/disposal waits for readers through ownership references, outside the tick hot path. On scene shutdown, stop admission and complete/dispose outstanding workers before freeing buffers.

This design supports authoritative simulation on a future server. Existing floating-point local motion is not asserted to be cross-platform lockstep deterministic; the required invariant is stable authoritative application of navigation results. Networking itself remains outside the implementation scope.

## 10. Failure and recovery behavior

| Condition | Authority action |
|---|---|
| Unit removed or newer order supersedes request | Cancel subscriptions, release old handles, ignore stale outputs by generation. |
| Goal out of bounds, blocked, insufficient clearance or disconnected | Resolve an obstructed shared click to the nearest reachable eligible anchor when available. For an invalid explicit position, out-of-bounds click or unreachable valid destination, report invalid/unreachable and clear the affected order. A new order can retry. |
| Pending policy/field capacity or work | Hold or use a fully validated direct route; resume upon valid publication. Distinguish resource wait from unreachable and expose wait age. |
| Field invalid, graph epoch stale or portal dirty | Stop before crossing; use current unaffected sector only under the revision rules in section 7. Re-request once per current key. |
| Unit off a valid center but on traversable terrain | Test current-center rejoin or bounded regional search; never snap across terrain. |
| Unit outside map or trapped by newly blocked footprint | Hold, report trapped; explicit simulation relocation or legal egress required. |
| Exact terminal segment invalid | Stop/replan from a valid cell to the assigned goal; if clearance invalid, fail destination. |
| Repeated congestion | Apply bounded recovery and cooldown in section 8. |
| Negative result cached before terrain change | Relevant revision invalidates entry so later order can retry. |
| Arithmetic overflow or consistency error | Reject invalid map/profile configuration or invalidate result with diagnostics. Do not publish partially computed data. |

All ready field directions must lead to a finite lower cost or a valid terminal. A path that repeatedly revisits a cell is a diagnostic failure. Fallback work uses the same cancellation, generation and budget rules. Existing GridPathfinder remains available, but its full-map TryFindPath is monolithic. The fallback implementation ticket must provide a sector/region-bounded, resumable adapter using its cost and transition rules before using fallback in the hot tick. No unlimited synchronous full-map fallback for groups.

## 11. Integration with existing simulation systems

- **SimulationDriver:** initialize NavigationWorld from DevelopmentNavigation.Grid after Awake, configure planner/work budgets, own lifecycle, preserve the existing public Clock and Commands. Maintain legacy MovementSystem configuration for comparison behind one explicit navigation mode setting.
- **MoveCommandQueue:** keep validation, publish a shared anchor for normal group movement and exact positions for future explicit arrangements, and attach group/agent request generations. Only the authoritative queue or simulation edit/teleport path can create navigation orders.
- **UnitRegistry:** preserve ID allocation, owner and position/history APIs. Add order/teleport/removal notifications with reason and latest state. Registry remains sole owner of UnitState. Keep spatial membership updated on each final motion commit. Separate route invalidation from movement sampling so intermediate steps cannot become new orders.
- **MovementSystem:** consume planner directions, preserve movement speed, existing bounded separation and the one-tick interpolation collapse after arrival. Apply profile-aware terrain validation on steered and interpolated segments. Keep the existing per-unit pathfinding queue as the legacy/fallback comparison mode until migration is validated.
- **DevelopmentNavigation:** retain initial static obstacle marking and Gizmos. Add read-only sector boundaries, portal spans, dirty states, integration and arrows debugging in later tickets. Runtime edits enter NavigationWorld via simulation transactions, with visual changes observing simulation state.
- **Presentation/input:** UnitPresentation and UnitVisual continue per-frame read-only sync. UnitSelection and MoveCommandInput continue targeting entity IDs and ground positions. Navigation fields never mutate visual transforms or input state.

Keep the current pure simulation APIs and Edit Mode tests functional during migration. The scene adapter can convert Unity vectors to the simulation's System.Numerics.Vector3. New navigation kernels use integer cell/graph IDs and small value records.

## 12. Migration plan from individual A* movement

1. Establish profile-aware grid and sector representation beside the current NavigationGrid behavior. Verify coordinate and walkability parity for the current simple scene.
2. Build the portal graph and compare local connectivity/weighted cost with the existing A* fixture maps. Add immutable snapshot revisions and deterministic regeneration tests.
3. Generate local integration/direction fields and test each direction and cost. Introduce shared policies and caches independent of unit motion.
4. Introduce navigation request subscriptions and scheduling behind a driver mode flag. Maintain both legacy and hierarchical modes, using the same validated commands and UnitRegistry. Test that group sharing and invalidation behave correctly.
5. Integrate field consumption and local steering using the existing movement tick and visual interpolation. Integrate exact-slot terminal navigation and budgeted fallback before enabling hierarchical mode in Development.
6. Add localized obstacle transactions, revisions, failure recovery and capacity tests. Ensure the driver can switch between reference and hierarchical mode only on scene initialization or a controlled reset.
7. Benchmark both modes using the same deterministic workloads and compare correctness, response, tick distributions and memory. Promote hierarchical mode to default only after approval and measured validation. Preserve legacy A* for individual/regional fallback and regression reference.
8. Add Jobs/Burst adapter after scalar behavior is correct and performance bottlenecks are measured. No package installation or job implementation is part of NAV-003.

## 13. Automated testing strategy

Use the existing `FantasyRTS.Simulation.Tests` Edit Mode assembly for plain-C# tests and narrow Unity Play Mode integration tests for snapshots, scene wiring and interpolation. Keep existing 99 tests passing. New tests are grouped by responsibilities:

| Area | Required tests |
|---|---|
| Grid/profile | Non-square and clipped grids, negative origins, edge positions, blocked/cost flags, overlapping occupancy, clearance near walls and diagonal side restrictions. |
| Sector topology | Exact boundary gateway pairs, contiguous spans, split components, clipped sectors, cardinal crossing reachability, weighted directed intra-sector distances and deterministic rebuild. |
| Integration/flow | Compare finite costs to reference Dijkstra on seeded random maps; multi-seed minimum, infinity, cost saturation, every direction legal and descending, exact seed ties, no crossing loops. |
| High-level routes | Multiple origins in different sectors, unreachable components, different clearance profiles, graph label agreement with a full grid reference using the same cardinal boundary restriction. |
| Cache/pool | Hash collisions with structural equality, equivalent keys share one build, invalidation and negative keys, pinned capacity, deterministic eviction, retired readers and generation-safe handles. |
| Requests/scheduler | Repeated commands, removal, teleport, late/stale results, bounded slices, stable commit order under different worker completion orders, no starvation under repeated edits, capacity exhaustion. |
| Dynamic topology | Build/destroy/gate transactions, overlapping footprints, boundary opening/closing, nearby clearance halo, unchanged distant sectors, stale in-flight field rejection, safe dirty-sector crossing denial. |
| Movement | 1/10/100/1,000 units, common normal-move destination and clearance-safe settlement, obstructed group clicks, valid direct and explicit terminal moves, multiple source sectors, obstruction during crossing, no obstacle penetration or illegal interpolated segment, stationary stability, bounded stuck recovery. |
| Regression | Current A* path tests, heap/storage tests, budget tests, command ownership, spatial queries, registry and all interpolation tests. |

Use deterministic random seeds and small maps for correctness. Compare costs against a reference with identical transition rules; cardinal-only sector crossing can differ from unrestricted full-map A* in path length. Require reachability equivalence in valid static maps under the no-corner-cut rule, and document the maximum measured detour ratio. Record failures with map data, seed, profile, order and revision.

## 14. Performance validation scenarios

Reuse PERF-001/OPT-004 standalone Development Build settings and fixtures on the existing Ryzen 5 5600X/RTX 3050 workstation (see [PERFORMANCE.md](PERFORMANCE.md) and [OPT-004_RESULTS.md](OPT-004_RESULTS.md)). Baseline OPT-004 at 1,000 units and 64 requests/tick achieved 3.40 ms mean tick, 12.70 ms mean p99, 15.56 ms worst tick across three runs and about 800 ms until all paths were ready. The hierarchy targets faster coordinated initial response and less global search per order.

Benchmark in standalone development builds at the same resolution, backend, quality, scene and render cap settings as existing reports, with at least three measured repetitions per scenario. Include cold and warm cache runs, distinguish one-time topology/field costs from steady movement, and record full per-tick data. Use the existing 100/250/500/1,000 counts and add a 1,000 simultaneously active mixed-origin case.

| Scenario | What to verify/measure |
|---|---|
| Stationary group | No navigation work and stable positions. |
| Open field | Direct fast path, shared group convergence and clearance-safe settling. |
| Existing obstacle route (250 and 1,000 units) | Shared policies, field count vs unit count, crossing validity, response time. |
| Multi-source command | Units from at least four source sectors, same destination partition; common policy and shared fields per sector. |
| Different profiles/goal sectors | Clearance-correct partitioning; no invalid sharing between profiles/components. |
| Narrow portal/dense crowd | Bounded local corrections, progress, stuck counts and eventual safe failure. |
| Dynamic edit during march | Local rebuild counts, overlay safety, stale jobs, recovery latency and unrelated-sector cache retention. |
| Repeated order burst | One subscription per unit, cancellation, bounded memory and queue size. |
| Cold cache and memory pressure | Build latency, cache cap, valid eviction, admission waits and no infinite accumulation. |
| Larger extent (e.g. 256 × 256 cells) | Sector scaling, graph build time and memory, bounded scheduler work. |

Required metrics:

- Mean, p95, p99 and maximum simulation tick in milliseconds, including order and edit bursts. Count every tick above 50 ms and attribute navigation-related spikes.
- CPU duration per topology, graph policy, integration field, local steering and scheduler operation. Count logical operations and worker/fallback deadlines. Measure frame time separately.
- Time from validated order submission to first actual directed movement and p50/p95/last eligible unit starts. Also record time to all required paths/fields, final arrival and stalled counts. Ignore neither blocked nor waiting units; report reason-specific counts. Ordinary response target means eligible units in the open-field and existing obstacle scenarios should begin movement within 100 ms; report cold and warm separately and count all misses. Report exceptions due to invalid slots separately.
- Number of high-level searches, fields built per distinct sector/key, direct routes, fallback searches, cache hits/misses/deduplications, stale/discarded results, queue peak and wait percentiles. Show that global search work scales with compatible partitions and occupied sectors, rather than raw agents.
- Persistent memory by grid, profile, graph, policies, fields, scratch, agent pool and retired snapshots. Peak and steady managed allocation bytes per frame/tick, using calibrated Unity counters and isolated simulation probes. Report engine/presentation background allocation separately.

Initial engineering targets at 1,000 active units:

| Metric | Target |
|---|---:|
| Average simulation tick | < 5 ms |
| 99th-percentile simulation tick | < 15 ms |
| Navigation-induced ticks exceeding 50 ms | 0 |
| Initial movement response under ordinary benchmark conditions | ≤ 100 ms |
| Steady-state movement managed allocations | 0 bytes |

These are measured validation targets, not guaranteed performance characteristics. Measure latency from accepted submission (including the wait for the next tick). Cold topology startup and pathological dynamic edits are reported separately. Use the original allocation probe methodology and do not infer allocations from frame time. Any missed target is a reason for measured scheduler/cache tuning and review before default migration.

## 15. Implementation tickets and dependencies

These proposed ticket identifiers and order define implementation boundaries. Each ticket has an independently testable completion criterion. Do not begin downstream implementation before human approval of NAV-003.

| Ticket | Depends on | Deliverable and independent acceptance |
|---|---|---|
| NAV-004A — Navigation data and clearance | NAV-003 | Contiguous cost/occupancy/profile data and swept-disc transition masks; grid conversions and profile-specific clearance tests. |
| NAV-004B — Sector topology and portals | NAV-004A | Sector index, components, exact gateway pairs and deterministic cardinal crossing graph; weighted local connectivity tests. |
| NAV-004C — Hierarchical route planning | NAV-004B | Point-to-point weighted gateway A*, exact local connector costs, route preview and performance measurement. |
| NAV-005 — Integration fields | NAV-004A, NAV-004B, NAV-004C | Reusable regional reverse Dijkstra with multi-source and downstream costs; revision and cost tests. |
| NAV-006 — Flow fields | NAV-005 | Direction generation from integration costs; direction and crossing tests. |
| NAV-004D2 — Shared high-level policies (complete) | NAV-005, NAV-006 | Reverse portal-graph policy, deterministic labels and sector seed derivation; multi-origin and unreachable tests. |
| NAV-004E — Bounded navigation cache | NAV-005, NAV-006, NAV-004D2 | Structural keys, deduplicated pending builds, immutable handles, memory limits and pins; cache and capacity tests. |
| NAV-004F — Navigation scheduler and requests | NAV-004D2, NAV-004E, OPT-004 | Bounded resumable slices, group subscriptions, generations and deterministic reference publication; replacement/removal/stale/fairness tests. |
| NAV-004G — Field consumption and terminal navigation | NAV-004F, UNIT-004, MOV-003 | Driver mode, safe directional movement, exact slots, regional fallback and interpolation; integration tests against legacy mode. |
| NAV-004H — Dynamic navigation transactions | NAV-004B, NAV-004E, NAV-004F, NAV-004G | Reference-counted footprints, localized rebuilds, revisioned snapshots and invalidation; open/close/remove and dirty-region safety tests. |
| NAV-004I — Congestion and bounded recovery | NAV-004G, NAV-004H | Stuck detection, local recovery, bounded retry and diagnostics; dense portal and stationary settling tests. |
| PERF-002 — Hierarchical navigation benchmark | NAV-004I | Standalone legacy/hierarchical measurements, target assessment and review of default-mode migration. |
| Jobs/Burst execution adapter (ID pending) | NAV-004F, PERF-002 | Optional worker adapter with immutable data, deterministic slice publication and cancellation. Requires separate dependency review. Scalar parity and measured benefit gate enablement. |

The sequence intentionally separates topology, route planning, field math, caching, scheduling and integration so defects are attributable. The separately assigned NAV-004C and NAV-005 tickets establish point-to-point gateway A* and regional integration costs. Flow direction generation and shared policies remain subsequent tickets. Each implementation ticket defines its own authorized scope.

## Risks and decisions requiring review

| Risk or unresolved decision | Proposed engineering treatment |
|---|---|
| Gateway graph construction scales with boundary nodes squared within sectors | Exact gateway graph provides a correctness-first reference. Measure topology memory and rebuild cost at larger maps/profile counts. Portal compression is a future decision if needed. |
| Cardinal-only crossings may add route length | Accept for the initial hierarchy and compare path costs. Cross-sector diagonal support may be evaluated after correctness is established. |
| Cold policy build may exceed 100 ms initial-response target | Prebuild static topology at load; prioritize currently occupied sectors and share policies. Direct fast path is available on clear default-cost routes. Quantify cold misses and tune budgets after measurement. |
| Clearance discretization excludes passages that are physically possible off-center | Use conservative center-and-edge eligibility and exact swept-disc validation. Map authors can widen corridors or tune cell size. Validate representative unit sizes before fixing gameplay clearance profiles. |
| Many unique final slots can pressure terminal fields | Generate terminal fields lazily only where exact direct segment is unavailable. Use bounded regional fallback and cache admission. Measure memory pressure instead of allocating unbounded slots. |
| Local edit causes global policy epoch invalidation | Rebuild local topology only and reuse equivalent sector fields. Lazy shared policy refresh may delay unaffected groups briefly. Measure edit-heavy cases before optimizing route dependency tracking. |
| Dense portals may create congestion despite correct navigation | Use bounded local recovery and diagnostics. Advanced crowd routing and tactical formations require separate design. |
| Job deadline fallback duplicates bounded work | Limit active worker/scratch slots and measure missed deadlines. Enable parallel executor only if it improves actual standalone latency. |
| Steady-state allocation target extends beyond A* | Existing managed route/queue and registry cell membership, separation buffers and presentation must be measured separately. Reuse capacities within navigation and movement tickets; do not claim zero allocations until verified. |
| Profile/terrain catalog, map size limits, rules for placing buildings over units, failed-order UI | These are gameplay/product decisions. The initial reference uses the current land capsule profile and validates unsupported configurations. Building rules and player-facing failure presentation remain pending. |

### Approval status

The architecture received human approval on 21 December 2026. The default settings, exact portal graph, conservative invalidation strategy, cache budgets and work scheduling are approved engineering starting points. The requested 1,000-unit performance numbers are targets to validate in the subsequent implementation and benchmark tickets. NAV-003 is complete.

### Implementation progress

**NAV-004A — Complete (21 December 2026).** Unity Edit Mode reported 106 passed, 0 failed, 0 skipped, including seven new tests.

- [NavigationWorld.cs](../Assets/_Game/Scripts/Simulation/NavigationWorld.cs) copies initial static walkability from the existing grid and owns contiguous blocked flags, occupancy reference counts, traversal costs, terrain flags and immutable profile configuration. It delegates coordinate conversion to the existing NavigationGrid geometry. Later edits to the source grid's blocked flags cannot change NavigationWorld data.
- [MovementProfile.cs](../Assets/_Game/Scripts/Simulation/MovementProfile.cs) defines stable IDs, clearance radius, allowed terrain flags and positive integer cost multipliers. Cell terrain is eligible when its flags intersect a profile's allowed flags. Profile lookup rounds required clearance upward in 0.5-unit increments and chooses the smallest compatible radius, then lowest profile ID.
- [NavigationProfileSnapshot.cs](../Assets/_Game/Scripts/Simulation/NavigationProfileSnapshot.cs) exposes immutable per-profile center walkability, transition masks and directed 10/14 weighted transition costs at a world revision. It uses the direction codes defined in section 5. Unsupported costs are rejected using a conservative maximum simple-path bound below the infinity sentinel.
- [NavigationClearance.cs](../Assets/_Game/Scripts/Simulation/NavigationClearance.cs) calculates segment-to-rectangle distance using double precision. Obstacle contact within `CellSize * 1e-6` is blocked. A disc may be tangent to the map boundary if its center remains in bounds. Both profile snapshots and arbitrary segment queries use this geometry, with diagonal side-cell checks added when building transition masks.
- [NavigationWorldTests.cs](../Assets/_Game/Tests/EditMode/NavigationWorldTests.cs) covers coordinate parity, clearance profiles, swept obstacles and corners, map bounds, directed terrain costs, reference-counted occupancy, immutable snapshots and invalid inputs.

The scalar snapshot builder currently builds a complete profile snapshot on explicit request. Sector-local regeneration, obstacle-ID transactions, scheduler integration and snapshot publication are subsequent tickets. The existing NavigationGrid, GridPathfinder and MovementSystem runtime behavior is unchanged by NAV-004A. Next implementation ticket is NAV-004B.

**NAV-004B — Complete (21 December 2026).** Unity Edit Mode reported 115 passed, 0 failed, 0 skipped, including nine new tests.

- [SectorLayout.cs](../Assets/_Game/Scripts/Simulation/SectorLayout.cs) provides configurable sector dimensions (default 16 × 16), row-major IDs, clipped bounds and round-trip grid/local-cell coordinate conversion. Partial sector holes are rejected, and the configured sector width is the local stride.
- [SectorTopology.cs](../Assets/_Game/Scripts/Simulation/SectorTopology.cs) defines immutable topology results for a profile and world revision. It exposes sector descriptors, component labels, portal spans, exact gateway pairs, deduplicated gateway nodes and forward/reverse adjacency via index-based accessors.
- [SectorTopologyBuilder.cs](../Assets/_Game/Scripts/Simulation/SectorTopologyBuilder.cs) labels components using snapshot transition masks restricted to sector bounds. It scans shared east and north boundaries in sector order, creating a span for each contiguous run of valid bidirectional cardinal transitions. Both directed costs are stored independently. Gateway IDs are assigned in sector order and then row-major cell order. Reverse sector-local Dijkstra searches compute exact weighted intra-sector gateway distances, using the existing indexed heap with an order-preserving unsigned-to-signed priority conversion. Scratch arrays and temporary lists are reused between gateway searches and complete profile builds.
- [DevelopmentNavigation.cs](../Assets/_Game/Scripts/DevelopmentNavigation.cs) provides an optional **Show Sectors And Portals** Inspector toggle, separate sector dimensions and preview radius. Blue outlines show sectors and yellow crossing lines/dots show valid gateway pairs. Preview topology is generated on demand and cached until the preview grid or configuration changes. This feature is compiled for the editor and development builds, and is off by default.
- [SectorTopologyTests.cs](../Assets/_Game/Tests/EditMode/SectorTopologyTests.cs) verifies full and partial partitions, one-cell and rectangular sectors, contiguous and split portals, fully blocked boundaries, profile clearance, disconnected components, corner restrictions, weighted forward/reverse connectivity, stable rebuilds and exact gateway distances against an independent forward Dijkstra reference.

Read-only verification against the existing Development scene's 100 × 100 grid at profile radius 0.5 produced 49 sectors, 85 portal spans, 1,166 gateway pairs, 2,196 distinct gateway nodes and 111,100 directed edges. A single editor topology build measured approximately 193 ms. This was a diagnostic construction check, not a standalone performance benchmark.

Implementation boundary: each published topology currently owns contiguous whole-profile arrays. Nodes and both edge tables are grouped in deterministic sector/node order, but local segment replacement, revision directories and bounded/resumable construction are deferred to NAV-004F/NAV-004H. The current synchronous builder is suitable for initial construction, tests and cached Gizmos, rather than a runtime tick rebuild. Cross-sector diagonal transitions remain excluded as specified; intra-sector edges preserve diagonals and directed costs. High-level searches, integration/flow fields, movement integration and dynamic topology updates are subsequent tickets.

**NAV-004C — Complete (21 December 2026).** Unity Edit Mode reported 123 passed, 0 failed, 0 skipped, including eight new tests.

The separately assigned NAV-004C implements point-to-point A* on the gateway graph. It provides the reference route and debug visualization needed before regional field generation. The original shared reverse-policy architecture in sections 4–5 remains the intended group-navigation path.

- [HierarchicalRoutePlanner.cs](../Assets/_Game/Scripts/Simulation/HierarchicalRoutePlanner.cs) connects a start cell to all locally reachable gateways using forward sector Dijkstra and computes the directed cost from destination-sector gateways to the goal with reverse sector Dijkstra. The virtual goal also accepts a same-sector local connection. A* uses octile distance with minimum positive weight 1, the existing indexed heap, reusable cost/parent/generation arrays, and stable score/cost/node ID ordering. The direct same-sector connection competes with any lower-cost gateway route, including routes leaving and reentering a disconnected destination sector.
- [SectorDistanceSearch.cs](../Assets/_Game/Scripts/Simulation/SectorDistanceSearch.cs) extracts the sector-local weighted search used by [SectorTopologyBuilder.cs](../Assets/_Game/Scripts/Simulation/SectorTopologyBuilder.cs), retaining its previous reverse-search behavior for graph weights.
- [NavigationProfileSnapshot.cs](../Assets/_Game/Scripts/Simulation/NavigationProfileSnapshot.cs) provides world-to-cell conversion. [SectorTopology.cs](../Assets/_Game/Scripts/Simulation/SectorTopology.cs) retains its exact source snapshot. A planner rejects another snapshot, even if its revision/profile numbers happen to match. The caller must pass the currently published immutable snapshot. Results record profile and revision, distinguish invalid endpoints, unreachable paths and snapshot mismatches, and include graph expansion and edge-inspection counts.
- The caller supplies and retains a `List<GatewayTransition>` output buffer. Reserve `MaxTransitions` once. Each step records source and destination gateway IDs (−1 denotes a virtual endpoint connector), cells, sectors, directed cost and intra/cross-sector kind. The ordered route sums to the reported cost. Costs and reachability refer to eligible **cell centers**; precise arbitrary-position endpoint validation and terminal motion are later movement-integration work.
- [DevelopmentNavigation.cs](../Assets/_Game/Scripts/DevelopmentNavigation.cs) provides the development-only cached route preview, [HierarchicalRouteBenchmark.cs](../Assets/_Game/Scripts/HierarchicalRouteBenchmark.cs) and [MovementBenchmarkBuild.cs](../Assets/_Game/Editor/MovementBenchmarkBuild.cs) provide the isolated standalone measurements, and [HierarchicalRouteTests.cs](../Assets/_Game/Tests/EditMode/HierarchicalRouteTests.cs) contains the regression tests. The reference test compares 240 seeded weighted-grid requests against full-grid Dijkstra under the same cardinal sector-boundary restriction.

#### NAV-004C standalone measurements

The Windows x64 Mono Development player ran on the existing Ryzen 5 5600X/RTX 3050 workstation with Unity 6000.2.12f1, 1280 × 720, VSync off and uncapped rendering. It used the existing Development scene, disabled interactive spawners, simulation ticking and presentation, built two land clearance profiles, and warmed their topology, planner and output buffers before timing. Each scenario repeats 100 times for each profile. The Unity frame allocation counter passed a 256 KiB calibration (262,552 bytes). The player exited successfully.

| Radius | Sectors | Portals | Pairs | Gateway nodes | Directed edges | Graph payload | Profile snapshot payload | Topology build |
|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 0.5 | 49 | 85 | 1,166 | 2,196 | 111,100 | 3,738,188 B (3.57 MiB) | 60,000 B | 250.35 ms |
| 1.5 | 49 | 84 | 1,124 | 2,116 | 104,776 | 3,532,224 B (3.37 MiB) | 60,000 B | 220.60 ms |

Graph payload is calculated from actual populated array lengths and the marshalled sizes of the primitive-only records, including forward and reverse edges, component/gateway cell maps and descriptors. It excludes array/object headers, allocator overhead, the source world and reusable builder/planner scratch. The separate profile payload includes its walkability, transition and entering-cost arrays. These are storage measurements, not process-wide retained-heap measurements.

| Radius | Scenario | Status | Weighted cost | Mean search (µs) | Max search (µs) | Gateway nodes visited | Graph edges inspected | Links |
|---:|---|---|---:|---:|---:|---:|---:|---:|
| 0.5 | Same sector | Reachable | 70 | 214.28 | 369.8 | 0 | 0 | 1 |
| 0.5 | Open field | Reachable | 650 | 264.35 | 629.6 | 8 | 480 | 9 |
| 0.5 | Obstacle | Reachable | 694 | 359.69 | 856.6 | 105 | 5,735 | 12 |
| 0.5 | Reverse obstacle | Reachable | 694 | 433.43 | 866.7 | 147 | 8,064 | 12 |
| 0.5 | Local detour | Reachable | 182 | 230.44 | 469.3 | 16 | 886 | 7 |
| 0.5 | Blocked goal | Invalid endpoint | — | 0.60 | 3.0 | 0 | 0 | 0 |
| 1.5 | Same sector | Reachable | 70 | 203.79 | 379.3 | 0 | 0 | 1 |
| 1.5 | Open field | Reachable | 650 | 221.54 | 383.2 | 8 | 468 | 9 |
| 1.5 | Obstacle | Reachable | 702 | 333.93 | 591.7 | 85 | 4,422 | 12 |
| 1.5 | Reverse obstacle | Reachable | 702 | 411.58 | 739.2 | 142 | 7,538 | 12 |
| 1.5 | Local detour | Reachable | 214 | 251.55 | 387.6 | 26 | 1,370 | 7 |
| 1.5 | Blocked goal | Invalid endpoint | — | 0.59 | 1.6 | 0 | 0 | 0 |

Times include endpoint conversion, both local connector searches, graph A* and route reconstruction. Graph-node and edge counts exclude virtual endpoints and local connector expansions. All costs, statuses, links and visit counts were identical across repetitions of each case. Same-sector work demonstrates that connector searches have a fixed cost even with no gateway expansions.

All 1,200 search frames allocated 376 total managed bytes, with a matching 376 bytes across the alternating 1,200 idle control frames. Both spikes occurred in the initial same-sector case; all other case totals were zero. There was no measured excess above the control workload. The counter measures frame-wide garbage allocation and cannot uniquely attribute an individual allocation to a method. Initialization, output CSV formatting and the calibration allocation are outside measured search frames.

Evidence: [graph payload measurements](NAV-004C-graph.csv), [all 1,200 requests](NAV-004C-requests.csv).

**Scaling implications.** Each full 16 × 16 sector has at most 60 gateway nodes and 3,540 directed intra-sector edges. For the default profile, 111,100 edges stored in both adjacency directions at 16 bytes per edge account for 3,555,200 bytes, about 95% of graph payload. At fixed sector size, dense worst-case storage grows linearly with sector count and profile count; per-sector connectivity is quadratic in the number of gateways. For an entirely open 256 × 256 grid, 256 full sectors give an upper bound of 921,600 directed edges (including cross edges), or 28.125 MiB for edge arrays alone per profile. A 512 × 512 grid gives 3,688,448 edges, about 112.6 MiB for edge arrays alone per profile. Actual graph counts vary with obstacles and clearance. Local connector searches remain bounded by sector size, while graph expansion depends on reachable topology and route length. The 100 × 100 measurements cannot establish performance at larger map sizes or for 1,000 separate route requests. This ticket introduces no graph compression or redesign.

#### Manual verification

1. Open `Assets/_Game/Scenes/Development.unity` in Edit Mode.
2. Select **Navigation** in the hierarchy. Enable Scene view **Gizmos** and **Show Hierarchical Route** in the Inspector. Optionally enable **Show Sectors And Portals** for context.
3. Use **Route Start** (−65, 0, 24) and **Route Destination** (65, 0, 24). Keep sector dimensions 16 × 16 and **Portal Preview Radius** 0.5. The start is cyan, the reachable destination green, abstract intra-sector links orange, and actual crossing links green. Small spheres identify selected gateway cells. The destination label reports reachability, weighted cost and link count.
4. Change the destination to (−32, 0, 22), within an obstacle. The red destination marker and label report InvalidEndpoint. Return to the original destination and vary the radius or points to inspect other routes.
5. Disable **Show Hierarchical Route** to return to the ordinary view. No unit movement behavior is connected to this preview.

The default preview was enabled temporarily in Unity's Scene view and produced Reachable with cost 694 and 12 links. The original Gizmo settings were restored and the console contained zero errors. Intra-sector lines are abstract gateway connections, so they may visually cross obstacles that the actual local route would detour around. The preview does not draw detailed regional paths.

Reproduce the performance run via **Tools → Benchmarks → Build NAV-004C**, then:

```powershell
.\Builds\NAV-004C\MovementBenchmark.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "$PWD\Builds\NAV-004C\player.log"
```

The result is a synchronous, reusable reference planner for one immutable topology. It is not yet a shared reverse policy or a resumable scheduled movement kernel. The later field, cache and scheduler tickets address those responsibilities. Existing gameplay continues to use the original movement and A* systems.

**NAV-005 — Complete.** [IntegrationFieldBuilder.cs](../Assets/_Game/Scripts/Simulation/IntegrationFieldBuilder.cs) uses reusable [SectorDistanceSearch.cs](../Assets/_Game/Scripts/Simulation/SectorDistanceSearch.cs) scratch for multi-source reverse Dijkstra. [IntegrationField.cs](../Assets/_Game/Scripts/Simulation/IntegrationField.cs) is a caller-owned contiguous output buffer tied to the builder's layout, exact immutable profile snapshot and sector. Seed costs may include downstream gateway costs, duplicates choose the minimum, blocked/infinite seeds are omitted and out-of-sector seeds are rejected. Unreachable and clipped-padding cells retain `uint.MaxValue`; propagation uses wider sums and excludes overflow. Rebuilding an output replaces its contents and metadata. No runtime cache or direction generation is involved.

In Development, enable Scene view Gizmos and **Show Integration Costs** on Navigation. Set **Integration Destination**, optionally **Integration Downstream Cost**, and the existing sector dimensions/preview radius. The preview renders numeric integration values and infinity in the selected sector. Tested the preview with the default destination (cost 0) and restored the prior settings.

Targeted Unity Edit Mode tests passed **24/24**, consisting of seven [IntegrationFieldTests.cs](../Assets/_Game/Tests/EditMode/IntegrationFieldTests.cs) tests and 17 directly affected sector/topology and hierarchical-route tests. No standalone benchmark ran. Field consumption by movement, caching and flow direction generation remain separate tickets.

**NAV-006 — Complete.** [FlowFieldBuilder.cs](../Assets/_Game/Scripts/Simulation/FlowFieldBuilder.cs) derives the approved byte direction codes from an existing integration field. It considers only valid profile transitions satisfying `edgeCost + downstreamCost == currentCost` and strict descent, with lowest row-major successor ID breaking ties. Zero-cost destination seeds yield Terminal; blocked, unreachable and padding cells yield Unreachable. [GatewayExit.cs](../Assets/_Game/Scripts/Simulation/GatewayExit.cs) validates exact cardinal boundary pairs and derives integration seeds from crossing cost plus finite downstream cost. The integration output retains minimum accepted seed costs, so the builder can validate matching gateway inputs and reject finite cells without a legal direction.

[FlowField.cs](../Assets/_Game/Scripts/Simulation/FlowField.cs) owns a reusable direction buffer with snapshot, sector and source integration generation metadata. Completed fields remain independent of later integration rebuilds, and `Matches(integration)` detects replacement. Local flow cycles are excluded by strict descent. Cross-sector descent is checked against the declared gateway downstream label; future shared policies and movement consumption must use the matching receiving field from the same navigation revision.

In Development, enable Scene view Gizmos and **Show Flow Directions** on Navigation. Use **Integration Destination** and zero downstream cost for a terminal, or select **Integration Gateway Exit** and a cardinal direction at a valid sector-boundary cell with a downstream cost. Green arrows show local directions, yellow arrows cross boundaries, cyan circles mark terminals and red crosses mark unreachable cells. The default preview produced Terminal at its destination; prior view settings were restored.

Targeted Unity Edit Mode tests passed **14/14** (seven [FlowFieldTests.cs](../Assets/_Game/Tests/EditMode/FlowFieldTests.cs) and seven integration tests). No standalone benchmark ran. Movement integration, caching and Jobs/Burst remain separate.

**NAV-004D2 — Complete.** [SharedNavigationPolicyBuilder.cs](../Assets/_Game/Scripts/Simulation/SharedNavigationPolicyBuilder.cs) canonicalizes a nonempty destination cell set within one profile-specific sector/component, builds its zero-cost integration field, and runs reverse Dijkstra on incoming weighted gateway edges. It reuses indexed heap and contiguous cost/next-hop arrays. Goal connectors use next-hop sentinel −1, unreachable gateways use −2 and infinity, and equal costs prefer a goal connector then the lowest gateway ID.

[SharedNavigationPolicy.cs](../Assets/_Game/Scripts/Simulation/SharedNavigationPolicy.cs) owns reusable output tied to the exact topology snapshot. Its generation changes when rebuilt. `GetSectorSeeds` merges canonical goal seeds and the cheapest legal outgoing crossing per boundary cell into caller-provided lists, with downstream gateway labels and deterministic target-cell ties. The resulting seeds and exits work with NAV-005 and NAV-006 across different source sectors. Callers must reserve list capacity and retain each policy generation for its consumers. The builder is the synchronous reference implementation; persistent cache ownership and bounded scheduling belong to NAV-004E/NAV-004F.

Seven focused [SharedNavigationPolicyTests.cs](../Assets/_Game/Tests/EditMode/SharedNavigationPolicyTests.cs) tests passed, including comparisons with point-to-point A*, multi-origin field traversal, directional edges, unreachable regions, deterministic canonical goals, invalid input and single-sector topology. No standalone benchmark ran. The revised NAV-007 movement-integration request was withdrawn, and no movement changes were made. Next pending ticket: **NAV-004E — Bounded navigation cache**.

**NAV-004E — Complete.** [NavigationCacheKey.cs](../Assets/_Game/Scripts/Simulation/NavigationCacheKey.cs) provides immutable structural keys for policies, destination integration and sector fields. Goal cells are sorted and deduplicated; each field cell retains its lowest-cost canonical seed (ties by target cell, including terminal priority). Boundary revisions participate in equality. The current topology/profile data has a whole-snapshot revision, so request APIs validate that revision and exact immutable input identity; separate local and graph revisions belong to the dynamic-topology ticket.

[NavigationFieldCache.cs](../Assets/_Game/Scripts/Simulation/NavigationFieldCache.cs) implements independent 4 MiB field / 8 MiB policy budgets, 4,096 reserved entries and 64 waiting slots per pool by default. Allocation accounting reserves payload bytes, key storage, conservative managed metadata/header allowances and one-sixteenth of the byte budget for waiting keys. Field payloads store cost and direction arrays (integration-only entries store costs), and policy payloads copy into reserved private indexed arrays. The counters track owned/reserved memory, not sampled process heap size. Scratch is external and the cache reports zero owned scratch bytes.

`RequestField` / `RequestPolicy` deduplicate canonical requests and acquire subscriber pins. `AdmitWaiting` admits FIFO demand when capacity permits; waiting requests with no available waiting slot/bytes return CapacityWait without a handle for the future scheduler to retry. `TryBeginBuild` claims one worker pin for a pending entry. Publish copies matching results into private reserved storage; rejected live publication keeps the build claim so the caller can retry or cancel. `PublishNegative` releases unused payload. Reads validate the handle's cache, slot, generation, state and active pin. Request, pin and explicit `Touch` record last-use ticks; eviction orders unpinned ready/negative entries by tick then structural key. Speculative requests cannot evict other entries; unstarted speculative work is canceled before active admission under pressure, with its handle retired until subscribers release. Invalidations remove lookup entries immediately, and worker/subscriber pins retain retired reservations until released. Late publication cannot resurrect a retired generation.

Targeted Unity Edit Mode tests passed **19/19** (12 [NavigationFieldCacheTests.cs](../Assets/_Game/Tests/EditMode/NavigationFieldCacheTests.cs) and seven shared-policy regression tests). No standalone benchmarks or gameplay changes. The scheduler will own scratch reservations, work slicing, retry and publication timing, and invoke cache admission and revision invalidation. Next pending ticket: **NAV-004F — Navigation scheduler and requests**.

**NAV-004F — Complete.** [NavigationPlanner.cs](../Assets/_Game/Scripts/Simulation/NavigationPlanner.cs) accepts validated owner/slot groups, resolves profile and exact endpoint eligibility, assigns stable group IDs and monotonically increasing order generations, and shares canonical destination partitions across orders. Origin-sector demand, crossing prefetch and terminal requests share cache keys. The planner has 2,048 reusable active agent slots by default, with FIFO capacity waits retaining assigned destinations and generations. Replacement, removal and teleport release subscriptions via the registry's existing route invalidation event. A changed world revision cancels retired-snapshot work.

[NavigationWorkScheduler.cs](../Assets/_Game/Scripts/Simulation/NavigationWorkScheduler.cs) runs the existing search and seed-generation algorithms through resumable scalar iterators. Graph resets, gateway and neighbor inspections, heap extraction, integration propagation, direction derivation and graph output writes advance through saved cursors. The default budgets are 32,768 graph operations, 16,384 sector operations, 64 publication/admission records and eight concurrent scratch tasks. Demand precedes prefetch, with FIFO ordering inside each class and preemption of speculative scratch when needed. Sector seed derivation reserves up to a quarter of the sector budget, including its cursor in the scratch limit. Unused budget returns to other work. Reusable indexed search arrays and heaps are reserved per scratch slot. Completed results become eligible at the following tick's commit phase in stable subscription order. Policy output is written to the reserved pending cache slot, and regional results are copied and validated at publication. The remaining sector-local validation, key canonicalization and buffer copies are bounded by sector capacity and publication records.

The scalar executor uses managed cursor state over contiguous search buffers. Its operation counters and conservative reserved scratch-byte estimate are available from the planner, along with active and waiting agents and explicit capacity-wait versus unreachable status. The driver adapter, terminal steering and regional fallback are scheduled for NAV-004G. Profile/topology rebuilding and the separate profile-transition budget are scheduled for NAV-004H. The parallel executor and worker deadline handling remain in the later Jobs/Burst adapter ticket.

Targeted Unity Edit Mode tests passed **67/67**, including 13 [NavigationPlannerTests.cs](../Assets/_Game/Tests/EditMode/NavigationPlannerTests.cs) and 54 regression tests for cache, policy, integration, flow, heap, topology and route behavior. The scheduler tests cover group and cross-group sharing, budget enforcement, replacement, removal, teleport, stale publication, FIFO, fairness, unreachable goals, agent and cache capacity waits, and speculative reservations yielding to demand. Unity reported zero compilation errors. No standalone benchmarks or gameplay changes. Next pending ticket: **NAV-004G — Field consumption and terminal navigation**.

**NAV-004G — Complete.** [SimulationDriver.cs](../Assets/_Game/Scripts/SimulationDriver.cs) owns the explicit commands → planner → movement tick order and selects Legacy A Star or Hierarchical Fields at scene startup. It builds immutable profile topologies from Development Navigation's grid and exposes sector size, clearance profiles and scheduler budgets. Legacy A Star is the default until the approved migration/measurement step. [MoveCommandQueue.cs](../Assets/_Game/Scripts/Simulation/MoveCommandQueue.cs) publishes validated, deduplicated group assignments in original order after updating registry destinations.

[NavigationSteering.cs](../Assets/_Game/Scripts/Simulation/NavigationSteering.cs) uses a validated default-cost direct segment when available, otherwise samples local fields and commits one successor-center segment at a time. It prefetches up to four transitions ahead, holds at the boundary-side center until the receiving field is ready, and pins both fields while crossing. In the assigned goal component it switches to a validated direct approach or lazily requests a single-cell terminal field, then reaches the original exact slot. [RegionalFallbackSearch.cs](../Assets/_Game/Scripts/Simulation/RegionalFallbackSearch.cs) provides a sector-constrained weighted A* cursor with octile heuristic, one active fallback scratch task and a default 2,048-operation tick budget. Terminal capacity waits or a 20-tick field wait can enqueue one fallback per agent. Results publish at the subsequent tick boundary and are canceled on replacement, relocation or removal.

[MovementSystem.cs](../Assets/_Game/Scripts/Simulation/MovementSystem.cs) stages hierarchical motion in stable unit-ID order, uses the registry spatial grid with a conservative displacement allowance for staged neighbor queries, and applies the existing capped separation with swept-disc, interpolation-segment and rejoin checks. The final state is committed once per unit per tick. Arrivals preserve the assigned slot and wait if it is occupied; the next tick collapses the position history. Invalid destinations fail safely, trapped units hold their order, and explicit relocation triggers replanning. Dynamic topology and congestion recovery are separate upcoming tickets.

Manual verification in Development: select **Units** and set **Simulation Driver → Navigation Mode** to **Hierarchical Fields** before entering Play Mode. Keep the default 0.5 clearance radius for the default capsule. Set **Development Unit Spawner → Unit Count** to 16 or 25 and **Starting Position** to (-65, 0, 24) for a repeatable small group. Box-select the units and right-click around (0, 0, 24), across Obstacle 1. Observe the detour, natural settlement around the common click, smooth interpolation and a replacement order issued while moving. Also click close to the obstacle edge and inside its footprint to verify clearance-safe shared destination resolution. For field inspection enable **Show Active Navigation Field** and choose a **Debug Unit Id** (1 is the first spawned unit); cyan arrows show that unit's currently ready movement field in Scene view. To compare legacy movement, stop Play Mode, select **Legacy A Star**, re-enter Play Mode and issue the same order.

Targeted Unity Edit Mode tests passed **85/85** (14 [HierarchicalMovementTests.cs](../Assets/_Game/Tests/EditMode/HierarchicalMovementTests.cs) cases and 71 related command, planner, movement, interpolation, separation, clearance and legacy pathfinding regressions). The integration cases cover a 16-unit obstacle order, safe swept segments, exact slots in both modes, weighted terrain, bounded regional fallback and cancellation, command replacement, blocked endpoints and trapped-unit relocation. Unity reported zero compilation errors. No standalone benchmarks ran. Next pending ticket: **NAV-004H — Dynamic navigation transactions**.

**Movement-controls correction (post NAV-004G).** The above NAV-004G results were recorded with the original rectangular end-slot allocator. The approved normal-move behavior is now shared destination convergence and physical settlement as defined in sections 3 and 5. [SharedDestinationResolver.cs](../Assets/_Game/Scripts/Simulation/SharedDestinationResolver.cs) derives profile connectivity from immutable initial snapshots and resolves blocked group clicks to the nearest reachable eligible center, reusing the result for units in the same profile/region. Valid clicks are preserved. [MoveCommandQueue.cs](../Assets/_Game/Scripts/Simulation/MoveCommandQueue.cs) publishes a shared anchor and a group move ID. [MovementSystem.cs](../Assets/_Game/Scripts/Simulation/MovementSystem.cs) settles arrivals at physical contact with the resting cluster and samples bounded nearby steps when contact is crowded, selecting eligible free points based on clearance and distance to the common anchor. Moving neighbors can yield through separation and settled units hold their resting positions. Group identity is retained on successful settlement so later arrivals can join the cluster. Single-unit exact movement and the explicit destination path remain available. Legacy A Star retains its existing route traversal rules and applies clearance checks to shared settlement and separation. The hierarchical mode performs full profile-aware swept-disc movement and separation. No fixed formation spacing remains in normal movement.

Validation: **99/99** directly relevant Unity Edit Mode tests passed and the Unity console reported zero compilation errors. Updated regression coverage verifies shared commands for 1, 10, 100 and 1,000 units, open-field settlement, 16-unit multi-sector settlement, blocked group clicks, and clicks adjacent to obstacles in both navigation modes. No standalone benchmarks ran.

Future drawn-arrangement input is tracked in MOV-004. No change to the NAV-004H dependency or implementation sequence.

**Destination-area refinement.** Contact-based completion caused an expanding single-file queue behind the first resting unit. [SharedGroupSteering.cs](../Assets/_Game/Scripts/Simulation/SharedGroupSteering.cs) replaces that rule with local, clearance-checked resting-point reservations near the shared anchor. The area scales with group size, adds a configurable default 1.15 units to the summed collision radii, and preserves valid reservations when the same click is repeated. The search uses angular samples oriented to the actual approach, favors the far side of the destination area, and may resume across ticks (64 search attempts and 8,192 candidate inspections per tick). the former arrival-detour search provides a local search around obstructed resting approaches, capped at 8,192 edge inspections per tick across all agents. Direct and arrival steering check prospective disc contact and choose forward-progress alternatives. Moving units can still yield through bounded separation when temporarily crowded. Resting points remain spaced and stable. Committed field traversal retains the existing safe movement/separation behavior. Dense portal traffic and broader stuck recovery still belong to NAV-004I.

Validation: **103/103** directly relevant Unity Edit Mode tests passed with zero compilation errors. The new and updated cases verify two-dimensional settlement for a 16-unit obstacle order, physical spacing and stationary stability after identical reissued commands in both modes, and compact settlement after repeated changing orders for 36 and 100 units. No standalone benchmarks ran. Unity was returned to Edit Mode for the automated run. Manual visual verification remains pending.

**Arrival work and travel steering correction.** Following the reported frame-rate drop with 100–250 hierarchical movers, destination sampling is capped at 2,048 candidate inspections and 128 expensive candidate validations per tick. Large-group access checks use the resting reservation cell index and nearby moving units. The arrival detour search retains its cursor across ticks and is capped at 2,048 edge inspections, 32,768 obstacle-disc inspections and 32 candidate validations per tick. Movement checks nearby units once per directed step, reuses that list for alternate directions, and applies avoidance during waypoint and field traversal as well as direct approaches. It attempts clear lateral steps, shortened forward steps and brief waits, with bounded separation available to prevent moving-crowd deadlocks.

The focused group-destination and hierarchical-movement suite completed **27/27** tests successfully, including the 100-unit repeated-order case, obstacle traversal, passing a stationary unit and the arrival work budget assertions. Unity reported zero compilation errors. Actual rendering FPS in the user's 100–250-unit scene remains to be verified. Dense bottleneck recovery remains part of NAV-004I.

**Compact contact settlement (supersedes the destination-area refinements above).** The clarified movement target allows physically touching units and requires stable, nonpenetrating movement. Normal moves keep the shared anchor and finish through local contact and occupancy checks. The artificial 1.15-unit resting gap, radial sampling, reservation index and arrival-detour searches have been removed. Shared-field travel retains lateral position, validates gateway transitions and checks prospective nearby-disc motion over three ticks. A per-tick steering cap of 4,096 alternatives avoids the earlier 512-check bottleneck for 250 movers. No gameplay ticket was advanced.

Reference implementations reviewed: [Recoil GroundMoveType](https://github.com/beyond-all-reason/RecoilEngine/blob/master/rts/Sim/MoveTypes/GroundMoveType.cpp) uses local directional avoidance and a goal radius that can adapt when idling. [0 A.D. UnitMotion](https://sources.debian.org/src/0ad/0.28.0-3~bpo13%2B1/source/simulation2/components/CCmpUnitMotion.h) checks upcoming movement for possible unit collisions. This project retains its own simulation and field implementation.

Validation: 50/50 directly relevant NUnit cases passed using a temporary local simulation runner, including a new 250-unit cross-obstacle case and unchanged positions after reissuing the same click. The equivalent focused scenario completed at tick 495 (24.75 simulated seconds), with zero overlapping pairs at rest. Three bounded separation passes reduced the largest transient disc penetration to 0.020 Unity units for diameter-one units, preserving the original per-tick correction cap. Unity Play Mode verification of this final change is pending because the editor MCP session stopped responding during refresh. Earlier live trials exercised the superseded arrival algorithms.