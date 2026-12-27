#nullable enable
using System.Collections.Generic;

namespace SPEAR.Core
{
    /// <summary>
    /// Dictionary keyed by a packed (highKey, lowKey) 64-bit integer with secondary index sets
    /// so bulk removal by either key runs in O(degree) instead of scanning the whole table.
    /// Empty index sets are pooled to avoid steady-state GC allocations.
    /// </summary>
    public sealed class CompositeKeyTable<TValue>
    {
        private const int MaxPooledSets = 2048;

        private readonly Dictionary<long, TValue> _entries;
        private readonly Dictionary<int, HashSet<long>> _byLow;
        private readonly Dictionary<int, HashSet<long>>? _byHigh;
        private readonly Stack<HashSet<long>> _setPool;
        private readonly bool _indexHigh;

        public CompositeKeyTable(int capacity = 64, bool indexHighKey = true)
        {
            int cap = capacity > 0 ? capacity : 16;
            _indexHigh = indexHighKey;
            _entries = new Dictionary<long, TValue>(cap);
            _byLow = new Dictionary<int, HashSet<long>>(cap);
            _byHigh = indexHighKey ? new Dictionary<int, HashSet<long>>(cap) : null;
            _setPool = new Stack<HashSet<long>>(16);
        }

        public int Count => _entries.Count;

        public static long Pack(int highKey, int lowKey) => ((long)highKey << 32) | (uint)lowKey;

        public static int UnpackHigh(long key) => (int)(key >> 32);

        public static int UnpackLow(long key) => (int)(uint)key;

        public bool TryGetValue(int highKey, int lowKey, out TValue value)
        {
            return _entries.TryGetValue(Pack(highKey, lowKey), out value!);
        }

        public bool TryGetValue(long key, out TValue value)
        {
            return _entries.TryGetValue(key, out value!);
        }

        public void Set(int highKey, int lowKey, in TValue value)
        {
            long key = Pack(highKey, lowKey);
            int before = _entries.Count;
            _entries[key] = value;
            if (_entries.Count == before)
                return;

            AddIndex(_byLow, lowKey, key);
            if (_indexHigh && _byHigh != null)
                AddIndex(_byHigh, highKey, key);
        }

        public bool Remove(int highKey, int lowKey)
        {
            long key = Pack(highKey, lowKey);
            if (!_entries.Remove(key))
                return false;

            RemoveIndex(_byLow, lowKey, key);
            if (_indexHigh && _byHigh != null)
                RemoveIndex(_byHigh, highKey, key);
            return true;
        }

        public int RemoveByLowKey(int lowKey)
        {
            if (!_byLow.TryGetValue(lowKey, out HashSet<long>? keys))
                return 0;

            _byLow.Remove(lowKey);
            int removed = 0;
            foreach (long key in keys)
            {
                if (_entries.Remove(key))
                    removed++;
                if (_indexHigh && _byHigh != null)
                    RemoveIndex(_byHigh, UnpackHigh(key), key);
            }

            RecycleSet(keys);
            return removed;
        }

        public int RemoveByHighKey(int highKey)
        {
            if (!_indexHigh || _byHigh == null || !_byHigh.TryGetValue(highKey, out HashSet<long>? keys))
                return 0;

            _byHigh.Remove(highKey);
            int removed = 0;
            foreach (long key in keys)
            {
                if (_entries.Remove(key))
                    removed++;
                RemoveIndex(_byLow, UnpackLow(key), key);
            }

            RecycleSet(keys);
            return removed;
        }

        public bool TryGetKeysForLowKey(int lowKey, out HashSet<long>? keys)
        {
            return _byLow.TryGetValue(lowKey, out keys);
        }

        public void Clear()
        {
            foreach (HashSet<long> set in _byLow.Values)
                RecycleSet(set);
            _byLow.Clear();

            if (_byHigh != null)
            {
                foreach (HashSet<long> set in _byHigh.Values)
                    RecycleSet(set);
                _byHigh.Clear();
            }

            _entries.Clear();
        }

        private void AddIndex(Dictionary<int, HashSet<long>> index, int groupKey, long key)
        {
            if (!index.TryGetValue(groupKey, out HashSet<long>? set))
            {
                set = _setPool.Count > 0 ? _setPool.Pop() : new HashSet<long>();
                index[groupKey] = set;
            }
            set.Add(key);
        }

        private void RemoveIndex(Dictionary<int, HashSet<long>> index, int groupKey, long key)
        {
            if (!index.TryGetValue(groupKey, out HashSet<long>? set))
                return;
            set.Remove(key);
            if (set.Count == 0)
            {
                index.Remove(groupKey);
                RecycleSet(set);
            }
        }

        private void RecycleSet(HashSet<long> set)
        {
            set.Clear();
            if (_setPool.Count < MaxPooledSets)
                _setPool.Push(set);
        }
    }
}
