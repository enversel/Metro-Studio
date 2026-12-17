# Direct utility intake: verification branch

**Experimental: a tap is required for every new independent shaft on this
branch.** There is no extra Options switch. At startup the log must say
that the direct intake gate is r4; the step-4 UI also checks this revision.
This branch has
no service-road experiment, AP dependency, or changes to old station layouts.
The intake is a connection to an existing road junction/end, not a separate
surface building or a new road. The core keeps its original demand and
efficiency. There is no scripted promise of power, water or sewage.

## First run in a copy of the city

1. Confirm the chosen road already supplies electricity, fresh water and
   sewage to buildings on it. Pick a visible end or junction, not the middle
   of a block. Use flat terrain for the first test.
2. Plan two crossing platforms and two sidewalk exits. Keep the invisible
   shaft core roughly 45–65 metres from the chosen road and clear of other
   roads (the supported straight-run distance is 24–180 metres).
3. In step 4, first confirm the Build button is disabled before picking a tap.
   Click on or within 12 metres of that road junction/end. A circle
   marks the tap and a guide points to the core. Right-click clears the
   selection. Click **Build station**, leaving the simulation running after
   the plans close. Do not use the game UI toolbar until the build finishes.
4. In the electricity and water overlays, inspect the core, not an exit.
   Both native lines must be present, and the core must have nonzero demand
   with full power, fresh water and sewage flows **without native road
   frontage**. Supply may need a few simulation ticks. Check both entrances
   and the underground transfer again.
5. Save separately, reload and repeat the checks. In the copy, delete only
   the new utility cable or combined pipe, one at a time. The corresponding
   shortage should return while the other supply remains. Reload the working
   save between cuts. A missing road-access or pedestrian warning is not
   proof of utility supply, and this branch does not hide either warning.
6. If connection fails, capture lines with [direct intake], [direct supply]
   and [exit supply]. The first reports chosen assets, node IDs, topology and
   native water registration. The second records supply after build/reload
   and on changes, and requires non-road, live native consumer connections
   plus fully met demand to report directFull=True.

## Failure boundaries

The geometry proposal lowers its inner curve controls, without moving the
road or core, to fit modest dips. It rejects a stale tap or a route that
cannot be kept buried within that bound before initial construction. The station and utility lines use separate native Apply passes.
The second pass requires both new utility edges to bind to the selected node
and the core's respective owned utility port; it refuses deletions or road
edge topology changes. A rejected utility preview leaves the station intact.
The short approaches can join the existing road node and the engine's
actual owned core port. For a native socket less than two metres below
the terrain, the last curve control sits six horizontal metres from the
socket so the run can remain buried until the final approach. The middle
still requires the same clearance, and neither endpoint is moved. Native validation still decides
whether the game accepts the course. A visible line is not proof of supply.

Consumer-only water buildings were not independently discovered by the
public older engine's building graph. After a real pipe reaches an owned
core water port, a scoped enrollment requests the native graph to make the
consumer edge. Existing direct-intake saves are included when a native
pipe is genuinely snapped to that owned port, even if placed by hand. An unchanged empty enrollment is removed before dispatch.
If an off-road core with a live attached pipe already has positive demand
but its native consumer edge still has zero capacity for both services,
seed the consumer edge with that demand. This also applies to an existing
save. The native simulator still decides whether that demand can be met.
The audit logs consumer-edge capacity and actual flow separately.
Metro Studio never creates fake supply edges or writes consumption results.
No terrain mesh, road class or zoning is changed on behalf of the intake.
Automatic cleanup of free utility lines upon station demolition is not yet
implemented. Use the network bulldozer in the test copy if needed.
