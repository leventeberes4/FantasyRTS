# Phase 3 — Vegetation and atmosphere

## Active original foliage library

The current 22-model catalog reserves Moonwood, two Spires and the ancient tree for enchanted woodland. Normal trees never spawn in the enchanted mask. Both forests use opaque folded geometry and vertex shading. Ground shadows are baked approximations. The live camera now uses full detail through 85 m height and the preview through 130 m orthographic size. Earlier measurements below used the previous thresholds.

See the [Blender pipeline](../Tools/Blender/README.md). Live matches and the preview use two spruces, two pines, two oaks, a birch, an ancient tree, two deadwood forms, reeds, cattails, glowing and ordinary mushrooms, two shrubs, ferns, grass and flowers. Ground cover is visual only. Strategic zoom keeps shared crown meshes and omits the small plants. Mist and glow halos use billboards.

The rebuilt library measured 3,449,168 triangles in 29 draws at 0.189 ms median CPU submission for the dense 512 m detail view (seed 1744, 1,123 instances), up from 2,255,442 triangles. The 1,024 m overview measured 2,615,412 triangles in 43 draws at 0.552 ms. Profile GPU time near the detail transition before signing off. Seed 1739 reached about 13.33 million triangles at orthographic size 129. CPU submission excludes GPU time.

## Historical custom asset review before TERR-015

ART-001 — [Blender export and Unity review](../Tools/Blender/README.md) verified with Blender 5.3.1.

ART-002 — First spruce prototype ready for review in **Frontier → Review spruce**. Compare crown structure with the [visual targets](../docs/art/README.md) before adding variants. Check imported vertex cost, LODs and lighting before replacing any live models.

## TERR-013 — Historical Polyperfect vegetation catalog

The following table documents the replaced bindings. **Frontier → Refresh landscape assets** now rebuilds the original Blender library catalog. The refresh checks missing meshes, duplicate entries within a role, vertical extent, submesh counts and role coverage. Preserve order within a role for stable visual selection.

| Placement role | Poly Universal Pack meshes | Biomes |
| --- | --- | --- |
| Spruce | Mature spruce A, B | Forest, enchanted |
| Pine | Mature pine B, A | Forest, enchanted |
| Oak (broadleaf) | Mature oak A, beech B, birch B | Forest, enchanted |
| Ancient | Big fantasy oak | Enchanted |
| Glow | Medium glowing mushroom cluster A | Enchanted |
| Snag | Dead oak A, dead birch B, fantasy swamp tree B | Marsh |
| Reeds | Cattail group A and single mature cattails A, B | Marsh |
| Shrub | Round small and short bush A | Woodland edges and nearby meadow, added in TERR-016 |

Mist uses a procedural billboard. Terrain textures handle fields and grass. No prefab colliders enter navigation. The seed and planting coordinates select detailed meshes. Distant trees still share simplified crowns. Seed 1739 at 512 m recorded 21 vegetation draws in the overview and 26, 46 and 42 in focused forest, enchanted and marsh views respectively. These editor counts do not measure live frame rate.

## TERR-014 — GPU-instanced foliage benchmark

Run **Frontier → Benchmark foliage**. Seed 1744 uses 39% forest plus 8% enchanted cover. The fixture isolates vegetation before mine tracks. Detail uses a 115.2 × 72 m box at map center. Overview covers the full map. Each case records 100 command buffers after five warmups. CPU times exclude GPU execution and other gameplay systems.

| Map side | Detail triangles before → after | Detail median CPU ms before → after | Overview instances | Overview draws | Overview median CPU ms after |
|---|---|---|---:|---:|---:|
| 256 m | 1,123,274 → 687,855 | 0.037 → 0.060 | 1,496 | 18 | 0.045 |
| 512 m | 2,453,842 → 1,426,424 | 0.071 → 0.110 | 5,973 | 21 | 0.124 |
| 1,024 m | 2,018,284 → 1,114,780 | 0.214 → 0.238 | 27,577 | 39 | 0.522 |

