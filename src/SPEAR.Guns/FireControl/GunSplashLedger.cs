namespace SPEAR.Guns
{
    /// <summary>
    /// Fixed-capacity ring buffer paired 1:1 with WeaponSystemGun._pendingSplashes.
    /// Ensures delayed spotting credit matches the originating target, engagement generation,
    /// and director, and supports single-shot deferral to impact when a round-tracking radar
    /// is lost mid-flight. Zero steady-state allocations.
    /// </summary>
    internal sealed class GunSplashLedger
    {
        internal const int DefaultCapacity = 256;

        private struct Entry
        {
            internal object? Target;
            internal int Generation;
            internal object? SupportingDirector;
            internal bool RoundTracking;
            internal double FireTime;
            internal float FullTof;
            internal bool DeferredToImpact;
        }

        private readonly Entry[] _entries;
        private int _head;
        private int _count;
        private int _generation = 1;

        internal int Generation => _generation;
        internal int Count => _count;
        internal int Capacity => _entries.Length;

        internal GunSplashLedger(int capacity = DefaultCapacity)
        {
            _entries = new Entry[capacity > 0 ? capacity : DefaultCapacity];
        }

        internal void BumpGeneration()
        {
            _generation++;
            if (_generation <= 0)
                _generation = 1;
        }

        internal bool Enqueue(object? target, object? supportingDirector, bool roundTracking)
        {
            return Enqueue(target, supportingDirector, roundTracking, 0.0, 0f);
        }

        /// <summary>
        /// Enqueues splash metadata. Returns true if the ring buffer was full and the oldest
        /// entry was overwritten (caller should trim _pendingSplashes[0] to maintain 1:1 parity).
        /// </summary>
        internal bool Enqueue(
            object? target,
            object? supportingDirector,
            bool roundTracking,
            double fireTime,
            float fullTof)
        {
            bool overwritten = false;
            int idx;
            if (_count == _entries.Length)
            {
                idx = _head;
                _head = (_head + 1) % _entries.Length;
                overwritten = true;
            }
            else
            {
                idx = (_head + _count) % _entries.Length;
                _count++;
            }

            _entries[idx] = new Entry
            {
                Target = target,
                Generation = _generation,
                SupportingDirector = supportingDirector,
                RoundTracking = roundTracking,
                FireTime = fireTime,
                FullTof = fullTof,
                DeferredToImpact = false
            };
            return overwritten;
        }

        internal bool TryPeekMeta(
            object? currentTarget,
            out object? supportingDirector,
            out bool origRoundTracking,
            out double fireTime,
            out float fullTof,
            out bool alreadyDeferred)
        {
            supportingDirector = null;
            origRoundTracking = false;
            fireTime = 0.0;
            fullTof = 0f;
            alreadyDeferred = false;

            if (_count == 0)
                return false;

            Entry entry = _entries[_head];
            if (currentTarget == null || entry.Target == null)
                return false;
            if (!ReferenceEquals(entry.Target, currentTarget) || entry.Generation != _generation)
                return false;

            supportingDirector = entry.SupportingDirector;
            origRoundTracking = entry.RoundTracking;
            fireTime = entry.FireTime;
            fullTof = entry.FullTof;
            alreadyDeferred = entry.DeferredToImpact;
            return true;
        }

        internal void MarkHeadDeferred()
        {
            if (_count == 0)
                return;
            _entries[_head].DeferredToImpact = true;
        }

        internal bool TryDequeueValid(object? currentTarget, out object? supportingDirector, out bool roundTracking)
        {
            supportingDirector = null;
            roundTracking = false;
            if (_count == 0)
                return false;

            Entry entry = _entries[_head];
            _entries[_head] = default;
            _head = (_head + 1) % _entries.Length;
            _count--;

            if (currentTarget == null || entry.Target == null)
                return false;
            if (!ReferenceEquals(entry.Target, currentTarget) || entry.Generation != _generation)
                return false;

            supportingDirector = entry.SupportingDirector;
            roundTracking = entry.RoundTracking;
            return true;
        }

        internal void Clear()
        {
            for (int i = 0; i < _entries.Length; i++)
                _entries[i] = default;
            _head = 0;
            _count = 0;
            BumpGeneration();
        }
    }
}
