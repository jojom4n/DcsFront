# AGENTS.md

Guidance for AI assistants (and humans) working in this repository.

## What this project is

**Warclock** — a standalone dynamic-campaign generator for DCS World. It runs a
persistent war in the background, builds a DCS mission for the flight you pick from
the ATO, and folds the results back into the campaign. GPL-3.0, Windows-only.

- `src/DcsCampaign/` — the C# application (single project, `net8.0-windows`, WinForms).
- `web/` — the browser UI served by the app (`app.js`, MapLibre assets, geojson data).
- `mod/` — the DCS mission-side Lua (`DcsCampaign.lua`) injected into generated missions.
- `installer/` — Inno Setup script, `build.cmd`, the full user manual (`README.txt`).
- `tests/` — Lua scripts run inside DCS (`campaigntest.lua`, `hooktest.lua`), not a .NET test project.
- `docs/` — design notes and generated map assets.

Core source files, by size of responsibility: `Program.cs` (startup, CLI, the whole
self-test), `Air.cs` (loadouts, threat grid, route planning), `Sim.cs`/`Scenario.cs`
(campaign state, SAM catalogue), `Miz.cs` (.miz writer), `Theater.cs` (terrain,
loadout/pylon data tables), `Web.cs` (HTTP server + API), `Model.cs`, `Tasking.cs`.

## Build and verify

```
dotnet build -c Release src/DcsCampaign/DcsCampaign.csproj     # must end: Errori: 0
DCSCAMP_DEV=1 src/DcsCampaign/bin/Release/net8.0-windows/DcsCampaign.exe --test
```

`DCSCAMP_DEV=1` is required for headless runs: it switches to a private data folder
and stops the browser from opening. The self-test prints `OK …` / `FEHLER …` lines;
the exit code is the number of `FEHLER`. Baseline on this branch: **74 OK / 0 FEHLER**
(`upstream/main` alone: 72).

Feature suites inside the same entry point (append the keyword to `--test`):
`war plan ew mix heli navy auto syria traeger bda gulf logistik`. Run them when you
touch the subsystem they cover, e.g. `… --test heli` after any route/altitude change.

Installer: `installer\build.cmd` (needs .NET 8 SDK + Inno Setup 6). Only needed for
release work.

### Known pre-existing failures — do not "fix" them by accident

- One compiler warning is expected and pre-existing: `CS8073` in `Auto.cs:314`.
- The `--test` run ends with an **unhandled** `InvalidOperationException:
  "Sequence contains no matching element"` inside `MizTest`
  (`ab.WhStart.First(kv => kv.Value.Keys.Any(k => k.Contains('@')))`). It happens on
  `upstream/main` too, after the checks have printed. Count the `OK`/`FEHLER` lines;
  do not treat the crash as your regression, and do not mask it.

## Language and style

- **Comments, log lines, console output, UI strings: German.** This is the repo's own
  convention and the maintainer's language (`Hubschrauber-CAS`, `Nachschubnetz`,
  `Kriegstag`). Write new comments in German, in the register already used in the file
  you edit (military vocabulary: Ziel, Anflug, Wegpunkt, Bedrohung, Flugabwehr,
  Höhe über Grund, Grat, Verdeckung, Kartusche).
- **Identifiers and code stay English** (`Range`, `MinAlt`, `ThreatGrid`, `Leth`, `A2aCount`).
- **Commit messages and PR text: English**, one sentence stating what changed and why
  (`Route planning around SAM engagement bands, per theatre and above ground`).
- No CJK characters anywhere in source or data.

## Branch rules (this fork)

The upstream project is `Iceman1991/Warclock` (`git remote add upstream …` if absent);
this fork is the base of an independently developed version.

| branch | role | rule |
|---|---|---|
| `main` | mirror of `upstream/main` | **never** commit here; only `git merge --ff-only upstream/main` |
| `develop` | integration branch for our version | everything lands here |
| `fix-*` | one self-contained fix, base `upstream/main`, submitted as an upstream PR | never merge `develop` into these; keep one squashed commit |
| `feat-*` | one feature, base `upstream/main` | merged into `develop` with a merge commit (provenance preserved) |

Merge direction is one-way: `upstream/main → main → develop`. A `fix-*` that upstream
accepts arrives in `develop` through `upstream/main`, never the other way. While a PR
is open, pushing more commits to its branch updates the PR automatically; rebasing or
merging `develop` into it does not — it pollutes the diff.

## Working notes

- Data tables are **embedded resources** (`weapons.txt`, `pylons.txt` in
  `src/DcsCampaign/`, referenced by `DcsCampaign.csproj`). Add data there, not in code.
- Local datamine caches (`dcs_db.json`, `dcs_missiles.json`, `dcs_templates.json`) are
  gitignored, machine-specific, and must never be committed.
- The threat/route model in `Air.cs` (`ThreatGrid`, `Reach`, `BuildRoute`) is the part
  with the most subtle invariants: engagement bands are AGL over the site's own ground,
  radar horizon is computed over the crest strictly between site and point, and the A*
  grid is built per leg with a margin — never reintroduce a fixed global grid box.
- Performance is guarded by a self-test check: `Tempo … s Rechenzeit pro Kriegstag`
  must stay under 10 s (currently ~2.8 s).
- Behaviour changes worth disclosing in a PR: they surface as differences in the suite
  counts (e.g. a Mi-8P CAS flight no longer planned once SAM engagement bands are real).
