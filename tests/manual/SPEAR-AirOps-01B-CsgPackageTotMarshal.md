# Manual QA Guide — SPEAR.AirOps Wave 1B & Issue #123

**Mission:** `tests/manual/SPEAR-AirOps-01B-CsgPackageTotMarshal.ini` (`FormatVersion=1.0.0`, vanilla `[stable]` IDs verified against `StreamingAssets\original\`)  
**Scope:** Multi-carrier CSG strike packaging (`1200 s` delta pooling), locked TOT with `±35–60°` flank axes, per-element spotted deck barrier, `Realistic`-scaled `WaitForSupportStrike` (`180–1200 s`), real marshaling fuel (`_unlimitedFuel = false`) & `5%` departure bailout floor, 2-tanker coordination (1 aft CAP + 1 forward strike tanker), single-authority paired multi-axis EW orbits (`#123`), difficulty operational cadence (`2–8 min`), read-only 5-axis AI Efficiency Telemetry, and clean save/load & config-toggle lifecycle.

## Required Pre-Test Settings

1. In Sea Power **Settings**, set **Flight Deck Timings** to **`Realistic`** (`FlightDeckTimingsMode=Realistic` is a player setting in `usersettings.ini`, not a mission `.ini` key).
2. In **F10 → SPEAR** (or `BepInEx/config/com.spear.seapower.cfg`), set:
   - `[AI] Enabled = true`
   - `[AirOps] Enabled = true`
   - `[EW] Enabled = true`
   - `[AI] EnableEfficiencyTelemetry = true`
   - `[AI] LogAiDecisions = true`
   *(Restart Sea Power after changing `[AI]` / `[AirOps]` / `[EW]` `Enabled` flags.)*

## Verified OOB & Geometry

- **Blue (`Taskforce1`, Player — `HeavyAreaSam` target cluster + manual carrier):**
  - `usn_cg_bunker_hill` (`Variant1`, CG-52, `usn_rim-66h` **`90 nmi` `HeavyAreaSam`**) at `10.50, 113.00`
  - `usn_ddg_kidd` (`Variant1`, DD-993, `usn_rim-66b` escort, `~14.8 nmi` NE — inside `25 nmi` cluster radius) at `10.65, 113.20`
  - `usn_ff_knox` (`Variant1`, FF-1052, `usn_rim-7` point defense, `~11.6 nmi` ESE — inside cluster radius) at `10.42, 113.18`
  - `usn_cv_forrestal_75` (`Variant1`, CV-59, manual player carrier aft) at `9.20, 111.70` *(must remain manual; also supplies plausible enemy air threat for Red escort sizing)*
  - `1× usn_e-2c` (`LoadoutVariant=AEW`, `SquadronReference=Default`) at `11.50, 113.90, 30000 ft`
  - `2× usn_f-14a` (`LoadoutVariant=AirToAir`, `SquadronReference=Default`) inbound at `12.60, 115.00, 22000 ft` heading NE toward Red CSG
- **Red (`Taskforce2`, Hostile AI — 2-carrier CSG + 2 tankers):**
  - `wp_cv_orel` (`Variant1`, CVN-12 Vilnus: `24× wp_mig-23a`, `12× wp_taifun`, `4× wp_taifun_ew`, `4× wp_p-42_rldn`, `6× wp_p-42`, `8× wp_ka-27`) at `13.50, 116.45` (`~271 nmi` from `Bunker Hill`)
  - `wp_cv_orel` (`Variant2`, CVN-23 Riga: identical complement on `Squadron2/3/4/7`) at `14.15, 115.55` (`~265 nmi` from `Bunker Hill`, `~65 nmi` separation from CVN-12)
  - `2× wp_taifun` (`LoadoutVariant=Tanker`, `UnlimitedFuel=False`, `SupplySystem_UseLoadoutFuelAsCargo=True`, `HomeBase=Taskforce2Vessel1`/`Taskforce2Vessel2`) orbiting aft at `22,000 ft`
- **Mission difficulty:** `Difficulty=2` (`300 s` / `5 min` operational cadence; optional spot-checks at `Difficulty=0` = `480 s` and `Difficulty=4` = `120 s`).

## Test Case Table

| # | Test Case / Scenario | How to Test / Inputs | Condition | Expected Result | Status |
| --- | --- | --- | --- | --- | --- |
| 1 | Pillar startup & zero patch errors | Load `SPEAR-AirOps-01B-CsgPackageTotMarshal.ini`, inspect `BepInEx/LogOutput.log` and `invoke_mod_probe` → `get_airops_report`. | `[AI]`, `[AirOps]`, `[EW]` all `Enabled = true`; `SPEAR 0.48.0.0`. | `[AirOps] Built-in active` and `[AI] Built-in active` with `0` patch errors; `get_airops_report` returns valid JSON containing `airbases` and `packages` arrays. | Pending live *(offline build/test verified: `build-package.ps1 -SinglePayload` + `test-offline.ps1`)* |
| 2 | Operational difficulty cadence (`2–8 min`) | Run at `Difficulty=2` (default) after Red first plots Blue cluster; optionally re-save/run copies at `Difficulty=0` and `Difficulty=4`. | Newly detected hostile cluster with no close-in emergency raid. | First `[AI-DECISION]` `CSG_PACKAGE_PLAN` / `STRIKE_PLAN` fires only after `~300 s` (`±` poll interval) at `Difficulty=2` (`~480 s` at `0`, `~120 s` at `4`). Inbound `F-14A` / missiles still bypass CAP cadence immediately (`CAP_EMERGENCY_ESCALATE`). | Pending live *(offline math verified: `AirOpsTests` `Difficulty 0..4 → 480..120 s`)* |
| 3 | 2-carrier CSG package pooling & locked TOT flank axes | Observe both `wp_cv_orel` carriers (`Variant1` & `Variant2`) once Red plans against `Bunker Hill` cluster. Check log & `get_airops_report`. | Both carriers operational within `1200 s` ready+transit delta; `HeavyAreaSam` intact. | Single `Pkg #1` coordinates both carriers (`CSG_PACKAGE_PLAN`, `2 wing(s)`) with distinct flank axes (`±45°`), shared `lockedTot`, lead-only pooled `SEAD`/`Jam` (`PACKAGE_SUPPORT_SPAWN`), and `0`-based `AirStrike._id` handled cleanly. | Pending live *(offline math/code verified: `AirOpsTests` + `0`-based ID checks)* |
| 4 | `Realistic` `WaitForSupportStrike` scaling & spotted deck barrier | Keep `FlightDeckTimingsMode=Realistic`. Watch `FlightDeck` tasks via `get_airops_details` and `[AI-DECISION]` logs. | Multiple package elements queued (`Jam`, `SEAD`, `MainStrike`, `Escort`). | `WaitForSupportStrike` timeout scales within `180–1200 s` (not premature vanilla timeout). Elements hold `launchAllowed=false` until within `300 s` of `ScheduledDeckReleaseSec`, then emit `DECK_BARRIER_RELEASE` (or `DECK_BARRIER_FLUSH_SLOTS` if deck park slots run tight). | Pending live *(offline math verified: `AirOpsTests`)* |
| 5 | Real marshaling fuel & `5%` departure bailout floor | Inspect airborne `wp_taifun` / `wp_taifun_ew` fuel during `AssembleAndDepart` (`_unlimitedFuel == false`). Optionally test an aborted support wing. | Dynamic ATO-planned strike (`IsAtoPlannedStrike == true`). | Marshaling ATO jets burn real fuel (`_unlimitedFuel == false`, never infinite). On `<= 5%` departure fuel margin or deadline, `Missile >= 2` pushes early (`MARSHAL_FORCE_EARLY_PUSH`), while doomed `Bomb`/`SEAD` without required support aborts RTB (`MARSHAL_ABORT_SUPPORT_FAILED` / `MARSHAL_ABORT_RTB`). | Pending live *(offline math verified: `AirOpsTests`)* |
| 6 | 2-tanker coordination (1 aft CAP + 1 forward strike tanker) | Observe both airborne `wp_taifun` tankers when package requires refueling (`RequiresTanker = true`). | `2` compatible `ProbeAndDrogue` tankers airborne; package extends past organic radius. | One tanker remains aft for CAP/recovery while the second relocates forward (`TANKER_DEDICATED_RELOCATE_FORWARD`), outbound refuel timer latches only upon tanker arrival (`<= 10 nmi` or contact), and forward tanker recalls aft after package finishes (`TANKER_FORWARD_RECALL_AFT`). | Pending live *(offline math/audit verified: `AirOpsTests` + `AewAndTankerSupportPatch`)* |
| 7 | Multi-axis paired EW orbits & zero racetrack thrashing (`#123`) | Watch `2–4× wp_taifun_ew` enter `JammerAttack` and orbit against `Bunker Hill` (`90 nmi` `RIM-66H`). | `HeavyAreaSam` or 2-wing multi-axis package. | `EW_AXIS_SPLIT_PAIR` / `EW_AXIS_KEEP_PAIR` logged. `4` jets form `2+2` paired Vic orbits (`KeepPairedAxisFormation`, no blind `Disband()`); `3` jets form `2+1`; `2` jets split `1+1` on multi-axis/HeavySAM. Jets hold steady outside `WEZ + buffer` spanning live own-side friendly bearings with zero `EwRT_WP1..4` thrashing. | Pending live *(offline math verified: `AirOpsTests` + `SPEAR.Core.Tests`)* |
| 8 | Scripted `Trigger.CreateAirStrike` preservation | *(Regression check in any scripted-strike mission.)* Trigger scripted raid while `[AirOps] Enabled = true`. | `AirOpsIsScripted = true`. | Scripted raid retains `_unlimitedFuel = true` during marshaling and uses `SPEAR.AI` SEAD/escort (never hijacked by CSG deck barrier or marshal bailout). | Pending live *(offline audit verified: `AtoStrikePlanningPatch` / `CsgPackageAndTotPatch`)* |
| 9 | Save/load mid-hold & mid-flight round-trip | Save while one wing is held on deck (`launchAllowed=false`) and again mid-transit; reload both saves. | `AirStrike._id = 0` present in saved taskforce. | Reload wipes stale prior-mission state (including `CsgPackageAndTotPatch` & `CapAndAlertPatch`), restores `AirOpsPackageId` & `AirOpsLockedTot`, re-links valid held tasks, and safety-releases any expired/clock-skewed tasks without deck deadlock. | Pending live *(offline contract verified: `test_spear_qa.py::test_airops_lifecycle_resets_wired`)* |
| 10 | `[AirOps] Enabled = false` fallback & telemetry JSON | Set `[AirOps] Enabled = false` (keep `[AI] Enabled = true`), restart, load mission, call `SPEAR.Game.AiEfficiencyTelemetry.GetReportJson()`, then unload scene. | `AirOpsPlugin.IsActive == false`. | `SPEAR.AI` handles SEAD/escort cleanly without AirOps hooks. `GetReportJson()` returns valid JSON with 5-axis scores and `recentDecisions`; scene unload emits `[AI-EFFICIENCY][...][Summary @ T=...]` scorecard and resets cleanly. | Pending live *(offline math verified: `AiEfficiencyTests`)* |
| 11 | Player carrier untouched | Select `usn_cv_forrestal_75` (`Taskforce1Vessel4`) throughout the mission. | Player taskforce (`Globals._playerTaskforce`). | Zero automatic AI strikes, zero Alert-5 lockouts, zero deck barrier holds on `Forrestal`; manual player flight-deck orders execute normally. | Pending live |
| 12 | Forensic regression: static SAM catalog range & reload resets | Deplete an enemy ship's SAM cells or reload mission at `T >= previous T`. | `AtoStrikePlanningPatch` / `AirOpsAtoCoordinator` SAM tiering; `OnSceneUnloaded` / `LoadTaskforceDataPrefix`. | Enemy ship SAM tier uses static catalog keys only (no hidden ammo-count FoW peek); `CsgPackageAndTotPatch.Reset()` & `CapAndAlertPatch.Reset()` clear all per-mission caches across reloads. | Pending live *(offline contract verified: `test_spear_qa.py::AirOpsContractTests`)* |

## `SeaPowerAgyMCP` Probe Notes

- Currently registered `invoke_mod_probe` commands in `tools/SPEAR.QA/SpearQaProbeEntry.cs`:
  - `get_airops_report` → `SPEAR.AirOps.AirOpsPlugin.GetQaSnapshotJson()` (includes `active`, `missionTime`, `airbases[]`, `packages[]` with `packageId`, `lockedTot`, `activeWings`, `deckAborts`, `marshalBailouts`, `ewAxisCount`)
  - `get_airops_details` → per-airbase & active `AirStrike` state details
  - `trigger_airops_eval` → triggers immediate ATO evaluation
- `SPEAR.Game.AiEfficiencyTelemetry.GetReportJson()` is exposed as a `public static` reflection-callable method on `SPEAR.Game.dll` (not yet wrapped as a dedicated `SpearQaProbeEntry` switch case; invoke via log inspection `[AI-DECISION]` / `[AI-EFFICIENCY]` or reflection during live automation).
