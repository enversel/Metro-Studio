# Experimental shaft utility spur

Opt in at **Options → Mods → Metro Studio → Experimental station utility spur**.
Only new independent shaft layouts get a spur. Use a copied save. A spur is a
real road, not a passive cable: it can carry traffic and cannot yet be removed
automatically when the station is bulldozed. Remove it with the road tool if
needed. If no ready compatible AP invisible road is installed, the fallback
is a **visible** vanilla Alley / Small Road. No dependency is added. The test
does not synthesize custom prefabs, modify the loaded AP asset, or hide alerts.

## First test

1. Keep the known-good save intact. On flat ground, prepare a dead-end road
   connected to the working city grid, near buildings receiving all three
   services. Put the core 45–65 m beyond the end, and put the dead end on
   the core's front side (world +Z). Leave the straight corridor clear of
   buildings, roads, surface footpaths and tracks.
2. With the setting enabled, build 2 crossed platforms and 2 exits on
   working sidewalks away from the spur. Leave the simulation running.
   The [shaft utility] planned line reports the host node and endpoints;
   post-apply reports whether the road survived and the core took it as
   frontage. If no route qualifies or native Apply refuses, the station
   is retained; a skipped branch is not a supply success.
3. Check that demand is positive and that [exit supply] shows full power,
   fresh water and sewage, with the road identified by [shaft utility].
   A road entity or absence of a warning is not proof. Save and reload
   and check again. Confirm both exits and the underground transfer.
4. In that test save, bulldoze only the spur to confirm utility supply
   stops. Reload the prior save and confirm it returns. Turn the setting
   off before building in your normal save.

## Scope

The experimental route is a straight, gentle ground spur up to 100 m from
an existing dead end. It does not split a road, retry a failed application,
edit demand or guarantee capacity. Local served buildings provide evidence
that the existing road has service, not a promise of spare capacity. The
core connects via normal game frontage, not through direct cable ports.
A successful run has a nonzero native road reference. No code was copied
from ApartmentPlan; the game performs the road connection and supply.
