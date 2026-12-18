# FRAG / ATO: how Falcon BMS builds the tasking order, and the model for DcsFront

Study of the air tasking in Falcon BMS 4.38 (install `D:\Giochi\Falcon BMS 4.38`, manual
`Docs/00 BMS Manuals/BMS-User-Manual.pdf` ch. 9.4, shipped data under `Data/Campaign/`), and the
tasking model this project should move to. BMS statements are quoted from shipped files or from a
manual section; the one claim not visible in the shipped files is marked *[unverified]*.

## 1. The pipeline today

| step | code |
|---|---|
| clock: `FlightOps.Tick` each minute, `GroundWar.Combat` + `Intel.Recon` each 10 min, `MissionPlan.Plan` each 30 min, `Intel.Hourly` + `Sar.Csar` each 60 min | `War.cs:18-21` |
| phase / effort (the commander, 5 phases) | `MissionPlan.Commander` |
| coverage: one package per station per rotation — AWACS and tanker stations, then CAP stations | `MissionPlan.cs:14-15`, `Cover` `:47-62` |
| strikes: cap 6 packages by day / 2 by night, weather gate, targets ranked and at most 2 new packages per round | `Offensive` `MissionPlan.cs:65-82` |
| target candidates (CAS, BAI, Interdiction, Antiship, DEAD, Strike, OCA, Recon) with a score and a reason string | `Targeting.Targets` `Air/Targeting.cs:10-81` |
| weight: doctrine × phase × commander priority × 2 near the effort axis | `Targeting.Weight` `:84-91` |
| package = core flight + SEAD (risk > 15) + jammer (risk > 25) + escort (enemy fighters, not for CAS) + sweep (air risk > 10, not for CAS) | `Air/Packages.cs:44-79` |
| offers for the player: every capable and free squadron × every candidate, up to 25 per aircraft type | `Air/Offers.cs:11-36` |
| take an offer → build the package and take the seat | `MissionBoard.TakeOffer` `:39-56`, `Web/Api.cs:85-94` |
| the mission: the player's flights plus the mates of their packages, and the war is fast-forwarded to the first takeoff | `Mission/Mission.cs:78-111` |

Capacity and attrition are real already: a sortie removes the aircraft from the squadron
(`FlightOps.cs:109`), they come back after 90 min plus the ferry home (`:125`), pilots gain fatigue
(`:114`), and fuel and ordnance are drawn from the depot (`:102-111`).

## 2. What the tasking list shows in the browser

Flights and offers live in one table. A row that has no flight behind it is an *offer*: one
squadron that could fly a task. Rows are grouped by package id when they are flights, and by target
(`'o' + Kind + ' ' + Id`) when they are offers; the group head then reads
`N flights · M squadrons free` (`web/js/ui/windows.js:347-349`, `:368-370`, `pkHead` `:317-325`).
So two offer rows for one target are two candidate squadrons, not two flights of a package.

## 3. The reported symptoms and their cause

1. **Aircraft that are not installed can be flown.** Nothing anywhere asks DCS which modules
   exist. Playability is a static whitelist (`Airframe.Fly`, `Air/Airframe.cs:45-48`, used by
   `Model.cs:97`); the start dialog lists types unfiltered (`Web/CampaignView.cs:24`); `take`
   (`Web/Api.cs:74-84`) and the type change in the plan card (`:95-99`) do not check it. The only
   trace of an install is the presence of `UnitPayloads/<type>.lua`
   (`Terrain/TerrainData.cs:46,105-125`, feeding `Airframe.Variants` and `Airframe.Retype`).
