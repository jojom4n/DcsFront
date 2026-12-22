# AGENTS.md

Guidance for AI assistants (and humans) working in this repository.

## What this project is

**DcsFront** — a standalone dynamic-campaign generator for DCS World. It runs a
persistent war in the background, builds a DCS mission for the flight you pick from
the ATO, and folds the results back into the campaign. GPL-3.0, Windows-only.

- `src/DcsFront/` — the C# application (single project, `net8.0-windows`, WinForms).
- `web/` — the browser UI served by the app (ES modules under `web/js/`, MapLibre assets, geojson data).
- `mod/` — the DCS mission-side Lua: `mod/lua/NN-*.lua` fragments, concatenated in filename order into `DcsFront.lua` by `data/Lua.cs`, plus the standalone `DcsFrontHook.lua`.
- `installer/` — Inno Setup script, `build.cmd`, the full user manual (`README.txt`).
- `tests/` — Lua scripts run inside DCS (`campaigntest.lua`, `hooktest.lua`), not a .NET test project.
- `docs/` — design notes and generated map assets.

Layout, one owner per subsystem; each layer only talks downward, and
`Campaign/` holds no reference to `Air/` (checked by grep, see Working notes):

- `Air/` — the air engine: `Airframe`/`Loadout` (airframe data, stores), `ThreatModel`/`ThreatGrid`/`Routing` (threat bands, reach, A* route), `Stations`/`Targeting`/`MissionPlan`/`Offers`/`Packages` (what to fly, where, with whom), `AirCombat`/`FlightOps`/`Sar` (resolutions, launch/land/re-arm, CSAR).
- `Campaign/` — the ground and sea war: `FrontGeo` (roads, front and security line), `GroundWar` (movement, capture, combat), `NavyOps`, `CampaignOps` (operations, staging, reserves, ROE), `Logistics` (depots, truck and rail columns, production), `RocketWar`, `Intel` (the hourly round, weather, reconnaissance, sitrep and headlines).
- `Mission/` — the .miz writer: `Mission`/`MissionEnv`/`MissionGround`/`MissionAir`/`MissionTasks`/`MissionBrief`/`MissionComms`, and the cockpit DTC pages behind the writer table in `MissionDtc.cs`.
- `Web/` — `WebServer` (HttpListener + LAN relay), `WebState`, `WebClock`, `Api`, and `CampaignView`: the read model the browser sees, the only `Web/` file allowed to read engine internals.
- `Terrain/` — reading the DCS install (terrain, airfields, height, relief); `orbat/` — order of battle, name pools and the SAM catalogue; `data/Lua.cs` — the Lua assembly.
- `test/` — `Program.cs` (entry point) plus one `SelfTest.<Suite>.cs` per feature suite, dispatched by the keyword table in `test/SelfTest.cs`.
- `War.cs` — the clock: the only file that knows the order of the simulation steps.
- Root files: `Model.cs` (world records and the save format), `Bridge.cs` (DCS-side feedback), `Scenario`-adjacent `Auto.cs`/`Gulf.cs`/`Syria.cs`, `Tiles.cs`, `Geo.cs`, `Tasking.cs`, `Career.cs`.

## Build and verify

```
dotnet build -c Release src/DcsFront/DcsFront.csproj     # must end with 0 errors
DCSFRONT_DEV='C:\Users\<you>\AppData\Local\Temp\dcsfront-dev' src/DcsFront/bin/Release/net8.0-windows/DcsFront.exe --test
```

