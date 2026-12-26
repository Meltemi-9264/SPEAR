# Issue #75 — Cross-Pillar Saturation Optimization Plan

**Status:** Phase 0 Live A/B complete (`2026-12-27`). **Decision:** skip temporary `Stopwatch` profiling and proceed directly with **Wave 1 + Wave 2** plus **2 minor PR #76 `SPEAR.Guns` hygiene items** on branch `perf/issue-75-saturation-hotpaths`.

See [PERFORMANCE_BENCHMARK.md](PERFORMANCE_BENCHMARK.md) for the recorded baseline archive.

---

## 1. Phase 0 Live A/B Results (`SPEAR 0.34.0.0` vs SPEAR OFF)

Measured on [SPEAR-Seeker-06-Modern-IADS-Saturation.ini](../../../tests/manual/SPEAR-Seeker-06-Modern-IADS-Saturation.ini) (`21` modern units, `10–11` active jammers, `2×` TC, `allowPhysicsApprox = false`), fresh launch per profile, identical 15 Blue orders (`50` ordered missiles + `EA-18G` offensive jam on `Nanchang (101)`), identical Workshop unit packs, Sea Power `[stable]` `0.9.3-261216b`, Keel `0.9.1`:

| Window | Profile A: Full `SPEAR 0.34.0.0` ON | Profile B: SPEAR OFF (Vanilla + same Workshop packs) | Delta / Interpretation |
| --- | --- | --- | --- |
| **Paused Start** | `1` wpn · `36.6 FPS` (`27.7 ms` avg / `74.3 ms` max) · `1.87 GiB` used | `2` wpns · `41.9 FPS` (`22.1 ms` avg / `90.5 ms` max) · `1.62 GiB` used | Shared `~34–42 FPS` paused baseline |
| **W1 (`0 → 15 s`)** | `+15.05 s` in `16.67 s` (**`0.903×`**) · `84` wpns · paused `25.6 FPS` (`57.2 / 1,067.4 ms`) · `uplinkDrops = 8` | `+15.05 s` in `19.11 s` (**`0.788×`**) · `88` wpns · paused `23.0 FPS` (`36.9 / 246.9 ms`) | SPEAR slightly faster; frame-spike ceiling already present |
| **W2 (`15 → 30 s`)** | `+15.07 s` in `29.15 s` (**`0.517×`**) · `140` wpns · paused `44.6 FPS` (`21.7 / 41.2 ms`) · `uplinkDrops = 994` | `+15.03 s` in `27.73 s` (**`0.542×`**) · `135` wpns · paused `38.9 FPS` (`28.0 / 62.5 ms`) | **`~4.8%`** sim-rate gap at `135–140` live weapons |
| **W3 (`30 → 45 s`)** | `+15.06 s` in `74.69 s` (**`0.202×`**) · `173` wpns · paused `50.2 FPS` (`20.2 / 44.8 ms`) · `uplinkDrops = 6,952` · `hoj = 502` · `activeTracked = 56` | `+15.02 s` in `68.26 s` (**`0.220×`**) · `145` wpns · paused `36.5 FPS` (`28.6 / 106.3 ms`) | **Vanilla itself hits `0.220×`**; SPEAR `+9.4%` wall time while tracking **`+28` more live weapons** |
| **W4 (`45 → 60 s`)** | `+11.05 s` in `90.02 s` (timeout, **`0.123×`**) · `174` wpns · paused `48.8 FPS` (`20.8 / 58.6 ms`) · `uplinkDrops = 8,865` · `hoj = 1,151` · `activeTracked = 60` · `2.10 GiB` used | `+15.04 s` in `63.77 s` (**`0.236×`**) · `126` wpns · paused `33.9 FPS` (`32.2 / 307.4 ms`) · `2.77 GiB` used | Vanilla drained (`145 → 126` wpns); SPEAR stayed saturated at **`174` live weapons** (`+48` / **`+38%`**) |
| **Log Errors** | `0` patch / `0` bridge / `0` EW (`62 / 4,571` matched error lines) | `0` patch / `0` bridge (`1 / 25` lines) | Zero SPEAR error spam |