2. **Two flights against one target, one aircraft type each; take one and the plan card has no
   mate, and the other row is gone.** They were two offers (`web/js/ui/windows.js:349,368`), never
   one package. Taking one builds a package whose core is 2 aircraft — always 2, because the size
   rule only reaches 4 for AI squadrons (`Packages.cs:44`: `… && sqnId == null ? 4 : 2`). It gets a
   mate only when the computed risk crosses 15 (SEAD, `:46`), 25 (jammer, `:53`), or when enemy
   fighters are near and the task is not CAS (escort `:64-70`, sweep `:71-78`): a CAS or low-risk
   strike package is a single flight, which is why the plan card shows no companion
   (`windows.js:482`). The other squadron's offer disappears because that squadron was drafted into
   the new package as SEAD, escort or sweep mate (`:48`, `:67`, `:74`) and no longer clears the
   two-free-aircraft gate for offers (`Stations.cs:39,42`).
3. **Every CAP and CAS rotation is its own block.** `Cover` (`MissionPlan.cs:47-62`) makes a new
   package per rotation for a station, one flight in it (`:59-60`), starting at the end of the
   previous orbit. There is no object holding the whole track of a zone, so the ATO reads as a wall
   of one-flight blocks.
4. **The same target is covered twice.** The set of already-targeted targets is computed once per
   round (`MissionPlan.cs:71`) and not refreshed inside the loop that makes up to two packages
   (`:75-81`), and `Targeting.Targets` can return the same target under two tasks (a node for CAS
   and the units on it for BAI), so one round can task the same target twice. For the player the
   duplication is deliberate: an already-targeted candidate stays in the offer list at half score
   with the reason "package already planned, second strike" (`Offers.cs:16`, asserted by
   `test/SelfTest.Supply.cs:60`).

## 4. How BMS structures the same problem

### 4.1 Three tasking machines, each on its own clock

`Data/Campaign/Falcon4.aii` (per theatre) splits the campaign brain into `[ATM]` (air tasking
master), `[GTM]` (ground) and `[NTM]` (naval). Each has its own task cycle and its own check
interval: `AirTaskTime=0`, `AirPlanTime=5`, `FlightMoveCheckInterval=5`,
`FlightCombatCheckInterval=15`, `AirUpdateCheckInterval=600`, on the ground `TaskGroundTime=60`,
`PlanGroundTime=360`, `GroundCombatCheckInterval=60`, at sea `TaskNavalTime=120`,
`PlanNavalTime=1440` (minutes). Ground and air tasking are separate passes that feed each other
(`PrimaryObjPriority=80`, `SecondaryObjPriority=15`, `MaximumOffenses=2`, initiative gates
`MinFullOffensiveInitiative=60` / `MinCounterAttackInitiative=40` / `MinSecureInitiative=20`).

### 4.2 What to attack is data, not code

Five doctrine tables ship in `Data/Campaign`: `Offense.pri`, `Defense.pri`, `Cas.pri`,
`Attrit.pri`, `Intdict.pri`. Each has the same three sections (`;` comments name the keys):

| section | keys | example values |
|---|---|---|
| objective types | `TYPE_AIRBASE`, `TYPE_BRIDGE`, `TYPE_ARMYBASE`, `TYPE_SAM_SITE`, `TYPE_DEPOT`, `TYPE_FACTORY`, `TYPE_PORT`, `TYPE_POWERPLANT`, `TYPE_HARTS`, … | `Offense`: airbase 100, bridge 100, SAM 50, depot 30; `Cas`: army base 100, HARTS 60, SAM 40, bridge 1 |
| unit types | `STYPE_UNIT_ARMOR`, `STYPE_UNIT_HQ`, `STYPE_UNIT_AIR_DEFENSE`, `STYPE_UNIT_SUPPLY`, … | `Cas`: armor / mechanized / HQ 100, air defence 60, naval 40 |
| mission types | the 42 `AMIS_*` | `Offense`: OCA strike 40, SEAD strike 100; `Defense`: OCA 20, SEADEF escort 100, BARCAP 80 |

The player picks a doctrine, and can then move sliders in three tabs — target types, mission types,
and a **region map (PAK) with priorities 0-5** — or leave everything on "Set by HQ" (manual 9.4.2).
The manual spends a page arguing why the default mix is wrong for a real war: kill what kills you
first, then what kills your troops, then production and power (9.4.2).

### 4.3 One template per mission type

