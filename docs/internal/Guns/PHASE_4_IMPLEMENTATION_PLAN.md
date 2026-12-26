# Phase 4 · Naval Gunnery Observation Conditions & Ready-Load Feed Audit (G6–G7) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Enforce physically honest naval gunnery observation conditions (radar detection/LOS/role, visual/NV/IR range + weather + terrain LOS, doctrinally bounded third-party spotting, mid-flight radar-loss splash deferral, and the short-range spotting-gate starvation fix) and implement verified continuous lower-hoist ready-drum replenishment strictly for unmodified stock `MK45` while retaining native batch cycles for `MK75`, multi-barrel feeds, and Workshop guns.

**Architecture:** Pure, zero-allocation domain models (`GunObservationModel.cs`, `GunFeedReplenisher.cs`, expanded 256-slot `GunSplashLedger.cs`) live in `src/SPEAR.Guns/FireControl/`. Runtime coordination extends `DirectorCoordinator.cs` with cached (`0.25 s` / `0.5 s`) radar/visual/spotter observation queries and adds `GunFeedCoordinator.cs` for `ConditionalWeakTable`-backed `MK45` hoist ticks. Harmony patches extend existing `GunRecordSplashPatch` and `GunFixedUpdateDirectorPatch` in place (zero stacked transpilers), add one clean transpiler on `SensorSystem.OnUpdate`, and add low-risk prefixes on `WeaponSystemGun.NeedsSpottingFire`, `WeaponSystem.StartReload`, and `WeaponSystem.CanForceReload`.

**Tech Stack:** C# (.NET Standard 2.1 / .NET Framework 4.8 test host), Unity 2022.3 Mono, BepInEx 5.4.21, Harmony 2.2 (`CheckedBody` IL guards), `SPEAR.Guns` standalone offline test suite (`tests/SPEAR.Guns.Tests`), read-only `SPEAR.QA` probe (`tools/SPEAR.QA/GunsProbe.cs`).

