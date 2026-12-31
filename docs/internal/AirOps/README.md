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
- **Implemented (`SPEAR.AirOps` Wave 1B, `0.48.0.0`, closes `#123`):**
  - **Pure math (`src/SPEAR.Core/`):**
    - `AirOpsTotAndMarshalMath.cs`: operational difficulty cadence (`Difficulty 4→120 s`, `3→210 s`, `2→300 s`, `1→390 s`, `0→480 s`), dynamic `WaitForSupportStrike` timeout (`180–1200 s` scaled by aggregated ground crews / launch points / elevators and `FlightDeckTimingsMode`; `>= 10x` clamps to `180 s`), `±35–60°` flank bearing spread (`1→0°`, `2→±45°`, `3→-50/0/+50°`, `4→-55/-35/+35/+55°`, `5+→±[35°, 60°]`), element schedule offsets (`Jam` `TOT − 210 s`, `SEAD` `TOT − 150 s`, `MainStrike`/`Escort`/`Tanker` `TOT`, `300 s` deck-release advance window), spotted deck barrier decision rules (abort priority + small-deck parking / urgent-recovery flush), real-fuel marshal bailout (`5%` departure floor + anti-suicide support-failure abort vs `Missile` `>= 2` early push), outbound refuel split, and 1-vs-2 tanker gating (`CanPushLoneTankerForward`).
    - `AiSupportAndStrikeMath.cs`: EW support scaling (`ComputeDesiredEwSupportCount`), axis pairing layout (`1→1`, `2→1×2` or `2×1` on multi-axis/`HeavyAreaSam`, `3→2+1`, `4+→2+2` paired), circular-mean friendly-span bearing math (`ComputeFriendlySpanAxisBearings`, North wrap `350°..10°`, clamped `[30°, 140°]`, `±35°` collinear/single/antipodal fallback), and racetrack hysteresis (`ShouldKeepExistingEwRacetrack`, `12 nmi` center / `18°` bearing drift, fail-closed on RWR lock/WEZ intrusion).
    - `AiEfficiencyMath.cs`: zero-GC immutable `AiEfficiencyCounters` + 5-axis scoring (`Responsiveness`, `Stability`, `Economy`, `Coordination`, `Survival`, equal `20%` weights, unobserved axes return `-1f` and are excluded from re-normalized `Overall`, non-finite `TotErrorSecSum` guard).
  - **Multi-base CSG packaging, deck barrier & real marshaling fuel (`src/SPEAR.AirOps/`):**
    - `AirOpsAtoCoordinator.cs`: clusters `PlottingTable.LocalVehicles` (`<= 25 nmi`), enforces `2–8 min` difficulty cadence per newly detected cluster, pools capabilities across all operational friendly carriers/airbases within `1200 s` ready+transit delta, locks one shared package TOT, assigns sibling `±35–60°` flank axes, allocates 1-vs-2 tankers (holding a lone tanker aft if any CAP/recovery aircraft is near joker), and pre-tags sibling `AirStrike` wings before `init()`.
    - `AirOpsRuntimeState.cs`: package registry (`AtoPackageState`), `0`-based `AirStrike._id` support (`_id >= 0 && (_id > 0 || _ownTaskforce != null)`), save/load reconciliation (`NeedsSaveLoadReset`, `SyncMissionClockWithoutReset`), held `PendingLaunchTask` index (`_heldTasksByStrikeId`, `_heldStrikeIdsByAirbaseUid`), and sibling-safe `HasOtherActiveSiblingWing`.
    - `CsgPackageAndTotPatch.cs`: dynamic `180–1200 s` `WaitForSupportStrike` timeout (both ATO and scripted strikes), ATO package-lead-only `Jam`/`SEAD` spawning, `4 s` throttled per-element spotted deck barrier (`FlightDeck.OnUpdate`), `Spawn.onExit` clearing `_unlimitedFuel = false` strictly for ATO strikes (scripted `Trigger.CreateAirStrike` keeps `_unlimitedFuel = true`), marshal hold/early-push/abort delegated from `MultiShipLaunchPatch.AssembleAndDepartOnUpdatePrefix`, outbound `RefuelTask` rendezvous leg (latching `NearTankerStartSec`/`StartedAnyRefuel` only on arrival within `10 nmi` or contact/transfer), and 6-arg `RecordPackageTotSample`.
    - `AtoStrikePlanningPatch.cs` & `CapAndAlertPatch.cs`: save/load persistence (`AirOpsPackageId`, `AirOpsLockedTot`, `AirOpsDeckRelease`, `AirOpsPushTime`, `AirOpsMaxHoldDeadline`, `AirOpsDeckReleased`, `AirOpsNeedsOutboundRefuel`, `AirOpsSamTier`, `AirOpsBearingOffset`), `LoadTaskforceDataPrefix` / `LoadSensorAndFlightDeckDataPostfix` cleanup and orphan release, sibling-safe `AirStrike.Finish`, and operational cadence on CAP posture changes (bypassed immediately on inbound missiles or close hostile air).
  - **Single-authority EW racetrack & paired multi-axis jamming (`#123`, `src/SPEAR.AI/Patches/`, `src/SPEAR.EW/State/`):**
    - `JammerAndStrikeFixesPatch.cs` & `EwRacetrackManager.cs`: preserves paired `UnitFormation` groups via `KeepPairedAxisFormation` (no blind `Disband()`), prevents Axis 1 entry race, fixes paired leader-loss promotion & `ReturnToFormation` safety guards, enforces hysteresis against repeated `EwRT_WP1..4` rebuilding, and spreads axes across live own-side friendly bearings (zero FoW leak).
    - `AewAndTankerSupportPatch.cs`: coordinates aft CAP tanker auto-launch with `SPEAR.AirOps` forward strike tankers (fixing same-carrier 2-tanker counting via `vtob.Numbers`/`sq.Numbers` and recalling finished forward tankers aft).
  - **Read-only AI Efficiency Telemetry (`src/SPEAR.Game/AiEfficiencyTelemetry.cs`, `SpearPlugin.cs`):**
    - Config: `[AI] EnableEfficiencyTelemetry = true`, `[AI] LogAiDecisions = true`.
    - Logs discrete `[AI-DECISION][T=HH:MM:SS][TF][Actor][Domain] CODE (latency / target @ Diff=N) | Reason: ...` events and mission-end `[AI-EFFICIENCY]` scorecards on scene unload, shutdown, or clock rewind; stores `64` recent decisions per taskforce and exposes `AiEfficiencyTelemetry.GetReportJson()`.
  - **Forensic audit hardening (`0.48.0.0`):**
    - Added `CsgPackageAndTotPatch.Reset()` and `CapAndAlertPatch.Reset()` invoked from `AirOpsPlugin.OnSceneUnloaded`, `AirOpsPlugin.Shutdown`, and `AtoStrikePlanningPatch.LoadTaskforceDataPrefix` so `0`-based strike IDs and throttle timestamps never leak across reloads or quick-loads.
    - Replaced remaining live enemy ammo checks (`kv.Value < 1`) in `AtoStrikePlanningPatch.ReadMaxAirDefenseRangeNM` and `AirOpsAtoCoordinator.ReadUnitSamMaxRangeNm` with `SeadAndEscortPatch.ReadStaticSamMaxRangeNm` (static catalog keys only — zero hidden VLS count peeks).
