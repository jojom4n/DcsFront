# AGENTS.md

Guidance for AI assistants (and humans) working in this repository.

## What this project is

**DcsFront** — a standalone dynamic-campaign generator for DCS World. It runs a
persistent war in the background, builds a DCS mission for the flight you pick from
the ATO, and folds the results back into the campaign. GPL-3.0, Windows-only.

- `src/DcsFront/` — the C# application (single project, `net8.0-windows`, WinForms).
- `web/` — the browser UI served by the app (`app.js`, MapLibre assets, geojson data).
- `mod/` — the DCS mission-side Lua (`DcsFront.lua`) injected into generated missions.
- `installer/` — Inno Setup script, `build.cmd`, the full user manual (`README.txt`).
- `tests/` — Lua scripts run inside DCS (`campaigntest.lua`, `hooktest.lua`), not a .NET test project.
- `docs/` — design notes and generated map assets.

Core source files, by size of responsibility: `Program.cs` (startup, CLI, the whole
self-test), `Air.cs` (loadouts, threat grid, route planning), `Sim.cs`/`Scenario.cs`
(campaign state, SAM catalogue), `Miz.cs` (.miz writer), `Theater.cs` (terrain,
loadout/pylon data tables), `Web.cs` (HTTP server + API), `Model.cs`, `Tasking.cs`.

## Build and verify

```
dotnet build -c Release src/DcsFront/DcsFront.csproj     # must end with 0 errors
DCSFRONT_DEV='C:\Users\<you>\AppData\Local\Temp\dcsfront-dev' src/DcsFront/bin/Release/net8.0-windows/DcsFront.exe --test
```

`DCSFRONT_DEV` is required for headless runs and its value **is the data directory**, so
it must be an **absolute path** (`Program.Dir` returns it verbatim; a bare `DCSFRONT_DEV=1`
writes saves into a junk `.\1\` folder next to the current directory). It also stops the
browser from opening. The self-test prints `OK …` / `ERROR …` lines; the exit code is
the number of `ERROR` lines. Baseline on `develop`: **250 OK / 2 ERRORS**.

Feature suites inside the same entry point (append the keyword to `--test`):
`war plan ew mix heli navy auto syria carrier bda gulf supply`. Run them when you
touch the subsystem they cover, e.g. `… --test heli` after any route/altitude change.

Installer: `installer\build.cmd` (needs .NET 8 SDK + Inno Setup 6). Only needed for
release work.

### Known pre-existing failures — do not "fix" them by accident

- One compiler warning is expected and pre-existing: `CS8073` in `Auto.cs:314`.
- Both `ERROR` lines of the plain `--test` run are the same pre-existing Persian Gulf
  failure: `sea route over land: Port Bandar Abbas` in the Tanker War (the Gulf supply
  route crosses land). It is a route-planning bug in the Gulf theatre, not noise: fix it
  in the supply/route code, do not silence the check.
- The warehouse reconciliation in `MizTest` needs the hook's weapon list
  (`Weapons-wsType.txt` in the data folder, written by the DCS hook at DCS start). On a
  machine without DCS the self-test writes its own list there for the duration of the
  check and restores the folder afterwards; without it `Warehouses` leaves the base stock
  unlimited and the reconciliation has nothing to reconcile. That case now prints an
  `ERROR` line instead of throwing `InvalidOperationException` out of `WhStart.First`.

## Language and style

- **Comments, log lines, console output, UI strings: English.** The project was
  translated from German on 2026-12-07 and English is now the single language of the
  codebase (`Helicopter CAS`, `Supply network`, `War day`). Write new comments in
  English, in the register already used in the file you edit (military vocabulary:
  target, approach, waypoint, threat, air defence, height above ground, ridge,
  concealment, cartridge).
- **Tokens that cross a language boundary are English too**: kneeboard sheet names
  (`Campaign-0-Situation.png`), the DTC file (`DTC/Campaign.dtc`), the mission folder
  (`Saved Games\DCS\Missions\Campaign`), start types (`cold`, `hot`, `runway`,
  `air start`), status words and event kinds. The Lua in `mod/` and the checks in
  `Program.cs` read these literally - rename them on both sides together.
- **Commit messages and PR text: English**, one sentence stating what changed and why
  (`Route planning around SAM engagement bands, per theatre and above ground`).
- No CJK characters anywhere in source or data.

## Branch rules (this fork)

The fork develops independently of `Iceman1991/Warclock`: since 2026-12-07 every new
branch is cut from `develop`, upstream is no longer the base of our work.

| branch | role | rule |
|---|---|---|
| `develop` | integration branch, everything lands here | the base of every new branch; keep it building and green |
| `fix-*` | one self-contained fix, base `develop` | keep one squashed commit |
| `feat-*` | one feature, base `develop` | merged into `develop` with a merge commit (provenance preserved) |

**Exception:** the `fix-*` branches already pushed upstream (`fix-f10`, `fix-loadout`,
`fix-mp`, `fix-routes`) are **open pull requests against `Iceman1991/Warclock`**. Leave
them based on `upstream/main` and untouched: do not rebase them onto `develop`, do not
merge `develop` into them — that pollutes the PR diff. Their content already sits in
`develop` through the merge commits.

`main` is the old mirror of `upstream/main` (0.9.0), kept as history only: nothing is
branched from it and nothing is merged back from upstream as a rule. Take an upstream
fix by cherry-picking it onto `develop` if we want it. Rebase a branch onto `develop`
freely — `git rebase develop` — force-pushing its own branch is fine, `develop` itself
is never rebased.

## Working notes

- Data tables are **embedded resources** (`weapons.txt`, `pylons.txt` in
  `src/DcsFront/`, referenced by `DcsFront.csproj`). Add data there, not in code.
- Local datamine caches (`dcs_db.json`, `dcs_missiles.json`, `dcs_templates.json`) are
  gitignored, machine-specific, and must never be committed.
- The threat/route model in `Air.cs` (`ThreatGrid`, `Reach`, `BuildRoute`) is the part
  with the most subtle invariants: engagement bands are AGL over the site's own ground,
  radar horizon is computed over the crest strictly between site and point, and the A*
  grid is built per leg with a margin — never reintroduce a fixed global grid box.
- Performance is guarded by a self-test check: `speed … s of compute per war day`
  must stay under 10 s (currently ~2.3 s).
- Behaviour changes worth disclosing in a PR: they surface as differences in the suite
  counts (e.g. a Mi-8P CAS flight no longer planned once SAM engagement bands are real).
