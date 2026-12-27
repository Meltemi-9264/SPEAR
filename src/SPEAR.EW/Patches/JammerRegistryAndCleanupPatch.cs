#nullable disable
using System.Collections.Generic;
using System.Reflection;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class JammerRegistryAndCleanupPatch
    {
        private static readonly AccessTools.FieldRef<object, ObjectBase> RefJamTaskBaseObject =
            CreateJamTaskBaseObjectRef();

        private static AccessTools.FieldRef<object, ObjectBase> CreateJamTaskBaseObjectRef()
        {
            FieldInfo fi = AccessTools.Field(typeof(JamTask), "_baseObject");
            return fi != null ? AccessTools.FieldRefAccess<object, ObjectBase>(fi) : null;
        }

        private sealed class JammerVictimCache
        {
            internal double NextScanTime = -1000.0;
            internal readonly List<ObjectBase> Victims = new List<ObjectBase>(16);
        }

        private const double EcmScanIntervalSec = 0.20;
        private static readonly Dictionary<int, JammerVictimCache> _jammerVictimCaches =
            new Dictionary<int, JammerVictimCache>(32);

        private static void ClearVictimCacheForUnit(ObjectBase unit)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null || _jammerVictimCaches.Count == 0)
                return;
            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null)
                    _jammerVictimCaches.Remove(e.GetHashCode());
            }
        }

        private static void ClearVictimCacheForJammer(SensorSystemECM jammer)
        {
            if (jammer != null && _jammerVictimCaches.Count > 0)
                _jammerVictimCaches.Remove(jammer.GetHashCode());
        }

        [HarmonyPatch(typeof(ObjectsManager), nameof(ObjectsManager.Awake))]
        [HarmonyPostfix]
        private static void BeginMission()
        {
            _jammerVictimCaches.Clear();
            EwPlugin.ResetMission();
        }

        [HarmonyPatch(typeof(SensorSystemECM), "OnUpdate")]
        [HarmonyPostfix]
        private static void SensorSystemEcmOnUpdatePostfix(SensorSystemECM __instance)
        {
            CarrierLaunchStandby.OnAssignment(__instance);
            EwJammerRegistry.SyncJammer(__instance);
            EwMultiPodAndSurgeManager.OnEcmUpdate(__instance);
        }

        [HarmonyPatch(typeof(SensorSystemECM), "OnFixedUpdate")]
        [HarmonyPostfix]
        private static void SensorSystemEcmOnFixedUpdatePostfix(SensorSystemECM __instance)
        {
            if (!EwConfig.EnableMod || __instance == null)
                return;

            if (!__instance.IsOn.Value || __instance.Inoperable.Value || __instance._ecm?._ep == null)
            {
                ClearVictimCacheForJammer(__instance);
                return;
            }

            ECMParameters ep = __instance._ecm._ep;
            if (ep._type == ECMParameters.ECMType.Defensive)
                return;

            ObjectBase owner = __instance._baseObject;
            if (owner == null || owner.IsDestroyed)
            {
                ClearVictimCacheForJammer(__instance);
                return;
            }

            bool grouped = EwUnitStateManager.GetOrCreateEcmMeta(ep).Profile.HasArrayGroup;
            if (!__instance.Jams.Value || EwReceiverModel.InPause(__instance) ||
                !EwMultiPodAndSurgeManager.IsCanonicalArrayGroupJammer(__instance, owner))
            {
                ClearVictimCacheForJammer(__instance);
                return;
            }
            if (!grouped && (!EwConfig.EnableMultiBeamAndSalvoSaturation ||
                !EwMultiPodAndSurgeManager.GetPodAndEscortSummary(owner, out UnitPodAndSurgeState st) ||
                st.PrimaryJammer != __instance || st.ActiveVirtualBeamCount < 2))
            {
                ClearVictimCacheForJammer(__instance);
                return;
            }

            double now = GameTime.missionElapsedTime;
            int jKey = __instance.GetHashCode();
            if (!_jammerVictimCaches.TryGetValue(jKey, out JammerVictimCache victimCache))
            {
                victimCache = new JammerVictimCache();
                _jammerVictimCaches[jKey] = victimCache;
            }
            else if (now < victimCache.NextScanTime && (victimCache.NextScanTime - now) <= EcmScanIntervalSec + 0.5)
            {
                // Vanilla SensorSystemECM.OnFixedUpdate removes `this` from every victim every tick.
                // Replay the cached secondary-beam / array-face victims with zero raycasts or allocations.
                List<ObjectBase> cachedVictims = victimCache.Victims;
                for (int i = 0; i < cachedVictims.Count; i++)
                {
                    ObjectBase v = cachedVictims[i];
                    if (v == null || v.IsDestroyed || v == owner || v._taskforce == owner._taskforce ||
                        v.isSubmerged() || (v is Aircraft vac && !vac._isInFlight) || (v is Helicopter vhelo && !vhelo._isInFlight))
                        continue;
                    if (!v._ECMSystemsTryingToJamMe.Contains(__instance))
                        v._ECMSystemsTryingToJamMe.Add(__instance);
                }
                return;
            }
            victimCache.NextScanTime = now + EcmScanIntervalSec;
            victimCache.Victims.Clear();

            List<ObjectBase> allObjs = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (allObjs == null)
                return;

            UnitSensorCache sensorCache = Singleton<UnitSensorCache>.InstanceExists()
                ? Singleton<UnitSensorCache>.Instance
                : null;


            for (int i = 0; i < allObjs.Count; i++)
            {
                ObjectBase obj = allObjs[i];
                if (obj == null || obj.IsDestroyed || obj == owner || obj._taskforce == owner._taskforce ||
                    obj.isSubmerged() || (obj is Aircraft ac && !ac._isInFlight) || (obj is Helicopter helo && !helo._isInFlight))
                    continue;

                if (obj._obp != null &&
                    (obj._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                     obj._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine)))
                {
                    continue;
                }

                if (obj._ECMSystemsTryingToJamMe.Contains(__instance))
                    continue;

                if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(__instance, owner, obj.transform.position,
                    out var face, out var faceEp, out _, out _)) continue;
                float halfFov = (faceEp._jamConeFov > 1f ? faceEp._jamConeFov : 30f) * .5f;
                Vector3 jamPos = face.SensorPosition;
                float distSq = (obj.transform.position - jamPos).sqrMagnitude;

                float distUnity = Mathf.Sqrt(distSq);
                float horizon = RadarCalculator.getRadarHorizon(
                    jamPos.y, obj.transform.position.y, visual: false, Utils.TerrainAltForHorizon(owner, obj));
                if (distUnity > horizon)
                    continue;

                if (!EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(__instance, owner, obj.transform.position, halfFov, out _, out _))
                    continue;

                LineOfSightResult los = sensorCache != null
                    ? sensorCache.UnitsHaveRadarlLOS(owner, obj, jamPos.y, distUnity)
                    : TerrainUtils.IsLineOfSightBetween(owner, obj, jamPos.y);
                if (los._los && los._isValid)
                {
                    obj._ECMSystemsTryingToJamMe.Add(__instance);
                    victimCache.Victims.Add(obj);
                }
            }
        }

        [HarmonyPatch(typeof(ECM), "ceaseOffensiveJam")]
        [HarmonyPostfix]
        private static void EcmCeaseOffensiveJamPostfix(ECM __instance)
        {
            SensorSystemECM pod = __instance?._parentECMSystem;
            if (pod == null) return;
            // Native cease clears both destinations, but OnUpdate won't refresh Jams while paused.
            if (EwConfig.EnableMod && pod._associatedTarget == null && !pod._geoPositionTargeted && pod.Jams.Value)
                pod.Jams.Value = false;
            ClearVictimCacheForJammer(pod);
            EwUnitStateManager.BumpJammerStateVersion();
            EwMultiPodAndSurgeManager.OnPodCeaseJam(pod);
        }

        [HarmonyPatch(typeof(JamTask), "OnExecute")]
        [HarmonyPostfix]
        private static void JamTaskOnExecutePostfix(object __instance)
        {
            if (__instance == null || RefJamTaskBaseObject == null)
                return;

            ObjectBase unit = RefJamTaskBaseObject(__instance);
            var pods = unit?._obp?._ecmSystems;
            if (pods != null)
            {
                for (int i = 0; i < pods.Count; i++)
                {
                    if (pods[i] != null)
                        CarrierLaunchStandby.OnAssignment(pods[i]);
                }
            }
            EwMultiPodAndSurgeManager.OnJamTaskExecuted(unit);
        }

        [HarmonyPatch(typeof(ObjectBase), "CheckEMCON")]
        [HarmonyPostfix]
        private static void ObjectBaseCheckEmconPostfix(ObjectBase __instance)
        {
            if (!EwConfig.EnableMod || __instance == null || __instance.IsDestroyed)
                return;

            // Keep Emcon=false while a search radar is spinning up after an explicit enable.
            if (__instance.Emcon.Value && EwUnitStateManager.HasPendingSearchRadarEnable(__instance))
                __instance.Emcon.Value = false;

            var ecms = __instance._obp?._ecmSystems;
            if (ecms == null)
                return;

            bool manualPodWake = EwUnitStateManager.HasManualSinglePodWake(__instance);
            bool anyManualPodActive = false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e == null || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null)
                    continue;

                ECMParameters.ECMType t = e._ecm._ep._type;
                if (t != ECMParameters.ECMType.Offensive && t != ECMParameters.ECMType.Universal)
                    continue;

                bool activeJam = EwUnitStateManager.IsSensorEffectivelyOn(e) &&
                    (e.Jams.Value || e._associatedTarget != null || e._geoPositionTargeted);
                bool manualOn = manualPodWake && !CarrierLaunchStandby.Contains(e) &&
                    EwUnitStateManager.IsSensorCommandedOn(e);

                if (manualOn)
                    anyManualPodActive = true;

                if (activeJam || manualOn)
                {
                    if (activeJam && !__instance.IsOffensivelyJamming.Value)
                        __instance.IsOffensivelyJamming.Value = true;
                    if (__instance.Emcon.Value)
                        __instance.Emcon.Value = false;
                }
            }

            if (manualPodWake && !anyManualPodActive)
                EwUnitStateManager.ClearManualSinglePodWake(__instance);
        }

        [HarmonyPatch(typeof(ObjectBase), "OnDestroy")]
        [HarmonyPostfix]
        private static void ObjectBaseOnDestroyPostfix(ObjectBase __instance)
        {
            if (__instance != null)
                DirectionalJammingPatch.OnUnitDestroyed(__instance.UniqueID);
            EwUnitStateManager.BumpJammerStateVersion();
            ClearVictimCacheForUnit(__instance);
            EwJammerRegistry.RemoveForUnit(__instance);
            EwMultiPodAndSurgeManager.OnUnitDestroyed(__instance);
            EwUnitStateManager.OnUnitDestroyed(__instance);
            EwTerminalState.OnUnitDestroyed(__instance);
            EwDatalinkManager.OnUnitDestroyed(__instance);
            EwTriangulationManager.OnUnitDestroyed(__instance);
            EwRacetrackManager.OnUnitDestroyed(__instance);
            EwShotCallerManager.OnUnitDestroyed(__instance);
            EwCounterArmManager.OnUnitDestroyed(__instance);
            EwC2AttackManager.OnUnitDestroyed(__instance);
            EwAutoCrewManager.OnUnitDestroyed(__instance);
            CarrierLaunchStandby.ClearForUnit(__instance);
        }

        [HarmonyPatch(typeof(ObjectBase), "destroyObject")]
        [HarmonyPostfix]
        private static void ObjectBaseDestroyObjectPostfix(ObjectBase __instance)
        {
            if (__instance != null)
                DirectionalJammingPatch.OnUnitDestroyed(__instance.UniqueID);
            EwUnitStateManager.BumpJammerStateVersion();
            ClearVictimCacheForUnit(__instance);
            EwJammerRegistry.RemoveForUnit(__instance);
            EwMultiPodAndSurgeManager.OnUnitDestroyed(__instance);
            EwUnitStateManager.OnUnitDestroyed(__instance);
            EwTerminalState.OnUnitDestroyed(__instance);
            EwDatalinkManager.OnUnitDestroyed(__instance);
            EwTriangulationManager.OnUnitDestroyed(__instance);
            EwRacetrackManager.OnUnitDestroyed(__instance);
            EwShotCallerManager.OnUnitDestroyed(__instance);
            EwCounterArmManager.OnUnitDestroyed(__instance);
            EwC2AttackManager.OnUnitDestroyed(__instance);
            EwAutoCrewManager.OnUnitDestroyed(__instance);
            CarrierLaunchStandby.ClearForUnit(__instance);
        }
    }
}
