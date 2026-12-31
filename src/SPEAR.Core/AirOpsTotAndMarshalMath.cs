using System;

namespace SPEAR.Core
{
    public enum AirOpsPackageElementKind
    {
        Tanker = 0,
        Jam = 1,
        Sead = 2,
        MainStrike = 3,
        Escort = 4
    }

    public enum AirOpsDeckBarrierAction
    {
        Hold = 0,
        ReleaseElement = 1,
        FlushEarliestReady = 2,
        AbortTimeout = 3,
        AbortTargetInvalid = 4,
        AbortDeckClosed = 5
    }

    public enum AirOpsMarshalAction
    {
        Hold = 0,
        PushOnSchedule = 1,
        ForceEarlyPush = 2,
        AbortToRtb = 3,
        AbortSupportFailed = 4
    }

    public readonly struct AirOpsElementSchedule
    {
        public readonly double PushTimeSec;
        public readonly double DeckReleaseTimeSec;
        public readonly double ArrivalTimeSec;

        public AirOpsElementSchedule(double pushTimeSec, double deckReleaseTimeSec, double arrivalTimeSec)
        {
            PushTimeSec = pushTimeSec;
            DeckReleaseTimeSec = deckReleaseTimeSec;
            ArrivalTimeSec = arrivalTimeSec;
        }
    }

    /// <summary>
    /// Pure scheduling, spotted deck barrier, marshal fuel bailout, outbound refuel split,
    /// flank bearing, and operational difficulty cadence math for coordinated strike packages.
    /// </summary>
    public static class AirOpsTotAndMarshalMath
    {
        public const float MinOperationalCadenceSec = 120f;
        public const float MaxOperationalCadenceSec = 480f;
        public const float OperationalCadenceStepSec = 90f;

        public const float MinSupportWaitTimeoutSec = 180f;
        public const float MaxSupportWaitTimeoutSec = 1200f;
        public const float DefaultCsgPackageDeltaSec = 1200f;

        public const float JamLeadBeforeTotSec = 210f;
        public const float SeadLeadBeforeTotSec = 150f;
        public const double DeckReleaseAdvanceWindowSec = 90.0;

        public const float MinFlankBearingOffsetDeg = 35f;
        public const float MaxFlankBearingOffsetDeg = 60f;

        public const float DefaultMarshalFuelMargin = 0.05f;

        private const int MaxDeckQueueSample = 100;
        private const int MaxAlert5QuotaClamp = 1000;

        /// <summary>
        /// Maps game difficulty (0..4) to operational taskforce planning cadence:
        /// 4 -> 120 s, 3 -> 210 s, 2 -> 300 s, 1 -> 390 s, 0 -> 480 s.
        /// </summary>
        public static float ComputeOperationalCadenceSec(int gameDifficulty)
        {
            int clamped = Math.Clamp(gameDifficulty, 0, 4);
            return MaxOperationalCadenceSec - clamped * OperationalCadenceStepSec;
        }

        public static float ApplyOperationalCadenceFloor(float baseReevalCooldownSec, int gameDifficulty)
        {
            float floorSec = ComputeOperationalCadenceSec(gameDifficulty);
            if (!IsFinite(baseReevalCooldownSec) || baseReevalCooldownSec < floorSec)
                return floorSec;
            return baseReevalCooldownSec;
        }

        /// <summary>
        /// Computes dynamic support-strike assembly timeout scaled by deck throughput and timings multiplier,
        /// clamped to [180 s, 1200 s]. High multipliers (&gt;= 10x) clamp directly to 180 s.
        /// </summary>
        public static float ComputeSupportWaitTimeoutSec(
            int queuedSupportAircraft,
            float timingsMultiplier,
            int groundCrewCount,
            int launchPointCount,
            int elevatorCount)
        {
            float mult = AirOpsStrikePlanMath.SanitizeTimingsMultiplier(timingsMultiplier);
            if (mult >= 10f)
                return MinSupportWaitTimeoutSec;

            int queued = Math.Clamp(queuedSupportAircraft, 0, MaxDeckQueueSample);
            if (queued == 0)
                return MinSupportWaitTimeoutSec;

            int crews = Math.Clamp(groundCrewCount, 1, MaxDeckQueueSample);
            int launchPoints = Math.Clamp(launchPointCount, 1, MaxDeckQueueSample);
            int elevators = Math.Clamp(elevatorCount, 1, MaxDeckQueueSample);

            int crewCycles = (queued + crews - 1) / crews;
            int launchCycles = (queued + launchPoints - 1) / launchPoints;
            int elevatorCycles = (queued + elevators - 1) / elevators;

            float rawSec = 60f + crewCycles * 180f + launchCycles * 60f + elevatorCycles * 45f;
            return Math.Clamp(rawSec / mult, MinSupportWaitTimeoutSec, MaxSupportWaitTimeoutSec);
        }

