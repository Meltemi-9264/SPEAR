using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SPEAR.Core
{
    public readonly struct UnitReferenceFact
    {
        public readonly string Label;
        public readonly string Value;

        public UnitReferenceFact(string label, string value)
        {
            Label = label ?? string.Empty;
            Value = value ?? string.Empty;
        }
    }

    /// <summary>
    /// Shared pure-C# formatter and card-assembly helpers for Sea Power's native
    /// Unit Reference stat cards and in-mission Sensor Info panels.
    /// Zero Unity/SeaPower dependencies so every formatting and override rule is offline-testable.
    /// </summary>
    public static class UnitReferenceFormat
    {
        public const string WeaponBlockMarker = "── Seeker & Countermeasures ──";

        public const string HeaderArh = "── Active Radar Homing ──";
        public const string HeaderSarh = "── Semi-Active Radar Homing ──";
        public const string HeaderRadioCommand = "── Command-Guided (Radio / CLOS) ──";
        public const string HeaderArm = "── Anti-Radiation Homing ──";
        public const string HeaderIr = "── IR / Imaging IR Homing ──";
        public const string HeaderTv = "── TV / Electro-Optical Homing ──";
        public const string HeaderLaserSalh = "── Laser Homing (SALH) ──";
        public const string HeaderLaserBeamRider = "── Laser Beam-Rider ──";
        public const string HeaderChaff = "── RF Countermeasure (Chaff) ──";

        public const string HeaderRadarSearch = "── Radar Characteristics ──";
        public const string HeaderRadarAwacs = "── Airborne Early Warning Radar ──";
        public const string HeaderRadarFcr = "── Fire-Control Radar ──";
        public const string HeaderRadarIlluminator = "── CW Illuminator ──";
        public const string HeaderEcm = "── Electronic Attack (ECM) ──";
        public const string HeaderEsm = "── Electronic Support (ESM) ──";
        public const string HeaderIrSensor = "── Infrared / Electro-Optical Sensor ──";
        public const string HeaderLaserPod = "── Laser Designator Pod ──";

        public static string EscapeXml(string? value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            return value!
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;")
                .Replace("'", "&apos;");
        }

        public static void UpsertFact(List<UnitReferenceFact> facts, string label, string? value)
        {
            if (facts == null || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(value))
                return;

            string trimmedLabel = label.Trim();
            string trimmedValue = value!.Trim();
            for (int i = 0; i < facts.Count; i++)
            {
                if (string.Equals(facts[i].Label, trimmedLabel, StringComparison.OrdinalIgnoreCase))
                {
                    facts[i] = new UnitReferenceFact(trimmedLabel, trimmedValue);
                    return;
                }
            }

            facts.Add(new UnitReferenceFact(trimmedLabel, trimmedValue));
        }

        public static void RemoveFactByLabel(List<UnitReferenceFact> facts, params string[] candidateLabels)
        {
            if (facts == null || candidateLabels == null || candidateLabels.Length == 0)
                return;

            for (int i = facts.Count - 1; i >= 0; i--)
            {
                for (int j = 0; j < candidateLabels.Length; j++)
                {
                    if (!string.IsNullOrEmpty(candidateLabels[j]) &&
                        string.Equals(facts[i].Label, candidateLabels[j], StringComparison.OrdinalIgnoreCase))
                    {
                        facts.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        public static string FormatRcsSqm(float rcsSqm)
        {
            if (float.IsNaN(rcsSqm) || float.IsInfinity(rcsSqm) || rcsSqm <= 0f)
                return "—";

            if (rcsSqm < 0.001f)
                return rcsSqm.ToString("0.####", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 0.01f)
                return rcsSqm.ToString("0.000", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 0.1f)
                return rcsSqm.ToString("0.00", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 10f)
                return rcsSqm.ToString("0.0#", CultureInfo.InvariantCulture) + " m²";
            if (rcsSqm < 100f)
                return rcsSqm.ToString("0.#", CultureInfo.InvariantCulture) + " m²";
            return Math.Round(rcsSqm).ToString("N0", CultureInfo.InvariantCulture) + " m²";
        }

        public static string ClassifyAircraftRcsTier(float cleanNoseSqm, bool isStealthAirframe)
        {
            if (isStealthAirframe || cleanNoseSqm <= 0.02f)
                return cleanNoseSqm <= 0.005f ? SpearText.Get("Very Low-Observable") : SpearText.Get("Low-Observable");
            if (cleanNoseSqm <= 0.5f)
                return SpearText.Get("Reduced RCS");
            if (cleanNoseSqm <= 3.0f)
                return SpearText.Get("Standard Fighter");
            if (cleanNoseSqm <= 12.0f)
                return SpearText.Get("Medium Airframe");
            return SpearText.Get("Large Airframe");
        }

        public static string FormatAircraftRcsValue(
            float cleanNoseSqm,
            float cleanBeamSqm,
            bool isStealthAirframe,
            string? activeLoadoutName,
            float loadedStoreNoseDeltaSqm,
            float loadedStoreBeamDeltaSqm,
            int externalStoreCount,
            bool hasExternalStores)
        {
            string tier = ClassifyAircraftRcsTier(cleanNoseSqm, isStealthAirframe);
            if (!hasExternalStores || externalStoreCount <= 0 ||
                (loadedStoreNoseDeltaSqm <= 0.0005f && loadedStoreBeamDeltaSqm <= 0.0005f))
            {
                string loadoutSuffix = !string.IsNullOrEmpty(activeLoadoutName) &&
                    !string.Equals(activeLoadoutName, "None", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(activeLoadoutName, "Default", StringComparison.OrdinalIgnoreCase)
                    ? SpearText.Get(" (clean/internal)")
                    : SpearText.Get(" (clean)");
                return string.Format(SpearText.Get("{0} · Nose ~{1} / Beam ~{2}{3}"), tier, FormatRcsSqm(cleanNoseSqm), FormatRcsSqm(cleanBeamSqm), loadoutSuffix);
            }

            float loadedNose = cleanNoseSqm + Math.Max(0f, loadedStoreNoseDeltaSqm);
            float loadedBeam = cleanBeamSqm + Math.Max(0f, loadedStoreBeamDeltaSqm);
            string loadedTier = ClassifyAircraftRcsTier(loadedNose, isStealthAirframe && loadedNose <= 0.05f);
            return string.Format(SpearText.Get("{0} · Nose ~{1} / Beam ~{2} (clean {3}, +{4} stores)"), loadedTier, FormatRcsSqm(loadedNose), FormatRcsSqm(loadedBeam), FormatRcsSqm(cleanNoseSqm), externalStoreCount);
        }

        public static string FormatVesselRcsValue(string tierLabel, float bowSqm, float broadsideSqm)
        {
            string tier = string.IsNullOrWhiteSpace(tierLabel) ? SpearText.Get("Conventional") : tierLabel.Trim();
            if (bowSqm > 0f && broadsideSqm > 0f)
                return string.Format(SpearText.Get("{0} · Bow ~{1} / Beam ~{2}"), tier, FormatRcsSqm(bowSqm), FormatRcsSqm(broadsideSqm));
            if (broadsideSqm > 0f)
                return string.Format(SpearText.Get("{0} · Beam ~{1}"), tier, FormatRcsSqm(broadsideSqm));
            return tier;
        }

        public static string FormatBand(RfBand band) => band switch
        {
            RfBand.Vhf => SpearText.Get("VHF-Band"),
            RfBand.Uhf => SpearText.Get("UHF-Band"),
            RfBand.L => SpearText.Get("L-Band"),
            RfBand.S => SpearText.Get("S-Band"),
            RfBand.C => SpearText.Get("C-Band"),
            RfBand.X => SpearText.Get("X-Band"),
            RfBand.Ku => SpearText.Get("Ku-Band"),
            RfBand.K => SpearText.Get("K-Band"),
            RfBand.Ka => SpearText.Get("Ka-Band"),
            _ => string.Empty
        };

        public static string FormatAntennaKind(RadarAntennaKind kind) => kind switch
        {
            RadarAntennaKind.Aesa => SpearText.Get("AESA"),
            RadarAntennaKind.Pesa => SpearText.Get("PESA"),
            RadarAntennaKind.Mechanical3D => SpearText.Get("Mechanical 3D"),
            _ => SpearText.Get("Mechanical 2D")
        };

        public static string FormatSignalClass(RadarSignalClass signal) => signal switch
        {
            RadarSignalClass.ModernDigitalPd => SpearText.Get("Modern Digital PD"),
            RadarSignalClass.EarlyPulseDoppler => SpearText.Get("Early Pulse-Doppler"),
            RadarSignalClass.Mti => SpearText.Get("MTI"),
            _ => SpearText.Get("Non-Coherent Pulse")
        };

        public static string FormatRadarTopology(RadarArrayTopology topology, float faceCantDeg = 0f)
        {
            string name = topology switch
            {
                RadarArrayTopology.SingleFixedFace => SpearText.Get("Single Fixed Face"),
                RadarArrayTopology.RepositionableFace => SpearText.Get("Repositionable Face"),
                RadarArrayTopology.FourFaceFixed => SpearText.Get("4-Face Fixed"),
                RadarArrayTopology.SixFaceFixed => SpearText.Get("6-Face Fixed"),
                RadarArrayTopology.ThreeFaceFixed => SpearText.Get("3-Face Fixed"),
                RadarArrayTopology.SideLookingEndfire => SpearText.Get("Side-Looking + End-Fire"),
                RadarArrayTopology.SideLookingDual => SpearText.Get("Side-Looking Dual"),
                RadarArrayTopology.RotatingPhasedArray => SpearText.Get("Rotating Phased Array"),
                _ => SpearText.Get("Rotating Dish")
            };
            if (faceCantDeg > 0.5f && topology != RadarArrayTopology.None)
                return string.Format(SpearText.Get("{0} (cant {1:F0}°)"), name, faceCantDeg);
            return name;
        }

        public static string FormatRadarTraits(in RadarProfile profile, bool isTargeting)
        {
            var sb = new StringBuilder(64);
            sb.Append((isTargeting || profile.Is3D) ? SpearText.Get("3D Altitude") : SpearText.Get("2D Only (No Altitude)"));
            if (profile.SignalClass == RadarSignalClass.EarlyPulseDoppler ||
                profile.SignalClass == RadarSignalClass.ModernDigitalPd)
                sb.Append(SpearText.Get(" · Look-Down"));
            if (profile.IsMaritimePeriscopeOptimized)
                sb.Append(SpearText.Get(" · Periscope"));
            if (profile.IsAwacs)
                sb.Append(SpearText.Get(" · AWACS"));
            if (profile.IsSlavedIlluminator)
                sb.Append(SpearText.Get(" · Illuminator"));
            return sb.ToString();
        }

        public static string FormatRadarElevation(in RadarProfile profile)
        {
            bool isAwacsCone = profile.IsAwacs && !profile.IsMaritimePeriscopeOptimized;
            return isAwacsCone
                ? string.Format(SpearText.Get("±{0:F0}° (zenith & nadir cone)"), profile.MaxElevationDeg)
                : string.Format(SpearText.Get("{0:F0}° (blind > {1:F0}°)"), profile.MaxElevationDeg, profile.MaxElevationDeg);
        }

        public static string FormatPostPitbullDatalink(PostPitbullDatalinkKind kind) => kind switch
        {
            PostPitbullDatalinkKind.TwoWayNetwork => SpearText.Get("2-Way Networked (CEC / Midcourse)"),
            PostPitbullDatalinkKind.OneWayLauncher => SpearText.Get("1-Way Launcher Uplink"),
            _ => SpearText.Get("Autonomous (No Post-Pitbull DL)")
        };

        public static string FormatRfGeneration(RfSeekerGeneration gen) => gen switch
        {
            RfSeekerGeneration.AesaDigital => SpearText.Get("AESA Digital"),
            RfSeekerGeneration.ModernMonopulsePd => SpearText.Get("Modern Monopulse PD"),
            RfSeekerGeneration.EarlyMonopulsePd => SpearText.Get("Early Monopulse PD"),
            RfSeekerGeneration.ConicalScan => SpearText.Get("Conical Scan"),
            _ => SpearText.Get("RF Seeker")
        };

        public static string FormatIrGeneration(IrSeekerGeneration gen) => gen switch
        {
            IrSeekerGeneration.ImagingIirAsuwLand => SpearText.Get("Imaging IIR (ASuW/Land)"),
            IrSeekerGeneration.ThermalContrastAsuw => SpearText.Get("Thermal Contrast (ASuW)"),
            IrSeekerGeneration.DualBandIir => SpearText.Get("Dual-Band IIR"),
            IrSeekerGeneration.AllAspectCooledMwir => SpearText.Get("All-Aspect Cooled MWIR"),
            IrSeekerGeneration.RearAspectCooled => SpearText.Get("Rear-Aspect Cooled IR"),
            _ => SpearText.Get("Rear-Aspect Uncooled IR")
        };

        public static string FormatIrCcmTier(IrFlareCcmTier tier) => tier switch
        {
            IrFlareCcmTier.ImagingFpa => SpearText.Get("Imaging FPA (High Flare Reject)"),
            IrFlareCcmTier.TwoColorRosette => SpearText.Get("Two-Color / Rosette CCM"),
            IrFlareCcmTier.BasicSlope => SpearText.Get("Basic Slope Reject"),
            _ => SpearText.Get("No Flare Rejection")
        };

        public static string FormatChaffResistanceLabel(float chaffRejectionScale)
        {
            if (chaffRejectionScale >= 2.5f) return SpearText.Get("High (Doppler / AESA)");
            if (chaffRejectionScale >= 1.5f) return SpearText.Get("Moderate (PD Discrimination)");
            if (chaffRejectionScale >= 0.9f) return SpearText.Get("Standard (Range / Velocity Gate)");
            return SpearText.Get("Low (Pulse / Wide Gate)");
        }

        public static string FormatCicRole(CicDatalinkRole role, int effectiveTier) => role switch
        {
            CicDatalinkRole.Cooperative => string.Format(SpearText.Get("Cooperative (CEC · Tier {0})"), effectiveTier),
            CicDatalinkRole.AutomatedC2 => string.Format(SpearText.Get("Automated C2 (Tier {0})"), effectiveTier),
            CicDatalinkRole.TrackRelay => string.Format(SpearText.Get("Track Relay (Tier {0})"), effectiveTier),
            CicDatalinkRole.ReceiveOnly => string.Format(SpearText.Get("Receive-Only (Tier {0})"), effectiveTier),
            _ => SpearText.Get("Local CIC Only")
        };

        public static string FormatWeaponDescriptionWithSpearBlock(string? baseDescription, IReadOnlyList<UnitReferenceFact> lines)
            => FormatSectionBlock(baseDescription, WeaponBlockMarker, lines);

        public static string FormatSectionBlock(string? baseDescription, string sectionHeader, IReadOnlyList<UnitReferenceFact> lines)
        {
            string raw = baseDescription ?? string.Empty;
            if (string.IsNullOrWhiteSpace(sectionHeader) || lines == null || lines.Count == 0)
                return raw;

            sectionHeader = SpearText.Get(sectionHeader);
            string escapedHeader = EscapeXml(sectionHeader);
            // Idempotency guard in case a caller ever passes an already-annotated string.
            if (raw.IndexOf(sectionHeader, StringComparison.Ordinal) >= 0 ||
                raw.IndexOf(escapedHeader, StringComparison.Ordinal) >= 0)
                return raw;

            var sb = new StringBuilder(raw.Length + 256);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                sb.Append(raw.TrimEnd());
                sb.Append("<LineBreak/><LineBreak/>");
            }

            sb.Append(escapedHeader);
            for (int i = 0; i < lines.Count; i++)
            {
                string label = SpearText.Get(lines[i].Label);
                string value = lines[i].Value;
                if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(value))
                    continue;
                sb.Append("<LineBreak/>");
                sb.Append(EscapeXml(label.Trim()));
                sb.Append(": ");
                sb.Append(EscapeXml(value.Trim()));
            }

            return sb.ToString();
        }
    }
}
