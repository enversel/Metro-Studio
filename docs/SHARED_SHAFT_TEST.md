# Underground station acceptance, 1–4 platforms and 1–12 exits

Keep the known-good C2 save, including the original exits and stops, as a
separate slot. New parts use the established C2 owner and native track types.
The first exit is the serviced station building. The game still decides
whether it has a road connection. All entrance ramps join the shared
underground network at its upper landing.

1. In a copied save, turn both B1 comparison probes off. Start at −20 m with
   a 10 m step. Leave Anarchy construction off for the first attempt at a new site.
2. Test placement on bare terrain, a roadside sidewalk and a separate ground
   footpath. One Q/E tap should turn a platform or entrance by 2.5° at the
   default setting. The entrance should keep its cursor position and heading
   as it crosses a road edge. On a sloping footpath, verify the centre sits at
   the clicked surface height rather than at the terrain underneath.
3. Try three crossing platforms with two entrances, one in a dense roadside
   area. If a native overlap requires Anarchy, retry only in the copied save.
   Check both entrances by following passengers from the sidewalk to a train.
   Verify services at the primary entrance and underground transfer between
   the deepest and shallowest platforms. Free placement does not add a road,
   utility line or pedestrian route to an isolated spot.
4. Stress-test four platforms (−20/−30/−40/−50 m) and 12 spaced exits. Confirm
   the fifth platform and 13th exit cannot be added. Check independent rail
   snapping and a boarding movement on each floor. Exit/track connectivity in
   the log is not a substitute for actual use.
5. Save, fully restart the game, and load. Verify both entrances and the
   deepest transfer are still usable and nearby surface buildings remain.

Expected log summaries at the cap: `exitPaths=12/12 floorPaths=4/4
independentRail=True`. Compare target and live height in `[exit placement]`
and check the first entrance's `nativeRoad` in `[road probe]` after Apply.
A rejected preview does not place pieces. Capture `[placement check]`,
`[exit placement]`, and `[shaft C2]` when there is a failure. Do not use Anarchy
on a live city to push through unexpected building conflicts.