The mission catalogue is `Data/Campaign/MissionData_00..05.XML` (one file per team / campaign slot),
42 `AMIS_*` blocks, each with the parameters that today we hard-code in `Packages.cs` and
`MissionPlan.Cover`: `TgtType`, `MisRole`, `MisProfile`, `TgtProfile`, `TgtDescription`,
`RouteWpAction`, `TgtWpAction`, `TgtMinAlt`/`TgtMaxAlt`, `MisAltLowProfile`/`MisAltHighProfile`,
`SeparationTime`, `LoiterTime`, `LoiterTimeMinimum`, `LoiterDist`, `LoiterDirection`, `LoiterOffset`,
`LoiterTrackDist`, `LoiterTimeOnEscort`, `MisStrength` (formation size), `MinPlanTime`/`MaxPlanTime`,
`HoldingTime`/`HoldingDist`, `MaxAirThreat`/`MaxGndThreat`, `MinDistToFlot`/`MaxDistToFlot`,
`EscortType`, `MinDistSimilar`, `MinTimeSimilar`, the four formation blocks (pre-push, pre-target,
post-target, post-split) and `SpecialCapabilities`. CAS for example: `MisStrength=2`,
`LoiterTime=20`, `SeparationTime=600`, `TgtMinAlt=120`/`TgtMaxAlt=150` (thousand feet),
`MaxPlanTime=180`, `EscortType=4`, **`MinDistSimilar=37`, `MinTimeSimilar=20`**.

`MinDistSimilar` / `MinTimeSimilar` is the de-duplication rule we lack: a target within 37 Nm of an
already-planned one, inside a 20 minute TOT window, counts as the same tasking.

### 4.4 Risk is a gate, and it is a map

Acceptable Level of Risk (ALR, manual 9.4.7) gives every team four risk maps by altitude band (Low,
Medium 5-20 kft, High 20-40 kft, Very High above 40 kft), scored as a kill probability in five bands:
LOW < 1 %, MODERATE 1-3 %, SIGNIFICANT 3-20 %, HIGH 20-50 %, EXTREME > 50 %. The maps are built from
per-weapon hit chance, range and engagement altitude, kept as a moving average and deliberately
fog-of-war blurred, so a package can meet worse threats than the map said. Each mission type carries
an ALR threshold (the manual says flags 12-15 of `MissionData_0X.dat` *[unverified]* — the shipped
XML exposes a single `Flags` bitmask), and the ATM **refuses to frag a mission whose risk at the
target or along the route is worse than that mission's ALR**; support flights (escort, SEAD escort,
TARCAP, ECM) must be allowed a higher risk than the strike they support, or they will not be tasked
at all. Related ATM gates: `MaxFlymissionThreat=45` (85 in the Balkans),
`MaxFlymissionHighThreat=100`, `MaxFlymissionNoThreat=10`, `MinSeadescortThreat=20` (a SEAD
escort is added above this threat), `MinAvoidThreat=40`, `MaxEscortAAStrength=50`,
`MinimumBDAPriority=900`.

### 4.5 The package is the atomic tasking object

Manual 9.4.1 and 9.4.3. A package has a number (2080), a single Time on Target and several
**flights** (BMS says elements); a package in the KTO example is 3 flights, 8 aircraft, departing
from 3 different airbases, each flight with its own role, aircraft type, size (2 or 4), squadron
and pilot skill. The FRAG ORDER columns are `Priority · Take-off Time · Role · Package # · Status`
(Status `Briefing` means it can still be joined and re-planned). All the flights of a package meet
at a **push point** steerpoint, and the order the flights are listed in the package defines their
IDM series — the package is a data relationship, not a visual grouping.

Player actions act on the package, never on a flight alone:

- **Join**: right-click a flight in the ATO, `Join`, then click the seat (Lead). The AI keeps
  flying the other flights of the package.
- **Add Package**: right-click a target on the map → set TOT (the manual advises setting the
  take-off time instead) → `NEW` → aircraft, role, size, squadron, skill → `NEW` again to add the
  escort **into the same package**. So the player plans against the same target universe as HQ,
  competing for the same airframes: "other aircraft are not available, because HQ has assigned them
  to other FRAGs".
