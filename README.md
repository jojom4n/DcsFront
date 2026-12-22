<p align="center"><img src="web/icon.svg" width="112" alt="DcsFront"></p>

<h1 align="center">DcsFront</h1>
<p align="center"><b>A real-time dynamic campaign for DCS World – in the spirit of Falcon BMS.</b><br>
The war keeps running whether you fly or not. You pick a flight from the ATO, DcsFront builds the mission, DCS flies it, the results flow back.</p>

<p align="center"><img src="docs/screenshot.png" alt="DcsFront: the Caucasus situation map with the despatch ticker and the readiness bar" width="900"></p>

<p align="center"><i>DcsFront is a fork of <a href="https://github.com/Iceman1991/Warclock">Warclock</a> by Iceman1991, developed independently under a new name.
The campaign engine, the mission generator and the whole design are theirs; what we added on top is listed in <a href="CHANGELOG.md">CHANGELOG.md</a>.</i></p>

## What it does

- **A living war.** A campaign clock (1× … 1024×) drives both sides: air tasking orders, ground offensives along several axes, convoys, trains, freighters, depots and a war economy that can be bombed out.
- **Both sides plan.** CAP, sweep, escort, SEAD/DEAD, jammers, OCA, strike, CAS, BAI, interdiction, anti-ship, recon, CSAR, transport, AWACS and tankers, plus Iranian missile and drone salvos. Packages are assembled automatically, or you build your own.
- **Fly any flight with a cockpit.** The Frag order console groups the ATO into COMAO packages; the Plan card is route-first with NM/ft/kt and per-waypoint fuel, then weapons, cartridge and start – like BMS. Join flights that are already airborne with an air start.
- **Missions generated for you.** DcsFront writes the `.miz` to `Saved Games\DCS\Missions\Campaign`, tracks the sortie through `dcs.log` and feeds kills, losses and damage back into the campaign.
- **Fog of war.** Radars, recon and intel decide what you see. Pre-war intel, decoys and stale contacts included.
- **Your order of battle.** Choose which aircraft each nation flies when you start a campaign, including F-14A / F-14B / F-14B(U), carriers (Supercarrier or Stennis) and the start time of the war.
- **Multiplayer.** Other players plan their own flights in their browser over the network; the optional server hook locks slots and loads the next mission by itself.
- **Theaters.** Caucasus (Russia attacks Georgia, NATO supports from the air; also *Counterstrike* and *Liberation*), Persian Gulf (amphibious landing in the Northern Emirates, Iran outside Dubai, Tanker War) and Syria (*Golan Counterstrike*, *Two-Front War*). Any other installed DCS map – Marianas, Nevada, Afghanistan, the Channel – gets a start position generated from its own airfields, towns and beacons.
- **Campaigns you write yourself.** A modder's `campaigns/*.json` (order of battle, fronts, objectives, start) starts a war like a built-in scenario; `DcsFront.exe --data` checks every file and names every rule it breaks.
- **No external dependencies.** No ATC add-on, no tile service: the situation map runs on MapLibre with the game's own basemap – real borders, country names and relief, correct on every installed theatre.
- **Saves you control.** The program always starts on the main menu; saves are deletable from it, and deleting the running campaign really wipes it.

## Under the hood

- **Routes fly around real air defence.** Routing runs A* per leg around each SAM site's engagement band, above ground, with the radar horizon computed over the crest strictly between site and waypoint – per theatre, not one fixed global box.
- **Loadouts the way the editor fills them.** The standard DCS pylon table is bundled and the weapon names completed, so every station gets a real store.
- **Native DTC cartridges** for F-16C, F-14B(U) and AH-64D; the FA-18C cartridge is built from scratch.
- **The `.miz` matches what the mission editor writes on save** (`theatre`, `options`, structure), which multiplayer and some modules depend on.
- **Every mission rated 1–4 stars by real SAM coverage**, no fog of war – difficulty you can trust.
- **Self-tested.** The same exe runs the whole suite headless – 311 checks across war, plan, ew, mix, heli, navy, auto, syria, carrier, bda, gulf, supply, data and mp – and its exit code is the error count.

