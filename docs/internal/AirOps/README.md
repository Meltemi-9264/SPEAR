# AirOps (Naval Aviation, Flight Deck & Carrier Operations)

[All SPEAR documentation](../../README.md)

[Architecture & pillar map](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#3-suite-architecture-spear-core--13-modular-pillars) · [RCS](../RCS/README.md) · [IR](../IR/README.md) · [CIC](../CIC/README.md) · [AI](../AI/README.md) · [AI future-pillar contracts](../AI/FUTURE_PILLAR_CONTRACTS.md#3-spearairops-contract-flight-deck-wod--carrier-aviation) · [Damage](../Damage/README.md)

## Why a Dedicated `SPEAR.AirOps` Pillar Is Needed

Carrier battle-group warfare is shaped by Wind-Over-Deck turns, sea-state deck limits, external-store drag/weight penalties, recovery fuel margins, and cyclic deck tempo. None of the sensor, weapon, or AI pillars owns flight-deck physics, aircraft aerodynamic store drag, carrier recovery envelopes, or sortie turnaround logistics.

## Verified Vanilla Baseline Audit (2026-12-24)

Checked directly against `.game-ref/Seapower-Scripts/Seapower/FlightDeck.cs`, `Aircraft.cs`, and `AircraftParameters.cs`:

- **What vanilla already simulates:** Physical elevators, launch/recovery points, taxi paths, holding patterns, landing queues, VTOL loadout filters, aerial refueling (`RefuelTask`, `AerialRefuelingEquipment`), total aircraft mass (`Mass = _emptyMass + _loadoutMass + _currentFuelMass`), mass-scaled fuel burn (`1 + _loadoutMass / _emptyMass` with Mach and altitude curves in `Aircraft.UpdateFuelConsumption`), and basic `BingoFuel` triggers.
- **Confirmed realism gaps:**
  1. **Sea-state & ship-list deck limits default to disabled:** `FlightDeck.cs:184, 278, 282` default `DefaultMaxHelicopterOperationsSeaState`, `_maxLandingSeaState`, and `_recoveryAssistMaxLandingSeaState` to **`12`**. Unless a ship INI explicitly overrides it, helicopters and jets launch and recover in hurricane seas, with no **RAST/Beartrap** distinction (SS 4–5 vs. SS 5–6 on small escorts) and no damaged-ship list lockout.
  2. **No Wind-Over-Deck (WOD) launch/recovery physics:** Real CATOBAR, STOBAR (ski-jump), and STOVL operations strictly require sufficient relative WOD (typically 25–30 kt for heavy launches/traps) and bounded crosswind — forcing carriers to turn into the wind (exposing them to submarines and disrupting escort screens) and capping ski-jump/STOVL takeoff weight when WOD is inadequate.
  3. **External stores add mass, not aerodynamic drag or Mach/G limits:** `AircraftParameters.ComputeDragPower()` (`AircraftParameters.cs:342-349`) computes drag solely from clean-airframe thrust/cruise/Mach parameters. Heavy bombs, AShMs, and drop tanks do not add parasitic drag, cap top speed/supercruise, or degrade sustained turn G *(even though `SPEAR.RCS` already enumerates every mounted store)*.
  4. **No Case I / II / III recovery, bolters, or "bring-back" trap-weight limits:** `Aircraft.cs:523-524` triggers `BingoFuel` near `0.1` remaining map range with clean deterministic traps. Missing: slower night/fog/overcast **Case III** IFR marshaling, **bolters / wave-offs** in rough seas or poor visibility (requiring reserve fuel or emergency tanker scrambles), and **max carrier bring-back weight** forcing jets to dump fuel or jettison unexpended heavy ordnance before trapping.
  5. **No cyclic carrier ops, deck spotting conflicts, or ordnance turnaround:** Missing real cyclic launch/recovery windows (fouled-deck conflicts between launch and recovery), realistic rearming/refueling/ordnance-buildup turnaround times (45–90+ min for heavy strikes), partial flight-deck damage (losing specific catapults or arresting wires), and aircrew sortie fatigue across multi-wave battles.

## Planned Scope & Cross-Pillar Boundaries

| Coupling | Responsibility |
| --- | --- |
| **`SPEAR.AirOps`** *(Pillar #13)* | Relative WOD & crosswind launch/recovery gates (CATOBAR, STOBAR ski-jump, STOVL, shipboard helos), realistic default sea-state & RAST/Beartrap pitch/roll limits, external-store parasitic drag & Mach/G caps, Case I/II/III recovery cadence, weather-driven bolters/wave-offs, carrier bring-back weight & jettison/fuel-dump rules, cyclic deck tempo, turnaround timers, and sortie fatigue. |
| **`SPEAR.RCS`** | Shares live external-store / pylon inventory so aerodynamic drag, mass, and RCS stay driven by one single source of truth. |
| **`SPEAR.Damage`** | Supplies ship list/trim, deck-fire obscuration, and catapult/arresting-wire/elevator battle-damage states that restrict or close flight decks. |
| **`SPEAR.AI`** | Executes carrier WOD turns, tanker/recovery-window planning, heavy-loadout jettison when jumped or overweight on trap, and Case III/divert decisions. |
| **`SPEAR.CIC`** | Reflects aircrew/deck-crew fatigue and foul-weather recovery tempo in crew workload and planning. |

## Realism & Compatibility Policy

- Enforce verified naval aviation & NATOPS flight-deck limits (WOD, crosswind, Case I/II/III, RAST sea-state envelopes, store drag, bring-back weight) without arcade bypasses.
- Zero `.ini` modifications to Vanilla or Workshop aircraft/carriers; derive flight-deck capabilities, RAST equipment, and store drag indices at runtime.
- Do not add cross-mod compatibility with *ExtendedGuidance*.

## `[stable]` AI Carrier & ATO Baseline Notes (2026-12-29, Issue #118)

Audited directly against `.game-ref/stable/Seapower-Scripts/` (`0.9.3-261216b+`):
- **Reused native APIs:** `FuelPlanning.CombatRadiusKm` (via `LoadoutSummary.GetCombatRadiusNmi` & `TryGetAircraftFuelPlanningData`), `AerialRefuelingEquipment.TryGetCompatibleSystem`, `AerialRefuelBudget.UnclaimedKg`, `TacticalDoctrine.AircraftFuelRange` (`AllowTankerReliance`), `FlightDeck._flightDeckTasksToPrioritise`, and `FlightDeck._aiPreparationData`.
- **Implemented (`SPEAR.AirOps` Wave 1A, merged PR #122, `e599c42`, `0.46.0.0`):**
  - Pure Unity-free contracts & math in `src/SPEAR.Core/`: `AirOpsDeckGate.cs` (forward seam for future wind/sea-state/cyclic gates), `AirOpsReachMath.cs` (0.85 tactical margin, 1-leg egress tanker cap ≤ 1.55×), `AirOpsStrikePlanMath.cs` (10 nmi `PointDefense` cutoff, 35 nmi `MediumAreaSam`, conservative unidentified warship doctrine, ARM-vs-SAM & 4-ship mass SEAD gate, AShM conservation, suicide scrub, 5–25 nmi adaptive clustering, dynamic cooldown tiers), `AirOpsCapAndAlertMath.cs` (global `_launchCount` counting, Alert-5 quota & replenishment discipline, AShM-only CAP bug fix, honest inbound kinematics, 2/4-ship section sizing).
  - Thin Harmony patches in `src/SPEAR.AirOps/Patches/`:
    - `AtoStrikePlanningPatch.cs`: AI-only `AI.CheckAirstrikeLaunch`, `Trigger.CreateAirStrike` scripted tagging + save/load persistence, `AirStrike.GetMaxAirDefenseRangeCoveringTargetNM` FoW fix, embarked tanker launch & `AllowTankerReliance`, `AssigningAircraft.onEnter` `SEAD` division sizing (`4` vs `HeavyAreaSam`), and `WaitForSupportStrike.onEnter` attaching `Type.Jam` support (`2×` EW aircraft when available) to standalone AI `SEAD` strikes against `Medium`/`Heavy` area SAM threats.
    - `CapAndAlertPatch.cs`: global `_launchCount` fix (skipping already-stationed `LaunchTask`s), honest `MaintainAirDefence`, Alert-5 reserve/preemption/readiness, 2-ship CAP/Intercept with paired carrier `Formation.Stations` keyed by `_pairedByLtp`, mirrored escort-CAP bypass.
    - `MultiShipLaunchPatch.cs`: cloned `LaunchTaskParameters` per task, `FlightDeck.IsRollingLaunch` 2/4-ship strike sections, and `AssembleAndDepart.onUpdate` prefix resolving multi-ship `Vic` wingman relative-waypoint deadlock.
  - Cross-pillar `SEAD` / `EW` fixes: `SeadAndEscortPatch.ReadStaticSamMaxRangeNm()` (shared by `EwStandoffAndAntiArmPatch` and `JammerAndStrikeFixesPatch`) reads `AmmunitionAmountDictionary.Keys` (static catalog names only, never live counts) so Mk41 VLS ships (`90 nmi` `RIM-66H`) don't fall back to `28 nmi`; `ComputeSeadLoiterDecision`/`ComputeSeadLeadStandoffNm` press in directly along live emitter-to-aircraft bearing to `0.88×ARM` (up to `600 s`) for viable marginal ARMs (`0.65×SAM <= ARM < SAM+4`), then shoot-and-scoot egress outside `SAM+4`; `EwRacetrackManager.IsInAirStrikeAssemblyOrTransition` prevents hijacking `Type.Jam` flights during assembly/transit; `ComputeEwStandoffDecision` caps nominal SOJ standoff to `WEZ + 36 nmi`.
  - Direct C# Alert-5 reserve guard in `src/SPEAR.AI/Patches/SeadAndEscortPatch.cs` (`LaunchAircraftEscortPostfix`).
  - QA probe: `AirOpsPlugin.GetQaSnapshotJson()` exposed as `get_airops_report`, plus `get_airops_details` and `trigger_airops_eval` in `tools/SPEAR.QA/AirOpsProbe.cs`.
- **Follow-up tracked for Wave 1B:**
  - **Issue #123:** repeated EW racetrack waypoint forcing, keeping paired EW orbit formation (`JammerAttack.onEnter` currently calls `_attackFormation.Disband()`), and multi-axis EW azimuth spread covering live parent strike / `SEAD` / escort bearings (plus `WaitForSupportStrike` scaling).
  - Threat-bearing CAP altitude reset: vanilla `AI.UpdateAirStations()` (`SetThreatBearingStationPosition`) resets odd CAP station target altitudes back to `15,000 ft` when threat bearing shifts later in a mission.
- **Pitfalls documented:**
  - `UnitFormation.AddUnit(lead)` disbands Lead's 2-ship `Vic` formation, clearing `wingman.IsFormationWingman` — wingman pairing must capture `Vic` members *before* calling `AddUnit(lead)` in `SetupCAPLaunch`/`SetupInterceptLaunch` and restore paired stations in `Spawn.onExit`.
  - `FlightDeck.SetThreatBearingStationPosition` alternates odd CAP stations down to `15,000 ft` — paired 2-ship sections must explicitly hold the same altitude with `~0.75 nmi` lateral offset.
  - `AirStrikeStates.Launch` mutates a single `LaunchTaskParameters` across multiple tasks — always clone per task.
  - `AirOpsStrikePlanMath.SelectStrikePlan` must return constant string literals (no interpolated strings) to keep hot evaluations at **0 B GC**.