`DCSFRONT_DEV` is required for headless runs and its value **is the data directory**, so
it must be an **absolute path** (`Program.Dir` returns it verbatim; a bare `DCSFRONT_DEV=1`
writes saves into a junk `.\1\` folder next to the current directory). It also stops the
browser from opening. The self-test prints `OK …` / `ERROR …` lines; the exit code is
the number of `ERROR` lines. Baseline on `develop`: **248 OK / 0 ERRORS**, and the build
must be warning-free.
Always prepare a clean Release build when a work task is finished, even for UI-only changes, for the maintainer to launch; never open your own server or ask the maintainer to try it.
When work is split across multiple branches, a clean Release build must include all changes made in every branch of that work, not only the currently checked-out branch. Do not report the combined work as verified until that complete clean build passes.

Feature suites inside the same entry point (append the keyword to `--test`):
`war plan ew mix heli navy auto syria carrier bda gulf supply`. Run them when you
touch the subsystem they cover, e.g. `… --test heli` after any route/altitude change.

Campaign files (a modder's `campaigns\*.json`) are checked without starting a war by
`…DcsFront.exe --data [folder]` — one line per file, each reason it will not start, exit code
= the number of bad files. The same rules are pinned by the rejection fixtures in
`test/SelfTest.Data/` (suite `data`): one file per rule, the message must name the rule.

Installer: `installer\build.cmd` (needs .NET 8 SDK + Inno Setup 6). Only needed for
release work.

### Self-test notes

- The warehouse reconciliation in `MizTest` needs the hook's weapon list
  (`Weapons-wsType.txt` in the data folder, written by the DCS hook at DCS start). On a
  machine without DCS the self-test writes its own list there for the duration of the
  check and restores the folder afterwards; without it `Warehouses` leaves the base stock
  unlimited and the reconciliation has nothing to reconcile. That case now prints an
  `ERROR` line instead of throwing `InvalidOperationException` out of `WhStart.First`.

## Saves and compatibility

The app is under development, not published and not in anyone's production: **backward
compatibility with old saves is not a goal.** Change `Model.Version`, the save shape in
`Model.cs` and the browser keys in `web/js` freely — no `Upgrade()` migration, no version
branch, no "if the old field exists" shim for a format we invented last week. An old save
that no longer loads is a saved file the developer deletes, not a bug to work around.

The corollary: **leave no stale code or data behind.** When a field, key, start type,
column or option disappears, delete it on every side in the same branch — the record, the
API, the reader, the browser store — and drop any leftover boot-time cleanup once the
thing it cleaned up is gone. Dead compatibility branches and orphaned flags are defects,
not safety nets: the code stays polished.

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
  `test/SelfTest.*.cs` read these literally - rename them on both sides together.
- **Commit messages and PR text: English**, one sentence stating what changed and why
  (`Route planning around SAM engagement bands, per theatre and above ground`).
- No CJK characters anywhere in source or data.

## Branch rules (this fork)

The fork develops independently of `Iceman1991/Warclock`: since 2026-12-07 every new
branch is cut from `develop`, upstream is no longer the base of our work.

**Never work directly on `develop`.** Every feature or fix starts as a new branch cut
from `develop` (`fix-*`, `feat-*`) before the first edit; commit there as you go.
Squashing a branch into one commit is done **only on request** - the maintainer decides.
**Maintainer authorization - absolute:** never merge into `develop`, never push to it and
never commit on it without the maintainer's explicit authorization **for that operation, in
that session**. A standing instruction from an earlier session ("commit, merge and push when
you are done") never carries over, and neither does a memory recall of it: ask again, every
time, even when the work looks finished and every check is green. Finishing a feature branch
ends at the branch: the merge into `develop` is the maintainer's operation, not the assistant's.

**Inside a branch: one commit per substantial feature.** A branch that delivers three
things makes three commits (package codes, the ATO grouped by package, the map zoom
floor), each committed when that piece is done and its check is green - never one commit
with several features mixed in, and never a branch finished and then committed whole.

| branch | role | rule |
|---|---|---|
| `develop` | integration branch, everything lands here | the base of every new branch; keep it building and green |
| `fix-*` | one self-contained fix, base `develop` | commit as you go; squash only when asked |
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
- The threat/route model in `Air/ThreatGrid.cs` and `Air/Routing.cs` (`ThreatGrid`,
  `Reach`, `BuildRoute`) is the part with the most subtle invariants: engagement bands
  are AGL over the site's own ground, radar horizon is computed over the crest strictly
  between site and point, and the A* grid is built per leg with a margin — never
  reintroduce a fixed global grid box.
- Layering is enforced by grep, not by convention: `git grep -n "Air\." src/DcsFront/Campaign`
  must stay empty, and `git grep -nE "Air\.|Sim\.|ThreatModel\." src/DcsFront/Web` may only
  match `CampaignView.cs`.
- Performance is guarded by a self-test check: `speed … s of compute per war day`
  must stay under 10 s (currently ~2.3 s).
- Behaviour changes worth disclosing in a PR: they surface as differences in the suite
  counts (e.g. a Mi-8P CAS flight no longer planned once SAM engagement bands are real).

## Assistant working rules

- **No subagents.** Never delegate work to `task`, `scout`, `sonic` or any other child
  agent — not for exploration, not for web research, not for edits. Read, grep and run
  everything in this session. Read-only "scout" investigation counts as delegation.
- Doctrine and competitor research (Falcon BMS data, DCS files, publications) is done
  in this session with `read`, `grep`, `bash` and `web_search`; the findings go into the
  answer and the code, never into a child session.

## Assistant skills

- A maintained map of the codebase (which file owns which subsystem, the simulation
  invariants, the reading order) lives in the managed skill `dcsfront-codebase-tour`.
  **Load it (`skill://dcsfront-codebase-tour`) as the first action of every task in this
  repository** - before the first read, search or edit, whatever the task is. Then update
  it with `manage_skill` whenever a refactor makes a line of it wrong.