- **Still open / later waves:**
  - Threat-bearing CAP altitude reset: vanilla `AI.UpdateAirStations()` (`SetThreatBearingStationPosition`) resets odd CAP station target altitudes back to `15,000 ft` when threat bearing shifts later in a mission.
  - Deck physics wave (WOD, crosswind, sea-state/RAST defaults, store drag, Case I/II/III, bolters, bring-back weight).
- **Pitfalls documented:**
  - `UnitFormation.AddUnit(lead)` disbands Lead's 2-ship `Vic` formation, clearing `wingman.IsFormationWingman` — wingman pairing must capture `Vic` members *before* calling `AddUnit(lead)` in `SetupCAPLaunch`/`SetupInterceptLaunch` and restore paired stations in `Spawn.onExit`.
  - `FlightDeck.SetThreatBearingStationPosition` alternates odd CAP stations down to `15,000 ft` — paired 2-ship sections must explicitly hold the same altitude with `~0.75 nmi` lateral offset.
  - `AirStrikeStates.Launch` mutates a single `LaunchTaskParameters` across multiple tasks — always clone per task.
  - `Globals._airStrikeUID` starts at **`0`**: never gate runtime strike lookups with `strike._id > 0` — always use `AirOpsRuntimeState.HasValidStrikeId(strike)` (`_id >= 0 && (_id > 0 || _ownTaskforce != null)`).
  - `FlightDeck.abortLaunchTask` searches only `FlightDeckTasks` (not `_flightDeckTasksToAdd`): tail-aborted or finished strikes must remain tracked in `_heldTasksByStrikeId` / `_abortedTailStrikeIds` until drained so queued tasks are aborted instead of released by the orphan check.
  - `OutboundRefuelTrack.NearTankerStartSec` and `StartedAnyRefuel` must latch strictly on arrival within `10 nmi` or active contact/transfer (never when issuing a distant transit `Order.Type.Refuel`).
  - Always invoke the 6-arg `AiEfficiencyTelemetry.RecordPackageTotSample(..., hasSeadElement, ..., hasJamElement, ...)` overload so packages without SEAD or Jam are not scored as failed compliance.
  - `AirOpsStrikePlanMath.SelectStrikePlan` must return constant string literals (no interpolated strings) to keep hot evaluations at **0 B GC**.
