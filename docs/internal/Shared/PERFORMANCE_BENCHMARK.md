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

