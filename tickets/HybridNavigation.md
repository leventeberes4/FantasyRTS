# Hybrid navigation backlog

**Direction approved.** Keep shared flow fields, individual steering and formation destinations. Apply QTPFS-style local updates first. Evaluate adaptive regional routing alongside larger maps.

## Next — Original TERR-028, localized navigation updates

1. Track changed cells for construction, destruction and wildfire. Rebuild only affected sectors, including clearance margins and shared borders. Separate cost changes from changes to walkability.
2. Replace global cache invalidation for local edits with dependency checks. Preserve unaffected fields and routes. Test closing a crossing and opening a cheaper route across sector boundaries against a fresh full build.
3. Budget queued work per simulation tick. Enforce new blockers immediately and publish consistent regional updates in deterministic order. Repeat the [idle benchmark](../docs/IdleFrameBenchmark.md) with bot construction and wildfire. Record worst frame time and confirm zero whole-map rebuilds from local changes.

## After localized updates — Fixed-sector baseline

Measure 1,000, 5,000 and 10,000 units on identical seeded scenarios with shared orders, drawn formations and independent goals. Record p95 and worst frame time, path latency, memory, route cost and arrival rate. Include open fields, dense woodland and narrow crossings.

## Alongside larger maps — Adaptive hierarchy prototype

Once [MAP-004](BattlefieldVariety.md#map-004--share-map-dimensions-across-the-live-game) supports variable dimensions, prototype quadtree regional routing behind a benchmark switch. Merge uniform open regions and subdivide around obstacles and cost boundaries. Keep local flow fields and movement unchanged. Compare both backends using the same seeds, orders and edits before evaluating larger lobby sizes.

Promote the prototype only if it improves large-map performance without regressions in reachability, clearance, determinism or group arrivals. Keep fixed sectors available for comparison.
