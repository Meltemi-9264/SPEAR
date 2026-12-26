using System;

namespace SPEAR.Guns
{
    /// <summary>
    /// Pure kinematic threat-assessment math using strictly observable position, velocity,
    /// and hull geometry (zero hidden seeker-intent or target-lock inputs). Zero allocations.
    /// </summary>
    internal static class ObservableThreatMath
    {
        internal const float MetersPerUnity = 67.200066f;
        internal const float MinClosingSpeedMs = 10f;
        internal const float MaxInboundYawDeg = 80f;
        internal const float CosMaxInboundYaw = 0.17364818f; // cos(80°)
        internal const float SinWeaveCorridor = 0.13917310f; // sin(8°)
        internal const float MinAcquireRadiusM = 150f;
        internal const float MaxWeaveRadiusM = 350f;
        internal const float HullMarginM = 75f;
        internal const float HoldHysteresisMult = 1.5f;

        internal const float IntegralDomeRefRcsM2 = 0.1f;
        internal const float IntegralDomeMinRangeM = 3500f;
        internal const float IntegralDomeRangeMult = 2f;

        internal static bool EvaluateMissileThreat(
            float shooterPosX, float shooterPosY, float shooterPosZ,
            float shooterVelX, float shooterVelY, float shooterVelZ,
            float targetPosX, float targetPosY, float targetPosZ,
            float targetVelX, float targetVelY, float targetVelZ,
            float targetFwdX, float targetFwdZ,
            float hullHalfLengthM,
            bool isCurrentlyHeld,
            out float cpaMeters,
            out float closingSpeedMs)
        {
            // Relative position from shooter to target (meters) and relative velocity (m/s).
            float rx = (targetPosX - shooterPosX) * MetersPerUnity;
            float ry = (targetPosY - shooterPosY) * MetersPerUnity;
            float rz = (targetPosZ - shooterPosZ) * MetersPerUnity;

            float vx = (targetVelX - shooterVelX) * MetersPerUnity;
            float vy = (targetVelY - shooterVelY) * MetersPerUnity;
            float vz = (targetVelZ - shooterVelZ) * MetersPerUnity;

            float dist3DSq = rx * rx + ry * ry + rz * rz;
            float horizDistM = (float)Math.Sqrt(rx * rx + rz * rz);

            if (dist3DSq <= 1e-4f)
            {
                cpaMeters = 0f;
                closingSpeedMs = 0f;
                return false;
            }

            float dist3D = (float)Math.Sqrt(dist3DSq);
            closingSpeedMs = -(vx * rx + vy * ry + vz * rz) / dist3D;
            if (closingSpeedMs <= MinClosingSpeedMs)
            {
                cpaMeters = horizDistM;
                return false;
            }

            // Horizontal inbound cone check (matches vanilla 80° geometric cone ceiling without seeker reads).
            float fwdX = targetFwdX;
            float fwdZ = targetFwdZ;
            float fwdLenSq = fwdX * fwdX + fwdZ * fwdZ;
            if (fwdLenSq <= 1e-6f)
            {
                fwdX = targetVelX;
                fwdZ = targetVelZ;
                fwdLenSq = fwdX * fwdX + fwdZ * fwdZ;
            }

            if (fwdLenSq > 1e-6f && horizDistM > 1e-2f)
            {
                float toShipX = -rx;
                float toShipZ = -rz;
                float cosYaw = (fwdX * toShipX + fwdZ * toShipZ) / ((float)Math.Sqrt(fwdLenSq) * horizDistM);
                if (cosYaw < CosMaxInboundYaw)
                {
                    cpaMeters = horizDistM;
                    return false;
                }
            }

            // Horizontal (XZ) CPA so climbing pop-up missiles (v.y > 0) are never dropped by 3D overshoot.
            float vRelXzSq = vx * vx + vz * vz;
            if (vRelXzSq <= 1e-4f)
            {
                cpaMeters = horizDistM;
            }
            else
            {
                float tCpa = -(rx * vx + rz * vz) / vRelXzSq;
                if (tCpa < 0f)
                    tCpa = 0f;
                float cpaX = rx + vx * tCpa;
                float cpaZ = rz + vz * tCpa;
                cpaMeters = (float)Math.Sqrt(cpaX * cpaX + cpaZ * cpaZ);
            }

            float clampedHalfLen = hullHalfLengthM > 0f ? hullHalfLengthM : 0f;
            float hullRadius = clampedHalfLen + HullMarginM;
            float weaveRadius = horizDistM * SinWeaveCorridor;
            if (weaveRadius > MaxWeaveRadiusM)
                weaveRadius = MaxWeaveRadiusM;

            float acquireRadius = hullRadius;
            if (MinAcquireRadiusM > acquireRadius)
                acquireRadius = MinAcquireRadiusM;
            if (weaveRadius > acquireRadius)
                acquireRadius = weaveRadius;

            float threshold = isCurrentlyHeld ? acquireRadius * HoldHysteresisMult : acquireRadius;
            return cpaMeters <= threshold;
        }

        internal static float ComputeIntegralDomeRangeM(
            float baseMaxRangeM,
            float targetRcsM2,
            float rainAttenFactor,
            float jammingFactor)
        {
            float nominal = baseMaxRangeM * IntegralDomeRangeMult;
            if (nominal < IntegralDomeMinRangeM)
                nominal = IntegralDomeMinRangeM;

            float rcs = targetRcsM2 > 0.001f ? targetRcsM2 : 0.001f;
            float rcsFactor = (float)Math.Pow(rcs / IntegralDomeRefRcsM2, 0.25);
            if (rcsFactor < 0.35f) rcsFactor = 0.35f;
            else if (rcsFactor > 1.35f) rcsFactor = 1.35f;

            float rain = rainAttenFactor;
            if (rain < 0.2f) rain = 0.2f;
            else if (rain > 1f) rain = 1f;

            float jam = jammingFactor;
            if (jam < 0.2f) jam = 0.2f;
            else if (jam > 1f) jam = 1f;

            return nominal * rcsFactor * rain * jam;
        }
    }
}
