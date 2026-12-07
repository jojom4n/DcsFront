# Jammer plan: realistic jamming against SAMs (AI jammers and the player)

Status 2026-10-09 · plan only, nothing implemented yet.

## Findings: why it feels like "nothing works" in DCS

- **Vanilla ECM is a fixed threshold.** Outside the burn-through range (about 10 NM per pattern) the radar only loses range (range denial). There is no J/S calculation and no angle deception. Some of the values live in native code, some are undocumented.
- **The effect against AI SAMs varies by type.** The community considers it barely noticeable.
- **A script cannot read the player's ECM switch.** The fields `Flags.Jamming` and `ECM_on` only exist in the export environment.
- **There is no real jammer in the game.** EA-6B and EA-18G are missing both as AI and as flyable. Only self-protection pods exist:
  - ALQ-131, ALQ-184, ALQ-184 Long, SPS-141, L005 Sorbtsiya, Sky-Shadow
  - internal systems: FA-18C (ALQ-165), F-15E, M-2000C, JF-17, F-16C
- **What the campaign does today:**
  - A "jammer" flight within 120 km sets every battery to 40 % range, flatly for all targets (`mod/DcsFront.lua` ~400).
  - The abstract simulation does the same, plus Pk ×0.6 (`Air.cs:1335`).
  - Player ECM counts not at all.

**Conclusion:** we compute the jamming ourselves and enforce it with mission-script levers. Vanilla ECM keeps running in parallel. Our model can therefore only restrict, never additionally grant.

## Model (one source in C#, written into the mission as a table)

### The physics in simple form (radar equation)

Two cases:

- **Self-protection (SPJ, pod on the target itself):**
  - formula: `J/S ∝ R²` ⇒ `R_bt = R_max · f_radar · √(σ_aspect / J_pod)`
  - The stronger the jammer, the closer the target gets before the radar burns through. The larger the radar signature, the earlier it burns through.
- **Stand-off jammer (SOJ, jammer far away):**
  - formula: `R_bt = R_max · f_radar · √(R_jammer / R_ref) · J^(-¼) · lobe(θ)`
  - The further the jammer is from the radar, the weaker its effect.

Factors:

- **lobe(θ):**
  - main lobe at θ < 10° between radar→jammer and radar→target: factor 1.
  - sidelobe: factor ~2.5. Against fire-control radars this works much more weakly.
  - search radars sweep the jammer with their main lobe anyway. They are always jammed, as a strobe.
- **Several jammers:** their powers J add up.
- **Signature σ by aspect:** nose 1, side 3, tail 1.5. Whoever flies in from the front stays protected longer.
- **Noise:** ±15 % per tick, for fluctuating signature and geometry.
- **Frequency band:** fighter pods cover roughly 2-18 GHz (E-J). These radars are practically not jammed by pods:
  - VHF/UHF early-warning radars (P-18, 55G6, 1L13)
  - L-band (FPS-117)
  - they are only jammed by SOJ classes with a low band.

### Radar table

All values are tuning knobs. `ECM_K` from the DCS Lua files is only a reference, its meaning is unclear.

| System | Band | f_radar (SPJ) | Guidance | HOJ |
|---|---|---|---|---|
| SA-2 SNR-75 | G | 0.25 | command | – |
| SA-3 SNR-125 | I | 0.30 | command | – |
| SA-5 5N62 | H | 0.35 | SARH | ✓ |
| SA-6 1S91 | G/H | 0.35 | SARH | – |
| SA-8 Osa | H/J | 0.45 | command | – |
| SA-11 9S35 | H/I | 0.40 | SARH | (check) |
| SA-10 30N6 | I | 0.55 | TVM | ✓ |
| SA-15 Tor / Pantsir | H/J | 0.60 | command | – |
| Hawk HPIR | J | 0.40 | SARH | ✓ |
| Patriot MPQ-53 | G | 0.60 | TVM | ✓ |
| NASAMS | X | 0.55 | ARH | – |
| EWR (P-19, 55G6, 1L13, FPS-117) | VHF/L | pod: 1.0 · SOJ: 0.5 | – | – |

### Jammer classes

| Class | Power J | Type | Bands |
|---|---|---|---|
| Fighter pod (ALQ-131/184, SPS-141, Sky-Shadow, KG600) | 1 | SPJ | E–J |
| Internal (ALQ-165, ALQ-135, Spectra) | 1.2 | SPJ | E–J |
| L005 Sorbtsiya | 1.2 | SPJ | E–J |
| Growler/Prowler substitute (ALQ-99 class) | 8 | SOJ/EJ | VHF–J |
| Su-24MP, Il-22PP | 6 | SOJ | VHF–J |

No model available? Then campaign "jammers" fly FA-18C/F-16C as a substitute and are assigned the SOJ class. The briefing says honestly "EA-18G (simulated)".

### Home-on-jam

For systems with HOJ (S-200, S-300, Hawk, Patriot): a jammer within 60 % of the range is engaged by angle, without range. The block for it then falls, with Pk ×0.8. Consequence: jammers have to keep their distance, and self-protection jammers with a pod are only conditionally safe against these systems.

## Enforcement in the mission script

Extends the existing 5 s IADS tick.

