# Idle solo match frame times

## Original TERR-028 — Localized navigation updates (open)

The original Phase 5 roadmap assigned this ID to local navigation changes.
The later [Phase 6 preview report](../tickets/BattlefieldPhase6.md) reused
the number for mesh packing. That rendering work is complete.

The [Phase 5 preview](../tickets/BattlefieldPhase5.md) updates traversal
costs on an existing bake. Live matches still collapse changes into one
NavigationChanged flag, losing the affected locations.

Acceptance checks for the live implementation

- Track changed cells for construction, destruction, burning and burnout.
- Refresh affected sectors, including clearance margins and shared borders.
  Preserve unrelated navigation data and invalidate dependent routes.
- Compare reachability and route costs against a fresh full build, including
  obstacles spanning sector boundaries and fire that changes only costs.
- Repeat the idle benchmark below. Confirm local edits no longer invoke
  a whole-map rebuild and report worst frame time alongside the median.

## Baseline

Unity Editor, Development scene, Solo, 60 FPS target, VSync off.
Start the match, allow deployment to time out and leave the camera and units
untouched. Capture CPU Timeline on the main thread with deep profiling off.
Inspect SimulationDriver.Update for RTS.RebuildRoutes and its child
RTS.BuildSectorTopologies. Values below are milliseconds.

| Frame | Latest bot building observed by end of sample window | Frame time | Rebuild | Sector topology |
|---|---|---:|---:|---:|
|2395|Mine|203.2|195.9|181.1|
|2551|Shrine|198.1|192.2|178.4|
|2777|Shrine|236.9|232.0|217.0|
|3010|Tower|201.8|196.7|182.8|

Three separate 291-frame windows had median times of 16.61, 16.72 and
16.57 ms. Barracks and Shrine both appeared during the second window.
Startup separately took 251 ms at frame 2288, with 206.6 ms in topology.
The sample windows are discontinuous. Timings include Editor overhead.

FrontierBattle.Spawn marks navigation dirty on building placement.
FrontierGame.Tick calls RebuildRoutes, which recreates movement and builds
sector topology for the entire grid. Compare these markers after optimizing
local obstacle updates. Verify route connectivity across sector boundaries
after placement and destruction.
