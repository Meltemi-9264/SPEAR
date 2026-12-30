# DynamicIR

[All SPEAR documentation](../README.md)

Add IR design notes, reference files, and test reports directly to this folder.

- [SPEAR source](../../src/SPEAR.IR/)
- [Four-mod integration and QA](../Shared/AIO_INTEGRATION.md)
- [Offline tests](../../tests/SPEAR.IR.Tests/)

## Branch-Specific Thrust & Weight Invariants

- **`[stable]` (`main`, `PR #128`, `#126`):** `FixedWingFlightPhysics` sets `ThrustForce = EngineSettingThrust(Throttle)` with no altitude lapse, so `MotionController.ThrustPercent` is already sea-level-normalized (`0..1` dry, `>1` wet). Do **not** divide by `densityRatio` in `TargetThermalEngine.ResolveAircraftThrustPercent`; detect early reheat via `ReheatFraction > 0.005f` (with `ThrustPercent > 1.02f` fallback).
- **`default` (`release/default-0.9.3`, `PR #127`, `#126`):** `ThrustPercent` includes `ThrustLapse(alt)`, so `default` recovers sea-level-equivalent load by dividing by `ThrustLapse(alt)`.
- **Gen-3 seeker spectral weight parity:** Both `DynamicIrOverlay._refAim9m` and `ThermalProfileCatalog.BuildSeekerProfile` must stay aligned with `SPEAR.Core.IrSeekerClassifier` (`mwir=0.72`, `lwir=0.28`, `backgroundRejection=0.62` for AIM-9M/IRCCM class, `0.50` for AIM-9L / AA-6D).

## Standalone documentation

Snapshot from [DynamicIR](Standalone/) on 2026-12-12. Build instructions and links to source files may depend on the original checkout.

- [Documentation and supporting files](Standalone/docs/)
- [Knowledge base](Standalone/docs/kb/)
- [CHANGELOG.md](Standalone/CHANGELOG.md)
- [IR_DISCOVERY_AND_ANALYSIS.md](Standalone/IR_DISCOVERY_AND_ANALYSIS.md)
- [README.md](Standalone/README.md)
- [data/reference_catalog/README.md](Standalone/data/reference_catalog/README.md)
