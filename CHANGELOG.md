# Changelog


## Unreleased

Renamed from Warclock to **DcsFront**. Everything follows the new name: program and installer (`DcsFront.exe`, `DcsFront-Setup.exe`), data folder `%LOCALAPPDATA%\DcsFront`, mission folder `Saved Games\DCS\Missions\Campaign`, saves `dcsfront.json`, the hook `mod\DcsFrontHook.lua`, the log tag `DCSFRONT|` and the environment variable `DCSFRONT_DEV`. It is a separate installation: saves of older releases under a different data folder are not taken over – start a new campaign.

**English throughout.** Comments, console output, the browser UI, the kneeboard and the DCS mission script are now English; the German originals are gone (no back-conversion of old saves). What this renames in saved games and on disk: scenario ids (`caucasus`, `caucasus-counter`, `caucasus-offensive`), kneeboard sheets (`Campaign-0-Situation.png` … `Campaign-5-Target.png`), the F/A-18C cartridge (`DTC/Campaign.dtc`), the mission folder (`Saved Games\DCS\Missions\Campaign`), start types (`cold`, `hot`, `runway`, `air start`) and the self-test suite keywords (`carrier`, `supply`).

Our own work on top of Warclock (all on `develop`):

- Routes plan around real SAM engagement bands, above ground, with radar horizon over the crest between site and waypoint – per theatre
- Loadout stations filled correctly: the standard DCS pylon table is bundled and weapon names completed
- Native DTC cartridges for F-16C, F-14B(U) and AH-64D; the FA-18C cartridge is built from scratch
- `.miz` completed to what the mission editor writes on save (`theatre`, `options`, missing structure)
- Missions rated 1–4 stars by real SAM coverage instead of guesswork
- Situation map rebuilt on MapLibre with the game's own basemap: real borders, country names and relief, correct on every installed DCS theatre
- Syria scenarios: *Golan Counterstrike* and *Two-Front War*; start positions generated from the map data of any other installed DCS map
- Multiplayer fixes; the in-game F10 test-slot command removed
- Save games can be deleted from the main menu; deleting the running campaign really wipes it
- DCS-ATC dropped: no external download, install or launch
- Console no longer spams null references when no campaign is running; the parking-spot note at mission generation is gone
- The program always starts on the main menu: the last save is no longer loaded by itself, and "Continue" brings back the most recent save on disk (an archived one if it is newer)
- Starting a new campaign or loading a save right after program start (no campaign in memory) no longer fails, and the situation map no longer crashes with a MapLibre error while no campaign is running
- "New campaign" opens its assistant again: while no campaign is running the main menu no longer pushes the dialog away every second
- Plan v2: route-first flight card with a package timeline, NM/ft/kt waypoint data, per-waypoint fuel and a sticky structured CHECK.
- ATO axis fits the displayed flights with hourly ticks, horizontal zoom/scroll, compact flight bars and a content-sized, resizable drawer whose height is remembered per tab.
- Flight hover centres and fits the complete route, including takeoff and landing; a fixed ruler ignores left-click until middle-click closes it.
- Flight info cards no longer repeat squadron, times, package and radio already shown in the Plan; unit and object cards are unchanged.
- Despatch ticker pauses on hover, opens Reports on click, and toasts new losses, CSAR and SAM contacts on friendly routes.

## 0.9.0 – 2026-10-09

First public release.

- Real-time dynamic campaign: Caucasus and three Persian Gulf scenarios
- AI air tasking orders for both sides, ground war along several axes, logistics by road, rail and sea, war economy
- Fog of war with radars, recon, pre-war intel and decoys
- Five-step flight planner, mission generator, debriefing from `dcs.log`
- New campaign dialog: theater, side, aircraft per nation (incl. F-14A/B/B(U)), carrier, start time (default 10:00)
- Multiplayer planning in the browser, optional server hook (slot locking, automatic next mission)
- Splash Damage script support (recommended, download separately)
- New name and icon: Warclock
