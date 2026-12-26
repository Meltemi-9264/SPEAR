using System;

namespace SPEAR.Guns
{
    internal enum GunObservationSource
    {
        None = 0,
        OwnRoundTrackingRadar = 1,
        OwnRadar = 2,
        OwnVisual = 3,
        ThirdPartySpotter = 4
    }

    internal struct GunObservationDecision
    {
        internal GunObservationSource Source;
        internal float SpotCeiling;
        internal float BonusScale;
        internal float RelayDelaySeconds;

        internal bool CanObserve => Source != GunObservationSource.None;
        internal bool UsesRoundTracking => Source == GunObservationSource.OwnRoundTrackingRadar;
    }

    /// <summary>
    /// Pure naval gunnery observation, relay-delay, and spotting-ceiling model.
    /// Zero Unity dependencies, zero steady-state allocations.
    /// </summary>
    internal static class GunObservationModel
    {
        internal const float OwnSpotCeiling = 0.95f;
        internal const float ThirdPartyStationaryCeiling = 0.85f;
        internal const float ThirdPartyMovingCeiling = 0.65f;
        internal const float ThirdPartyStationaryMaxKnots = 5f;
        internal const float ThirdPartyRelayDelaySeconds = 5f;
        internal const float ThirdPartyBonusScale = 0.5f;

        internal static float ClampLightFactor(float value)
        {
            if (float.IsNaN(value) || value <= 0f)
                return 0f;
            if (float.IsInfinity(value) || value >= 1f)
                return 1f;
            return value;
        }

        internal static float LocalSolutionLightMultiplier(float lightFactor)
        {
            return 0.15f + 0.85f * ClampLightFactor(lightFactor);
        }

        internal static GunObservationDecision Classify(
            bool hasOwnRoundTrackingRadar,
            bool hasOwnRadar,
            bool hasOwnVisual,
            bool hasThirdPartyVisualSpotter,
            bool usesLocalPlotOnly,
            float targetSpeedKnots)
        {
            if (hasOwnRoundTrackingRadar)
            {
                return new GunObservationDecision
                {
                    Source = GunObservationSource.OwnRoundTrackingRadar,
                    SpotCeiling = OwnSpotCeiling,
                    BonusScale = 1f,
                    RelayDelaySeconds = 0f
                };
            }

            if (hasOwnRadar)
            {
                return new GunObservationDecision
                {
                    Source = GunObservationSource.OwnRadar,
                    SpotCeiling = OwnSpotCeiling,
                    BonusScale = 1f,
                    RelayDelaySeconds = 0f
                };
            }

            if (hasOwnVisual)
            {
                return new GunObservationDecision
                {
                    Source = GunObservationSource.OwnVisual,
                    SpotCeiling = OwnSpotCeiling,
                    BonusScale = 1f,
                    RelayDelaySeconds = 0f
                };
            }

            if (hasThirdPartyVisualSpotter && !usesLocalPlotOnly)
            {
                float speed = float.IsNaN(targetSpeedKnots) ? 0f : Math.Abs(targetSpeedKnots);
                float ceiling = speed <= ThirdPartyStationaryMaxKnots
                    ? ThirdPartyStationaryCeiling
                    : ThirdPartyMovingCeiling;
                return new GunObservationDecision
                {
                    Source = GunObservationSource.ThirdPartySpotter,
                    SpotCeiling = ceiling,
                    BonusScale = ThirdPartyBonusScale,
                    RelayDelaySeconds = ThirdPartyRelayDelaySeconds
                };
            }

            return default;
        }

        internal static bool ShouldAllowSpottingGate(
            GunObservationSource source,
            float currentSolution,
            float spotCeiling,
            bool baseNeedsSpotting)
        {
            if (!baseNeedsSpotting || source == GunObservationSource.None)
                return false;
            return currentSolution < spotCeiling - 0.01f;
        }

        internal static float ApplySpottedSolution(
            float currentSolution,
            float rawBonus,
            in GunObservationDecision decision)
        {
            if (!decision.CanObserve || float.IsNaN(rawBonus) || rawBonus <= 0f)
                return currentSolution;

            float baseSol = float.IsNaN(currentSolution) ? 0f : currentSolution;
            float added = rawBonus * decision.BonusScale;
            float next = baseSol + added;

            if (decision.Source == GunObservationSource.ThirdPartySpotter)
            {
                float cap = baseSol > decision.SpotCeiling ? baseSol : decision.SpotCeiling;
                return next > cap ? cap : next;
            }

            return next > 1f ? 1f : next;
        }
    }
}
