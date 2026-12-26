using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.Guns
{
    internal sealed class GunFeedRuntime
    {
        internal readonly GunFeedReplenisher Replenisher = new(GunFeedReplenisher.Mk45SecondsPerHoistedRound);
    }

    /// <summary>
    /// Runtime coordinator for verified continuous below-deck lower-hoist replenishment
    /// (unmodified stock MK45 20-round loader drum). Leaves MK75, multi-barrel feeds, and
    /// Workshop overrides on native batch reload behavior.
    /// </summary>
    internal static class GunFeedCoordinator
    {
        private const string Mk45SystemName = "MK45";
        private const int Mk45MaxReady = 20;
        private const int Mk45FireRateRpm = 20;
        private const float Mk45ReloadTimeSeconds = 60f;

        private static ConditionalWeakTable<WeaponSystemGun, GunFeedRuntime> _mounts = new();

        private static readonly AccessTools.FieldRef<WeaponSystem, bool> IsReloading =
            AccessTools.FieldRefAccess<WeaponSystem, bool>("_isReloading");
        private static readonly AccessTools.FieldRef<WeaponSystem, float> RemainingReloadTime =
            AccessTools.FieldRefAccess<WeaponSystem, float>("_remainingReloadTime");

        internal static void VerifyBindings()
        {
            _ = IsReloading;
            _ = RemainingReloadTime;
        }

        internal static void Clear()
        {
            _mounts = new();
        }

        internal static bool QualifiesForContinuousHoist(WeaponSystemGun? gun)
        {
            if (gun is null || gun._baseObject is null || !(gun._baseObject is Vessel))
                return false;
            var vwp = gun._vwp;
            if (vwp is null || vwp._associatedMagazine is null)
                return false;
            if (!string.Equals(vwp._systemName, Mk45SystemName, StringComparison.OrdinalIgnoreCase))
                return false;
            if (vwp._maxAmmoCount != Mk45MaxReady || vwp._fireRatePerMinute != Mk45FireRateRpm)
                return false;
            if (!Mathf.Approximately(vwp._magazineReloadTime, Mk45ReloadTimeSeconds))
                return false;
            if (vwp._sharesReloadWithSystems != null && vwp._sharesReloadWithSystems.Count > 0)
                return false;
            return true;
        }

        internal static void TickReplenishment(WeaponSystemGun? gun)
        {
            if (!QualifiesForContinuousHoist(gun))
                return;

            var mag = gun!._vwp._associatedMagazine;
            if (mag is null)
                return;

            if (!_mounts.TryGetValue(gun, out var rt))
            {
                rt = new GunFeedRuntime();
                _mounts.Add(gun, rt);
            }

            bool available = !GameTime.IsPaused() &&
                !gun.Inoperable.Value &&
                !gun.IsDestroyed &&
                !gun._isOffline &&
                !(gun._baseObject is Submarine sub && !sub.IsFullySurfaced);

            int magTotal = mag.getTotalAmmunitionCount();
            int nextReady = rt.Replenisher.Tick(
                GameTime.missionElapsedTime,
                available,
                gun._sharedLoadedAmmoCount,
                gun._vwp._maxAmmoCount,
                magTotal);

            gun._sharedLoadedAmmoCount = nextReady;
            if (nextReady > 0)
                gun._isEmpty = false;
        }

        internal static bool SuppressBatchReload(WeaponSystem? weapon)
        {
            if (!(weapon is WeaponSystemGun gun) || !QualifiesForContinuousHoist(gun))
                return false;
            var mag = gun._vwp._associatedMagazine;
            return mag is not null && mag.getTotalAmmunitionCount() > 0;
        }

        internal static bool BlockForceReload(WeaponSystem? weapon)
        {
            return weapon is WeaponSystemGun gun && QualifiesForContinuousHoist(gun);
        }

        internal static void OnWeaponLoaded(WeaponSystem? weapon)
        {
            if (!(weapon is WeaponSystemGun gun))
                return;
            if (_mounts.TryGetValue(gun, out var rt))
                rt.Replenisher.Reset();
            if (QualifiesForContinuousHoist(gun))
            {
                IsReloading(gun) = false;
                RemainingReloadTime(gun) = 0f;
            }
        }

        internal static bool TryGetFeedSnapshot(
            WeaponSystemGun? gun,
            out bool continuousHoist,
            out int readyRounds,
            out int magazineTotal)
        {
            continuousHoist = false;
            readyRounds = 0;
            magazineTotal = 0;
            if (gun is null)
                return false;

            continuousHoist = QualifiesForContinuousHoist(gun);
            if (gun._vwp?._associatedMagazine is not null)
            {
                readyRounds = gun._sharedLoadedAmmoCount;
                magazineTotal = gun._vwp._associatedMagazine.getTotalAmmunitionCount();
            }
            else if (gun._ammoForEngage?._ap?._ammunitionFileName is string ammoName &&
                     !string.IsNullOrEmpty(ammoName))
            {
                readyRounds = gun.getLoadedAmmoCount(ammoName);
                magazineTotal = readyRounds;
            }
            return true;
        }
    }
}
