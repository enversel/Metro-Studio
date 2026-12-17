# Independent shaft probe

C2 only. C1 and the vanilla comparison retain their original build. Old prefab
names remain available; new shaft cores and attached platform modules have
distinct names. Use a copied save, not the only copy of a city.

- A meshless station building is registered at the shaft's X/Z. Its origin
  remains at terrain height for native lot bookkeeping; it has no visible
  head, entrances or tracks. Native platform upgrades belong to this core.
- All exits instantiate the same non-station prefab. No exit owns the train
  service, platforms, or shared walking graph. The ramp, surface approach,
  underground shaft and links are submitted as ordinary network courses
  without a building owner. Shared endpoints use one exact world coordinate
  and one local terrain-relative elevation. The approved shaft shape and
  depths are unchanged.
- Sidewalks are candidates, not forced connections. No road is explicitly
  split, nor are utility flows, citizen trajectories or access warnings
  overwritten. Small gaps and unsuitable slopes may still leave a course
  without an approach.
- After Apply, check `[shaft core]`, `[shaft C2]` (`owner` and
  `installedUpgrade` for each floor), `[exit course]`, and user-observed
  ingress/egress. Verify transfer and save/load before merging. The lane
  references confirm only part of the route; observed use is the pass
  criterion. Owner-independent test paths do not claim automatic removal
  with a demolished core. Use a disposable save until cleanup is implemented.

Design reference: Placemaker's path-network placement and shared junction
geometry (jackwrichards/placemaker, 51b39d1). This implementation uses no
Placemaker code or runtime dependency.