- **Abort** or **Delete** act on the whole package: aborting a SEAD flight alone would leave the
  OCA and escort flights unprotected (9.4.4).
- **Set by HQ** off for a squadron: HQ stops tasking it, the commander frags it themselves, and the
  8 flights already scheduled must be deleted or aborted first.

### 4.6 The brief, and what "success" means

The printed brief is assembled from one template per section, shipped as
`Data/Campaign/*.b`: `Header`, `Objectiv` (the situation and the targets), `PackHead` + `Element`
(the package elements: callsign, flight number, aircraft, mission), `Threats`, `SteerPt`, `Comms`,
`Iff`, `Loadout`, `Support`, `RoE`, `Weather`, `Feature`, `Divert`, `Emerganc`, `End`, `Link16`,
`Squad`, `Related`, `Results`. Loadouts per mission type ship as templates too
(`F-16 CAS1 4G12X2AX2WX2.str`, `SEAD1`, `DEAD1`, `OCA1`, `QRA1`, `STK1-4`, `BAI1`, `BDA1`, `FAC1`),
and the target value table is `Data/Campaign/Ppt.ini`.

Success is defined per mission type (manual 9.4.6) and most of it is about the *package*, not the
kill count: CAP/BARCAP = be on station for the whole patrol time (usually 30 min), HAVCAP = 1 hour
and tied to the survival of the high-value asset, TARCAP = the strikers survive, ESCORT and SEAD =
the supported package returns without losses, STRIKE / OCA / DEEP STRIKE = the target is below 70 %
operational (at least 30 % damage), RECCE and BDA = a photo inside 2 Nm slant, SWEEP = at least one
kill and no losses. Mission success and the pilot rating are fed back into the campaign: morale and
AI performance follow it (9.4.1). Turn-around is one parameter,
`AircraftTurnaroundMinutes=60`.

## 5. Where the two designs differ

| question | BMS | DcsFront today |
|---|---|---|
| what a package is | the object the player and HQ both task, fly, abort and brief | the by-product of taking an offer (`Offers.cs:54`), one per rotation for coverage (`MissionPlan.cs:59`) |
| how the player gets a mission | joins a flight of a package HQ already planned, or frags a new package onto an existing target | builds a brand new package out of a per-squadron offer list (`Offers.cs:20-33`) |
| two taskings on one target | suppressed by `MinDistSimilar=37` Nm / `MinTimeSimilar=20` min | half-scored and offered again (`Offers.cs:16`) |
| formation size, orbit time, escort rules | per mission type in `MissionData_*.XML` | `if`s in `Packages.cs:44-79` and `MissionPlan.cs:14-15` |
| what to hit | doctrine tables × player sliders × region priorities | scores in `Targeting.cs` × phase and doctrine multipliers |
| risk | ALR maps gate whether a mission is fragged at all | risk only adds a SEAD, a jammer and stars on the row (`Packages.cs:46,53`) |
| CAP | standing track, patrol time per flight, relief by AWACS | one package per rotation (`MissionPlan.cs:47-62`) |

## 6. The model to build

Order matters: stages 1-3 change what the player sees and are the ones the symptoms complain about.

1. **Modules.** Publish the installed aircraft once at boot (`Terrain/TerrainData.cs` already knows
   which `UnitPayloads` exist), filter the start dialog (`CampaignView.cs:24`), the type dropdown in
   the plan card and the `take` guard (`Api.cs:74-84,95-99`) by it. No new mechanism: the payload
   files are the install probe.
2. **FRAG ORDER first.** HQ plans the packages for the next hours (it already does, every 30 min);
   the browser list becomes that order: one row per package, its flights and its free seats. The
   player **joins** a seat of a package (the seat and the AI mate already exist: `Mission.cs:111`
   puts the mates in the .miz), or **frags a package** on a target that has none. The per-squadron
   offer list stays only as the second action. This removes symptom 2 by construction: what is
   grouped is a package.
