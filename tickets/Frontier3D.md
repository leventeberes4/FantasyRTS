# Mirrored Frontier

## Match tasks

- [x] Run the match in Development.unity and use SimulationDriver, the existing unit registry, movement queue, navigation and RTS camera.
- [x] Roll a map seed on the host. Mirror forests, mountain ranges, fields and four pairs of gold veins.
- [x] Start each player with one hero. End the match when a hero dies.
- [x] Require a vein for every mine. Destroy hostile mines to free the vein.
- [x] Add shrines, converters, gold treasuries and essence reservoirs.
- [x] Support single training, repeated training and cancellation.
- [x] Add ground melee troops, archers, magical attackers, Reavers and two flying troop types.
- [x] Add a solo opponent and host-controlled FishNet play over LAN or Steam.
- [x] Test terrain, movement, resource rules, production, resurrection and the solo end condition.
- [ ] Verify Steam relay play between two Steam accounts.

## Play

Open Assets/_Game/Scenes/Development.unity and press Play. Choose Solo battle for a match against the computer. The scene's FrontierGame component replaces the development spawner at runtime. Disable it in the Inspector to use the original movement sandbox.

Use WASD to pan, Q/E to turn, the wheel to zoom and Space to focus your hero. Left click selects, Shift adds, and dragging selects a group. Right click terrain to move or an enemy to attack. Left click the minimap to look around or right click to send selected units. Destroy the enemy hero to win.

Select your hero, choose Mine and left click the nearest gold outcrop. Construction sites must be within 15 metres of the hero. A finished mine produces 9 gold per second. A shrine produces 5 essence per second. An active converter spends 5 essence for 8 gold per second. Select it to pause. Treasuries and reservoirs add 300 to their respective capacities. There is no passive income. Keep enough gold to replace a lost mine.

Select a finished Barracks for Humans, Orcs or Archers, a Tower for Mages or Reavers, or an Aerie for Dragons or Valkyries. Train one ends after the current recruit. Repeat buys another when funds allow. Cancel refunds the paid recruit up to storage limits. Clear space around a blocked building to deploy.

Flying units cross terrain. Heroes, archers, spellcasters and flyers can target them. Reavers can raise fallen allies for 20 essence or salvage either side's dead for half their recruitment gold. Choose the spell then click a gravestone within 14 metres. Bodies last 25 seconds.

## Connections and builds

Use Frontier > Build Windows player to produce Builds/Frontier/FantasyRTS.exe. Keep the executable alongside its Unity data and libraries. For LAN, host on one copy and join with the host's address on the other. Two local copies can use 127.0.0.1. Steam hosting displays the Steam ID to enter on the other machine. Both players need Steam running on separate accounts. The scene defaults to test App ID 480. Set the assigned app ID on FrontierGame before distribution. There is no lobby browser or account allowlist.

The host runs the simulation at 20 Hz and sends snapshots at 10 Hz. The guest sends orders for player 2. Only one guest is supported. Disconnect ends the session. Use trusted peers.

FishNet 4.7.5 is pinned in Packages/manifest.json. Assets/Plugins includes Facepunch.Steamworks 2.5.2 Unity release binaries and FishyFacepunch revision f2900481e3b4804dfe2b15ceebf29b6fd5fdbf63 with their licenses.

## Verification

All 205 EditMode tests passed. A pair of local Windows players using FishNet and Tugboat reached tick 170 with matching seed 309678012. Both verified the host mine, guest barracks and movement of both heroes after construction. To repeat, launch one player with -frontierHost -frontierCheck and a second with -frontierJoin -frontierCheck. Each exits after logging the result.
