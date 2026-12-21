# Paradox Mods publication checklist (0.1.1)

[Metro Studio] (172726) and the [Korean Type 1 entrance](https://mods.paradoxplaza.com/mods/172729/Windows) (172729) are separate listings. The code mod lists Anarchy (74604), Asset Icon Library (79634), and the entrance pack (172729) as required dependencies. The entrance pack must not depend on the code mod. [Korean Exit 2](https://mods.paradoxplaza.com/mods/173265/Windows) is optional, not a required dependency.

## Apply a dependency-only change

1. On the Paradox Mods listing for mod 172726, edit its required dependencies and add 172729. Keep the existing two dependencies. This preserves separately edited listing copy and does not require a new build.
2. Reload the listing and verify that all three dependencies are present. Keep `<ModId Value="172726" />` and the dependency IDs in `Properties/PublishConfiguration.xml` in sync with the listing.

## Validate before opening the release

1. Keep the original saved asset as a backup. In a test playset with only the downloaded version of the asset active, confirm the 2 m Type 1 model appears and the stairs are visible on terrain. In a separate test, verify the game visuals fallback with the Type 1 prefab absent.
2. Test a new multi-platform station, entrances, and underground transfers in a copy of a save. Confirm the required asset is available to users before making the code mod public.
3. Asset maintainers must preserve the exact internal prefab name `MetroExitType1_4m` and its bound Clip Surface.

## Publish a new code version

1. On Windows, install the official modding toolchain in Options → Modding.
2. From the repository root run `npm.cmd --prefix UI ci`, then `dotnet build -c Release -t:Rebuild`. Stop on the first failure.
3. For new packages on the existing listing use `dotnet publish -c Release -p:PublishProfile=PublishNewVersion`, to upload the code update to the existing listing (ModId 172726). Do not use `PublishNewMod`.

4. Verify the existing website listing shows version 0.1.1 and the new changelog. Check the website description and required dependencies, and add the optional Exit 2 link to the description if it is not shown.

[Metro Studio]: https://mods.paradoxplaza.com/mods/172726/Windows

[Official code-mod publication overview](https://www.paradoxinteractive.com/games/cities-skylines-ii/modding/dev-diary-3-code-modding)
