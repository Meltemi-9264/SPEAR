using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Represents a known hostile SAM threat envelope in a local tangent-plane NM frame
    /// relative to an arbitrary reference origin (typically the strike origin or target).
    /// </summary>
    public readonly struct ThreatBubble2D
    {
        public readonly float XNm;
        public readonly float ZNm;
        public readonly float RadiusNm;

        public ThreatBubble2D(float xNm, float zNm, float radiusNm)
        {
            XNm = xNm;
            ZNm = zNm;
            RadiusNm = radiusNm;
        }
    }

    public enum TotPacingCommand
    {
        Loiter = 0,
        HoldIp = 1,
        Cruise = 2,
        Fast = 3,
        Max = 4
    }

    /// <summary>
    /// Pure zero-GC geometry and pacing math for lateral known-SAM threat-bubble avoidance,
    /// standoff release/turn-away corridors, airborne IP holds, TOT speed pacing,
    /// penetrating-striker radar EMCON gating, and CVBG umbrella clustering.
    /// Strict Fog-of-War: callers must supply plotted tracks and static catalog SAM ranges only.
    /// </summary>
    public static class AirOpsThreatRoutingMath
    {
        public const float DefaultThreatMarginNm = 15f;
        public const float DetourClearanceBufferNm = 1.5f;
        public const float MaxDetourWaypoints = 4;
        public const float DefaultStandoffBufferNm = 5f;
        public const float DefaultRetreatLegNm = 25f;
        public const float DefaultRadarSearchMinRangeNm = 25f;
        public const float ValidTrackMaxErrorNm = 20f;
        public const float MaxUmbrellaClusterRadiusNm = 120f;

        /// <summary>
        /// Option A CVBG screen + HVU clustering: merges two hostile ships into one strike package
        /// when they sit within <paramref name="closeClusterNm"/> OR when either ship's static known
        /// SAM umbrella covers the other ship's plotted position.
        /// </summary>
        public static bool ShouldMergeIntoSameUmbrellaCluster(
            float separationNm,
            float samRangeANm,
            float samRangeBNm,
            float closeClusterNm = AirOpsStrikePlanMath.MaxClusterRadiusNm)
        {
            if (!IsFinite(separationNm) || separationNm < 0f)
                return false;

            float close = IsFinite(closeClusterNm) && closeClusterNm > 0f
                ? closeClusterNm
                : AirOpsStrikePlanMath.MaxClusterRadiusNm;
            if (separationNm <= close)
                return true;

            float a = SanitizeNonNegative(samRangeANm);
            float b = SanitizeNonNegative(samRangeBNm);
            float umbrella = Math.Max(a, b);
            return umbrella > 0f && separationNm <= umbrella;
        }

        public static float ComputeUmbrellaClusterRadiusNm(float maxSiblingDistanceNm, int clusterSize)
        {
            if (clusterSize <= 1 || !IsFinite(maxSiblingDistanceNm) || maxSiblingDistanceNm <= 0f)
                return AirOpsStrikePlanMath.MinClusterRadiusNm;

            float padded = maxSiblingDistanceNm + 3.0f;
            return Math.Clamp(padded, AirOpsStrikePlanMath.MinClusterRadiusNm, MaxUmbrellaClusterRadiusNm);
        }

        /// <summary>
        /// Returns true when segment A -> B comes strictly closer than <paramref name="radiusNm"/>
        /// to bubble center (cx, cz).
        /// </summary>
        public static bool SegmentIntersectsBubble(
            float ax, float az,
            float bx, float bz,
            float cx, float cz,
            float radiusNm,
            out float closestT,
            out float closestDistNm)
        {
            closestT = 0f;
            closestDistNm = float.PositiveInfinity;

            if (!IsFinite(ax) || !IsFinite(az) || !IsFinite(bx) || !IsFinite(bz) ||
                !IsFinite(cx) || !IsFinite(cz) || !IsFinite(radiusNm) || radiusNm <= 0f)
            {
                return false;
            }

            float dx = bx - ax;
            float dz = bz - az;
            float lenSq = dx * dx + dz * dz;
            if (lenSq <= 1e-6f)
            {
                float ex = ax - cx;
                float ez = az - cz;
                closestDistNm = (float)Math.Sqrt(ex * ex + ez * ez);
                closestT = 0f;
                return closestDistNm < radiusNm;
            }

            float t = ((cx - ax) * dx + (cz - az) * dz) / lenSq;
            t = Math.Clamp(t, 0f, 1f);
            float px = ax + dx * t;
            float pz = az + dz * t;
            float rx = px - cx;
            float rz = pz - cz;
            closestT = t;
            closestDistNm = (float)Math.Sqrt(rx * rx + rz * rz);
            return closestDistNm < radiusNm;
        }

        /// <summary>
        /// Computes up to <paramref name="maxWaypoints"/> intermediate lateral detour waypoints
        /// (excluding start A and goal B) that route around known SAM bubbles inflated by
        /// <paramref name="marginNm"/>. Zero allocations; writes into caller buffers.
        /// When <paramref name="allowGoalInsideBubble"/> is true, bubbles containing goal B are
        /// skipped once they are the terminal threat (so a legitimate release leg can enter the
        /// outer edge while still routing around intervening screen ships).
        /// </summary>
        public static int ComputeDetourWaypointsNm(
            float startX, float startZ,
            float goalX, float goalZ,
            ThreatBubble2D[] bubbles,
            int bubbleCount,
            float marginNm,
            bool allowGoalInsideBubble,
            float[] outWpX,
            float[] outWpZ,
            int maxWaypoints)
        {
            if (bubbles == null || bubbleCount <= 0 || outWpX == null || outWpZ == null || maxWaypoints <= 0)
                return 0;

            if (!IsFinite(startX) || !IsFinite(startZ) || !IsFinite(goalX) || !IsFinite(goalZ))
                return 0;

            float safeMargin = IsFinite(marginNm) && marginNm >= 0f ? marginNm : DefaultThreatMarginNm;
            int count = Math.Min(bubbleCount, bubbles.Length);
            int limit = Math.Min(maxWaypoints, Math.Min(outWpX.Length, outWpZ.Length));

            float curX = startX;
            float curZ = startZ;
            int written = 0;

            for (int iter = 0; iter < limit; iter++)
            {
                int blockIdx = -1;
                float bestT = float.MaxValue;
                float blockEffR = 0f;

                for (int i = 0; i < count; i++)
                {
                    ThreatBubble2D b = bubbles[i];
                    if (!IsFinite(b.XNm) || !IsFinite(b.ZNm) || !IsFinite(b.RadiusNm) || b.RadiusNm <= 0f)
                        continue;

                    float effR = b.RadiusNm + safeMargin;
                    float gdx = goalX - b.XNm;
                    float gdz = goalZ - b.ZNm;
                    float goalDistSq = gdx * gdx + gdz * gdz;
                    if (allowGoalInsideBubble && goalDistSq < effR * effR)
                        continue;

                    float sdx = curX - b.XNm;
                    float sdz = curZ - b.ZNm;
                    float startDistSq = sdx * sdx + sdz * sdz;
                    // If already inside this bubble, skip blocking on iter > 0 to prevent oscillation.
                    if (startDistSq < effR * effR)
                    {
                        if (iter == 0 && !allowGoalInsideBubble)
                        {
                            // First step when starting inside a non-goal bubble: exit radially perpendicular
                            // toward the goal side before continuing normal detour routing.
                            float exitX = curX - b.XNm;
                            float exitZ = curZ - b.ZNm;
                            float exitLen = (float)Math.Sqrt(exitX * exitX + exitZ * exitZ);
                            if (exitLen <= 1e-4f)
                            {
                                exitX = goalX - curX;
                                exitZ = goalZ - curZ;
                                exitLen = (float)Math.Sqrt(exitX * exitX + exitZ * exitZ);
                            }
                            if (exitLen > 1e-4f)
                            {
                                float pushR = effR + DetourClearanceBufferNm;
                                float wpX = b.XNm + (exitX / exitLen) * pushR;
                                float wpZ = b.ZNm + (exitZ / exitLen) * pushR;
                                outWpX[written] = wpX;
                                outWpZ[written] = wpZ;
                                written++;
                                curX = wpX;
                                curZ = wpZ;
                                blockIdx = -2;
                                break;
                            }
                        }
                        continue;
                    }

                    if (SegmentIntersectsBubble(curX, curZ, goalX, goalZ, b.XNm, b.ZNm, effR, out float t, out _))
                    {
                        if (t < bestT)
                        {
                            bestT = t;
                            blockIdx = i;
                            blockEffR = effR;
                        }
                    }
                }

                if (blockIdx == -2)
                    continue;
                if (blockIdx < 0)
                    break;

                ThreatBubble2D blk = bubbles[blockIdx];
                float segX = goalX - curX;
                float segZ = goalZ - curZ;
                float segLen = (float)Math.Sqrt(segX * segX + segZ * segZ);
                if (segLen <= 1e-4f)
                    break;

                float dirX = segX / segLen;
                float dirZ = segZ / segLen;
                float perpX = -dirZ;
                float perpZ = dirX;

                // Push tangent point outside the inflated bubble so straight legs clear the margin cleanly.
                float proj = (blk.XNm - curX) * dirX + (blk.ZNm - curZ) * dirZ;
                float detR = blockEffR + DetourClearanceBufferNm;
                // Add slight arc padding proportional to how squarely the segment hits the center.
                float footX = curX + dirX * proj;
                float footZ = curZ + dirZ * proj;
                float centerOff = (blk.XNm - footX) * perpX + (blk.ZNm - footZ) * perpZ;
                float wpRadius = detR + Math.Max(2f, blockEffR * 0.06f);

                float candAX = blk.XNm + perpX * wpRadius;
                float candAZ = blk.ZNm + perpZ * wpRadius;
                float candBX = blk.XNm - perpX * wpRadius;
                float candBZ = blk.ZNm - perpZ * wpRadius;

                float lenA = Distance(curX, curZ, candAX, candAZ) + Distance(candAX, candAZ, goalX, goalZ);
                float lenB = Distance(curX, curZ, candBX, candBZ) + Distance(candBX, candBZ, goalX, goalZ);

                int hitsA = CountBubbleHits(curX, curZ, candAX, candAZ, bubbles, count, safeMargin, allowGoalInsideBubble, goalX, goalZ, blockIdx)
                          + CountBubbleHits(candAX, candAZ, goalX, goalZ, bubbles, count, safeMargin, allowGoalInsideBubble, goalX, goalZ, blockIdx);
                int hitsB = CountBubbleHits(curX, curZ, candBX, candBZ, bubbles, count, safeMargin, allowGoalInsideBubble, goalX, goalZ, blockIdx)
                          + CountBubbleHits(candBX, candBZ, goalX, goalZ, bubbles, count, safeMargin, allowGoalInsideBubble, goalX, goalZ, blockIdx);

                bool pickA;
                if (hitsA != hitsB)
                    pickA = hitsA < hitsB;
                else if (Math.Abs(lenA - lenB) > 0.25f)
                    pickA = lenA < lenB;
                else
                    pickA = centerOff <= 0f;

                float chosenX = pickA ? candAX : candBX;
                float chosenZ = pickA ? candAZ : candBZ;

                // Ensure the chosen waypoint itself isn't buried inside another non-goal bubble by sliding slightly outward.
                PushOutsideOtherBubbles(ref chosenX, ref chosenZ, bubbles, count, safeMargin, blockIdx);

                if (Distance(curX, curZ, chosenX, chosenZ) < 1.0f)
                    break;

                outWpX[written] = chosenX;
                outWpZ[written] = chosenZ;
                written++;
                curX = chosenX;
                curZ = chosenZ;
            }

            return written;
        }

        /// <summary>
        /// Projects an orbit/station point radially outside all known enemy SAM bubbles (+ marginNm).
        /// </summary>
        public static bool PushPointOutsideBubbles(
            ref float ptX,
            ref float ptZ,
            float preferDirFromOriginX,
            float preferDirFromOriginZ,
            ThreatBubble2D[] bubbles,
            int bubbleCount,
            float marginNm)
        {
            if (bubbles == null || bubbleCount <= 0 || !IsFinite(ptX) || !IsFinite(ptZ))
                return false;

            float safeMargin = IsFinite(marginNm) && marginNm >= 0f ? marginNm : DefaultThreatMarginNm;
            int count = Math.Min(bubbleCount, bubbles.Length);
            bool moved = false;

            for (int pass = 0; pass < 3; pass++)
            {
                bool anyInside = false;
                for (int i = 0; i < count; i++)
                {
                    ThreatBubble2D b = bubbles[i];
                    if (!IsFinite(b.XNm) || !IsFinite(b.ZNm) || !IsFinite(b.RadiusNm) || b.RadiusNm <= 0f)
                        continue;

                    float effR = b.RadiusNm + safeMargin;
                    float dx = ptX - b.XNm;
                    float dz = ptZ - b.ZNm;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (d >= effR)
                        continue;

                    anyInside = true;
                    moved = true;
                    float ux, uz;
                    if (d > 1e-4f)
                    {
                        ux = dx / d;
                        uz = dz / d;
                    }
                    else
                    {
                        float plen = (float)Math.Sqrt(preferDirFromOriginX * preferDirFromOriginX + preferDirFromOriginZ * preferDirFromOriginZ);
                        if (plen > 1e-4f)
                        {
                            ux = preferDirFromOriginX / plen;
                            uz = preferDirFromOriginZ / plen;
                        }
                        else
                        {
                            ux = 0f;
                            uz = 1f;
                        }
                    }

                    ptX = b.XNm + ux * (effR + DetourClearanceBufferNm);
                    ptZ = b.ZNm + uz * (effR + DetourClearanceBufferNm);
                }

                if (!anyInside)
                    break;
            }

            return moved;
        }

        /// <summary>
        /// Computes a safe standoff release distance from the target without falling back blindly
        /// to vanilla's 25 nmi + 1 nmi overflight.
        /// </summary>
        public static float ComputeStandoffReleaseDistanceNm(
            float maxWeaponRangeNm,
            float maxSamCoveringTargetNm,
            bool isStandoffHighProfile,
            float marginNm = DefaultThreatMarginNm)
        {
            float wep = SanitizeNonNegative(maxWeaponRangeNm);
            float sam = SanitizeNonNegative(maxSamCoveringTargetNm);
            float safeMargin = IsFinite(marginNm) && marginNm >= 0f ? marginNm : DefaultThreatMarginNm;

            if (wep <= 0f)
                return sam > 0f ? sam + safeMargin : 25f;

            float comfortableRelease = Math.Max(4f, wep * 0.90f);
            if (isStandoffHighProfile && sam > 0f && wep > sam + DefaultStandoffBufferNm)
            {
                // Stay comfortably outside the SAM envelope + margin whenever the missile can reach.
                float outsideSam = sam + safeMargin;
                return Math.Clamp(outsideSam, comfortableRelease * 0.55f, wep * 0.94f);
            }

            if (wep > 30f)
                return Math.Max(20f, wep * 0.88f);

            return Math.Max(4f, wep * 0.85f);
        }

        /// <summary>
        /// Computes a threat-aware turn-away retreat vector (heading in degrees) after weapon release,
        /// preferring a turn away from the target/threat cluster rather than straight over the target.
        /// </summary>
        public static float ComputeTurnAwayHeadingDeg(
            float inboundHeadingDeg,
            float unitToThreatBearingDeg,
            float sidePreferenceSign)
        {
            float inbound = Wrap360(IsFinite(inboundHeadingDeg) ? inboundHeadingDeg : 0f);
            float threatBrg = Wrap360(IsFinite(unitToThreatBearingDeg) ? unitToThreatBearingDeg : inbound);
            float away = Wrap360(threatBrg + 180f);
            float sign = sidePreferenceSign < 0f ? -1f : 1f;
            // Slight 25-degree crank off dead-astern to open distance laterally while breaking radar geometry.
            return Wrap360(away + sign * 25f);
        }

        /// <summary>
        /// Strict EMCON gate for penetrating/standoff strikers in MissileAttack:
        /// keep active surface-search radars OFF when outside weapon release range OR when
        /// already holding a valid Link/ESM/plotted track (error &lt;= 20 nmi) inside an active SAM envelope.
        /// </summary>
        public static bool ShouldKeepStrikerRadarSilent(
            float distToTargetNm,
            float maxWeaponRangeNm,
            bool hasValidPlottedTrack,
            float plottedTrackErrorNm,
            bool insideKnownSamEnvelope)
        {
            float dist = SanitizeNonNegative(distToTargetNm);
            float wep = SanitizeNonNegative(maxWeaponRangeNm);
            float searchWindowNm = Math.Max(DefaultRadarSearchMinRangeNm, wep + 2f);

            if (dist > searchWindowNm)
                return true;

            bool usableTrack = hasValidPlottedTrack &&
                               IsFinite(plottedTrackErrorNm) &&
                               plottedTrackErrorNm >= 0f &&
                               plottedTrackErrorNm <= ValidTrackMaxErrorNm;

            if (usableTrack)
                return true;

            if (insideKnownSamEnvelope && dist > Math.Max(15f, wep))
                return true;

            return false;
        }

        /// <summary>
        /// Evaluates TOT speed pacing and airborne IP hold outside known SAM bubbles (+ margin).
        /// </summary>
        public static TotPacingCommand EvaluateTotPacing(
            float remainingDistToReleaseNm,
            double nowSec,
            double targetReleaseTimeSec,
            float cruiseSpeedKt,
            float clearanceOutsideNearestSamNm,
            bool hasKnownSamThreat,
            float ipHoldMarginNm = DefaultThreatMarginNm)
        {
            float dist = SanitizeNonNegative(remainingDistToReleaseNm);
            float cruise = IsFinite(cruiseSpeedKt) && cruiseSpeedKt > 50f ? cruiseSpeedKt : 420f;
            if (!IsFinite(nowSec) || !IsFinite(targetReleaseTimeSec) || targetReleaseTimeSec <= 0.0)
                return TotPacingCommand.Cruise;

            double timeRemainingSec = targetReleaseTimeSec - nowSec;
            if (timeRemainingSec <= 15.0)
                return dist > 20f ? TotPacingCommand.Max : TotPacingCommand.Fast;

            double reqSpeedKt = (dist / timeRemainingSec) * 3600.0;
            double ratio = reqSpeedKt / cruise;

            float safeMargin = IsFinite(ipHoldMarginNm) && ipHoldMarginNm >= 0f ? ipHoldMarginNm : DefaultThreatMarginNm;
            bool approachingSamEdge = hasKnownSamThreat &&
                                      IsFinite(clearanceOutsideNearestSamNm) &&
                                      clearanceOutsideNearestSamNm <= safeMargin + 12f;

            // If well ahead of schedule and approaching a SAM edge, hold at an IP outside the threat bubble.
            if (ratio < 0.72 && (approachingSamEdge || timeRemainingSec > 180.0 && dist <= 35f))
                return TotPacingCommand.HoldIp;

            if (ratio < 0.88)
                return TotPacingCommand.Loiter;
            if (ratio <= 1.08)
                return TotPacingCommand.Cruise;
            if (ratio <= 1.28)
                return TotPacingCommand.Fast;
            return TotPacingCommand.Max;
        }

        /// <summary>
        /// Gate for MissileAttack synchronized salvo release: holds launch until the package's
        /// release window opens, with a hard safety timeout so wings never hang indefinitely.
        /// </summary>
        public static bool ShouldHoldSalvoForTotWindow(
            double nowSec,
            double lockedTotSec,
            float weaponFlightSec,
            float releaseLeadWindowSec = 15f,
            float maxWaitPastTotSec = 300f)
        {
            if (!IsFinite(nowSec) || !IsFinite(lockedTotSec) || lockedTotSec <= 0.0)
                return false;

            float wepSec = SanitizeNonNegative(weaponFlightSec);
            float leadSec = IsFinite(releaseLeadWindowSec) && releaseLeadWindowSec >= 0f ? releaseLeadWindowSec : 15f;
            float maxPastSec = IsFinite(maxWaitPastTotSec) && maxWaitPastTotSec > 0f ? maxWaitPastTotSec : 300f;

            double scheduledReleaseSec = lockedTotSec - wepSec;
            if (nowSec >= scheduledReleaseSec - leadSec)
                return false;

            // Guard against stuck/late clocks where TOT was somehow way past or unreasonably far (> 45 min).
            if (nowSec > lockedTotSec + maxPastSec)
                return false;
            if (scheduledReleaseSec - nowSec > 2700.0)
                return false;

            return true;
        }

        /// <summary>
        /// Estimates average flight speed in knots from vanilla AmmunitionParameters speeds.
        /// Uses midpoint of max and terminal speed when both exist (e.g. Kh-22: (2400+1550)/2 = 1975 kt).
        /// </summary>
        public static float EstimateWeaponAverageSpeedKt(
            float maxVelocityKt,
            float terminalVelocityKt,
            float fallbackSpeedKt = 550f)
        {
            float fallback = IsFinite(fallbackSpeedKt) && fallbackSpeedKt > 50f ? fallbackSpeedKt : 550f;
            if (!IsFinite(maxVelocityKt) || maxVelocityKt <= 50f)
                return fallback;

            if (IsFinite(terminalVelocityKt) && terminalVelocityKt > 50f && maxVelocityKt >= terminalVelocityKt)
                return 0.5f * (maxVelocityKt + terminalVelocityKt);

            return maxVelocityKt * 0.85f;
        }

        private static int CountBubbleHits(
            float ax, float az, float bx, float bz,
            ThreatBubble2D[] bubbles, int count, float marginNm,
            bool allowGoalInsideBubble, float goalX, float goalZ, int ignoreIdx)
        {
            int hits = 0;
            for (int i = 0; i < count; i++)
            {
                if (i == ignoreIdx)
                    continue;
                ThreatBubble2D b = bubbles[i];
                if (!IsFinite(b.XNm) || !IsFinite(b.ZNm) || !IsFinite(b.RadiusNm) || b.RadiusNm <= 0f)
                    continue;
                float effR = b.RadiusNm + marginNm;
                if (allowGoalInsideBubble)
                {
                    float gdx = goalX - b.XNm;
                    float gdz = goalZ - b.ZNm;
                    if (gdx * gdx + gdz * gdz < effR * effR)
                        continue;
                }
                if (SegmentIntersectsBubble(ax, az, bx, bz, b.XNm, b.ZNm, effR, out _, out _))
                    hits++;
            }
            return hits;
        }

        private static void PushOutsideOtherBubbles(
            ref float ptX, ref float ptZ,
            ThreatBubble2D[] bubbles, int count, float marginNm, int ignoreIdx)
        {
            for (int i = 0; i < count; i++)
            {
                if (i == ignoreIdx)
                    continue;
                ThreatBubble2D b = bubbles[i];
                if (!IsFinite(b.XNm) || !IsFinite(b.ZNm) || !IsFinite(b.RadiusNm) || b.RadiusNm <= 0f)
                    continue;
                float effR = b.RadiusNm + marginNm;
                float dx = ptX - b.XNm;
                float dz = ptZ - b.ZNm;
                float d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d < effR && d > 1e-4f)
                {
                    ptX = b.XNm + (dx / d) * (effR + DetourClearanceBufferNm);
                    ptZ = b.ZNm + (dz / d) * (effR + DetourClearanceBufferNm);
                }
            }
        }

        private static float Distance(float ax, float az, float bx, float bz)
        {
            float dx = bx - ax;
            float dz = bz - az;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        private static float Wrap360(float deg)
        {
            float m = deg % 360f;
            return m < 0f ? m + 360f : m;
        }

        private static float SanitizeNonNegative(float value)
        {
            return (!IsFinite(value) || value < 0f) ? 0f : value;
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
