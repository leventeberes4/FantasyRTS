# Multiplayer engineering backlog

[Current audit and decision proposal](MultiplayerAudit.md) · [Terrain roadmap](TerrainRoadmap.md) · [Hybrid navigation](HybridNavigation.md)

Planning only. Status describes evidence today. No NET ticket is closed. **Start with NET-001.** Close the decision review in NET-002 and get explicit approval before a fundamental rewrite. Later tickets assume option A provisionally. These IDs can share implementation passes and tests. They do not renumber the terrain queue.

## Phase 1 — Establish evidence

### NET-001 — Existing architecture and LAN crash diagnosis · Partial, reported failure open

Use the audit as the baseline. Record build revision, Unity and package versions, OS, hardware, scene, launch method, port, firewall status and logs for both processes. Preserve the failing build if available. Compare menu host alone, flags, loopback, two machines, port in use, disconnect, leave and rehost. Distinguish process crash, exception, hang, refused connection and timeout. Capture first exception, native dump if available, transport start, authentication, lobby generation, loading and teardown timestamps. Inspect runtime manager initialization, scene lifetime and repeated subscriptions as hypotheses only.

**Exit:** reproduce with evidence and isolate the cause, or publish a bounded non-reproduction matrix and keep the defect open. Require a regression case, preserved failure and passing logs, and repeated clean launches after any future fix. Never infer a fix from a historical run.

### NET-002 — Architecture evaluation and selection · Proposal pending

Compare A/B/C in the audit against measured frame sizes, command latency, host CPU, visibility exposure and replay requirements. Define protocol ownership, compatibility window, tick and bandwidth budgets, trusted-host limits and a rollback plan.

**Exit:** record an approved decision, rejected alternatives and reconsideration thresholds. Gather an initial NET-016 baseline before major optimization.

## Phase 2 — Shared simulation and session foundations

| ID and status | Future scope | Acceptance evidence |
|---|---|---|
| NET-003 · Partial | Extract match lifetime, registry, navigation, fog and victory from scene coordination. Keep models, audio, animation, selection, UI and camera as consumers. | Run a scripted match without camera, rendering or audio. Compare its authoritative checkpoints with a rendered run using the same inputs. |
| NET-004 · Partial | Unify solo, host, guest and bot ingress. Bind issuer, match, sequence, execution tick, stable IDs and typed payload. Validate ownership, visibility, sizes, coordinates and order legality. Define atomic versus partial group handling, acknowledgement and replacement. | Reject invalid, stale, oversized and duplicate orders without unintended mutations. Verify equivalent local and remote results for the command matrix below. |
| NET-005 · Partial | One authoritative clock, stable same-tick order, bounded catch-up and explicit overload policy. Separate snapshot cadence from simulation. Audit cooldowns, movement, fire, economy, queues and deployment timers. | Scripted 20 and 30 Hz trials preserve intended real durations. Log late commands and tick debt under stalls. Select rate from NET-016 results. |
| NET-006 · Partial | Separate match IDs from registry handles. Define spawn, update, death, corpse, resurrection, removal and visibility loss. Batch quantized changes against acknowledged baselines and buffer interpolation by tick. | Duplicate, reorder and drop samples. No ghosts, wrong-target reuse or stale resurrection. Measure bytes and position error against full state. |
| NET-007 · Partial | Replace the single peer and two-owner assumptions with connection-bound seats, teams, permissions, ready states, profile and protocol negotiation. Isolate LAN and Steam adapters. Define timeouts, match end, leave, rehost and dedicated startup. | Independent 2 then 4 player joins, denied unauthorized edits, disconnect at each phase, clean rehost and actionable errors. Test Steam on separate accounts. Check 8-seat design and eliminate fixed two-player indexing. |
| NET-008 · Partial, reuses TERR-022–024 | Extend accepted seed/version/report to gameplay profile, rules, zones, resources, buildability, traversal and relevant vegetation/obstacles. Keep private starts secret. Decide when to reject or transfer a bounded authoritative map. | Independent players agree on retry seeds and canonical data. Mutate each gameplay field and verify explicit refusal or validated recovery before placement. Cosmetic differences alone pass. |

**NET-004 command matrix.** Exercise existing move, drawn line, attack, build, single/queued/repeat production, converter toggle, burn, salvage and raise. Specify general stop, attack-move, patrol, guard, individual construction and production cancellation, rally points, general abilities and reclaim. Test refunds, targeting and replacement semantics separately. Existing queue clearing covers only part of stop.

## Phase 3 — Gameplay integration

Depends on the command, tick, identity and map contracts. Implement each slice against independent worlds and then real transports.

