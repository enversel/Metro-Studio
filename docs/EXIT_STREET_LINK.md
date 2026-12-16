# Secondary entrance: native sidewalk access trial

In the 3-platform / 2-entrance test, both authored ramps reached the shared
shaft. Their underground spawn markers resolved to station-owned lanes. Neither
mouth exposed the direct side-link detected by the existing audit, although
entrance 1 worked. The latest two entrances had equal world Y; the earlier
owner-relative height correction is retained but does not resolve this case.

Reference: [StairBuilder, NativePaths.cs](https://github.com/zacumyou/StairBuilder/blob/b8cfe5bfc9f7989deda797156a4db0225ff0a773/src/NativePaths.cs).
Its terrain-relative elevation is distinct from world position. It also uses
independent native pedestrian access points to connect walking lanes. This
implementation does not copy that mod's code or add it as a dependency.

After a new shared-shaft station is applied, an extra entrance without an
observed external edge can get a native pedestrian access point between its
actual ramp mouth and an eligible sidewalk or public footpath. No road or
platform positions are changed. The nearby pedestrian lane must be on the
same side of the carriageway; the attempt is bounded to a short, nearly level
gap. The connector logs the native access/end lanes, and removes the access
point if they select the wrong edges or if its entrance/edges disappear. No
existing road edges, ECS lanes, utility links or warning flags are overwritten.
Existing saves are not automatically retrofitted.

## In-game check (Anarchy ON)

1. On a copy save, build **3 platforms / 2 entrances**. Put #2 next to an
   ordinary sidewalk on the same side, with #1 a noticeable walk away.
2. After opening the lines, follow a citizen from the sidewalk through #2
   onto a train, and a citizen alighting and walking out through #2.
3. Check `[exit street]` lines in MetroStudio.Mod.log. A submitted marker is
   not a passed test. `linked` means the engine resolved the expected two lanes,
   but actual citizen use is still the acceptance criterion. If a link cannot
   be made, the log distinguishes no sidewalk, wrong lanes and unresolved lanes.
4. Verify #1 and underground transfer still work; save, reload, and verify #2.
   Electricity, water and the road-required warning are unchanged.
