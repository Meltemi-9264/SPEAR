#nullable disable
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps
{
    internal struct LoadoutReachProfile
    {
        public bool Valid;
        public float OrganicCombatRadiusNm;
        public float OneWayOrganicReachNm;
        public float CruiseFuelKgPerNm;
        public float MaxStandoffWeaponNm;
        public float MaxStandoffWeaponSpeedKt;
        public float MaxArmRangeNm;
        public float MaxArmSpeedKt;
        public bool CanReceiveRefuel;
        public AerialRefuelingEquipment ReceiverEquipment;
    }

    /// <summary>
    /// Bridges VehicleTypeOnBoard/Loadout metadata to native FuelPlanning.CombatRadiusKm
    /// (via LoadoutSummary), weapon standoff envelopes, and AerialRefuelingEquipment compatibility.
    /// </summary>
    internal static class AirOpsFuelAndReachHelper
    {
        private static readonly Dictionary<string, AmmunitionParameters> _ammoParamCache =
            new Dictionary<string, AmmunitionParameters>(64, System.StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<(string FileName, string Loadout, string Nation), float> _combatRadiusNmCache =
            new Dictionary<(string, string, string), float>(64);

        internal static void ResetCache()
        {
            _ammoParamCache.Clear();
            _combatRadiusNmCache.Clear();
        }

        /// <summary>
        /// Computes cruise fuel required for <paramref name="distanceKm"/> using the aircraft's
        /// planned cruise altitude (not current climb/marshal altitude, which vanilla
        /// Aircraft.RefreshFuelRates() substitutes once airborne) reconciled with
        /// LoadoutSummary.GetCombatRadiusNmi().
        /// </summary>
        internal static float EstimateFuelForDistanceAtPlannedCruiseKg(Aircraft ac, float distanceKm)
        {
            if (ac == null || ac.Ap == null || float.IsNaN(distanceKm) || float.IsInfinity(distanceKm) || distanceKm <= 0f)
                return 0f;

            float peakAltUnity = ac.PeakEfficiencyAltitude();
            float cruiseAltM = peakAltUnity >= 0f
                ? peakAltUnity * SpearUnits.MetersPerUnity
                : ac.Ap._cruiseAltitudeFeet * 0.3048f;
            if (float.IsNaN(cruiseAltM) || float.IsInfinity(cruiseAltM) || cruiseAltM < 0f)
                cruiseAltM = Mathf.Max(0f, ac.Ap._cruiseAltitudeFeet * 0.3048f);

            float ceilUnity = ac.ReachableCeilingAltitude();
            if (ceilUnity > 0f && !float.IsNaN(ceilUnity) && !float.IsInfinity(ceilUnity))
            {
                float ceilM = ceilUnity * SpearUnits.MetersPerUnity;
                if (cruiseAltM > ceilM)
                    cruiseAltM = ceilM;
            }

            AircraftPerfData perf = ac.Ap.Perf;
            float cruiseKgPerKm = FuelPlanning.CruiseKgPerKm(ac.Ap, in perf, cruiseAltM, ac.Ap.Mass, ac.UsesThrottleSpeedSteps);

            float organicRadiusNm = GetCachedCombatRadiusNm(ac);
            float reconciledRate = AirOpsReachMath.ReconcileCruiseFuelKgPerKm(
                cruiseKgPerKm, ac.Ap._maxFuel, ac.ReserveFuelKg, organicRadiusNm);

            if (reconciledRate > 0f && !float.IsNaN(reconciledRate) && !float.IsInfinity(reconciledRate))
                return distanceKm * reconciledRate;

            return ac.FuelForDistanceAtCruise(distanceKm);
        }

        private static float GetCachedCombatRadiusNm(Aircraft ac)
        {
            if (ac?._obp == null)
                return 0f;

            string fileName = ac._obp._objectIniName ?? string.Empty;
            string loadout = ac._obp._loadoutVariant ?? string.Empty;
            string nation = ac._obp._nation ?? string.Empty;
            var key = (fileName, loadout, nation);
            if (_combatRadiusNmCache.TryGetValue(key, out float cached))
                return cached;

            string folder = !string.IsNullOrEmpty(ac._obp._objectIniFolder) ? ac._obp._objectIniFolder : "aircraft";
            IniHandler unitIni = !string.IsNullOrEmpty(fileName)
                ? Utils.GetSOP(folder, fileName)?._ini
                : null;

            float radiusNm = unitIni != null
                ? LoadoutSummary.GetCombatRadiusNmi(unitIni, loadout, nation, verticalLaunch: false, keepTanks: false)
                : 0f;
            if (float.IsNaN(radiusNm) || float.IsInfinity(radiusNm) || radiusNm < 0f)
                radiusNm = 0f;

            _combatRadiusNmCache[key] = radiusNm;
            return radiusNm;
        }

        internal static AmmunitionParameters GetCachedAmmoParams(string ammoKey)
        {
            if (string.IsNullOrEmpty(ammoKey))
                return null;
            if (_ammoParamCache.TryGetValue(ammoKey, out AmmunitionParameters cached))
                return cached;
            AmmunitionParameters loaded = null;
            try
            {
                loaded = new Ammunition(ammoKey, 0, null)?._ap;
            }
            catch
            {
                loaded = null;
            }
            _ammoParamCache[ammoKey] = loaded;
            return loaded;
        }

        internal static bool TryEvaluateLoadoutProfile(
            ObjectBase airbase,
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            out LoadoutReachProfile profile)
        {
            profile = default;
            if (airbase == null || vtob == null || loadout == null)
                return false;

            if (vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob._type == VehicleType.Helicopter)
                return false;

            IniHandler unitIni = loadout.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
            if (unitIni == null)
                return false;

            string nation = airbase._obp?._nation ?? string.Empty;
            bool verticalLaunch = airbase._obp?._flightDeck != null &&
                                  vtob._type == VehicleType.VTOL &&
                                  airbase._obp._flightDeck.LaunchesVertical(vtob, loadout.Name);

            float organicRadiusNm = LoadoutSummary.GetCombatRadiusNmi(unitIni, loadout.Name, nation, verticalLaunch, keepTanks: false);
            if (float.IsNaN(organicRadiusNm) || float.IsInfinity(organicRadiusNm) || organicRadiusNm <= 0f)
                return false;

            float cruiseKgPerNm = 0f;
            float oneWayNm = organicRadiusNm * AirOpsReachMath.MaxSingleLegTankerMultiplier;
            if (LoadoutSummary.TryGetAircraftFuelPlanningData(unitIni, loadout.Name, out LoadoutSummary.AircraftFuelPlanningData fuelData, nation, verticalLaunch))
            {
                if (fuelData.KgPerCruiseKm > 0f)
                {
                    float coef = fuelData.LoadoutCoefficient > 0f ? fuelData.LoadoutCoefficient : 1f;
                    cruiseKgPerNm = fuelData.KgPerCruiseKm * coef * AirOpsReachMath.NmiToKm;
                }
                if (fuelData.MaxRangeKm > 0f)
                {
                    float rangeNm = fuelData.MaxRangeKm * AirOpsReachMath.KmToNmi;
                    float usableOneWay = rangeNm * 0.85f;
                    if (usableOneWay > organicRadiusNm && usableOneWay < oneWayNm)
                        oneWayNm = usableOneWay;
                }
            }

            if (cruiseKgPerNm <= 0f)
            {
                float maxFuel = unitIni.readValue("Performance", "MaxFuel", 0f);
                if (maxFuel > 0f)
                    cruiseKgPerNm = (maxFuel * 0.40f) / organicRadiusNm;
            }

            float maxStandoffNm = 0f;
            float maxStandoffSpeedKt = 0f;
            float maxArmNm = 0f;
            float maxArmSpeedKt = 0f;
            if (loadout.AmmunitionAmounts != null)
            {
                foreach (KeyValuePair<string, int> kv in loadout.AmmunitionAmounts)
                {
                    if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                        continue;

                    AmmunitionParameters ap = GetCachedAmmoParams(kv.Key);
                    if (ap == null || ap._type != Ammunition.Type.Missile)
                        continue;

                    float rangeNm = ap._launchRangesInUnity.y * AirOpsReachMath.NmiPerUnity;
                    if (rangeNm <= 0f)
                        continue;

                    float avgSpeedKt = AirOpsThreatRoutingMath.EstimateWeaponAverageSpeedKt(
                        ap._maxVelocityInKnots, ap._terminalVelocityInKnots, fallbackSpeedKt: 550f);

                    bool isArm = ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
                    if (isArm && rangeNm > maxArmNm)
                    {
                        maxArmNm = rangeNm;
                        maxArmSpeedKt = avgSpeedKt;
                    }

                    bool isAsuwOrLand = ap._targetType == Ammunition.Target.ASuW ||
                                        ap._secondaryTargetType == Ammunition.Target.ASuW ||
                                        (ap._landAttack != null && ap._landAttack.Count > 0 &&
                                         !(ap._landAttack.Count == 1 && ap._landAttack[0] == Ammunition.LandAttack.None));
                    if (isAsuwOrLand && rangeNm > maxStandoffNm)
                    {
                        maxStandoffNm = rangeNm;
                        maxStandoffSpeedKt = avgSpeedKt;
                    }
                }
            }

            if (maxStandoffNm <= 0f && loadout._loadoutCapabilities.Range_ASuW > 0f)
            {
                maxStandoffNm = loadout._loadoutCapabilities.Range_ASuW * AirOpsReachMath.NmiPerUnity;
            }

            AerialRefuelingEquipment receiverEq = AerialRefuelingEquipment.LoadFromIni(unitIni, loadout.Name);
            profile = new LoadoutReachProfile
            {
                Valid = true,
                OrganicCombatRadiusNm = organicRadiusNm,
                OneWayOrganicReachNm = oneWayNm,
                CruiseFuelKgPerNm = cruiseKgPerNm,
                MaxStandoffWeaponNm = maxStandoffNm,
                MaxStandoffWeaponSpeedKt = maxStandoffSpeedKt,
                MaxArmRangeNm = maxArmNm,
                MaxArmSpeedKt = maxArmSpeedKt,
                CanReceiveRefuel = receiverEq != null && receiverEq.CanReceive,
                ReceiverEquipment = receiverEq
            };
            return true;
        }

        internal static bool FindCompatibleTankerSupport(
            Taskforce taskforce,
            AerialRefuelingEquipment receiverEq,
            out bool airborneAvailable,
            out bool embarkedAvailable,
            out float usableOffloadKg,
            out ObjectBase embarkedAirbase,
            out VehicleTypeOnBoard embarkedVtob,
            out Loadout embarkedLoadout,
            out Squadron embarkedSquadron)
        {
            airborneAvailable = false;
            embarkedAvailable = false;
            usableOffloadKg = 0f;
            embarkedAirbase = null;
            embarkedVtob = null;
            embarkedLoadout = null;
            embarkedSquadron = null;

            if (taskforce == null || receiverEq == null || !receiverEq.CanReceive)
                return false;

            if (taskforce._taskforceAircraft != null)
            {
                for (int i = 0; i < taskforce._taskforceAircraft.Count; i++)
                {
                    if (!(taskforce._taskforceAircraft[i] is Aircraft tanker) || tanker.IsDestroyed || !tanker._isInFlight)
                        continue;

                    AerialRefuelingEquipment tankerEq = tanker._obp?._aerialRefuelingEquipment;
                    if (tankerEq == null || !tankerEq.CanTanker)
                        continue;

                    if (!AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                        continue;

                    SupplySystem supply = SupplySystem.FindAerialRefuelSystem(tanker);
                    if (supply == null)
                        continue;

                    float unclaimed = supply.Budget != null ? supply.Budget.UnclaimedKg : 0f;
                    if (unclaimed <= 0f)
                        continue;

                    airborneAvailable = true;
                    if (unclaimed > usableOffloadKg)
                        usableOffloadKg = unclaimed;
                }
            }

            // Check embarked compatible tankers on friendly operational carriers and land airbases.
            CheckTaskforceBaseListForTankers(
                taskforce._taskforceVessels, receiverEq, ref airborneAvailable, ref embarkedAvailable,
                ref usableOffloadKg, ref embarkedAirbase, ref embarkedVtob, ref embarkedLoadout, ref embarkedSquadron);
            CheckTaskforceBaseListForTankers(
                taskforce._taskforceLandUnits, receiverEq, ref airborneAvailable, ref embarkedAvailable,
                ref usableOffloadKg, ref embarkedAirbase, ref embarkedVtob, ref embarkedLoadout, ref embarkedSquadron);

            return airborneAvailable || embarkedAvailable;
        }

        private static void CheckTaskforceBaseListForTankers(
            List<ObjectBase> bases,
            AerialRefuelingEquipment receiverEq,
            ref bool airborneAvailable,
            ref bool embarkedAvailable,
            ref float usableOffloadKg,
            ref ObjectBase embarkedAirbase,
            ref VehicleTypeOnBoard embarkedVtob,
            ref Loadout embarkedLoadout,
            ref Squadron embarkedSquadron)
        {
            if (bases == null)
                return;

            for (int i = 0; i < bases.Count; i++)
            {
                ObjectBase ab = bases[i];
                if (ab == null || ab.IsDestroyed || ab._obp?._flightDeck == null)
                    continue;

                FlightDeck deck = ab._obp._flightDeck;
                if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing)
                    continue;

                if (deck._vehiclesOnBoard == null)
                    continue;

                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                        continue;

                    Squadron sq = FindAvailableSquadron(vtob);
                    if (sq == null)
                        continue;

                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld == null || ld.Available.Value < 1)
                            continue;

                        if (!AerialRefuelingCapability.ForAircraft(vtob._fileName, ld.Name).CanTank)
                            continue;

                        IniHandler tankerIni = ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
                        if (tankerIni == null)
                            continue;

                        AerialRefuelingEquipment tankerEq = AerialRefuelingEquipment.LoadFromIni(tankerIni, ld.Name);
                        if (tankerEq == null || !tankerEq.CanTanker)
                            continue;

                        if (!AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                            continue;

                        embarkedAvailable = true;
                        float estOffload = tankerIni.readValue("Performance", "MaxFuel", 0f) * 0.45f;
                        if (estOffload <= 0f)
                            estOffload = 6000f;
                        if (!airborneAvailable && estOffload > usableOffloadKg)
                            usableOffloadKg = estOffload;

                        if (embarkedVtob == null)
                        {
                            embarkedAirbase = ab;
                            embarkedVtob = vtob;
                            embarkedLoadout = ld;
                            embarkedSquadron = sq;
                        }
                    }
                }
            }
        }

        internal static Squadron FindAvailableSquadron(VehicleTypeOnBoard vtob)
        {
            if (vtob?.Squadrons == null)
                return null;
            for (int i = 0; i < vtob.Squadrons.Count; i++)
            {
                Squadron sq = vtob.Squadrons[i];
                if (sq != null && sq.Numbers >= 1 && sq.Callsigns != null && sq.Callsigns.Count > 0)
                    return sq;
            }
            return null;
        }

        internal static float GetFlightDeckTimingsMultiplier()
        {
            if (Singleton<OptionsManager>.Instance == null)
                return 1f;
            if (Globals._multipliers != null &&
                Globals._multipliers.TryGetValue(Singleton<OptionsManager>.Instance.FlightDeckTimingsMode, out float mult))
            {
                return AirOpsStrikePlanMath.SanitizeTimingsMultiplier(mult);
            }
            return 1f;
        }
    }
}