        public static bool IsWithinCsgPackageDelta(
            float anchorReadyPlusTransitSec,
            float candidateReadyPlusTransitSec,
            float maxDeltaSec = DefaultCsgPackageDeltaSec)
        {
            if (!IsFinite(anchorReadyPlusTransitSec) || !IsFinite(candidateReadyPlusTransitSec) || !IsFinite(maxDeltaSec))
                return false;
            if (anchorReadyPlusTransitSec < 0f || candidateReadyPlusTransitSec < 0f || maxDeltaSec < 0f)
                return false;

            return Math.Abs(candidateReadyPlusTransitSec - anchorReadyPlusTransitSec) <= maxDeltaSec;
        }

        /// <summary>
        /// Assigns distinct approach bearing offsets across sibling main strike groups:
        /// 1 -> 0°, 2 -> -45°/+45°, 3 -> -50°/0°/+50°, 4 -> -55°/-35°/+35°/+55°.
        /// All non-center flanks stay within ±[35°, 60°].
        /// </summary>
        public static float ComputeFlankBearingOffsetDeg(int wingIndex, int totalMainWings)
        {
            if (totalMainWings <= 1)
                return 0f;

            int total = totalMainWings;
            int idx = Math.Clamp(wingIndex, 0, total - 1);
            if (total == 2)
                return idx == 0 ? -45f : 45f;
            if (total == 3)
                return idx == 0 ? -50f : (idx == 1 ? 0f : 50f);
            if (total == 4)
            {
                return idx switch
                {
                    0 => -55f,
                    1 => -35f,
                    2 => 35f,
                    _ => 55f
                };
            }

            int sideCount = total / 2;
            if ((total & 1) == 1 && idx == sideCount)
                return 0f;

            bool isLeft = idx < sideCount;
            int rankFromInner = isLeft ? (sideCount - 1 - idx) : (idx - (total - sideCount));
            float maxFlank = sideCount == 2 ? 55f : MaxFlankBearingOffsetDeg;
            float t = sideCount <= 1 ? 0.5f : (float)rankFromInner / (sideCount - 1);
            float mag = Math.Clamp(
                MinFlankBearingOffsetDeg + (maxFlank - MinFlankBearingOffsetDeg) * t,
                MinFlankBearingOffsetDeg,
                MaxFlankBearingOffsetDeg);
            return isLeft ? -mag : mag;
        }

        /// <summary>
        /// Computes element arrival, airborne push, and deck release times against a locked package TOT.
        /// Jam arrives at TOT - 210 s, SEAD at TOT - 150 s, and MainStrike/Escort/Tanker at TOT.
        /// </summary>
        public static AirOpsElementSchedule ComputeElementSchedule(
            double lockedPackageTotSec,
            AirOpsPackageElementKind kind,
            float distanceToReleaseNm,
            float cruiseSpeedKt,
            float weaponFlightSec,
            float outboundRefuelSec,
            float deckSpotAndAssembleSec)
        {
            double tot = IsFinite(lockedPackageTotSec) ? lockedPackageTotSec : 0.0;
            double arrivalLeadSec = kind switch
            {
                AirOpsPackageElementKind.Jam => JamLeadBeforeTotSec,
                AirOpsPackageElementKind.Sead => SeadLeadBeforeTotSec,
                _ => 0.0
            };

            double arrivalTimeSec = tot - arrivalLeadSec;
            double distNm = AirOpsReachMath.SanitizePositive(distanceToReleaseNm);
            double speedKt = AirOpsReachMath.SanitizePositive(cruiseSpeedKt);
            double transitSec = (distNm > 0.0 && speedKt > 0.0) ? (distNm / speedKt) * 3600.0 : 0.0;
            if (!IsFinite(transitSec))
                transitSec = 0.0;

            double wepSec = AirOpsReachMath.SanitizePositive(weaponFlightSec);
            double refuelSec = AirOpsReachMath.SanitizePositive(outboundRefuelSec);
            double spotSec = AirOpsReachMath.SanitizePositive(deckSpotAndAssembleSec);

            double pushTimeSec = arrivalTimeSec - transitSec - wepSec - refuelSec;
            double deckReleaseTimeSec = pushTimeSec - spotSec;
            return new AirOpsElementSchedule(pushTimeSec, deckReleaseTimeSec, arrivalTimeSec);
        }

