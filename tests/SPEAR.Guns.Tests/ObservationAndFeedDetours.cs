using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Guns;
using UniRx;
using UnityEngine;

internal static partial class Program
{
    private static WeaponSystemGun MakeConfiguredGun(
        ObjectBase ship,
        string section,
        string systemName,
        List<SensorSystem> sensors,
        int maxAmmo,
        int rpm,
        float reloadTime,
        WeaponMagazineSystem? mag = null)
    {
        var g = MakeTestGun(ship, section, sensors);
        g._systemName = systemName;
        g._vwp._systemName = systemName;
        g._vwp._maxAmmoCount = maxAmmo;
        g._vwp._fireRatePerMinute = rpm;
        g._vwp._magazineReloadTime = reloadTime;
        g._vwp._associatedMagazine = mag;
        g._vwp._sharesReloadWithSystems = new List<WeaponSystem>();
        g._sharedLoadedAmmoCount = maxAmmo;
        Set(g, "_isReloading", false);
        Set(g, "_remainingReloadTime", 0f);
        Set(g, "_isEmpty", false);
        Set(g, "_isOffline", false);
        return g;
    }

    private static WeaponMagazineSystem MakeTestMagazine(int count)
    {
        var mag = Blank<WeaponMagazineSystem>();
        var ap = Blank<AmmunitionParameters>();
        ap._ammunitionFileName = "usn_cal_127mm";
        ap._magazineAmmoCount = count;
        var ammo = Blank<Ammunition>();
        ammo._ap = ap;
        mag._ammunitionDictionary = new Dictionary<string, Ammunition> { ["usn_cal_127mm"] = ammo };
        mag._ammunitionList = new List<Ammunition> { ammo };
        return mag;
    }

    private static void ObservationAndFeedFixture()
    {
        try
        {
            DirectorCoordinator.Clear();
            GunFeedCoordinator.Clear();

            // H03: Midnight optical director (Optics, NV=0.05) gives 0 credit when ObservationProbeOverride == false
            {
                var ship = Blank<Vessel>();
                ship._obp = Blank<ObjectBaseParameters>();
                ship._obp._systems = new List<BaseSystem>();
                ship._obp._weaponSystems = new List<WeaponSystem>();
                var optics = Blank<SensorSystemVisual>();
                optics._baseObject = ship;
                optics._sectionName = "SensorSystem1";
                optics._nightVisionLevel = 0.05f;
                optics._fcSolutionGainRate = 0.75f;
                optics._fcTracksRounds = false;
                optics._solution = 0f;
                Set(optics, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
                Set(optics, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
                var target = Blank<Vessel>();
                optics._targetObject = target;

                var gun = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem> { optics }, 20, 20, 60f);
                gun._targetObject = target;
                gun._currentShootingMode = WeaponSystemGun.ShootingMode.Naval;
                gun._projectileToTargetTime = 10.0;
                var pending = new List<Vector2>();
                Set(gun, "_pendingSplashes", pending);

                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 100.0);
                DirectorCoordinator.ObservationProbeOverride = (_, _, _) => false;
                pending.Add(new Vector2(110f, 0.5f));
                DirectorCoordinator.RecordGunSplash(gun);
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 111.0);
                DirectorCoordinator.ProcessGunSplash(gun);

                Check(optics._solution == 0f && gun._solution == 0f, "H03 midnight optical director grants 0 splash credit");
            }

            // H04: Jammed / masked Kite_Screech does NOT climb _solution or jump to _fcMinSolution (0.8)
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                ship._obp = Blank<ObjectBaseParameters>();
                ship._obp._systems = new List<BaseSystem>();
                ship._obp._weaponSystems = new List<WeaponSystem>();
                var radar = MakeTestRadar(ship, "SensorSystem13", channels: 1);
                radar._fcTracksRounds = true;
                radar._fcMinSolution = 0.8f;
                Set(radar, "_fcProfileResolved", true);
                radar._solution = 0f;
                var target = Blank<Vessel>();
                radar._targetObject = target;
                var gun = MakeConfiguredGun(ship, "WeaponSystem8", "100mm_AK-100", new List<SensorSystem> { radar }, 100, 50, 30f);
                gun._targetObject = target;
                ship._obp._weaponSystems.Add(gun);

                DirectorCoordinator.ObservationProbeOverride = (_, s, _) => ReferenceEquals(s, radar) ? false : (bool?)false;
                DirectorCoordinator.StepSensorNavalSolution(radar);
                Check(radar._solution == 0f, "H04 jammed radar does not climb or jump to _fcMinSolution");
                Check(DirectorCoordinator.ResolveGunDirector(gun) == null, "H04 jammed radar not selected as live director");
                Check(DirectorCoordinator.GetGunRoundTrackingSensor(gun) == null, "H04 jammed radar not selected for round tracking");
            }

