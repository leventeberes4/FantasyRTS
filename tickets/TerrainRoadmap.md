# Battlefield terrain roadmap

See the [multiplayer audit](MultiplayerAudit.md) and [NET backlog](MultiplayerRoadmap.md) for network validation of TERR-022 through TERR-024 and shared obstacle work in TERR-028.

Use the [strategic and close-up visual references](../docs/art/README.md) for all art reviews.

This is the authoritative TERR sequence. PREVIEW identifiers in archived phase reports describe implementation steps. [MAP tickets](BattlefieldVariety.md) track additional variety and larger live maps. Implemented means the feature exists. Art approval and hardware performance require separate review.

## Phase 1 — Battlefield foundations

| ID | Task | Current evidence and remaining work |
| --- | --- | --- |
| TERR-001 | Battlefield configuration | Implemented. Editable profile with validation, layout and water controls. Live uses its own 200 m preset. |
| TERR-002 | Deterministic generation | Implemented for matching settings and generator versions. Seed 1739 fingerprint FC4D14FB in v2. |
| TERR-003 | Elevation and moisture | Implemented with shared region scale and edge warp. Independent controls remain optional. |
| TERR-004 | Biome classification | Implemented. Seven correlated biomes, three layout families and coverage tests. |
| TERR-005 | Debug visualization | Implemented. Inspect five layers and export PNGs in [Battlefield preview](BattlefieldPhase1.md). |

**Review checkpoint** — Approve biome distribution before further decoration. Compare seeds 1743 (plains with ponds), 1744 (woodland with a river) and 1739 (broken ridges with a river) at default preview dimensions. Use Automatic for both controls. V2 changes terrain for existing seeds. Use matching builds for multiplayer.

## Phase 2 — [Landscape](BattlefieldPhase2.md)

| ID | Task | Status |
| --- | --- | --- |
| TERR-006 | Continuous terrain mesh | Implemented with tiled geometry |
| TERR-007 | Blended ground materials | Implemented, art review pending |
| TERR-008 | Mountain ridges and cliffs | Implemented. Seeded shelves, broken crests and directional rock shading. See Phase 2 comparison |
| TERR-009 | Rivers, streams and ponds | Implemented. Ponds omit the river valley and tributaries. Dry override available |
| TERR-010 | Winding road networks | Implemented. Slope-aware routing, graded main roads and mine access tracks. Strategic art review pending |
| TERR-011 | Irregular farmland | Implemented with warped parcels |
| TERR-012 | Bridges and crossing points | Implemented with crossing tests |

**Review checkpoint** — Approve landscape composition at strategic camera distance.

## Phase 3 — [Vegetation](BattlefieldPhase3.md)

| ID | Task | Status |
| --- | --- | --- |
| TERR-013 | Polyperfect asset classification | Completed. The active [original library](../Tools/Blender/README.md) supersedes the initial Polyperfect catalog with 22 meshes across 14 roles |
| TERR-014 | GPU-instanced vegetation renderer | Implemented. [Dense forest benchmark](BattlefieldPhase3.md) covers 256–1,024 m maps. Live GPU timing outstanding |
| TERR-015 | Continuous forest generation | Implemented. [Three-seed canopy regression and benchmark](BattlefieldPhase3.md) |
| TERR-016 | Forest edges and clearings | Implemented. Visual woodland margins, deterministic glades and close-up shrubs. Review seed 1739 near (300, 326) |
| TERR-017 | Mystical forests | [Palette and glow pass](BattlefieldPhase3.md#terr-017--mystical-forests) implemented with rebuilt [folded foliage](../Tools/Blender/README.md). The [reference](../docs/art/README.md#mystical-forests) guides appearance only. |
| TERR-018 | Swamps and wetlands | Implemented, visual review pending |
| TERR-019 | Wind and vegetation animation | Implemented. Use Wind in Landscape Preview. Seed 1739 rendered distinct frames at 0 and 1 seconds and identical frames on rewind at both zoom levels (29 detail draws, 14 overview). |

## Phase 4 — [Gameplay integration](BattlefieldLive.md)

| ID | Task | Status |
| --- | --- | --- |
| TERR-020 | Traversal and buildability masks | Implemented for ground navigation and placement |
| TERR-021 | Navigation integration | Implemented for live maps |
| TERR-022 | Strategic connectivity validation | Implemented. Edited zones require a reachable fallback. Preview and host check hero placement against the same land component. Launch validates both starts and every vein. |
| TERR-023 | Balanced resource placement | Implemented for four accessible vein pairs with route cost checks |
| TERR-024 | Multiplayer seed synchronization and validation | Implemented. Loading requires matching accepted seed, generator version and gameplay fingerprint before placement. Serialized handshake covered in EditMode. Two-player transport smoke test pending. |

## Phase 5 — [Environmental destruction](BattlefieldPhase5.md)

| ID | Task | Status |
| --- | --- | --- |
| TERR-025 | Vegetation health and flammability | Partial. Fuel and burn state exist, separate vegetation health outstanding |
| TERR-026 | Deterministic fire propagation | Implemented with replay tests |
| TERR-027 | Burning and charred visual states | Implemented |
| TERR-028 | Localized navigation updates | Open. [Idle frame measurements](../docs/IdleFrameBenchmark.md) and [navigation backlog](HybridNavigation.md) |
| TERR-029 | Spell and combat interaction | Partial. Ignition and damage exist, review attack coverage |

## Phase 6 — [Optimization and polish](BattlefieldPhase6.md)

| ID | Task | Status |
| --- | --- | --- |
| TERR-030 | LOD and vegetation culling | Implemented, live performance validation pending |
| TERR-031 | Lighting, fog and atmosphere | Partial. Local mist exists, scene lighting review pending |
| TERR-032 | Environmental audio | Open. Verify biome ambience separately from combat effects |
| TERR-033 | Large-army performance benchmarks | Partial. Existing movement benchmarks need live terrain and wildfire scenarios |
| TERR-034 | Multi-seed regression testing | Partial. Fixed regression seeds covered, expand live seed and layout sweep |
