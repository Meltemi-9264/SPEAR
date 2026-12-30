using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace SPEAR.QA
{
    internal static class IrLockProbe
    {
        private const float UnityToNm = 0.036285132f;
        private const float NmToUnity = 27.559496f;
        private const float UnityToMeters = 67.20007f;
        private const float UnityToFeet = 220.47266f;
        private static readonly float[] AspectAnglesDeg = { 0f, 30f, 60f, 90f, 120f, 150f, 180f };

        internal static object Run()
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            if (game == null)
                return new { ok = false, error = "SPEAR.Game assembly not loaded" };

            Type irCfgType = game.GetType("DynamicIrMod.DynamicIrConfig", false);
            Type thermalEngineType = game.GetType("DynamicIrMod.Thermal.TargetThermalEngine", false);
            Type profileCatType = game.GetType("DynamicIrMod.Thermal.ThermalProfileCatalog", false);
            Type irPropPatchType = game.GetType("SPEAR.Seeker.Patches.IrSeekerPropagationPatch", false);
            Type irUiPatchType = game.GetType("SPEAR.Seeker.Patches.IrLockRangeUiPatch", false);
            Type irMathType = game.GetType("SPEAR.Core.IrSeekerPhysicsMath", false);
            Type seekerPluginType = game.GetType("SPEAR.Seeker.SeekerPlugin", false);
            Type uncagedType = game.GetType("SPEAR.Seeker.Patches.IrUncagedLaunchPatch", false);

            MethodInfo evalTarget = thermalEngineType?.GetMethod("EvaluateTarget", ProbeHelpers.AnyFlags);
            MethodInfo getUnitProf = profileCatType?.GetMethod("GetOrCreateUnitProfile", ProbeHelpers.AnyFlags);
            MethodInfo resolveThrust = FindStaticMethodByParamCount(thermalEngineType, "ResolveAircraftThrustPercent", 2);
            MethodInfo isAb = thermalEngineType?.GetMethod("IsAircraftAfterburner", ProbeHelpers.AnyFlags);
            MethodInfo computeAirRange = FindStaticMethodByParamCount(irPropPatchType, "ComputeCalibratedAirSeekerRangeUnity", 3);
            MethodInfo computeAirRangeWithFlags = FindStaticMethodByParamCount(irPropPatchType, "ComputeCalibratedAirSeekerRangeUnity", 5);
            MethodInfo formatIrLockSummary = irMathType?.GetMethod("FormatIrLockSummary", ProbeHelpers.AnyFlags);
            MethodInfo getWeaponSeekerLimit = typeof(ObjectBase).GetMethod("GetWeaponSeekerLimit", ProbeHelpers.AnyFlags);
            Type attackingStateType = typeof(ObjectBase).Assembly.GetType("SeapowerUI.ViewModels.AttackingState", false);
            MethodInfo updateDisplayedRange = attackingStateType?.GetMethod("UpdateDisplayedRange", ProbeHelpers.AnyFlags);
            var uiPatchInfo = updateDisplayedRange != null ? HarmonyLib.Harmony.GetPatchInfo(updateDisplayedRange) : null;
            bool irUiPatchInstalled = false;
            if (uiPatchInfo != null && uiPatchInfo.Postfixes != null)
            {
                for (int i = 0; i < uiPatchInfo.Postfixes.Count; i++)
                {
                    if (uiPatchInfo.Postfixes[i].owner != null && uiPatchInfo.Postfixes[i].owner.Contains("spear.seapower.seeker"))
                    {
                        irUiPatchInstalled = true;
                        break;
                    }
                }
            }
            Type overlayType = game.GetType("DynamicIrMod.UI.DynamicIrOverlay", false);
            object refAim9mObj = overlayType != null ? ProbeHelpers.GetStaticMember(overlayType, "_refAim9m") : null;
            object overlayRefAim9m = refAim9mObj != null
                ? new
                {
                    mwir = ProbeHelpers.GetFloat(refAim9mObj, "MwirWeight"),
                    lwir = ProbeHelpers.GetFloat(refAim9mObj, "LwirWeight"),
                    bgRej = ProbeHelpers.GetFloat(refAim9mObj, "BackgroundRejection"),
                    hotCap = ProbeHelpers.GetFloat(refAim9mObj, "HotCapMultiplier")
                }
                : null;
            PropertyInfo enableDynIrProp = irCfgType?.GetProperty("EnableDynamicIR", ProbeHelpers.AnyFlags);
            PropertyInfo enableSynergyProp = irCfgType?.GetProperty("EnableSeekerSynergy", ProbeHelpers.AnyFlags);
            PropertyInfo enableEnvProp = irCfgType?.GetProperty("EnableEnvironmentalEffects", ProbeHelpers.AnyFlags);

            bool origDynIr = enableDynIrProp != null && (bool)enableDynIrProp.GetValue(null);
            bool origSynergy = enableSynergyProp != null && (bool)enableSynergyProp.GetValue(null);
            bool origEnv = enableEnvProp != null && (bool)enableEnvProp.GetValue(null);

            var aircraft = new List<Aircraft>();
            var allObjects = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (allObjects != null)
            {
                for (int i = 0; i < allObjects.Count; i++)
                {
                    if (allObjects[i] is Aircraft ac && !ac.IsDestroyed)
                        aircraft.Add(ac);
                }
            }

            var unitSummaries = new List<object>();
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft ac = aircraft[i];
                var mc = ac.Motioncontroller;
                float altUnity = ac.transform.position.y;
                float speedMps = ac.UnityVelocityVector.magnitude * UnityToMeters;
                float a = Mathf.Max(280f, Atmosphere.SpeedOfSound(Mathf.Min(Mathf.Max(0f, altUnity * UnityToMeters), 32000f)));
                object prof = getUnitProf?.Invoke(null, new object[] { ac });

                var missiles = new List<object>();
                if (ac._obp?._hardpointWeapons != null)
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var ws in ac._obp._hardpointWeapons)
                    {
                        if (ws == null) continue;
                        var loaded = ProbeHelpers.GetMember(ws, "_loadedAmmunition") as IDictionary;
                        if (loaded == null) continue;
                        foreach (DictionaryEntry entry in loaded)
                        {
                            var ammo = entry.Key as Ammunition;
                            var ap = ammo?._ap;
                            if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                            string id = ap._ammunitionFileName ?? "?";
                            if (!seen.Add(id)) continue;
                            missiles.Add(new
                            {
                                id,
                                guidance = ap._guidanceType.ToString(),
                                irBand = ap.IRBand.ToString(),
                                isRearAspectOnly = ap._isRearAspectOnly,
                                seekerPassiveRangeNm = ap._seekerPassiveRange * UnityToNm,
                                maxLaunchRangeNm = ap._maxLaunchRangeInMiles
                            });
                        }
                    }
                }

                unitSummaries.Add(new
                {
                    uid = ac.UniqueID,
                    iniName = ac._obp?._objectIniName ?? "",
                    displayName = ac.Name?.Value ?? ac.name,
                    telegraphZeroIdx = ac._telegraph,
                    velocityKt = ac._velocityInKnots,
                    unityVelMag = ac.UnityVelocityVector.magnitude,
                    speedMps,
                    mach = speedMps / a,
                    altFt = altUnity * UnityToFeet,
                    engineCount = ac.Ap != null ? ac.Ap._engineCount : 0,
                    maxDryThrustN = ac.Ap != null ? ac.Ap._maxDryThrust : 0f,
                    maxWetThrustN = ac.Ap != null ? ac.Ap._maxWetThrust : 0f,
                    hasAfterburner = ac.Ap != null && ac.Ap._hasAfterburner,
                    mcThrustForceN = mc != null ? mc.ThrustForce : -1f,
                    mcThrustPercent = mc != null ? mc.ThrustPercent : -1f,
                    mcReheatFraction = mc != null ? mc.ReheatFraction : -1f,
                    vidRangeNm = ac._sensorData != null ? ac._sensorData.VisualIdentificationRange * UnityToNm : -1f,
                    profileEngineScale = prof != null ? ProbeHelpers.GetFloat(prof, "EngineScale") : -1f,
                    profileSizeFactor = prof != null ? ProbeHelpers.GetFloat(prof, "SizeFactor") : -1f,
                    profileWetDryRatio = prof != null ? ProbeHelpers.GetFloat(prof, "WetDryRatio") : -1f,
                    profileHasAb = prof != null && ProbeHelpers.GetBool(prof, "HasAfterburner"),
                    profileTier = prof != null ? ProbeHelpers.GetString(prof, "StealthTier") : "",
                    spearResolvedThrustPct = (resolveThrust != null && prof != null) ? (float)resolveThrust.Invoke(null, new object[] { ac, prof }) : -1f,
                    spearIsAfterburner = (isAb != null && prof != null) && (bool)isAb.Invoke(null, new object[] { ac, prof }),
                    missiles
                });
            }

            var pairs = new List<object>();
            for (int i = 0; i < aircraft.Count; i++)
            {
                Aircraft shooter = aircraft[i];
                for (int j = 0; j < aircraft.Count; j++)
                {
                    if (i == j) continue;
                    Aircraft target = aircraft[j];
                    var irAmmos = FindIrMissiles(shooter);
                    foreach (Ammunition ammo in irAmmos)
                    {
                        var ap = ammo._ap;
                        Vector3 shooterPos = shooter.transform.position;
                        Vector3 targetPos = target.transform.position;
                        float liveDistNm = Vector3.Distance(shooterPos, targetPos) * UnityToNm;
                        float liveAspectDeg = Utils.GetShotAspect(shooterPos, target);
                        if (liveAspectDeg > 180f) liveAspectDeg = 360f - liveAspectDeg;

                        float liveSpearLimitNm = -1f;
                        float liveSpearLockRangeNm = -1f;
                        float liveVanillaLimitNm = -1f;
                        string uiPreviewText = "";
                        bool uiPreviewInLock = false;
                        try
                        {
                            if (enableDynIrProp != null) enableDynIrProp.SetValue(null, true);
                            if (getWeaponSeekerLimit != null)
                            {
                                liveSpearLimitNm = (float)getWeaponSeekerLimit.Invoke(
                                    shooter,
                                    new object[] { target, ammo, AmmunitionParameters.GuidanceType.IRHoming }) * UnityToNm;
                            }
                            liveSpearLockRangeNm = SensorUtils.IRSeekerLockRange(ap, target, shooterPos) * UnityToNm;
                            if (computeAirRangeWithFlags != null && formatIrLockSummary != null)
                            {
                                object[] fArgs = { ap, shooterPos, target, null, 0f };
                                float effU = (float)computeAirRangeWithFlags.Invoke(null, fArgs);
                                object[] fmtArgs = { effU * UnityToNm, ap._seekerPassiveRange * UnityToNm, liveDistNm, fArgs[4], fArgs[3], false };
                                uiPreviewText = formatIrLockSummary.Invoke(null, fmtArgs) as string ?? "";
                                uiPreviewInLock = (bool)fmtArgs[5];
                            }

                            if (enableDynIrProp != null) enableDynIrProp.SetValue(null, false);
                            liveVanillaLimitNm = SensorUtils.IRSeekerLockRange(ap, target, shooterPos) * UnityToNm;
                        }
                        finally
                        {
                            if (enableDynIrProp != null) enableDynIrProp.SetValue(null, origDynIr);
                        }

                        var sweep = new List<object>();
                        Vector3 tgtFwd = target.transform.forward;
                        tgtFwd.y = 0f;
                        if (tgtFwd.sqrMagnitude < 1e-5f) tgtFwd = Vector3.forward;
                        tgtFwd.Normalize();
                        Vector3 tgtRight = Vector3.Cross(Vector3.up, tgtFwd).normalized;

                        for (int k = 0; k < AspectAnglesDeg.Length; k++)
                        {
                            float asp = AspectAnglesDeg[k];
                            float rad = asp * Mathf.Deg2Rad;
                            // aspect 0 = dead ahead (along target.forward), 90 = beam/right, 180 = dead behind
                            Vector3 dir = tgtFwd * Mathf.Cos(rad) + tgtRight * Mathf.Sin(rad);
                            Vector3 obsPos = targetPos + dir * (5f * NmToUnity);
                            float actualAsp = Utils.GetShotAspect(obsPos, target);
                            if (actualAsp > 180f) actualAsp = 360f - actualAsp;

                            float spearNm = -1f;
                            float spearLockRangeHookNm = -1f;
                            float mwir = -1f;
                            float lwir = -1f;
                            float spearScale = -1f;
                            float vanillaNm = -1f;
                            float vanillaScale = -1f;
                            try
                            {
                                if (enableDynIrProp != null) enableDynIrProp.SetValue(null, true);
                                if (computeAirRange != null)
                                    spearNm = (float)computeAirRange.Invoke(null, new object[] { ap, obsPos, target }) * UnityToNm;
                                spearLockRangeHookNm = SensorUtils.IRSeekerLockRange(ap, target, obsPos) * UnityToNm;
                                if (evalTarget != null)
                                {
                                    object bd = evalTarget.Invoke(null, new object[] { target, obsPos });
                                    if (bd != null)
                                    {
                                        mwir = ProbeHelpers.GetFloat(bd, "MwirIntensity");
                                        lwir = ProbeHelpers.GetFloat(bd, "LwirIntensity");
                                        spearScale = ProbeHelpers.GetFloat(bd, "SeekerScaling");
                                    }
                                }

                                // Temporarily turn DynamicIR off so IRSeekerLockRange yields to vanilla for A/B comparison
                                if (enableDynIrProp != null) enableDynIrProp.SetValue(null, false);
                                vanillaNm = SensorUtils.IRSeekerLockRange(ap, target, obsPos) * UnityToNm;
                                vanillaScale = SensorUtils.CalculateIRScalingFactor(target, obsPos, ap.IRBand);
                            }
                            finally
                            {
                                if (enableDynIrProp != null) enableDynIrProp.SetValue(null, origDynIr);
                            }

                            sweep.Add(new
                            {
                                requestedAspectDeg = asp,
                                actualAspectDeg = actualAsp,
                                vanillaStableNm = vanillaNm,
                                vanillaStableScale = vanillaScale,
                                spearNm,
                                spearLockRangeHookNm,
                                spearMwir = mwir,
                                spearLwir = lwir,
                                spearSeekerScaling = spearScale
                            });
                        }

                        pairs.Add(new
                        {
                            shooter = shooter._obp?._objectIniName ?? shooter.name,
                            target = target._obp?._objectIniName ?? target.name,
                            ammo = ap._ammunitionFileName ?? "?",
                            irBand = ap.IRBand.ToString(),
                            baseSeekerNm = ap._seekerPassiveRange * UnityToNm,
                            maxLaunchNm = ap._maxLaunchRangeInMiles,
                            liveDistNm,
                            liveAspectDeg,
                            liveSpearLimitNm,
                            liveSpearLockRangeNm,
                            liveVanillaLimitNm,
                            uiPreviewText,
                            uiPreviewInLock,
                            sweep
                        });
                    }
                }
            }

            return new
            {
                ok = true,
                missionTime = GameTime.missionElapsedTime,
                envClouds = Singleton<SeaPower.Environment>.Instance?.CloudsCoverage ?? "",
                envTime = Singleton<DynamicSky>.Instance != null ? Singleton<DynamicSky>.Instance.getSunlightIntensity() : -1f,
                enableDynamicIR = origDynIr,
                enableSeekerSynergy = origSynergy,
                enableEnvironmentalEffects = origEnv,
                seekerActive = seekerPluginType != null && ProbeHelpers.GetStaticBool(seekerPluginType, "IsActive"),
                seekerYieldIrHooks = seekerPluginType != null && ProbeHelpers.GetStaticBool(seekerPluginType, "YieldIrHooks"),
                uncagedBypassCount = uncagedType != null ? ProbeHelpers.GetStaticInt(uncagedType, "BypassCount") : -1,
                uncagedPassthroughCount = uncagedType != null ? ProbeHelpers.GetStaticInt(uncagedType, "PassthroughCount") : -1,
                uncagedLastGate = uncagedType != null ? ProbeHelpers.GetStaticMember(uncagedType, "LastGateSummary")?.ToString() : "",
                irUiPatchInstalled,
                irUiHoverCount = irUiPatchType != null ? ProbeHelpers.GetStaticInt(irUiPatchType, "HoverUpdateCount") : -1,
                irUiLastLine = irUiPatchType != null ? ProbeHelpers.GetStaticMember(irUiPatchType, "LastFormattedLine")?.ToString() : "",
                overlayRefAim9m,
                units = unitSummaries,
                pairs
            };
        }

        internal static object SetTelegraph(SetTelegraphPayload payload)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(payload.UnitId, payload.UnitName, "target");
            if (!(unit is Aircraft ac))
                throw new InvalidOperationException($"Unit '{unit.name}' is not an Aircraft.");
            // Aircraft.setTelegraph is 1-indexed (1=Landing, 2=Loiter, 3=Cruise, 4=MaxDry, 5=Afterburner)
            int oneIndexed = Mathf.Clamp(payload.TelegraphZeroIdx + 1, 1, 5);
            ac.setTelegraph(oneIndexed);
            return new
            {
                ok = true,
                unit = ac._obp?._objectIniName ?? ac.name,
                requestedZeroIdx = payload.TelegraphZeroIdx,
                actualZeroIdx = ac._telegraph
            };
        }

        private static MethodInfo FindStaticMethodByParamCount(Type type, string name, int paramCount)
        {
            if (type == null) return null;
            MethodInfo[] methods = type.GetMethods(ProbeHelpers.AnyFlags);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == name && methods[i].GetParameters().Length == paramCount)
                    return methods[i];
            }
            return null;
        }

        private static List<Ammunition> FindIrMissiles(Aircraft shooter)
        {
            var list = new List<Ammunition>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (shooter?._obp?._hardpointWeapons == null) return list;

            foreach (var ws in shooter._obp._hardpointWeapons)
            {
                if (ws == null) continue;
                var loaded = ProbeHelpers.GetMember(ws, "_loadedAmmunition") as IDictionary;
                if (loaded == null) continue;
                foreach (DictionaryEntry entry in loaded)
                {
                    var ammo = entry.Key as Ammunition;
                    var ap = ammo?._ap;
                    if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                    if (ap._guidanceType != AmmunitionParameters.GuidanceType.IRHoming) continue;
                    string id = ap._ammunitionFileName ?? "";
                    if (seen.Add(id))
                        list.Add(ammo);
                }
            }
            return list;
        }
    }

    internal sealed class SetTelegraphPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public int TelegraphZeroIdx { get; set; }
    }
}
