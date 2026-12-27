#nullable disable
using System;
using SPEAR.Core;

namespace DynamicEwMod.Physics
{
    internal struct SeekerJamNoiseCacheEntry
    {
        public double EvalTime;
        public int FrequencyCode;
        public int AttackingJammerCount;
        public int ActiveJammerCount;
        public int JammerStateVersion;
        public int IgnoreOwnerUid;
        public float EffJamResistance;
        public bool IgnoreSupportJammers;
        public bool HasSelfScreeningTarget;
        public bool UseCombinedJammers;
        public double SupportNoiseFactor;
        public double SsjNoise;
    }

    /// <summary>
    /// Zero-GC, bounded short-TTL memoization cache for active RF seeker jamming noise totals
    /// keyed by (missileUid, targetUid). Invalidates automatically on TTL expiry, backwards
    /// clock rewind, jammer list/state changes, frequency/ECCM changes, or unit destruction.
    /// </summary>
    internal sealed class SeekerJamNoiseCache
    {
        internal const double DefaultTtlSec = 0.15;
        internal const int DefaultMaxEntries = 4096;

        private readonly CompositeKeyTable<SeekerJamNoiseCacheEntry> _table;
        private readonly double _ttlSec;
        private readonly int _maxEntries;

        internal SeekerJamNoiseCache(
            int initialCapacity = 512,
            double ttlSec = DefaultTtlSec,
            int maxEntries = DefaultMaxEntries)
        {
            _table = new CompositeKeyTable<SeekerJamNoiseCacheEntry>(initialCapacity, indexHighKey: true);
            _ttlSec = ttlSec > 0.0 ? ttlSec : DefaultTtlSec;
            _maxEntries = maxEntries > 0 ? maxEntries : DefaultMaxEntries;
        }

        internal int Count => _table.Count;

        internal bool TryGet(
            int missileUid,
            int targetUid,
            double now,
            int frequencyCode,
            int attackingJammerCount,
            int activeJammerCount,
            int jammerStateVersion,
            int ignoreOwnerUid,
            float effJamResistance,
            bool ignoreSupportJammers,
            bool hasSelfScreeningTarget,
            bool useCombinedJammers,
            out double supportNoiseFactor,
            out double ssjNoise)
        {
            if (_table.TryGetValue(missileUid, targetUid, out SeekerJamNoiseCacheEntry cached)
                && now >= cached.EvalTime
                && (now - cached.EvalTime) < _ttlSec
                && cached.FrequencyCode == frequencyCode
                && cached.AttackingJammerCount == attackingJammerCount
                && cached.ActiveJammerCount == activeJammerCount
                && cached.JammerStateVersion == jammerStateVersion
                && cached.IgnoreOwnerUid == ignoreOwnerUid
                && cached.IgnoreSupportJammers == ignoreSupportJammers
                && cached.HasSelfScreeningTarget == hasSelfScreeningTarget
                && cached.UseCombinedJammers == useCombinedJammers
                && Math.Abs(cached.EffJamResistance - effJamResistance) <= 1e-4f)
            {
                supportNoiseFactor = cached.SupportNoiseFactor;
                ssjNoise = cached.SsjNoise;
                return true;
            }

            supportNoiseFactor = 0.0;
            ssjNoise = 0.0;
            return false;
        }

        internal void Store(
            int missileUid,
            int targetUid,
            double now,
            int frequencyCode,
            int attackingJammerCount,
            int activeJammerCount,
            int jammerStateVersion,
            int ignoreOwnerUid,
            float effJamResistance,
            bool ignoreSupportJammers,
            bool hasSelfScreeningTarget,
            bool useCombinedJammers,
            double supportNoiseFactor,
            double ssjNoise)
        {
            if (_table.Count >= _maxEntries)
                _table.Clear();

            SeekerJamNoiseCacheEntry entry = new SeekerJamNoiseCacheEntry
            {
                EvalTime = now,
                FrequencyCode = frequencyCode,
                AttackingJammerCount = attackingJammerCount,
                ActiveJammerCount = activeJammerCount,
                JammerStateVersion = jammerStateVersion,
                IgnoreOwnerUid = ignoreOwnerUid,
                EffJamResistance = effJamResistance,
                IgnoreSupportJammers = ignoreSupportJammers,
                HasSelfScreeningTarget = hasSelfScreeningTarget,
                UseCombinedJammers = useCombinedJammers,
                SupportNoiseFactor = supportNoiseFactor,
                SsjNoise = ssjNoise
            };
            _table.Set(missileUid, targetUid, in entry);
        }

        internal void RemoveUnit(int unitUid)
        {
            _table.RemoveByHighKey(unitUid);
            _table.RemoveByLowKey(unitUid);
        }

        internal void Clear()
        {
            _table.Clear();
        }
    }
}
