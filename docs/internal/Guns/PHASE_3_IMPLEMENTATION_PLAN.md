# Phase 3 · Track Quality, Observable Threat Assessment & CIWS Cueing (G5 / G6)

**Status — Implementation plan approved for `feat/guns-track-quality-and-ciws-cueing`.**
[Guns index](README.md) · [Roadmap](GUNS_ROADMAP.md) · [Discovery report](GUNS_DISCOVERY_AND_ANALYSIS.md) · [Source review](GUNS_SOURCE_REVIEW.md) · [Phase 1](CIWS_FIRING.md) · [Phase 2](DIRECTOR_OWNERSHIP.md) · [Issue #70](https://github.com/lynhan4530/SPEAR/issues/70)

## 1. Scope & Baseline Verification

Audited against Steam `[stable]` build `27444012` (`Seapower-Scripts.dll`, MVID `7da4c45c-2757-44ce-89cf-877006fe8545`), stock `systems/weapons.ini`, stock `vessels/*.ini`, and shipped `SPEAR.Guns` Phases 1–2 (`0.30.0.0`), `SPEAR.Radar`, `SPEAR.EW`, and `SPEAR.CEC`.

### Retained Native `[stable]` & SPEAR Behaviors (Do Not Duplicate)

| Mechanism | Verified Anchor | Decision |
| --- | --- | --- |
| Post-kill continuation while firing | `WeaponSystemCIWS.BeginOverkill` (`L2086`, `L2393`, `L2466`), `OverkillDuration=2.0` on `MK15`, `MK15_Blk1`, `AK630`, `AK230` | Retain native; never add a second universal kill-assessment delay. |
| Track-age settling & walk-on curves | `CiwsBallistics.PredictionBiasFactor` (`settleTime=3f / fc._gain`) & `FallOfShotNullFactor` (`ClosedLoop=25`, `Director=1.0`, `Manual=250 * spotFactor`) | Retain native formulas; supply honest local fire-control track age & visual walk-on eligibility. |
| Retarget & OODA / EW C2 delays | `StartReactionIfFreed` (`3 s` MK15, `5 s` AK630/AK230), `ReactionTime.Acquisition`, `SPEAR.EW` `C2AttackPatch.cs` | Retain native + EW; never double-charge OODA or C2 delays. |
| Live positional vs. stale / ESM-only tracks | `Vehicle.HasLiveTrack` (`Vehicle.cs:156`) + `SPEAR.Radar` `VehicleHasLiveTrackPatch` (`RadarTrackingPatch.cs:278`) | Reuse directly (`HasLiveTrack && !IsDormant.Value`). |
| Phase 1 accounting & Phase 2 director leases | `CiwsMountState`, `CiwsFlight`, `DirectorCoordinator`, `DirectorLease` | Keep intact; zero double-debit, zero phantom `_associatedTargets`, preserve detached arrival snapshots. |

### Confirmed Gaps Addressed by Phase 3

1. **Hidden seeker-intent omniscience (G5):** `WeaponSystemCIWS.AquireTarget` (`L718–736`), `CheckTarget` (`L1786–1804`), and auto-`ProcessEngageTask` (`L530–548`) read `weaponBase._seeker._strongestSensorEcho._objectBase` and `weaponBase.CurrentIntendedTargetObject`. Additionally, `ObjectBase.isDangerous` (`L3141–3156`) short-circuits `missile.CurrentTarget == target` into `_baseObject._threats` outside its ±30° geometric cone. Identical observable trajectories produce different CIWS decisions, and mid-burst chaff seduction aborts CIWS before the missile physically turns away.
2. **`UsesLocalPlotOnly` bypass & stale/ESM-only plot leakage (G5):** `WeaponSystemCIWS.AquireTarget` reads `_taskforce.PlottingTable.LocalVehicles` (`L748`) and `_taskforce.PlottingTable.Vehicles` (`L780`) directly, bypassing `ReactionTime.UsesLocalPlotOnly` (EW C2 isolation / datalink tier 0 / submerged cut-off). None of the CIWS loops check `Vehicle.HasLiveTrack` or `Vehicle.IsDormant.Value`.
3. **Shared cue treated as local fire-control track & blind `Manual` firing (G5):** Remote taskforce cues grant immediate `Director` or `Manual` fire-control accuracy; `Bass_Tilt`/`Drum_Tilt` never verify radar LOS/detection when assisting CIWS; `Manual` mounts check `CrewVisionBlocked` only for surface targets (`L790`) and fire blind at missiles/aircraft in pitch dark/fog; verified self-contained `MK15`/`MK15_Blk1` mounts have no `SensorSystem` record and go blind in ship EMCON despite carrying an integral Ku-band search/track dome (`AN/VPS-2`).
4. **Premature track settling & mode/loss carryover (G6 — CIWS portion):** `_trackStartTime` begins at `2× maxRange` even on cue-only contacts, and is not re-anchored when transitioning `Cued → LocalTrack`, recovering from a stale gap, or switching fire-control mode/director (`Manual ↔ Director`). `Manual` walk-on (`_roundsObservedAtTarget`) accumulates even without local visual observation.

---

## 2. Adversarial Logic-Trap Audit (10 Verified Safeguards)

| # | Logic Trap | Root Cause in `[stable]` / SPEAR | Mandatory Safeguard in Phase 3 |
| --- | --- | --- | --- |
| 1 | **Pop-up & weaving missiles dropped by naive 3D CPA** | Climbing pop-up missiles (e.g., `AGM-84C/D`) have `v.y > 0` at 1.5–2 km so 3D ray projects 300+ m overhead; weaving/turning missiles at 2.5–3.5 km have >150 m lateral offset. | Compute **horizontal (XZ) CPA** paired with 3D slant-range (`2× maxRange`) and vertical firing arc (`IsTargetInVerticalFiringArc`). Use range-scaled acquire radius $R_{\text{acq}}(r) = \max(L/2 + 75\text{ m},\ 150\text{ m},\ \min(350\text{ m},\ r \sin 8^\circ))$ and hold hysteresis $R_{\text{hold}} = 1.5 \times R_{\text{acq}}$ in `CheckTarget`. |
| 2 | **`ObjectBase.isDangerous` leaks `CurrentTarget` into `_threats`** | `ObjectBase.cs:3141` adds locked missiles at 30°–80° off-nose to `_threats` while excluding identical trajectories aimed at Ship B. | Leave `ObjectBase.isDangerous` / `_threats` untouched (zero blast radius on SAMs/chaff/AI/EW), and have ship CIWS `AquireTarget` scan the ship's authorized plot (`UsesLocalPlotOnly ? own : taskforce`) directly with pure observable CPA kinematics. |
| 3 | **`IsDetectableTarget_Conditional` misses `SPEAR.Radar` propagation & `createRadarEcho` allocates** | `Radar.IsDetectableTarget_Conditional` only checks altitude/LOS/horizon unless `RadarEvalScope` is pushed; `WeaponSystem.CheckTargetIsDetectableByRadar` runs full `SPEAR.Radar`/`RCS`/`EW` with zero ECS/coast side effects, but `createRadarEcho` allocates a `SensorEcho`. | Call `WeaponSystem.CheckTargetIsDetectableByRadar(ssr, target)` for leased external targeting radars, **throttled & cached per `(mount, target, director)` at `0.25 s`** (invalidated immediately on target/director/power change). |
| 4 | **Double-charging OODA / EW acquisition delay on `Cued → LocalTrack`** | `FireAtTarget` (`L2158`) checks `AcquisitionComplete(_trackStartTime)`. Resetting `_trackStartTime` on local lock would replay `ReactionTime.Acquisition` + `SPEAR.EW` `C2AttackPatch` a second time. | Keep `_trackStartTime` untouched for OODA `AcquisitionComplete`. Store `LocalTrackStartTime` separately in `CiwsTrackState` and inject `localTrackAge` **only** into `BuildBurstContext`'s `_sim._initialTrackAge`. |
| 5 | **Harmony `CheckedBody` transpiler collisions & private `BurstContext` boxing** | Phase 1/2 already transpile `OnFixedUpdate`, `FireAtTarget`, `ResolveFireTick`, `alignToTarget`, `InterceptAirTarget`; `BurstContext` is a `private struct` (postfix `ref object` would box/allocate). | Never stack a second transpiler on an already-transpiled method. Extend `AimPermission` (`FireAtTarget`) and `ArrivalGuards` (`ResolveFireTick`) in place. Add one clean 4-instruction zero-alloc transpiler on `BuildBurstContext` (`stfld _initialTrackAge`) and patch `AquireTarget`, `CheckTarget`, `HoldsCurrentEngagement`, `ProcessEngageTask` cleanly (none touched by Phase 1/2). |
| 6 | **Cue-only pre-slew triggering `BeginEngagement`, `StartFire`, or `StopEngage` thrash** | Setting `_currentClosestTarget` while `Cued` allows slewing (`alignToTarget`), but falling through to `BeginEngagement` / `StartFire` would shoot blind; dropping `Cued` in `CheckTarget` would thrash `Aquire → StopEngage` every tick and re-trigger `StartReactionIfFreed`. | Allow `Cued` mounts to hold `_currentClosestTarget` and call `alignToTarget` (physical pre-slew), while gating `BeginEngagement` and `StartFire` (and `CiwsMountState.Aligned`) on `State == LocalTrack`. `CheckTarget` keeps `Cued` alive while the shared cue stays live and within CPA/arc. |
| 7 | **Cue-only mount stealing shared `Bass_Tilt` from an imminent local threat** | On Tarantul/Udaloy, a `Cued` mount at 3.5 km could contest `Bass_Tilt` against a sibling mount with an in-range local threat at 1.2 km. | In `DirectorCoordinator`, allow a `Cued` mount to request an **idle** director (so `Bass_Tilt` can slew and attempt local lock), never displacing an active `LocalTrack` incumbent, and breaking simultaneous tie-breaks in favor of `LocalTrack` over `Cued` before falling back to canonical mount order. |
| 8 | **Phalanx Ku-band EMCON dome perf, friendly fire, terrain, & light-gun bleed** | Scanning `_listOfAllObjects` at 60 Hz is expensive; Oerlikons share `WeaponSystemCIWS`; friendly/neutral units and mountains must never be violated. | Restrict integral Ku-band dome strictly to verified self-contained `ClosedLoop` mounts (`_authoredFcMode == ClosedLoop`, no external `AssociatedSensors`, `_vwp._automatic == true`). Scan `ObjectsManager._listOfAllWeapons` (and `_listOfAllAircraftObjects` only if `AutoEngageRules.CiwsAllowedAgainst` permits) throttled at **`0.25 s` per ship**, using `UnitSensorCache.UnitsHaveRadarlLOS`, Ku-band RCS-scaled horizon/range, and firing arcs. Never touch `_baseObject.PlottingTable`. Own-side unspoofed missiles and non-hostile units are strictly excluded. |
| 9 | **Daylight `Manual` fallback vs. night/fog visual observation** | Relying solely on `Vehicle.IsObservedByVisual` could briefly lag a 1 Hz visual sweep when a close missile pops over the horizon in bright daylight; conversely, ignoring visual range lets `Manual` fire blind at night/fog. | Treat local visual observation as satisfied if **either** `_baseObject.PlottingTable.LocalVehicles` has a live `IsObservedByVisual` track **or** an operable visual/optical sensor on `_baseObject` passes `SensorSystemVisual.RangeReaches(target, distUnity)` (cached `0.25 s`). Gate `Manual` walk-on (`_roundsObservedAtTarget`) on this same visual observation flag. |
| 10 | **Air guns (`IsAirUnit`), land units, explicit player orders, & Phase 1 detached arrivals** | `WeaponSystemCIWS` also drives aircraft dogfight cannons and explicit player surface/air orders; detached arrivals must keep their launch-time `PriorAge` and `SnapshotFc`. | Bypass ship-CIWS CPA/cueing/integral-dome overrides when `_baseObject.IsAirUnit` or `!(_baseObject is Vessel)`. Never cancel explicit player/AI attack orders (`_executingEngageTask && !_autoEngageTask`) on CPA. Keep Phase 1's `DetachedArrival` (`PriorAge`, `Observed`, `HeldDraw`) and `DirectorCoordinator` `SnapshotFc` untouched. |

---

## 3. Architecture & Exact Implementation Plan

### A. Pure Domain Logic (`src/SPEAR.Guns/FireControl/`) — Zero Unity/Game Dependencies, Zero Allocations

1. **`ObservableThreatMath.cs`**
   - `EvaluateMissileThreat(shooterPos, shooterVel, targetPos, targetVel, hullHalfLengthM, maxRangeM, isCurrentlyHeld, out float cpaMeters, out float closingMs)`
   - Enforces:
     - Relative closing speed `closingMs > 10f` (m/s)
     - Inbound yaw-to-ship `<= 80°` (matching vanilla geometric cone ceiling, without any seeker-intent inspection)
     - Horizontal (XZ) CPA: $t_{\text{CPA}} = \max\left(0,\ -\frac{\mathbf{r}_{xz}\cdot\mathbf{v}_{xz}}{|\mathbf{v}_{xz}|^2}\right)$, $d_{\text{CPA}} = |\mathbf{r}_{xz} + \mathbf{v}_{xz} t_{\text{CPA}}|$
     - Acquire radius: $R_{\text{acq}} = \max(\text{hullHalfLengthM} + 75\text{ m},\ 150\text{ m},\ \min(350\text{ m},\ r_{\text{horiz}} \cdot \sin 8^\circ))$
     - Hold radius (hysteresis): $R_{\text{hold}} = 1.5 \times R_{\text{acq}}$
   - `ComputeIntegralDomeRangeM(baseMaxRangeM, targetRcsM2, rainAttenFactor, jammingFactor)`:
     - Ku-band `AN/VPS-2` reference: `~2.0 × maxRangeM` (e.g., ~3.7–4.0 km for standard `0.1 m²` ASM), scaling by $(RCS / 0.1)^{0.25}$ clamped `[0.35×, 1.35×]`, attenuated by heavy rain / Ku-band jamming (capped by `UnitSensorCache.UnitsHaveRadarlLOS` radar horizon).

2. **`CiwsTrackModel.cs`**
   - Enums:
     - `CiwsMountSensingClass`: `UnassistedOptical`, `ExternalRadarDirected`, `IntegralDomeClosedLoop`
     - `CiwsTrackStateKind`: `None`, `Cued`, `LocalTrack`
     - `CiwsTrackSource`: `None`, `SharedCue`, `IntegralDome`, `DirectorRadar`, `OwnVisual`, `OwnShipRadar`
   - `CiwsTrackLedger` (reusable per-mount state machine, zero allocations):
     - Tracks `CurrentTarget`, `State`, `Source`, `ActiveFcMode`, `ActiveDirector`, `LocalTrackStartTime`, `LastCpaMeters`, `CanObserveWalkOn`.
     - `Update(...)` handles transitions:
       - `None / Cued → LocalTrack`: anchors `LocalTrackStartTime = now`.
       - `LocalTrack → Cued` (e.g., `Bass_Tilt` turns OFF at night while escort cue remains) or `→ None` (track goes stale): clears `LocalTrackStartTime` so subsequent reacquisition starts fresh at `0 s`.
       - Target change (`A → B`): clears & re-anchors when `B` reaches `LocalTrack`.
       - Mode or director change while `LocalTrack` (`Manual ↔ Director`, or `Director A → Director B`): re-anchors `LocalTrackStartTime = now` and flags `ResetWalkOn = true` when observation regime changes incompatibly.
     - `GetEffectiveTrackAge(target, now, fallbackAge)`: returns `(float)(now - LocalTrackStartTime)` if `State == LocalTrack && ReferenceEquals(target, CurrentTarget)`, `0f` if `Cued`, or `fallbackAge` for non-vessel / air-gun mounts.

### B. Runtime Coordinator (`src/SPEAR.Guns/Runtime/CiwsTrackCoordinator.cs`)

- `ConditionalWeakTable<WeaponSystemCIWS, CiwsTrackRuntime>` + `ConditionalWeakTable<ObjectBase, ShipDomeScanCache>` (zero fleet polling, zero per-tick allocations).
- **Mount classification** (cached once per mount):
  - `IntegralDomeClosedLoop`: `_baseObject is Vessel && authoredFcMode == FireControlMode.ClosedLoop && no associated sensors && _vwp._automatic && _missileInterceptChance > 0f`.
  - `ExternalRadarDirected`: `_baseObject is Vessel && has at least one SensorSystemRadar with RadarType.Targeting in _vwp._associatedSensors`.
  - `UnassistedOptical`: all other vessel CIWS mounts (`Oerlikon_20mm`, MGs, optical-only mounts — NEVER given an integral radar).
- **Plot & sensor helpers** (all read-only, throttled at `0.25 s` where calling game radar/visual checks):
  - `HasLiveOwnTrack(ship, target, out bool isVisual)` — checks `ship.PlottingTable.LocalVehicles`: requires `veh != null && veh.HasLiveTrack && !veh.IsDormant.Value`.
  - `HasLiveSharedCue(ship, target)` — returns `false` if `ReactionTime.UsesLocalPlotOnly(ship)`; otherwise checks `ship._taskforce.PlottingTable.LocalVehicles` for `veh != null && veh.HasLiveTrack && !veh.IsDormant.Value`.
  - `HasLocalVisualObservation(ship, target, distUnity)` — checks `localVeh.IsObservedByVisual` OR cached `0.25 s` `SensorSystemVisual.RangeReaches(target, distUnity)` on operable visual/optical sensors.
  - `CanLeasedDirectorDetect(ciws, radar, target)` — cached `0.25 s` call to `ciws.CheckTargetIsDetectableByRadar(radar, target)` (runs full `SPEAR.Radar` + `SPEAR.RCS` + `SPEAR.EW` jamming + horizon/LOS with zero ECS/coast side effects!).
  - `TryScanIntegralDome(ciws, ...)` — per-ship `0.25 s` cache over `ObjectsManager._listOfAllWeapons` (plus `_listOfAllAircraftObjects` when weapons-free / `AutoEngageRules.CiwsAllowedAgainst`), filtering hostile/spoofed, non-destroyed, firing-arc, CPA, `UnitSensorCache.UnitsHaveRadarlLOS`, and `ComputeIntegralDomeRangeM`.
- **QA telemetry snapshot:** exposes `TryGetTrackSnapshot(WeaponSystemCIWS, out CiwsTrackSnapshot)` for `tools/SPEAR.QA/GunsProbe.cs`.

### C. Harmony Integration (`src/SPEAR.Guns/Patches/`)

1. **`TrackAndCuePatches.cs`** (new file — all targets untouched by Phase 1/2):
   - `WeaponSystemCIWS.AquireTarget` (`Prefix` for vessel mounts — returns `false` for vessels, delegates air/land units to native `true`):
     - Unified, allocation-free candidate selection over:
       1. Inbound hostile/spoofed missiles & guided bombs on authorized plot (`UsesLocalPlotOnly` respected, `HasLiveTrack && !IsDormant`) + integral Ku-band dome candidates (for `IntegralDomeClosedLoop` only), evaluated strictly via `ObservableThreatMath` (ZERO reads of `_strongestSensorEcho` or `CurrentIntendedTargetObject`).
       2. `_advancedCiws` extra targets (bombs/unguided rockets) on authorized plot (`UsesLocalPlotOnly` + `HasLiveTrack && !IsDormant`).
       3. Weapons-free / `AutoEngageRules.CiwsAllowedAgainst` aircraft & surface targets on authorized plot (`UsesLocalPlotOnly` + `HasLiveTrack && !IsDormant`; surface preserves `CrewVisionBlocked`).
     - Preserves `HoldsCurrentEngagement`, time-compression clamp (`Globals._gunsTCLimit`), `StartReactionIfFreed`, `_trackStartTime` (for OODA `AcquisitionComplete`), and `StopEngage()` cleanup.
     - Updates `CiwsTrackCoordinator` with current `Cued` vs `LocalTrack` resolution.
   - `WeaponSystemCIWS.CheckTarget` (`Prefix` for vessel mounts):
     - Enforces destruction/submerged check, firing arcs, observable CPA hold (with hysteresis `R_hold`) for missiles/guided bombs (zero hidden seeker reads!), and live-track/cue validity (drops cleanly when track goes stale/dormant; stays stably `Cued` without thrashing when shared cue remains live).
     - Preserves explicit player/AI attack orders (`_executingEngageTask && !_autoEngageTask`) from CPA cancellation.
   - `WeaponSystemCIWS.HoldsCurrentEngagement` (`Prefix` for vessel mounts):
     - Replaces `_baseObject._threats.Contains` with observable live-track + CPA hold check so an active engagement isn't broken by hidden seeker changes or held on a stale/dormant ghost.
   - `WeaponSystemCIWS.ProcessEngageTask` (`Prefix` or targeted check when `_autoEngageTask == true` on vessel mounts):
     - Replaces the auto-engage hidden seeker check (`L530–548`) with observable CPA + live-track check while leaving manual explicit orders (`!_autoEngageTask`) untouched.
   - `WeaponSystemCIWS.BuildBurstContext` (`Transpiler` — single 4-instruction edit via `CheckedBody` at `stfld _initialTrackAge`):
     - Passes computed track age through `CiwsTrackCoordinator.ResolveLocalTrackAge(this, target, rawAge)`. (Note: `DetachedArrival` still overrides with `PriorAge` in `ResolveFireTick` for already-in-flight rounds!)

2. **Surgical Extensions to Existing Phase 1/2 Files (No Duplicate Transpilers):**
   - `src/SPEAR.Guns/Patches/FiringLoop.cs` (`AimPermission` on `FireAtTarget`):
     - Right before `BeginEngagement` / `StartFire`, allow `alignToTarget` to physically pre-slew while `Cued`, and gate `BeginEngagement` + `CiwsMountState.Aligned` / `StartFire` on `CiwsTrackCoordinator.CanFireOnTarget(this)`.
   - `src/SPEAR.Guns/Patches/ArrivalGuards.cs` (`ResolveFireTick`):
     - Gate `_roundsObservedAtTarget` increment when `fc.IsManual` on `CiwsTrackCoordinator.CanObserveManualWalkOn(this, burstTarget)` (no blind night/fog tracer spotting).
   - `src/SPEAR.Guns/Runtime/DirectorCoordinator.cs` & `FireControl/DirectorLease.cs`:
     - Add `bool isLocalTrack` priority hint to simultaneous idle CIWS arbitration so an active `LocalTrack` mount beats a `Cued`-only sibling on the same tick before falling back to canonical mount order.
     - Expose read-only `GetActiveCiwsDirector(WeaponSystemCIWS)` so `CiwsTrackCoordinator` can verify `CheckTargetIsDetectableByRadar` on the leased radar without duplicating lease state.
   - `src/SPEAR.Guns/Patches/MountLifecycle.cs` & `src/SPEAR.Guns/GunsPlugin.cs`:
     - Verify bindings on startup, clear `CiwsTrackCoordinator` on `LoadStateFromFile` and `Shutdown()`.
   - `tools/SPEAR.QA/GunsProbe.cs`:
     - Add read-only fields per CIWS mount: `sensingClass`, `trackState`, `trackSource`, `localTrackAge`, `cpaMeters`, `hasLiveOwnTrack`, `hasLiveSharedCue`, `canObserveWalkOn`.

---

## 4. Comprehensive Test Matrix (Offline + Live QA + Edge Cases)

### Part 1 · Offline Unit & State-Machine Tests (`tests/SPEAR.Guns.Tests/TrackAndCueTests.cs`)

| ID | Category | Test Case & Edge Condition | Pass Criterion |
| --- | --- | --- | --- |
| **U01** | Observable CPA | Direct head-on missile (0 m CPA, 300 m/s closing) | Qualified (`acquire == true`, `hold == true`, `cpa ≈ 0 m`). |
| **U02** | Observable CPA | Beam-passing missile aimed at another ship (600 m CPA at 2 km) | Rejected (`acquire == false`, `hold == false`). |
| **U03** | Observable CPA | Receding / already-passed missile (`closing <= 0 m/s`) | Rejected immediately (`acquire == false`, `hold == false`). |
| **U04** | Observable CPA | **Edge: Pop-up Harpoon climbing (`+25°` pitch, `v.y > 0`) at 1.5 km** | Qualified via horizontal XZ CPA (`≈ 0 m`); NOT dropped by 3D altitude overshoot. |
| **U05** | Observable CPA | **Edge: Weaving / turning sea-skimmer (`6°` off-nose at 3.0 km, ~313 m lateral)** | Qualified within range-scaled `R_acq(3000 m) = 350 m`; rejected at `600 m` CPA. |
| **U06** | Observable CPA | **Edge: Hysteresis boundary (`d_CPA` oscillating 160–200 m around `R_acq = 150 m`)** | Not newly acquired at 180 m, but once held (`R_hold = 225 m`) does NOT flicker/abort until `> 225 m`. |
| **U07** | Observable CPA | **Edge: Ship moving at 30 kts crossing perpendicular to missile** | Uses **relative velocity** `v_target - v_shooter` (missile aimed at ship's future position has `CPA ≈ 0` relative to moving ship, whereas missile aimed at ship's *current* tail passes astern). |
| **U08** | Observable CPA | **Edge: Large hull (`CVN`, `halfLength = 166 m`) vs. small corvette (`Tarantul`, `halfLength = 28 m`)** | `R_acq` scales to `241 m` on CVN vs. `150 m` floor on Tarantul. |
| **U09** | Track State Machine | `None → Cued → LocalTrack` lifecycle | `Cued` allows slew, `CanFire == false`, `localTrackAge == 0`; `LocalTrack` anchors `LocalTrackStartTime`, `CanFire == true`, `localTrackAge` advances monotonically. |
| **U10** | Track State Machine | **Edge: Stale gap (`LocalTrack → None → LocalTrack` on same target A)** | Re-anchors `LocalTrackStartTime = now` (no carryover of pre-loss settled track age). |
| **U11** | Track State Machine | **Edge: Mode switch (`Manual ↔ Director`) & director swap (`Dir1 → Dir2`)** | Re-anchors `LocalTrackStartTime = now`; flags walk-on reset when leaving `Manual` or losing visual observation. |
| **U12** | Track State Machine | **Edge: `LocalTrack → Cued` (e.g. `Bass_Tilt` OFF at night while escort cue remains)** | Drops firing permission cleanly without thrashing `None → Cued`, resets `LocalTrackStartTime`, keeps slew active. |
| **U13** | Ku-Band Dome Math | Standard ASM (`0.1 m²`) vs. stealth VLO missile (`0.005 m²`) vs. heavy rain / jamming | VLO missile & heavy rain/jamming proportionally shrink detection range; floor/ceiling clamps respected. |
| **U14** | Allocation Benchmark | 10,000 cycles of `ObservableThreatMath` + `CiwsTrackLedger` | **0 B allocated** steady-state. |

### Part 2 · Offline Isolated Harmony Detour & Regression Tests (`tests/SPEAR.Guns.Tests/`)

| ID | Category | Test Case & Edge Condition | Pass Criterion |
| --- | --- | --- | --- |
| **H01** | Hidden-Intent Invariance | Two kinematically identical hostile missiles: `M1.CurrentIntendedTargetObject = ShipA` + `_strongestSensorEcho = ShipA` vs. `M2.CurrentIntendedTargetObject = ShipB` + `_strongestSensorEcho = ChaffCloud` | Exact identical `AquireTarget`, `CheckTarget`, `HoldsCurrentEngagement`, and `ProcessEngageTask(_autoEngageTask=true)` outcomes. |
| **H02** | Friendly-Fire Safety | Own-side outbound SAM (`_wasSpoofed == false`) vs. spoofed rogue friendly missile (`_wasSpoofed == true`, inbound CPA 0 m) | Unspoofed friendly missile is NEVER acquired; spoofed rogue missile on collision course IS engaged. |
| **H03** | Plot Freshness | Dormant contact (`IsDormant = true`), stale coasting contact (`HasLiveTrack = false`), ESM-only bearing contact (`HasLiveTrack = false`) | Rejected across all 3 `AquireTarget` loops (`missiles`, `_advancedCiws`, weapons-free `Vehicles`) and dropped by `CheckTarget`. |
| **H04** | `UsesLocalPlotOnly` | `UsesLocalPlotOnly == true` (EW C2 isolation / datalink tier 0) with target only on `_taskforce.PlottingTable` | All 3 `AquireTarget` loops ignore `_taskforce.PlottingTable`; local tracks remain active. |
| **H05** | Phase 2 Arbitration Priority | Simultaneous idle request on 1-ch `Bass_Tilt`: `WS10` (`Cued`, 3.5 km) vs. `WS11` (`LocalTrack`, 1.2 km) | `WS11` wins `Bass_Tilt` regardless of update order; if `WS11` is idle, `WS10` may claim `Bass_Tilt` to acquire lock. |
| **H06** | OODA Non-Duplication | `Cued` for 3 s, then upgrades `Cued → LocalTrack` | `_trackStartTime` untouched (no second `AcquisitionComplete` wait); `_sim._initialTrackAge` starts at `0 s` in `BuildBurstContext`. |
| **H07** | Explicit Order Preservation | Explicit player attack order (`_executingEngageTask == true, _autoEngageTask == false`) on stationary patrol boat / crossing helicopter | NOT cancelled by missile CPA logic. |
| **H08** | Air-Gun Isolation | Aircraft rotary cannon (`_baseObject.IsAirUnit == true`) | Completely bypasses ship-CIWS Phase 3 patches; native `GunsightTrackAge` preserved. |
| **H09** | Phase 1 & 2 Coexistence | Detached in-flight arrival on target A after switch to B + save/load (`LoadStateFromFile`) + `CheckedBody` IL mutation checks | `PriorAge` & `SnapshotFc` preserved; `LoadStateFromFile` clears `CiwsTrackState`; all transpilers reject mutated IL and roll back cleanly. |

### Part 3 · Live In-Game QA Matrix (Steam `[stable]` + `get_guns_report`)

| ID | Scenario & Platform | Condition / Edge Case | Verified Live Observable |
| --- | --- | --- | --- |
| **F01** | Hidden-intent invariance (`Ticonderoga` + escort, 2× `SS-N-19`/`Harpoon`) | Missile aimed at rear escort flying straight over `Ticonderoga`, plus chaff seduction mid-burst | `Ticonderoga` CIWS acquires & continues firing until missile visibly turns outside `R_hold` (zero premature abort on chaff echo flip). |
| **F02** | Passing non-threat separation (`Ticonderoga` + escort 600 m abeam) | Missile aimed at escort 600 m abeam (`CPA ≈ 600 m`) | `Ticonderoga` CIWS ignores passing missile; does not waste ammo or steal director. |
| **F03** | Pop-up missile (`AGM-84C/D` pop-up vs `Udaloy` / `Ticonderoga`) | Terminal pop-up climb + dive | CIWS holds continuous `LocalTrack` through the entire pop-up climb and dive without dropping lock. |
| **F04** | Shared cue vs. local director (`Udaloy` AK-630 + escort AEW, search radars OFF) | **(a)** `Bass_Tilt` ON: escort cues target at 3.5 km; **(b)** `Bass_Tilt` OFF in pitch-dark night/fog | **(a)** `trackState: Cued` → slews → upgrades `LocalTrack (DirectorRadar)` when `Bass_Tilt` detects (`localTrackAge` starts at 0); **(b)** Stays `Cued`, zero blind rounds fired until visual range. |
| **F05** | Daylight `Manual` fallback (`Udaloy` AK-630, `Bass_Tilt` OFF, clear noon) | Clear daylight missile/aircraft approach | Acquires `LocalTrack (OwnVisual)` in `Manual 0.45`, fires and earns visual walk-on. |
| **F06** | Phalanx EMCON autonomy (`Ticonderoga` `MK15`, all ship radars OFF, night/fog) | Sea-skimming missile approaching in pitch dark with ship radars OFF | `MK15` acquires `LocalTrack (IntegralDome)` inside Ku-band horizon/range and intercepts; ship's `PlottingTable` and `MK45` guns do NOT receive a phantom contact. |
| **F07** | Negative control — light gun (`rn_ddg_bristol` `Oerlikon_20mm`, night/fog) | Ship radars OFF + remote escort cue in night/fog | `sensingClass: UnassistedOptical`; never gains autonomous radar; does not fire blind at night. |
| **F08** | Stale contact & restore (`Udaloy` search radar toggled OFF → wait for dormancy → ON) | Target goes dormant (`HasLiveTrack == false`), then re-detected | Engagement stops cleanly on stale loss; on radar restore `localTrackAge` restarts at `0.0 s`. |
| **F09** | EW C2 isolation (`SPEAR.EW` C2 attack `UsesLocalPlotOnly == true` + escort) | Escort tracks aircraft/missile while target ship is C2-isolated | Target ship CIWS ignores escort shared cue; local sensing still operates normally with zero doubled EW delay. |
| **F10** | Phase 2 split mode switch (`Tarantul` / `Udaloy` 1-ch `Bass_Tilt` recovery) | Denied mount transitions `Manual → Director` (and `Director → Manual` when radar turned OFF) | `localTrackAge` resets cleanly on transition; Phase 1 ammo counts and Phase 2 leases stay exact (`0` errors, save/load clean). |

---

## 5. Delivery Sequence

1. **Step 1 (Pure Core + Unit Tests):** Implement `ObservableThreatMath.cs`, `CiwsTrackModel.cs`, and `U01–U14` in `TrackAndCueTests.cs`; verify 0 B steady-state allocations.
2. **Step 2 (Runtime Coordinator & Phase 2 Priority Seam):** Implement `CiwsTrackCoordinator.cs`, extend `DirectorLease`/`DirectorCoordinator` (`LocalTrack` priority hint + read-only active director query), and wire `GunsPlugin.cs` + `MountLifecycle.cs`.
3. **Step 3 (Harmony Patches & Isolated Detours):** Implement `TrackAndCuePatches.cs`, extend `AimPermission` (`FiringLoop.cs`) and `ArrivalGuards.cs`, and add `H01–H09` + IL mutation checks to `SPEAR.Guns.Tests`.
4. **Step 4 (QA Telemetry & Offline Suite):** Extend `tools/SPEAR.QA/GunsProbe.cs` with Phase 3 track/cue fields; run `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release` and full `.\scripts\test-offline.ps1`.
5. **Step 5 (Live QA & PR):** Build package (`.\scripts\build-package.ps1`), run `F01–F10` live on Steam `[stable]` via `seapower-qa`, record results, push branch, and open PR referencing `Closes #70` (holding merge until manual QA sign-off).
