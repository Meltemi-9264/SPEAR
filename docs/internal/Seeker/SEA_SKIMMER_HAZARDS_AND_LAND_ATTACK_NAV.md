# Sea-Skimmer Wave-Crest Strike Risk & Land-Attack Navigation Degradation

[Seeker Docs](README.md) | [Issue #32](https://github.com/lynhan4530/SPEAR/issues/32)

## 1. Overview

Adds two physically grounded, zero-GC terminal/navigation realism systems to `SPEAR.Seeker`:

1. **Sea-Skimmer Wave-Crest Strike Risk & Adaptive RADALT** (`SeaSkimmerHazardMath.cs`, `SeaSkimmerWaveHazardPatch.cs`)
2. **GNSS / TERCOM / DSMAC Land-Attack Navigation Degradation** (`LandAttackNavProfile.cs`, `LandAttackNavMath.cs`, `LandAttackNavPatch.cs`)

---

## 2. Sea-Skimmer Wave-Crest Strike Risk

### Physics Model (Rayleigh/Forristall + Inhomogeneous Cox Process)
- **Sea-state wave heights:** WMO `SeaStateTable.GetSignificantWaveHeightMeters` (`Hs`) and `WavePeriodSeconds` (`Tp`).
- **Deep-water wavelength & encounter rate:**
  - `Lw = max(15 m, 1.56 * Tp^2)`, `Cw = 1.56 * Tp`
  - `fEnc = clamp((V_mps + 0.5 * Cw) / Lw, 0.1, 15.0)` Hz
- **2nd-order Stokes/Forristall crest exceedance:**
  - `alphaC = 0.58` (crest height above MSL)
  - `P_crest = exp(-2 * (alt_m / (alphaC * Hs))^2)`
- **Autopilot non-avoidance factor (`kAvoid`):**
  - `LegacyAnalog`: `0.045` (Cold War analog radalt / SACLOS / optical skimmers: `MM38`, `AM39`, `SM39`, `RGM-84A/C/D`, `Sea Skua`, `Penguin Mk2`, `P-270`, `YJ-8`)
  - `ModernDigital`: `0.012` (modern digital/adaptive radalt: `MM40 B3`, `NSM`, `JSM`, `LRASM`, `RBS15 Mk3/4`, `Kh-35U`, `Oniks`, `BrahMos`, `YJ-18/83/12`, `Kalibr`, `Harpoon B2`)
  - Supersonic pitch-lag multiplier for `V > 700 kt`: `1 + clamp((V - 700) / 900, 0, 1.2)`
- **Time-step invariant Cox survival:**
  - Each missile draws a deterministic `Exp(1)` survival budget via `SplitMix64(missileUid, launchBucket)`.
  - `HazardAccum += lambda * dt`. Ditching triggers when `HazardAccum >= SurvivalBudget`, calling `Missile.Destruction(..., createBlastzone: false)` at `y = 0` (`SURFACE_SPLASH`).

### Adaptive Sea-State Floor
- **ModernDigital** sea-skimmers in `SeaState >= 4` automatically raise their minimum trajectory floor via `SetMissileCourse`:
  `floor_m = 0.85 * Hs + 1.5`
- **LegacyAnalog** sea-skimmers hold their fixed authored altitude (no adaptive lift).

### Safety Guards (Strictly Zero Hazard)
- `tier == None` or altitude > `1.35 * Hs + 1.5` or `SeaState < 3`
- Over land (`TerrainUtils.GetHeightAt > 0.001`)
- Launch transient (`flightTime < 4.0 s`), pop-up (`_poppingUp`), climb/dive (`|pitch| > 15°`)
- Final hull-impact zone (`horizontalDistToTarget < 220 m`)

---

## 3. Land-Attack Navigation Degradation

### Historical Capability Matrix (`LandAttackNavClassifier`)

| Family / IDs | Modes | GNSS Tier | Notes |
|---|---|---|---|
| `usn_rgm-109c`, `usn_ugm-109c` (TLAM-C Block II) | `INS \| TERCOM \| DSMAC` | `None` | Historically **no GPS** on Block II |
| `*109c3*` (TLAM-C Block III) | `INS \| GNSS \| TERCOM \| DSMAC` | `EarlyMilitaryOrCommercial` | First GPS-aided Tomahawk |
| `*109e*`, `*109m*`, `*tlam*` (Block IV/V) | `INS \| GNSS \| TERCOM \| DSMAC` | `ModernCrpaMCode` | +12 dB AJ margin vs early |
| `usaf_agm-86c`, `*calcm*` | `INS \| GNSS` | `EarlyMilitaryOrCommercial` | TERCOM removed in CALCM conversion |
| `kh-55`, `rk-55`, `ss-n-21`, `as-15` | `INS \| TERCOM` | `None` | Soviet Cold War ALCM/SLCM |
| `KH-101`, `kh-555`, `3m14`, `ss_n_30`, `cj_10`, `cj_20`/`kd_20`, `yj-18c`/`yj18_sub` | `INS \| GNSS \| TERCOM \| DSMAC` | `ModernCrpaMCode` | Modern tri-mode LACMs |
| `mdcn` (SCALP Naval) | `INS \| GNSS \| TERCOM \| DSMAC \| TerminalIir` | `ModernCrpaMCode` | Retains DSMAC when load order overrides `GuidanceType=None`; yields to active seeker |
| `scalp`, `storm_shadow`, `kepd`, `taurus` | `INS \| GNSS \| TERCOM \| TerminalIir` | `ModernCrpaMCode` | Yields to IR/IIR lock on terminal |
| `agm-158a/b`, `jassm`, `agm-154c`, `agm-84k`, `slam` | `INS \| GNSS \| TerminalIir` | `ModernCrpaMCode` | Yields to IR/IIR lock on terminal |
| `gbu-31/32/38`, `jdam`, `agm-154a`, `b-2_jsow` | `INS \| GNSS` | `EarlyMilitaryOrCommercial` | Pure GNSS/INS |
| `gbu-39`, `prsm`, `atacms` | `INS \| GNSS` | `ModernCrpaMCode` | Modern anti-jam GNSS/INS |
| `shahed_136`, `geran` | `INS \| GNSS` | `EarlyMilitaryOrCommercial` | High IMU drift (`2.2 m/s`) |

Non-LACMs (ATGMs, SAMs, pure ASuW missiles such as `fr_as12`, `usa_bgm-71*`, `usn_rim-66*`, `fr_mm-38`, `usn_rgm-109b`) strictly return `LandAttackNavProfile.None`.

### External Profile Overrides
`seeker_profiles.ini` / `seeker/*.ini` supports `[LandAttackNav:<ammoId>]`:
- `HasGnss`, `HasTercom`, `HasDsmac`, `HasTerminalIir` (`bool`)
- `GnssAntiJamTier` (`None`, `EarlyMilitaryOrCommercial`, `ModernCrpaMCode`)
- `ImuDriftMetersPerSec` (clamped `[0.05, 10.0]`)
- `NominalCepMeters` (clamped `[1.0, 200.0]`)

### Degradation & Fallback Rules
1. **L-band GNSS Jamming (`1.0 s` throttled):** Queries `DynamicEwMod.State.EwJammerRegistry.ActiveJammers` for hostile radiating strictly `L_Band` jammers with LOS using free-space L1 (`1.575 GHz`) Friis J/S (`10*log10(ERP_W / d_nm^2) + 56.26 dB`). `EarlyMilitaryOrCommercial` jams at `58 dB` J/S; `ModernCrpaMCode` requires `72 dB` J/S.
2. **TERCOM Relief Gate (`0.5 s` throttled terrain sample):** Rolling two-bucket `~2.5 km` relief window over land. Flat terrain (`< 12 m` relief) or open water denies TERCOM fixes; `>= 45 m` relief gives full fix quality pulling CEP toward `~30–35 m`.
3. **DSMAC Optical/Weather Gate (`<= 4 nm` terminal):** Checks daylight/strobe altitude (`< 250 m` night strobe retains `0.80`), MSL cloud deck below missile, fog, snow, and rain (`DsmacCep / max(0.25, q)` equilibrium). Clear lock tightens CEP toward `~6–8 m`.
4. **INS Fallback Drift:** When no aid is active, CEP drifts linearly by `ImuDriftMetersPerSec` up to `MaxDriftMeters`, slewed horizontally (`60 m/s`) onto `Missile._currentKnownTargetPosition` clamped at surface height (`pos.y = max(0, groundY)` when `AppliedOffsetMeters > 2.0 m`).
5. **Terminal IIR / TV Yield:** Missiles with `TerminalIir` yield (`AppliedOffsetMeters = 0`) unconditionally once `_seeker._lockedOnTarget != null` so active IIR/TV homing owns terminal guidance cleanly.

> **Additional Workshop & saturation QA:** See [SEA_SKIMMER_AND_LAND_NAV_TEST_TABLE.md](SEA_SKIMMER_AND_LAND_NAV_TEST_TABLE.md) (Tables A–E, incl. `WS-01`–`WS-20` across 5 Workshop/IADS missions up to `198` live weapons vs `Type 055 2026`, `Type 052D P4`, `Gorshkov 22350`, `S-400`, `KJ-500`, `Y-9LG`, `J-16D`, `E-2D`, and `EA-18G 2020`).

---

## 4. Manual & Automated QA Checklist (`SPEAR-Seeker-06-WaveHazard-LandNav.ini`)

| ID | Check | Expected Observation | Status |
|---|---|---|---|
| `SK6-01` | Fire `MM38` Exocets (`7 ft` terminal) in **Sea State 6** | `Ctrl+Shift+F7` shows `Active Sea-Skimmers` with `LegacyAnalog`, `P10s` hazard, and `[WAVE RISK]` badge; some rounds ditch with `SURFACE_SPLASH` and log `ditched into wave crest`. | **PASS** *(Live 2026-12-27: `fr_mm-38` `#116`/`#117` entered `waveCrestRiskEvents=2` at `1.9 m` / `4.3 m` alt in SS6; `RGM-84C` `#102` ditched in SS8 `waveCrestStrikeEvents=1`, fixed `:0.1`→`:F1` log format)* |
| `SK6-02` | Fire `RGM-84C` Harpoons (`15 ft` terminal) in **Sea State 6–8** | Noticeably lower hazard / higher survival rate than `7 ft` Exocets in SS6; elevated risk & ditching in SS8. | **PASS** *(Live 2026-12-27: 4× `RGM-84C` survived SS6 safely, 1/4 ditched in SS8 at `9.1 m`, 3/4 hit `Bditelnyy`)* |
| `SK6-03` | Fire `RGM-109C` TLAM-C Block II vs coastal/inland installation | Native badge shows `INS/TERCOM/DSMAC`; `Ctrl+Shift+F7` tracks `TERCOM` / `DSMAC` / `INS` state without falsely marking `GNSS JAM`. | **PASS** *(Live 2026-12-27: `landNavRecords` tracked `#70`/`#74`; `tercomFixEvents=14`, `tercomFlatDeniedEvents=14`, `dsmacLockEvents=2`; immune to `Tu-16P` L-band jammer)* |
| `SK6-04` | Fire `AGM-86C` CALCM near an active Red L-band jammer | Native badge shows `INS/GNSS (Early)` and transitions to `[GNSS JAM -> INS ...m]` with growing CEP offset when within jammer LOS. | **PASS** *(Live 2026-12-27: `gnssJammedEvents=2` on `#163`/`#164` only under `Tu-16P` `Buket_OECM`, zero false jams on TLAM-C Block II)* |
| `SK6-05` | Toggle **Fog / Snow** via F10 Environment during TLAM-C terminal approach | `DSMAC` drops to `[DSMAC WX ...m]` and `DSMAC Wx` counter increments in `Ctrl+Shift+F7`. | **PASS** *(Live 2026-12-27: `isFog=true` → `dsmacWeatherDegradedEvents=2`; `isFog=false` → `dsmacLockEvents=2`)* |
| `SK6-06` | Scene reload / restart mission | All wave-hazard and land-nav counters and active tables cleanly reset to `0`. | **PASS** *(Live 2026-12-27: `waveCrestRiskEvents` reset `4→0`, all arrays `[]` on `load_mission` reload)* |
