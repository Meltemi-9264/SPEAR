# Track quality, observable threat assessment & CIWS cueing

**Shipped on `main` (`0.32.0.0`, `[stable]` beta).** [Implementation plan](PHASE_3_IMPLEMENTATION_PLAN.md) · [Issue #70](https://github.com/lynhan4530/SPEAR/issues/70) · [Guns README](README.md)

## Architecture

- **Pure geometry & track state machines** (`src/SPEAR.Guns/FireControl/`):
  - `ObservableThreatMath.cs` — zero-allocation horizontal (XZ) CPA, closing-speed, 80° inbound cone, range-scaled weave corridor (`min(350 m, r · sin 8°)`), `1.5×` hold hysteresis, and private Ku-band dome range scaling (RCS, rain, jamming). Replaces all hidden seeker-intent reads (`CurrentIntendedTargetObject` / `_strongestSensorEcho`).
  - `CiwsTrackModel.cs` — `CiwsMountSensingClass` (`IntegralDomeClosedLoop`, `ExternalRadarDirected`, `UnassistedOptical`), `CiwsTrackStateKind` (`None`, `Cued`, `LocalTrack`), `CiwsTrackSource` (`None`, `SharedCue`, `DirectorRadar`, `IntegralDome`, `OwnVisual`), and `CiwsTrackLedger` keeping `LocalTrackStartTime` cleanly separate from vanilla OODA `_trackStartTime`.
- **Runtime coordinator** (`src/SPEAR.Guns/Runtime/CiwsTrackCoordinator.cs`):
  - `ConditionalWeakTable` tracking per `WeaponSystemCIWS` and per-ship Ku-band dome scan cache (`0.25 s` cached radar/visual/LOS/dome checks; zero per-frame allocations).
  - Enforces `ReactionTime.UsesLocalPlotOnly` (EW C2 isolation) and `HasLiveTrack && !IsDormant` across all three `AquireTarget` loops (`missiles`, `_advancedCiws`, weapons-free `Vehicles`).
  - `IntegralDomeClosedLoop` mounts (`MK15` / `MK15_Blk1`) retain private short-range Ku-band search/track under EMCON without leaking contacts to the ship `PlottingTable`. Non-targeting `Search` radars attached by Workshop mods (e.g., Euromod `eu_Mk15_blk0_radar`) do not veto `IntegralDomeClosedLoop`; light guns (`Oerlikon_20mm`) remain `UnassistedOptical`.
  - `ExternalRadarDirected` mounts (`AK630` + `Bass_Tilt`) allow early turret pre-slew on a shared taskforce cue (`Cued` / `SharedCue`) with `localTrackAge = 0` and fire blocked until the leased director passes `CheckTargetIsDetectableByRadar` (`LocalTrack` / `DirectorRadar`) or local visual observation (`OwnVisual`) is available in `Manual` mode.
- **Harmony patches & Phase 2 seam** (`src/SPEAR.Guns/Patches/`, `src/SPEAR.Guns/Runtime/`):
  - `TrackAndCuePatches.cs` — Harmony prefixes on `WeaponSystemCIWS.AquireTarget`, `CheckTarget`, `HoldsCurrentEngagement`, and auto-only `ProcessEngageTask` (evaluating airborne `WeaponBase` CPA before `y < 0` surface checks; preserving explicit player orders and bypassing air units).
  - `DirectorLease.cs` & `DirectorCoordinator.cs` — `IsLocalTrack` tie-break priority in idle single-channel director arbitration plus read-only active director queries.
  - `CiwsMountState.cs`, `FiringLoop.cs`, `ArrivalGuards.cs`, `MountLifecycle.cs` — `AimPermission` gates `BeginEngagement` on `CanFireOnTarget`; `TrackFire` / `TrackAge` inject `LocalTrackStartTime`; `ObserveIncrement` gates blind `Manual` walk-on; `LoadStateFromFile` clears mount track state cleanly.
- **QA telemetry** (`tools/SPEAR.QA/GunsProbe.cs`):
  - Exposes read-only `sensingClass`, `trackState`, `trackSource`, `localTrackAge`, `cpaMeters`, `hasLiveOwnTrack`, `hasLiveSharedCue`, and `canObserveWalkOn` per CIWS mount.

## Key Invariants & Pitfalls

- `src/SPEAR.Guns/` must remain zero-dependency on `SPEAR.Core`, `SPEAR.Radar`, and `SPEAR.EW` (compiled standalone by `tests/SPEAR.Guns.Tests`).
- `BuildBurstContext` cannot be transpiled under HarmonyX in the `.NET Framework 4.8` offline test fixture (`TypeLoadException`); local track age injection lives in `CiwsMountState.TrackAge` (`ArrivalGuards` / `TrackFire`).
- `CiwsTrackRuntime.HasEvaluated` prevents `CanFireOnTarget` from blocking isolated unit/fixture mounts before `EvaluateMountTrack` has run.
- `WeaponSystemCIWS` missile self-defense (`Pass 1a` & `Pass 1b`) runs regardless of ship `WeaponStatus` (`Hold`/`Tight`/`Free`); only `Pass 3` (`Vehicles`) checks `WeaponStatus == Free`.
- In `ProcessAutoEngageTask`, airborne `WeaponBase` CPA checks must run before `target.getUnityPosition().y < 0f`.

## Offline Verification

`dotnet run --no-restore --project .\tests\SPEAR.Guns.Tests -c Release` and `.\scripts\test-offline.ps1`:
- `ObservableThreatMath + CiwsTrackLedger` (`U01–U14`): **0 B allocated** steady-state.
- `DirectorLease + GunSplashLedger`: **0 B, 1 ms**.
- `8 ledgers, 80,000 charges`: **0 B, 11 ms**.
- Isolated Harmony detours (`H01–H09`, plus `H03b` Euromod `Search` radar regression): **171 assertions passed** (`39` Guns hooks installed, rolled back on conflict, reinstalled).
- Accounting and installed IL checks: **50,978 assertions passed**.

## Live In-Game Verification (Steam `[stable]` build `27444012`, Keel `0.9.1`, `0` SPEAR/Guns errors)

| Case | Result | Measured Evidence |
| --- | --- | --- |
| **F01** Escort overflight | **PASS** | `Spruance` fired `RGM-84A [id=23]` at `Perry #53` behind `Ticonderoga`; `Ticonderoga MK15` acquired and engaged overflying missile cleanly. |
| **F02** Abeam passing non-threat separation | **PASS** | Controlled run (`SPEAR-Guns-00-01-Quiet.ini`): target `Ticonderoga#12` (`Hold`, `emcon: true`) acquired `RGM-84A [id=36]` (`LocalTrack`/`IntegralDome`, `cpaMeters: 27.75 m`, `localTrackAge: 4.86 s`) and fired **184 rds** (`1360 → 1176`); passing escort `Ticonderoga#1` (`Hold`, `SPY-1A` ON, ~945 m south) stayed at **`1550 / 1550` (`0` rds)**, `trackState: "None"`. |
| **F03** Pop-up Harpoon | **PASS** | Continuous `LocalTrack` (`IntegralDome`, `cpaMeters: 4.65 m`, `localTrackAge: 7.00 s`), fired **200 rds** (`1501 → 1301`) through climb and dive. |
| **F04a** Shared cue → `Bass_Tilt` local lock → fire | **PASS** | `SPEAR-Guns-00-07-Shared.ini` at `02:00` Overcast + heavy rain/fog (`fogDensity: 0.905`, `sunlightIntensity: 0.001`). **Stage A (`Bass_Tilt` OFF):** `Udaloy` `WS10`/`WS11` held `Cued` (`SharedCue`), `localTrackAge: 0.0`, `canObserveWalkOn: false`, `2000 / 2000` rds (0 blind night fire). **Stage B (`Bass_Tilt` ON only):** upgraded to `LocalTrack` (`DirectorRadar`), `Director 1.5`, fresh `localTrackAge: 1.93 s`, fired **81 rds each** (`2000 → 1919`, `162` rds total) and shot down `[59] Il-38`. |
| **F04b** Night `Bass_Tilt` OFF | **PASS** | Immediately downgraded to `Manual 0.45`, `Cued` (`SharedCue`), `localTrackAge: 0.0`, `isFiring: false` (zero blind night fire). |
| **F05** Daylight `Manual` fallback | **PASS** | Promoted to `LocalTrack` (`OwnVisual`), `canObserveWalkOn: true`, `localTrackAge: 2.89 s`. |
| **F06** Phalanx EMCON Ku-band dome | **PASS** | `Ticonderoga` at `02:00` Overcast, all 11 radars OFF, `emcon: true`: `WS9` reported `IntegralDomeClosedLoop`, `LocalTrack` (`IntegralDome`), `hasLiveOwnTrack: false`, `hasLiveSharedCue: false`, fired **200 rds**; ship `PlottingTable` received no phantom radar contact. |
| **F07** `Oerlikon_20mm` negative control | **PASS** | `rn_ddg_bristol` `WS4` stayed `UnassistedOptical` (`OwnVisual`); explicit order fired `60 → 11` rds. |
| **F08** Stale drop & restore | **PASS** *(live reset + offline `U10`)* | `localTrackAge` reset cleanly (`4.55 s → 1.92 s`) on `Manual → Director`; full dormancy drop verified offline (`U10`). |
| **F09** EW C2 `UsesLocalPlotOnly` | **Offline verified (`H04`)** | Enforced across all three `AquireTarget` loops and verified in isolated detour `H04`. |
| **F10** Phase 2 split & mode switch | **PASS** | `SPEAR-Guns-00-10-Staggered.ini`: `WS11` `DirectorRadar` (`28.76 s`) → `Bass_Tilt` OFF → `Manual` (`2.00 s`) → `Bass_Tilt` ON → `WS10` `DirectorRadar` (`1.93 s`, reset from `30.76 s`) & `WS11` `Manual` (`1.93 s`). |
