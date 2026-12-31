#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using AirStrikeStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Ai.Patches;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Threat-based Hi-Lo-Lo-Hi ingress/egress altitude profile for AI AirStrikes and RTB aircraft.
    /// Replaces vanilla Transition.AltitudeForRange()'s blind 210-to-20 nmi step-down with:
    /// - High fuel-optimal cruise outside the known (PlottingTable) enemy SAM envelope.
    /// - Low penetration just outside that SAM edge to break shipboard fire-control horizon
    ///   (does not hide from enemy AEW such as E-2C).
    /// - Weapon-aware release: standoff missiles (e.g., Kh-22) and SEAD stay high near cruise /
    ///   typical firing altitude and turn away without diving.
    /// - Egress stays low until outside the known SAM envelope, then climbs back to cruise RTB.
    /// Strict Fog-of-War: uses PlottingTable.LocalVehicles + static catalog SAM range only.
    /// </summary>
    [HarmonyPatch]
    internal static class AirOpsFlightProfilePatch
    {
        private const float FeetToUnityY = 0.00453571f;
        private const float UnityYToFeet = 1f / FeetToUnityY;
        private const double RtbAltCheckIntervalSec = 5.0;
        private const float MinCruiseAltFt = 5000f;
        private const float MaxCruiseAltFt = 45000f;
        private const float RtbCruiseThresholdMarginFt = 1500f;

        private static readonly AccessTools.FieldRef<Transition, AirStrike> RefTransitionAirStrike =
            CreateFieldRef<Transition, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<MissileAttack, AirStrike> RefMissileAirStrike =
            CreateFieldRef<MissileAttack, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<MissileAttack, bool> RefMissileAttackHasStarted =
            CreateFieldRef<MissileAttack, bool>("_attackHasStarted");
        private static readonly AccessTools.FieldRef<BombingRun, AirStrike> RefBombAirStrike =
            CreateFieldRef<BombingRun, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, FlightDeck> RefRtbFlightDeck =
            CreateFieldRef<SeaPower.ReturnToBase, FlightDeck>("_flightDeck");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, ObjectBase> RefRtbObject =
            CreateFieldRef<SeaPower.ReturnToBase, ObjectBase>("_objectToReturn");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, bool> RefRtbAltSet =
            CreateFieldRef<SeaPower.ReturnToBase, bool>("_returnAltitudeSet");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, float> RefRtbHoldEnterDist =
            CreateFieldRef<SeaPower.ReturnToBase, float>("_holdEnterDistance");

        private static readonly Dictionary<int, double> _lastRtbAltCheckByUnitId = new Dictionary<int, double>(64);
        private static double _lastClockSec = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _lastRtbAltCheckByUnitId.Clear();
            _lastClockSec = -1.0;
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastClockSec)
                Reset();
            _lastClockSec = now;
        }

        // -----------------------------------------------------------------
        // 1. Transition.AltitudeForRange — threat-based Hi-Lo-Lo-Hi profile
        //    (Harmony still runs WeatherStrikePatch's postfix afterward for overcast clamp)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Transition), nameof(Transition.AltitudeForRange))]
        [HarmonyPrefix]
        private static bool TransitionAltitudeForRangePrefix(Transition __instance, float distance, ref float __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefTransitionAirStrike == null)
                return true;

            AirStrike strike = RefTransitionAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return true;
            if (strike._type == AirStrike.Type.Jam)
                return true;

            float distNm = distance * AirOpsReachMath.NmiPerUnity;
            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            GeoPosition unitPos = leader != null ? leader._geoPosition : strike._targetGeoPos;

            float altFt = ComputeStrikeIngressAltFt(strike, unitPos, distNm, out _);
            __result = altFt * FeetToUnityY;
            return false;
        }

        // -----------------------------------------------------------------
        // 2. Transition.onEnter — climb/set altitude immediately on departure
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Transition), nameof(Transition.onEnter))]
        [HarmonyPostfix]
        private static void TransitionOnEnterPostfix(Transition __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefTransitionAirStrike == null)
                return;

            AirStrike strike = RefTransitionAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;
            if (strike._type == AirStrike.Type.Jam)
                return;

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed || leader._playerCommandOverride)
                return;

            float distUnity = (float)leader._geoPosition.GetDistance(strike._targetGeoPos);
            leader.DesiredAltitude.Value = __instance.AltitudeForRange(distUnity);
        }

        // -----------------------------------------------------------------
        // 3. MissileAttack — preserve high standoff altitude or weapon floor
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(MissileAttack), nameof(MissileAttack.onEnter))]
        [HarmonyPostfix]
        private static void MissileAttackOnEnterPostfix(MissileAttack __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefMissileAirStrike == null)
                return;

            AirStrike strike = RefMissileAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed || leader._playerCommandOverride)
                return;

            float distNm = (float)leader._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
            float altFt = ComputeStrikeIngressAltFt(strike, leader._geoPosition, distNm, out _);
            float altUnity = altFt * FeetToUnityY;
            leader.DesiredAltitude.Value = altUnity;

            GeoPosition wpPos = strike._targetGeoPos;
            wpPos._height = altUnity;
            leader.RemoveWaypoints();
            leader.setWaypointTask(wpPos, "WP_Attack WP");
        }

        [HarmonyPatch(typeof(MissileAttack), nameof(MissileAttack.onUpdate))]
        [HarmonyPostfix]
        private static void MissileAttackOnUpdatePostfix(MissileAttack __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefMissileAirStrike == null)
                return;

            if (RefMissileAttackHasStarted != null && RefMissileAttackHasStarted(__instance))
                return;

            AirStrike strike = RefMissileAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed || leader._playerCommandOverride)
                return;

            float distNm = (float)leader._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
            float altFt = ComputeStrikeIngressAltFt(strike, leader._geoPosition, distNm, out AirOpsFlightProfileMode mode);

            // Preserve vanilla's 1000 ft surface-search pop-up if penetrating strike is actively searching.
            if (mode == AirOpsFlightProfileMode.PenetratingHiLoLoHi &&
                leader.GetDistToCurrentActiveWaypoint() <= __instance._attackStartRange)
            {
                return;
            }

            leader.DesiredAltitude.Value = altFt * FeetToUnityY;
        }

        [HarmonyPatch(typeof(MissileAttack), "BeginAttack")]
        [HarmonyPostfix]
        private static void MissileAttackBeginAttackPostfix(MissileAttack __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefMissileAirStrike == null)
                return;

            AirStrike strike = RefMissileAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;
            if (strike._attackAircraft == null)
                return;

            InspectStrikeWeaponEnvelope(
                strike, out float maxRangeNm, out float minLaunchAltFt, out float maxLaunchAltFt, out float typicalFiringAltFt);

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                if (!(strike._attackAircraft[i] is Aircraft ac) || ac.IsDestroyed || ac._playerCommandOverride)
                    continue;

                EvaluateKnownSamClearanceNm(
                    strike._ownTaskforce, ac._geoPosition, strike._targetGeoPos,
                    out bool hasKnownSam, out float minClearanceNm, out float targetAreaSamNm);

                float cruiseAltFt = ResolveCruiseAltitudeFt(ac);
                float distNm = (float)ac._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
                var input = new AirOpsIngressProfileInput(
                    ToFlightStrikeKind(strike._type),
                    distNm,
                    maxRangeNm,
                    targetAreaSamNm,
                    hasKnownSam,
                    minClearanceNm,
                    cruiseAltFt,
                    AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
                    minLaunchAltFt,
                    maxLaunchAltFt,
                    typicalFiringAltFt);

                float attackAltFt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in input, out AirOpsFlightProfileMode mode);
                float attackAltUnity = attackAltFt * FeetToUnityY;
                ac.DesiredAltitude.Value = attackAltUnity;

                float retreatAltUnity = (mode == AirOpsFlightProfileMode.StandoffHigh
                    ? cruiseAltFt
                    : AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt) * FeetToUnityY;
                float homeAltUnity = cruiseAltFt * FeetToUnityY;
                UpdateWaypointHeights(ac, retreatAltUnity, homeAltUnity);
            }
        }

        // -----------------------------------------------------------------
        // 4. BombingRun.BeginAttack — raise WP_Homebase height to cruise alt
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(BombingRun), "BeginAttack")]
        [HarmonyPostfix]
        private static void BombingRunBeginAttackPostfix(BombingRun __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefBombAirStrike == null)
                return;

            AirStrike strike = RefBombAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;
            if (strike._attackAircraft == null)
                return;

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                if (!(strike._attackAircraft[i] is Aircraft ac) || ac.IsDestroyed || ac._playerCommandOverride)
                    continue;

                float cruiseAltUnity = ResolveCruiseAltitudeFt(ac) * FeetToUnityY;
                UpdateWaypointHeights(ac, retreatAltUnity: -1f, homeAltUnity: cruiseAltUnity);
            }
        }

        // -----------------------------------------------------------------
        // 5. SeaPower.ReturnToBase.onFixedUpdate — egress low in SAM bubble,
        //    then climb back to cruise altitude & cruise throttle for RTB
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(SeaPower.ReturnToBase), nameof(SeaPower.ReturnToBase.onFixedUpdate))]
        [HarmonyPostfix]
        private static void ReturnToBaseOnFixedUpdatePostfix(SeaPower.ReturnToBase __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null ||
                RefRtbObject == null || RefRtbFlightDeck == null || RefRtbAltSet == null || RefRtbHoldEnterDist == null)
            {
                return;
            }

            if (__instance.IsFinished || __instance.IsCancelled || RefRtbAltSet(__instance))
                return;

            if (!(RefRtbObject(__instance) is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight || ac._playerCommandOverride)
                return;
            if (ac._taskforce == null || ac._taskforce == Globals._playerTaskforce)
                return;
            if (ac.ActiveRefuelTask != null || ac.StateMachine?.CurrentState is AdvancedMissileEvasion)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            int uid = ac.UniqueID;
            if (_lastRtbAltCheckByUnitId.TryGetValue(uid, out double lastCheck) && (now - lastCheck) < RtbAltCheckIntervalSec)
                return;
            _lastRtbAltCheckByUnitId[uid] = now;

            FlightDeck deck = RefRtbFlightDeck(__instance);
            ObjectBase baseObj = deck?._baseObject;
            if (baseObj == null || baseObj.IsDestroyed)
                return;

            Vector3 basePos = baseObj.transform.position;
            basePos.y = ac.transform.position.y;
            float holdDist = RefRtbHoldEnterDist(__instance);
            if ((ac.transform.position - basePos).magnitude < 3.5f * holdDist)
                return;

            EvaluateKnownSamClearanceNm(
                ac._taskforce, ac._geoPosition, ac._geoPosition,
                out bool hasKnownSam, out float minClearanceNm, out _);

            float currentAltFt = ac.getHeightInMeters() * 3.28084f;
            float cruiseAltFt = ResolveCruiseAltitudeFt(ac);
            var input = new AirOpsEgressProfileInput(
                hasKnownSam,
                minClearanceNm,
                currentAltFt,
                cruiseAltFt,
                AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
                AirOpsFlightProfileMath.DefaultEgressClearanceBufferNm);

            float desiredAltFt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in input, out bool shouldClimbToCruise);
            if (!shouldClimbToCruise)
            {
                ac.DesiredAltitude.Value = desiredAltFt * FeetToUnityY;
                return;
            }

            if (ac.DesiredAltitude.Value < (cruiseAltFt - RtbCruiseThresholdMarginFt) * FeetToUnityY)
            {
                float peakAltUnity = ac.PeakEfficiencyAltitude();
                if (peakAltUnity >= 0f)
                    ac.OrderPeakEfficiencyAltitude();
                else
                    ac.DesiredAltitude.Value = cruiseAltFt * FeetToUnityY;
            }

            if (ac._telegraph > 2)
                ac.setTelegraph(3);
        }

        // -----------------------------------------------------------------
        // Shared FoW & weapon helpers (zero-GC)
        // -----------------------------------------------------------------
        private static float ComputeStrikeIngressAltFt(
            AirStrike strike,
            GeoPosition unitPos,
            float distNm,
            out AirOpsFlightProfileMode mode)
        {
            Aircraft leaderAc = strike._attackFormation?.LeaderStation?.UnitObject as Aircraft;
            float cruiseAltFt = leaderAc != null ? ResolveCruiseAltitudeFt(leaderAc) : AirOpsFlightProfileMath.DefaultCruiseAltitudeFt;

            InspectStrikeWeaponEnvelope(
                strike, out float maxRangeNm, out float minLaunchAltFt, out float maxLaunchAltFt, out float typicalFiringAltFt);
            if (maxRangeNm <= 0f && strike._maxRelevantWeaponRangeNM > 0f)
                maxRangeNm = strike._maxRelevantWeaponRangeNM;

            EvaluateKnownSamClearanceNm(
                strike._ownTaskforce, unitPos, strike._targetGeoPos,
                out bool hasKnownSam, out float minClearanceNm, out float targetAreaSamNm);

            var input = new AirOpsIngressProfileInput(
                ToFlightStrikeKind(strike._type),
                distNm,
                maxRangeNm,
                targetAreaSamNm,
                hasKnownSam,
                minClearanceNm,
                cruiseAltFt,
                AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
                minLaunchAltFt,
                maxLaunchAltFt,
                typicalFiringAltFt);

            return AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in input, out mode);
        }

        private static void EvaluateKnownSamClearanceNm(
            Taskforce ownTf,
            GeoPosition unitPos,
            GeoPosition targetPos,
            out bool hasKnownSam,
            out float minClearanceNm,
            out float targetAreaSamNm)
        {
            hasKnownSam = false;
            minClearanceNm = float.MaxValue;
            targetAreaSamNm = 0f;

            PlottingTable table = ownTf?.PlottingTable;
            if (table?.LocalVehicles == null)
                return;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || candidate.IsDestroyed || track == null ||
                    track.IsDormant.Value || !track.IsClassified)
                {
                    continue;
                }
                if (candidate._taskforce == null || candidate._taskforce == ownTf ||
                    ownTf.RelationshipTo(candidate._taskforce) != RelationsState.Hostile)
                {
                    continue;
                }

                float samRangeNm = 0f;
                if (track.Identified.Value)
                {
                    // Static catalog missile launch range only — never peek hidden live ammo.
                    samRangeNm = SeadAndEscortPatch.ReadStaticSamMaxRangeNm(candidate);
                }
                else if (candidate is LandUnit || (candidate is Vessel v && !(v.VP != null && v.VP._isCivilian)))
                {
                    samRangeNm = AirOpsStrikePlanMath.MediumSamFallbackRangeNm;
                }

                if (samRangeNm <= 0f || float.IsNaN(samRangeNm) || float.IsInfinity(samRangeNm))
                    continue;

                // Strict FoW: use plotted track position only, never live hidden candidate._geoPosition.
                GeoPosition knownPos;
                if (track.Position.HasValue)
                    knownPos = track.Position.Value;
                else if (track.KnownUnityPosition.HasValue)
                    knownPos = Utils.worldPositionFromUnityToLongLat(track.KnownUnityPosition.Value, Globals._currentCenterTile);
                else
                    continue;

                hasKnownSam = true;
                float distToUnitNm = (float)unitPos.GetDistance(knownPos) * AirOpsReachMath.NmiPerUnity;
                float clearance = distToUnitNm - samRangeNm;
                if (clearance < minClearanceNm)
                    minClearanceNm = clearance;

                float distToTargetNm = (float)knownPos.GetDistance(targetPos) * AirOpsReachMath.NmiPerUnity;
                if (distToTargetNm <= samRangeNm && samRangeNm > targetAreaSamNm)
                    targetAreaSamNm = samRangeNm;
            }
        }

        private static void InspectStrikeWeaponEnvelope(
            AirStrike strike,
            out float maxRangeNm,
            out float minLaunchAltFt,
            out float maxLaunchAltFt,
            out float typicalFiringAltFt)
        {
            maxRangeNm = 0f;
            minLaunchAltFt = 0f;
            maxLaunchAltFt = 0f;
            typicalFiringAltFt = -1f;

            if (strike?._attackAircraft == null)
                return;

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase ac = strike._attackAircraft[i];
                if (ac == null || ac.IsDestroyed || ac.AmmunitionAmountDictionary == null)
                    continue;

                foreach (KeyValuePair<string, int> kv in ac.AmmunitionAmountDictionary)
                {
                    if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                        continue;

                    Ammunition ammo = ac.getAmmunitionByName(kv.Key);
                    AmmunitionParameters ap = ammo?._ap;
                    if (ap == null || !IsRelevantWeaponForStrikeType(strike._type, ap))
                        continue;

                    float rangeNm = ap._launchRangesInUnity.y * AirOpsReachMath.NmiPerUnity;
                    if (rangeNm > maxRangeNm)
                    {
                        maxRangeNm = rangeNm;
                        minLaunchAltFt = Math.Max(0f, ap._launchAltitudesInUnity.x * UnityYToFeet);
                        maxLaunchAltFt = Math.Max(0f, ap._launchAltitudesInUnity.y * UnityYToFeet);
                        typicalFiringAltFt = ap._typicalFiringAlt;
                    }
                }
            }
        }

        private static bool IsRelevantWeaponForStrikeType(AirStrike.Type type, AmmunitionParameters ap)
        {
            if (ap._subType == Ammunition.Type.Fueltank)
                return false;

            if (type == AirStrike.Type.Bomb)
                return ap._type == Ammunition.Type.Bomb;

            if (type == AirStrike.Type.Missile)
            {
                return ap._type == Ammunition.Type.Missile &&
                       (ap._targetType == Ammunition.Target.ASuW || ap._secondaryTargetType == Ammunition.Target.ASuW);
            }

            if (type == AirStrike.Type.SEAD)
            {
                return ap._type == Ammunition.Type.Missile &&
                       (ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                        ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                        ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming);
            }

            return false;
        }

        private static float ResolveCruiseAltitudeFt(Aircraft ac)
        {
            if (ac == null)
                return AirOpsFlightProfileMath.DefaultCruiseAltitudeFt;

            float peakUnity = ac.PeakEfficiencyAltitude();
            float altFt = peakUnity > 0f ? peakUnity * UnityYToFeet : 0f;
            if (altFt <= 0f && ac.Ap != null)
                altFt = ac.Ap._cruiseAltitudeFeet;
            if (float.IsNaN(altFt) || float.IsInfinity(altFt) || altFt <= 0f)
                altFt = AirOpsFlightProfileMath.DefaultCruiseAltitudeFt;

            return Mathf.Clamp(altFt, MinCruiseAltFt, MaxCruiseAltFt);
        }

        private static AirOpsStrikeKind ToFlightStrikeKind(AirStrike.Type type)
        {
            switch (type)
            {
                case AirStrike.Type.Missile:
                    return AirOpsStrikeKind.Missile;
                case AirStrike.Type.SEAD:
                    return AirOpsStrikeKind.Sead;
                default:
                    return AirOpsStrikeKind.Bomb;
            }
        }

        private static void UpdateWaypointHeights(Aircraft ac, float retreatAltUnity, float homeAltUnity)
        {
            if (ac?._userRoot?.TaskViewModels == null)
                return;

            for (int i = 0; i < ac._userRoot.TaskViewModels.Count; i++)
            {
                var task = ac._userRoot.TaskViewModels[i]?.Task;
                if (!(task is GoToWaypointTask wpTask))
                    continue;

                string name = wpTask.wpName?.value;
                if (retreatAltUnity >= 0f && string.Equals(name, "WP_Retreat", StringComparison.Ordinal))
                {
                    GeoPosition wp = wpTask.WaypointPosition;
                    wp._height = retreatAltUnity;
                    wpTask.WaypointPosition = wp;
                }
                else if (homeAltUnity >= 0f && string.Equals(name, "WP_Homebase", StringComparison.Ordinal))
                {
                    GeoPosition wp = wpTask.WaypointPosition;
                    wp._height = homeAltUnity;
                    wpTask.WaypointPosition = wp;
                }
            }
        }
    }
}