3. **Coverage tracks.** One package per CAP station and per CAS node, holding the whole chain of
   rotations as flights, each with its own TOT and patrol time, so a zone reads as one block with
   reliefs (`MissionPlan.Cover` grows the existing package instead of making a new one, keyed by
   `station:<name>` / `node:<id>`). The player joins one rotation of the track. Fixes symptom 3.
4. **De-duplication.** Port `MinDistSimilar` / `MinTimeSimilar`: `Stations.Similar(w, s, pos, tot)`
   true when an own package of the same task class is within the distance band in the time window;
   used by the AI loop (`MissionPlan.cs:75-81`, which must also refresh `targeted` per iteration)
   and by `Packages.Package` so a player package is refused with a reason. A second wave is allowed
   only when the first one is done or the target class changed (BDA). Fixes symptom 4.
5. **Task templates as data.** A `tasks.txt` embedded resource next to `weapons.txt` and
   `pylons.txt`, one row per task: formation size, altitude band, orbit minutes, separation, escort
   and SEAD thresholds, threat gate, similarity band, plan lead time, success rule. Replaces the
   constants in `Packages.cs:44,46,53,65,71` and `MissionPlan.cs:14-15`.
6. **ALR.** Five bands over the route risk the routing already computes (`Packages.cs:39`), per
   altitude band and side, one threshold per task from the template and one commander setting per
   side: the AI skips a tasking above it, the player sees the band on the row and may still go.
7. **Brief.** The kneeboard pages already carry mission, package elements, threats, comms, ordnance,
   weather and emergencies; name those sections after the BMS brief so the printed page and the
   cockpit agree.

## 7. Explicit non-goals

No separate air/ground/naval planning passes (our war is one hourly round, `War.cs:18-21`); no
regional priority map slider (the commander's phase and effort axis, `MissionPlan.Commander`,
already carry that); no squadron command (the player flies, `Stations.Usable` and `Free` are the
capacity). No save compatibility work: the old saves are deleted, not migrated. No CSAR work either:
the rescue sortie stays an AI task (`Sar.cs:43-54` creates the package and assigns the nearest rescue
squadron), and the player already recovers a downed airman by landing a `Airframe.Cabin` rotor within
500 m of him (`Bridge.cs:357-362`) - the fleet widening below must not turn CSAR into a mission board row.


## 8. Follow-on requirements agreed after the study

1. **Airframe <-> task suitability (point 5).** Today `Targeting.RoleOf` maps DEAD, Recon and
   Antiship targets onto the bare role `"Strike"` (`Targeting.cs:96`), `Loadout.CanDo` only checks
   Antiship/AShM (`Loadout.cs:119`), and the role filter in `Packages.cs:21-23` is skipped
   whenever `sqnId != null` - which is exactly the player path. So an F-14 squadron can be handed
   a DEAD task it cannot fly. Fix shape: a required-store class per task in `tasks.txt`
   (section 6.5), checked inside `CanDo` for **both** the AI and the player path, a suitability
   term in the candidate ordering (`Packages.cs:24` orders by `dist*(0.8+0.4rnd)` only), and the
   offer list filtered by the same gate.
