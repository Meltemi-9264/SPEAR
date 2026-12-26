# Drone (Unmanned C2, Link Loss & Autonomy)

[All SPEAR documentation](../../README.md)

[Architecture & pillar map](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md) · [CEC](../CEC/README.md) · [EW](../EW/README.md) · [CIC](../CIC/README.md) · [Seeker](../Seeker/README.md) · [Sonar](../Sonar/README.md) · [AI](../AI/README.md)

> **Status:** Design proposal captured for future work (not yet implemented). Selected architecture: **Approach 1 — Dedicated `SPEAR.Drone` pillar + shared `SPEAR.Core` profile**.

## Why a Dedicated `SPEAR.Drone` Pillar Is Needed

Vanilla *Sea Power* and SPEAR currently treat every aircraft, ship, and submarine as human-crewed, and every drone missile as ordinary ordnance. Unmanned systems introduce distinct real-world physics and C2 behavior that do not belong scattered across six pillars:

- **Slower remote control loop:** Remotely piloted platforms incur real-world link round-trip latency (sub-100 ms on LOS RF vs. ~1–2 s+ on BLOS SATCOM, and multi-second acoustic latency for submerged UUVs) plus operator video/sensor interpretation lag — fundamentally different from a pilot sitting in a cockpit with direct sight and stick input.
- **Controller dependency & skill inheritance:** Drones depend on an external controlling station (ship, land GCS, carrier/airfield, or airborne relay). Effective operator skill comes from the **controller's** crew (not a nonexistent onboard crew), and damaging or destroying the controller threatens link continuity unless another compatible station accepts handoff.
- **Torpedo-style disconnect (hard command lockout):** Jamming, radio horizon/LOS loss, terrain masking, acoustic-noise/layer loss, or controller destruction severs the link. **No new player commands can be issued until connection is restored** — identical in spirit to a severed torpedo wire.
- **Suppression of human-only onboard behaviors:** Unmanned platforms have no pilot ejection, no onboard panic/fleeing morale breaks, and no cockpit visual lookout.
- **Autonomy under jamming without "magic AI":** Advanced drones can still make onboard decisions while jammed, *strictly bounded by what their autonomy tier, navigation state, and onboard sensors can actually observe*.

## Verified Baseline Audit (2026-12-25)

### Vanilla *Sea Power* Decompile (`.game-ref/Seapower-Scripts/`)
- `ObjectBase.cs` (`ObjectType`, lines 163–183): Only defines `Vessel`, `Submarine`, `Aircraft`, `Helicopter`, `LandUnit`, `Biologic`, `Missile`, `Torpedo`, `Decoy`, etc. — no `UAV`, `USV`, `UUV`, or `Drone` type.
- `ObjectBaseParameters.cs` (`UnitRoles`, lines 21–72): No unmanned role.
- `ObjectBase.cs` (lines 457, 1043–1046) & `Crew.cs`: Every unit receives a human `Crew` (`Green`..`Ultra`) driving reaction/contact processing, FC error, ESM ID speed, burn-through range reduction, auto-engage multiplier, repair rates, plus `Morale` / `IsFleeing`.
- `AircraftParameters.cs` (lines 33–41): Aircraft carry `_pilotIniName`, `_pilotEjectChance`, and `_pilotEjectDelay`.
- `Missile.cs` & `AmmunitionParameters.cs`: Munitions (torpedoes/missiles) already have native `ConnectionLost`, `ConnectionLostForever`, and `_wireBreakSpeedInKnots`.

### SPEAR Codebase & Data Tables
- `src/SPEAR.Core/` & `src/SPEAR.Game/CrewAdapter.cs`: No `IsDrone` / `IsUnmanned` flag or profile exists. `CrewAdapter` reads `ObjectBase._crew` and `ReactionTime.EnabledFor(unit)` uniformly for all units (missing `_crew` defaults to `Trained`).
- Workshop drones already appear in SPEAR tables as regular aircraft or missiles:
  - `data/cec_tables/04_Aircraft.csv`: `fr_mq-9a`, `usaf_mq-9`, `usaf_rq-170` (`Fixed-Wing / VTOL Plane`, `Recon / Strike UAV` / `Stealth Recon UAV`).
  - `data/seeker_tables/01_All_Guided_Munitions.csv`: `plaaf_wz-8` (`WZ-8 Reconnaissance Drone`), `Shahed_136_black` (`Shahed-136`) modeled as `Missile`.
- Existing reusable subsystems:
  - `SPEAR.EW` (`EwTypes.cs`): `DatalinkJamTier`, `SatcomUplink`, `SatcomGlobal`, and datalink jamming.
  - `SPEAR.CEC`: LOS/horizon geometry and live `CecAvailability` (`Offline`, `Reduced`, `Delay`).
  - `SPEAR.CIC` (`CicDatalinkResolver.cs`, `CicReactionPatch.cs`): reaction/OODA delay and persistence.

## Core Design

### 1. Orthogonal Autonomy & Degradation Model (Anti-Magic Guarantee)

Instead of a single vague "smartness" score, autonomy under jamming decomposes into **three independent axes**:

#### A. Autonomy Tier (onboard decision authority when C2 is cut)
| Tier | Onboard Behavior Without C2 Link | Typical Real-World Examples |
| --- | --- | --- |
| `Remote` | Zero onboard tactical choice. Lost link triggers a simple failsafe (hold/loiter, stop, ditch, or blind cruise). Cannot engage or accept retasking. | Early teleoperated UAVs/USVs, tethered/pure man-in-the-loop vehicles |
| `PreProgrammed` | Executes pre-loaded route, loiter, target-area arrival, or RTB using INS/dead-reckoning. Cannot adapt to pop-up threats or dynamically retask. | Classic tactical recon drones, `Shahed-136` INS/GNSS waypoint cruise, `WZ-8` recon run |
| `Supervised` | Continues assigned mission/ROE when cut off — can autonomously prosecute targets matching pre-authorized criteria (e.g., kill box / emitter search) or evade locked threats using **own** sensors. Requires human link for ROE exceptions or new areas. | Modern armed MALE UAVs with auto-evasion/ATR, patrol USVs, `Harop`/`Harpy`-style loitering munitions |
| `FullAutonomous` | Onboard mission computer fuses own sensors, re-plans routes around threats/terrain, dynamically prioritizes and engages targets, and coordinates locally (rare; strictly bounded by onboard compute/sensors/ROE). | Collaborative combat aircraft (loyal wingman), cutting-edge edge-AI swarms |

#### B. C2 Link State (`Connected` / `Degraded` / `Lost`)
- Driven by controller existence/status, radio horizon/LOS/terrain/relay (`SPEAR.CEC`), RF/SATCOM jamming (`SPEAR.EW`), or submerged acoustic link conditions (`SPEAR.Sonar` for UUVs).
- **Hard command lockout:** When `Lost`, **no new player orders are accepted** until connection returns — mirroring a cut torpedo wire.
- Cutting C2 removes **human steering, aborts, retasking, and shared off-board tracks**; it does *not* automatically disable onboard autonomy.

#### C. Navigation & Onboard Sensor State
- **Nav state:** `GNSS OK` vs. `GNSS Denied/Spoofed` → INS drift over time, or fallback to TERCOM/DSMAC/visual odometry if equipped.
- **Sensor state:** Onboard RF/EO/IR/acoustic sensors can still be jammed, decoyed, or weather-blinded.
- **Key invariant:** Even a `FullAutonomous` drone **cannot make omniscient decisions** if its own navigation drifts or its own sensors are blinded.

### 2. All Four Unmanned Classes (Why Missile-Class Is Special)

| Class | *Sea Power* `ObjectType` | Primary Link Medium | Special Rules |
| --- | --- | --- | --- |
| **UAV** | `Aircraft` / `Helicopter` | LOS RF, airborne/surface relay, BLOS SATCOM | Full platform drone: latency, controller binding/handoff, hard command lockout, lost-link failsafe/autonomy, suppress pilot ejection & morale/fleeing. |
| **USV** | `Vessel` | Low-mast LOS RF, SATCOM, surface mesh | Much shorter radio horizon + sea-state/wave shadowing than UAVs; persistent surface platform rules & hard command lockout. |
| **UUV** | `Submarine` | Acoustic modem (submerged) or mast/surface RF/SATCOM burst | Underwater = no RF. Acoustic links have huge multi-second latency, very low bandwidth, short range, and noise/layer sensitivity. Integrates with `SPEAR.Sonar`. |
| **Missile-class** | `Missile` | One-way INS/GNSS, man-in-the-loop RF/TV/SATCOM, or terminal seeker | **Special case (ordnance, not platform):** No pilot, morale, or carrier recovery. Vanilla already has `ConnectionLost` / `ConnectionLostForever`, and `SPEAR.Seeker` + `SPEAR.CEC` own flight & terminal guidance. `SPEAR.Drone` only supplies the `UnmannedProfile` (autonomy tier, link medium, GNSS/disconnect rules, controller binding) — no duplicate seeker hooks. |

### 3. Selected Architecture vs. Alternatives

| Approach | Description | Trade-Offs |
| --- | --- | --- |
| **Approach 1: Dedicated `SPEAR.Drone` pillar + shared `SPEAR.Core` profile *(Selected)*** | Pure zero-GC contracts in `SPEAR.Core` (`UnmannedProfile`, `UnmannedDomain`, `AutonomyTier`, `LinkMedium`, `LostLinkAction`, `DroneLinkState`). `SPEAR.Drone` (`src/SPEAR.Drone/`, `data/drone_tables/`, user override INI) owns platform drones (UAV/USV/UUV), hard command lockout, link/latency math, controller binding/handoff, human-behavior suppression, and one toggle + diagnostic UI. Missile-class guidance stays in `SPEAR.Seeker` / `SPEAR.CEC` querying the shared profile. | Clean single owner, zero duplicate missile hooks, single F10 toggle & diagnostic hub. Requires one new pillar (`Pillar #14`) and thin seams in `CIC`/`EW`/`CEC`/`Seeker`/`Sonar`/`Game`. |
| **Approach 2: Cross-pillar trait only** *(Rejected)* | Put `UnmannedProfile` in `SPEAR.Core` and scatter drone logic across `CIC`, `CEC`, `EW`, `Sonar`, `Seeker`, and `AI`. | No new project, but fragments drone lifecycle, lost-link state, and controller handoff across 6 pillars — hard to toggle, debug, or inspect. |
| **Approach 3: Full unified sim replacing missile-class guidance** *(Rejected)* | Move `Shahed-136`, `WZ-8`, and loitering munitions completely into `SPEAR.Drone`. | Duplicates `SPEAR.Seeker` / `SPEAR.CEC` hooks, risks Harmony conflicts on `Missile` seekers, and violates SPEAR's zero-overlap pillar map. |