        /// <summary>
        /// Evaluates a held spotted deck barrier. Aborts take top priority; ready elements release
        /// within 90 s of their scheduled deck release; critically tight parking slots or urgent
        /// recoveries flush the earliest ready element even when incomplete to prevent deadlocks
        /// without launching wings piecemeal on normal trimmed decks.
        /// </summary>
        public static AirOpsDeckBarrierAction EvaluateDeckBarrier(
            bool deckClosed,
            bool targetInvalidOrOutOfRange,
            bool elementAllReady,
            double nowSec,
            double elementDeckReleaseSec,
            double maxHoldDeadlineSec,
            int freeDeckParkSlots,
            int alert5Quota,
            bool urgentRecoveryPending)
        {
            if (deckClosed)
                return AirOpsDeckBarrierAction.AbortDeckClosed;
            if (targetInvalidOrOutOfRange)
                return AirOpsDeckBarrierAction.AbortTargetInvalid;

            bool nowValid = IsFinite(nowSec);
            bool deadlineValid = IsFinite(maxHoldDeadlineSec);
            if (nowValid && deadlineValid && nowSec >= maxHoldDeadlineSec)
                return AirOpsDeckBarrierAction.AbortTimeout;

            bool releaseValid = IsFinite(elementDeckReleaseSec);
            if (elementAllReady && nowValid && releaseValid && nowSec >= elementDeckReleaseSec - DeckReleaseAdvanceWindowSec)
                return AirOpsDeckBarrierAction.ReleaseElement;

            int safeAlert5 = Math.Clamp(alert5Quota, 0, MaxAlert5QuotaClamp);
            int minReserve = safeAlert5 > 0 ? 2 : 1;
            int freeSlots = Math.Max(0, freeDeckParkSlots);
            if (freeSlots <= minReserve || (urgentRecoveryPending && freeSlots <= minReserve + 1))
                return AirOpsDeckBarrierAction.FlushEarliestReady;

            return AirOpsDeckBarrierAction.Hold;
        }

        /// <summary>
        /// Evaluates airborne marshaling state with real fuel accounting, 5% departure safety floor,
        /// and anti-suicide support-failure discipline against area SAM threats.
        /// </summary>
        public static AirOpsMarshalAction EvaluateMarshalState(
            AirOpsStrikeKind strikeKind,
            AirOpsSamThreatTier targetSamTier,
            bool requiredSupportFailed,
            double nowSec,
            double scheduledPushSec,
            double maxMarshalDeadlineSec,
            float lowestAirborneFuelKg,
            float requiredDepartureFuelKg,
            int airborneStrikers,
            int requestedStrikers,
            float marshalFuelMargin = DefaultMarshalFuelMargin)
        {
            int airborne = Math.Max(0, airborneStrikers);
            int requested = Math.Max(0, requestedStrikers);

            float reqFuel = AirOpsReachMath.SanitizePositive(requiredDepartureFuelKg);
            float curFuel = IsFinite(lowestAirborneFuelKg) ? Math.Max(0f, lowestAirborneFuelKg) : 0f;
            float margin = IsFinite(marshalFuelMargin)
                ? Math.Clamp(marshalFuelMargin, 0f, 0.50f)
                : DefaultMarshalFuelMargin;

            bool isAreaSam = targetSamTier == AirOpsSamThreatTier.MediumAreaSam
                || targetSamTier == AirOpsSamThreatTier.HeavyAreaSam;
            bool hasDepartureFuel = reqFuel <= 0f || curFuel >= reqFuel;
            bool hitFuelFloor = reqFuel > 0f && (double)curFuel <= (double)reqFuel * (1.0 + margin);

            bool nowValid = IsFinite(nowSec);
            bool reachedPush = nowValid && IsFinite(scheduledPushSec) && nowSec >= scheduledPushSec;
            bool hitDeadline = nowValid && IsFinite(maxMarshalDeadlineSec) && nowSec >= maxMarshalDeadlineSec;

            if (requiredSupportFailed && isAreaSam)
            {
                if (strikeKind == AirOpsStrikeKind.Missile)
                {
                    if (airborne >= 2 && hasDepartureFuel)
                        return reachedPush ? AirOpsMarshalAction.PushOnSchedule : AirOpsMarshalAction.ForceEarlyPush;
                    return AirOpsMarshalAction.AbortToRtb;
                }
                return AirOpsMarshalAction.AbortSupportFailed;
            }

            if (airborne == 0 || !hasDepartureFuel)
                return AirOpsMarshalAction.AbortToRtb;

            if (hitFuelFloor || hitDeadline)
            {
                if (strikeKind == AirOpsStrikeKind.Missile)
                    return airborne >= 2 ? AirOpsMarshalAction.ForceEarlyPush : AirOpsMarshalAction.AbortToRtb;

                bool hasQuorum = airborne >= 2 || (requested > 0 && (long)airborne * 2L >= requested);
                return hasQuorum ? AirOpsMarshalAction.ForceEarlyPush : AirOpsMarshalAction.AbortToRtb;
            }

            if (reachedPush)
                return AirOpsMarshalAction.PushOnSchedule;

            return AirOpsMarshalAction.Hold;
        }

