---
trigger: model_decision
description: Apply before opening a PR or claiming completion on any non-trivial SPEAR feature, physics model, classifier, or Harmony patch across any pillar (RCS, IR, CEC, EW, Radar, Seeker, Guns, CIC, Sonar, AI, BMD, Damage, AirOps).
---

# SPEAR Multi-Pass Forensic Audit & Full-Catalog Verification

Run this protocol **by default** before opening a PR or claiming any non-trivial SPEAR feature or fix is ready (skip for tiny 1-line or docs-only edits).

## 1. Mandatory Fix → Re-Audit Convergence Loop
- Never ship or open a PR on the first green build.
- Execute **Pass 1** across core logic, engine integration seams, physical units, edge cases, and full data sweeps; fix every finding and add targeted regression tests.
- Execute a fresh **Pass 2** reading the updated diff line-by-line for subtler failure modes (steady-state convergence, hot-loop lock/GC overhead, cross-pillar interactions, and remaining data misses).
- Keep iterating until a pass finds **zero real bugs or logic traps**.

## 2. Full Vanilla + Workshop Catalog Sweep
- Whenever adding or modifying any classifier, lookup table, equipment tier, or physics profile, add an automated offline test that loads and sweeps the **entire** relevant `data/*_tables/*.csv` (or full platform/weapon/sensor catalog) rather than only hand-picked examples.
- Inspect both matched and excluded buckets across vanilla **and** Workshop entries (catch naming/separator variants, native vs. NATO aliases, mis-tagged entries, and out-of-domain false positives).

## 3. General Engine & Physics Audit Checklist
Verify every touched patch, equation, and scenario directly against `.game-ref/stable/Seapower-Scripts/` and vanilla `.ini` files:
- **Units, scales & reference frames:** Confirm every game field's exact unit and coordinate frame (linear vs. dB, kW vs. W, Unity vs. SI/nautical units, MSL vs. AGL/depth, world vs. local vectors) instead of assuming from field names.
- **Steady-state & time-step invariants:** Verify iterative loops converge to the intended physical equilibrium (never accidentally collapsing or diverging over long runs) and remain invariant across tick sizes and time compression.
- **Hot-loop & boundary safety:** Keep per-tick paths (`OnFixedUpdate` / `OnUpdate`) allocation-free (**0 B GC** verified by offline benchmark), throttle expensive or locked engine queries, guard inputs with `float.IsFinite`, and clamp `dt` against pause/hitch spikes.
- **Domain, lifecycle & cross-pillar seams:** Enforce strict domain/state/capability exclusions (inactive, launch/transition, destroyed, or incompatible unit/sensor types), clean up state on destroy and scene reload, and preserve UI/HUD/overlay coexistence with other pillars.
- **Test scenario ground truth:** Confirm every unit placed in a manual or QA mission `.ini` actually carries the tested equipment, loadout, or sensor in the corresponding vanilla or Workshop mod `.ini` files.
