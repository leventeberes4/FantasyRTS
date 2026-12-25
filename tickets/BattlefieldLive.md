# Live generated battlefield

Solo, LAN and Steam matches enter the same starting-zone lobby. The lobby and minimap display the actual terrain and deposits. Use **Frontier → Play solo** in the Development scene to review a match. **Frontier → Battlefield preview** remains the standalone tool for larger maps.

## Layout and coordinates

The live preset uses a 200 m square, 1 m terrain samples and 2 m movement cells. The terrain is rotated a quarter turn so the reference approaches line up with the default north and south strips. The simulation remains planar. The view projects units, plans and picking onto terrain and bridge heights.

The host searches for connected terrain with eight gold veins and at most a 10% paired route cost gap from the reference starts. If the first 31 candidates fail, seed 1 is the tested fallback. The selected seed is transmitted to the guest. The fairness check applies to reference approaches. Custom deployment zones and player-selected hero positions can change the advantage.

## Runtime integration

- Terrain geometry, textures, instanced flora and shaders are shared with the editor preview. Use **Frontier → Refresh landscape assets** if the Polyperfect or ground texture references change.
- Ground movement uses the generated obstacle mask, excludes isolated pockets and retains dynamic building blockers. Road, meadow, woodland and marsh costs use the existing weighted planner.
- Generated wildfire uses a live 18 m spread limit. Burning and ash costs refresh in batches every four seconds and on burnout. Visible burn cells travel with the filtered player frame. The minimap shows base terrain, resources, fog and visible units.
- Use matching client builds. The live preset is defined in GeneratedFrontier.cs. Larger editor profile dimensions have not been enabled in matches.

## Smoke test

Run the Windows player twice with `-frontierHost -frontierCheck` and `-frontierJoin -frontierCheck`. These flags select the same regression seed, start the lobby, wait for the deployment timer and issue a mine order from each side. Each process logs its seed and result. The host checks both completed mines. Both clients check that the enemy hero is hidden at the start.
