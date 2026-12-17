# Metro Studio

**Subway Station Builder** — a Cities: Skylines II code mod for building
Korean-style subway stations: up to 12 numbered exits and multi-level
interchange stations where lines cross at different depths
(-20/-30/-40/-50 m). Metro Studio builds underground stations only.

Place platforms and exits yourself, then check the 3D preview before building.
An independent shaft connects the platforms underground, so passengers can
transfer without coming back to the surface.

## Placement guide

- **Exits:** Where possible, place the top of the stairs within **9 m
  horizontally** of the nearest usable sidewalk or pedestrian path, on the
  same side of the road. This is a provisional placement recommendation, not a
  restriction or a guarantee. Keep the approach clear of buildings and traffic
  lanes, and avoid a steep change in height.
- **Utilities:** On a new independent shaft, connect the low-voltage cable
  and combined water/sewage pipe to their separate sockets. Start with a
  straight pipe at **−10 m** and Existing Geometry snapping enabled. In-game
  tests also supplied the station after replacing the pipe with a run laid at
  **−30 m**. Check that the station shows actual water consumption and sewage
  treatment. A snap preview alone does not prove the connection.
- **Optional entrance model:** The default exit uses game assets. To use the
  [4 m Type 1 custom entrance](docs/TYPE1_VISUAL.md), import the asset locally
  first. The custom asset is not bundled with this repository.

### 출입구 배치 안내

가능하면 **계단 입구 끝을 같은 쪽 인도나 보행로에서 수평 9m 이내**에
놓아 주세요. 9m는 테스트를 바탕으로 한 임시 권장 거리이며, 건설을
막는 제한이나 시민 통행을 보장하는 거리는 아닙니다. 중간에 건물이나
차도가 가로막지 않는지도 확인해 주세요.

## Status and dependencies

Use **Anarchy** for overlapping placement where the base game would reject
station parts. The previously verified independent-shaft layout supports
street access and underground transfers. The current utility test verified
full power, fresh water, and sewage service on a core with no road connection.
Simultaneous use of all four exits in the latest layout and rendering with the
optional Type 1 asset still need to be checked in-game.

See [the field validation notes](docs/FIELD-VALIDATION-0fdfb75.md) for the
tested cases and [the design notes](docs/DESIGN.md) for the original plan.

## License

GPL-3.0. See [LICENSE](LICENSE).

## Building (local test)

Prerequisite: install the official modding toolchain once, in game:
**Options → Modding**. It sets the `CSII_*` user environment variables
(`CSII_TOOLPATH`, `CSII_MANAGEDPATH`, `CSII_LOCALMODSPATH`, ...) that
`MetroStudio.csproj` reads, and provides `Mod.props` / `Mod.targets`.

```powershell
git clone https://github.com/enversel/Metro-Studio.git
cd Metro-Studio
dotnet build
cd UI
npm install
npm run build
```

The build deploys automatically into the game's local Mods folder
(`%CSII_LOCALMODSPATH%\MetroStudio`, i.e.
`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\MetroStudio`).
Start the game and the mod loads — no Paradox Mods upload needed for
testing. The UI build (`npm run build` in `UI/`) bundles the overlay into the
same Mods folder; it needs `CSII_USERDATAPATH`, so run it from a
terminal opened after the toolchain install. Check the log for
`Metro Studio loaded.`

After pulling new commits, always rebuild in this exact order
(run `npm install` again only when `UI/package.json` changed):

```powershell
git pull --ff-only origin main
dotnet build -t:Rebuild
cd UI
npm run build
cd ..
```

**Build order matters:** `dotnet build` redeploys the C# side into
the Mods folder and can remove the previously built UI bundle
(`MetroStudio.mjs` / `MetroStudio.css`) from that folder, which
makes the toolbar button disappear even though the mod itself
loads. Always run `npm run build` in `UI/` **after**
`dotnet build`, never before it.
Close the game before rebuilding, or the DLL in the Mods folder is
locked and the deploy copy fails.