### Key Takeaways
- **Not a rendering bottleneck:** Paused FPS immediately returned to **`48.8–50.2 FPS`** (`20.2–20.8 ms` avg) even with **`173–174` live weapons**.
- **Vanilla sets the primary saturation cliff:** Even with SPEAR completely removed, sim rate collapsed `0.788× → 0.542× → 0.220×` at `145` live weapons.
- **SPEAR's real overhead:** Modest (`~5–9%`) at `135–145` weapons, widening when active missiles stay saturated at `174` (`8,865` uplink drops, `1,151` HOJ ticks).
- **Third-party mod observation:** `toemel.bettertacmap` `0.2.0` threw `TypeLoadException` (`World` in `Seapower-Scripts`) inside `MapKnownUnits.Update()` (`ContactInfoLabelPatch.Prefix`) in **both** runs on Sea Power `[stable]`.
- **Realistic post-fix target:** Keep SPEAR within **`≤ 5%`** of Vanilla's sim rate at equal live-weapon counts across `135–175+` live missiles and minimize lock contention and frame-spike severity.

---

## 2. Compounding Cross-Pillar Cascade & Vanilla Baseline

```text
Vanilla Missile.OnUpdateEveryFrame (every rendered frame × 198 missiles)
  └─ CheckRadioConnection()
       ├─ Vanilla GetSensorRange() ──► SPEAR.CEC CanPerformLaunchOnRemote() [uncached]
       │                                 └─ CooperatorSeesTarget() → 2× r.GetRange() per consort radar
       │                                      └─ RadarCalculator.createRadarEcho()
       │                                           ├─ SPEAR.RCS EvaluateDynamicRcs()
       │                                           ├─ SPEAR.EW  DirectionalJammingPatch (10 jammers + EMI)
       │                                           └─ SPEAR.Radar RadarChaffMath.EvaluateMonostatic (ALL C clouds)
       ├─ SPEAR.EW  DatalinkEwPatch → EwDatalinkManager / RelayManager O(M × U × (Links + J))
       ├─ SPEAR.Seeker SarhAndCommandConnectionPatch → EvaluateFull + 2× EvaluateOneWayPathAttenuationDb (ALL C)
       └─ SPEAR.Seeker PhysicalChaffPatch → unthrottled PruneDead() (ALL C)

Vanilla FixedUpdate (60–120 wall-Hz @ 2× TC)
  ├─ Vanilla ObjectCalculationsJob (2,277 locked GetHeightAt/tick) ◄── LOCK CONTENTION ──► SPEAR.Seeker WaveHazard/LandNav (3k–6k/s)
  ├─ Vanilla SensorSystemECM.OnFixedUpdate (O(J×N) + IsLineOfSightBetween) ──► SPEAR.EW Postfix (2nd O(J×N) + IsLineOfSightBetween)
  ├─ Vanilla ActiveRadarSeeker (O(M×N×J) + raycasts) ──► SPEAR.RCS + SPEAR.EW + SPEAR.Seeker (chaff + kinematics + reflection)
  └─ SPEAR.Guns CIWS (3× LocalVehicles scan @ 50 Hz) + EndShipStep CWT lookup on all 198 missiles
        └─ Frame > fixedDeltaTime → Unity stacks FixedUpdates → sim rate collapses
```

