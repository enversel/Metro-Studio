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
- **Korean entrance model:** The [2 m Type 1 entrance](https://mods.paradoxplaza.com/mods/172729/Windows) is distributed separately as a required Paradox Mods dependency. Its stair opening clears terrain, but does not remove existing paths or sidewalks. Leave the stair opening off their surface. See [placement and fallback behavior](docs/TYPE1_VISUAL.md).

### 출입구 배치 안내

가능하면 **계단 입구 끝을 같은 쪽 인도나 보행로에서 수평 9m 이내**에
놓아 주세요. 9m는 테스트를 바탕으로 한 임시 권장 거리이며, 건설을
막는 제한이나 시민 통행을 보장하는 거리는 아닙니다. 중간에 건물이나
차도가 가로막지 않는지도 확인해 주세요.

## Status and dependencies

Version **0.1.1** uses [Anarchy](https://mods.paradoxplaza.com/mods/74604/Windows)
for placement and lists [Asset Icon Library](https://mods.paradoxplaza.com/mods/79634/Windows)
and the [Korean Type 1 entrance](https://mods.paradoxplaza.com/mods/172729/Windows)
as release dependencies. Enable Anarchy when building. Four entrances and
underground transfers were verified in-game on the release candidate.
Choose Exit 1, Exit 2, or Vanilla Exit for each placement. The [Korean Exit 2 asset](https://mods.paradoxplaza.com/mods/173265/Windows) is optional and must be enabled in the same playset to use Exit 2. See the [selector guide](docs/ENTRANCE_SELECTOR.md).

The terrain opening, reduced sign brightness, and decorative prop cleanup
apply to eligible new entrances with the Type 1 visual.

See [the field validation notes](docs/FIELD-VALIDATION-0fdfb75.md) for the
tested cases and [the design notes](docs/DESIGN.md) for the original plan.

## Languages

The toolbar, builder overlay, validation messages, and mod options follow the
game language: English, German, Spanish, French, Japanese, Korean, Polish,
Brazilian Portuguese, Russian, and Simplified Chinese. Missing translations
fall back to English. This does not translate textures on the Type 1
asset. See [the localization glossary](docs/LOCALIZATION.md).

## License and acknowledgments / 라이선스 및 감사의 말

Metro Studio is licensed under the **GNU General Public License v3.0**. See [LICENSE](LICENSE) for the full text.

개발 중 공개 코드와 설계를 참고할 수 있도록 해주신 아래 프로젝트의 제작자분들께 감사드립니다.

Thanks to the authors of these projects for sharing their code and designs as development references:

- [Placemaker](https://github.com/jackwrichards/placemaker) (GPL-3.0)
- [Parking Lot Tool](https://github.com/KruemelGames/ParkingLotTool) (GPL-3.0)
- [Road Builder](https://github.com/JadHajjar/RoadBuilder-CSII) (MIT)

These projects are credited as references, not listed as Metro Studio runtime dependencies. 위 모드들은 개발 참고 자료이며, Metro Studio의 필수 의존성이 아닙니다.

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

For the release build and Paradox Mods checklist, see [Publishing a new version](docs/PUBLISHING.md).