## Planned Cross-Pillar Boundaries

| Pillar | Responsibility |
| --- | --- |
| **`SPEAR.Core`** | Pure unmanned enums, `UnmannedProfile`, `DroneLinkState`, latency & autonomy decision math (zero-GC, `.NET Standard 2.1`). |
| **`SPEAR.Drone`** *(new, Pillar #14)* | Data-driven catalog (`data/drone_tables/` + user override INI for Vanilla/Workshop units), controller assignment & handoff, link evaluation, hard command lockout on `Lost`, failsafe execution, pilot-ejection & morale suppression, per-module `Enabled` toggle, and diagnostic overlay. |
| **`SPEAR.CEC`** | LOS/radio horizon, terrain/relay chaining, and datalink offline/reduced/delay feeds consumed by `SPEAR.Drone`. |
| **`SPEAR.EW`** | Directional/omni RF datalink jamming, SATCOM uplink jamming, and planned GNSS jamming/spoofing signals. |
| **`SPEAR.CIC`** | Applies remote-operator link/video latency and controller-crew skill inheritance (`CrewAdapter` seam) instead of assuming an onboard human crew. |
| **`SPEAR.Seeker`** | Keeps ownership of missile-class flight & terminal guidance (`WZ-8`, `Shahed-136`, loitering munitions); queries `UnmannedProfile` for disconnect/autonomy/GNSS behavior. |
| **`SPEAR.Sonar`** | Future acoustic-modem link quality/latency/noise model for submerged UUVs. |
| **`SPEAR.AI`** | Future tactical doctrine execution for `Supervised` / `FullAutonomous` drones (e.g., autonomous route re-planning, threat evasion, kill-box prosecution). |

## Suggested Phased Rollout

1. **Core profile & catalog + UAV slice:** `SPEAR.Core` types, `data/drone_tables/` + INI override loader, controller binding (defaulting sensibly from launch platform/nearest compatible friendly GCS or ship), link evaluation via `CEC`/`EW`, hard command lockout, lost-link failsafes (`RTB`, `Loiter`, `Continue`), latency injection, pilot/morale suppression, toggle & diagnostics.
2. **USV slice:** Low-mast radio horizon, sea-state/wave shadowing, surface failsafes (stop/loiter/RTB).
3. **UUV slice:** Coupled with `SPEAR.Sonar` — acoustic modem range/latency/bandwidth/noise limits + mast/surface burst comms.
4. **Missile-class integration:** Thin `UnmannedProfile` hooks in `SPEAR.Seeker` / `SPEAR.CEC` for loitering munitions and recon drones (`WZ-8`, `Shahed-136`, Harop/Lancet).
5. **Deep autonomy & GNSS coupling:** Wire `SPEAR.EW` GNSS jamming/spoofing + `SPEAR.AI` dynamic re-planning/engagement for `Supervised` and `FullAutonomous` tiers.

## Open Questions for Future Implementation

- **Default controller resolution in missions:** How to pick the initial controller when a mission spawns a drone in mid-air/at sea without explicit metadata (launcher carrier/ship, nearest compatible friendly C2 unit, or virtual off-map GCS for strategic BLOS drones like `RQ-4`/`MQ-9`?).
- **Controller capacity / saturation:** Whether a single GCS/ship has a realistic max concurrent drones or bandwidth cap (affecting control latency or slot sharing).
- **Controller handoff:** Rules and transition delay when transferring a drone to another friendly compatible station before/after primary controller loss.
- **Autonomy table sourcing:** Public-source classification criteria for Workshop drones (especially distinguishing `PreProgrammed` vs. `Supervised` vs. `FullAutonomous`).
- **Player UX feedback:** Clear visual/HUD/map indicator distinguishing `Connected` vs. `Degraded (Latency)` vs. `Lost Link (Autonomy Active / Command Locked)` without cluttering the tactical map.

## Realism & Compatibility Policy

- Enforce strict real-world physics and historical doctrine: no magic omniscient autonomy through blinded sensors/jammed navigation, no RF through seawater for submerged UUVs, and no ignoring lost link on player orders by default.
- Zero `.ini` modifications to Vanilla or Workshop packs — classify via `data/drone_tables/` and optional user overrides.
- Permanent per-module `Enabled` toggle consistent with SPEAR policy.
- Do not add cross-mod compatibility with *ExtendedGuidance*.