            // H05: Unobserved local fallback stays 0 (no shared-cue buildup)
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                ship._obp = Blank<ObjectBaseParameters>();
                ship._obp._systems = new List<BaseSystem>();
                ship._obp._weaponSystems = new List<WeaponSystem>();
                var target = Blank<Vessel>();
                var gun = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem>(), 20, 20, 60f);
                gun._targetObject = target;
                gun._solution = 0f;
                DirectorCoordinator.ObservationProbeOverride = (_, _, _) => false;
                DirectorCoordinator.RefreshGunNavalSolution(gun);
                Check(gun._solution == 0f, "H05 unobserved local fallback stays 0");
            }

            // H06: Third-party visual spotter (+5 s relay, 0.5x bonus, 0.85 stationary / 0.65 moving cap, NeedsSpottingFire exits)
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                ship._obp = Blank<ObjectBaseParameters>();
                ship._obp._systems = new List<BaseSystem>();
                ship._obp._weaponSystems = new List<WeaponSystem>();
                var radar = MakeTestRadar(ship, "SensorSystem10", channels: 2);
                radar._fcTracksRounds = true;
                Set(radar, "_fcProfileResolved", true);
                radar._solution = 0f;
                var targetStat = Blank<Vessel>();
                targetStat._velocityInKnots = 0f;
                var targetMove = Blank<Vessel>();
                targetMove._velocityInKnots = 20f;
                radar._targetObject = targetStat;

                var gun = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem> { radar }, 20, 20, 60f);
                gun._targetObject = targetStat;
                gun._currentShootingMode = WeaponSystemGun.ShootingMode.Naval;
                gun._projectileToTargetTime = 20.0;
                var pending = new List<Vector2>();
                Set(gun, "_pendingSplashes", pending);

                DirectorCoordinator.ObservationProbeOverride = (_, _, _) => false;
                DirectorCoordinator.ThirdPartySpotterOverride = (_, _) => true;

                // Stationary target -> ceiling 0.85, +5 s relay
                var dStat = DirectorCoordinator.EvaluateGunObservation(gun, targetStat, readOnly: false);
                Check(dStat.Source == GunObservationSource.ThirdPartySpotter && Math.Abs(dStat.SpotCeiling - 0.85f) < 1e-5f,
                    "H06 stationary third-party spotter");
                Check(DirectorCoordinator.CanGunObserveFallOfShot(gun), "H06 can observe via spotter");
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 50.0);
                pending.Add(new Vector2(70f, 0.1f));
                DirectorCoordinator.RecordGunSplash(gun);
                Near(pending[0].x, 75.0, "H06 +5 s relay delay applied");
                Near(AccessTools.FieldRefAccess<WeaponSystemGun, double>("_canFireSpotShotTime")(gun), 75.0,
                    "H02/H06 spotting gate stamped in RecordGunSplash");

                gun._solution = 0.845f;
                Check(!DirectorCoordinator.NeedsGunSpottingFire(gun, true), "H06 NeedsSpottingFire exits at 0.85 ceiling");

                // Moving target -> ceiling 0.65
                gun._targetObject = targetMove;
                gun._solution = 0.645f;
                var dMove = DirectorCoordinator.EvaluateGunObservation(gun, targetMove, readOnly: false);
                Check(Math.Abs(dMove.SpotCeiling - 0.65f) < 1e-5f, "H06 moving target ceiling 0.65");
                Check(!DirectorCoordinator.NeedsGunSpottingFire(gun, true), "H06 NeedsSpottingFire exits at 0.65 ceiling");

                // Unobserved -> NeedsSpottingFire returns false (no blind-fire stall)
                DirectorCoordinator.ThirdPartySpotterOverride = (_, _) => false;
                gun._solution = 0.0f;
                Check(!DirectorCoordinator.CanGunObserveFallOfShot(gun), "H06 unobserved returns false");
                Check(!DirectorCoordinator.NeedsGunSpottingFire(gun, true), "H06 unobserved exits spotting gate");
            }

            // H07: Read-only preview mode (PredictCombinedKillChance) ignores live dish-FOV rejection
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                ship._obp = Blank<ObjectBaseParameters>();
                ship._obp._systems = new List<BaseSystem>();
                ship._obp._weaponSystems = new List<WeaponSystem>();
                var radar = MakeTestRadar(ship, "SensorSystem10", channels: 2);
                radar._fcTracksRounds = true;
                var target = Blank<Vessel>();
                var gun = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem> { radar }, 20, 20, 60f);
                gun._targetObject = target;

                DirectorCoordinator.ObservationProbeOverride = (_, _, _) => false;
                Check(DirectorCoordinator.ResolveGunDirector(gun) == null, "H07 live mode rejects unobservable radar");
                var prev = DirectorCoordinator.EnterGunPreview(target);
                try
                {
                    Check(ReferenceEquals(DirectorCoordinator.ResolveGunDirector(gun), radar),
                        "H07 read-only preview preserves radar without mutating state");
                }
                finally
                {
                    DirectorCoordinator.ExitGunPreview(prev);
                }
            }

            // H08: Stock MK45 continuous hoist, StartReload suppressed, CanForceReload false, legacy reload save cleared
            {
                DirectorCoordinator.Clear();
                GunFeedCoordinator.Clear();
                var ship = Blank<Vessel>();
                var mag = MakeTestMagazine(600);
                var mk45 = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem>(), 20, 20, 60f, mag);
                Check(GunFeedCoordinator.QualifiesForContinuousHoist(mk45), "H08 stock MK45 qualifies");
                Check(GunFeedCoordinator.SuppressBatchReload(mk45), "H08 batch reload suppressed with reserve");
                Check(!mk45.CanForceReload(), "H08 CanForceReload blocked on MK45");

                mk45._sharedLoadedAmmoCount = 0;
                mk45.StartReload();
                Check(!mk45._isReloading, "H08 StartReload detour suppresses 60s lockout");

                // Legacy mid-reload save cleared on load
                Set(mk45, "_isReloading", true);
                Set(mk45, "_remainingReloadTime", 42f);
                GunFeedCoordinator.OnWeaponLoaded(mk45);
                Check(!mk45._isReloading && mk45._remainingReloadTime == 0f, "H08 legacy mid-reload save cleared");

                // Replenishment tick advances ready count accurately without exceeding cap
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 0.0);
                mk45._sharedLoadedAmmoCount = 10;
                GunFeedCoordinator.TickReplenishment(mk45);
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 15.0);
                GunFeedCoordinator.TickReplenishment(mk45);
                Check(mk45._sharedLoadedAmmoCount == 14, $"H08 hoist added 4 rounds in 15s (got {mk45._sharedLoadedAmmoCount})");
            }

            // H09 & W04: Negative controls (MK75, MK42, AK-130, AK-725, MK33, Workshop modified MK45/OTO127/OTO76_SR)
            {
                var ship = Blank<Vessel>();
                var mag = MakeTestMagazine(600);
                var mk75 = MakeConfiguredGun(ship, "WeaponSystem4", "MK75", new List<SensorSystem>(), 80, 80, 60f, mag);
                var mk42 = MakeConfiguredGun(ship, "WeaponSystem1", "MK42", new List<SensorSystem>(), 40, 34, 60f, mag);
                var ak130 = MakeConfiguredGun(ship, "WeaponSystem1", "130mm_AK-130", new List<SensorSystem>(), 150, 40, 30f, mag);
                var ak725 = MakeConfiguredGun(ship, "WeaponSystem6", "AK725", new List<SensorSystem>(), 100, 200, 30f, mag);
                var mk33 = MakeConfiguredGun(ship, "WeaponSystem2", "MK33", new List<SensorSystem>(), 20, 45, 60f, mag);
                var wsMk45Reload0 = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem>(), 20, 20, 0f, mag);
                var wsMk45Mod4 = MakeConfiguredGun(ship, "WeaponSystem7", "MK45_Mod4", new List<SensorSystem>(), 20, 20, 60f, mag);
                var wsOto127 = MakeConfiguredGun(ship, "WeaponSystem7", "OTO127", new List<SensorSystem>(), 66, 40, 0f, mag);

                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(mk75), "H09 MK75 native");
                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(mk42), "H09 MK42 native");
                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(ak130), "H09 AK-130 native");
                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(ak725), "H09 AK-725 native");
                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(mk33), "H09 MK33 native");
                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(wsMk45Reload0), "W04 modified MK45 ReloadTime=0 excluded");
                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(wsMk45Mod4), "W04 MK45_Mod4 excluded");
                Check(!GunFeedCoordinator.QualifiesForContinuousHoist(wsOto127), "W04 OTO127 excluded");
            }

            // W03: Air-only radar rejected for surface naval observation
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                var radar = MakeTestRadar(ship, "SensorSystem2", channels: 2);
                var innerRadar = Blank<SearchRadar>();
                var rp = Blank<RadarParameters>();
                rp._role = RadarParameters.Role.Air;
                innerRadar._rp = rp;
                radar._radar = innerRadar;
                radar._fcTracksRounds = true;
                var surfaceTarget = Blank<Vessel>();
                var gun = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem> { radar }, 20, 20, 60f);
                gun._targetObject = surfaceTarget;
                DirectorCoordinator.ObservationProbeOverride = null;
                Check(DirectorCoordinator.ResolveGunDirector(gun) == null, "W03 air-only radar rejected for surface target");
            }

            // W05: Shared-magazine dual MK45 low stock clamp (magTotal = 8)
            {
                DirectorCoordinator.Clear();
                GunFeedCoordinator.Clear();
                var ship = Blank<Vessel>();
                var mag = MakeTestMagazine(8);
                var ws7 = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem>(), 20, 20, 60f, mag);
                var ws8 = MakeConfiguredGun(ship, "WeaponSystem8", "MK45", new List<SensorSystem>(), 20, 20, 60f, mag);
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 200.0);
                GunFeedCoordinator.TickReplenishment(ws7);
                GunFeedCoordinator.TickReplenishment(ws8);
                Check(ws7._sharedLoadedAmmoCount == 8 && ws8._sharedLoadedAmmoCount == 8,
                    "W05 dual MK45 clamped to shared magazine total 8");
            }

            // G04 / H04b: Mid-flight round-tracking radar loss defers splash once to impact time
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                ship._obp = Blank<ObjectBaseParameters>();
                ship._obp._systems = new List<BaseSystem>();
                ship._obp._weaponSystems = new List<WeaponSystem>();
                var radar = MakeTestRadar(ship, "SensorSystem10", channels: 2);
                radar._fcTracksRounds = true;
                Set(radar, "_fcProfileResolved", true);
                radar._solution = 0f;
                var target = Blank<Vessel>();
                target._velocityInKnots = 0f;
                radar._targetObject = target;
                var gun = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem> { radar }, 20, 20, 60f);
                gun._targetObject = target;
                gun._currentShootingMode = WeaponSystemGun.ShootingMode.Naval;
                gun._projectileToTargetTime = 30.0;
                var pending = new List<Vector2>();
                Set(gun, "_pendingSplashes", pending);

                // Fire at T=100 with round-tracking radar observing -> scheduled at 0.5x TOF (115)
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 100.0);
                DirectorCoordinator.ObservationProbeOverride = (_, _, _) => true;
                pending.Add(new Vector2(115f, 0.2f));
                DirectorCoordinator.RecordGunSplash(gun);

                // Lose radar at T=116 while own visual remains true -> defers once to 130 (no mid-air credit)
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 116.0);
                DirectorCoordinator.ObservationProbeOverride = (_, s, _) => s == null ? true : (bool?)false;
                DirectorCoordinator.ProcessGunSplash(gun);
                Check(pending.Count == 1 && Math.Abs(pending[0].x - 130f) < 0.05f && gun._solution == 0f,
                    $"H04b mid-flight radar loss deferred splash to impact (count={pending.Count}, t={(pending.Count > 0 ? pending[0].x : -1f)}, sol={gun._solution})");

                // At T=131 splash arrives and credits gun._solution via own visual
                AccessTools.Property(typeof(GameTime), "missionElapsedTime").SetValue(null, 131.0);
                DirectorCoordinator.ProcessGunSplash(gun);
                Check(pending.Count == 0 && gun._solution > 0f,
                    $"H04b deferred splash resolved at impact (count={pending.Count}, sol={gun._solution})");
            }

            // W01: Workshop optronic/FLIR (Sagem_Vigy_MM NV=0.90) & unclamped OPTIC_SOSUS (NV=10.25)
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                var sagem = Blank<SensorSystemVisual>();
                sagem._baseObject = ship;
                sagem._nightVisionLevel = 0.90f;
                sagem._fcSolutionGainRate = 1.0f;
                Set(sagem, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
                Set(sagem, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
                var sosus = Blank<SensorSystemVisual>();
                sosus._baseObject = ship;
                sosus._nightVisionLevel = 10.25f;
                sosus._fcSolutionGainRate = 1.0f;
                Set(sosus, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
                Set(sosus, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
                var target = Blank<Vessel>();
                var gunSagem = MakeConfiguredGun(ship, "WeaponSystem1", "MK45", new List<SensorSystem> { sagem }, 20, 20, 60f);
                gunSagem._targetObject = target;
                var gunSosus = MakeConfiguredGun(ship, "WeaponSystem2", "MK45", new List<SensorSystem> { sosus }, 20, 20, 60f);
                gunSosus._targetObject = target;

                DirectorCoordinator.ObservationProbeOverride = (_, _, _) => true;
                Check(DirectorCoordinator.EvaluateGunObservation(gunSagem, target, false).Source == GunObservationSource.OwnVisual,
                    "W01 Sagem_Vigy_MM observes cleanly");
                Check(DirectorCoordinator.EvaluateGunObservation(gunSosus, target, false).Source == GunObservationSource.OwnVisual,
                    "W01 OPTIC_SOSUS observes cleanly with clamped light");
                Near(GunObservationModel.ClampLightFactor(sosus._nightVisionLevel), 1.0, "W01 OPTIC_SOSUS NV clamped to 1.0");
            }

            // W02: Workshop Search / DirectedSearch radars with FCTracksRounds=True gated on detectability
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                var spq9b = MakeTestRadar(ship, "SensorSystem10", channels: 128);
                spq9b._type = SensorSystemRadar.RadarType.Search;
                spq9b._fcTracksRounds = true;
                Set(spq9b, "_fcProfileResolved", true);
                var spy1d = MakeTestRadar(ship, "SensorSystem2", channels: 800);
                spy1d._type = SensorSystemRadar.RadarType.DirectedSearch;
                spy1d._fcTracksRounds = true;
                Set(spy1d, "_fcProfileResolved", true);
                var target = Blank<Vessel>();
                var gun = MakeConfiguredGun(ship, "WeaponSystem7", "MK45", new List<SensorSystem> { spq9b, spy1d }, 20, 20, 60f);
                gun._targetObject = target;

                DirectorCoordinator.ObservationProbeOverride = (_, s, _) => s != null ? true : (bool?)false;
                Check(DirectorCoordinator.GetGunRoundTrackingSensor(gun) != null, "W02 Search/DirectedSearch round tracker active when observable");
                DirectorCoordinator.ObservationProbeOverride = (_, s, _) => s != null ? false : (bool?)false;
                Check(DirectorCoordinator.GetGunRoundTrackingSensor(gun) == null, "W02 Search/DirectedSearch round tracker gated when masked/jammed");
            }

            // H10: AWC overlapping gun fire-control takeover yields only conflicting hooks and preserves unrelated AWC hooks
            {
                var awc = new HarmonyLib.Harmony(GunsPlugin.AwcHarmonyOwner);
                var onUpdate = HarmonyLib.AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.OnUpdate), Type.EmptyTypes);
                var needsSpot = HarmonyLib.AccessTools.Method(typeof(WeaponSystemGun), "NeedsSpottingFire", Type.EmptyTypes);
                var endEngage = HarmonyLib.AccessTools.Method(typeof(WeaponSystem), "EndEngageTask", new[] { typeof(bool) });
                var noop = new HarmonyLib.HarmonyMethod(typeof(Program), nameof(FakeAwcNoop));
                var endTaskPrefix = new HarmonyLib.HarmonyMethod(typeof(Program), nameof(EndTaskPrefix));
                var endEngagePrefix = new HarmonyLib.HarmonyMethod(typeof(Program), nameof(EndEngagePrefix));
                try
                {
                    awc.Patch(onUpdate, prefix: noop);
                    awc.Patch(needsSpot, prefix: noop);
                    awc.Patch(endEngage, prefix: endTaskPrefix);
                    awc.Patch(endEngage, prefix: endEngagePrefix);

                    int reclaimed = GunsPlugin.ReclaimOverlappingGunControl(null);
                    Check(reclaimed == 3, $"H10 reclaimed 3 overlapping AWC hooks (got {reclaimed})");

                    var onUpdateOwners = HarmonyLib.Harmony.GetPatchInfo(onUpdate)?.Owners;
                    Check(onUpdateOwners == null || !onUpdateOwners.Contains(GunsPlugin.AwcHarmonyOwner),
                        "H10 AWC hook removed from WeaponSystemGun.OnUpdate");

                    var spotOwners = HarmonyLib.Harmony.GetPatchInfo(needsSpot)?.Owners;
                    Check(spotOwners == null || !spotOwners.Contains(GunsPlugin.AwcHarmonyOwner),
                        "H10 AWC hook removed from WeaponSystemGun.NeedsSpottingFire");

                    var endPrefixes = HarmonyLib.Harmony.GetPatchInfo(endEngage)?.Prefixes;
                    bool hasEndTask = false;
                    bool hasEndEngage = false;
                    if (endPrefixes != null)
                    {
                        foreach (var p in endPrefixes)
                        {
                            if (p.owner != GunsPlugin.AwcHarmonyOwner) continue;
                            if (p.PatchMethod.Name == nameof(EndTaskPrefix)) hasEndTask = true;
                            if (p.PatchMethod.Name == nameof(EndEngagePrefix)) hasEndEngage = true;
                        }
                    }
                    Check(!hasEndTask, "H10 AWC EndTaskPrefix removed from EndEngageTask");
                    Check(hasEndEngage, "H10 unrelated AWC EndEngagePrefix preserved on EndEngageTask");
                }
                finally
                {
                    awc.UnpatchSelf();
                }
            }
        }
        finally
        {
            DirectorCoordinator.ObservationProbeOverride = null;
            DirectorCoordinator.ThirdPartySpotterOverride = null;
        }
    }

    private static void FakeAwcNoop() { }
    private static void EndTaskPrefix() { }
    private static void EndEngagePrefix() { }
}