2. **Widening the flyable fleet, own side only.** The whitelist `Airframe.Fly` (~50 types,
   `Airframe.cs:42) already contains the AV8BNA; the reason no Harrier is ever offered is the
   ORBAT, not the gate: squadrons come from hand tables (`Scenario.cs:358+`, `Gulf.cs:85+`,
   `Syria.cs:25+`) and from the fixed generated list in `Auto.cs:150-166` whose country is
   hard-wired to Russia/USA (`Auto.cs:167,328`). Stores come free for any installed module
   (`Theater.cs:59-63` reads `pylons.txt` plus every `UnitPayloads/<type>.lua` in the install).
   The cost of a new cockpit is code, not data: the DTC writer table in `MissionDtc.cs`, the
   F/A-18C-specific `Kit.Hmd`/`Ripple` in `MissionTasks.cs` and the `F14Ins` list.
   Note: no F-14 variant carries an anti-radiation missile in `pylons.txt` (AGM-88 is F-16C_50,
   FA-18C_hornet, Tornado IDS; Kh-25MP only MiG-27K and Su-17M4), so the suitability gate of
   point 1 also decides whether a TAR tasking is ever offered to a Tomcat fleet.
3. **Squadron nationality keyed on the DCS coalition table.** The DCS world defines
   `coalition = { NEUTRAL = 0, RED = 1, BLUE = 2 }` and ~70 countries in
   `Scripts/Database/db_countries.lua` (`country:add('SYRIA', _("Syria"), ...)`); the mission file
   stores the *display name* string per group. Our ORBAT already uses those strings
   ("USA", "Russia", "Syria", "Iran", "Israel", "Turkey", "United Arab Emirates") and
   `Mission.TplCountry` (`Mission.cs:65`) maps unit-template prefixes onto the same names - but
   `Side` is written by hand next to `Country` in every squadron row and nothing checks that the
   pair agrees with the DCS coalition of that country. Requirement: one per-theatre table
   `DCS country name -> coalition (BLUE/RED)`, used to derive `Side` instead of carrying it, to
   validate every ORBAT row, and to filter the flyable pool and the reinforcement list
   (`Scenario.AirReinf`) to the player's coalition.
4. **Carrier operations are live.** The Supercarrier module is installed on the development
   machine (`Mods/tech/Supercarrier`, `Theater.Supercarrier` true), and `Scenario.Carriers`
   (`Scenario.cs:396`) offers `CVN_75` and `Stennis`; `MissionAir.cs:29` adds Link 4 and ACLS for
   any `CVN_*` system. Fleet-airframe work must assume a deck is available in the Gulf and the
   eastern Mediterranean scenarios (`Gulf.cs:127`, `Syria.cs:88`), including the navy basing rule
   in `OrbatBuild.cs:324` (FA-18C and F-14 squadrons go to the carrier).
5. **Rotorcraft in the mix.** Attack helicopters must be a selectable fleet, not only an AI asset.
   What already works today: the rotor types are in the cockpit whitelist (`Airframe.cs:42` has
   AH-64D_BLK_II, Mi-24P, UH-1H, Mi-8MT, Ka-50, Ka-50_3, the four SA342 variants, OH58D, CH-47Fbl1),
   a rotor squadron is player-selectable because `Sqn.Player` is just `Airframe.Flyable` (`Model.cs:97`),
   the AI plans them on CAS/BAI (`SelfTest.Helo.cs:28-30` asserts helo CAS flights below 4 000 m on
   one's own side and without SEAD), they are preferred for short hops because `Packages.cs:25` weights
   their distance by 0.6 (forward FARP strips), they plan at 100 m (`Packages.AltOf`, `Packages.cs:83`),
   route in one low band (`Routing.cs:316`) and get ATGM instead of PGM (`Loadout.cs:86`).
   What is missing is variety: every hand ORBAT and the generated one carry at most one gunship type
   per side (`Auto.cs:156` AH-64D, `Auto.cs:160` Mi-24P; `Scenario.cs:384+`, `Gulf.cs:109+`, `Syria.cs:34+`
   only rescue rotorcraft), and the rotorcraft role preset is the narrow `Air.CB = "CAS,BAI"`
   (`Air.cs:9`). Widening therefore means: rotor rows for the theatre nations in the ORBAT tables and
   in the generated list, a `Perfs` role string per rotor pattern (gunship vs lift vs scout - the
   `Roles` field `Airframe.cs:9` already carries), and the point-1 gate keeping rotors off the tasks
   they cannot fly: ceiling 3 000 m plus the `Air.Reach` crest test (`Air.cs:10-18`) already excludes
   them from high and mountain-crossed tasks, the speed band (55-80 m/s) from deep Interdiction and
   OCA, and `Loadout.CanDo` from DEAD (no anti-radiation store on any rotor).

## 9. Campaigns as data (framework direction, decided after the study)

Goal: the app becomes an engine that hosts campaigns written by others; the simulation stays
in C#, everything theatre-specific becomes a file. Where that leaves us today:

1. **`Setup` is already the module boundary.** `orbat/Scenario.cs:5-40` is one record of ~30
   arrays of plain values (axes, passes, rail, sea routes, feed-in gates, OOB, objects, decoys,
   squadrons, reinforcements, rockets, CAP, support, name pools). A scenario is a C# object
   initializer today (`Scenario.cs:468` `Caucasus`, `Gulf.cs`, `Syria.cs`), collected by `Hand`
   (`Scenario.cs:43`) and completed by `Auto.List()` for every installed map (`Scenario.cs:45`).
   Variants are `with` expressions on a base setup (`Scenario.cs:495,504`).
2. **Only three fields are code**, and all three carry trivial values that are already data
   written in C#: `Owner` (Lat/Lon -> side), `InWar` (a rectangle, `Scenario.cs:476`), `Cargo`
   (a name test per port, `Scenario.cs:481`, `Gulf.cs:134`). Declarative forms: an area list per
   side, a rectangle, and one row per place with Mun/Pol (the `Gates` row already has that shape).
3. **Maps are already open.** Two hand-tended `MapDef`s (`Terrain/Theater.cs:44-49`, with the
   airfield list as an embedded string at `Theater.cs:207`); everything else comes from the
   installation through `Auto.Def(map)` (`Theater.cs:57`), and `Theater.Installed` only asks for
   `Mods\terrains\<map>`. A third-party map works as soon as the height/relief/tile reading does.
4. **The hard-coding to remove is not in `Setup`**, it is in three other places:
   - airframe data and what a cockpit can do: `Airframe.Perfs`, the `Fly` whitelist, `Helo`,
     `Cabin`, `Lift`, `Kin` (`Air/Airframe.cs:9-53`) -> an `airframes.txt`, with the whitelist
     replaced by "the installation has its payload file" plus **capability flags** (rotor, deck
     landing, HMD, TACAN, night, cabin). §8.2 and §8.5 are the same change seen from the other side.
   - the task and role vocabulary: role presets `Air.cs:8-9`, commander weights `Targeting.cs:97-98`,
     thresholds `Packages.cs:44,46,53,65,71`, `MissionPlan.cs:14-15` -> the `tasks.txt` of section 6.5
     plus one `roles.txt`. Required store class (the §8.1 gate) is a column of `tasks.txt`, the role
     string of §8.5 a column of `airframes.txt`.
   - per-cockpit mission code: `MissionTasks.F14Ins`, `Kit.Hmd`/`Ripple` (F/A-18C only) and the DTC
     page table in `Mission/MissionDtc.cs`. This is the expensive part: until the DTC and kneeboard
     pages are driven by a table, a modder can add an airframe the engine can fly but cannot brief.
5. **Country names are the join key, so the §8.3 table is the validator.** A scenario file names
   countries with the DCS display names (`db_countries.lua`); loading must reject a row whose
   country is unknown or whose coalition contradicts its side, an airframe with no payload in the
   installation, and a place that is not in the road network (the `Scenario.Town` throw,
   `Scenario.cs:401`, already does that at runtime). Reject the file with one log line; never load
   half a scenario.
6. **Saves must stop depending on the file being present.** `World.FromJson(json, th)` needs the
   setup resolvable at load; with modder files a deleted mod would kill a save. Write the resolved
   setup into the save (no migration, per the repository rule: old saves are deleted).
7. **The suite dogfoods the loader.** `--test gulf syria heli carrier` builds on the hand setups by
   id; moving the built-ins into the same files the loader reads keeps them covered, and the
   generated `auto` scenarios stay as the "any map" case.

Order: fix the file shapes (airframes, tasks, roles, scenario) **before** widening the fleet in
§8.2/§8.5, otherwise every new ORBAT row is written twice. The engine invariants
(`Air/ThreatGrid.cs`, `Air/Routing.cs`, the layering greps of `AGENTS.md`) are not configurable:
data must be validated against them, not allowed to bend them at runtime.
