# Phase 6 — Generated landscape preview performance

PREVIEW IDs identify historical implementation steps. See the [original roadmap](TerrainRoadmap.md) for current ticket status.

Open **Frontier → Battlefield preview → Open 3D landscape**. The counters show terrain and vegetation draws submitted for the most recent render. Separate flame draws are excluded. Pan and zoom to check culling, then toggle Routes to hide vegetation.

| Ticket | Change | Verification |
| --- | --- | --- |
| PREVIEW-027 | Group whole simulation chunks into render tiles up to 128 samples per side. Reuse build buffers. | A 416 × 288 m rectangle retained all 718,848 ground indices, including partial edge tiles. |
| PREVIEW-028 | Share vertices between water and ground submeshes. Store road coverage in the color alpha byte and derive water depth from height. | Crossing export matched the previous image exactly. |
| PREVIEW-029 | Cull cells by vegetation bounds, then batch visible transforms per mesh and material, up to 1,023 instances per draw. | Three pixels differed in the 1,600 × 1,000 strategic overview. |
| PREVIEW-030 | Reuse the preview command buffer and frustum planes, initialize wildfire on first ignition and release the navigation texture CPU copy. | Checked ignition, Routes, burnout and reset at seed 1739. |

## Editor measurements

Unity 6000.2.12f1, seed 1739, square landscapes, 1 m samples, 32 m source chunks. Each run opened a new snapshot from existing biome masks. Mesh memory sums Unity Profiler runtime sizes of terrain, water and bridge meshes immediately after construction, before the first render. MB uses decimal units. Recording time averages 20 CPU iterations after one warm-up, clearing a command buffer and invoking the terrain and strategic foliage draw methods with all bounds included. These timings exclude GPU execution and live gameplay.

| Side | Meshes before → after | Mesh MB before → after | Recording ms before → after | Final terrain + foliage draws |
| --- | --- | --- | --- | --- |
| 256 m | 83 → 6 | 4.84 → 3.84 | 0.233 → 0.053 | 9 + 16 |
| 512 m | 309 → 19 | 18.39 → 14.46 | 0.660 → 0.093 | 27 + 19 |
| 1,024 m | 1,195 → 67 | 71.77 → 57.35 | 3.927 → 0.370 | 98 + 35 |
| 2,048 m | 259 after | 219.34 after | 3.057 after | 334 + 115 |

The 2,048 m map took 2.29 s to open from existing masks. After rendering, Unity reported 426.22 MB for its meshes. Budget for the uploaded geometry as well as textures and other scene data. No baseline was collected for that size. The preview retains full terrain resolution. Live army simulation, multiplayer and frame rate on target hardware still need separate profiling.
