# Phase 5 — Wildfire in the generated landscape

Open **Frontier → Battlefield preview → Open 3D landscape**. Shift-click woodland, enchanted woodland or farmland. Pause to inspect the front, use **Step 0.5 s** for one simulation step, or **Reset fire** to restore the landscape. **Routes** colors burning ground orange and ash green. The overlay's placement and balance report describes the original map.

| Ticket | Implementation and review |
| --- | --- |
| PREVIEW-022 | Deterministic fuel mask and ignition. Confirm that roads, water, marsh, meadow and ridge cells reject ignition. |
| PREVIEW-023 | Each cell burns for eight seconds. Spread uses four neighbors, moisture-dependent delay and a seeded boundary within 36 m of ignition by default. Test a fire between two barriers. |
| PREVIEW-024 | Instanced flame and smoke billboards, fading vegetation and a persistent ground scar. Compare the same camera before ignition and after burnout. |
| PREVIEW-025 | Weighted ground navigation changes from forest cost 3 to burning cost 9 to open ash cost 2. Static blockers and dynamic occupancy remain independent. Existing sites stay in place. |
| PREVIEW-026 | Reset and replay. EditMode tests cover ordering, barriers, expiry, cost changes and reset. |

The editor updates a burn texture and updates traversal costs on an existing Routes bake. Navigation snapshots refresh on the next read after a cost revision. The first Routes bake after ignition uses the full current fire state. Runtime callers must apply changes after each accepted ignition and step, and resynchronize all cells after reset.

This is the generated landscape preview. The live match continues to use the existing stand-based Wildfire system. No damage, networking or live match map migration is included here.
