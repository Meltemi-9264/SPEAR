#nullable disable
using System.Collections.Generic;
using SeaPower;

namespace DynamicEwMod.State
{
    internal static class EwJammerRegistry
    {
        private static readonly List<SensorSystemECM> _activeJammers = new List<SensorSystemECM>(64);
        private static readonly HashSet<SensorSystemECM> _activeSet = new HashSet<SensorSystemECM>();

        internal static void ResetMission()
        {
            _activeSet.Clear();
            _activeJammers.Clear();
            EwUnitStateManager.BumpJammerStateVersion();
        }

        internal static List<SensorSystemECM> ActiveJammers => _activeJammers;

        internal static void SyncJammer(SensorSystemECM ecm)
        {
            if (ecm == null)
                return;

            bool shouldBeActive =
                EwUnitStateManager.IsJammerRadiatingNoise(ecm) &&
                ecm._mountObject != null &&
                ecm._baseObject != null &&
                !ecm._baseObject.IsDestroyed;

            if (shouldBeActive)
            {
                if (_activeSet.Add(ecm))
                {
                    _activeJammers.Add(ecm);
                    EwUnitStateManager.BumpJammerStateVersion();
                }
            }
            else
            {
                if (_activeSet.Remove(ecm))
                {
                    _activeJammers.Remove(ecm);
                    EwUnitStateManager.BumpJammerStateVersion();
                }
            }
        }

        internal static void RemoveForUnit(ObjectBase unit)
        {
            if (unit == null)
                return;

            bool removedAny = false;
            for (int i = _activeJammers.Count - 1; i >= 0; i--)
            {
                SensorSystemECM ecm = _activeJammers[i];
                if (ecm == null || ecm._baseObject == unit || ecm.IsDestroyed)
                {
                    _activeSet.Remove(ecm);
                    _activeJammers.RemoveAt(i);
                    removedAny = true;
                }
            }
            if (removedAny)
                EwUnitStateManager.BumpJammerStateVersion();
        }
    }
}
