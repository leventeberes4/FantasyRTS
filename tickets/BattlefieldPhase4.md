# Phase 4 — Traversal and resource review

Open **Frontier → Battlefield preview → Open 3D landscape → Routes**. Toggle Routes again to restore the vegetation view. Opening the landscape bakes navigation to place mine access tracks. The first Routes click creates the overlay from the cached bake.

| Overlay | Default land rule |
| --- | --- |
| Charcoal | Water outside crossings, steep terrain |
| Sand | Roads and marked crossings, cost 1 |
| Pale green | Meadow and farmland, cost 2 |
| Dark green | Forest, enchanted woodland and passable ridge, cost 3 |
| Blue | Marsh, cost 4 |
| Cyan and red | Starting positions |
| Yellow | Gold vein sites |

## Review tickets

- PREVIEW-018 converts samples to the existing NavigationGrid and NavigationWorld. Both use the same static blockers. Only the weighted planner uses the terrain costs. Grid origin is the southwest corner, in metres.
- PREVIEW-019 computes two distance fields using the default land profile's legal transitions and diagonal weights. Isolated cells are walkable cells unreachable from the west start. The overlay reports them separately from start connectivity.
- PREVIEW-020 selects four gold pairs near the starting clearings, middle and flanks. Sites need a clear patch and a reachable route. The gap compares each player's weighted travel cost to their own corresponding site, rounded up against the smaller cost. Pairs exceeding 10% are omitted. Maps with missing pairs or disconnected starts fail Balanced. This criterion does not guarantee equivalent tactical advantage.
- PREVIEW-021 checks the default seed and two seeds that require alternate placement. Tests exercise GridPathfinder from both starts, crossing midpoints and a dry rectangular map.

The bake uses a single default land profile. Terrain costs are relative planning weights. The route study does not change unit speed, flying movement, match spawning, network state or the live FrontierMap. No faction buildings are placed. Review other profiles, actual building footprints and army throughput before switching live matches to this map.
