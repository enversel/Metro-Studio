# Underground station acceptance, 1–4 platforms and 1–12 exits

Keep the known-good C2 save, including the original exits and stops, as a
separate slot. New parts use the established C2 owner and native track types.
The first exit supplies station services; later exits are roadside entrances
and all ramps join the shared underground network at its upper landing.

1. In a copied save, turn both B1 comparison probes off. Start at −20 m with
   a 10 m step. Leave Anarchy construction off for the first attempt.
2. Repeat C2: two crossing platforms, one snapped exit, and a line serving each
   platform. Confirm citizens transfer without resurfacing.
3. Try three platforms with two exits on different sides or different roads.
   Check both entrances by following passengers from each sidewalk to a train.
   Verify someone transfers between the deepest and shallowest platforms.
4. Stress-test four platforms (−20/−30/−40/−50 m) and 12 spaced exits. Confirm
   the fifth platform and 13th exit cannot be added. Check independent rail
   snapping and a boarding movement on each floor. Exit/track connectivity in
   the log is not a substitute for actual use.
5. Save, fully restart the game, and load. Verify both entrances and the
   deepest transfer are still usable and nearby surface buildings remain.

Expected log summaries at the cap: `exitPaths=12/12 floorPaths=4/4
independentRail=True`; each `[road probe]` should still show the expected
road after Apply. A rejected preview does not place pieces. Capture
`[placement check]` and `[shaft C2]` when there is a failure. Do not use Anarchy
on a live city to push through unexpected building conflicts.
