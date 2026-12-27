using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.Guns
{
    internal struct CiwsTrackSnapshot
    {
        internal CiwsMountSensingClass SensingClass;
        internal CiwsTrackStateKind TrackState;
        internal CiwsTrackSource TrackSource;
        internal float LocalTrackAge;
        internal float CpaMeters;
        internal bool HasLiveOwnTrack;
        internal bool HasLiveSharedCue;
        internal bool CanObserveWalkOn;
    }

    internal sealed class CiwsTrackRuntime
    {
        internal readonly CiwsTrackLedger Ledger = new();
        internal bool Classified;
        internal bool HasEvaluated;
        internal CiwsMountSensingClass SensingClass;

        // 0.25 s throttled caches to prevent per-frame radar/visual/LOS allocation or cost.
        internal ObjectBase? CachedRadarTarget;
        internal SensorSystemRadar? CachedRadarSensor;
        internal double NextRadarEvalTime = -1000.0;
        internal bool CachedRadarDetect;

        internal ObjectBase? CachedVisualTarget;
        internal double NextVisualEvalTime = -1000.0;
        internal bool CachedVisualDetect;

        internal ObjectBase? CachedDomeTarget;
        internal double NextDomeEvalTime = -1000.0;
        internal bool CachedDomeDetect;

        internal long LastTrackEvalTick = -1;
        internal ObjectBase? LastTrackEvalTarget;
        internal bool LastTrackEvalResult;
        internal float LastTrackEvalCpa;

        internal void ClearCaches()
        {
            CachedRadarTarget = null;
            CachedRadarSensor = null;
            NextRadarEvalTime = -1000.0;
            CachedRadarDetect = false;

            CachedVisualTarget = null;
            NextVisualEvalTime = -1000.0;
            CachedVisualDetect = false;

            CachedDomeTarget = null;
            NextDomeEvalTime = -1000.0;
            CachedDomeDetect = false;

            LastTrackEvalTick = -1;
            LastTrackEvalTarget = null;
            LastTrackEvalResult = false;
            LastTrackEvalCpa = 0f;
        }

        internal void Clear()
        {
            Ledger.Clear();
            ClearCaches();
        }

        internal void ClearForLoad()
        {
            HasEvaluated = false;
            Ledger.Clear();
            ClearCaches();
        }
    }

    internal sealed class ShipDomeScanCache
    {
        internal double NextScanTime = -1000.0;
        internal readonly List<ObjectBase> Weapons = new(16);
        internal readonly List<ObjectBase> Aircraft = new(16);
    }

    /// <summary>
    /// Coordinates observable kinematic threat assessment, plot freshness, EW local-plot
    /// enforcement, shared-cue vs. local fire-control tracking, and integral Ku-band dome
    /// autonomy for shipboard CIWS mounts. Zero steady-state allocations.
    /// </summary>
    internal static class CiwsTrackCoordinator
    {
        private const double SensorCacheIntervalS = 0.25;
        private const float DomePreFilterUnity = 120f; // ~8.06 km quick AABB reject
        private const float DomePreFilterSq = DomePreFilterUnity * DomePreFilterUnity;

        private static ConditionalWeakTable<WeaponSystemCIWS, CiwsTrackRuntime> _mounts = new();
        private static ConditionalWeakTable<ObjectBase, ShipDomeScanCache> _domeScans = new();

        // Cached private field accessors and delegates (verified at startup).
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, FireControlMode?> AuthoredFcMode =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, FireControlMode?>("_authoredFcMode");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, float> MaxRangeSq =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, float>("_maxRangeSq");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, double> LastTargetsUpdateTime =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, double>("_lastTargetsUpdateTime");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, float> InitialBearingToTarget =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, float>("_initialBearingToTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, Vector3> CurrentAimOffset =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, Vector3>("_currentAimOffset");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, bool> ClosestTargetDestroyed =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, bool>("_closestTargetDestroyed");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> BurstTarget =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, ObjectBase>("_burstTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> RoundsObservedTarget =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, ObjectBase>("_roundsObservedTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, float> RoundsObservedAtTarget =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, float>("_roundsObservedAtTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> TrackedTarget =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, ObjectBase>("_trackedTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, double> TrackStartTime =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, double>("_trackStartTime");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> EngagementTarget =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, ObjectBase>("_engagementTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, bool> IsAutoEngaging =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, bool>("_isAutoEngaging");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, bool> MoveToRestPosition =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, bool>("_moveToRestPosition");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> LastVoiceoverObject =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, ObjectBase>("_lastVoiceoverObject");

        private static readonly Action<WeaponSystemCIWS> InvokeStopEngage =
            (Action<WeaponSystemCIWS>)AccessTools.Method(typeof(WeaponSystemCIWS), "StopEngage").CreateDelegate(typeof(Action<WeaponSystemCIWS>));
        private static readonly Action<WeaponSystemCIWS, ObjectBase> InvokeStartReactionIfFreed =
            (Action<WeaponSystemCIWS, ObjectBase>)AccessTools.Method(typeof(WeaponSystemCIWS), "StartReactionIfFreed").CreateDelegate(typeof(Action<WeaponSystemCIWS, ObjectBase>));
        private static readonly Action<WeaponSystemCIWS, bool, ObjectBase?> InvokeFlushFireLog =
            (Action<WeaponSystemCIWS, bool, ObjectBase?>)AccessTools.Method(typeof(WeaponSystemCIWS), "FlushFireLog").CreateDelegate(typeof(Action<WeaponSystemCIWS, bool, ObjectBase?>));
        private static readonly Func<WeaponSystemCIWS, ObjectBase, bool> InvokeIsAdvancedExtra =
            (Func<WeaponSystemCIWS, ObjectBase, bool>)AccessTools.Method(typeof(WeaponSystemCIWS), "IsAdvancedCiwsExtraTarget").CreateDelegate(typeof(Func<WeaponSystemCIWS, ObjectBase, bool>));
        private static readonly Func<WeaponSystemCIWS, ObjectBase, Vector3> InvokeArcCheckPosition =
            (Func<WeaponSystemCIWS, ObjectBase, Vector3>)AccessTools.Method(typeof(WeaponSystemCIWS), "ArcCheckPosition").CreateDelegate(typeof(Func<WeaponSystemCIWS, ObjectBase, Vector3>));
        private static readonly Func<WeaponSystemCIWS, Vector3, bool> InvokeIsInVerticalArc =
            (Func<WeaponSystemCIWS, Vector3, bool>)AccessTools.Method(typeof(WeaponSystemCIWS), "IsTargetInVerticalFiringArc").CreateDelegate(typeof(Func<WeaponSystemCIWS, Vector3, bool>));

        internal static void VerifyBindings()
        {
            _ = AuthoredFcMode;
            _ = MaxRangeSq;
            _ = LastTargetsUpdateTime;
            _ = InitialBearingToTarget;
            _ = CurrentAimOffset;
            _ = ClosestTargetDestroyed;
            _ = BurstTarget;
            _ = RoundsObservedTarget;
            _ = RoundsObservedAtTarget;
            _ = TrackedTarget;
            _ = TrackStartTime;
            _ = EngagementTarget;
            _ = IsAutoEngaging;
            _ = MoveToRestPosition;
            _ = LastVoiceoverObject;
            _ = InvokeStopEngage;
            _ = InvokeStartReactionIfFreed;
            _ = InvokeFlushFireLog;
            _ = InvokeIsAdvancedExtra;
            _ = InvokeArcCheckPosition;
            _ = InvokeIsInVerticalArc;
        }

        internal static void Clear()
        {
            _mounts = new();
            _domeScans = new();
        }

        internal static void ClearMount(WeaponSystemCIWS? ciws)
        {
            if (ciws is null)
                return;
            if (_mounts.TryGetValue(ciws, out var rt))
                rt.Clear();
        }

        internal static void ClearMountOnLoad(WeaponSystemCIWS? ciws)
        {
            if (ciws is null)
                return;
            if (_mounts.TryGetValue(ciws, out var rt))
                rt.ClearForLoad();
        }

        internal static bool IsManagedShipCiws(WeaponSystemCIWS? ciws) =>
            ciws is not null && ciws._baseObject is Vessel && !ciws._baseObject.IsAirUnit;

        private static CiwsTrackRuntime GetOrCreate(WeaponSystemCIWS ciws)
        {
            if (!_mounts.TryGetValue(ciws, out var rt))
            {
                rt = new CiwsTrackRuntime();
                _mounts.Add(ciws, rt);
            }
            if (!rt.Classified)
            {
                rt.Classified = true;
                rt.SensingClass = ClassifyMount(ciws);
            }
            return rt;
        }

        internal static CiwsMountSensingClass ClassifyMount(WeaponSystemCIWS ciws)
        {
            if (!(ciws._baseObject is Vessel) || ciws._vwp == null)
                return CiwsMountSensingClass.UnassistedOptical;

            bool hasRoundTrackingRadar = false;
            var sensors = ciws._vwp._associatedSensors;
            if (sensors != null)
            {
                for (int i = 0; i < sensors.Count; i++)
                {
                    var s = sensors[i];
                    if (s == null)
                        continue;
                    if (s is SensorSystemRadar radar)
                    {
                        if (radar._type == SensorSystemRadar.RadarType.Targeting)
                            return CiwsMountSensingClass.ExternalRadarDirected;
                        if (radar._fcTracksRounds)
                            hasRoundTrackingRadar = true;
                    }
                }
            }

            // Do not veto IntegralDomeClosedLoop on non-targeting Search sensors (e.g., Workshop mods
            // that attach eu_Mk15_blk0_radar as a Search sensor to Phalanx MK15).
            if ((AuthoredFcMode(ciws) == FireControlMode.ClosedLoop || hasRoundTrackingRadar) &&
                ciws._vwp._automatic &&
                ciws._missileInterceptChance > 0f)
            {
                return CiwsMountSensingClass.IntegralDomeClosedLoop;
            }

            return CiwsMountSensingClass.UnassistedOptical;
        }

        private static float GetHullHalfLengthM(ObjectBase ship)
        {
            float len = ship._obp != null ? ship._obp._length : 0f;
            return len > 0f ? len * 0.5f : 50f;
        }

        private static bool IsFriendlyUnspoofedWeapon(ObjectBase ship, WeaponBase weapon) =>
            weapon._taskforce == ship._taskforce && !(weapon is Missile missile && missile._wasSpoofed);

        private static bool TryGetOwnLiveVehicle(ObjectBase ship, ObjectBase target, out Vehicle? veh)
        {
            var table = ship.PlottingTable?.LocalVehicles;
            if (table != null && table.TryGetValue(target, out var v) && v != null && v.HasLiveTrack && !v.IsDormant.Value)
            {
                veh = v;
                return true;
            }
            veh = null;
            return false;
        }

        private static bool TryGetSharedLiveVehicle(ObjectBase ship, ObjectBase target, out Vehicle? veh)
        {
            if (ReactionTime.UsesLocalPlotOnly(ship))
            {
                veh = null;
                return false;
            }
            var table = ship._taskforce?.PlottingTable?.LocalVehicles;
            if (table != null && table.TryGetValue(target, out var v) && v != null && v.HasLiveTrack && !v.IsDormant.Value)
            {
                veh = v;
                return true;
            }
            veh = null;
            return false;
        }

        private static bool HasLocalVisual(ObjectBase ship, ObjectBase target, float distUnity, CiwsTrackRuntime rt)
        {
            if (TryGetOwnLiveVehicle(ship, target, out var lv) && lv!.IsObservedByVisual)
                return true;

            double now = GameTime.missionElapsedTime;
            if (ReferenceEquals(rt.CachedVisualTarget, target) && now < rt.NextVisualEvalTime && (rt.NextVisualEvalTime - now) <= SensorCacheIntervalS + 0.5)
                return rt.CachedVisualDetect;

            bool detected = false;
            var sensors = ship._obp?._sensorSystems;
            if (sensors != null)
            {
                for (int i = 0; i < sensors.Count; i++)
                {
                    if (sensors[i] is SensorSystemVisual vis && !vis.Inoperable.Value && vis.IsOn.Value && !vis.IsDestroyed)
                    {
                        if (vis.RangeReaches(target, distUnity))
                        {
                            detected = true;
                            break;
                        }
                    }
                }
            }

            rt.CachedVisualTarget = target;
            rt.NextVisualEvalTime = now + SensorCacheIntervalS;
            rt.CachedVisualDetect = detected;
            return detected;
        }

        private static bool CanRadarDetectTargetCached(WeaponSystemCIWS ciws, SensorSystemRadar radar, ObjectBase target, CiwsTrackRuntime rt)
        {
            if (!radar.IsOn.Value || radar.Inoperable.Value || radar.IsDestroyed || !radar.CanProduceContacts)
                return false;

            double now = GameTime.missionElapsedTime;
            if (ReferenceEquals(rt.CachedRadarTarget, target) &&
                ReferenceEquals(rt.CachedRadarSensor, radar) &&
                now < rt.NextRadarEvalTime &&
                (rt.NextRadarEvalTime - now) <= SensorCacheIntervalS + 0.5)
            {
                return rt.CachedRadarDetect;
            }

            bool detected = ciws.CheckTargetIsDetectableByRadar(radar, target);
            rt.CachedRadarTarget = target;
            rt.CachedRadarSensor = radar;
            rt.NextRadarEvalTime = now + SensorCacheIntervalS;
            rt.CachedRadarDetect = detected;
            return detected;
        }

        private static float GetRainAttenFactor()
        {
            var env = Singleton<SeaPower.Environment>.Instance;
            if (env == null)
                return 1f;
            float precip = env.SeaState > 5 ? 0.85f : 1f;
            return precip;
        }

        private static bool CanIntegralDomeDetect(WeaponSystemCIWS ciws, ObjectBase target, CiwsTrackRuntime rt)
        {
            if (rt.SensingClass != CiwsMountSensingClass.IntegralDomeClosedLoop)
                return false;
            if (ciws._isOffline || ciws.Inoperable.Value || ciws.IsDestroyed || ciws._baseObject.isSubmerged())
                return false;
            if (ciws._mountObject == null)
                return false;

            Vector3 mountPos = ciws._mountObject.transform.position;
            Vector3 tgtPos = target.transform.position;
            float distUnity = (tgtPos - mountPos).magnitude;
            float distM = distUnity * ObservableThreatMath.MetersPerUnity;
            float maxRangeSq = MaxRangeSq(ciws);
            float baseMaxRangeM = maxRangeSq > 0f
                ? Mathf.Sqrt(maxRangeSq) * ObservableThreatMath.MetersPerUnity
                : 1850f;
            float rcs = target._sensorData != null ? target._sensorData._maxRCS : ObservableThreatMath.IntegralDomeRefRcsM2;
            float domeRangeM = ObservableThreatMath.ComputeIntegralDomeRangeM(baseMaxRangeM, rcs, GetRainAttenFactor(), 1f);
            if (distM > domeRangeM)
                return false;

            Vector3 arcPos = InvokeArcCheckPosition(ciws, target);
            if (!ciws.targetIsInFiringArc(arcPos) || !InvokeIsInVerticalArc(ciws, arcPos))
                return false;

            double now = GameTime.missionElapsedTime;
            if (ReferenceEquals(rt.CachedDomeTarget, target)
                && now < rt.NextDomeEvalTime
                && (rt.NextDomeEvalTime - now) <= SensorCacheIntervalS + 0.5)
                return rt.CachedDomeDetect;

            bool losOk = true;
            var cache = Singleton<UnitSensorCache>.Instance;
            if (cache != null)
            {
                var los = cache.UnitsHaveRadarlLOS(ciws._baseObject, target, mountPos.y, distUnity);
                losOk = los._isValid && los._los && distUnity <= los._horizon;
            }

            rt.CachedDomeTarget = target;
            rt.NextDomeEvalTime = now + SensorCacheIntervalS;
            rt.CachedDomeDetect = losOk;
            return losOk;
        }

        private static ShipDomeScanCache RefreshDomeScanCache(ObjectBase ship, double now)
        {
            if (!_domeScans.TryGetValue(ship, out var cache))
            {
                cache = new ShipDomeScanCache();
                _domeScans.Add(ship, cache);
            }
            if (now < cache.NextScanTime && (cache.NextScanTime - now) <= SensorCacheIntervalS + 0.5)
                return cache;

            cache.NextScanTime = now + SensorCacheIntervalS;
            cache.Weapons.Clear();
            cache.Aircraft.Clear();

            var mgr = Singleton<ObjectsManager>.Instance;
            if (mgr == null)
                return cache;

            Vector3 shipPos = ship.transform.position;

            var weapons = mgr._listOfAllWeapons;
            if (weapons != null)
            {
                for (int i = 0; i < weapons.Count; i++)
                {
                    var w = weapons[i];
                    if (w == null || w.IsDestroyed || w._externalDestructionNotified)
                        continue;
                    if (!(w is Missile) && !(w is Bomb))
                        continue;
                    if (w is Bomb && (w._seeker == null || w._seeker._guidanceType == AmmunitionParameters.GuidanceType.None))
                        continue;
                    if (IsFriendlyUnspoofedWeapon(ship, w))
                        continue;
                    if ((w.transform.position - shipPos).sqrMagnitude > DomePreFilterSq)
                        continue;
                    cache.Weapons.Add(w);
                }
            }

            var aircraft = mgr._listOfAllAircraftObjects;
            if (aircraft != null)
            {
                for (int i = 0; i < aircraft.Count; i++)
                {
                    var a = aircraft[i];
                    if (a == null || a.IsDestroyed || a._externalDestructionNotified || a._isUndetectable)
                        continue;
                    if (a._taskforce == ship._taskforce)
                        continue;
                    if ((a.transform.position - shipPos).sqrMagnitude > DomePreFilterSq)
                        continue;
                    cache.Aircraft.Add(a);
                }
            }

            return cache;
        }

        private static bool EvaluateObservableMissile(
            WeaponSystemCIWS ciws,
            ObjectBase ship,
            ObjectBase target,
            bool isCurrentlyHeld,
            out float cpaMeters)
        {
            Vector3 sPos = ship.transform.position;
            Vector3 sVel = ship._velocityVecInUnity;
            Vector3 tPos = target.transform.position;
            Vector3 tVel = target._velocityVecInUnity;
            Vector3 tFwd = target.transform.forward;
            return ObservableThreatMath.EvaluateMissileThreat(
                sPos.x, sPos.y, sPos.z,
                sVel.x, sVel.y, sVel.z,
                tPos.x, tPos.y, tPos.z,
                tVel.x, tVel.y, tVel.z,
                tFwd.x, tFwd.z,
                GetHullHalfLengthM(ship),
                isCurrentlyHeld,
                out cpaMeters,
                out _);
        }

        private static bool CanEngageAmmoDamage(WeaponSystemCIWS ciws, ObjectBase target)
        {
            if (ciws._ammoForEngage == null)
                return true;
            var ap = ciws._ammoForEngage._ap;
            var dur = CiwsBallistics.GetDurability(target);
            return CiwsBallistics.EffectiveDamage(ap, in dur) > 0f;
        }

        private static bool IsAuthorizedLivePlotCandidate(ObjectBase ship, ObjectBase target, Vehicle? veh)
        {
            if (target == null || target.IsDestroyed || target._externalDestructionNotified)
                return false;
            return veh != null && veh.HasLiveTrack && !veh.IsDormant.Value;
        }

        private static bool HasAnyAuthorizedLiveTrack(ObjectBase ship, ObjectBase target) =>
            TryGetOwnLiveVehicle(ship, target, out _) || TryGetSharedLiveVehicle(ship, target, out _);

        internal static bool EvaluateMountTrack(WeaponSystemCIWS ciws, ObjectBase? target, float cpaMeters)
        {
            if (!IsManagedShipCiws(ciws))
                return true;

            var rt = GetOrCreate(ciws);
            var ship = ciws._baseObject;
            double now = GameTime.missionElapsedTime;

            if (target == null || target.IsDestroyed || target._externalDestructionNotified || ciws._mountObject == null)
            {
                object? prevTarget = rt.Ledger.CurrentTarget;
                rt.HasEvaluated = true;
                var cleared = rt.Ledger.Update(null, CiwsTrackStateKind.None, CiwsTrackSource.None, -1, null, now, 0f, false, false, false);
                if (cleared.ResetWalkOn && prevTarget != null && ReferenceEquals(RoundsObservedTarget(ciws), prevTarget))
                    RoundsObservedAtTarget(ciws) = 0f;
                return false;
            }

            bool hasOwn = TryGetOwnLiveVehicle(ship, target, out var ownVeh);
            bool hasShared = !hasOwn && TryGetSharedLiveVehicle(ship, target, out _);
            float distUnity = (target.transform.position - ciws._mountObject.transform.position).magnitude;
            FireControlClass fc = DirectorCoordinator.PeekCiwsFireControl(AuthoredFcMode(ciws), ciws, target);

            CiwsTrackStateKind state = CiwsTrackStateKind.None;
            CiwsTrackSource source = CiwsTrackSource.None;
            SensorSystemRadar? activeDirector = null;
            bool canObserveWalkOn = false;

            switch (rt.SensingClass)
            {
                case CiwsMountSensingClass.IntegralDomeClosedLoop:
                    if (CanIntegralDomeDetect(ciws, target, rt))
                    {
                        state = CiwsTrackStateKind.LocalTrack;
                        source = CiwsTrackSource.IntegralDome;
                        canObserveWalkOn = true;
                    }
                    else if (hasOwn)
                    {
                        state = CiwsTrackStateKind.LocalTrack;
                        source = ownVeh!.IsObservedByVisual ? CiwsTrackSource.OwnVisual : CiwsTrackSource.OwnShipRadar;
                        canObserveWalkOn = fc.TracksRounds || ownVeh.IsObservedByVisual;
                    }
                    else if (hasShared)
                    {
                        state = CiwsTrackStateKind.Cued;
                        source = CiwsTrackSource.SharedCue;
                        canObserveWalkOn = false;
                    }
                    break;

                case CiwsMountSensingClass.ExternalRadarDirected:
                    if (fc._mode == FireControlMode.Director || fc._mode == FireControlMode.ClosedLoop)
                    {
                        activeDirector = DirectorCoordinator.GetActiveCiwsDirector(ciws, target);
                        if (activeDirector != null && CanRadarDetectTargetCached(ciws, activeDirector, target, rt))
                        {
                            state = CiwsTrackStateKind.LocalTrack;
                            source = CiwsTrackSource.DirectorRadar;
                            canObserveWalkOn = fc.TracksRounds;
                        }
                        else if (hasOwn || hasShared)
                        {
                            if (activeDirector == null && HasLocalVisual(ship, target, distUnity, rt))
                            {
                                state = CiwsTrackStateKind.LocalTrack;
                                source = CiwsTrackSource.OwnVisual;
                                canObserveWalkOn = true;
                            }
                            else
                            {
                                state = CiwsTrackStateKind.Cued;
                                source = CiwsTrackSource.SharedCue;
                                canObserveWalkOn = false;
                            }
                        }
                    }
                    else
                    {
                        if (HasLocalVisual(ship, target, distUnity, rt))
                        {
                            state = CiwsTrackStateKind.LocalTrack;
                            source = CiwsTrackSource.OwnVisual;
                            canObserveWalkOn = true;
                        }
                        else if (hasOwn || hasShared)
                        {
                            state = CiwsTrackStateKind.Cued;
                            source = CiwsTrackSource.SharedCue;
                            canObserveWalkOn = false;
                        }
                    }
                    break;

                default: // UnassistedOptical
                    if (HasLocalVisual(ship, target, distUnity, rt))
                    {
                        state = CiwsTrackStateKind.LocalTrack;
                        source = CiwsTrackSource.OwnVisual;
                        canObserveWalkOn = true;
                    }
                    else if (hasOwn || hasShared)
                    {
                        state = CiwsTrackStateKind.Cued;
                        source = CiwsTrackSource.SharedCue;
                        canObserveWalkOn = false;
                    }
                    break;
            }

            rt.HasEvaluated = true;
            var transition = rt.Ledger.Update(
                target, state, source, (int)fc._mode, activeDirector, now, cpaMeters, canObserveWalkOn, hasOwn, hasShared);

            if (transition.ResetWalkOn && ReferenceEquals(RoundsObservedTarget(ciws), target))
                RoundsObservedAtTarget(ciws) = 0f;

            return state != CiwsTrackStateKind.None;
        }

        internal static bool IsLocalTrackPriority(WeaponSystemCIWS? ciws, ObjectBase? target)
        {
            if (ciws is null || target is null || !IsManagedShipCiws(ciws))
                return true;
            if (_mounts.TryGetValue(ciws, out var rt) && ReferenceEquals(rt.Ledger.CurrentTarget, target))
                return rt.Ledger.State == CiwsTrackStateKind.LocalTrack || rt.Ledger.HasLiveOwnTrack;
            return TryGetOwnLiveVehicle(ciws._baseObject, target, out _);
        }

        internal static bool CanFireOnTarget(WeaponSystemCIWS? ciws)
        {
            if (ciws is null || !IsManagedShipCiws(ciws))
                return true;
            // Explicit manual player/AI orders bypass cue gating.
            if (ciws._executingEngageTask && !ciws._autoEngageTask)
                return true;
            var target = ciws._currentClosestTarget;
            if (target is null)
                return false;
            if (!_mounts.TryGetValue(ciws, out var rt) || !rt.HasEvaluated)
                return true;
            return rt.Ledger.State == CiwsTrackStateKind.LocalTrack && ReferenceEquals(rt.Ledger.CurrentTarget, target);
        }

        internal static float ResolveLocalTrackAge(float nativeAge, WeaponSystemCIWS? ciws, ObjectBase? target)
        {
            if (ciws is null || target is null || !IsManagedShipCiws(ciws))
                return nativeAge;
            if (CiwsMountState.Detached(ciws) != null)
                return nativeAge;
            if (!_mounts.TryGetValue(ciws, out var rt) || !rt.HasEvaluated)
                return nativeAge;
            return rt.Ledger.GetEffectiveTrackAge(target, GameTime.missionElapsedTime, nativeAge);
        }

        internal static bool TryGetLocalTrackStartTime(WeaponSystemCIWS? ciws, ObjectBase? target, out double startTime)
        {
            startTime = 0.0;
            if (ciws is null || target is null || !IsManagedShipCiws(ciws))
                return false;
            if (!_mounts.TryGetValue(ciws, out var rt) || !rt.HasEvaluated)
                return false;
            if (rt.Ledger.State != CiwsTrackStateKind.LocalTrack ||
                !ReferenceEquals(rt.Ledger.CurrentTarget, target) ||
                double.IsNaN(rt.Ledger.LocalTrackStartTime))
                return false;
            startTime = rt.Ledger.LocalTrackStartTime;
            return true;
        }

        internal static float ObserveIncrement(float increment, WeaponSystemCIWS? ciws, ObjectBase? target)
        {
            if (ciws is null || target is null || !IsManagedShipCiws(ciws))
                return increment;
            if (!_mounts.TryGetValue(ciws, out var rt))
                return increment;
            // Gate walk-on observation only in Manual mode; ClosedLoop/Director remain native.
            if ((FireControlMode)rt.Ledger.ActiveFcMode == FireControlMode.Manual && !rt.Ledger.CanObserveWalkOn)
                return 0f;
            return increment;
        }

        internal static void RunAcquireTarget(WeaponSystemCIWS ciws)
        {
            if (ciws._isReloading)
            {
                ciws._currentClosestTarget = null;
                ClearMount(ciws);
                return;
            }

            var ship = ciws._baseObject;
            var mountPos = ciws._mountObject.transform.position;
            ObjectBase? chosen = ciws._currentClosestTarget;
            float bestDistSq = float.MaxValue;
            float chosenCpa = 0f;
            bool ranFreshScan = false;
            bool heldOverride = false;
            double now = GameTime.missionElapsedTime;

            if (now - LastTargetsUpdateTime(ciws) > 0.009999999776482582)
            {
                ranFreshScan = true;
                LastTargetsUpdateTime(ciws) = now;
                chosen = null;

                float maxRangeSq = MaxRangeSq(ciws);
                float searchRangeSq = maxRangeSq * 4f;
                bool localPlotOnly = ReactionTime.UsesLocalPlotOnly(ship);
                var authPlot = localPlotOnly
                    ? ship.PlottingTable?.LocalVehicles
                    : ship._taskforce?.PlottingTable?.LocalVehicles;

                var rt = GetOrCreate(ciws);
                bool runDefensePasses = Globals._testIsUnitDefenseActive && ciws._missileInterceptChance > 0f;
                bool runPass3 = !ship.isSubmerged() && (ship.IsPlayerObject || Globals._allowEnemyUnitsAttackPlayer);

                // Pass 1a + Pass 2 over authPlot in a single loop (strictly priority-safe).
                if (authPlot != null && runDefensePasses)
                {
                    bool allowAdvanced = ciws._advancedCiws;
                    foreach (var kvp in authPlot)
                    {
                        ObjectBase cand = kvp.Key;
                        Vehicle veh = kvp.Value;
                        if (!IsAuthorizedLivePlotCandidate(ship, cand, veh))
                            continue;

                        float distSq = (cand.transform.position - mountPos).sqrMagnitude;
                        if (distSq > searchRangeSq || distSq >= bestDistSq)
                            continue;

                        // Pass 1a: inbound missiles & guided bombs
                        if (cand.isWeapon() && (cand is Missile || cand is Bomb))
                        {
                            var wb = (WeaponBase)cand;
                            if ((cand is not Bomb || (wb._seeker != null && wb._seeker._guidanceType != AmmunitionParameters.GuidanceType.None))
                                && !IsFriendlyUnspoofedWeapon(ship, wb)
                                && CanEngageAmmoDamage(ciws, wb))
                            {
                                bool held = ReferenceEquals(cand, ciws._currentClosestTarget);
                                if (EvaluateObservableMissile(ciws, ship, wb, held, out float cpa)
                                    && ciws.targetIsInFiringArc(wb.transform.position))
                                {
                                    chosen = wb;
                                    bestDistSq = distSq;
                                    chosenCpa = cpa;
                                    continue;
                                }
                            }
                        }

                        // Pass 2: _advancedCiws extra targets (bombs/unguided rockets)
                        if (allowAdvanced
                            && InvokeIsAdvancedExtra(ciws, cand)
                            && cand._taskforce != ship._taskforce
                            && CanEngageAmmoDamage(ciws, cand)
                            && ciws.targetIsInFiringArc(cand.transform.position))
                        {
                            chosen = cand;
                            bestDistSq = distSq;
                            chosenCpa = 0f;
                        }
                    }
                }

                // Pass 1b: Integral Ku-band dome autonomous scan (strictly MK15/MK15_Blk1, never shared to plot).
                if (runDefensePasses && rt.SensingClass == CiwsMountSensingClass.IntegralDomeClosedLoop)
                {
                    var cache = RefreshDomeScanCache(ship, now);
                    for (int i = 0; i < cache.Weapons.Count; i++)
                    {
                        var cand = cache.Weapons[i];
                        if (cand == null || cand.IsDestroyed || cand._externalDestructionNotified)
                            continue;
                        float distSq = (cand.transform.position - mountPos).sqrMagnitude;
                        if (distSq > searchRangeSq || distSq >= bestDistSq)
                            continue;
                        if (!CanEngageAmmoDamage(ciws, cand))
                            continue;
                        bool held = ReferenceEquals(cand, ciws._currentClosestTarget);
                        if (!EvaluateObservableMissile(ciws, ship, cand, held, out float cpa))
                            continue;
                        if (CanIntegralDomeDetect(ciws, cand, rt))
                        {
                            chosen = cand;
                            bestDistSq = distSq;
                            chosenCpa = cpa;
                        }
                    }
                }

                // Pass 3: Weapons-free / AutoEngageRules aircraft & surface targets (fallback only after Pass 1a/2/1b).
                if (runPass3 && chosen == null && authPlot != null)
                {
                    string? ammoFileName = ciws._ammoForEngage?._ap?._ammunitionFileName;
                    foreach (var kvp in authPlot)
                    {
                        ObjectBase cand = kvp.Key;
                        Vehicle veh = kvp.Value;
                        if (!IsAuthorizedLivePlotCandidate(ship, cand, veh))
                            continue;
                        if (cand._taskforce == ship._taskforce || cand == ship || cand._isUndetectable)
                            continue;

                        float distSq = (cand.transform.position - mountPos).sqrMagnitude;
                        float limitSq = cand.IsAirUnit ? searchRangeSq : maxRangeSq;
                        if (distSq > limitSq || distSq >= bestDistSq)
                            continue;
                        if (veh.CurrentRelationship() != RelationsState.Hostile)
                            continue;
                        if (!ship._threats.Contains(cand) && !AutoEngageRules.CiwsAllowedAgainst(ship, cand, ammoFileName))
                            continue;
                        if (!cand.IsAirUnit && ciws.CrewVisionBlocked(ciws._ammoForEngage?._ap, cand))
                            continue;
                        if (cand.IsAirUnit && (ciws._aircraftInterceptChance <= 0f || !CanEngageAmmoDamage(ciws, cand)))
                            continue;

                        Vector3 arcPos = cand.IsAirUnit ? InvokeArcCheckPosition(ciws, cand) : cand.transform.position;
                        if (ciws.targetIsInFiringArc(arcPos))
                        {
                            chosen = cand;
                            bestDistSq = distSq;
                            chosenCpa = 0f;
                        }
                    }
                }

                // Integral Ku-band dome aircraft detection during ship EMCON.
                if (runPass3 && chosen == null && rt.SensingClass == CiwsMountSensingClass.IntegralDomeClosedLoop && ciws._aircraftInterceptChance > 0f)
                {
                    var cache = RefreshDomeScanCache(ship, now);
                    for (int i = 0; i < cache.Aircraft.Count; i++)
                    {
                        var cand = cache.Aircraft[i];
                        if (cand == null || cand.IsDestroyed || cand._externalDestructionNotified)
                            continue;
                        float distSq = (cand.transform.position - mountPos).sqrMagnitude;
                        if (distSq > searchRangeSq || distSq >= bestDistSq)
                            continue;
                        if (!AutoEngageRules.CiwsAllowedAgainst(ship, cand, ciws._ammoForEngage?._ap?._ammunitionFileName))
                            continue;
                        if (!CanEngageAmmoDamage(ciws, cand))
                            continue;
                        if (CanIntegralDomeDetect(ciws, cand, rt))
                        {
                            chosen = cand;
                            bestDistSq = distSq;
                            chosenCpa = 0f;
                        }
                    }
                }
            }

            if (chosen != null && chosen != ciws._currentClosestTarget && HoldsCurrentEngagement(ciws, chosen))
            {
                chosen = ciws._currentClosestTarget;
                bestDistSq = (mountPos - chosen!.transform.position).sqrMagnitude;
                heldOverride = true;
            }

            if (chosen != null)
            {
                if (bestDistSq <= MaxRangeSq(ciws) && GameTime.TimeCompression > Globals._gunsTCLimit)
                    GameTime.SetTimeCompression(Globals._gunsTCLimit);

                if (chosen != ciws._currentClosestTarget)
                {
                    InvokeStartReactionIfFreed(ciws, chosen);
                    ciws._currentClosestTarget = chosen;
                    InitialBearingToTarget(ciws) = -Utils.calculateYawToTarget(
                        ship.getTransform().forward, ship.transform.position, chosen.transform.position);
                    ClosestTargetDestroyed(ciws) = false;
                    ciws._changeAimTime = 0.0;
                    ciws._targetAimOffset = Vector3.zero;
                    CurrentAimOffset(ciws) = Vector3.zero;
                    if (ciws._isFiring)
                    {
                        InvokeFlushFireLog(ciws, true, BurstTarget(ciws));
                        BurstTarget(ciws) = chosen;
                    }
                    // Keep OODA _trackStartTime untouched on Cued -> LocalTrack promotion (no double delay).
                    TrackStartTime(ciws) = now;
                    TrackedTarget(ciws) = chosen;
                    ciws._aimPosition = chosen.transform.position;
                }

                if (!IsAutoEngaging(ciws))
                    IsAutoEngaging(ciws) = true;

                bool evalOk = EvaluateMountTrack(ciws, chosen, chosenCpa);
                if (ranFreshScan && !heldOverride)
                {
                    var evalRt = GetOrCreate(ciws);
                    evalRt.LastTrackEvalTick = GameTime.simulationTick;
                    evalRt.LastTrackEvalTarget = chosen;
                    evalRt.LastTrackEvalResult = evalOk;
                    evalRt.LastTrackEvalCpa = chosenCpa;
                }
            }
            else if (IsAutoEngaging(ciws))
            {
                InvokeStopEngage(ciws);
                ClearMount(ciws);
            }
            else
            {
                ClearMount(ciws);
            }
        }

        internal static bool HoldsCurrentEngagement(WeaponSystemCIWS ciws, ObjectBase? candidate)
        {
            ObjectBase? current = ciws._currentClosestTarget;
            if (current == null || !ReferenceEquals(EngagementTarget(ciws), current))
                return false;
            if (current.IsDestroyed || current._externalDestructionNotified || current.isSubmerged())
                return false;

            var ship = ciws._baseObject;
            var rt = GetOrCreate(ciws);
            bool domeEligible = rt.SensingClass == CiwsMountSensingClass.IntegralDomeClosedLoop &&
                CanIntegralDomeDetect(ciws, current, rt);

            if (!domeEligible && !HasAnyAuthorizedLiveTrack(ship, current))
                return false;

            if (current is WeaponBase && !InvokeIsAdvancedExtra(ciws, current))
            {
                if (!EvaluateObservableMissile(ciws, ship, current, isCurrentlyHeld: true, out _))
                    return false;
            }

            Vector3 arcPos = InvokeArcCheckPosition(ciws, current);
            if (!ciws.targetIsInFiringArc(arcPos) || !InvokeIsInVerticalArc(ciws, arcPos))
                return false;

            float maxRangeSq = MaxRangeSq(ciws);
            if ((current.transform.position - ciws._mountObject.transform.position).sqrMagnitude > maxRangeSq)
                return false;

            return true;
        }

        internal static void RunCheckTarget(WeaponSystemCIWS ciws)
        {
            var current = ciws._currentClosestTarget;
            if (current == null)
                return;

            if (current._externalDestructionNotified || current.IsDestroyed || current.isSubmerged())
            {
                InvokeStopEngage(ciws);
                ClearMount(ciws);
                ClosestTargetDestroyed(ciws) = true;
                return;
            }

            var rt = GetOrCreate(ciws);
            long simTick = GameTime.simulationTick;

            // Preserve explicit manual player/AI orders from CPA cancellation while refreshing track quality.
            if (!IsAutoEngaging(ciws) && !ciws._autoEngageTask)
            {
                if (!rt.HasEvaluated || rt.LastTrackEvalTick != simTick || !ReferenceEquals(rt.LastTrackEvalTarget, current))
                {
                    rt.LastTrackEvalResult = EvaluateMountTrack(ciws, current, 0f);
                    rt.LastTrackEvalTick = simTick;
                    rt.LastTrackEvalTarget = current;
                    rt.LastTrackEvalCpa = 0f;
                }
                return;
            }

            Vector3 arcPos = InvokeArcCheckPosition(ciws, current);
            if (!ciws.targetIsInFiringArc(arcPos) || !InvokeIsInVerticalArc(ciws, arcPos))
            {
                InvokeStopEngage(ciws);
                ClearMount(ciws);
                return;
            }

            float cpa = 0f;
            if (current is WeaponBase && !InvokeIsAdvancedExtra(ciws, current))
            {
                if (IsFriendlyUnspoofedWeapon(ciws._baseObject, (WeaponBase)current) ||
                    !EvaluateObservableMissile(ciws, ciws._baseObject, current, isCurrentlyHeld: true, out cpa))
                {
                    InvokeStopEngage(ciws);
                    ClearMount(ciws);
                    return;
                }
            }

            bool trackOk;
            if (rt.HasEvaluated
                && rt.LastTrackEvalTick == simTick
                && ReferenceEquals(rt.LastTrackEvalTarget, current)
                && Math.Abs(rt.LastTrackEvalCpa - cpa) < 0.05f)
            {
                trackOk = rt.LastTrackEvalResult;
            }
            else
            {
                trackOk = EvaluateMountTrack(ciws, current, cpa);
                rt.LastTrackEvalTick = simTick;
                rt.LastTrackEvalTarget = current;
                rt.LastTrackEvalResult = trackOk;
                rt.LastTrackEvalCpa = cpa;
            }

            if (!trackOk)
            {
                InvokeStopEngage(ciws);
                ClearMount(ciws);
                return;
            }

            // When downgraded to Cued (e.g. Bass_Tilt OFF at night with escort cue remaining),
            // stop shooting immediately without calling StopEngage() so the mount keeps slewing cleanly.
            if (rt.Ledger.State == CiwsTrackStateKind.Cued && ciws._isFiring)
                ciws.StopFire();
        }

        internal static bool ProcessAutoEngageTask(WeaponSystemCIWS ciws)
        {
            if (ciws._targetObject != null && (ciws._targetObject._externalDestructionNotified || ciws._targetObject.IsDestroyed))
                ciws._targetObject = null;

            bool cancel = false;
            var target = ciws._targetObject;
            if (target == null)
            {
                cancel = true;
            }
            else if (target is WeaponBase wb && !InvokeIsAdvancedExtra(ciws, wb))
            {
                if (target.getUnityPosition().y < 0f ||
                    IsFriendlyUnspoofedWeapon(ciws._baseObject, wb) ||
                    !EvaluateObservableMissile(ciws, ciws._baseObject, wb,
                        isCurrentlyHeld: ReferenceEquals(ciws._currentClosestTarget, wb), out _))
                {
                    cancel = true;
                }
                else
                {
                    var rt = GetOrCreate(ciws);
                    bool domeOk = rt.SensingClass == CiwsMountSensingClass.IntegralDomeClosedLoop &&
                        CanIntegralDomeDetect(ciws, wb, rt);
                    if (!domeOk && !HasAnyAuthorizedLiveTrack(ciws._baseObject, wb))
                        cancel = true;
                }
            }
            else if (target.getUnityPosition().y < 0f)
            {
                if (target is Submarine sub)
                {
                    if (sub.isSubmerged())
                        cancel = true;
                }
                else if (target.getUnityPosition().y < -0.1360713f)
                {
                    cancel = true;
                }
            }

            if (!cancel && ciws._ammoForEngage != null)
            {
                string ammoName = ciws._ammoForEngage._ap._ammunitionFileName;
                if (ciws.getLoadedAmmoCount(ammoName) + ciws.getMagazineAmmoCount(ammoName) < 1)
                    cancel = true;
            }

            if (cancel)
            {
                LastVoiceoverObject(ciws) = null!;
                InvokeStopEngage(ciws);
                ClearMount(ciws);
                ciws.EndEngageTask();
                MoveToRestPosition(ciws) = true;
                return false;
            }

            if (!ReferenceEquals(TrackedTarget(ciws), target))
            {
                InvokeStartReactionIfFreed(ciws, target!);
                TrackedTarget(ciws) = target!;
                TrackStartTime(ciws) = GameTime.missionElapsedTime;
            }

            ciws._currentClosestTarget = target;
            MoveToRestPosition(ciws) = false;
            return false;
        }

        internal static bool TryGetTrackSnapshot(WeaponSystemCIWS? ciws, out CiwsTrackSnapshot snap)
        {
            snap = default;
            if (ciws is null)
                return false;
            if (!_mounts.TryGetValue(ciws, out var rt))
            {
                snap.SensingClass = ClassifyMount(ciws);
                return true;
            }
            snap.SensingClass = rt.SensingClass;
            snap.TrackState = rt.Ledger.State;
            snap.TrackSource = rt.Ledger.Source;
            snap.LocalTrackAge = rt.Ledger.GetEffectiveTrackAge(ciws._currentClosestTarget, GameTime.missionElapsedTime, 0f);
            snap.CpaMeters = rt.Ledger.LastCpaMeters;
            snap.HasLiveOwnTrack = rt.Ledger.HasLiveOwnTrack;
            snap.HasLiveSharedCue = rt.Ledger.HasLiveSharedCue;
            snap.CanObserveWalkOn = rt.Ledger.CanObserveWalkOn;
            return true;
        }
    }
}
