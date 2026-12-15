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

Design finalized, implementation not started yet.
See [docs/DESIGN.md](docs/DESIGN.md) for the requirements and plan, and
[docs/REFERENCE_ANALYSIS.md](docs/REFERENCE_ANALYSIS.md) for the structural
analysis of Parking Lot Tool and Placemaker that informed it.

## Dependencies (planned)

- **Anarchy** (hard dependency) — overlapping station parts and exits must
  pass the game's placement checks.

## License

GPL-3.0. See [LICENSE](LICENSE).
