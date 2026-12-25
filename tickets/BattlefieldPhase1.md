# Battlefield generation · Phase 1

See the [terrain roadmap](TerrainRoadmap.md) for all 34 original tickets. Generator v2 adds Layout and Water Mode. Choose Automatic for both to compare 1743 (plains), 1744 (woodland) and 1739 (broken ridges). Water coverage of zero always gives dry terrain.

Open **Frontier → Battlefield preview** in Unity. The window samples the generator without entering Play Mode. The default profile lives in Assets/_Game/Data/FrontierPreview.asset. Create alternatives with Create → Frontier → Battlefield profile.

| Ticket | Deliverable | Acceptance check |
| --- | --- | --- |
| TERR-001 | Editable profile with dimension and coverage validation | Invalid sizes and percentages cannot generate a new map |
| TERR-002 | Versioned deterministic generation | Seed 1739 and the default profile give fingerprint FC4D14FB in version 2 |
| TERR-003 | Elevation, moisture, canopy and approach masks | Switch layers and inspect a sample under the pointer |
| TERR-004 | Seven biome regions with shared borders and start clearings | Coverage, spatial continuity and asymmetry tests over fixed seeds |
| TERR-005 | Interactive preview and PNG export | Browse seeds, regenerate, restore the saved seed and export the selected layer |

## Reviewing the preview

Use the arrows to compare adjacent seeds. The seed field belongs to the preview until **Save seed** is pressed. Other fields edit the selected profile directly and support Undo. Press **Regenerate** after editing them. **Use profile seed** returns to the saved seed.

The initial area is 512 × 512 metres with one sample per metre. South-west is sample (0, 0). The default 2 m navigation cells and 32 m chunks are alignment constraints reserved for later integration. No runtime grid is produced here. The fingerprint covers the five output layers. Record the profile and generator version along with the seed when sharing a layout.

Elevation and moisture are relative values, 0–255. Canopy represents woodland suitability. Bright areas in Approaches show where the generator favours maneuvering space. The named biomes use ranked masks and whole contour bands, so coverage is approximate. Meadow receives the remaining area. Each default starting clearing has a 32 m radius. The preview places no buildings or resources.

## Review boundary

Evaluate woodland continuity, the amount of open land, ridge silhouettes, wetland locations and the spacing of the approaches. The water mask describes candidate water corridors. Crossings, river meshes, roads, navigation connectivity and resource fairness are later tickets. The preview leaves the existing match generator, scene, movement, fire and networking unchanged.
