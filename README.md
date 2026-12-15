# Metro Studio

**Subway Station Builder** — a Cities: Skylines II code mod for building
Korean-style subway stations: up to 12 numbered exits and multi-level
interchange stations where lines cross at different depths
(-20/-30/-40/-50 m, plus an optional surface platform).

Place platforms and exits yourself; the mod computes transfer corridors
(a vertical shaft at the geometric median of the platform centers),
shows a 3D plan preview with validation, and builds everything as
independent game entities on confirm.

## Status

Design finalized. Skeleton, toolbar button, overlay UI, and options
page implemented; placement logic is next.
See [docs/DESIGN.md](docs/DESIGN.md) for the requirements and plan, and
[docs/REFERENCE_ANALYSIS.md](docs/REFERENCE_ANALYSIS.md) for the structural
analysis of Parking Lot Tool and Placemaker that informed it.

## Dependencies (planned)

- **Anarchy** (hard dependency) — overlapping station parts and exits must
  pass the game's placement checks.
- **Modular Transport Station [Subway Freedom]**
  (Paradox Mods Id 84644, hard dependency) — its
  `FreedomSubwayStraitPlatformLevel20/30/40/50` assets provide the
  underground platforms. Without it the mod falls back to its own
  platform clones.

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
git pull
dotnet build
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