### Vanilla Sea Power's 5 Baseline Bottlenecks (`.game-ref/Seapower-Scripts/Seapower/`)
1. **`FixedUpdate` spiral of death at `2×` TC** (`Session.cs:40-41`, `GameTime.cs:61-83, 333-348`): `Time.timeScale = 2f` drives **120 `FixedUpdate`/s** (`0.0167 s`), dropping to **60 `FixedUpdate`/s** (`0.0333 s`) only after FPS < 30; unclamped Unity default `Time.maximumDeltaTime = 0.333 s` stacks up to **20–40 fixed ticks per rendered frame** before clamping sim rate.
2. **Unthrottled `SensorSystemECM.OnFixedUpdate`** (`SensorSystemECM.cs:118-194`): `O(J × N)` every `FixedUpdate`, removes `this`, calls uncached `TerrainUtils.IsLineOfSightBetween` (bypassing `UnitSensorCache`).
3. **Unthrottled `ActiveRadarSeeker`** (`Missile.cs:2159-2162`, `ActiveRadarSeeker.cs:58-246`): `O(M_active × N × J)` every `FixedUpdate`; near-100% `UnitSensorCache` misses (50 m reuse radius exceeded in `0.05–0.08 s` → `Physics.Raycast` + `RadarCalculator.createRadarEcho`).
4. **Per-frame `Missile.CheckRadioConnection()`** (`Missile.cs:2092, 3915-4115`): allocates `new Ammunition(_ap)`, calls `_launchPlatform.GetSensorRange(...)`, runs unmasked all-layer `Physics.RaycastNonAlloc` + `GetComponentInChildren<ObjectBase>()`, and allocates LINQ `.Any()`—**twice per frame** for pure RadioCommand (`RadioCommandTargetIllumination`, L4081).
5. **Global terrain lock contention** (`ObjectCalculationsJobScheduler.cs:62-104`, `ObjectCalculationsJob.cs:23-54`, `TerrainUtils.cs:1451-1522, 1625-1695`): schedules 11 `GetHeightAt` calls per airborne object/missile per `FixedUpdate` (~2,277 calls/tick), all serialized on static `lock (_lockGetHeight)` and `lock (_lockGetHeightAhead)`.

---

## 3. Wave 1 — Critical Cross-Pillar Multipliers

