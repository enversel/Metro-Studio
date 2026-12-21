# Entrance asset selector

The dropdown appears only during **Place exits**. Choose an asset before each
click: it is recorded on that exit, not applied retroactively to earlier exits.
The two custom assets align their street-facing end to the existing pedestrian
ramp mouth and use measured mesh bounds. The built-in **Default · Stairs** uses
the original stock subway stairs and preview footprint with no additional asset
mod. Its separate single-exit and shared-shaft prefabs preserve native
pedestrian markers and the ramp, but remove decorative objects including
benches and lights. All existing prefab identities are unchanged.
Phase 3 and 4 keep the existing validation and 3D links but no longer list
individual exit-to-platform connections in the panel.

## Type 2 import contract (asset editor)

- Import the BuildingPrefab with the exact internal name `MetroExitType2_3m`.
  Keep the width around 3 m on local X and the long axis along local Z.
- Preserve Rev D’s pivot: the street end is 4.455 m from the origin,
  and the far end is 4.085 m away. The selector recognizes both FBX Z
  conventions from those extents. Author one near-ground convex Clip Surface
  inside the asset bounds to preserve the terrain opening without guessing its shape.
- Both the shared-shaft and the single-exit station root reuse vanilla
  pedestrian/access definitions. The donor contributes render slots and
  the clip only, not any placeable-building services or pavement decorations.
- Keep Type 2 enabled in the same playset as any save made with Type 2.
  The option is disabled when the donor is not loaded/compatible.
- Arbitrary third-party assets are not offered automatically. Their stairs
  and entrance direction require an explicit compatible import convention.

## Live acceptance checklist

Use a copy of a test save and enable Anarchy and both entrance asset mods.

1. Place one underground platform at -20 m. Verify the dropdown only
   appears in phase 2. Pick Type 2 and place a single entrance. Confirm
   footprint, front arrow, and installed model line up. Verify boarding
   through the entrance and inspect the terrain opening.
2. Build a separate station with two levels and mixed Type 1/Type 2 exits
   placed at different rotations. Confirm a click in the dropdown does not
   place a world object, switching choices does not change an already
   placed exit, and Q/E and Shift+wheel still work.
3. Verify citizens can use both models to access platforms. Save and
   reload with both mods enabled and recheck the meshes and terrain openings.
4. On a separate empty test save, disable only the Type 2 donor. Confirm
   Type 2 is unavailable and Type 1 and Default · Stairs can still be built.
5. Build one -20 m station with only Default · Stairs, then a two-level
   station using all three options. Check the stock stairs, no benches or
   lamps, usable access, and persistence on reload. Confirm the connection
   list is absent in phases 3 and 4 while the 3D preview remains visible.
