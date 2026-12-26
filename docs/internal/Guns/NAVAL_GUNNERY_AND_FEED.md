# Naval gunnery observation conditions & ready-load feed

**Shipped on `main` (`0.34.0.0`, `[stable]` beta).** [Implementation plan](PHASE_4_IMPLEMENTATION_PLAN.md) · [Roadmap](GUNS_ROADMAP.md) · [Source review](GUNS_SOURCE_REVIEW.md) · [Issue #71](https://github.com/lynhan4530/SPEAR/issues/71)

## Architecture

- **Pure domain models** (`src/SPEAR.Guns/FireControl/` — zero Unity/game dependencies, `0 B` steady-state allocations):
  - `GunObservationModel.cs` — `GunObservationSource` (`None`, `OwnRoundTrackingRadar`, `OwnRadar`, `OwnVisual`, `ThirdPartySpotter`), clamped light factor (`[0, 1]`), doctrinal spotter ceiling (`0.95` own sensors, `0.85` stationary/slow `<= 5 kt` third-party, `0.65` moving `> 5 kt` third-party), `+5.0 s` voice-relay delay, `0.5×` spotter bonus scale, and spotting-gate exit rules.
  - `GunSplashLedger.cs` — expanded `256`-slot ring buffer (`DefaultCapacity = 256`) recording `FireTime`, `FullTof`, and `DeferredToImpact` with lockstep `_pendingSplashes` overflow trimming and single-shot mid-flight round-tracking-loss deferral.
  - `GunFeedReplenisher.cs` — continuous lower-hoist replenisher (`16.0 rpm` = `3.75 s/rd`) clamped to `[0, min(maxReady, magazineTotal)]`, zeroing accumulator when full/offline/inoperable/paused.
- **Runtime coordinators** (`src/SPEAR.Guns/Runtime/`):
  - `DirectorCoordinator.cs` — cached (`0.25 s`) radar detection via `WeaponSystem.CheckTargetIsDetectableByRadar` (rejecting `Role.Air` on surface targets and `Role.Surface` on air targets; read-only previews skip live dish-FOV checks), cached (`0.25 s`) own visual/EO/IR observation paired with `UnitSensorCache.UnitsHaveDirectlLOS`, cached (`0.5 s`) third-party visual spotter scan across `Taskforce` typed lists (blocked by EW `UsesLocalPlotOnly`), `StepSensorNavalSolution`, `NeedsGunSpottingFire`, deferred `ProcessGunSplash`, and `RecordGunSplash` stamping `_canFireSpotShotTime` only after an actual shot fires.
  - `GunFeedCoordinator.cs` — strict exact-fit qualification for unmodified stock `MK45` (`Vessel`, associated magazine, `MK45`, `20` ready, `20 rpm`, `60 s` reload, unshared reload), suppressing batch `StartReload()` when reserve > 0, disabling `CanForceReload()`, and clearing legacy mid-reload save lockouts on load.
- **Harmony patches** (`src/SPEAR.Guns/Patches/`):
  - `DirectorControlPatches.cs` — extends `GunFixedUpdateDirectorPatch` (`Prefix` hoist tick) and `GunRecordSplashPatch` (removes premature `stfld _canFireSpotShotTime` before `_shellReloadTime`), adds `SensorNavalSolutionPatch` (`SensorSystem.OnUpdate` transpiler), `GunNeedsSpottingFirePatch`, `GunStartReloadPatch`, and `GunCanForceReloadPatch`.
  - `CheckedBody.cs` — compares `OpCodes.Switch` `Label[]` operands by destination index instead of array reference.
  - `MountLifecycle.cs` — calls `GunFeedCoordinator.OnWeaponLoaded` on `WeaponSystem.LoadStateFromFile`.
- **QA telemetry** (`tools/SPEAR.QA/GunsProbe.cs`):
  - Exposes read-only per-gun `observationSource`, `spotCeiling`, `continuousHoist`, `readyRounds`, `magazineTotal`, `isReloading`, and `remainingReloadTime`.

## Key Invariants

- `src/SPEAR.Guns/` remains zero-dependency on `SPEAR.Core`, `SPEAR.Radar`, `SPEAR.EW`, and `SPEAR.CEC`.
- Third-party spotting requires live `IsObservedByVisual` on a living, non-submerged friendly unit and active C2 (`!ReactionTime.UsesLocalPlotOnly`).
- `MK75`, `MK42`, multi-barrel feeds (`AK-130`, `AK-725`, `MK33`), and all Workshop overrides (`MK45_Mod4`, `OTO127`, `OTO76_SR`, etc.) retain exact native batch reload cycles.
- Read-only UI previews (`_gunPreviewTarget != null`) never fail due to parked radar dish FOV and never mutate leases.

## Third-Party Mod Compatibility

- **`AlternativeWeaponsControl` (Workshop `3820312586`):** Also patches `WeaponSystemGun.OnUpdate`, `NeedsSpottingFire`, `CanObserveFallOfShot`, `GetFireControlSensor`, `activatePreLaunchGuidance`, and `WeaponSystem.EndEngageTask(bool)` (`EndTaskPrefix`/`EndTaskPostfix`).
- When `[Guns] OverrideOverlappingGunMods = true` (default in `com.spear.seapower.cfg`), `GunsPlugin.ReclaimOverlappingGunControl` automatically yields only those overlapping AWC gun fire-control hooks to SPEAR at startup while preserving all unrelated AWC features (UI, Weapons Tab, Standing Orders, Point Fire, SAM controls, and `EndEngagePrefix` missile repeat). Setting `OverrideOverlappingGunMods = false` leaves AWC hooks untouched and logs a one-time compatibility warning.

## Live In-Game Verification (Steam `[stable]` `0.9.3-261216b`, `SPEAR 0.34.0.0`, `43` Guns hooks, `0` patch/Guns errors, `96.8 FPS` / `11.18 ms`)

| Case | Scenario | Status |
| --- | --- | --- |
| `G01` | `usn_cg_ticonderoga` `WS7` Mk 45 continuous hoist (25+ shots) | **PASS** *(26 shots, `magazineTotal: 600 → 574`, `readyRounds: 15`, `isReloading: false`, `remainingReloadTime: 0.0`, `continuousHoist: true`, zero 60 s blackout; `WS8` untouched `20/600`; screenshot `185720_747.png`)* |
| `G02` | `usn_ffg_oliver_hazard_perry` `WS4` Mk 75 native batch reload (85+ shots) | **PASS** *(`continuousHoist: false`, `readyRounds: 80 → 54 → 1 → 0`, `magazineTotal: 450 → 370`, entered native batch reload `isReloading: true`, `remainingReloadTime: 55.49 s`)* |
| `G03a` | Night (`02:00` Overcast) radar OFF vs ON observation & solution gating | **PASS** *(With AWC overlapping FC keys disabled: Radar OFF `activeRadarCount: 0` → `observationSource: "None"`, `canObserveFallOfShot: false`, `solution: 0.0` strictly across 15 s while `WS7` fired 6 rounds `600 → 594`, zero spotting starvation; `SPQ-9` ON → `OwnRoundTrackingRadar`, `spotCeiling: 0.95`, `solution → 0.831`)* |
| `G03b` | Third-party visual `SH-60B` spotter (`0.85`/`0.65` cap, `+5 s` relay) vs unobserved | **PASS** *(`activeRadarCount: 0`, `observationSource: "ThirdPartySpotter"`, `spotCeiling: 0.85`, `canObserveFallOfShot: true`, `solution` climbed only from splashes `0.0 → 0.0738 → 0.1737` on `WS7` and `0.0 → 0.0165` on `WS8`; screenshot `200528_487.png`)* |
| `G04` | Mid-flight `A → B` target switch (`[21] → [22]`) while rounds airborne | **PASS** *(`WS7` reset `solution: 0.1737 → 0.0` immediately on switch with `pendingSplashes: 1` airborne; with radars OFF `solution` remained strictly `0.0` across 15 s / 5 more rounds `593 → 588`, zero stale splash credit leaked to `[22]`; screenshot `200709_147.png`)* |
| `G05` | Save/Load & offline/damage continuity on `MK45` | **PASS** *(`qa_guns_p4_mk45.sav` restored at `74.9 FPS` with `WS7` `readyRounds: 15`, `magazineTotal: 574`, `continuousHoist: true`, `isReloading: false`, `0` stale director leases)* |
