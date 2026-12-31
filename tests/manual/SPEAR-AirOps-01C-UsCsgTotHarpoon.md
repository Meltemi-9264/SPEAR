# Manual QA Guide — SPEAR.AirOps 01C (Soviet Player vs. US AI `A-6E` Harpoon TOT)

**Mission:** `tests/manual/SPEAR-AirOps-01C-UsCsgTotHarpoon.ini` (`FormatVersion=1.0.0`, `Date=1986-06-26`, vanilla `[stable]` IDs verified against `StreamingAssets\original\`)  
**Scope:** Mirrors `01B` with flipped sides (**Player = Soviet**, **AI = US CSG**) to verify:
- US AI `usn_cvn_nimitz` plans `A-6E` **`AGM-84C` Harpoon** (`65 nmi` standoff in 1986) strikes against a Soviet `SA-N-6` `HeavyAreaSam` umbrella (`wp_rkr_slava` `50 nmi` + `wp_rkr_kirov` `50 nmi` + `wp_bpk_udaloy` + manual `wp_cv_orel` at `~40 nmi` inside umbrella).
- Pooled `EA-6B` EW/HARM (`usn_agm-88a`, `80 nmi`) and `A-7E` SEAD coordination.
- Threat-bubble routing (`+15 nmi` margin), standoff release outside `SA-N-6` edge, radar EMCON, real per-weapon cruise speed (`AGM-84C` subsonic `~460–540 kt`), and synchronized `TOT`.
- Pure fighter eligibility (`usn_f-14a` only for CAP/Alert-5/escorts; zero `A-6E`/`EA-6B`/`A-7E` in fighter pools).
- Manual Soviet player carrier `wp_cv_orel` remains completely untouched by AI hooks.

## Required Pre-Test Settings

1. In Sea Power **Settings**, set **Flight Deck Timings** to **`Realistic`** (or **`Cheater`** for fast end-to-end weapon salvo observation).
2. In **F10 → SPEAR** (`BepInEx/config/com.spear.seapower.cfg`), set `[AI] Enabled = true`, `[AirOps] Enabled = true`, `[EW] Enabled = true`, `[AI] EnableEfficiencyTelemetry = true`, `[AI] LogAiDecisions = true`.

## Verified OOB

- **Red (`Taskforce1`, Soviet Player):**
  - `wp_rkr_slava` (`Variant2`, `SA-N-6` `50 nmi`) at `14.50, 115.20`
  - `wp_rkr_kirov` (`Variant1`, `SA-N-6` `50 nmi`) at `14.65, 115.40`
  - `wp_bpk_udaloy` (`Variant1`) at `14.42, 115.38`
  - `wp_cv_orel` (`Variant1`, manual player carrier inside `SA-N-6` umbrella) at `14.00, 114.80`
  - `1× wp_p-42_rldn` (`AEW`), `2× wp_mig-23a` (`AirToAir`) inbound
- **Blue (`Taskforce2`, US AI CSG):**
  - `usn_cvn_nimitz` (`Variant1`, `CustomAirGroup=True`: `10× usn_f-14a`, `12× usn_a-6e`, `4× usn_ea-6b`, `4× usn_a-7e`, `2× usn_e-2c`) at `18.00, 117.50`
  - `usn_cg_bunker_hill` (`Variant1`), `usn_ddg_kidd` (`Variant1`)
  - `2× usn_a-6e` (`Tanker`, KA-6D equivalent, `ProbeAndDrogue`) + `1× usn_e-2c` (`AEW`)

## Test Case Table

| # | Test Case | Expected Result | Status |
| --- | --- | --- | --- |
| 1 | Soviet cluster umbrella merge | `Slava`, `Kirov`, `Udaloy`, and `Orel` merge into **1** `HeavyAreaSam` (`50 nmi`) package. | **PARTIAL** *(Live 2026-12-31: `Slava`/`Ustinov`, `Kirov`, and `Udaloy` merged cleanly into **1** `Pkg #1` (`[1, 61, 123]`). At `T=2252s` planning onset, `Ustinov`/`Kirov` were still classified as `MediumAreaSam` under strict FoW, so `Orel`/`Vilnius` aft at `40 nmi` was outside the `20 nmi` unidentified fallback radius.)* |
| 2 | US AI `A-6E` Harpoon planning | `usn_cvn_nimitz` selects `Type.Missile` (`AntiShip` / `AntiShipHeavy` carrying `usn_agm-84c` Harpoon) with `4–8` aircraft salvo sizing. | **PASS** *(Live 2026-12-31: `Nimitz` planned `AirStrike 0` **6× `A-6E` (`VA-35`)** carrying **`2× usn_agm-84c` Harpoon each** (`12× AGM-84C` total), `wepSec=433.3s` (`~459 kt`), `overall: 99.3/100`, `responsiveness: 98.6`, `economy: 100.0`.)* |
| 3 | `EA-6B` EW + `SEAD` coordination | Lead spawns `EA-6B` `EW` + `SEAD` (`usn_agm-88a` / `usn_a-7e`), sized & scheduled ahead of `A-6E` (`Jam`: `TOT - 210s`, `SEAD`: `TOT - 150s`). | **PASS** *(Live 2026-12-31: spawned **2× `EA-6B` (`VAQ-138`, `ecm=3` pods each)** and **2× `A-7E` (`VA-82`, `2× usn_agm-45` each)**; both released at `2257.53s` BEFORE `A-6E` (`2338.72s`) and bumped `lockedTot` `4273s → 4447s` so SEAD stays ahead. Follow-up note: `SEAD` query only matched `A-7E`'s `"SEAD"` loadout name rather than `EA-6B`'s `"SEADAdvanced"` `AGM-88A`.)* |
| 4 | Threat-bubble routing, standoff & EMCON | `A-6E` releases Harpoons outside `SA-N-6` `50 nmi` bubble without diving into blind `25 nmi / 1000 ft` overflight or lighting active radar unnecessarily. | **PASS** *(Live 2026-12-31 end-to-end re-run w/ US AI ships `Nimitz`/`Bunker Hill`/`Kidd` on `WeaponStatus=Hold`, `Diff=4`, `Cheater`: all three `Pkg #1` elements aligned cleanly on the **near-side NE corridor (`211.0–211.3°` SSW)** with `1 WP` each, zero southward loop, zero premature `200 ft` dive from `MiG-23A` AAMs, and zero wrong-side `JammerWP` — `S0` **6× `A-6E VA-35`** (`456`, `36,500–37,006 ft`, `emcon: true`, `wepSec=433.3s`) launched **all `12× usn_agm-84c` Harpoons** (`10×` at `Kirov RKR-181`, `2×` at `Marshal Ustinov RKR-088`, `10×` in a **3 s synchronized salvo at `77:18–77:21`**, remaining `2×` at `78:19–78:26`) from **`~90 nmi` standoff (`40 nmi` outside `SA-N-6` `50 nmi` bubble!)**, hitting **`totErr=22.8s`**, then turned away NE (`27.3°`, `38,205 → 39,500 ft`, **100% survived**); `S1` `EA-6B VAQ-138` (`413`) stayed on the **NE side** (`15.60, 115.96`, `hdg=30.7°`, active NE jam wedge notching `Ustinov` in `110530_443.png` & `110953_434.png`); `S2` `A-7E VA-82` (`438`) stayed high (`34,498–35,349 ft`, `emcon: true`); `economy: 100.0`, `suicideScrubs: 0`, `bingoMarshalAborts: 0`, `patchErrorCount: 0`.)* |
| 5 | Pure fighter eligibility & CAP hysteresis | Only `usn_f-14a` (`Role=Fighter`) fills CAP, Alert-5, and strike escorts; CAP posture stays stable with cooldown/hysteresis. | **PASS** *(Live 2026-12-31 v3: `Nimitz` `overall: 99.6/100` (`responsiveness: 99.3`, `economy: 100.0`, `alert5Violations: 0`); CAP transitioned cleanly `1861.06s` `CAP_BASELINE (2)` → `1922.42s` `CAP_EMERGENCY_ESCALATE (2→4, +61.4s)` → `2496.52s` `CAP_POSTURE_REDUCE (4→2, hostileAir=0)` with **zero** oscillation; all 3 `Pkg #1` elements aligned cleanly on `211.0–211.1°` NE corridor (`S0` 6× `A-6E VA-35` `30,852 → 36,500 ft` `emcon: true`, `S1` 2× `EA-6B VAQ-138` NE jam wedge in `114354_872.png`, `S2` 2× `A-7E VA-82` `31,365 → 35,500 ft` `emcon: true`, `patchErrorCount: 0`).)* |
| 6 | Player `wp_cv_orel` untouched | Zero AI holds, zero Alert-5 lockouts, manual player orders work normally. | **PASS** *(Live 2026-12-31: `get_airops_report` listed only `Nimitz CVN-68`; Soviet `wp_cv_orel` / `Vilnius`, `Marshal Ustinov`, `Kirov`, and `Udaloy` remained 100% manual — screenshot `091544_264.png`.)* |
