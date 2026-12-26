using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
using SeaPower;
using SPEAR.Game;

namespace SPEAR.Guns
{
    internal static class GunsPlugin
    {
        private const string Owner = "com.spear.seapower.guns";
        private static Harmony? _hooks;
        internal static ManualLogSource? Log;
        internal static bool Active => _hooks != null;

        internal static bool Initialize(ManualLogSource log)
        {
            Log = log;
            try
            {
                if (typeof(WeaponSystemCIWS).Module.ModuleVersionId != new Guid("7da4c45c-2757-44ce-89cf-877006fe8545"))
                    throw new NotSupportedException("Unverified Sea Power assembly");
                CiwsMountState.VerifyBindings();
                DirectorCoordinator.VerifyBindings();
                CiwsTrackCoordinator.VerifyBindings();
                GunFeedCoordinator.VerifyBindings();
                _hooks = PillarHooks.Install("Guns", Owner, typeof(GunsPlugin), log, new List<string>());
                if (_hooks == null) return false;
                WarnIfOverlappingGunControlInstalled(log);
                PillarHooks.ReportActive("Guns", _hooks, log);
                return true;
            }
            catch (Exception ex)
            {
                // Even if Harmony fails while unwinding a broken third-party replacement,
                // no init hook can register a mount until the entire owner has installed.
                _hooks = null;
                try { new Harmony(Owner).UnpatchSelf(); }
                catch (Exception rollback) { log.LogError($"[Guns] Hook removal failed: {rollback}"); }
                log.LogError($"[Guns] Initialization failed: {ex}");
                return false;
            }
        }

        private static void WarnIfOverlappingGunControlInstalled(ManualLogSource log)
        {
            var onUpdate = AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.OnUpdate));
            if (onUpdate == null) return;
            var patchInfo = Harmony.GetPatchInfo(onUpdate);
            if (patchInfo?.Owners == null) return;
            foreach (var owner in patchInfo.Owners)
            {
                if (string.Equals(owner, "com.rgreat.seapower.alternativeweaponscontrol", StringComparison.OrdinalIgnoreCase))
                {
                    log.LogWarning(
                        "[Guns] AlternativeWeaponsControl also patches WeaponSystemGun.OnUpdate and may overwrite naval gunnery " +
                        "solutions and spotting cadence. For SPEAR gun fire-control behavior, disable these overlapping keys in " +
                        "StreamingAssets/user/AlternativeWeaponsControl/AlternativeWeaponsControl.cfg: " +
                        "BigGunsLocalSolution = false, LocalControlKeepsFiring = false, GunOneDirector = false, " +
                        "GunChannelLimit = false, StrictEmconOpticalShare = 0.");
                    return;
                }
            }
        }

        internal static void Shutdown()
        {
            var hooks = _hooks;
            _hooks = null;
            if (hooks == null) return;
            CiwsMountState.Clear();
            DirectorCoordinator.Clear();
            CiwsTrackCoordinator.Clear();
            GunFeedCoordinator.Clear();
            hooks.UnpatchSelf();
            Log = null;
        }
    }
}
