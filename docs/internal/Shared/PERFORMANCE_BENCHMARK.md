# Stage 1 performance and acceptance

On 2026-12-12 the integrated package averaged **106.37 FPS**, down **1.55%** from the four standalone mods on this fixture. The difference stayed below the 5% investigation threshold. The range of the three standalone windows includes the integrated mean. This single mission does not establish a performance difference across other hardware or larger scenarios.

## Measurements

| Profile | FPS by 60 s window | Mean FPS | vs baseline | Mean frame ms | Peak frame ms | Heap MiB | Used MiB | GC 0 / 1 / 2 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| baseline | 109.90 / 105.26 / 108.96 | 108.04 | reference | 9.36 | 173.76 | 624.40 | 573.57 | 16 / 16 / 16 |
| disabled | 103.57 / 109.49 / 106.05 | 106.37 | -1.55% | 9.46 | 192.34 | 603.94 | 585.61 | 16 / 16 / 16 |
| mixed | 109.10 / 109.54 / 109.03 | 109.23 | 1.10% | 9.22 | 153.39 | 621.41 | 604.49 | 16 / 16 / 16 |
| integrated | 106.21 / 106.31 / 106.59 | 106.37 | -1.55% | 9.45 | 122.33 | 637.80 | 618.05 | 15 / 15 / 15 |