Individual bounds cost 24 bytes per plant before list capacity and overhead. Detail submission trades a small increase in CPU time for fewer triangles. Overview triangle counts stayed identical. Before and after PNGs for seed 1739 were byte-identical in the forest, enchanted, marsh and overview views. Measure GPU frame time separately on target hardware.

## TERR-015 — Continuous forest generation

Neighboring candidates share seed-based density, maturity and species patterns. Strategic crowns and detail meshes use darker lower foliage and warm highlights. The custom spruce remains a separate prototype. Trees stay inside forest and enchanted masks and respect mine tracks and main roads.

The regression projects circular strategic crown footprints onto dry forest samples outside roads at 1 m resolution after mine tracks are placed. This estimates cover, independent of camera or shading. Counts include enchanted trees.

| 512 m seed | Trees before → after | Estimated forest cover before → after |
|---|---|---|
| 1739 | 5,474 → 6,353 | 91.33% → 95.49% |
| 1743 | 5,515 → 6,705 | 91.01% → 96.61% |
| 1744 | 4,056 → 5,845 | 82.37% → 94.04% |

Using the separate dense benchmark above, the 1,024 m overview now submits 37,800 instances, 2,182,111 triangles and 47 draws in 0.613 ms median CPU time. The 512 m detail view submits 2,208,594 triangles in 24 draws. Recheck GPU time before further density increases.

## TERR-016 — Forest edges and clearings

The visual woodland mask blends meadow and forest ground across the boundary, tapers tree height and density, and opens glades inside deep woodland. Look near (300, 326) on seed 1739. Glades retain the underlying forest traversal and fire rules. Shrubs occupy unused candidates near the boundary and disappear at strategic zoom.

After this change, projected crown cover is 94.52%, 94.83% and 93.14% on seeds 1739, 1743 and 1744. The 1,024 m stress overview recorded 48 draws and 0.614 ms median submission time. The 512 m detail view recorded 26 draws and 2,348,825 triangles.

## TERR-017 — Mystical forests

Use the Enchanted camera on seed 1739. Look for olive and cool green foliage, violet ancient crowns with warm highlights, dark green ground and cyan mushroom caps with shaded stalks. The art pass uses the existing meshes and keeps the original biome and placement rules. The foliage shader handles crown shading at both detail levels. Atmospheric lighting remains TERR-031.

Before and after, the ordered plant signatures (kind, position, height and angle) matched for seeds 1739, 1743 and 1744. Seed 1739 used 48 vegetation draws at the Enchanted camera and 22 in the overview in both passes.

## Original preview review

Open **Frontier → Battlefield preview → Open 3D landscape**. Toggle **Vegetation** to compare placement against the ground masks. Use **Enchanted** and **Marsh** for close views and **Frame map** for the canopy overview.

| Ticket | Review |
| --- | --- |
| PREVIEW-013 | Rebuild a seed and compare vegetation placement. Inspect routes and banks with the overlay toggled. |
| PREVIEW-014 | Inspect woodland density and the spruce, pine and oak silhouettes at strategic zoom. |
| PREVIEW-015 | Check ancient trees, cool foliage tones and mushroom glows in enchanted regions. |
| PREVIEW-016 | Inspect dead trees, cattails and local mist along wetland edges. |
| PREVIEW-017 | Zoom across the detail threshold. Verify that only the preview camera receives instance submissions. |

The generator hashes 3 m candidate cells and samples the biome, canopy, road and water maps. Placement uses no global RNG. Marsh reeds favor banks. Woodland trees use additional road clearance based on species. The test for open ground disables all woodland and marsh coverage.

The editor groups transforms into 48 m cells, culls groups against the preview frustum and submits GPU instances. An orthographic size above 85 m switches tree models to simplified crowns and omits small reeds and mushroom geometry. Close views use the Poly Universal Pack meshes with a dedicated preview shader. Mist and glows are static camera-facing effects. The preview has no per-plant GameObjects or colliders.

This stage does not change match generation, obstacle registration, movement or fire. Performance with a live army remains unmeasured.
