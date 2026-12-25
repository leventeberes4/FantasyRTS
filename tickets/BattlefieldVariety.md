# Battlefield variety and larger live maps

Supplement to the [terrain roadmap](TerrainRoadmap.md). Generator v2 implements three layout families, profile water overrides and layout-preserving balance retries. MAP-001 through MAP-003 remain in review for resource links, army movement and edited zones. MAP-004 and MAP-005 remain in the backlog.

## MAP-001 — Vary the shape of the battlefield

Use the seed to choose a layout before generating biome masks. Include open plains, woodland clearings and broken ridges. Replace the three fixed approach bands in `BattlefieldGenerator` and the matching road template in `BattlefieldLandscape.Routes`. Connect clearings, resources and actual crossings with a variable road network. Keep room for flanking and narrow paths.

**Verify** — Compare a fixed seed set in the preview and in accepted live matches. Include a layout with no central lane and one with a broad uninterrupted maneuvering area. Measure the largest connected open area after excluding strips too narrow for the test army. Verify that a large group can cross it without splitting into columns.

## MAP-002 — Make rivers optional

Choose dry land, local ponds or a river independently of the road layout. Separate pond generation from the continuous drainage mask. Generate tributaries only when a river exists. Place bridges and fords only at actual road crossings.

**Verify** — A dry seed has no water or crossings. A pond seed has no bank-to-bank river dividing the map. A river seed has reachable crossings. Each seed reproduces its terrain and roads. Scope the existing seven-road and mandatory-ford assertions to their original fixture.

## MAP-003 — Preserve variety through balance checks

Depends on MAP-001 and MAP-002. Replace fixed vein search targets with candidates from the generated open areas. Keep eight buildable veins and the current 10% paired travel-cost tolerance from reference starts. Validate deployment access for edited zones separately. Retry within the selected layout and water mode. Avoid sending unrelated failures back to a single fallback seed.

**Verify** — Log the requested and accepted layout, water mode, seed and retries across a seed sweep. Check that every layout survives filtering, both sides can reach the veins and no decorations add blockers.

## MAP-004 — Share map dimensions across the live game

Use a single map definition for dimensions, sample spacing, cell size, origin and rotation. Replace the 200 m and 100-cell assumptions in terrain conversion, order bounds, placement, camera, shaders, minimap, fog and fire. Keep the default north and south strips at 20% each. Include drawn formation coordinates in the bounds audit.

**Verify** — Round-trip corners, edges, bridges, deposits and hero placements on the current square, a larger square and a rectangle. Repeat rapid movement orders around obstacles above 10,000 cells, where `SimulationDriver` currently disables immediate first steps.

## MAP-005 — Offer larger sizes in the lobby

Coordinate large-map performance checks with the [hybrid navigation backlog](HybridNavigation.md). The adaptive hierarchy remains experimental until benchmarked.

Depends on MAP-003 and MAP-004. Let lobby managers select tested sizes. Synchronize the accepted seed, dimensions, layout, water mode and generator version before deployment. Refresh the minimap and revalidate zones when settings change.

**Verify** — Compare host and guest terrain fingerprints, sites and zone bounds. Run a two-player mine and movement check at each size. Profile generation time, peak memory, frame time, path latency and network traffic under army and wildfire load. The [Phase 6 measurements](BattlefieldPhase6.md) cover the preview only.