        /// <summary>
        /// Mid-transit RequiredSupportFailed discipline (strict Fog-of-War):
        /// aborts a penetrating Bomb or short-range AShM wing to RTB if all required SEAD/EW
        /// support has failed while the wing is still strictly outside the known enemy SAM
        /// envelope (&gt; 0 nmi clearance). Already-committed wings inside the SAM bubble and
        /// standoff missile wings whose weapon reaches from outside the SAM bubble press on.
        /// </summary>
        public static bool ShouldAbortMidTransitForSupportFailure(
            AirOpsStrikeKind strikeKind,
            AirOpsSamThreatTier targetSamTier,
            bool requiredSupportFailed,
            float maxWeaponRangeNm,
            float targetAreaSamRangeNm,
            bool hasKnownSamThreat,
            float minClearanceOutsideSamNm)
        {
            if (!requiredSupportFailed || targetSamTier < AirOpsSamThreatTier.MediumAreaSam)
                return false;

            if (strikeKind == AirOpsStrikeKind.Sead)
                return false;

            if (!hasKnownSamThreat || !IsFinite(minClearanceOutsideSamNm) || minClearanceOutsideSamNm <= 0f)
                return false;

            float wepNm = AirOpsReachMath.SanitizePositive(maxWeaponRangeNm);
            float samNm = AirOpsReachMath.SanitizePositive(targetAreaSamRangeNm);
            if (strikeKind == AirOpsStrikeKind.Missile && wepNm > 0f && wepNm >= samNm)
                return false;

            return true;
        }

        public static bool NeedsOutboundRefuelLeg(
            bool requiresTanker,
            float requiredFlyDistanceNm,
            float usableCombatRadiusNm,
            float unitCurrentFuelKg,
            float fuelNeededForReleaseAndRecoveryKg)
        {
            if (requiresTanker && IsFinite(requiredFlyDistanceNm) && IsFinite(usableCombatRadiusNm))
            {
                float reqDist = AirOpsReachMath.SanitizePositive(requiredFlyDistanceNm);
                float usableNm = AirOpsReachMath.SanitizePositive(usableCombatRadiusNm);
                if (reqDist > usableNm)
                    return true;
            }

            if (IsFinite(unitCurrentFuelKg) && IsFinite(fuelNeededForReleaseAndRecoveryKg))
            {
                float neededKg = AirOpsReachMath.SanitizePositive(fuelNeededForReleaseAndRecoveryKg);
                if (neededKg > 0f && unitCurrentFuelKg < neededKg)
                    return true;
            }

            return false;
        }

        public static bool CanPushLoneTankerForward(int compatibleTankerCount, bool anyCapOrRecoveryNearJoker)
        {
            if (compatibleTankerCount >= 2)
                return true;
            if (compatibleTankerCount == 1)
                return !anyCapOrRecoveryNearJoker;
            return false;
        }

        public static bool ShouldPreferViableMissileAnchor(bool isNavalTarget, AirOpsSamThreatTier targetSamTier)
        {
            return isNavalTarget && targetSamTier >= AirOpsSamThreatTier.MediumAreaSam;
        }

        public static bool ShouldPreferSeadAnchorFallback(bool isNavalTarget, AirOpsSamThreatTier targetSamTier)
        {
            return targetSamTier == AirOpsSamThreatTier.HeavyAreaSam;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
