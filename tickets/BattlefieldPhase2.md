# Phase 2 — Landscape preview

TERR-008 review uses seed 1739. Compare the eastern ridge near (435, 370) at 12 and 48 m relief, then frame the whole map at 36 m. The existing surface mesh carries the shelves and rock faces. Relief changes may affect navigation, so use identical landscape settings when comparing matches.

TERR-010 routes around steep shelves and cuts passes where needed. At 48 m relief inspect the eastern pass near (435, 370). Adjacent dry main-road samples with coverage at least 48 have a maximum axial rise of 22 cm per metre. Narrow access tracks follow walkable routes from veins to the main network. They clear foliage visually and preserve the original terrain costs. Use matching builds for multiplayer because roads affect site selection.

Open **Frontier → Battlefield preview**. Choose a seed, expand Landscape for relief (1–96 m), road width (3–14 m), plot spacing (12–96 m) and tributaries, then click **Open 3D landscape**. Reopen after profile changes to refresh the snapshot. Drag to pan, right-drag to orbit and scroll to zoom. Frame map resets the view. Next crossing cycles through the generated spans. Export PNG renders the same camera at 1600 × 1000.

| Ticket | Implementation | Check |
| --- | --- | --- |
| TERR-006 | Chunked centimetre height field with shared edge normals | Orbit along a chunk boundary at low pitch and check for seams |
| TERR-007 | Shared URP surfaces with grass, rock and dirt from Cartoon Texture Pack | Inspect ground texture and edge blending at close range |
| TERR-008 | Ridge distance, folded relief and slope-driven stone | Compare the same seed at 12 and 48 m relief |
| TERR-009 | Sea-level water mesh, bank gradients, optional feeder streams and spring pools | Toggle tributaries and compare a dry profile |
| TERR-010 | Seeded road network with one, four or seven road segments | Compare plains, woodland and broken ridges |
| TERR-011 | Warped Voronoi fields with crop rows and headlands | Change plot spacing with fixed seed and compare boundaries |
| TERR-012 | Bank-to-bank planked bridges and shallow ford treatment | Cycle crossings and verify dry endpoints |

The editor builds geometry once per snapshot and caches the rendered frame until the camera or viewport changes. Generation uses the Phase 1 masks without writing to them. Changing the landscape settings leaves the biome fingerprint unchanged. Reproduce the surface with the full profile and preview seed.

Seed 1739 has four crossings including a southern ford. Seeds 1739–1770 produced 3–6 crossings each with at least one ford using default settings. Other settings can yield different counts. Automated checks live in BattlefieldLandscapeTests.

The preview shows forest and wetland ground colors. Instanced foliage and atmospheric decoration belong to Phase 3. Crossing geometry and road costs are visual only. Navigation, obstacle data, live scene generation, route fairness and unit-scale performance remain outside this phase.
