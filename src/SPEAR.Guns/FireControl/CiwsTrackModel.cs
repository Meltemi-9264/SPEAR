using System;

namespace SPEAR.Guns
{
    internal enum CiwsMountSensingClass
    {
        UnassistedOptical = 0,
        ExternalRadarDirected = 1,
        IntegralDomeClosedLoop = 2
    }

    internal enum CiwsTrackStateKind
    {
        None = 0,
        Cued = 1,
        LocalTrack = 2
    }

    internal enum CiwsTrackSource
    {
        None = 0,
        SharedCue = 1,
        IntegralDome = 2,
        DirectorRadar = 3,
        OwnVisual = 4,
        OwnShipRadar = 5
    }

    internal struct CiwsTrackTransition
    {
        internal bool ResetWalkOn;
        internal bool LocalTrackAnchored;
    }

    /// <summary>
    /// Tracks per-mount cue vs. local fire-control track continuity separately from native
    /// OODA _trackStartTime so fire-control settling never double-charges acquisition delays.
    /// Zero steady-state allocations.
    /// </summary>
    internal sealed class CiwsTrackLedger
    {
        internal object? CurrentTarget;
        internal CiwsTrackStateKind State;
        internal CiwsTrackSource Source;
        internal int ActiveFcMode = -1;
        internal object? ActiveDirector;
        internal double LocalTrackStartTime = double.NaN;
        internal float LastCpaMeters;
        internal bool CanObserveWalkOn;
        internal bool HasLiveOwnTrack;
        internal bool HasLiveSharedCue;

        internal void Clear()
        {
            CurrentTarget = null;
            State = CiwsTrackStateKind.None;
            Source = CiwsTrackSource.None;
            ActiveFcMode = -1;
            ActiveDirector = null;
            LocalTrackStartTime = double.NaN;
            LastCpaMeters = 0f;
            CanObserveWalkOn = false;
            HasLiveOwnTrack = false;
            HasLiveSharedCue = false;
        }

        internal CiwsTrackTransition Update(
            object? target,
            CiwsTrackStateKind newState,
            CiwsTrackSource newSource,
            int fcMode,
            object? activeDirector,
            double now,
            float cpaMeters,
            bool canObserveWalkOn,
            bool hasLiveOwnTrack,
            bool hasLiveSharedCue)
        {
            var result = default(CiwsTrackTransition);
            if (target == null || newState == CiwsTrackStateKind.None)
            {
                bool hadTarget = CurrentTarget != null || State != CiwsTrackStateKind.None;
                Clear();
                result.ResetWalkOn = hadTarget;
                return result;
            }

            bool targetChanged = !ReferenceEquals(CurrentTarget, target);
            bool promotedToLocal = newState == CiwsTrackStateKind.LocalTrack &&
                (State != CiwsTrackStateKind.LocalTrack || targetChanged);
            bool modeOrDirectorChanged = newState == CiwsTrackStateKind.LocalTrack &&
                State == CiwsTrackStateKind.LocalTrack &&
                !targetChanged &&
                (ActiveFcMode != fcMode || !ReferenceEquals(ActiveDirector, activeDirector));

            if (newState == CiwsTrackStateKind.Cued)
            {
                result.ResetWalkOn = targetChanged || State == CiwsTrackStateKind.LocalTrack;
                LocalTrackStartTime = double.NaN;
            }
            else if (promotedToLocal || modeOrDirectorChanged)
            {
                LocalTrackStartTime = now;
                result.LocalTrackAnchored = true;
                result.ResetWalkOn = targetChanged || modeOrDirectorChanged;
            }

            CurrentTarget = target;
            State = newState;
            Source = newSource;
            ActiveFcMode = fcMode;
            ActiveDirector = activeDirector;
            LastCpaMeters = cpaMeters;
            CanObserveWalkOn = canObserveWalkOn;
            HasLiveOwnTrack = hasLiveOwnTrack;
            HasLiveSharedCue = hasLiveSharedCue;
            return result;
        }

        internal float GetEffectiveTrackAge(object? target, double now, float fallbackAge)
        {
            if (target == null || !ReferenceEquals(target, CurrentTarget))
                return fallbackAge;
            if (State == CiwsTrackStateKind.Cued)
                return 0f;
            if (State == CiwsTrackStateKind.LocalTrack && !double.IsNaN(LocalTrackStartTime))
            {
                double elapsed = now - LocalTrackStartTime;
                return elapsed > 0.0 ? (float)elapsed : 0f;
            }
            return fallbackAge;
        }
    }
}