1. **Effective range per target.** Every battery computes for every air target `R_eff = R_max` (unprotected) or `R_bt` (from SPJ/SOJ as above). This replaces the flat 40 % and the 120 km rule. The radar-on logic uses `R_eff` instead of `e.iads·0.4`.
2. **Coarse filter (saves wasted missiles).**
   - No target inside its `R_eff`: ROE `WEAPON_HOLD`. The radar stays on; a jammed radar keeps radiating and stays a HARM target.
   - Additionally option 24 `AC_ENGAGEMENT_RANGE_RESTRICTION` = max(`R_eff`)/`R_max` in percent.
   - Option 24 is only attested by the Hoggit wiki and has to be verified in game. Fallback: ROE only.
3. **Shot check (exact, per target).**
   - `S_EVENT_SHOT` with a SAM: `weapon:getTarget()` is protected and outside its `R_eff` ⇒ "no lock".
   - The missile flies 2-6 s and then breaks up: a small `trigger.action.explosion` at its position plus `destroy`.
   - It does not vanish instantly, it acts like a self-destruct after lock loss.
4. **Lock loss in flight.**
   - Guided missile heading for a protected target: per tick a check whether the target now lies outside `R_bt`, for instance because ECM was just switched on or the jammer came closer.
   - Probability of lock loss per tick: command 35 %, SARH 25 %, TVM 15 %, ARH 10 % (ARH no longer in the terminal phase).
5. **Strobe instead of track in the IADS.**
   - A jammed early-warning radar only delivers the bearing to the network. The network goes to alert, the batteries switch their radars on.
   - Firing is only possible inside `R_eff`, however. Jamming therefore reveals presence, but not range.
6. **Debrief lines over the bridge**, e.g.:
   - `"SA-11 Buk (Gori): jammed - lost lock on Ford 2-1"`
   - `"… burn-through at 14 km"`
   - `"… home-on-jam shot at Pontiac 2-1"`

## Player ECM (it has to actually work)

1. **Capability from the loadout.** The mission generator knows the player's pylons: pod CLSIDs from `pods.lua` or an internal system per pattern. This yields `D.ecm[unit] = class`. Without a jamming system there is no jamming, not even an F10 entry.
2. **Switch state, automatic for the player at the DCS machine (single player and host).**
   - The optional hook (GameGUI) reads `Export.LoGetSelfData()` or the flags `Jamming`/`ECM_on` of one's own aircraft every second.
   - It sends the state into the mission via `net.dostring_in('mission', …)`.
   - Result: whoever switches ECM on in the cockpit also jams in our model.
   - Has to be verified per pattern in game: Hornet ASPJ, Viper pod, F-15E, FC3.
3. **Fallback for MP clients and for the case where the export delivers nothing:**
   - F10 → Campaign → "ECM: on/off" per player, default off.
   - Switching only in the air. Short report "ECM transmitting / standby".
4. **Effect as above (SPJ).**
   - Fire-control radars see the player only inside `R_bt`.
   - Missiles in flight can lose lock.
   - HOJ systems shoot at the jammer.
   - ECM on wakes the IADS (strobe). Whoever wants to stay undetected leaves it off and flies low.
5. **Planning aid (BMS-like).**
   - In the flight window: "ECM: ALQ-184 pod (self-protection)".
   - On the map for the selected flight: burn-through ring as a dashed inner ring inside every known SAM ring.
   - "ECM on" toggle in the map layer to compare both rings.
6. **Debrief:** "Your ECM denied 3 SAM shots, 1 missile lost lock, burned through by SA-10 at 31 km".

## Matching the abstract simulation (Air.cs)

- Same function `Ew.Bt(radar, target, jammers[])` from C#. `Air.cs:1335` replaces `d > Range·0.4` with `d > R_eff`.
- Pk on a hit inside `R_eff`, but in the jammed case: ×0.8 (SPJ) or ×0.7 (SOJ main lobe).
- HOJ against the jammer itself.
- AI flights with a pod in the loadout (Escort, SEAD, Strike) count as SPJ. Jamming therefore also works in hours when nobody flies.
- AI planner: jammer flights only against radars where it pays off (band, f_radar). The SOJ track lies on the axis threat→package, i.e. in the main lobe, at 60-80 % of the HOJ boundary.

## Phases

1. **Model + tests (offline):**
   - `Ew.cs` with tables and formula; match Air.cs.
   - `--test` checks:
     - SPJ shortens the SA-2 range noticeably.
     - SOJ gets weaker with distance.
     - The main lobe works stronger than the sidelobe.
     - A pod against a VHF EWR stays without effect.
     - HOJ engages inside 60 %.
2. **Mission script:** `D.ew` table, `R_eff` per target, ROE/option 24, shot check, lock loss, strobe, debrief lines. MizTest checks the tables.
3. **Player:** loadout → capability, hook reading, F10 fallback, flight window, map ring, debrief.
4. **AI jammers:** power classes, SOJ geometry, escort jamming, briefing labelling.
5. **Verification in game (you):** scenarios
   - SA-11 with and without pod
   - SA-10 against the Growler substitute at 80 km distance
   - Hawk HOJ
   - is option 24 effective?
   - export fields per pattern

   Then tune the knobs.

## Risks / open

- Option 24 is not attested locally. If it does not take effect: ROE and shot check only (always works, but costs missiles).
- Breaking up after launch can look "gamey". That is why it is delayed, with an explosion and a debrief reason.
- MP clients without export: F10 stays the truth. Whoever has ECM on in the cockpit but F10 off only gets the vanilla effect.
- SA-11 HOJ and the exact bands are assumptions and marked as tuning knobs in the table.
