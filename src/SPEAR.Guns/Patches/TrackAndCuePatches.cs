using HarmonyLib;
using SeaPower;

namespace SPEAR.Guns
{
    [HarmonyPatch(typeof(WeaponSystemCIWS), "AquireTarget")]
    internal static class CiwsAcquireTargetPatch
    {
        private static bool Prefix(WeaponSystemCIWS __instance)
        {
            if (!CiwsTrackCoordinator.IsManagedShipCiws(__instance))
                return true;
            CiwsTrackCoordinator.RunAcquireTarget(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), "CheckTarget")]
    internal static class CiwsCheckTargetPatch
    {
        private static bool Prefix(WeaponSystemCIWS __instance)
        {
            if (!CiwsTrackCoordinator.IsManagedShipCiws(__instance))
                return true;
            CiwsTrackCoordinator.RunCheckTarget(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), "HoldsCurrentEngagement")]
    internal static class CiwsHoldsEngagementPatch
    {
        private static bool Prefix(WeaponSystemCIWS __instance, ObjectBase candidate, ref bool __result)
        {
            if (!CiwsTrackCoordinator.IsManagedShipCiws(__instance))
                return true;
            __result = CiwsTrackCoordinator.HoldsCurrentEngagement(__instance, candidate);
            return false;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), "ProcessEngageTask")]
    internal static class CiwsAutoEngageTaskPatch
    {
        private static bool Prefix(WeaponSystemCIWS __instance)
        {
            if (!CiwsTrackCoordinator.IsManagedShipCiws(__instance) || !__instance._autoEngageTask)
                return true;
            return CiwsTrackCoordinator.ProcessAutoEngageTask(__instance);
        }
    }
}
