# 2 m Type 1 entrance

The [Type 1 asset pack](https://mods.paradoxplaza.com/mods/172729/Windows) is distributed separately as a required Paradox Mods dependency. The code mod uses base-game visuals as a fallback if the prefab is unavailable. Players do not need to import an FBX.

## For asset maintainers

The code mod does not directly read the FBX. Use the CS2 Asset Importer with the final
original-color Type 1 package, select the Building preset, and save the
BuildingPrefab under the exact internal name `MetroExitType1_4m`.
The name is historical; the validated model is about 2 m wide by 8.7 m long.

Draw one **Clip Surface** inside the stair opening, bind it to the building,
and save the building prefab locally with the clip attached. Re-place it once
in the editor to confirm the clip is carried with it. Restart the game after
enabling the asset. No separate placement in the city is needed.

For new independent-shaft entrances the mod aligns the model with the
placement outline, removes stock decorative props and scales Type 1 sign
emission to 10%. It attaches the authored terrain clip to the entrance without
changing existing streets, pedestrian paths, utility lines or saved entrances.
**A road/path mesh can still hide the stairs.** To keep them visible, place
the opening on terrain next to the path, not over it. If the visual prefab
is missing or incompatible, the mod uses the base-game appearance.

Useful log entries: `[exit visual]`, `[exit clip]` with `ownedClips=1`,
and `[exit emission]`. The 0.1.0 candidate verified readable signs, no
stock benches or lamps, and functioning entrances and transfers at all four exits.