### 1A. `SPEAR.CEC`
- **Cache `CanPerformLaunchOnRemote` / `CooperatorSeesTarget`** ([CecCapability.cs](../../../src/SPEAR.CEC/CecCapability.cs#L968-L1071), [L2349-L2392](../../../src/SPEAR.CEC/CecCapability.cs#L2349-L2392)):
  - Add a short-TTL (`0.25–0.5 s`) per-`(shooterId, targetId, ammoKey)` cache invalidated on unit destruction, EMCON transition, sensor state change, and backwards-clock / mission reload.
  - Deduplicate back-to-back `EvaluateInteraction` + `ArePlatformsInDatalinkReach` so `ResolveRoute` executes once per consort pair.
  - Covers 15+ uncached callers in [RemoteEngagementPatch.cs](../../../src/SPEAR.CEC/Patches/RemoteEngagementPatch.cs) and [LaunchTimeCecPatch.cs](../../../src/SPEAR.CEC/Patches/LaunchTimeCecPatch.cs).
- **Throttle `HandoffPatch` before expensive sight checks** ([HandoffPatch.cs](../../../src/SPEAR.CEC/Patches/HandoffPatch.cs#L164-L315)):
  - Apply `RetryCooldownSeconds` / short evaluation throttle (`0.25 s`) **before** `IsPlatformInAirRadarEmcon`, `HasLocalRadarSight` (`r.GetRange` for CW dishes), and `RadarCanSee`, while still immediately catching `ConnectionLost` or destroyed-radar transitions.
- **Eliminate duplicate `RefreshAndSyncConsortRadars` + closure alloc** ([RemoteEngagementPatch.cs](../../../src/SPEAR.CEC/Patches/RemoteEngagementPatch.cs#L340-L425), [CecCapability.cs](../../../src/SPEAR.CEC/CecCapability.cs#L1894), [L2157-L2177](../../../src/SPEAR.CEC/CecCapability.cs#L2157-L2177)):
  - Guard re-entry when `GetSensorRange` calls `GetMaxRangeForFCR`.
  - Replace `ammoInjected.RemoveWhere(s => ...)` closure with a zero-GC scratch list loop, and skip `SyncConsortIlluminatorsToAmmo` when the consort radar set and ammo have not changed.
- **Realism invariant:** Zero change to CEC horizon, datalink compatibility, or consort radar eligibility—pure memoization & redundant-call elimination.
- **Regression tests:** `SPEAR.CEC.Tests` (cache invalidation on death/EMCON/sensor disable/mission reload, immediate handoff on dead radar, ammo-sync parity).

### 1B. `SPEAR.Seeker`
- **Fix broken `TerrainUtils.GetHeightAt` throttling** ([SeaSkimmerWaveHazardPatch.cs](../../../src/SPEAR.Seeker/Patches/SeaSkimmerWaveHazardPatch.cs#L74-L109), [L194-L213](../../../src/SPEAR.Seeker/Patches/SeaSkimmerWaveHazardPatch.cs#L194-L213), [LandAttackNavPatch.cs](../../../src/SPEAR.Seeker/Patches/LandAttackNavPatch.cs#L48), [L260](../../../src/SPEAR.Seeker/Patches/LandAttackNavPatch.cs#L260)):
  - Cache per-missile `IsOverWater` + timestamp even when `!eval.IsAtRisk && !eval.AdaptiveFloorActive` (avoiding L106 early-return / L206 discard that hits `_lockGetHeight` at 50 Hz × 2), or reuse vanilla `missile.TerrainHeightInUnity` where valid.
  - Cache per-missile aimpoint-over-land flag at `LandAttackNavPatch.cs:48` (recompute only if `AimPointGeoPosition` moves) and throttle `GroundY` at `0.25–0.5 s` at `L260`.
- **Route `ChaffCloudManager.PruneDead()` through throttled `EnsurePruned()`** ([PhysicalChaffPatch.cs](../../../src/SPEAR.Seeker/Patches/PhysicalChaffPatch.cs#L570), [L838](../../../src/SPEAR.Seeker/Patches/PhysicalChaffPatch.cs#L838), [L976](../../../src/SPEAR.Seeker/Patches/PhysicalChaffPatch.cs#L976)):
  - Enforce `ChaffCloudRegistry.EnsurePruned()`'s existing `1.0 s` prune cadence instead of scanning all `C` clouds per RF missile at 50–60 Hz.
- **Throttle `SarhAndCommand` chaff path attenuation + `EvaluateFull`** ([SarhAndCommandPropagationPatch.cs](../../../src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs#L441-L471), [L536-L565](../../../src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs#L536-L565)):
  - Cache per-missile `EvaluateFull` + 2× `EvaluateOneWayPathAttenuationDb` at `0.2–0.25 s` (~4–5 Hz) instead of every rendered frame / physics tick.
- **Throttle floating-wreck `Physics.Raycast` hooks** (`0.25–0.5 s` per `(missileId, wreckId)`) across [SeekerKinematicsPatch.cs](../../../src/SPEAR.Seeker/Patches/SeekerKinematicsPatch.cs#L463), [SarhAndCommandPropagationPatch.cs](../../../src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs#L372), [PhysicalIrFlarePatch.cs](../../../src/SPEAR.Seeker/Patches/PhysicalIrFlarePatch.cs#L599), and [TvSeekerPatch.cs](../../../src/SPEAR.Seeker/Patches/TvSeekerPatch.cs#L553).
- **Realism invariant:** Wave-crest hazard, radalt floor, land-attack drift, chaff attenuation, and floating-wreck LOS remain physically identical within sub-second sampling windows.
- **Regression tests:** `SPEAR.Seeker.Tests` (water/land transition across cached boundary, chaff attenuation parity, lifecycle cleanup on missile death & reload).

### 1C. `SPEAR.Radar` & `SPEAR.Core`
- **Bounding-sphere / half-space early-out in `RadarChaffMath`** ([RadarChaffMath.cs](../../../src/SPEAR.Core/RadarChaffMath.cs#L440-L480), [L579-L670](../../../src/SPEAR.Core/RadarChaffMath.cs#L579-L670), [RadarPropagationPatch.cs](../../../src/SPEAR.Radar/Patches/RadarPropagationPatch.cs#L516-L535)):
  - Reject clouds behind the radar/segment or outside perpendicular bounding radius with `O(1)` dot-product math before running ellipsoid quadratics and `Atan2`/`Asin`/`Acos`.
- **Eliminate `2 × O(R × T)` death sweeps** ([RadarLifecyclePatch.cs](../../../src/SPEAR.Radar/Patches/RadarLifecyclePatch.cs#L14-L25), [RadarStateManager.cs](../../../src/SPEAR.Radar/State/RadarStateManager.cs#L238-L282)):
  - Deduplicate `destroyObject` vs `OnDestroy` notifications and index `_trackEvals` by `targetUid` (or expire lazily) so `RemoveTarget` is `O(R_for_target)` instead of scanning 2k–6k entries twice per weapon death.
- **Realism invariant:** Mathematically identical monostatic and one-way chaff attenuation (strictly conservative culling bounds).
- **Regression tests:** `SPEAR.Core.Tests` + `SPEAR.Radar.Tests` (numerical parity between culled and unculled chaff math across randomized cloud geometries; death cleanup completeness).

### 1D. `SPEAR.EW`
- **Cache missile uplink jam load & selected relay** ([DatalinkEwPatch.cs](../../../src/SPEAR.EW/Patches/DatalinkEwPatch.cs#L13-L48), [EwDatalinkManager.cs](../../../src/SPEAR.EW/State/EwDatalinkManager.cs#L219-L242)):
  - Cache per `(missileId, guiderId)` for `0.25–0.5 s` with immediate invalidation on guider/missile death, jammer state transition, or mission reload.
- **Index `EwDatalinkRelayManager.Links` & single-tick gate** ([EwDatalinkRelayManager.cs](../../../src/SPEAR.EW/State/EwDatalinkRelayManager.cs)):
  - Index active links by hub/pair to replace `O(1024)` linear scans; run `Tick(now)` at most once per simulation step.
- **Throttle `SensorSystemEcmOnFixedUpdatePostfix`** ([JammerRegistryAndCleanupPatch.cs](../../../src/SPEAR.EW/Patches/JammerRegistryAndCleanupPatch.cs#L38-L106)):
  - Gate per-jammer cadence (`0.2–0.25 s`) and prefer `UnitSensorCache.UnitsHaveRadarlLOS` where valid instead of uncached `TerrainUtils.IsLineOfSightBetween` at 60–120 wall-Hz.
- **Optimize `EwC2AttackManager` & `DirectionalJammingPatch`** ([EwC2AttackManager.cs](../../../src/SPEAR.EW/State/EwC2AttackManager.cs#L120-L270), [DirectionalJammingPatch.cs](../../../src/SPEAR.EW/Patches/DirectionalJammingPatch.cs#L643-L644)):
  - Use `UnitSensorCache` where valid in `EwC2AttackManager` (`0.5 s` scan) and avoid unnecessary per-echo work in `DirectionalJammingPatch` friendly co-band EMI lookups.
- **Realism invariant:** Datalink drop probability, OTH/anti-jam relay selection, C2 isolation, and multi-beam jam coverage remain unchanged.
- **Regression tests:** `SPEAR.EW.Tests` (cache invalidation on death/EMCON/jammer change, relay link indexing parity, mission reload reset).

---

## 4. Wave 2 — Secondary Hot-Path Cleanup (Included Directly)

- **2A. Reflection & Hot Dict Lookups:**
  - Replace 50 Hz `FieldInfo.GetValue` with `AccessTools.FieldRefAccess` in [AegisTimeSharePatch.cs](../../../src/SPEAR.CEC/Patches/AegisTimeSharePatch.cs#L478), [L546](../../../src/SPEAR.CEC/Patches/AegisTimeSharePatch.cs#L546), and [SeekerKinematicsPatch.cs](../../../src/SPEAR.Seeker/Patches/SeekerKinematicsPatch.cs#L1353).
  - Cache `BallisticAbortActive` in `ActiveAntennaScope` ([SeekerKinematicsPatch.cs](../../../src/SPEAR.Seeker/Patches/SeekerKinematicsPatch.cs#L1068)).
- **2B. `SPEAR.Guns`:**
  - Add `if (unit == null || unit._obp == null) return;` guard in `DirectorCoordinator.EndShipStep` ([DirectorCoordinator.cs](../../../src/SPEAR.Guns/Runtime/DirectorCoordinator.cs#L568)) to eliminate ~10k–20k wasted `ConditionalWeakTable` lookups/s on missiles.
  - Share per-tick `EvaluateMountTrack` result between `RunAcquireTarget` and `RunCheckTarget` and collapse redundant `LocalVehicles` passes where behavior-equivalent ([CiwsTrackCoordinator.cs](../../../src/SPEAR.Guns/Runtime/CiwsTrackCoordinator.cs#L674-L965)).
- **2C. `SPEAR.RCS`:**
  - Cache `primaryTime` (from `MissileSimulator.GetAccelerationTimes`) on `UnitRcsProfile` ([DynamicRcsManager.cs](../../../src/SPEAR.RCS/Core/DynamicRcsManager.cs#L1049)).
  - Skip overlay-only trig/telemetry writes when `!DynamicRcsOverlay.IsOpen` ([RadarEchoAndAspectPatches.cs](../../../src/SPEAR.RCS/Patches/RadarEchoAndAspectPatches.cs#L141), [DynamicRcsManager.cs](../../../src/SPEAR.RCS/Core/DynamicRcsManager.cs#L790-L814)).

---

## 5. Bundled PR #76 `SPEAR.Guns` Hygiene Items

Two small follow-up catches from the post-merge audit of PR #76 (#71) to fold into this branch:

1. **Add `[Guns] Enabled = true` config toggle** ([SpearPlugin.cs](../../../src/SPEAR.Game/SpearPlugin.cs#L123-L126)):
   - Match all other 7 pillars (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`, `CIC`) using `BindPillar("Guns")` so players can toggle `Guns` off in `com.spear.seapower.cfg` (consistent with the permanent per-module `Enabled` toggle policy in `.agents/rules/project-management.md`).
2. **Add backwards-clock & mission-load reset guards on `DirectorCoordinator` observation caches** ([DirectorCoordinator.cs](../../../src/SPEAR.Guns/Runtime/DirectorCoordinator.cs)):
   - Guard `_sensorObsCaches`, `NextVisualEvalTime`, and `NextSpotterEvalTime` against backwards `GameTime.missionElapsedTime` jumps on save/load (`now < nextEvalTime && nextEvalTime - now <= interval + 0.5`).
   - Hook `ObjectsManager.Awake` (or mission reset) to call `DirectorCoordinator.Clear()` and `GunFeedCoordinator.Clear()` cleanly on mission reload.

---

## 6. Realism Guardrails & Verification Checklist

- **Strict realism invariance:** Every optimization in Waves 1–2 must be strictly behavior-preserving (memoization, indexing, conservative culling, reflection removal, duplicate-call elimination). Do **not** alter real-world sensor, weapon, chaff, EW, CEC, or gunnery physics/doctrine to chase FPS.
- **Offline verification:**
  - Targeted offline suites per touched pillar (`Core`, `CEC`, `EW`, `Radar`, `Seeker`, `Guns`, `RCS`) + new regression tests for every cache/culling/invalidation path.
  - Full `.\scripts\test-offline.ps1` and `.\scripts\build-package.ps1` (solo, never concurrent with another `.NET` run).
- **Multi-pass forensic audit:**
  - Pass 1: numerical/physics parity vs uncached math & boundary/NaN cases.
  - Pass 2: cache invalidation on death, EMCON, sensor disable, save/load backwards clock, mission reload, and config toggles; zero hot-loop GC/LINQ/locks.
  - Pass 3: Harmony patch signatures vs `.game-ref/Seapower-Scripts/` and cross-pillar interactions.
- **Post-fix live A/B verification:**
  - Deploy rebuilt `SPEAR.Game.dll` and re-run the exact 15-order `SPEAR-Seeker-06-Modern-IADS-Saturation.ini` (`2×` TC, `W1–W4`) benchmark against the Phase 0 Profile A & Profile B numbers recorded in [PERFORMANCE_BENCHMARK.md](PERFORMANCE_BENCHMARK.md).
- **PR workflow:**
  - Branch: `perf/issue-75-saturation-hotpaths` → open PR with `Fixes #75` → hold merge until manual QA passes.