- Live build [eb0f722](https://github.com/lynhan4530/SPEAR/commit/eb0f722fc4beb5dbeeba84729d8f20c87e5c5982) (checkout at QA time was d419c11, with documentation updates only), Release `SPEAR.Game.dll` SHA-256 `DAE102C643FBB6D80D436400A7149830DF0758819217BDD75828173EFC0D9352`.
- Intel Core i5-11400F, NVIDIA GeForce RTX 4060, 1920 × 1080. Sea Power 0.9.3-261116, Unity 6000.0.85, BepInEx 5.4.23.2, Keel 0.9.0. Each launch used the same saved graphics settings and the same supporting mods.
- Restart for each row in table order. Load [SPEAR-AIO-Network](../../tests/qa/SPEAR-AIO-Network.ini) paused through SeaPowerAgyMCP, dismiss briefing, select Ticonderoga and capture the initial view. Screenshots confirmed matching ship framing and tactical inset. Run the untouched mission at 1× for 30 seconds, then three consecutive 60-second windows. Run scripted case actions separately.
- Poll `get_perf_snapshot` on a one-second wall-clock schedule. Use the initial reading for GC counters, then average 180 current FPS, rolling average frame time and Mono heap and used memory readings per profile. Peak is the largest reported rolling maximum. GC values are final minus initial collection counts. Percentages use unrounded means. Sampling jitter reached 1.16 seconds. Windows share one launch per profile and are not independent trials.

## Regression matrix

| Profile | Active owners | Passing cases |
| --- | --- | --- |
| Baseline | All four standalones, all four SPEAR pillars yielded | Network, RCS, IR |
| Disabled | No standalone or built-in hooks | IR smoke check |
| Mixed | Built-in CEC and EW only | IR smoke check, Network |
| Integrated | All four built-ins, no standalones | RCS, Network, IR |

All nine final cases passed using the [paired fixtures](../../tests/qa/) and SeaPowerAgyMCP’s `run_qa.ps1 -File`. The first baseline attempt reloaded the same network mission after timing and reached the main menu with zero units. The failed unit lookup left a bridge error for both subsequent cases. A fresh baseline process passed all three unchanged cases. Switch fixtures first or restart after timing.

- Integrated RCS, IR, CEC and EW reported 17, 18, 31 and 62 patched methods respectively with zero patch errors. The mixed profile registered only the latter two. The disabled and mixed IR reports confirmed inactive IR.
- Five RCS loadout records matched standalone after ignoring instance IDs. IR returned Listed for P-8A and NoEntry for SH-60B in both active profiles. All three network checks showed three player participants with two peers each. The bridge’s global jammed-link counter varied between snapshots.
- BepInEx logged `Unable to start Unity log writer` across profiles, also present in earlier logs. The BepInEx output log remained readable. Final case assertions reported zero bridge and DynamicEW errors.
- A temporary offline harness exercised the RCS overlay’s Update method with 256 simulated key and setting combinations, held frames and a second press. Physical Ctrl+Shift+F9 acceptance remains [pending](../RCS/INTEGRATION.md). The MCP bridge cannot inject keys.
- Closed the test process and restored the previous load order, configuration, local installation, mission files and bridge. Verified restored files by SHA-256. Temporary baseline mods and QA artifacts stay outside the package.

---

## Saturation A/B Benchmark (2026-12-27, Issue #75)

Controlled live A/B comparison on [SPEAR-Seeker-06-Modern-IADS-Saturation.ini](../../../tests/manual/SPEAR-Seeker-06-Modern-IADS-Saturation.ini) (`21` modern units, `10–11` active jammers, heavy AESA IADS + EW + AWACS saturation at `2×` time compression, `allowPhysicsApprox = false`) to isolate vanilla Sea Power's own saturation ceiling from SPEAR overhead.

- **Build & environment:** `SPEAR 0.34.0.0` (commit `602b776`, single-payload `SPEAR.Game.dll`, all 8 pillars active with `0` patch errors), Sea Power `[stable]` `0.9.3-261216b`, Keel `0.9.1`, identical Workshop unit packs across both profiles.
- **Methodology:** Fresh Sea Power launch per profile. Load `SPEAR-Seeker-06-Modern-IADS-Saturation.ini` paused with briefing dismissed, issue an identical deterministic 15-order Blue script (`50` ordered missiles across 7 vessels + 4 strike aircraft + `EA-18G` offensive jam on `Nanchang (101)`), then execute four consecutive 15-mission-second windows (`W1–W4`, `maxRealSeconds = 90`, `pauseAfter = true`) at `2×` TC. For Profile B (`SPEAR OFF`), `SPEAR.Game.dll`, `SPEAR.default.bin`, and `SPEAR.stable.bin` were temporarily moved out of `StreamingAssets\SPEAR\`, verified absent (`dynamicEwInstalled = false`), and restored byte-for-byte after the run.

### Window-by-Window Measurements (`2×` Requested TC)

| Window | Profile A: Full `SPEAR 0.34.0.0` ON | Profile B: SPEAR OFF (Vanilla + same Workshop packs) | Delta / Notes |
| --- | --- | --- | --- |
| **Paused Start** | `1` wpn · `36.6 FPS` (`27.7 ms` avg / `74.3 ms` max) · `1.87 GiB` used | `2` wpns · `41.9 FPS` (`22.1 ms` avg / `90.5 ms` max) · `1.62 GiB` used | Shared `~34–42 FPS` paused baseline |
| **W1 (`0 → 15 s`)** | `+15.05 s` in `16.67 s` (**`0.903×`**) · `84` wpns · paused `25.6 FPS` (`57.2 / 1,067.4 ms`) · `uplinkDrops = 8` | `+15.05 s` in `19.11 s` (**`0.788×`**) · `88` wpns · paused `23.0 FPS` (`36.9 / 246.9 ms`) | SPEAR slightly faster; frame-spike ceiling already present |
| **W2 (`15 → 30 s`)** | `+15.07 s` in `29.15 s` (**`0.517×`**) · `140` wpns · paused `44.6 FPS` (`21.7 / 41.2 ms`) · `uplinkDrops = 994` | `+15.03 s` in `27.73 s` (**`0.542×`**) · `135` wpns · paused `38.9 FPS` (`28.0 / 62.5 ms`) | **`~4.8%`** sim-rate gap at `135–140` live weapons |
| **W3 (`30 → 45 s`)** | `+15.06 s` in `74.69 s` (**`0.202×`**) · `173` wpns · paused `50.2 FPS` (`20.2 / 44.8 ms`) · `uplinkDrops = 6,952` · `hoj = 502` · `activeTracked = 56` | `+15.02 s` in `68.26 s` (**`0.220×`**) · `145` wpns · paused `36.5 FPS` (`28.6 / 106.3 ms`) | **Vanilla itself hits `0.220×`**; SPEAR `+9.4%` wall time while tracking **`+28` more live weapons** |
| **W4 (`45 → 60 s`)** | `+11.05 s` in `90.02 s` (timeout, **`0.123×`**) · `174` wpns · paused `48.8 FPS` (`20.8 / 58.6 ms`) · `uplinkDrops = 8,865` · `hoj = 1,151` · `activeTracked = 60` · `2.10 GiB` used | `+15.04 s` in `63.77 s` (**`0.236×`**) · `126` wpns · paused `33.9 FPS` (`32.2 / 307.4 ms`) · `2.77 GiB` used | Vanilla drained (`145 → 126` wpns); SPEAR stayed saturated at **`174` live weapons** (`+48` / **`+38%`**) |
| **Log Errors** | `0` patch / `0` bridge / `0` EW errors (`62 / 4,571` matched error lines) | `0` patch / `0` bridge errors (`1 / 25` lines) | Zero SPEAR error spam |

### Key Takeaways & Environment Notes

- **Primary cliff is vanilla Sea Power:** Even with SPEAR completely removed, sim rate dropped `0.788× → 0.542× → 0.220×` at `145` live weapons due to vanilla's `FixedUpdate` spiral of death at `2×` TC, unthrottled `SensorSystemECM.OnFixedUpdate`, unthrottled `ActiveRadarSeeker`, per-frame `Missile.CheckRadioConnection`, and `ObjectCalculationsJob` `_lockGetHeight` contention.
- **Not a rendering bottleneck:** While paused at `173–174` live weapons, FPS immediately returned to **`48.8–50.2 FPS`** (`20.2–20.8 ms` avg).
- **SPEAR overhead profile:** Modest (`~5–9%`) at `135–145` live weapons, widening when active missiles stay saturated at `174` (`8,865` uplink drops, `1,151` HOJ ticks).
- **Third-party mod note:** `toemel.bettertacmap` `0.2.0` threw `TypeLoadException` (`World` in `Seapower-Scripts`) inside `MapKnownUnits.Update()` (`ContactInfoLabelPatch.Prefix`) in **both** profiles on Sea Power `[stable]`—not caused by SPEAR, noted for awareness.
- **Follow-up optimization plan:** See [ISSUE_75_PERF_PLAN.md](ISSUE_75_PERF_PLAN.md).

---

## Clean Apples-to-Apples Saturation A/B Benchmark (2026-12-27, Post-Fix Issue #75)

Re-run of [SPEAR-Seeker-06-Modern-IADS-Saturation.ini](../../../tests/manual/SPEAR-Seeker-06-Modern-IADS-Saturation.ini) (`2×` requested TC, `allowPhysicsApprox = false`, `maxRealSeconds = 90`) after applying the Wave 1+2 optimizations and all 8 post-interrogate fixes on branch `perf/issue-75-saturation-hotpaths`.

- **Build & confounds eliminated:**
  - Single-payload `dist\SPEAR\SPEAR.Game.dll` (`SPEAR 0.34.0.0`, SHA-256 `DB52DE459D1C9A7CE5BC27BCDE4130F9E96D7E7EC2CE4BCCF2E6D0553F3602F8`), `0` patch errors across all pillars.
  - **Fresh launch per profile** (Profile A `PID 22524`, Profile B `PID 19448`) — no dirty-PID mission reload reuse.
  - **`BetterTacMap` (`3768036424`) temporarily disabled** in `usersettings.ini` and **`[EW.Debug] VerboseLogging = false` / `[Seeker.Diagnostics] VerboseLogging = false`** in `com.spear.seapower.cfg` for both profiles (all backups restored byte-for-byte afterward).
  - Matching paused start state (`t = 7.32 s` / `252` ticks / `1` wpn vs `t = 7.57 s` / `229` ticks / `1` wpn) and identical 15-order Blue script (`50` ordered missiles + `EA-18G` offensive jam on `Nanchang (101)`).
  - Identical probes recorded after every window (`get_game_status`, `get_perf_snapshot`, `get_suite_health`, and `get_seeker_report` on Profile A).

### Window-by-Window Measurements (`2×` Requested TC, Clean Runs)

| Window | Profile A: Optimized SPEAR ON (`PID 22524`) | Profile B: Vanilla SPEAR OFF (`PID 19448`) | Notes |
| --- | --- | --- | --- |
| **Paused Start** | `t=7.32 s` · `1` wpn · `25.0 FPS` · heap `2.13 GiB` / used `1.50 GiB` · GC `543` · `rf=1` | `t=7.57 s` · `1` wpn · `25.3 FPS` · heap `2.26 GiB` / used `1.93 GiB` · GC `417` | Near-identical starting state (`0.25 s` apart) |
| **W1 (`+15 s`)** | `+15.02 s` in `20.28 s` (**`0.741×`**, `22.19 tick/s`) · `86` wpns · heap `2.13` / used `1.81 GiB` · GC `+12` · `drops=20` · `active=0` · `rf=57` | `+15.05 s` in `16.60 s` (**`0.907×`**, `27.17 tick/s`) · `89` wpns · heap `2.34` / used `2.18 GiB` · GC `+8` | Clean startup; lower heap/used with SPEAR ON |
| **W2 (`+15 s`)** | `+15.02 s` in `34.34 s` (**`0.438×`**, `13.13 tick/s`) · `144` wpns · heap `2.13` / used `1.85 GiB` · GC `+8` · `drops=1,375` · `active=2` · `rf=110` | `+15.07 s` in `32.33 s` (**`0.466×`**, `13.98 tick/s`) · `130` wpns · heap `2.76` / used `2.39 GiB` · GC `+6` | **`+6.2%` real time** while tracking **`+14` more live weapons** |
| **W3 (`+15 s`)** | `+14.01 s` in `90.05 s` (timeout, **`0.156×`**, `4.66 tick/s`) · `176` wpns · heap `3.10` / used `2.52 GiB` · GC `+33` · `drops=8,110` · `hoj=725` · `active=64` · `rf=139` | `+15.07 s` in `56.76 s` (**`0.265×`**, `7.96 tick/s`) · `142` wpns · heap `3.22` / used `2.75 GiB` · GC `+16` | Saturation peak: `+34` more live wpns (`+24%`) + `64` terminal EW/HOJ missiles |
| **W4 (`+15 s`)** | `+11.12 s` in `90.39 s` (timeout, **`0.123×`**, `3.70 tick/s`) · `170` wpns (`20` units) · heap `3.12` / used `2.84 GiB` · GC `+16` · `drops=10,530` · `hoj=1,686` · `active=54` · `rf=137` | `+15.07 s` in `58.65 s` (**`0.257×`**, `7.86 tick/s`) · `125` wpns (`20` units) · heap `3.57` / used `3.09 GiB` · GC `+11` | Vanilla drained (`142→125`); SPEAR stayed saturated at **`170`** (`+36%`) |
| **Totals (W1–W4)** | **`+55.18 s`** in **`235.06 s`** (**`0.235×`**) · `+1,655` ticks (`7.04 tick/s`) · **`+69` GC** · `0` SPEAR/bridge/EW/patch errors | **`+60.25 s`** in **`164.34 s`** (**`0.367×`**) · `+1,816` ticks (`11.05 tick/s`) · **`+41` GC** · `0` errors | Screenshots: `041549_621.png` (A), `042515_344.png` (B) |

### Clean Benchmark Interpretation

- **Eliminating `BetterTacMap` removed the paused Mono leak and improved vanilla W3/W4 (`0.220×/0.236× → 0.265×/0.257×`)**, confirming vanilla Sea Power itself still hits a hard `~0.26×` sim-rate ceiling at `130–142` live weapons.
- **Heap & memory footprint stayed below vanilla under higher weapon load:** At W4, Profile A used `2.84 GiB` (heap `3.12 GiB`) with `170` live weapons vs Profile B `3.09 GiB` (heap `3.57 GiB`) with `125` live weapons.
- **W2 parity vs W3/W4 divergence:** At `130–144` live weapons before heavy terminal jamming kicks in (`activeTracked = 2`), Optimized SPEAR runs within **`~6%`** of vanilla (`0.438×` vs `0.466×`). In W3/W4, **two factors compound**: (1) EW jamming degrades intercepts so `170–176` weapons stay alive vs `125–142` in vanilla (`+24–36%` more vanilla physics/weapon ticks), and (2) terminal EW/HOJ saturation (`activeTracked = 64`, `hojFallbackTicks = 725 → 1,686`, `uplinkDrops = 8,110 → 10,530`) triggers a **`+33` GC spike** in W3 (vs vanilla `+16`).
- **Caveat:** This run compared Optimized SPEAR cleanly against **Vanilla (SPEAR OFF)** rather than a clean `BetterTacMap`-off build of commit `602b776`. Because `SPEAR-Seeker-06` is 100% ARH (`0` SARH, `0` CMD, `0` relayed missile uplinks), validating the SARH/CMD and Aegis time-share hot paths also requires a dedicated SARH/SM-2/CEC scenario.

---

## Wave 3 Clean 4-Way Saturation Comparison (`SPEAR-Seeker-06`, 2026-12-27)

Follow-up clean benchmark on [SPEAR-Seeker-06-Modern-IADS-Saturation.ini](../../../tests/manual/SPEAR-Seeker-06-Modern-IADS-Saturation.ini) (`2×` requested TC, `allowPhysicsApprox = false`, `maxRealSeconds = 90`, `BetterTacMap` OFF, `VerboseLogging` OFF, fresh launch per profile, identical 15 Blue orders) comparing:
- **Vanilla (SPEAR OFF)** (`PID 19448`)
- **`0.34.0.0` (`602b776`)** (`PID 12852`, SHA-256 `F3EAC695C2C4454EA688DF9ED5BF5BF433815D9AB853CEC999E87CD57B76105F`, built from detached temp worktree)
- **Wave 1+2 (`e383121`)** (`PID 22524`, SHA-256 `DB52DE459D1C9A7CE5BC27BCDE4130F9E96D7E7EC2CE4BCCF2E6D0553F3602F8`)
- **Wave 3** (`PID 38376`, SHA-256 `60FAC32D90B9640AA625C15F7A87812D1A988A4A408FCDC22700DCCEF6ACEA41`)

Wave 3 adds: (1) `0.20 s` per-`(missileUid, contactUid)` ARH propagation cache (`CompositeKeyTable`) + pool cap `256`, (2) pure-C# `SeekerJamNoiseCache` (`0.15 s` TTL) + `JammerStateVersion` invalidation across all EW state transitions, (3) `0.15 s` defensive ECM & salvo-load caching + cached `ActiveJammerName` + `CachedMissileMeta.IsArm` + `64`-slot `DefendingUnitSalvoState` high-water mark, and (4) memoized `EwTableDatabase.ReceiverProfile` (`ReceiverCacheKeyComparer` + `RebuildReceiverIndices`) + precomputed `ActiveReceiverInfo` bitmask & `distSq` early-out in `EwWarningManager`.

| Window | Vanilla (SPEAR OFF) | `602b776` (`0.34.0.0`) | Wave 1+2 (`e383121`) | Wave 3 (new HEAD) | Wave 3 vs `602b776` | Wave 3 vs `e383121` |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| **W1 (`+15 s`)** | `0.907×` (`89` wpns, `+8` GC) | `0.866×` (`83` wpns, `+7` GC) | `0.741×` (`86` wpns, `+12` GC) | **`0.867×`** (`87` wpns, `+11` GC) | `+0.1%` (`+4` GC) | **`+17.1%`** (`-1` GC) |
| **W2 (`+15 s`)** | `0.466×` (`130` wpns, `+6` GC) | `0.428×` (`142` wpns, `+12` GC) | `0.438×` (`144` wpns, `+8` GC) | **`0.441×`** (`140` wpns, `+18` GC) | `+3.2%` (`+6` GC) | `+0.9%` (`+10` GC) |
| **W3 (`+15 s`)** | `0.265×` (`142` wpns, `+16` GC) | `0.163×` *(timeout, `174` wpns, `+27` GC)* | `0.156×` *(timeout, `176` wpns, `+33` GC)* | **`0.194×`** *(no timeout, `171` wpns, `+28` GC)* | **`+19.4%`** (`+1` GC) | **`+24.9%`** (`-5` GC) |
| **W4 (`+15 s`)** | `0.257×` (`125` wpns, `+11` GC) | `0.123×` *(timeout, `167` wpns, `+21` GC)* | `0.123×` *(timeout, `170` wpns, `+16` GC)* | **`0.122×`** *(timeout, `167` wpns, `+16` GC)* | `-0.7%` (`-5` GC) | `-0.6%` (`+0` GC) |
| **Total (`W1–W4`)** | **`0.367×`** (`11.05 tick/s`, `+41` GC) | **`0.240×`** (`7.19 tick/s`, `+67` GC) | **`0.235×`** (`7.04 tick/s`, `+69` GC) | **`0.256×`** (`7.86 tick/s`, `+73` GC) | **`+6.9%`** sim rate / **`+9.2%`** `tick/s` | **`+9.2%`** sim rate / **`+11.6%`** `tick/s` |

- **Wave 3 W3 terminal load:** `activeTrackedMissiles = 62`, `hojFallbackTicks = 1,230`, `totalMissileUplinkDrops = 9,613`, `rfRecords = 133` — Wave 3 completed the full `+15.05 s` window in `77.48 s` (no timeout!) despite **more** HOJ ticks and uplink drops than `602b776` (`847` / `6,601`) and `e383121` (`725` / `8,110`).
- **Wave 3 W4 terminal load & memory:** `activeTrackedMissiles = 67` (`+26%` vs `602b776`'s `53`), `hojFallbackTicks = 2,931` (`+45%` vs `2,015`), `totalMissileUplinkDrops = 11,519`, heap `3.47 GiB` / used `2.89 GiB`, paused `35.7 FPS` (`0` SPEAR/patch/bridge/EW errors). Screenshot: `055149_801.png`.

---

## Clean 2-Way SARH / Aegis Comparison (`SPEAR-CEC-05`, 2026-12-27)

Clean fresh-launch A/B on [SPEAR-CEC-05-Aegis-Saturation.ini](../../../tests/manual/SPEAR-CEC-05-Aegis-Saturation.ini) (`USS Bunker Hill` CG-52 + SPY-1A + 4× SPG-62 vs `Slava` + 2× `Sovremennyy`; `24` Red missiles ordered: `Slava` `8× wp_ss-n-12` + `2× Sovremennyy` `8× wp_ss-n-22` at `Bunker Hill`; `2×` requested TC, `allowPhysicsApprox = false`, `BetterTacMap` OFF, `VerboseLogging` OFF).

| Window | `602b776` (`0.34.0.0`, `PID 30500`) | Wave 3 (`PID 8372`) | Notes |
| --- | ---: | ---: | --- |
| **W1 (`+15 s`)** | `+15.01 s` in `7.95 s` (**`1.888×`**, `11` wpns, `+4` GC) | `+15.01 s` in `8.04 s` (**`1.866×`**, `11` wpns, `+13` GC) | Full `2×` TC headroom |
| **W2 (`+15 s`)** | `+15.03 s` in `7.62 s` (**`1.974×`**, `22` wpns, `+5` GC) | `+15.06 s` in `7.80 s` (**`1.929×`**, `22` wpns, `+6` GC) | Full `2×` TC headroom |
| **W3 (`+15 s`)** | `+15.01 s` in `7.81 s` (**`1.923×`**, `25` wpns, `+2` GC) | `+15.01 s` in `7.92 s` (**`1.894×`**, `25` wpns, `+5` GC) | First `usn_rim-66h` SM-2MR SARH launches |
| **W4 (`+15 s`)** | `+15.01 s` in `7.57 s` (**`1.983×`**, `26` wpns, `+1` GC) | `+15.00 s` in `7.53 s` (**`1.992×`**, `26` wpns, `+2` GC) | `2× usn_rim-66h` SARH airborne, `112.5 FPS` paused |
| **Total (`W1–W4`)** | **`+60.06 s` in `30.94 s` (`1.941×`, `116.5 tick/s`, `+12` GC)** | **`+60.08 s` in `31.30 s` (`1.919×`, `109.5 tick/s`, `+26` GC)** | `-1.1%` (both capped at `2×` TC), `0` SPEAR/patch/bridge/EW errors |

- **Memory at W4:** `602b776` heap `2.01 GiB` / used `1.70 GiB` vs Wave 3 heap `1.91 GiB` / used `1.73 GiB`.
- **Note:** With `26` live missiles (`24` Red ASMs + `2` SM-2MR SARH), `SPEAR-CEC-05` runs comfortably at the `2.0×` time-compression cap (`~112 FPS` paused). Screenshots: `055807_590.png` (Wave 3), `060417_410.png` (`602b776`).