| ID and status | Future scope | Acceptance evidence |
|---|---|---|
| NET-009 · Partial | Preserve free shared destinations, independent line slots, nearest reachable corrections, local separation, congestion and clearance classes. Encode large selections and strokes beyond current limits with bounded reassembly. Authority resolves destinations. | Hundreds of slots, rapid reorders, mixed sizes and chokepoints converge to host results. No client route overrides or restart starvation. Record cache reuse, request work and order latency. |
| NET-010 · Partial | Authoritative grid snapping, footprint reservations, obstruction checks, costs, cancel/refund, queues, stalls and storage. Stage streaming consumption, stable/fluctuating producers and technology tiers after rules approval. | Race overlapping builds and spending. Verify one reservation, no duplicate debit/refund or spawn, coherent resource ledger, stalls and resumption through destruction and queue changes. |
| NET-011 · Partial | Validate combat targets, melee, ranged, magic, flying units, projectile timing, area damage, death, salvage, resurrection and victory on authority. Specify instant versus simulated projectiles. | Concurrent lethal hits, hidden targets and corpse claims resolve once. Compare authorized HP, economy, effects and winner after delayed messages. |
| NET-012 · Partial | Per-team interest filtering for unknown, unidentified, approximate, visible and remembered structures. Specify stationary towers, mobile magical detection and interference. Separate loss of sight from destruction. | Inspect serialized payloads and references during reveal, concealment, jamming and reconnect. No forbidden precise locations, enemy queues, balances or hidden IDs. Verify command rejection cannot reveal hidden targets. |
| NET-013 · Partial, shares TERR-028 | Batch placement, cancellation, destruction, reclaim, tree removal, wildfire and magical obstacles into revisioned changes. Invalidate affected sectors, borders, clearance margins and dependent fields. Separate cost and topology changes. | Compare with full rebuild oracle. No stale crossings, normal full rebuilds or unrelated cache eviction. Hidden changes respect NET-012. Measure rebuild scope and tick spikes. |

## Phase 4 — Recovery and scale

| ID and status | Future scope | Acceptance evidence |
|---|---|---|
| NET-014 · Planned | Record tick, sequence, baseline age, gaps, loss, invalid references, resync reason and affected subsystem. Repair from a filtered keyframe. Bound retries and retain diagnostic traces. | Inject stale, missing and corrupt deltas. Recover or explicitly terminate. Repeated failure is visible. Compare like-for-like recipient state, never a guest view against the whole hidden world. |
| NET-015 · Planned | Authenticate seat reclaim, define grace period, disconnect policy and host loss. Restore map, fog memory, entities, queues, resources and terrain revisions from a consistent baseline plus ordered catch-up. | Rejoin during production, combat and fire. Verify no duplicate orders, seat takeover or visibility leaks. Reject expired credentials and unsupported host recovery explicitly. |
| NET-016 · Planned for multiplayer | Automate workloads and metrics below using separate instances. Reuse existing movement and idle benchmarks as controls. | Publish raw runs, hardware, build, seeds, percentiles and pass/fail by workload. Find the first bottleneck. No capacity claims from isolated or idle tests. |
| NET-017 · Planned | Automate network impairment, repeated lifecycle and long-match regressions after NET-014–016. | Complete a sustained match with build/destroy cycles, continuous combat, income, production, environmental changes and reconnect. No crashes, unresolved divergence or unexplained growth. Archive failures, recovery counts and results. |

## Reproduction and release gates

1. **Future LAN check.** Build matching Windows players via Frontier → Build Windows player. Start from the project root in two terminals. Use separate logs and record exit codes. Run the menu path separately because the flags bypass it.
   - Host: `Builds/Frontier/FantasyRTS.exe -frontierHost -frontierCheck -logFile host-check.log`
   - Guest: `Builds/Frontier/FantasyRTS.exe -frontierJoin -frontierCheck -logFile guest-check.log`
   - Confirm both log success, identical accepted seed and tick at least 350. The present check exercises deployment, initial fog and mine orders. For remote LAN, use the menu with the actual host address. Save the first failing logs before retrying.
2. **Gameplay gate.** Record host startup, guest join, matching map, private placements and a rejected cross-owner command. Move and draw lines, construct and destroy, produce, fight and compare economy, fog and winner through termination. Capture authoritative events and expected per-seat views. Extend automation for cases the current check omits.
3. **Load matrix.** Total battlefield entities include mobile units and buildings. Run 500, 1,500 baseline, 3,000 stretch and 5,000 stress. Start with 2–4 players, then validate 8. Keep 16 extensible only. Combine shared goals, independent orders, large lines, chokepoints, construction churn, projectiles, combat, fog, resource flow and navigation changes. Include quiet controls and worst-case mutual visibility.
4. **Measurements.** Document CPU/GPU, RAM, OS, resolution, quality, transport, build revision, seed, entity mix, warm-up, sample duration and repeats. Capture mean/p95/p99/max tick time, tick debt, host/client CPU, frame times and FPS, memory, GC allocations, bytes per client and total outbound, input-to-authoritative-motion and input-to-visible-motion latency, sync errors and recoveries. Compare 20 vs target 30 Hz and target 60 FPS on named hardware.
5. **Proposed impairment and soak matrix.** Compare clean loopback and LAN with 50/100/200 ms RTT, 0/10/30 ms jitter, 0/1/5% loss, bursts and reconnects. Record actual impairment settings and seeds. Start with a two-hour churn run and an overnight soak. Agree thresholds before using these as release gates.
