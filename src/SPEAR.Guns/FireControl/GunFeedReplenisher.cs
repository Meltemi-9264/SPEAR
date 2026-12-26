using System;

namespace SPEAR.Guns
{
    /// <summary>
    /// Pure continuous below-deck lower-hoist replenishment model for verified manned
    /// autoloaders (stock MK45: 20-round loader drum, 16.0 rpm / 3.75 s per round hoist).
    /// Zero Unity dependencies, zero steady-state allocations.
    /// </summary>
    internal sealed class GunFeedReplenisher
    {
        internal const float Mk45SustainedHoistRpm = 16f;
        internal const double Mk45SecondsPerHoistedRound = 60.0 / Mk45SustainedHoistRpm; // 3.75 s

        private readonly double _secondsPerRound;
        private double _lastTime;
        private double _accumulator;
        private bool _hasLastTime;

        internal double AccumulatorSeconds => _accumulator;

        internal GunFeedReplenisher(double secondsPerRound = Mk45SecondsPerHoistedRound)
        {
            _secondsPerRound = secondsPerRound > 0.0 && !double.IsNaN(secondsPerRound) && !double.IsInfinity(secondsPerRound)
                ? secondsPerRound
                : Mk45SecondsPerHoistedRound;
        }

        internal void Reset()
        {
            _lastTime = 0.0;
            _accumulator = 0.0;
            _hasLastTime = false;
        }

        internal int Tick(
            double missionTime,
            bool available,
            int currentReady,
            int maxReady,
            int magazineTotal)
        {
            int cap = Math.Min(maxReady, magazineTotal);
            if (cap < 0)
                cap = 0;

            int ready = currentReady;
            if (ready < 0)
                ready = 0;
            if (ready > cap)
                ready = cap;

            if (!available || double.IsNaN(missionTime) || double.IsInfinity(missionTime) || cap <= 0)
            {
                _hasLastTime = false;
                _accumulator = 0.0;
                return ready;
            }

            if (ready >= cap)
            {
                _lastTime = missionTime;
                _hasLastTime = true;
                _accumulator = 0.0;
                return cap;
            }

            if (!_hasLastTime || missionTime < _lastTime)
            {
                _lastTime = missionTime;
                _hasLastTime = true;
                return ready;
            }

            double dt = missionTime - _lastTime;
            _lastTime = missionTime;
            if (dt <= 0.0)
                return ready;

            _accumulator += dt;
            int added = (int)Math.Floor(_accumulator / _secondsPerRound);
            if (added > 0)
            {
                ready += added;
                if (ready >= cap)
                {
                    ready = cap;
                    _accumulator = 0.0;
                }
                else
                {
                    _accumulator -= added * _secondsPerRound;
                }
            }

            return ready;
        }
    }
}