**Spec:** [GUNS_ROADMAP.md](GUNS_ROADMAP.md) (Phase 4 · G6–G7), [GUNS_SOURCE_REVIEW.md](GUNS_SOURCE_REVIEW.md) (§G6, §G7), [DIRECTOR_OWNERSHIP.md](DIRECTOR_OWNERSHIP.md), [TRACK_QUALITY_AND_CUEING.md](TRACK_QUALITY_AND_CUEING.md), [Issue #71](https://github.com/lynhan4530/SPEAR/issues/71).

---

## Global Constraints

- **Zero cross-pillar project references:** `src/SPEAR.Guns/` must compile standalone with zero assembly references to `SPEAR.Core`, `SPEAR.Radar`, `SPEAR.EW`, or `SPEAR.CEC` (`tests/SPEAR.Guns.Tests` compiles it standalone). Consume `SPEAR.Radar`/`RCS`/`EW` strictly via `WeaponSystem.CheckTargetIsDetectableByRadar`, `ReactionTime.UsesLocalPlotOnly`, `SensorSystemVisual.RangeReaches`, and `UnitSensorCache.UnitsHaveDirectlLOS`.
- **Domain naming only:** Never use `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# identifiers, config keys, log tags, or UI labels (enforced by `.\scripts\test-offline.ps1`).
- **Zero steady-state allocations & no hot-loop raycasts:** All per-frame/per-tick paths must stay main-thread, allocation-free (`0 B`), with no LINQ, no closures, and radar/visual/spotter checks throttled and cached (`0.25 s` own sensors, `0.5 s` friendly spotters).
- **Single transpiler owner per game method:** Never stack a second transpiler on an already-transpiled method (`WeaponSystemGun.OnUpdate`, `WeaponSystemGun.fire`). Extend existing transpilers in place in descending IL index order, with `CheckedBody` mutation-rejection tests.
- **No ExtendedGuidance integration, no stock INI edits, no blanket gun-rate overrides:** Unknown and Workshop fits retain authored behavior unless qualified by verified physical parameters.
- **Target game build:** Steam `[stable]` `Seapower-Scripts.dll` (MVID `7da4c45c-2757-44ce-89cf-877006fe8545`).

---

## 1. Historical & Engineering Realism Audit

### G6 · Friendly / Third-Party Spotting for Indirect Naval Gunfire

Contrary to the intuition that third-party gunfire spotting is limited to modern anti-pirate/anti-USV work, Cold War naval doctrine shows the opposite:
- **Naval Gunfire Support (NGS) against Land Targets:** Helicopter/aircraft/shore-party spotting (SH-2F LAMPS I, SH-60B, RN Wasp/Lynx, OV-10, ANGLICO shore spotters, Pioneer UAVs) was **standard high-intensity Cold War doctrine** (Vietnam, Falklands 1982, Lebanon 1983, Desert Storm 1991). Spotters visually observe Mean Point of Impact (MPI) and radio polar or gun-target-line adjustments.
- **Over-the-Horizon / Indirect ASuW against Moving Ships:** Historically much narrower and slower than own-ship radar GFCS. LAMPS helicopters *did* spot against slow auxiliaries, coastal FACs, or radar-masked vessels when AShMs were unavailable or jammed, but against a fast 25–35 kt maneuvering warship, long 5-inch TOF (30–55 s) plus voice-radio relay latency makes third-party spotting far inferior to an own-ship radar director and **incapable** of closed-loop round tracking (`FCTracksRounds`).
- **Doctrinal model adopted in Phase 4:**
  1. **Own-ship radar director** (active, leased/supporting, passing cached `CheckTargetIsDetectableByRadar` with valid surface/air role): full radar observation + `FCTracksRounds` (`0.5× TOF`, `SpotQuality = 1.0`) when authored and actively tracking.
  2. **Own-ship visual / EO / IR observation** (live own `IsObservedByVisual`, OR operable own visual/IR sensor passing `RangeReaches` **and** `UnitsHaveDirectlLOS` — naturally modeling daylight, moonlight, `NightVisionLevel`, `SensorInfrared`, fog, snow, rain, clouds, visual horizon, and terrain): standard visual splash observation (`1.0× TOF`, `SpotQuality(missM, false)`).
  3. **Third-party friendly spotter fallback** (checked **only** when own-ship has neither radar nor visual observation): requires `!ReactionTime.UsesLocalPlotOnly(ship)` (EW C2 isolation severs radio spotting) AND a friendly, living, non-submerged unit (`_taskforceHelicopters`, `_taskforceAircraft`, `_taskforceVessels`, `_taskforceLandUnits`, or surfaced `_taskforceSubmarines`, excluding own ship) whose own `PlottingTable.LocalVehicles[target]` has `HasLiveTrack && !IsDormant && IsObservedByVisual` (so a distant AEW search radar 80 nm away cannot spot splashes). Applies `+5.0 s` voice-relay delay beyond full `TOF`, `0.5×` splash gain, local `gun._solution` only (never crediting a blind radar), and caps spotted solution at **`0.85`** for stationary/slow targets (`<= 5 kt`, e.g., land installations) and **`0.65`** for moving surface targets (`> 5 kt`).

### G7 · Ready-Load Feed Audit Across All 38 Stock Guns & 169 Installed Workshop Mods

Audited all 38 stock `Type=Gun` entries in `original/systems/weapons.ini` and 881 weapon records across 169 Workshop mods:
- **`MK45` (5"/54 Mod 0/1/2 — 19 stock mounts on 9 hulls):** Stock `FireRate = 20 rpm` (`3.0 s/rd`), `RoundsLoaded = 20`, `ReloadTime = 60 s` produces an artificial 60-second blackout after round 20 (`10.0 rpm` average). Per US Navy Fact File and NavWeaps, the 20-round below-deck loader drum is continuously restocked via the lower hoist by the 6-man gun crew at a sustained rate of **16–20 rpm** with no 60 s blackout. Modeling a **`16.0 rpm` (`3.75 s/rd`)** continuous lower hoist into the 20-round ready drum reproduces the exact 20-round ready capacity, allows full 20 rpm bursts until the drum drains (~100 continuous rounds / ~5 min), then seamlessly paces at 16 rpm hoist rate with automatic idle top-up between targets and zero phantom ammunition.
- **`MK75` (OTO Melara 76 mm/62 Compact — 12 stock mounts on 11 hulls):** Stock `FireRate = 80 rpm`, `RoundsLoaded = 80`, `ReloadTime = 60 s` (`40 rpm` average). Real manual lower-room replenishment by 2–3 loaders is ~20–40 rpm plus barrel thermal limits; continuous 80 rpm would be ahistorical. **Retain native batch reload.**
- **Multi-barrel & other stock guns (`MK42`, `AK-100`, `AK-130`, `AK-176`, `AK-725`, `AK-726`, `Mark8`, `MK33`, `QF45`):** Verified `GunBarrel.cs:54-69` correctly debits per-spawn rounds when `_barrels.Count == 1 && !_fireSequential && _spawnPositions.Count > 1`. Without independent sustained lower-hoist handling specs matching stock rates, **retain native batch reload**.
- **Workshop guns (`OTO127` `ReloadTime=0`, `OTO76`/`OTO76_SR` `ReloadTime=1`, `OTO_Melara_76mm` `loaded=29`, `MK45_Mod4`, custom `MK45` overrides):** Strict exact-fit qualification (`_baseObject is Vessel`, `_associatedMagazine != null`, `systemName == "MK45"`, `_maxAmmoCount == 20`, `_fireRatePerMinute == 20`, `Mathf.Approximately(_magazineReloadTime, 60f)`, `_sharesReloadWithSystems.Count == 0`) ensures Workshop overrides and custom mounts remain 100% untouched.

---

## 2. Multi-Pass Forensic Logic-Trap Register (17 Converged Safeguards)

| # | Pass | Logic Trap / Bug | Root Cause | Mandatory Safeguard |
| --- | --- | --- | --- | --- |
| 1 | P1 | Visual `RangeReaches` sees through islands/mountains | `SensorSystemVisual.RangeReaches` checks range + visual horizon, NOT `UnitsHaveDirectlLOS` | Always pair `vis.RangeReaches(target, distUnity)` with `UnitSensorCache.Instance.UnitsHaveDirectlLOS(ship, target, distUnity)`. |
| 2 | P1 | Midnight blind splash credit on optical directors | `DirectorCoordinator.ProcessGunSplash` checked `IsSensorAliveAndOn(origDirector)`, passing `Optics` (`NV=0.05`) at `02:00` midnight | Require actual arrival-time observation (`EvaluateSplashObservation`) distinguishing radar detection vs. optical range+LOS. |
| 3 | P1 | Short-range spotting-gate starvation bug | `WeaponSystemGun.fire()` (`L1036`) overwrites `_canFireSpotShotTime` *before* `_shellReloadTime` / `_burstDelay` (`L1065`); when `TOF < _shellReloadTime`, gun infinitely defers itself | Remove premature `stfld _canFireSpotShotTime` in `GunRecordSplashPatch`; stamp `_canFireSpotShotTime` ONLY in `RecordGunSplash` after an actual Naval shot fires. |
| 4 | P1 | Blind radar/optical naval solution climb & `_fcMinSolution` jump | `SensorSystem.OnUpdate` (`L675-689`) advances `_solution` and clamps to `_fcMinSolution` (`0.8–0.9`) even when jammed/masked/dark; `RefreshGunNavalSolution` builds local solution blindly on shared cue | Route `SensorSystem.OnUpdate` naval step through `StepSensorNavalSolution` gated on live observation; gate `RefreshGunNavalSolution` local fallback on own visual observation with light scaling. |
| 5 | P1 | Bypassing `SPEAR.Radar` propagation/jamming | Calling `RadarCalculator.createRadarEcho` directly skips `SPEAR.Radar`'s `RadarPropagationPatch` scope | Route ALL radar detectability checks through `ws.CheckTargetIsDetectableByRadar(radar, target)`, cached at `0.25 s`. |
| 6 | P2 | Read-only UI previews failing due to unaligned dish FOV | `IsDetectableTarget_Conditional` checks instantaneous `_mountObject.transform.forward`; parked dish rejects broadside preview targets | In read-only preview mode (`_gunPreviewTarget != null`), skip live dish-FOV/detectability check; enforce only in live engagement (`!readOnly`). |
| 7 | P2 | Air-only Workshop radar spotting surface targets; unclamped `NightVisionLevel` | `IsDetectableTarget_Unconditional(..., isSearchRadar: false)` does not reject `Role.Air` on surface targets; Workshop `OPTIC_SOSUS` has `NV=10.25` | Reject `Role.Air` on surface targets (`!target.isAirTarget()`) and `Role.Surface` on air targets; clamp all light factors with `Mathf.Clamp01` + finite guards. |
| 8 | P2 | Mid-flight loss of round-tracking radar crediting mid-air splash | `FCTracksRounds` schedules splash at `0.5× TOF`; if radar drops at `0.3× TOF`, Phase 2 credited daylight visual splash at `0.5× TOF` before shell hit water | Record `FireTime` + `FullTof` in `GunSplashLedger`; if `roundTracking` is false at wake-up and `now < impactTime + relayDelay`, defer `_pendingSplashes[0].x` once to impact time. |
| 9 | P2 | Continuous hoist granting instant free rounds after pause/damage/offline | Unclamped `dt = now - lastTime` across `Inoperable` or `_isOffline` would dump 20 rounds on repair | Reset `hasLastTime = false` and `accumulator = 0` whenever paused, inoperable, destroyed, offline, or submerged. |
| 10 | P2 | Hoist hitting round 101 triggering 60 s `StartReload()` blackout | When drum drains to `0` at `20 rpm` vs `16 rpm` hoist, vanilla `fire()` calls `StartReload()` | Prefix `WeaponSystem.StartReload` to return `false` for continuous-hoist `MK45` with reserve > 0; prefix `CanForceReload` to return `false`. |
| 11 | P2 | Ready count exceeding remaining magazine stock | Shared/low magazine (`magTotal < 20`) could be over-filled if cap ignored `magTotal` | Always clamp hoist cap to `Min(_maxAmmoCount, magTotal)` and zero accumulator when `ready >= cap`. |
| 12 | P3 | Multi-channel radar in `SensorSystem.OnUpdate` having 0 leases after save/load | `DirectorRecord.Lease` may be empty immediately after load | Resolve any `WeaponSystem` on `radar._baseObject._obp._weaponSystems` to invoke `CheckTargetIsDetectableByRadar` (which ignores `this`); fallback cleanly if `_radar == null` in offline test stubs. |
| 13 | P3 | Third-party spotter stuck in single-round spotting cadence forever | Spotter caps `_solution` at `0.65` (moving) / `0.85` (stationary), never reaching vanilla `NeedsSpottingFire`'s `0.95` threshold | Prefix `WeaponSystemGun.NeedsSpottingFire`: return `false` if `!CanObserveFallOfShot()` OR `_solution >= activeSpotCeiling - 0.01f` (transitions from Adjust Fire to Fire For Effect). |
| 14 | P3 | Jammed/masked radar still granting `Gain=1.5` & `Darkness=1.0` via `GetFireControlSensor` | `ResolveGunDirector` only checked `IsSensorUsable` + lease, not target observability | Gate live (`!readOnly`) `ResolveGunDirector` on `CanDirectorObserveTargetCached`; masked radar falls back cleanly to optical backup or local control. |
| 15 | P3 | `GunSplashLedger(64)` desyncing on rapid-fire guns (`AK-725`, `OTO76_SR`) | >64 shells in flight at 30+ s TOF caused ring buffer to drop oldest while `_pendingSplashes` did not | Expand `GunSplashLedger` to `256` fixed slots (`0 B` steady-state) and trim `_pendingSplashes[0]` in lockstep if overflow ever exceeds 256. |
| 16 | P3 | Third-party spotter scan perf & invalid spotter types | Scanning all objects at 60 Hz allocates/costs CPU; submerged subs or missiles cannot radio spot corrections | Check friendly spotters ONLY when own-ship radar + visual both fail; throttle `0.5 s`; iterate `Taskforce`'s typed lists (`_taskforceHelicopters`, `_taskforceAircraft`, `_taskforceVessels`, `_taskforceLandUnits`, surfaced `_taskforceSubmarines`) requiring `HasLiveTrack && !IsDormant && IsObservedByVisual`. |
| 17 | P4 | Loading a pre-Phase-4 save where `MK45` is mid-60 s reload | Native `LoadStateFromFile` restores `_isReloading = true, _remainingReloadTime = 42` | In `GunFeedCoordinator.OnWeaponLoaded`, clear `_isReloading = false; _remainingReloadTime = 0f` on continuous-hoist `MK45` so hoist resumes cleanly. |

---

## Review Focus

The five implied failure modes most likely to bite players in real missions (each pinned by dedicated tests in the tasks below):
1. **Unobserved blind fire stalling or phantom-improving:** A ship firing naval guns at night/in fog on an ESM or distant AEW search-radar track (no own radar lock, no visual, no visual spotter) must NOT gain `_solution`, must NOT receive splash bonuses, and must NOT stall indefinitely in single-round `NeedsSpottingFire` pacing.
2. **Mid-flight jamming/kill of a round-tracking radar (`SPQ-9` / `Kite_Screech`):** Shells already in flight must NOT receive premature mid-air visual splash credit at `0.5× TOF`; they defer once to actual impact time (`1.0× TOF`, or `+5 s` if only third-party spotted) and re-evaluate observation honestly at impact.
3. **Workshop optronic/FLIR & custom gun compatibility:** High-`NightVisionLevel` optronic directors (`Sagem_Vigy_MM` `0.90`, `OPTIC_SOSUS` `10.25`) must spot cleanly at night without NaN/overflow; air-only radars must not spot surface targets; modified Workshop `MK45` / `OTO127` / `OTO76_SR` guns must never have their custom `ReloadTime` overridden and must never desync `GunSplashLedger` at high ROF.
4. **Continuous `MK45` hoist boundary conservation:** Across shots 20→21, continuous 100→101 transition (drum depletion to 16 rpm hoist pace), low magazine (`< 20` remaining), pause/damage/offline/repair, 20× time compression, and loading an older mid-reload save, physical magazine ammo must equal initial minus shots fired with zero phantom rounds and zero 60 s blackouts.
5. **Zero regression to Phases 1–3 & read-only previews:** Hovering/previewing an enemy ship in `AttackingState` (`PredictCombinedKillChance`) while radars are parked must never mutate director leases or falsely report `Manual`; `MK75` (80 rds / 60 s) and multi-barrel `AK-130`/`AK-725` must keep exact native batch cycles; Phase 2 missile pre-launch protection and Phase 3 CIWS track/cueing must remain untouched.

---

## 3. Complete Test Case Matrix

### A. Pure Unit Tests (`tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs`)

| ID | Category | Scenario & Assertions |
| --- | --- | --- |
| `U01` | G6 Core | `GunObservationModel.Classify`: Own round-tracking radar → `OwnRoundTrackingRadar`, `SpotCeiling=0.95`, `RelayDelay=0`, `BonusScale=1.0`, `UsesRoundTrackingQuality=true`. |
| `U02` | G6 Core | Own non-round-tracking radar → `OwnRadar`, `SpotCeiling=0.95`, `RelayDelay=0`, `BonusScale=1.0`, `UsesRoundTrackingQuality=false`. |
| `U03` | G6 Core | Own visual/EO/IR (daylight or NV/FLIR with direct LOS) → `OwnVisual`, `SpotCeiling=0.95`, `RelayDelay=0`, `BonusScale=1.0`. |
| `U04` | G6 Core | Third-party visual spotter (stationary/land `<= 5 kt`, C2 intact) → `ThirdPartySpotter`, `SpotCeiling=0.85`, `RelayDelay=5.0`, `BonusScale=0.5`. |
| `U05` | G6 Core | Third-party visual spotter (moving ship `> 5 kt`, C2 intact) → `ThirdPartySpotter`, `SpotCeiling=0.65`, `RelayDelay=5.0`, `BonusScale=0.5`. |
| `U06` | G6 Core | Unobserved (dark/fog/no-LOS/jammed, no spotter OR `usesLocalPlotOnly=true`) → `None`, `CanObserve=false`, `SpotBonus=0`. |
| `U07` | G6 Core | `NeedsSpottingFire` gate: returns `false` when `None` (unobserved blind fire never stalls); returns `false` when `solution >= SpotCeiling - 0.01f` (Adjust Fire → Fire For Effect at `0.65` / `0.85` / `0.95`). |
| `U08` | G6 Edge | Mid-flight round-tracking loss deferral (`GunSplashLedger`): fired at `T=0`, `TOF=30`, scheduled `15`; radar lost at `10` → at `15`, `TryDeferToImpact` returns `true` (`newTime=30`, `Deferred=true`); at `30.01`, resolves normally and cannot defer a second time. |
| `U09` | G6 Edge | Mid-flight round-tracking loss falling back to third-party spotter: defers to `T + TOF + 5.0` (`35.0`), applies `0.5×` gain capped at `0.65`/`0.85`. |
| `U10` | G6 Edge | `GunSplashLedger` 256-slot high-ROF parity: enqueue 256 entries, verify FIFO order and generation rejection (`A → B → A`), plus 257th overflow stays synchronized when caller trims oldest. |
| `U11` | G6 Workshop | `ClampLightFactor`: clamps negative, `NaN`, `+Inf`, and Workshop `OPTIC_SOSUS` `10.25` cleanly into `[0, 1]`. |
| `U12` | G7 Core | `GunFeedReplenisher` `MK45` 20→21 shot transition: firing every `3.0 s` from `ready=20`, at shot 20 (`T=57–60 s`) `ready` is `16`, shot 21 fires at `3.0 s` with zero reload pause. |
| `U13` | G7 Core | `GunFeedReplenisher` sustained drum drain (~100 continuous shots at `20 rpm`): reaches `ready=0`, transitions seamlessly to `16.0 rpm` (`3.75 s/rd`) hoist-paced cadence. |
| `U14` | G7 Core | Idle top-up: cease firing at `ready=10, mag=500` → returns to `ready=20` in `37.5 s`, accumulator zeroes at cap (no banked 21st round). |
| `U15` | G7 Edge | Low-magazine cap: `mag=5, ready=5` → never exceeds `5`; firing down to `0` keeps `ready == mag`, ends at `0` with zero phantom rounds. |
| `U16` | G7 Edge | Pause, damage (`Inoperable`), offline (`_isOffline`), non-monotonic / `NaN` `dt`: advances `0` rounds and resets accumulator so repair after 300 s grants `0` instant rounds. |
| `U17` | G7 Edge | Time compression (`5×`, `20×` large `dt = 10 s`): advances exact `floor(10 / 3.75) = 2` rounds and carries `2.5 s` remainder. |
| `U18` | Perf | Steady-state allocation benchmark: `10,000` cycles of `GunObservationModel` + `GunSplashLedger` + `GunFeedReplenisher` allocate **`0 B`**. |

### B. Isolated Harmony Detours, Regression & Workshop Tests (`tests/SPEAR.Guns.Tests/ObservationAndFeedDetours.cs` + `Integration.cs`)

| ID | Category | Scenario & Assertions |
| --- | --- | --- |
| `H01` | IL Guard | `GunRecordSplashPatch` (`WeaponSystemGun.fire`), `GunFixedUpdateDirectorPatch` (`WeaponSystemGun.OnUpdate`), and new `SensorNavalSolutionPatch` (`SensorSystem.OnUpdate`) pass installed IL checks, preserve branch labels, and reject mutated bodies. |
| `H02` | G6 Bugfix | Short-range spotting starvation regression: `WeaponSystemGun.fire()` with `NeedsSpottingFire=true`, `TOF=1.5 s < _shellReloadTime=3.0 s` does NOT push `_canFireSpotShotTime` forward during reload wait; shot 2 fires promptly at `T0 + 3.0 s`. |
| `H03` | G6 Core | Midnight optical director (`Optics`, `NV=0.05`, `sunlight=0.001`) with `ObservationProbeOverride` = false: `ProcessGunSplash` grants **`0`** bonus to both optical sensor and gun `_solution`. |
| `H04` | G6 Core | Jammed / terrain-masked radar (`Kite_Screech`, probe = false): `StepSensorNavalSolution` does NOT climb `_solution` or jump to `_fcMinSolution (0.8)`; `ResolveGunDirector` falls back to optical backup or `null`; `GetGunRoundTrackingSensor` returns `null`. |
| `H05` | G6 Core | Unobserved local fallback (`!foundSupporting`, no own visual): `RefreshGunNavalSolution` does NOT advance `gun._solution`; with own visual in dusk, advances scaled by `Mathf.Lerp(0.15f, 1f, light)`. |
| `H06` | G6 Core | Third-party visual spotter (friendly helicopter with live `IsObservedByVisual`): `CanGunObserveFallOfShot` returns `true`; splash applies `+5 s` relay delay, `0.5×` bonus, caps at `0.85` (stationary) / `0.65` (moving), never writes to blind radar; `NeedsSpottingFire` flips `false` at cap; EW `UsesLocalPlotOnly=true` or submerged submarine spotter immediately returns `false`. |
| `H07` | G6 Edge | Read-only preview purity (`PredictCombinedKillChance` / `_gunPreviewTarget != null`): parked radar dish still resolves in preview without mutating leases or falsely falling back to `Manual`. |
| `H08` | G7 Core | Qualified stock `MK45` (`20/20/60 s`): `TickReplenishment` refills drum continuously, `StartReload` is suppressed when `ready=0, mag>0`, `CanForceReload` returns `false`, and loading a pre-Phase-4 save (`_isReloading=true, _remainingReloadTime=42`) clears reload lockout immediately. |
| `H09` | G7 Regression | Negative controls (`MK75` `80/80/60 s`, `MK42` `40/34/60 s`, `AK-130` twin, `AK-725` twin, `MK33` twin): `QualifiesForContinuousHoist == false`, `StartReload` & `CanForceReload` remain 100% native. |
| `W01` | Workshop | Optronic/FLIR director (`Sagem_Vigy_MM`, `NV=0.90`) and unclamped `OPTIC_SOSUS` (`NV=10.25`) observe night splashes cleanly when in range + LOS, clamped to `[0, 1]`. |
| `W02` | Workshop | `Search` / `DirectedSearch` radars with `FCTracksRounds=True` (`SPQ-9`, `SPY-1A`, Workshop `AN/SPQ-9B`, `AN/SPY-1D`) undergo radar detectability gating just like `Targeting` radars. |
| `W03` | Workshop | Air-only radar (`Role.Air`) attached to a gun is rejected for surface naval observation/solution. |
| `W04` | Workshop | Workshop modified `MK45` (`ReloadTime=0`, `RoundsLoaded=40`, `MK45_Mod4`, or `OTO127` / `OTO76_SR`): excluded by strict fit guard; retains modder's exact reload behavior. |
| `W05` | Workshop | Shared-magazine dual `MK45` mounts with low shared stock (`magTotal=8`): neither mount's ready count exceeds `8`, and both hit `_isEmpty=true` cleanly at `0`. |
| `R01` | Regression | Full existing Phase 1 (`Accounting`, `Arrivals`, `Fits`), Phase 2 (`DirectorFixture`, `FireControlTests`), Phase 3 (`TrackAndCueTests`, `TrackAndCueDetours`), and rollback/reinstall conflict test pass with `0` errors. |

### C. Live In-Game QA Verification Matrix (Post-Implementation, Steam `[stable]` + `GunsProbe`)

| Case | Scenario | Pass Criterion |
| --- | --- | --- |
| `G01` | `usn_cg_ticonderoga` `WS7` Mk 45 vs stationary `Chilikin` @ 4 nm (25+ shots) | Shot 20→21 interval `~3.0 s` (no 60 s blackout); `ready` stays `~15–16` at shot 20; magazine conservation exact; `ForceReload` disabled; `WS8` idle. |
| `G02` | `usn_ffg_oliver_hazard_perry` `WS4` Mk 75 vs stationary `Chilikin` @ 4 nm (85+ shots) | Shot 80→81 exhibits native `~60 s` batch reload (negative control preserved). |
| `G03a` | Daylight vs pitch-black night (`02:00`, overcast/fog) with radar ON vs OFF | Night + radar OFF + no spotter → `canObserveFallOfShot: false`, `_solution` stays `0.0`, no spotting starvation; radar ON with LOS → `canObserveFallOfShot: true`, `_solution → 1.0`. |
| `G03b` | Terrain-masked / over-horizon target with friendly `SH-60B` spotter vs AEW radar-only | Visual helo spotter → `observationSource: ThirdPartySpotter`, `+5 s` relay, `_solution` caps at `0.85` (land/stationary) / `0.65` (moving), then fires for effect; AEW radar-only or EW C2 isolated → `observationSource: None`, `_solution` stays `0.0`. |
| `G04` | Mid-flight `A → B` switch & mid-flight `SPQ-9` shutoff | Zero splash credit leaks to B; mid-flight `SPQ-9` shutoff defers splash from `0.5× TOF` to `1.0× TOF` (no mid-air credit). |
| `G05` | Save/Load & Damage on `MK45` | Damage/offline freezes hoist (zero burst on repair); save/load preserves `SharedLoadedRounds` and clears legacy mid-reload lock. |

---

## 4. File Structure & Responsibilities

| Action | File | Responsibility |
| --- | --- | --- |
| Create | `src/SPEAR.Guns/FireControl/GunObservationModel.cs` | Pure enums (`GunObservationSource`), light-factor clamping, observation classification, splash credit/ceiling/relay math, and `NeedsSpottingFire` ceiling logic. Zero Unity/game deps, `0 B` alloc. |
| Create | `src/SPEAR.Guns/FireControl/GunFeedReplenisher.cs` | Pure continuous lower-hoist replenishment state machine (`16.0 rpm` = `3.75 s/rd`, cap clamping, pause/damage/offline/TC handling). Zero Unity/game deps, `0 B` alloc. |
| Modify | `src/SPEAR.Guns/FireControl/GunSplashLedger.cs` | Expand default capacity `64 → 256`; store `FireTime`, `FullTof`, `DeferredToImpact`; add `TryPeekValid` / `MarkDeferred` / `TryDequeueValid` for mid-flight radar-loss deferral without desync. |
| Create | `src/SPEAR.Guns/Runtime/GunFeedCoordinator.cs` | `ConditionalWeakTable<WeaponSystemGun, GunFeedRuntime>`, strict stock `MK45` qualification, `TickReplenishment`, `SuppressBatchReload`, `OnWeaponLoaded`, and read-only telemetry snapshot for `GunsProbe`. |
| Modify | `src/SPEAR.Guns/Runtime/DirectorCoordinator.cs` | Cached (`0.25 s`) gun radar/visual observation & (`0.5 s`) friendly spotter scan; `StepSensorNavalSolution`; honest `ResolveGunDirector` (live vs read-only preview), `GetGunRoundTrackingSensor`, `CanGunObserveFallOfShot`, `NeedsGunSpottingFire`, `RecordGunSplash` (stamping `_canFireSpotShotTime`), `ProcessGunSplash` (mid-flight deferral + third-party ceiling), `RefreshGunNavalSolution`, and read-only gun telemetry snapshot. |
| Modify | `src/SPEAR.Guns/Patches/DirectorControlPatches.cs` | Extend `GunRecordSplashPatch` in place (remove premature `_canFireSpotShotTime` store), extend `GunFixedUpdateDirectorPatch` (`Prefix` for `GunFeedCoordinator.TickReplenishment`), add `SensorNavalSolutionPatch` (`SensorSystem.OnUpdate` transpiler), `GunNeedsSpottingFirePatch`, `GunStartReloadPatch`, `GunCanForceReloadPatch`. |
| Modify | `src/SPEAR.Guns/Patches/MountLifecycle.cs` | Wire `GunFeedCoordinator.OnWeaponLoaded` in `RestoreProgress` (`WeaponSystem.LoadStateFromFile`). |
| Modify | `src/SPEAR.Guns/GunsPlugin.cs` | Call `GunFeedCoordinator.VerifyBindings()` on init and `GunFeedCoordinator.Clear()` on shutdown. |
| Modify | `tools/SPEAR.QA/GunsProbe.cs` | Expose read-only per-gun `observationSource`, `spotCeiling`, `continuousHoist`, `readyRounds`, `magazineTotal`, `isReloading`. |
| Create | `tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs` | Pure unit tests `U01–U18` + `0 B` allocation benchmark. |
| Create | `tests/SPEAR.Guns.Tests/ObservationAndFeedDetours.cs` | Isolated Harmony detours, regression, Workshop, and edge-case tests `H02–H09`, `W01–W05`. |
| Modify | `tests/SPEAR.Guns.Tests/Integration.cs` & `Program.cs` | Add `H01` IL/label/mutation checks for modified `WeaponSystemGun.fire` and new `SensorSystem.OnUpdate` transpilers; wire new test suites into `Program.Main`. |
| Create/Update | `docs/internal/Guns/NAVAL_GUNNERY_AND_FEED.md` & `README.md` | Shipped spec, invariants, and offline/live QA table after verification. |

---

## 5. Bite-Sized Implementation Tasks

### Task 1: Pure Observation Model & Expanded 256-Slot Splash Ledger (`U01–U11`)

**Files:**
- Create: `src/SPEAR.Guns/FireControl/GunObservationModel.cs`
- Modify: `src/SPEAR.Guns/FireControl/GunSplashLedger.cs`
- Create: `tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs` (part 1: `U01–U11`)
- Modify: `tests/SPEAR.Guns.Tests/Program.cs`

**Interfaces:**
- Produces:
  - `internal enum GunObservationSource { None = 0, OwnRoundTrackingRadar = 1, OwnRadar = 2, OwnVisual = 3, ThirdPartySpotter = 4 }`
  - `internal struct GunObservationDecision { internal GunObservationSource Source; internal float SpotCeiling; internal float BonusScale; internal float RelayDelaySeconds; internal bool CanObserve => Source != GunObservationSource.None; internal bool UsesRoundTracking => Source == GunObservationSource.OwnRoundTrackingRadar; }`
  - `internal static class GunObservationModel`:
    - `internal const float OwnSpotCeiling = 0.95f;`
    - `internal const float ThirdPartyStationaryCeiling = 0.85f;`
    - `internal const float ThirdPartyMovingCeiling = 0.65f;`
    - `internal const float ThirdPartyStationaryMaxKnots = 5f;`
    - `internal const float ThirdPartyRelayDelaySeconds = 5f;`
    - `internal const float ThirdPartyBonusScale = 0.5f;`
    - `internal static float ClampLightFactor(float value)`
    - `internal static float LocalSolutionLightMultiplier(float lightFactor)` (`0.15f + 0.85f * ClampLightFactor(lightFactor)`)
    - `internal static GunObservationDecision Classify(bool hasOwnRoundTrackingRadar, bool hasOwnRadar, bool hasOwnVisual, bool hasThirdPartyVisualSpotter, bool usesLocalPlotOnly, float targetSpeedKnots)`
    - `internal static bool ShouldAllowSpottingGate(GunObservationSource source, float currentSolution, float spotCeiling, bool baseNeedsSpotting)`
    - `internal static float ApplySpottedSolution(float currentSolution, float rawBonus, in GunObservationDecision decision)`
  - `GunSplashLedger`:
    - Default capacity `256`, `MaxCapacity = 256`
    - `internal bool Enqueue(object? target, object? supportingDirector, bool roundTracking, double fireTime, float fullTof)` (returns `true` if oldest slot was overwritten so caller can keep `_pendingSplashes` trimmed in lockstep)
    - `internal bool TryPeekMeta(object? currentTarget, out object? supportingDirector, out bool origRoundTracking, out double fireTime, out float fullTof, out bool alreadyDeferred)`
    - `internal void MarkHeadDeferred()`
    - `internal bool TryDequeueValid(object? currentTarget, out object? supportingDirector, out bool roundTracking)`

- [ ] **Step 1: Write failing tests `U01–U11` in `tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs` and wire into `Program.cs`**

Assert every decision table row (`OwnRoundTrackingRadar`, `OwnRadar`, `OwnVisual`, `ThirdPartySpotter` at `0 kt` / `5 kt` / `5.1 kt` / `25 kt`, `usesLocalPlotOnly=true` blocking third-party, `None` returning `ShouldAllowSpottingGate == false`, ceiling transition at `ceiling - 0.01f`, `ClampLightFactor(NaN/+Inf/-1/10.25)`, `GunSplashLedger` 256-slot FIFO + overflow return flag + single-defer `MarkHeadDeferred` + `A → B → A` rejection).

- [ ] **Step 2: Run test suite to verify compilation/tests fail**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: FAIL (`GunObservationModel` not defined).

- [ ] **Step 3: Implement `GunObservationModel.cs` and extend `GunSplashLedger.cs`**

Implement exact signatures above in `src/SPEAR.Guns/FireControl/GunObservationModel.cs` and `src/SPEAR.Guns/FireControl/GunSplashLedger.cs` (zero Unity dependencies, `0 B` allocs; keep existing 3-arg `Enqueue` overload delegating with `fireTime = 0, fullTof = 0` so existing Phase 2 tests compile untouched).

- [ ] **Step 4: Run `SPEAR.Guns.Tests` to verify `U01–U11` pass**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: PASS (all prior assertions + `U01–U11`).

- [ ] **Step 5: Commit**

```bash
git add src/SPEAR.Guns/FireControl/GunObservationModel.cs src/SPEAR.Guns/FireControl/GunSplashLedger.cs tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs tests/SPEAR.Guns.Tests/Program.cs
git commit -m "feat(guns): add pure naval observation model and 256-slot deferrable splash ledger"
```

---

### Task 2: Pure Continuous Lower-Hoist Replenisher (`U12–U18`)

**Files:**
- Create: `src/SPEAR.Guns/FireControl/GunFeedReplenisher.cs`
- Modify: `tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs` (add `U12–U18`)

**Interfaces:**
- Produces:
  - `internal sealed class GunFeedReplenisher`:
    - `internal const float Mk45SustainedHoistRpm = 16f;`
    - `internal const double Mk45SecondsPerHoistedRound = 3.75;` (`60.0 / 16.0`)
    - `internal GunFeedReplenisher(double secondsPerRound = Mk45SecondsPerHoistedRound)`
    - `internal double AccumulatorSeconds { get; }`
    - `internal int Tick(double missionTime, bool available, int currentReady, int maxReady, int magazineTotal)` (returns updated ready count clamped to `[0, min(maxReady, magazineTotal)]`; resets accumulator & timestamp anchor whenever `!available`, non-finite `missionTime`, or `currentReady >= cap`)
    - `internal void Reset()`

- [ ] **Step 1: Add failing tests `U12–U18` to `tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs`**

Assert:
- `U12`: Simulated 20 rpm (`3.0 s`) firing for 25 shots starting at `ready=20, mag=600` → shot 20→21 gap is `3.0 s`, `ready` at shot 20 is `16`, magazine ends at `575`.
- `U13`: Simulated 120 shots at `20 rpm` demand → drains buffer around shot 97–101, then every subsequent shot fires at exact `3.75 s` (`16.0 rpm`) intervals with zero 60 s gap.
- `U14`: Idle top-up `ready=10 → 20` takes `37.5 s`; extra `100 s` idle leaves `AccumulatorSeconds == 0.0` (no banked round).
- `U15`: Low magazine `mag=5, ready=5` → firing down to `0` keeps `ready <= mag` at every step.
- `U16`: `available=false` for `300 s`, then `available=true` → `0` instant rounds on resume; `NaN`/backwards `missionTime` safe.
- `U17`: Single `dt = 10.0 s` step (`20×` TC) adds `2` rounds with `2.5 s` carry.
- `U18`: `GC.GetAllocatedBytesForCurrentThread()` delta over `10,000` combined `GunObservationModel` + `GunSplashLedger` + `GunFeedReplenisher` cycles equals `0`.

- [ ] **Step 2: Run test suite to verify `U12–U18` fail**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: FAIL (`GunFeedReplenisher` not defined).

- [ ] **Step 3: Implement `GunFeedReplenisher.cs`**

Implement exact contract above in `src/SPEAR.Guns/FireControl/GunFeedReplenisher.cs` (zero Unity dependencies, `0 B` allocs).

- [ ] **Step 4: Run `SPEAR.Guns.Tests` to verify `U01–U18` pass**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: PASS including `0 B` allocation benchmark.

- [ ] **Step 5: Commit**

```bash
git add src/SPEAR.Guns/FireControl/GunFeedReplenisher.cs tests/SPEAR.Guns.Tests/ObservationAndFeedTests.cs
git commit -m "feat(guns): add zero-alloc continuous lower-hoist replenisher for Mk 45"
```

---

### Task 3: Runtime Observation & Feed Coordinators (`DirectorCoordinator.cs`, `GunFeedCoordinator.cs`)

**Files:**
- Create: `src/SPEAR.Guns/Runtime/GunFeedCoordinator.cs`
- Modify: `src/SPEAR.Guns/Runtime/DirectorCoordinator.cs`
- Modify: `src/SPEAR.Guns/GunsPlugin.cs`

**Interfaces:**
- Consumes: `GunObservationModel`, `GunObservationDecision`, `GunObservationSource`, `GunSplashLedger`, `GunFeedReplenisher`
- Produces:
  - `GunFeedCoordinator`:
    - `internal static void VerifyBindings()` / `internal static void Clear()`
    - `internal static bool QualifiesForContinuousHoist(WeaponSystemGun? gun)` (exact stock `MK45` vessel fit: `_baseObject is Vessel`, `_vwp?._associatedMagazine != null`, `systemName == "MK45"`, `_maxAmmoCount == 20`, `_fireRatePerMinute == 20`, `Mathf.Approximately(_magazineReloadTime, 60f)`, `_sharesReloadWithSystems.Count == 0`)
    - `internal static void TickReplenishment(WeaponSystemGun? gun)`
    - `internal static bool SuppressBatchReload(WeaponSystem? weapon)` (`true` iff qualified `MK45` with `magTotal > 0`)
    - `internal static bool BlockForceReload(WeaponSystem? weapon)` (`true` iff qualified `MK45`)
    - `internal static void OnWeaponLoaded(WeaponSystem? weapon)` (resets replenisher and clears legacy `_isReloading`/`_remainingReloadTime` on qualified `MK45`)
    - `internal static bool TryGetFeedSnapshot(WeaponSystemGun? gun, out bool continuousHoist, out int readyRounds, out int magazineTotal)`
  - `DirectorCoordinator` (new/updated internal methods):
    - `internal static Func<WeaponSystemGun?, SensorSystem?, ObjectBase?, bool?>? ObservationProbeOverride;` (null in production; hookable in offline tests)
    - `internal static Func<ObjectBase, ObjectBase, bool?>? ThirdPartySpotterOverride;` (null in production; hookable in offline tests)
    - `internal static GunObservationDecision EvaluateGunObservation(WeaponSystemGun gun, ObjectBase? target, bool readOnly)`
    - `internal static void StepSensorNavalSolution(SensorSystem sensor)`
    - `internal static bool NeedsGunSpottingFire(WeaponSystemGun gun, bool nativeNeedsSpotting)`
    - `internal static void TryGetGunObservationSnapshot(WeaponSystemGun gun, out GunObservationSource source, out float spotCeiling)`
    - Updated `ResolveGunDirector`, `GetGunRoundTrackingSensor`, `CanGunObserveFallOfShot`, `RecordGunSplash` (stamps `_canFireSpotShotTime` and keeps `_pendingSplashes` trimmed if ledger overflows 256), `ProcessGunSplash` (defers mid-flight round-tracking loss once to `impactTime + relayDelay`, enforces arrival-time observation, caps third-party solution locally), `RefreshGunNavalSolution` (checks live director observation; local fallback requires own visual observation scaled by `LocalSolutionLightMultiplier`).

- [ ] **Step 1: Implement `src/SPEAR.Guns/Runtime/GunFeedCoordinator.cs`**

Bind `WeaponSystem._isReloading` / `_remainingReloadTime` / `_sharedLoadedAmmoCount`, use `ConditionalWeakTable<WeaponSystemGun, GunFeedRuntime>`, implement strict `MK45` qualification, `TickReplenishment` (checking `!GameTime.IsPaused() && !gun.Inoperable.Value && !gun.IsDestroyed && !gun._isOffline && !(gun._baseObject is Submarine sub && !sub.IsFullySurfaced)`), `SuppressBatchReload`, `BlockForceReload`, `OnWeaponLoaded`, and `TryGetFeedSnapshot`.

- [ ] **Step 2: Extend `src/SPEAR.Guns/Runtime/DirectorCoordinator.cs` with cached observation, `StepSensorNavalSolution`, and updated gun splash/solution methods**

Key implementation details:
- Add cached `0.25 s` radar detection (via `ws.CheckTargetIsDetectableByRadar(radar, target)`, rejecting `Role.Air` on surface targets and `Role.Surface` on air targets, skipping FOV/detectability when `readOnly == true`, handling `_radar == null` safely), cached `0.25 s` own visual observation (`ownVeh.IsObservedByVisual` OR operable own `SensorSystemVisual` passing `RangeReaches` + `UnitSensorCache.Instance.UnitsHaveDirectlLOS`), and cached `0.5 s` friendly spotter scan (only when own radar + own visual are both false; checks `!ReactionTime.UsesLocalPlotOnly(ship)` and iterates `Taskforce`'s `_taskforceHelicopters`, `_taskforceAircraft`, `_taskforceVessels`, `_taskforceLandUnits`, and surfaced `_taskforceSubmarines` for live `IsObservedByVisual`).
- Add `AccessTools.FieldRef` bindings for `WeaponSystemGun._canFireSpotShotTime`, `SensorSystem._prevTargetHeading`, `SensorSystem._prevTargetVelocityInKnots`, `SensorSystem._checkSolutionTime` and verify all in `VerifyBindings()`.
- In `RecordGunSplash`, compute `tof`, `decision`, stamp `_canFireSpotShotTime = now + tof + decision.RelayDelaySeconds`, adjust the freshly added `_pendingSplashes[^1].x` by `+decision.RelayDelaySeconds` when `decision.Source == ThirdPartySpotter`, enqueue into `GunSplashLedger` with `(target, director, roundTracking, now, tof)`, and if `Enqueue` returned `true` (256 overflow), trim `_pendingSplashes.RemoveAt(0)`.
- In `ProcessGunSplash`, peek ledger head first; if `origRoundTracking && !nowRoundTracking && !alreadyDeferred`: compute `targetTime = (float)(fireTime + fullTof + decision.RelayDelaySeconds)`; if `targetTime > now + 0.05`, mark deferred, update `_pendingSplashes[0] = new Vector2(targetTime, splash.y)`, and return without removing. Otherwise remove `_pendingSplashes[0]`, dequeue ledger, require `decision.CanObserve`, compute `bonus`, and write to `origDirector._solution` ONLY when `decision.Source` is own radar/visual AND `origDirector` still validly observes `target` AND `ReferenceEquals(origDirector._targetObject, target)`; else update `gun._solution` via `GunObservationModel.ApplySpottedSolution`.

- [ ] **Step 3: Wire `GunFeedCoordinator` into `src/SPEAR.Guns/GunsPlugin.cs`**

Call `GunFeedCoordinator.VerifyBindings()` in `Initialize` and `GunFeedCoordinator.Clear()` in `Shutdown`.

- [ ] **Step 4: Build & run offline tests to confirm existing Phases 1–3 tests remain green**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: PASS (all existing assertions green).

- [ ] **Step 5: Commit**

```bash
git add src/SPEAR.Guns/Runtime/GunFeedCoordinator.cs src/SPEAR.Guns/Runtime/DirectorCoordinator.cs src/SPEAR.Guns/GunsPlugin.cs
git commit -m "feat(guns): wire cached naval observation and Mk 45 hoist coordinators"
```

---

### Task 4: Harmony Patches & IL Mutation Guards (`H01`)

**Files:**
- Modify: `src/SPEAR.Guns/Patches/DirectorControlPatches.cs`
- Modify: `src/SPEAR.Guns/Patches/MountLifecycle.cs`
- Modify: `tests/SPEAR.Guns.Tests/Integration.cs`

**Interfaces:**
- Consumes: `DirectorCoordinator.StepSensorNavalSolution`, `DirectorCoordinator.NeedsGunSpottingFire`, `GunFeedCoordinator.TickReplenishment`, `GunFeedCoordinator.SuppressBatchReload`, `GunFeedCoordinator.BlockForceReload`, `GunFeedCoordinator.OnWeaponLoaded`
- Produces:
  - Updated `GunFixedUpdateDirectorPatch`: adds `Prefix(WeaponSystemGun __instance)` calling `GunFeedCoordinator.TickReplenishment(__instance)`.
  - Updated `GunRecordSplashPatch`: removes the premature `stfld _canFireSpotShotTime` before `_shellReloadTime` in `WeaponSystemGun.fire()` (replacing the store with `pop; pop` in descending index order so labels and stack balance remain exact) while keeping `RecordGunSplash` inside the Naval branch.
  - New `SensorNavalSolutionPatch` (`[HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.OnUpdate))]`): transpiles the `ResolveFireControlProfile() ... _solution = _fcMinSolution` naval solution block into `ldarg.0; call DirectorCoordinator.StepSensorNavalSolution`, preserving labels.
  - New `GunNeedsSpottingFirePatch` (`[HarmonyPatch(typeof(WeaponSystemGun), "NeedsSpottingFire")]`): `Postfix` updating `__result = DirectorCoordinator.NeedsGunSpottingFire(__instance, __result)`.
  - New `GunStartReloadPatch` (`[HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.StartReload))]`): `Prefix` returning `!GunFeedCoordinator.SuppressBatchReload(__instance)`.
  - New `GunCanForceReloadPatch` (`[HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.CanForceReload))]`): `Prefix` setting `__result = false` and returning `false` when `GunFeedCoordinator.BlockForceReload(__instance)`.
  - Updated `RestoreProgress` in `MountLifecycle.cs`: also invokes `GunFeedCoordinator.OnWeaponLoaded(__instance)`.

- [ ] **Step 1: Add `H01` IL & mutation-rejection checks to `tests/SPEAR.Guns.Tests/Integration.cs`**

In `CheckInstructions()`:
- Verify `GunRecordSplashPatch.Transpiler` removes the premature `stfld _canFireSpotShotTime` (`Count(StoresField("_canFireSpotShotTime")) == 0`), keeps `RecordGunSplash` inside the Naval branch (0 labels on inserted call, label preserved on following instruction), and rejects a mutated body.
- Verify `SensorNavalSolutionPatch.Transpiler` via `VerifyDirectorTranspiler(typeof(SensorSystem), nameof(SensorSystem.OnUpdate), ..., "StepSensorNavalSolution")` and confirm `BuildSolution` is no longer called directly in `SensorSystem.OnUpdate`.

- [ ] **Step 2: Run test suite to verify `H01` fails**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: FAIL (`SensorNavalSolutionPatch` not defined / `_canFireSpotShotTime` still stored early).

- [ ] **Step 3: Implement the Harmony patches in `DirectorControlPatches.cs` and `MountLifecycle.cs`**

Apply edits in descending index order for `GunRecordSplashPatch` and `SensorNavalSolutionPatch` using `CheckedBody` anchors (`Site`, `Require`, `Labels`). Add the three clean Prefix/Postfix patches and `OnWeaponLoaded` wiring.

- [ ] **Step 4: Run `SPEAR.Guns.Tests` to verify `H01` + all existing detours & rollback pass**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: PASS (all Harmony hooks install, roll back on conflict, reinstall, and pass IL checks).

- [ ] **Step 5: Commit**

```bash
git add src/SPEAR.Guns/Patches/DirectorControlPatches.cs src/SPEAR.Guns/Patches/MountLifecycle.cs tests/SPEAR.Guns.Tests/Integration.cs
git commit -m "feat(guns): patch naval solution gating, spotting gate, and Mk 45 hoist reload"
```

---

### Task 5: Isolated Harmony Detour, Workshop & Edge-Case Tests (`H02–H09`, `W01–W05`, `R01`)

**Files:**
- Create: `tests/SPEAR.Guns.Tests/ObservationAndFeedDetours.cs`
- Modify: `tests/SPEAR.Guns.Tests/Integration.cs` (invoke `ObservationAndFeedFixture()` inside `Detours()`)

**Interfaces:**
- Consumes: Installed Harmony hooks from `GunsPlugin.Initialize`, `DirectorCoordinator.ObservationProbeOverride`, `DirectorCoordinator.ThirdPartySpotterOverride`, `GunFeedCoordinator`.

- [ ] **Step 1: Author `tests/SPEAR.Guns.Tests/ObservationAndFeedDetours.cs` covering `H02–H09` and `W01–W05`**

Write isolated Harmony detour fixtures testing:
- `H02`: `WeaponSystemGun.fire()` with `NeedsSpottingFire=true` and `TOF=1.5 < _shellReloadTime=3.0` does not starve shot 2.
- `H03`: Midnight `Optics` (`NV=0.05`) `ProcessGunSplash` gives `0` credit.
- `H04`: Jammed/masked `Kite_Screech`: `StepSensorNavalSolution` stays `0` (no `0.8` min-solution jump); `ResolveGunDirector` falls back to optical/null; `GetGunRoundTrackingSensor` returns `null`.
- `H05`: Unobserved local fallback stays `0`; own visual dusk scales by light factor.
- `H06`: Third-party visual helo spotter (`+5 s` delay, `0.5×` gain, `0.85` stationary / `0.65` moving cap, `NeedsSpottingFire` flips `false` at cap, EW `UsesLocalPlotOnly=true` and submerged sub rejected).
- `H07`: Read-only preview (`EnterGunPreview` / `ExitGunPreview`) resolves radar without dish-FOV rejection or lease mutation.
- `H08`: Stock `MK45` (`20/20/60 s`) continuous hoist, suppressed `StartReload`, `CanForceReload == false`, legacy mid-reload save cleared on `OnWeaponLoaded`.
- `H09`: Negative controls (`MK75`, `MK42`, `AK-130`, `AK-725`, `MK33`) retain native `StartReload` and `CanForceReload`.
- `W01–W05`: Workshop `Sagem_Vigy_MM` (`NV=0.90`), `OPTIC_SOSUS` (`NV=10.25` clamp), Search/DirectedSearch `FCTracksRounds` (`AN/SPQ-9B`, `AN/SPY-1D`), Air-only radar rejected on surface target, Workshop modified `MK45` / `MK45_Mod4` / `OTO127` (`ReloadTime=0`) excluded from hoist, shared-magazine dual `MK45` low-stock clamp.
- Always reset `ObservationProbeOverride = null` and `ThirdPartySpotterOverride = null` in a `finally` block!

- [ ] **Step 2: Wire `ObservationAndFeedFixture()` into `Detours()` in `tests/SPEAR.Guns.Tests/Integration.cs` and run `SPEAR.Guns.Tests`**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: PASS (0 errors; verify total assertion count rises cleanly and rollback/reinstall still passes).

- [ ] **Step 3: Fix any surfaced issue and re-run until green, then commit**

```bash
git add tests/SPEAR.Guns.Tests/ObservationAndFeedDetours.cs tests/SPEAR.Guns.Tests/Integration.cs
git commit -m "test(guns): add detour, regression, workshop, and edge-case suites for observation and feed"
```

---

### Task 6: Read-Only QA Telemetry (`GunsProbe.cs`) & Full Offline Build/Verification

**Files:**
- Modify: `tools/SPEAR.QA/GunsProbe.cs`
- Create: `docs/internal/Guns/NAVAL_GUNNERY_AND_FEED.md`
- Modify: `docs/internal/Guns/README.md`

**Interfaces:**
- Consumes: `DirectorCoordinator.TryGetGunObservationSnapshot`, `GunFeedCoordinator.TryGetFeedSnapshot` (via reflection in `GunsProbe.cs`, matching Phase 2/3 pattern).

- [ ] **Step 1: Extend `tools/SPEAR.QA/GunsProbe.cs` per-gun output**

Add read-only fields to `gunsOut`: `observationSource`, `spotCeiling`, `continuousHoist`, `readyRounds`, `magazineTotal`, `isReloading`, `remainingReloadTime` (preserving all existing fields so prior QA scripts remain compatible).

- [ ] **Step 2: Author `docs/internal/Guns/NAVAL_GUNNERY_AND_FEED.md` and update `docs/internal/Guns/README.md`**

Document architecture, qualification rules, key invariants, offline verification counts, and the `G01–G05` live QA table (marking live rows pending until Steam `[stable]` run completes).

- [ ] **Step 3: Run full offline suite & release package build**

Run: `.\scripts\test-offline.ps1`
Expected: PASS (0 domain-naming violations, all offline suites green).
Run: `.\scripts\build-package.ps1`
Expected: PASS (`dist\SPEAR\SPEAR.Game.dll` built cleanly with 0 warnings/errors).

- [ ] **Step 4: Commit**

```bash
git add tools/SPEAR.QA/GunsProbe.cs docs/internal/Guns/NAVAL_GUNNERY_AND_FEED.md docs/internal/Guns/README.md
git commit -m "docs(guns): add naval gunnery observation & feed telemetry and internal spec"
```

---

### Task 7: Live In-Game QA Verification (`G01–G05`) & PR Handoff

- [ ] **Step 1: Deploy `dist\SPEAR\SPEAR.Game.dll` to local Sea Power `StreamingAssets\SPEAR\`**
- [ ] **Step 2: Run live QA cases `G01`, `G02`, `G03a`, `G03b`, `G04`, `G05` via `seapower-qa` MCP / `GunsProbe`**
- [ ] **Step 3: Record live measurements in `docs/internal/Guns/NAVAL_GUNNERY_AND_FEED.md`, bump 4-digit version if required by `versioning.md`, push branch `feat/guns-observation-and-feed`, and open PR referencing Issue #71 (hold merge until manual QA sign-off).**
