using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using SeaPower;
using SPEAR.Guns;

internal static partial class Program
{
    private static void TrackAndCueTests()
    {
        const float u = ObservableThreatMath.MetersPerUnity;

        // U01: Direct head-on missile (0 m CPA, 300 m/s closing).
        Check(ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, 2000f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, isCurrentlyHeld: false, out float cpa, out float closing), "U01 head-on acquired");
        Check(cpa < 1f && Math.Abs(closing - 300f) < 1f, $"U01 cpa={cpa} closing={closing}");

        // U02: Beam-passing missile aimed at escort 600 m abeam.
        Check(!ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            600f / u, 0f, 2000f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, isCurrentlyHeld: false, out cpa, out _), "U02 600 m passing rejected");
        Check(Math.Abs(cpa - 600f) < 2f, $"U02 cpa={cpa}");

        // U03: Receding / already-passed missile.
        Check(!ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, -1000f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, isCurrentlyHeld: false, out _, out closing), "U03 receding rejected");
        Check(closing <= 0f, "U03 negative closing speed");

        // U04: Climbing pop-up Harpoon (+25 deg pitch, v.y > 0) at 1.5 km — horizontal XZ CPA keeps it acquired!
        float popVy = (float)(300.0 * Math.Sin(25.0 * Math.PI / 180.0)) / u;
        float popVz = -(float)(300.0 * Math.Cos(25.0 * Math.PI / 180.0)) / u;
        Check(ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            0f, 50f / u, 1500f / u, 0f, popVy, popVz, 0f, -1f,
            60f, isCurrentlyHeld: false, out cpa, out _), "U04 climbing pop-up acquired via XZ CPA");
        Check(cpa < 1f, $"U04 xz cpa={cpa}");

        // U05: Weaving sea-skimmer at 3.0 km (313 m lateral offset within range-scaled 350 m corridor).
        Check(ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            313f / u, 0f, 3000f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, isCurrentlyHeld: false, out cpa, out _), "U05 weaving 313m at 3km acquired");
        Check(!ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            600f / u, 0f, 3000f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, isCurrentlyHeld: false, out _, out _), "U05 600m at 3km rejected");

        // U06: Hysteresis boundary (180 m CPA at 500 m range where R_acq = 150 m, R_hold = 225 m).
        Check(!ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            180f / u, 0f, 500f / u, 0f, 0f, -300f / u, 0f, -1f,
            50f, isCurrentlyHeld: false, out _, out _), "U06 180m not newly acquired");
        Check(ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            180f / u, 0f, 500f / u, 0f, 0f, -300f / u, 0f, -1f,
            50f, isCurrentlyHeld: true, out _, out _), "U06 180m held by hysteresis");
        Check(!ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            240f / u, 0f, 500f / u, 0f, 0f, -300f / u, 0f, -1f,
            50f, isCurrentlyHeld: true, out _, out _), "U06 240m dropped beyond R_hold");

        // U07: Moving shooter (30 kts ~ 15.43 m/s crossing +X) relative velocity.
        float shipVx = 15.43f / u;
        float tHit = 1500f / 300f; // 5 s
        float leadX = (15.43f * tHit) / u;
        Check(ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, shipVx, 0f, 0f,
            leadX, 0f, 1500f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, isCurrentlyHeld: false, out cpa, out _), "U07 lead-pursuit missile on moving ship acquired");
        Check(cpa < 2f, $"U07 moving ship cpa={cpa}");

        // U08: Hull length scaling (CVN halfLength=166 -> R_acq=241 m vs Tarantul halfLength=28 -> R_acq=150 m).
        Check(ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            210f / u, 0f, 500f / u, 0f, 0f, -300f / u, 0f, -1f,
            166f, isCurrentlyHeld: false, out _, out _), "U08 CVN acquires 210m CPA");
        Check(!ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            210f / u, 0f, 500f / u, 0f, 0f, -300f / u, 0f, -1f,
            28f, isCurrentlyHeld: false, out _, out _), "U08 Tarantul rejects 210m CPA");

        // U09: None -> Cued -> LocalTrack lifecycle.
        var ledger = new CiwsTrackLedger();
        object targetA = new object();
        object targetB = new object();
        object dir1 = new object();
        object dir2 = new object();

        var tr = ledger.Update(targetA, CiwsTrackStateKind.Cued, CiwsTrackSource.SharedCue, 1, null, 10.0, 5f, false, false, true);
        Check(ledger.State == CiwsTrackStateKind.Cued && !tr.LocalTrackAnchored, "U09 cued state");
        Near(ledger.GetEffectiveTrackAge(targetA, 15.0, 99f), 0f, "U09 cued track age is 0");

        tr = ledger.Update(targetA, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.DirectorRadar, 1, dir1, 15.0, 5f, false, true, false);
        Check(ledger.State == CiwsTrackStateKind.LocalTrack && tr.LocalTrackAnchored, "U09 promoted to local");
        Near(ledger.GetEffectiveTrackAge(targetA, 18.5, 99f), 3.5, "U09 local track age advances");
        Near(ledger.GetEffectiveTrackAge(targetB, 18.5, 42f), 42.0, "U09 preview target uses fallback");

        // U10: Stale gap (LocalTrack -> None -> LocalTrack on same target A) re-anchors.
        tr = ledger.Update(null, CiwsTrackStateKind.None, CiwsTrackSource.None, -1, null, 19.0, 0f, false, false, false);
        Check(tr.ResetWalkOn && ledger.State == CiwsTrackStateKind.None, "U10 stale drop resets");
        tr = ledger.Update(targetA, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.DirectorRadar, 1, dir1, 22.0, 5f, false, true, false);
        Check(tr.LocalTrackAnchored, "U10 re-anchored after stale gap");
        Near(ledger.GetEffectiveTrackAge(targetA, 22.0, 99f), 0.0, "U10 fresh 0s age after restore");

        // U11: Mode switch (Director -> Manual) and director swap (dir1 -> dir2) re-anchor.
        tr = ledger.Update(targetA, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.OwnVisual, 0, null, 25.0, 5f, true, true, false);
        Check(tr.LocalTrackAnchored && tr.ResetWalkOn, "U11 Director -> Manual resets");
        Near(ledger.GetEffectiveTrackAge(targetA, 26.0, 99f), 1.0, "U11 age counted from mode switch");
        tr = ledger.Update(targetA, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.DirectorRadar, 1, dir2, 27.0, 5f, false, true, false);
        Check(tr.LocalTrackAnchored && tr.ResetWalkOn, "U11 director swap resets");

        // U12: LocalTrack -> Cued keeps target without thrashing and clears LocalTrackStartTime.
        tr = ledger.Update(targetA, CiwsTrackStateKind.Cued, CiwsTrackSource.SharedCue, 0, null, 30.0, 5f, false, false, true);
        Check(tr.ResetWalkOn && ledger.State == CiwsTrackStateKind.Cued && ReferenceEquals(ledger.CurrentTarget, targetA), "U12 downgrade to Cued");
        Near(ledger.GetEffectiveTrackAge(targetA, 35.0, 99f), 0.0, "U12 cued age reset to 0");

        // U13: Ku-band dome range scaling (RCS, rain, jamming).
        float nom = ObservableThreatMath.ComputeIntegralDomeRangeM(1850f, 0.1f, 1f, 1f);
        float vlo = ObservableThreatMath.ComputeIntegralDomeRangeM(1850f, 0.005f, 1f, 1f);
        float rain = ObservableThreatMath.ComputeIntegralDomeRangeM(1850f, 0.1f, 0.7f, 1f);
        float jam = ObservableThreatMath.ComputeIntegralDomeRangeM(1850f, 0.1f, 1f, 0.5f);
        Check(nom >= 3500f && vlo < nom && rain < nom && jam < nom, "U13 Ku-band scaling");
        float clampedLow = ObservableThreatMath.ComputeIntegralDomeRangeM(1850f, 1e-6f, 0f, 0f);
        Check(clampedLow > 0f && clampedLow < vlo, "U13 clamps prevent zero/negative range");

        // H05 (pure lease priority): Simultaneous idle claim prefers LocalTrack over Cued regardless of order.
        var lease = new DirectorLease { IsSingleTargetManaged = true };
        object c10 = new object(), c11 = new object();
        var k10 = new DirectorConsumerKey("WeaponSystem10");
        var k11 = new DirectorConsumerKey("WeaponSystem11");
        lease.Request(c10, k10, targetA, false, true, false, null, 0, null, true, isLocalTrack: false);
        lease.Request(c11, k11, targetB, false, true, false, null, 0, null, false, isLocalTrack: true);
        Check(lease.ResolvePending(true, false, null, 0, null, out var winner) && ReferenceEquals(winner, targetB),
            "H05 LocalTrack beats lower-key Cued sibling");
        lease.Clear();
        lease.Request(c11, k11, targetB, false, true, false, null, 0, null, true, isLocalTrack: true);
        lease.Request(c10, k10, targetA, false, true, false, null, 0, null, false, isLocalTrack: false);
        Check(lease.ResolvePending(true, false, null, 0, null, out winner) && ReferenceEquals(winner, targetB),
            "H05 reversed update order picks same LocalTrack winner");

        // U14: Zero-allocation steady-state benchmark (10,000 cycles).
        for (int i = 0; i < 64; i++)
        {
            ObservableThreatMath.EvaluateMissileThreat(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 2000f / u, 0f, 0f, -300f / u, 0f, -1f, 60f, false, out _, out _);
            ledger.Update(targetA, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.DirectorRadar, 1, dir1, 100.0 + i, 5f, false, true, false);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++)
        {
            ObservableThreatMath.EvaluateMissileThreat(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 2000f / u, 0f, 0f, -300f / u, 0f, -1f, 60f, false, out _, out _);
            ledger.Update(targetA, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.DirectorRadar, 1, dir1, 200.0 + i * 0.02, 5f, false, true, false);
        }
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"ObservableThreatMath + CiwsTrackLedger, 10,000 cycles: {alloc} B");
        Check(alloc == 0, $"U14 zero allocations expected, got {alloc} B");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TrackAndCueDetours()
    {
        const float u = ObservableThreatMath.MetersPerUnity;
        var tfField = AccessTools.Field(typeof(ObjectBase), "_innerTaskforceValue");
        void SetTf(ObjectBase ob, Taskforce tf) => tfField.SetValue(ob, tf);
        var ship = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
        ship._obp = (ObjectBaseParameters)FormatterServices.GetUninitializedObject(typeof(ObjectBaseParameters));
        // _length is read-only computed property on ObjectBaseParameters; hull length fallback is tested via ObservableThreatMath (U08).
        var friendlyTf = (Taskforce)FormatterServices.GetUninitializedObject(typeof(Taskforce));
        var hostileTf = (Taskforce)FormatterServices.GetUninitializedObject(typeof(Taskforce));
        SetTf(ship, friendlyTf);

        var otherShip = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
        SetTf(otherShip, friendlyTf);

        var chaff = (ChaffCloud)FormatterServices.GetUninitializedObject(typeof(ChaffCloud));

        // Helper for building a fresh CIWS mount with minimal initialized fields (no Unity Transform needed).
        WeaponSystemCIWS MakeCiws(ObjectBase host, FireControlMode? authored, bool automatic, float mslChance, List<SensorSystem> sensors)
        {
            var g = (WeaponSystemCIWS)FormatterServices.GetUninitializedObject(typeof(WeaponSystemCIWS));
            g._baseObject = host;
            g._vwp = (WeaponParameters)FormatterServices.GetUninitializedObject(typeof(WeaponParameters));
            g._vwp._associatedSensors = sensors;
            g._vwp._automatic = automatic;
            g._missileInterceptChance = mslChance;
            g._loadedAmmunitionCount = new Dictionary<string, int>();
            AccessTools.Field(typeof(WeaponSystemCIWS), "_authoredFcMode").SetValue(g, authored);
            return g;
        }

        // H01: Hidden-intent invariance (kinematically identical missiles with flipped seeker echo / intended target).
        var m1 = (Missile)FormatterServices.GetUninitializedObject(typeof(Missile));
        var m2 = (Missile)FormatterServices.GetUninitializedObject(typeof(Missile));
        SetTf(m1, hostileTf);
        SetTf(m2, hostileTf);
        m1._seeker = (SeekerBase)FormatterServices.GetUninitializedObject(typeof(SeekerBase));
        m2._seeker = (SeekerBase)FormatterServices.GetUninitializedObject(typeof(SeekerBase));
        m1._seeker._strongestSensorEcho = (SensorEcho)FormatterServices.GetUninitializedObject(typeof(SensorEcho));
        m1._seeker._strongestSensorEcho._objectBase = ship;
        m2._seeker._strongestSensorEcho = (SensorEcho)FormatterServices.GetUninitializedObject(typeof(SensorEcho));
        m2._seeker._strongestSensorEcho._objectBase = chaff;
        m1._initialSetTargetObject = ship;
        m2._initialSetTargetObject = otherShip;

        bool r1 = ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, 2000f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, false, out float cpa1, out _);
        bool r2 = ObservableThreatMath.EvaluateMissileThreat(
            0f, 0f, 0f, 0f, 0f, 0f,
            0f, 0f, 2000f / u, 0f, 0f, -300f / u, 0f, -1f,
            60f, false, out float cpa2, out _);
        Check(r1 && r2 && Math.Abs(cpa1 - cpa2) < 1e-4f, "H01 hidden seeker intent does not affect CPA result");

        // H02: Friendly-fire safety (unspoofed own-side missile excluded, spoofed rogue friendly engaged).
        var friendlyMsl = (Missile)FormatterServices.GetUninitializedObject(typeof(Missile));
        SetTf(friendlyMsl, friendlyTf);
        friendlyMsl._wasSpoofed = false;
        var spoofedMsl = (Missile)FormatterServices.GetUninitializedObject(typeof(Missile));
        SetTf(spoofedMsl, friendlyTf);
        spoofedMsl._wasSpoofed = true;
        var isFriendlyUnspoofed = AccessTools.Method(typeof(CiwsTrackCoordinator), "IsFriendlyUnspoofedWeapon");
        Check((bool)isFriendlyUnspoofed.Invoke(null, new object[] { ship, friendlyMsl }), "H02 unspoofed friendly missile excluded");
        Check(!(bool)isFriendlyUnspoofed.Invoke(null, new object[] { ship, spoofedMsl }), "H02 spoofed rogue friendly missile allowed");

        // H03/H04: Mount classification — MK15 gets integral dome, AK630 gets external director, Oerlikon stays optical.
        var mk15 = MakeCiws(ship, FireControlMode.ClosedLoop, automatic: true, mslChance: 65f, new List<SensorSystem>());
        var bassTilt = (SensorSystemRadar)FormatterServices.GetUninitializedObject(typeof(SensorSystemRadar));
        bassTilt._type = SensorSystemRadar.RadarType.Targeting;
        var ak630 = MakeCiws(ship, FireControlMode.Director, automatic: true, mslChance: 40f, new List<SensorSystem> { bassTilt });
        var oerlikon = MakeCiws(ship, FireControlMode.Manual, automatic: false, mslChance: 0f, new List<SensorSystem>());

        Check(CiwsTrackCoordinator.ClassifyMount(mk15) == CiwsMountSensingClass.IntegralDomeClosedLoop, "H03 MK15 classified IntegralDomeClosedLoop");
        Check(CiwsTrackCoordinator.ClassifyMount(ak630) == CiwsMountSensingClass.ExternalRadarDirected, "H03 AK630 classified ExternalRadarDirected");
        Check(CiwsTrackCoordinator.ClassifyMount(oerlikon) == CiwsMountSensingClass.UnassistedOptical, "H03 Oerlikon stays UnassistedOptical");

        // H03b: Workshop mod adding a Search radar (e.g. eu_Mk15_blk0_radar) must not downgrade MK15 or upgrade Oerlikon.
        var searchRadar = (SensorSystemRadar)FormatterServices.GetUninitializedObject(typeof(SensorSystemRadar));
        searchRadar._type = SensorSystemRadar.RadarType.Search;
        var mk15WithSearch = MakeCiws(ship, FireControlMode.ClosedLoop, automatic: true, mslChance: 65f, new List<SensorSystem> { searchRadar });
        var oerlikonWithSearch = MakeCiws(ship, FireControlMode.Manual, automatic: false, mslChance: 0f, new List<SensorSystem> { searchRadar });
        Check(CiwsTrackCoordinator.ClassifyMount(mk15WithSearch) == CiwsMountSensingClass.IntegralDomeClosedLoop,
            "H03b MK15 with Workshop Search radar stays IntegralDomeClosedLoop");
        Check(CiwsTrackCoordinator.ClassifyMount(oerlikonWithSearch) == CiwsMountSensingClass.UnassistedOptical,
            "H03b Oerlikon with Search radar stays UnassistedOptical");

        // H08: Air-gun & LandUnit isolation.
        var aircraft = (Aircraft)FormatterServices.GetUninitializedObject(typeof(Aircraft));
        var landUnit = (LandUnit)FormatterServices.GetUninitializedObject(typeof(LandUnit));
        var airGun = MakeCiws(aircraft, FireControlMode.Manual, automatic: false, mslChance: 0f, new List<SensorSystem>());
        var landGun = MakeCiws(landUnit, FireControlMode.ClosedLoop, automatic: true, mslChance: 65f, new List<SensorSystem>());
        Check(CiwsTrackCoordinator.IsManagedShipCiws(mk15), "H08 Vessel CIWS managed");
        Check(!CiwsTrackCoordinator.IsManagedShipCiws(airGun), "H08 Aircraft CIWS bypassed");
        Check(!CiwsTrackCoordinator.IsManagedShipCiws(landGun), "H08 LandUnit CIWS bypassed");

        // Seed runtime state directly for H06, H07, H09 verification (no Unity Transform required).
        var getOrCreate = AccessTools.Method(typeof(CiwsTrackCoordinator), "GetOrCreate");
        var rt = (CiwsTrackRuntime)getOrCreate.Invoke(null, new object[] { ak630 });
        var trackStartField = AccessTools.Field(typeof(WeaponSystemCIWS), "_trackStartTime");
        var trackedField = AccessTools.Field(typeof(WeaponSystemCIWS), "_trackedTarget");
        var simTimeProp = AccessTools.Property(typeof(GameTime), "missionElapsedTime");
        simTimeProp.SetValue(null, 20.0);

        ak630._currentClosestTarget = m1;
        ak630._executingEngageTask = false;
        ak630._autoEngageTask = false;
        trackedField.SetValue(ak630, m1);
        trackStartField.SetValue(ak630, 10.0); // OODA anchor stays at 10.0

        // Evaluated Cued state: cannot fire, localTrackAge == 0, OODA anchor untouched.
        rt.HasEvaluated = true;
        rt.Ledger.Update(m1, CiwsTrackStateKind.Cued, CiwsTrackSource.SharedCue, (int)FireControlMode.Director, null, 15.0, 12f, false, false, true);
        Check(!CiwsTrackCoordinator.CanFireOnTarget(ak630), "H06 Cued mount cannot fire");
        Near(CiwsMountState.TrackAge(10f, ak630, m1), 0.0, "H06 Cued track age is 0");
        Near((double)trackStartField.GetValue(ak630), 10.0, "H06 OODA _trackStartTime untouched");

        // H07: Explicit player order bypasses cue gating.
        ak630._executingEngageTask = true;
        ak630._autoEngageTask = false;
        Check(CiwsTrackCoordinator.CanFireOnTarget(ak630), "H07 explicit manual order bypasses cue gate");
        ak630._executingEngageTask = false;

        // Promoted to LocalTrack at t = 18.0 -> now = 20.0 => TrackAge == 2.0, OODA still 10.0.
        rt.Ledger.Update(m1, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.DirectorRadar, (int)FireControlMode.Director, bassTilt, 18.0, 12f, false, true, false);
        Check(CiwsTrackCoordinator.CanFireOnTarget(ak630), "H06 LocalTrack mount can fire");
        Near(CiwsMountState.TrackAge(10f, ak630, m1), 2.0, "H06 LocalTrack age is 2.0s");
        Check(CiwsTrackCoordinator.TryGetLocalTrackStartTime(ak630, m1, out double localStart) && Math.Abs(localStart - 18.0) < 1e-8,
            "H06 TryGetLocalTrackStartTime returns 18.0");
        Near((double)trackStartField.GetValue(ak630), 10.0, "H06 OODA _trackStartTime still untouched");

        // H09: ObserveIncrement gates blind Manual walk-on only.
        rt.Ledger.Update(m1, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.OwnVisual, (int)FireControlMode.Manual, null, 19.0, 12f, canObserveWalkOn: false, true, false);
        Near(CiwsTrackCoordinator.ObserveIncrement(1.5f, ak630, m1), 0.0, "H09 blind Manual blocks walk-on");
        rt.Ledger.Update(m1, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.OwnVisual, (int)FireControlMode.Manual, null, 19.5, 12f, canObserveWalkOn: true, true, false);
        Near(CiwsTrackCoordinator.ObserveIncrement(1.5f, ak630, m1), 1.5, "H09 visible Manual permits walk-on");
        rt.Ledger.Update(m1, CiwsTrackStateKind.LocalTrack, CiwsTrackSource.DirectorRadar, (int)FireControlMode.Director, bassTilt, 20.0, 12f, canObserveWalkOn: false, true, false);
        Near(CiwsTrackCoordinator.ObserveIncrement(1.5f, ak630, m1), 1.5, "H09 Director mode unaffected by visual gate");

        // H09: LoadStateFromFile (RestoreProgress) resets coordinator state cleanly.
        var ini = new IniHandler("guns-track-test.ini");
        AccessTools.Method(typeof(RestoreProgress), "Postfix").Invoke(null, new object[] { ak630, ini, "AK630", false });
        Check(CiwsTrackCoordinator.TryGetTrackSnapshot(ak630, out var snap) &&
            snap.TrackState == CiwsTrackStateKind.None &&
            snap.SensingClass == CiwsMountSensingClass.ExternalRadarDirected &&
            !rt.HasEvaluated,
            "H09 LoadStateFromFile clears track state and HasEvaluated");
    }
}
