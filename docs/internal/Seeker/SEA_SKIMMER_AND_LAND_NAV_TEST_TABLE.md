# Sea-Skimmer Wave-Crest Hazard & Land-Attack Nav — Comprehensive Test Table

[Seeker Docs](README.md) | [Design Spec](SEA_SKIMMER_HAZARDS_AND_LAND_ATTACK_NAV.md) | [Issue #32](https://github.com/lynhan4530/SPEAR/issues/32)

> **Automated QA status:** Live QA **PASSED** (2026-12-27, Sea Power `[stable]` `0.9.3-261216b`, `SPEAR 0.33.0.0`, `patchErrors=0`, `0` SPEAR errors). Vanilla (`SPEAR-Seeker-06-WaveHazard-LandNav.ini`, `121 FPS`) + 5 Workshop/IADS live QA missions (`SPEAR-Seeker-06-Workshop-Skimmers.ini`, `SPEAR-Seeker-06-Workshop-LandNav.ini`, `SPEAR-Seeker-06-Workshop-Round3.ini`, `SPEAR-Seeker-06-Workshop-Saturation.ini`, `SPEAR-Seeker-06-Modern-IADS-Saturation.ini`, `24–81 FPS` up to `198` live weapons) all verified. Offline suite: `tests/SPEAR.Seeker.Tests/WaveHazardAndLandNavTests.cs` (`0 B GC`, 990-munition sweep).

---

## Table A — Core Sea-Skimmer Wave-Crest Hazard Cases

| ID | Scenario / Edge Case | Inputs / Conditions | Expected Result | Verified |
|---|---|---|---|---|
| `WH-01` | Calm & slight seas | `SS0–SS3`, `7 ft` (`2.13 m`) `MM38` Exocet, `620 kt` | Strictly `HazardRatePerSec == 0` | Offline |
| `WH-02` | Heavy sea legacy terminal | `SS5` (`Hs = 3.25 m`), `7 ft` `MM38`, `620 kt`, `23 s` | Realistic strike risk (`8% < P23 < 85%`), `IsAtRisk = true` | Offline |
| `WH-03` | Very rough sea monotonicity | `SS6` (`Hs = 5.0 m`) vs `SS5`, `7 ft` `MM38` | `P23(SS6) > P23(SS5)` | Offline |
| `WH-04` | Cruise altitude safety | `33 ft` & `50 ft` cruise in `SS6` | Strictly `HazardRatePerSec == 0` | Offline |
| `WH-05` | `15 ft` Harpoon 1C scaling | `15 ft` (`4.57 m`), `540 kt` in `SS5` vs `SS7` | `SS5 < 0.005/s`; `SS7 > 10× SS5` | Offline |
| `WH-06` | Supersonic pitch-lag scaling | `7 ft`, `1555 kt` (`P-270M`) vs `600 kt` in `SS6` | Supersonic hazard `> 3×` subsonic | Offline |
| `WH-07` | Legacy analog no adaptive lift | `fr_mm-38` / `fr_mm-40_block1/2` in `SS6` | `ComputeAdaptiveMinAltMeters == 0` | Offline |
| `WH-08` | Modern digital adaptive floor | `fr_mm-40_block3`, `NSM`, `LRASM` in `SS3` vs `SS6` | `0 m` in `SS3`; `>= 0.85*Hs + 1.5 m` (`>= 5.75 m`) in `SS6` | Offline |
| `WH-09` | Modern digital lower residual risk | `ModernDigital` vs `LegacyAnalog` at same `7 ft`, `SS6` | Modern `< 0.35×` legacy hazard | Offline |
| `WH-10` | Safety guards (all 6) | Over-land, `flightTime < 4 s`, `_poppingUp`, `|pitch| > 15°`, `dist < 220 m`, `alt <= 0` | Strictly `HazardRatePerSec == 0` | Offline |
| `WH-11` | ASW torpedo-delivery exclusion | `wp_ss-n-14a` (`URPK-4`, `isAswSubmunition=true`) | `RadaltGuidanceTier.None` | Offline |
| `WH-12` | Era fallback boundary | Unmatched modern ASM `1997` vs `2005` | `1997` = `LegacyAnalog`; `2005` = `ModernDigital` | Offline |
| `WH-13` | Cox time-step invariance | `dt = 0.02 s × 1000` vs `dt = 0.2 s × 100` (`uid=4242`) | Identical `SurvivalBudget`, `HazardAccum` (`< 1e-4`), and strike result | Offline |
| `WH-14` | Adaptive floor clear on sea drop | Lower `SeaState` from `6` → `< 4` via F10 | `AdaptiveFloorApplied` & `PrevRadaltLift` reset (`[RADALT LIFT]` cleared) | **PASS** *(Live 2026-12-27: SS8→SS2 cleared `adaptiveFloorApplied` to `false` & `adaptiveFloorMeters=0` on all 6 airborne `fr_mm-40_block3`, `knm_nsm_1a`, `swe_RBS15_mk4`)* |

---

## Table B — Core Land-Attack Navigation Cases

| ID | Scenario / Edge Case | Inputs / Conditions | Expected Result | Verified |
|---|---|---|---|---|
| `LN-01` | Friis L1 GNSS jammer (Early) | `Buket_OECM` (`15 kW`, `5 dB`, 7 bands = `6.78 kW/band`) @ `35 nm` | `EarlyMilitaryOrCommercial` jammed (`J/S ≈ 63.7 > 58 dB`) | Offline |
| `LN-02` | Friis L1 GNSS jammer (M-Code) | Same `Buket_OECM` @ `35 nm` vs `10 nm` | Resists @ `35 nm` (`< 72 dB`); jammed @ `10 nm` (`≈ 74.6 > 72 dB`) | Offline |
| `LN-03` | No-GPS Block II immunity | `usn_rgm-109c` (`GnssAntiJamTier.None`) @ any jammer | Never jammed (`margin = -99 dB`) | Offline |
| `LN-04` | Off-axis sidelobe attenuation | `Buket_OECM` `80°` off-axis (`-25 dB` sidelobe) @ `10 nm` | Does NOT jam `EarlyMilitaryOrCommercial` | Offline |
| `LN-05` | EW focus-band attenuation | `FireControl` / `MidBand` focus (`0.03×` = `-15 dB`) @ `35 nm` | Does NOT jam `EarlyMilitaryOrCommercial` | Offline |
| `LN-06` | Jammer LOS occlusion | `HasLineOfSight = false` @ `8 nm` | Strictly zero jamming | Offline |
| `LN-07` | Geo-targeted jammer aiming | `ecm._geoPositionTargeted = true` (no `_associatedTarget`) | Aims beam toward `ecm._associatedTargetPosition` | Code Audit |
| `LN-08` | TERCOM over water / flat | `isOverLand = false`; `relief = 6 m` (`< 12 m`) | `0` quality; `TercomOverWater` / `TercomDeniedFlat` | Offline |
| `LN-09` | TERCOM two-bucket midpoint | Climb `10→110 m` (bucket 1), fly flat `60 m` (bucket 2, `1 km`) | Relief stays `>= 90 m` (`TercomFixActive`, never collapses) | Offline |
| `LN-10` | TERCOM desert exit | Continue flat `60 m` for `> 5 km` (both buckets rotated) | Drops cleanly to `TercomDeniedFlat` (`relief < 12 m`) | Offline |
| `LN-11` | Low coastal elevation | `terrainHeight = 0.2 m` vs `-10000 m` | `0.2 m` = land; `-10000 m` / `0 m` = water | Offline |
| `LN-12` | DSMAC day / night strobe | Clear day `100 m`; night `100 m` AGL vs `320 m` AGL | Day `> 0.9`; night `< 250 m` locks (`>= 0.7`); `>= 250 m` degrades | Offline |
| `LN-13` | DSMAC MSL cloud plateau | `80 m` AGL on `1200 m` plateau (`1280 m` MSL) vs sea level, `1067 m` cloud base | Plateau degraded (`< 0.45`, `wx`); sea level clear (`> 0.9`) | Offline |
| `LN-14` | Tri-mode fallback chain | `usn_rgm-109e`: jammed+flat+fog → hills → clear terminal | Drifts `> 100 m` → TERCOM pulls `< 60 m` → DSMAC pulls `< 20 m` | Offline |
| `LN-15` | Terminal IIR / TV yield | `eu_scalp-eg` / `kd-63` once `_seeker._lockedOnTarget != null` | `TerminalIirYielded`, `AppliedOffsetMeters = 0` | Offline |
| `LN-16` | Ground-impact offset clamp | `LandAttackNavAimpointOffsetPatch` on `AppliedOffsetMeters > 2.0 m` | `pos.y = max(0, groundY)` (surface-level ground impact) | Live + Code Audit |
| `LN-17` | DSMAC rain equilibrium | `usn_rgm-109e`, rain (`q = 0.60`), `500` terminal steps | Converges to `~DsmacCep / 0.60` (`~10 m`), never collapses to `6 m` | Offline |
| `LN-18` | Strict L-band jammer filter | Non-L-band DECM pod on C2-capable aircraft | Ignored — strictly requires `Globals.Frequency.L_Band` | Code Audit |

---

## Table C — Vanilla + Workshop Missile Coverage Matrix (990 Munitions Audited)

| Category | Verified Vanilla & Workshop IDs | Expected Classification |
|---|---|---|
| **TLAM-C Block II** | `usn_rgm-109c`, `usn_ugm-109c` | `INS/TERCOM/DSMAC` (`GnssTier.None`) |
| **TLAM-C Block III** | `usn_rgm_109c3`, `usn_ugm_109c3` | `INS/GNSS/TERCOM/DSMAC` (`EarlyMilitaryOrCommercial`) |
| **TLAM Block IV/V** | `usn_rgm-109e`, `usn_rgm-109e5*`, `usn_ugm-109e*`, `usn_rgm-109m` | `INS/GNSS/TERCOM/DSMAC` (`ModernCrpaMCode`) + `ModernDigital` radalt |
| **CALCM** | `usaf_agm-86c` | `INS/GNSS` (`EarlyMilitaryOrCommercial`) — no TERCOM |
| **Soviet/Ru/CN LACMs** | `wp_kh-55` (no GNSS, TERCOM only), `KH-101`, `KH-555S`, `wp_ss_n_30a` (Kalibr), `plan_cj_10a`, `plan_cj10k`, `rok_ssm-750k`, `plan_yj-18c`, `fork_plan_yj-18_sub` | Verified exact suite per generation |
| **European / US IIR & TV** | `eu_scalp-eg`, `fr_scalp-eg`, `eu_kepd_350`, `fr__mdcn`, `b-2_jassm`, `usn_agm-154c`, `usn_agm_84k`, `plaaf_kd-63`, `plaaf_kd-88`, `idaf_popeye_tv` | Yields to active IR/IIR or TV seeker lock (`TerminalIir`) |
| **GNSS Bombs / Drones** | `dts_gbu-31/32/38` (Early), `usn_gbu-75_jdam_lr` (Modern), `dts_gbu-39` (Modern), `dts_gbu-53` / `fr_sbu-54` (Modern+IIR), `Shahed_136_black` (high IMU `2.2 m/s`) | Verified exact suite |
| **Harpoon Block II** | `agm-84l`, `usn_rgm-84l`, `roc_f16v_agm84l` | `INS/GNSS` (land-attack only) + `ModernDigital` radalt |
| **Legacy Sea-Skimmers** | `fr_mm-38`, `fr_am-39`, `fr_sm-39`, `fr_mm-40_block1/2`, `usn_rgm-84a/c/d`, `rn_sea_skua`, `knm_penguin_mk2`, `wp_ss-n-22b`, `it_seakiller_2` | `LegacyAnalog` (no adaptive floor) |
| **Modern Sea-Skimmers** | `fr_mm-40_block3/3c`, `fr_sm40_mw`, `fr_am-39_blk2_mod2`, `knm_nsm_1a`, `usn_rgm_184a`, `usn_jsm`, `usn_agm-158c`, `usn_agm_158c`, `b-2_lrasm`, `b-2_jassm`, `swe_rbs15_mk3/4`, `plan_yj-83/83a`, `jp_asm-2/3`, `jp_12ssm`, `it_marte_mk2`, `rfn_3m24ud`, `rfn_3m55`, `su_as-20_LQS`, `wp_as_20`, `wp_ss_n_25`, `wp_ss-n-26a_mw`, `wp_ss-n-27a_mw`, `roc_hf-3`, `knm_3sm_tyrfing`, `ko_Antiship_2_ship` | `ModernDigital` (adaptive floor in `SS4+`) |
| **Strict Exclusions (0 FP)** | All `AAW` SAMs (`usn_rim-66e`, `usn_rim_156a`, `plan_hq15/16`, `wp_sa_20/21`, `wp_48n6e3`, `rfn_9m311/317`), all `ARM` (`b-2_jsow_sead`, `usn_agm-88a`), all `RadioCommand`, all `Projectile` (`leo_cal_127mm_vulcano`), all ATGMs (`fr_as11/12`, `usa_bgm-71*`, `gre_as11/12`, `pla_hj-73e`, `wp_9m113/114/117/119`), all TASM (`usn_rgm-109b`, `b-2_agm-109b`), all ASW (`wp_ss-n-14a`) | Strictly `None` (0 false positives across all 990 rows) |

---

## Table D — Regression, Lifecycle, UI, External Overrides & Zero-GC Edge Cases

| ID | Case | Verification |
|---|---|---|
| `RG-01` | `NaN` / `Infinity` inputs to `EvaluateWaveStrikeHazard`, `EvaluateGnssJammingMarginDb`, `StepNavigation` | Offline — all finite, zero hazard/jam |
| `RG-02` | Huge hitch `dtSec = 500 s` or `NaN` in `StepHazardAccum` | Offline — clamped to `[0, 1.0] s` |
| `RG-03` | External `[LandAttackNav:...]` INI parsing, clamping, and `allowOverrides=false` protection | Offline |
| `RG-04` | `TVHoming` LACM badge coexistence (`fr__mdcn`, `kd-63`, `popeye`) | Code audit — shows both optical & LandNav tags until optical lock |
| `RG-05` | `IRHoming` LACM badge handoff (`SCALP-EG`, `KEPD-350`, `JASSM`) | Code audit — falls through to IR/IIR badges when `TerminalIirYielded` |
| `RG-06` | Non-skimming flight stages (`Launch`, `SurfaceWaterEntry`, `ASROCFlight`, `Debris`, etc.) skipped | Code audit |
| `RG-07` | Scene unload / mission restart / `RemoveWeapon` cleans pooled records & counters | Code audit |
| `RG-08` | `SPEAR.Seeker` steady-state hot loop allocation (`10,000` iterations) | Offline — **0 B allocated** |
| `RG-09` | Domain naming hygiene (no `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`) | `scripts/test-offline.ps1` — 0 leaks |
| `RG-10` | Regression across all other pillars (`Core`, `Radar`, `IR`, `EW`, `Guns`, `CEC`, Python QA) | `scripts/test-offline.ps1` — 100% pass |
| `RG-11` | `SPEAR.Loader` & `SPEAR.Game` version parity (`0.33.0.0`) | Release build check |
| `RG-12` | Manual QA mission units (`usn_bb_iowa` carries `RGM-109C`, `ara_ddg_hercules` carries `MM38`, `usaf_b-52g` `LandAttack` carries `AGM-86C`, `wp_tu-16p` active `Buket_OECM`) | Verified against vanilla INIs |
| `RG-13` | Throttled `0.25 s` over-water `TerrainUtils.GetHeightAt` cache in 50 Hz sea-skimmer & adaptive radalt loops | Code audit — avoids global terrain lock contention in saturation salvos |

---

## Table E — Workshop Live QA Results (`2026-12-27`, `[stable]` `0.9.3-261216b`)

| ID | Workshop Missile / Launcher | Category Tested | Live Observed Result | Status |
|---|---|---|---|---|
| `WS-01` | `fr_mm-40_block3` (`fr_fdi_amiral_ronarc'h`) | `ModernDigital` ARH skimmer | Classified `ModernDigital`; in SS8 rose to `14.68–15.25 m` above `11.275 m` floor (`isAtRisk=false`); reset cleanly on SS8→SS2 | **PASS** *(Live 2026-12-27)* |
| `WS-02` | `knm_nsm_1a` (`usn_ffg_constellation`) | `ModernDigital` + `IRHoming` | SS6 `6.12 m`; SS8 lifted to `11.25 m` (`adaptiveFloorApplied=true`, `hazardRate=5.1e-5/s`); cleared cleanly on SS8→SS2 | **PASS** *(Live 2026-12-27)* |
| `WS-03` | `swe_RBS15_mk4` (`swe_fsg_visby_v6`) | `ModernDigital` + `IRHoming` | SS6 `6.14 m`; SS8 lifted to `10.11–10.19 m` climbing to `11.275 m` (`adaptiveFloorApplied=true`, `hazardRate=1.4e-4/s`); cleared cleanly on SS8→SS2 | **PASS** *(Live 2026-12-27)* |
| `WS-04` | `rfn_3m55` Oniks (`rfn_cvt_20385`) | `ModernDigital` supersonic ARH | SS6 pinned at `5.75 m` (`adaptiveFloorApplied=true`, `hazardRate=4.0e-5/s`); clean hull impact on `Rezvy` | **PASS** *(Live 2026-12-27)* |
| `WS-05` | `plan_yj-83` (`plan_type_051b_1997`) | `ModernDigital` ultra-low `8 ft` ARH | SS6 pinned at `5.75 m` (`1.2e-5/s`); SS8 lifted to `11.14–11.27 m` (`5.1e-5/s`, `adaptiveFloorApplied=true`) | **PASS** *(Live 2026-12-27)* |
| `WS-06` | `roc_hf-2_blk2` & `roc_hf-3` (`roc_ffg_cheng_kung`) | `ModernDigital` subsonic & supersonic ARH | SS6 pinned at `5.75 m` (`1.0e-5/s` HF-2 vs `8.2e-5/s` supersonic HF-3 pitch lag); SS8 lifted HF-2 to `10.79–11.27 m` | **PASS** *(Live 2026-12-27)* |
| `WS-07` | `fr_mm-38` (`ara_ddg_hercules`) | `LegacyAnalog` baseline contrast | SS6 `4.16–4.29 m` (`1.4–1.8e-3/s`, `~140×` ModernDigital); SS8 `3.48 m` (`0.0326/s`, `27.8%` 10 s risk, `adaptiveFloorApplied=false`) | **PASS** *(Live 2026-12-27)* |
| `WS-08` | `plan_yj-18c` (`plan_type_052d_p1` Strike) | `M-Code` + `TERCOM` + `DSMAC` + `ARH` | Coexisted with `rfRecords` (`ARH Active`); `TercomOverWater→DeniedFlat→FixActive`; locked `DSMAC` (`q=1.0`, CEP `8.0→7.02 m`); resisted `Tu-16P` | **PASS** *(Live 2026-12-27)* |
| `WS-09` | `plan_cj-10` (`plan_type_052d_p1` Strike) | `M-Code` + `TERCOM` + `DSMAC` + `ModernDigital` | Tracked over water (`28.7 m`) and cleared over land (`isOverWater=false`, `185 m`); `LOS` occlusion (`-99 dB`); locked `DSMAC` (`q=1.0`, CEP `8.0→7.52 m`) | **PASS** *(Live 2026-12-27)* |
| `WS-10` | `eu_scalp-eg` (`raf_ef2000_fgr4`) | `M-Code` + `TERCOM` + `TerminalIir` (`IRHoming`) | `TercomOverWater→FixActive` (`33.8–35.9 m` relief) `→DeniedFlat`; resisted `Tu-16P` down to `-3.94 dB` | **PASS** *(Live 2026-12-27)* |
| `WS-11` | `b-2_jassm` (`usaf_b-2_spirit` JASSM) | `M-Code` + `TerminalIir` (NO `TERCOM`) | `hasTercom=false` verified over exact same `33–36 m` relief hills; resisted `Tu-16P` (`-8.58 dB`) | **PASS** *(Live 2026-12-27)* |
| `WS-12` | `eu_kepd_350` (`eu_ef2000_fgr4`) | `M-Code` + `TERCOM` + `TerminalIir` (`IRHoming`) | `ModernCrpaMCode`, resisted `Tu-16P` (`-9.06` to `-27.2 dB`), `cepMeters=7.0 m` | **PASS** *(Live 2026-12-27)* |
| `WS-13` | `plaaf_kd-63b` (`plaaf_h-6j`) | `Early GNSS` + `TerminalIir` (`ARH`) | Jammed by `Tu-16P` (`gnssJammed=true`, `+19.2 dB`, CEP `10→33.2 m`, offset `17.9 m`) then recovered (`-9.16 dB`, CEP `18.6 m`) | **PASS** *(Live 2026-12-27)* |
| `WS-14` | `plaaf_cj-20` (`plaaf_h-6j`) | `M-Code` + `TERCOM` + `DSMAC` + `ModernDigital` | **Bug caught & fixed!** Was misclassified `GnssTier=None` (drifted `59.9 m` over water). After fix: `ModernCrpaMCode`, `GnssActive` (`-22.3 dB` vs `Tu-16P` while `KD-63B` jammed at `+18.9 dB`!), `CEP=8.0 m`, `ModernDigital` radalt | **PASS** *(Live 2026-12-27, post-fix)* |
| `WS-15` | `fr__mdcn` (`fr_ffg_aquitaine_asw`) | `M-Code` + `TERCOM` + `DSMAC` + `TerminalIir` | **Bug caught & fixed!** Active load order overrides `fr__mdcn` to `GuidanceType=0`; added `DSMAC` alongside `TerminalIir` so `GuidanceType=0` retains scene matching while yielding to active seekers. Re-verified live: `hasDsmac=true, hasTerminalIir=true, cep=7.0 m` | **PASS** *(Live 2026-12-27, post-fix)* |
| `WS-16` | `idaf_popeye_tv` (`idaf_f-16i_sufa`) | `TVHoming` anti-ship vs land | Excluded from `landNavRecords` against ship target; tracked cleanly in `opticalRecords` (`reacquired=true`, target `Osa`) | **PASS** *(Live 2026-12-27)* |
| `WS-17` | `fr_aster_30` (`fr_fdi_amiral_ronarc'h`) | Workshop SAM exclusion | Zero entries in `waveHazardRecords` & `landNavRecords` (0 false positives) | **PASS** *(Live 2026-12-27)* |
| `WS-18` | `dts_gbu-31` (`usaf_f-15e_SE`) / `fr_sbu-54` (`exp_rafale_b`) | Glide bombs (AI drop envelope) | Offline verified (`Early` / `Modern+TerminalIir`); aircraft did not auto-release within standoff window — follow-up manual QA drop optional | Offline verified |
| `WS-19` | `SPEAR-Seeker-06-Workshop-Saturation.ini` (62-missile salvo vs active IADS) | Saturation + layered defenses (`Kirov`, `Slava`, `Udaloy`, `S-300`, `Buk-M1`, `Osa`, `Tu-16P` ALL `WeaponStatus=Free`) | Peak `67` live weapons (`38` wave + `28` landNav + `31` RF incl. `SA-N-6`/`SA-N-9`/`SA-N-4`); `21` adaptive lifts (`rfn_3m55`, `plan_yj-83`, `fr_mm-40_block3`, `knm_nsm_1a`, `swe_RBS15_mk4`); `Slava` sunk & `Kirov` crippled (`18→4` radars); clean `RemoveWeapon` drain (`rfn_3m55` `4→0`, `plan_yj-83` `8→5→0`); `gnssJammedEvents=2` (`kd-63b` only); `45.3–61.7 FPS` (`16.3–21.8 ms` avg, `90.2 ms` max); `patchErrors=0`, `0` SPEAR errors | **PASS** *(Live 2026-12-27)* |
| `WS-20` | `SPEAR-Seeker-06-Modern-IADS-Saturation.ini` (58-missile salvo vs 2026 AESA IADS/EW/AWACS) | Full modern 2026 (`Type 055 2026`, `Type 052D P4`, `Gorshkov 22350`, `S-400 SA-21`, `S-300`, `KJ-500`, `Y-9LG`, `J-16D` vs `E-2D`, `EA-18G 2020`, Blue strike group) | Peak **`198` live weapons** (`940` events in `52 s`, `153` RF incl. `82× HHQ-9B`, `25× HHQ-9C`, `12× 3M54` counter-fire, `8× 9M96DM`, `2× PL-15`, `2× SA-28B`); `48` waveHazard (`16` lifts, `roc_hf-3` `4→2` clean intercept drain); `gnssJammedEvents=16` (`Y-9LG`+`J-16D` burned through M-Code on `KEPD-350`/`SCALP-EG`/`JASSM`/`CJ-20` with `CJ-20` recovering `2→0`!); `6,617` uplink drops, `1,166` HOJ ticks, `1` soft-kill, `19` peer links jammed, `600` triangulated fixes, `10` active jammers; `0` SAM/AAM FP; `23.7–38.4 FPS` (`27.9 ms` avg, `142 ms` max), `patchErrors=0`, `0` SPEAR errors | **PASS** *(Live 2026-12-27)* |