## Screenshots

<table>
<tr>
<td><img src="docs/screenshots/planning.png" alt="Frag order console: Plan v2 route-first card with NM/ft/kt waypoints and per-waypoint fuel, SAM engagement rings on the map" width="640"><br><i>Frag order and Plan v2: route first, NM/ft/kt per waypoint, fuel per leg – then weapons, cartridge, start.</i></td>
<td><img src="docs/screenshots/ato.png" alt="ATO timeline with hourly axis, package rows and mission-type filters" width="640"><br><i>The ATO on an hourly axis: every package of the war day, filtered by mission type, rated by real SAM coverage.</i></td>
</tr>
<tr>
<td><img src="docs/screenshots/debrief.png" alt="Debrief tab: scrubbable mission timeline, war effect line and sortie cards" width="640"><br><i>Debrief with a scrubbable mission timeline: replay the sortie on the map, then read what it did to the war.</i></td>
<td><img src="docs/screenshots/wizard.png" alt="New campaign wizard: theatre and scenario picker" width="640"><br><i>New campaign: eight scenarios over three theaters, or any JSON you write yourself.</i></td>
</tr>
</table>

## Requirements

- Windows 10/11 (64-bit)
- DCS World with the Caucasus and/or Persian Gulf map
- A browser (the interface opens at `http://localhost:8642/`)

No admin rights needed. DcsFront does not modify your DCS installation; the optional live hook goes into `Saved Games\DCS\Scripts\Hooks`.

## Install

1. Download `DcsFront-Setup.exe` from the latest release.
2. Run it. Windows SmartScreen may warn because the installer is not code-signed: *More info → Run anyway*. Compare the SHA256 from the release notes if you want to be sure:
   ```powershell
   Get-FileHash .\DcsFront-Setup.exe -Algorithm SHA256
   ```
3. Start *DcsFront* from the start menu. A small minimized window keeps the campaign running; closing it pauses the war (progress is saved every minute).

**Recommended:** download the [Splash Damage script](https://www.digitalcombatsimulator.com/en/files/3344761/) by Stevey666 (not included) and put `Splash_Damage_*.lua` into `%LOCALAPPDATA%\DcsFront\scripts`. DcsFront then builds it into every mission for realistic blast radius and cook-offs.

Saves live in `%LOCALAPPDATA%\DcsFront\saves` and survive uninstall and updates.

## Quick start

1. Main menu (☰) → **New campaign**: theater, side, fog of war, aircraft per nation, carrier, start time.
2. Let the clock run (space bar). Watch the ATO fill up.
3. Open **Frag order** (key 3), pick a flight or a package and walk through Plan → Weapons → Cartridge → Start.
4. Start DCS, load the mission from `Missions\Campaign`, fly, land, quit – the debriefing appears in DcsFront.

The full manual is in [installer/README.txt](installer/README.txt) (also installed next to the program).

## Building from source

Needs the .NET 8 SDK and Inno Setup 6.

```bat
installer\build.cmd
```

This publishes a self-contained single-file exe, runs the headless self-test (`DcsFront.exe --test`) and writes `dist\DcsFront-Setup.exe`.

## Branches

`develop` is where our work lands and the base of every new branch. A `fix-*` branch carries one self-contained fix as a single squashed commit, a `feat-*` branch one feature and is merged back with a merge commit. `main` is the old mirror of upstream, kept as history only; the four `fix-*` branches already open as pull requests against upstream keep their upstream base.

## License

GPL 3.0 – see [LICENSE](LICENSE). Third-party notices: [LICENSE-THIRD-PARTY.md](LICENSE-THIRD-PARTY.md).

DcsFront is an unofficial fan project and not affiliated with Eagle Dynamics. DCS World is a trademark of Eagle Dynamics SA. Warclock and its code are the work of Iceman1991 and remain GPL 3.0.