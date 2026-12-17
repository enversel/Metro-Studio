# Metro Studio field validation

Base: `0fdfb75`. Use the same mod playset and a copy of a city from before the station was built. Close the game before deploying; confirm the new version in the game log before rebuilding a station. Do not load a second local or subscribed Metro Studio DLL. The test build does not update an existing station's baked entrance connections or utility sockets.

## Common test build

Use the clean test worktree created for the manual-utility build. If `git status --short` shows changes, keep that worktree and use a new one rather than resetting it.

```powershell
Set-Location 'C:\CS2Modding\Metro-Studio-main-test'
git status --short
git fetch origin
git switch --detach origin/luna/astra-station-links
git rev-parse --short HEAD
dotnet build -t:Rebuild
Set-Location UI
npm run build
```

Use `npm ci` first only if the test checkout has no `UI/node_modules`. Restart the game and look for `[station links] test-1` in `MetroStudio.Mod.log`. Stop at the first build error; do not proceed with a previously installed DLL.

## What to verify

| Check | Setup | Pass evidence |
| --- | --- | --- |
| Surface access | One station, two platforms, four exits. Include a perpendicular entrance and a small gap to a reachable same-side sidewalk. Keep one direct parallel entrance as control. | Citizens enter and exit through all intended entrances. Compare the generated links and actual lane connectivity, not merely the route shown on the planning overlay. |
| True pedestrian disconnection | On the copied save, place an entrance on a genuinely isolated surface or sever the relevant approach. | No shortcut across a road, barrier, or unconnected gap. The native warning remains available; the mod does not blanket-hide it. |
| Utility connections | Core away from service roads, source network already operational, then attach low-voltage electricity and combined water/sewage separately. | Core demand is nonzero, power is met, and fresh and sewage are both met using real edges. Verify on reload and sever each service individually on a copy. |
| Type 1 | Enable the installed Type 1 asset, then build a new entrance. Repeat with the asset absent. | Type 1 visible with the side sign and opening aligned to the entrance. Vanilla fallback remains playable if the asset is unavailable. |
| Multi-line transfer | Three platforms and at least three lines, then save/reload. | Observe actual boarding, alighting, and a transfer without resurfacing. |

For utility snapping, select the stock low-voltage ground cable or combined
water/sewage pipe, use straight mode below ground (start at -10 m if the
tool permits it), and enable Existing Geometry snapping. Move the cursor
near the core over bare terrain. The assist offers a single compatible
unoccupied socket only within 3 m horizontally. A `[utility snap] offered`
entry means only a proposed hit: check `livePipe`, `pipeEdge`, and the
actual fresh and sewage flow. No lines are built on your behalf.

## Source review

- [Placemaker, GPL-3.0](https://github.com/jackwrichards/placemaker/tree/51b39d1f9ce88094da26583c04175be327052b41): the relevant precedent is emitting real game network courses and keeping connectors in the same route network as the public paths. A drawn curve by itself does not establish connectivity.
- [StairBuilder](https://github.com/zacumyou/StairBuilder/tree/b8cfe5bfc9f7989deda797156a4db0225ff0a773): the reviewed revision separates surface picking, native pedestrian paths, and geometry. Its published README declares no additional source-license grant; the listed MIT license is for Harmony, not the rest of the project. Architectural reference only.
- [RoadBuilder, MIT](https://github.com/JadHajjar/RoadBuilder-CSII/blob/ceae1d9b1163825f1511a790c2b0b9c97588a948/RoadBuilder/Utilities/NetworkPrefabGenerationUtil.cs): networks carry explicit service components (including low-voltage electricity and water pipes). Those components are separate from placement-tool hit testing and proof of actual supply.
- [Archived engine reference](https://github.com/bworthy89/roadmod/tree/5b49a4fc0c572f2b5133df83083ebb4afe2f76a6/New%20folder): the older placement tool treats marker hit testing, network-layer compatibility, and simulation graph hookup as separate steps. Its pedestrian-island warnings are based on the game's pathfind elements, not a simple yes/no check for passengers at the station. This is historical reference, not an official current SDK contract.

No reference-mod or archived engine source is bundled with these changes. Passing the portable tests is not a substitute for a build with the current game SDK or for live passenger and supply checks.

## Test 2: water-only follow-up

Test 1 confirmed full electrical supply and pedestrian access via exits 1, 3
and 4 (exit 4's explicit link ran 7.93 m). Exit 2 is deferred. The user tried
the straight large combined pipe and saw a snap, but the log showed no water
snap offer, no live pipe at the core and no consumer edge.

Test 2 matches actual buried pipeline capabilities instead of an English asset
name and authors the new water socket at 10 m below terrain. Existing sockets
are not moved. To exercise the depth change, build a **new** independent shaft
in a copy of the save, then connect a straight large combined pipe at −10 m
from a confirmed working water and sewage main to the water socket. Use
Existing Geometry snap. Do not change the exit layout or the power setup for
this test. Verify the `[station links] test-2` startup message first.

- `[water port] physicalPipe` nonzero means a native pipeline edge actually
  touches the owned socket. `[utility snap] offered` is only a preview.
- `[direct intake] livePipe` and `[direct supply] pipeEdge` nonzero mean the
  network and station consumer have been enrolled.
- Success is sustained `fresh=800/800 sewage=800/800` with `road=0`, then
  save/reload persistence and loss of supply when the test branch is cut.
  If it fails, keep the `[water targeting]`, `[water port]`, `[direct intake]`
  and `[direct supply]` lines from startup through the placement.

### Test 2 field result

- A new core without a road connection received full electricity and 800/800
  for both fresh water and sewage. The −10 m run was removed: physical
  attachment disappeared and both flows dropped to zero. The replacement run
  laid at −30 m restored both flows to 800/800. The core socket stayed at −10 m.
- The internal audit reported four exit paths. Exits 1, 2 and 3 were used.
  Perpendicular exit 2 received a live 5.43 m sidewalk connector after moving
  closer. Exit 4 worked in test 1 with a 7.93 m connector, but the farther
  placement in test 2 produced no surface connector. This does not establish
  a three-exit limit. For a controlled follow-up, hold exits 1–3 fixed and return
  only exit 4 to its earlier working position.
- **9 m** is provisional user guidance measured from the stair mouth to a
  usable pedestrian route. It is not the engine's free-walking limit. The
  connector's existing conditional 10 m search is unchanged.
