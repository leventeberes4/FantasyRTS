# Frontier environment models

## Active library

Open Frontier_Forest.blend to inspect all 22 meshes in Frontier - Woodland studies. Compare with the [art references](../../docs/art/README.md) at tactical zoom. Keep normal and enchanted trees in separate regions.

To regenerate, run the following in Blender through the MCP blender_bridge run_python action, adjusting the repository root as needed. This replaces the generated blend and Unity FBX exports.

```python
import runpy
runpy.run_path(r"C:/Users/Levente/FantasyRTS/Tools/Blender/bridge_forest.py")
```

forest.py provides mesh utilities. fronds.py builds conifers and folded foliage, grove.py builds broadleaf and enchanted trees, and wildfloor.py builds understory and wetland assets. Earlier Enchanted studies and the leaves, broadleaf and understory scripts are historical. Reimport Assets/_Game/Art/Forest/Library in Unity and check the LandscapeAssets catalog after export.

## Historical single-tree prototype

ART-001 uses Blender 5.3.1 in background mode. From the project root run `.\Tools\Blender\BuildSpruce.ps1`. Supply `-Blender` with an executable path for a different installation.

The generator in [spruce.py](spruce.py) is the source of truth. Regeneration overwrites the editable [Blender scene](Frontier_Spruce_A.blend) and [Unity FBX](../../Assets/_Game/Art/Forest/Frontier_Spruce_A.fbx). Save hand edits under another name. Keep the FBX meta file to retain Unity references.

Use **Frontier → Review spruce** after import. It checks height in metres, ground pivot and the bark and crown split, then exports two views using the instanced game shader to `Builds/Biomes/SpruceReview.png`. Compare with the [visual references](../../docs/art/README.md). The tree uses opaque geometry with double-sided needle sprays. It has no texture maps, collider or animation. Catalog registration is a separate art review decision.
