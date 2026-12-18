# Paradox Mods publication checklist (0.1.0)

Metro Studio is a code mod. It uses game visuals by default. The optional
2 m Type 1 FBX and textures are not part of the code distribution. To offer
the Korean entrance publicly, publish the already saved BuildingPrefab from
the Asset Editor as a separate optional asset, with its Clip Surface attached
and internal name `MetroExitType1_4m` unchanged. Do not upload the editable FBX
as the installable asset, and do not add it as a mandatory dependency.

1. On Windows, sign in to Paradox Mods in Cities: Skylines II, install the
   official modding toolchain in Options → Modding, and then close the game.
   Check that `GameVersion` in the publish metadata matches the version tested.
2. From the repository root run `npm --prefix UI ci`, then
   `dotnet build -c Release -t:Rebuild`. The Release build bundles the UI
   after SDK deployment. Do not continue if any step fails.
3. With the optional Type 1 asset disabled, use a copy of a save and verify
   that the toolbar and overlay load, the test-only options are absent, and
   that a new multi-platform station can be built with default visuals. With
   Type 1 enabled, verify the preserved appearance and transfers. Close CS2.
4. In Visual Studio, right-click MetroStudio and select Publish →
   PublishNewMod, or run `dotnet publish -c Release -p:PublishProfile=PublishNewMod`
   from the repository root. Check the listing dependencies and first-upload
   visibility on Paradox Mods; use the listing controls to make it public if
   it starts private. Do not run the first-upload profile twice.
5. Record the returned ModId in Properties/PublishConfiguration.xml, verify
   version 0.1.0 and both dependencies on the live listing, and use
   PublishNewVersion for subsequent updates.

[Official code-mod publication overview](https://www.paradoxinteractive.com/games/cities-skylines-ii/modding/dev-diary-3-code-modding)
