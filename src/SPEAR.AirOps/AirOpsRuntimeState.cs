#nullable disable
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps
{
    internal sealed class AirOpsStrikeTag
    {
        public bool IsScripted;
        public bool IsAtoPlanned;
        public bool RequiresTanker;
        public int RequestedSeadAircraft;
        public string LastPlanReason = string.Empty;

        public int PackageId;
        public bool IsPackageLead;
        public AirOpsPackageElementKind ElementKind = AirOpsPackageElementKind.MainStrike;
        public int AssignedBearingOffsetDeg;
        public bool HasAssignedBearingOffset;
        public bool NeedsOutboundRefuelLeg;
        public double LockedTotSec;
        public double ScheduledPushTimeSec;
        public double ScheduledDeckReleaseSec;
        public double MaxHoldDeadlineSec;
        public bool DeckReleased;
        public AirOpsSamThreatTier PlannedSamTier;
        public bool RequiredSupportFailed;
        public int RequestedJamAircraft;
        public bool IsMultiAxisPackage;
        public int AssignedTankerUid;
        public bool OutboundRefuelCompleted;
        public float PlannedWeaponFlightSec;
        public float PlannedStandoffNm;
        public float PlannedCruiseSpeedKt;
        public string PreferredLoadoutName = string.Empty;
        public int PlannedMainWingCount = 1;
    }

    internal sealed class AtoPackageState
    {
        public int PackageId;
        public int TaskforceId;
        public double LockedTotSec;
        public double CreatedTimeSec;
        public AirOpsSamThreatTier SamTier;
        public readonly List<int> MainWingStrikeIds = new List<int>(4);
        public readonly List<int> SupportStrikeIds = new List<int>(4);
        public readonly List<int> TargetClusterUids = new List<int>(8);
        public readonly HashSet<int> FinishedStrikeIds = new HashSet<int>();
        public int ForwardTankerUid;
        public bool UsedLoneTankerForward;
        public int EwAxisCount;
        public int DeckAbortCount;
        public int MarshalBailoutCount;
    }

    internal sealed class AirbaseAirOpsState
    {
        public int AirbaseUid;
        public string AirbaseName = string.Empty;
        public bool Initialized;
        public int Alert5Quota;
        public int ReadyAlert5Count;
        public readonly List<double> ReplenishReadyTimes = new List<double>(4);
        public int DesiredCapCount;
        public int ActiveStrikeCount;
        public int ScrubCount;
        public string LastScrubReason = string.Empty;
        public double LastScrubTime = -1.0;
        public string LastStrikeKind = string.Empty;
        public double LastTankerRequestTime = -9999.0;
        public double LastCapPostureUpdateTime = -9999.0;
        public double LastEvaluatedTime = -1.0;
    }

    internal struct PairedSectionMember
    {
        public int LeadUid;
        public StationRole Role;
        public float BaseBearingDeg;
        public float BaseRangeUnity;
        public float AltUnity;
        public bool RotatesWithLeader;
    }

    /// <summary>
    /// Tracks per-airbase Alert-5 reserves, replenishment timers, scrub diagnostics,
    /// scripted/ATO strike tags, and paired 2-ship CAP/Intercept spawn assignments.
    /// Cleared on scene unload and mission clock rewind.
    /// </summary>
    internal static class AirOpsRuntimeState
    {
        private static readonly Dictionary<int, AirbaseAirOpsState> _airbases = new Dictionary<int, AirbaseAirOpsState>(16);
        private static readonly ConditionalWeakTable<AirStrike, AirOpsStrikeTag> _strikeTags = new ConditionalWeakTable<AirStrike, AirOpsStrikeTag>();
        private static readonly Dictionary<int, AirOpsStrikeTag> _strikeTagsById = new Dictionary<int, AirOpsStrikeTag>(32);
        private static readonly Dictionary<int, AirStrike> _strikesById = new Dictionary<int, AirStrike>(32);
        private static readonly Dictionary<int, AtoPackageState> _packages = new Dictionary<int, AtoPackageState>(16);
        private static int _nextPackageId = 1;
        private static readonly Dictionary<Taskforce, int> _taskforceIds = new Dictionary<Taskforce, int>(8, ReferenceEqualityComparer<Taskforce>.Instance);
        private static int _nextTaskforceId = 1;
        private static readonly Dictionary<int, List<PendingLaunchTask>> _heldTasksByStrikeId = new Dictionary<int, List<PendingLaunchTask>>(16);
        private static readonly Dictionary<int, List<int>> _heldStrikeIdsByAirbaseUid = new Dictionary<int, List<int>>(16);
        private static readonly Dictionary<long, double> _clusterFirstSeenTimes = new Dictionary<long, double>(64);
        private static readonly Dictionary<int, PairedSectionMember> _pairedByUnitUid = new Dictionary<int, PairedSectionMember>(32);
        private static readonly ConditionalWeakTable<LaunchTaskParameters, PairedSectionMemberBox> _pairedByLtp =
            new ConditionalWeakTable<LaunchTaskParameters, PairedSectionMemberBox>();
        private static double _lastMissionTime = -1.0;
        internal static bool NeedsSaveLoadReset = true;

        private sealed class PairedSectionMemberBox
        {
            public PairedSectionMember Info;
        }

        private sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly ReferenceEqualityComparer<T> Instance = new ReferenceEqualityComparer<T>();
            public bool Equals(T x, T y) => ReferenceEquals(x, y);
            public int GetHashCode(T obj) => obj == null ? 0 : RuntimeHelpers.GetHashCode(obj);
        }

        internal static void Reset()
        {
            _airbases.Clear();
            _strikeTagsById.Clear();
            _strikesById.Clear();
            _packages.Clear();
            _nextPackageId = 1;
            _taskforceIds.Clear();
            _nextTaskforceId = 1;
            _heldTasksByStrikeId.Clear();
            _heldStrikeIdsByAirbaseUid.Clear();
            _clusterFirstSeenTimes.Clear();
            _pairedByUnitUid.Clear();
            _lastMissionTime = -1.0;
            NeedsSaveLoadReset = true;
        }

        internal static void SyncMissionClockWithoutReset(double now)
        {
            _lastMissionTime = now;
        }

        internal static bool HasValidStrikeId(AirStrike strike)
        {
            // Globals._airStrikeUID starts at 0 in Sea Power, while uninitialized new AirStrike() instances
            // also have default _id == 0 (even when callers set _ownTaskforce before init()). StateMachine is
            // only constructed inside init()/LoadStateFromFile() right after _id is assigned.
            return strike != null && strike._id >= 0 && strike.StateMachine != null;
        }

        internal static void RegisterInitializedStrike(AirStrike strike)
        {
            if (!HasValidStrikeId(strike))
                return;

            _strikesById[strike._id] = strike;
            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag) && tag != null)
                _strikeTagsById[strike._id] = tag;
        }

        internal static int GetTaskforceId(Taskforce tf)
        {
            if (tf == null)
                return 0;

            if (!_taskforceIds.TryGetValue(tf, out int id))
            {
                id = _nextTaskforceId++;
                _taskforceIds[tf] = id;
            }
            return id;
        }

        internal static double RecordOrGetClusterFirstSeenTime(int tfId, int clusterKey, double now)
        {
            CheckClockReset(now);
            long key = ((long)tfId << 32) | (uint)clusterKey;
            if (_clusterFirstSeenTimes.TryGetValue(key, out double firstSeen))
                return firstSeen;

            _clusterFirstSeenTimes[key] = now;
            return now;
        }

        internal static void CheckClockReset(double now)
        {
            if (now < _lastMissionTime)
                Reset();
            _lastMissionTime = now;
        }

        internal static AirbaseAirOpsState GetOrCreateAirbaseState(ObjectBase airbase, double now)
        {
            CheckClockReset(now);
            if (airbase == null)
                return null;

            int uid = airbase.UniqueID;
            if (!_airbases.TryGetValue(uid, out AirbaseAirOpsState state))
            {
                state = new AirbaseAirOpsState
                {
                    AirbaseUid = uid,
                    AirbaseName = airbase.DisplayNameFull ?? airbase.name ?? uid.ToString(CultureInfo.InvariantCulture)
                };
                _airbases[uid] = state;
            }
            return state;
        }

        internal static void TickAlert5Replenishment(AirbaseAirOpsState state, double now, int totalFighters, int availableDeckFighters)
        {
            if (state == null)
                return;

            int quota = AirOpsCapAndAlertMath.ComputeAlert5Quota(totalFighters, availableDeckFighters);
            state.Alert5Quota = quota;

            if (!state.Initialized)
            {
                state.Initialized = true;
                state.ReadyAlert5Count = quota;
                state.ReplenishReadyTimes.Clear();
                return;
            }

            for (int i = state.ReplenishReadyTimes.Count - 1; i >= 0; i--)
            {
                if (now >= state.ReplenishReadyTimes[i])
                {
                    state.ReplenishReadyTimes.RemoveAt(i);
                    if (state.ReadyAlert5Count < state.Alert5Quota)
                        state.ReadyAlert5Count++;
                }
            }

            // Never claim more Alert-5 ready fighters than physically available on deck or above quota.
            int cap = quota < availableDeckFighters ? quota : availableDeckFighters;
            if (state.ReadyAlert5Count > cap)
                state.ReadyAlert5Count = cap < 0 ? 0 : cap;

            // Keep pending replenishment queue aligned if quota grew or dropped.
            while (state.ReadyAlert5Count + state.ReplenishReadyTimes.Count > state.Alert5Quota && state.ReplenishReadyTimes.Count > 0)
            {
                state.ReplenishReadyTimes.RemoveAt(state.ReplenishReadyTimes.Count - 1);
            }
        }

        internal static int ConsumeAlert5ForScramble(AirbaseAirOpsState state, int requestedCount, double now, float timingsMultiplier)
        {
            if (state == null || requestedCount <= 0 || state.ReadyAlert5Count <= 0)
                return 0;

            int consumed = requestedCount <= state.ReadyAlert5Count ? requestedCount : state.ReadyAlert5Count;
            state.ReadyAlert5Count -= consumed;

            float replenishDelay = AirOpsCapAndAlertMath.ComputeAlert5ReplenishSec(
                AirOpsCapAndAlertMath.DefaultAlert5ReplenishSec, timingsMultiplier);
            double readyAt = now + replenishDelay;
            for (int i = 0; i < consumed; i++)
                state.ReplenishReadyTimes.Add(readyAt);

            return consumed;
        }

        internal static void RecordScrub(ObjectBase airbase, double now, string reason)
        {
            AirbaseAirOpsState state = GetOrCreateAirbaseState(airbase, now);
            if (state == null)
                return;
            state.ScrubCount++;
            state.LastScrubReason = reason ?? string.Empty;
            state.LastScrubTime = now;
        }

        internal static void RecordPlannedStrike(ObjectBase airbase, double now, AirOpsStrikeKind kind, string reason)
        {
            AirbaseAirOpsState state = GetOrCreateAirbaseState(airbase, now);
            if (state == null)
                return;
            state.ActiveStrikeCount++;
            state.LastStrikeKind = kind.ToString();
            if (!string.IsNullOrEmpty(reason))
                state.LastScrubReason = string.Empty;
        }

        internal static AirOpsStrikeTag GetOrCreateStrikeTag(AirStrike strike)
        {
            if (strike == null)
                return null;

            if (!_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag))
            {
                if (HasValidStrikeId(strike) && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId))
                {
                    tag = byId;
                }
                else
                {
                    tag = new AirOpsStrikeTag();
                }
                _strikeTags.Add(strike, tag);
            }
            if (HasValidStrikeId(strike))
            {
                _strikeTagsById[strike._id] = tag;
                _strikesById[strike._id] = strike;
            }
            return tag;
        }

        internal static bool TryGetStrikeById(int strikeId, out AirStrike strike)
        {
            if (strikeId >= 0 && _strikesById.TryGetValue(strikeId, out strike) && strike != null)
                return true;

            strike = null;
            return false;
        }

        internal static AtoPackageState CreatePackage(
            int taskforceId,
            double lockedTotSec,
            double createdTimeSec,
            AirOpsSamThreatTier samTier,
            IList<int> targetClusterUids = null)
        {
            int packageId = _nextPackageId++;
            var pkg = new AtoPackageState
            {
                PackageId = packageId,
                TaskforceId = taskforceId,
                LockedTotSec = lockedTotSec,
                CreatedTimeSec = createdTimeSec,
                SamTier = samTier
            };
            if (targetClusterUids != null)
            {
                for (int i = 0; i < targetClusterUids.Count; i++)
                {
                    int uid = targetClusterUids[i];
                    if (uid > 0 && !ListContainsInt(pkg.TargetClusterUids, uid))
                        pkg.TargetClusterUids.Add(uid);
                }
            }
            _packages[packageId] = pkg;
            return pkg;
        }

        internal static AtoPackageState GetOrCreatePackageFromReload(
            int packageId,
            int taskforceId,
            double lockedTotSec,
            double createdTimeSec,
            AirOpsSamThreatTier samTier)
        {
            if (packageId <= 0)
                return null;

            if (packageId >= _nextPackageId)
                _nextPackageId = packageId + 1;

            if (_packages.TryGetValue(packageId, out AtoPackageState existing))
            {
                if (existing.TaskforceId == 0 && taskforceId != 0)
                    existing.TaskforceId = taskforceId;
                if (existing.LockedTotSec <= 0.0 && lockedTotSec > 0.0)
                    existing.LockedTotSec = lockedTotSec;
                if (samTier > existing.SamTier)
                    existing.SamTier = samTier;
                return existing;
            }

            var pkg = new AtoPackageState
            {
                PackageId = packageId,
                TaskforceId = taskforceId,
                LockedTotSec = lockedTotSec,
                CreatedTimeSec = createdTimeSec,
                SamTier = samTier
            };
            _packages[packageId] = pkg;
            return pkg;
        }

        internal static bool TryGetPackage(int packageId, out AtoPackageState pkg)
        {
            if (packageId <= 0)
            {
                pkg = null;
                return false;
            }
            return _packages.TryGetValue(packageId, out pkg);
        }

        internal static bool TryGetPackageForStrike(AirStrike strike, out AtoPackageState pkg)
        {
            pkg = null;
            if (strike == null)
                return false;

            AirOpsStrikeTag tag = TryFindStrikeTag(strike);
            if (tag == null || tag.PackageId <= 0)
                return false;

            return TryGetPackage(tag.PackageId, out pkg);
        }

        internal static void AttachStrikeToPackage(
            AtoPackageState pkg,
            AirStrike strike,
            AirOpsPackageElementKind elementKind,
            bool isPackageLead)
        {
            if (pkg == null || strike == null)
                return;

            AirOpsStrikeTag tag = GetOrCreateStrikeTag(strike);
            if (tag == null)
                return;

            tag.PackageId = pkg.PackageId;
            tag.ElementKind = elementKind;
            tag.IsPackageLead = isPackageLead;
            if (pkg.LockedTotSec > 0.0)
                tag.LockedTotSec = pkg.LockedTotSec;
            if (tag.PlannedSamTier < pkg.SamTier)
                tag.PlannedSamTier = pkg.SamTier;

            if (HasValidStrikeId(strike))
            {
                bool isMainWing = !strike._isSupportingAirstrike &&
                                  (elementKind == AirOpsPackageElementKind.MainStrike || isPackageLead);
                List<int> targetList = isMainWing ? pkg.MainWingStrikeIds : pkg.SupportStrikeIds;
                List<int> otherList = isMainWing ? pkg.SupportStrikeIds : pkg.MainWingStrikeIds;
                otherList.Remove(strike._id);
                if (!ListContainsInt(targetList, strike._id))
                    targetList.Add(strike._id);
            }

            if (strike._initialTargets != null)
            {
                for (int i = 0; i < strike._initialTargets.Count; i++)
                {
                    ObjectBase tgt = strike._initialTargets[i];
                    if (tgt != null && tgt.UniqueID > 0 && !ListContainsInt(pkg.TargetClusterUids, tgt.UniqueID))
                        pkg.TargetClusterUids.Add(tgt.UniqueID);
                }
            }
        }

        internal static bool HasOtherActiveSiblingWing(AirStrike finishingStrike)
        {
            if (finishingStrike == null)
                return false;

            if (!TryGetPackageForStrike(finishingStrike, out AtoPackageState pkg) || pkg == null)
                return false;

            bool finishingHasValidId = HasValidStrikeId(finishingStrike);
            for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
            {
                int id = pkg.MainWingStrikeIds[i];
                if (finishingHasValidId && id == finishingStrike._id)
                    continue;
                if (IsStrikeActiveInPackage(pkg, id))
                    return true;
            }
            return false;
        }

        internal static void NotifyWingFinished(AirStrike strike)
        {
            if (strike == null)
                return;

            if (HasValidStrikeId(strike))
            {
                _strikesById[strike._id] = strike;
                AbortDeckHeldTasks(strike._id, null);
                if (TryGetPackageForStrike(strike, out AtoPackageState pkg) && pkg != null)
                    pkg.FinishedStrikeIds.Add(strike._id);
            }
        }

        internal static void RegisterDeckHeldTask(int strikeId, PendingLaunchTask task)
        {
            if (strikeId < 0 || task == null)
                return;

            if (!_heldTasksByStrikeId.TryGetValue(strikeId, out List<PendingLaunchTask> tasks))
            {
                tasks = new List<PendingLaunchTask>(4);
                _heldTasksByStrikeId[strikeId] = tasks;
            }

            bool exists = false;
            for (int i = 0; i < tasks.Count; i++)
            {
                if (ReferenceEquals(tasks[i], task))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists)
                tasks.Add(task);

            ObjectBase airbase = task._flightDeck?._baseObject;
            if (airbase != null)
            {
                int abUid = airbase.UniqueID;
                if (!_heldStrikeIdsByAirbaseUid.TryGetValue(abUid, out List<int> strikeIds))
                {
                    strikeIds = new List<int>(4);
                    _heldStrikeIdsByAirbaseUid[abUid] = strikeIds;
                }
                if (!ListContainsInt(strikeIds, strikeId))
                    strikeIds.Add(strikeId);
            }
        }

        internal static bool HasDeckHeldTasks(int strikeId)
        {
            return strikeId >= 0 && _heldTasksByStrikeId.TryGetValue(strikeId, out List<PendingLaunchTask> tasks) && tasks.Count > 0;
        }

        internal static bool TryGetDeckHeldTasks(int strikeId, out List<PendingLaunchTask> tasks)
        {
            if (strikeId >= 0 && _heldTasksByStrikeId.TryGetValue(strikeId, out tasks) && tasks.Count > 0)
                return true;

            tasks = null;
            return false;
        }

        internal static bool TryGetDeckHeldStrikeIdsForAirbase(int airbaseUid, out List<int> strikeIds)
        {
            if (_heldStrikeIdsByAirbaseUid.TryGetValue(airbaseUid, out strikeIds) && strikeIds.Count > 0)
                return true;

            strikeIds = null;
            return false;
        }

        internal static void RemoveHeldStrikeIdForAirbase(int airbaseUid, int strikeId)
        {
            if (_heldStrikeIdsByAirbaseUid.TryGetValue(airbaseUid, out List<int> abStrikes))
            {
                abStrikes.Remove(strikeId);
                if (abStrikes.Count == 0)
                    _heldStrikeIdsByAirbaseUid.Remove(airbaseUid);
            }
        }

        internal static void ReleaseDeckHeldTasks(int strikeId)
        {
            if (strikeId < 0)
                return;

            if (_strikeTagsById.TryGetValue(strikeId, out AirOpsStrikeTag tag) && tag != null)
                tag.DeckReleased = true;

            if (!_heldTasksByStrikeId.TryGetValue(strikeId, out List<PendingLaunchTask> tasks))
                return;

            for (int i = 0; i < tasks.Count; i++)
            {
                PendingLaunchTask task = tasks[i];
                if (task != null)
                    task.launchAllowed = true;
            }
            tasks.Clear();
            _heldTasksByStrikeId.Remove(strikeId);
            RemoveHeldStrikeIdFromAirbaseIndex(strikeId);
        }

        internal static int AbortDeckHeldTasks(int strikeId, FlightDeck deck)
        {
            if (strikeId < 0)
                return 0;

            if (!_heldTasksByStrikeId.TryGetValue(strikeId, out List<PendingLaunchTask> tasks))
                return 0;

            int aborted = 0;
            for (int i = tasks.Count - 1; i >= 0; i--)
            {
                PendingLaunchTask task = tasks[i];
                if (task == null)
                {
                    tasks.RemoveAt(i);
                    continue;
                }

                FlightDeck taskDeck = task._flightDeck;
                if (deck != null && taskDeck != null && !ReferenceEquals(taskDeck, deck))
                    continue;

                if (!task.launchAllowed && taskDeck != null && (taskDeck._baseObject == null || !taskDeck._baseObject.IsDestroyed))
                {
                    bool inActiveTasks = ContainsTask(taskDeck.FlightDeckTasks, task);
                    if (inActiveTasks)
                    {
                        taskDeck.abortLaunchTask(task._uid, delayed: true);
                        aborted++;
                        tasks.RemoveAt(i);
                        continue;
                    }

                    // FlightDeck.abortLaunchTask only searches FlightDeckTasks; keep tasks still queued in
                    // _flightDeckTasksToAdd tracked so they can be aborted once drained on the next deck tick.
                    if (ContainsTask(taskDeck._flightDeckTasksToAdd, task))
                        continue;
                }
                tasks.RemoveAt(i);
            }

            if (tasks.Count == 0)
            {
                _heldTasksByStrikeId.Remove(strikeId);
                RemoveHeldStrikeIdFromAirbaseIndex(strikeId);
            }
            else if (deck?._baseObject != null)
            {
                int abUid = deck._baseObject.UniqueID;
                bool stillHasTaskOnDeck = false;
                for (int i = 0; i < tasks.Count; i++)
                {
                    if (ReferenceEquals(tasks[i]?._flightDeck, deck))
                    {
                        stillHasTaskOnDeck = true;
                        break;
                    }
                }
                if (!stillHasTaskOnDeck)
                    RemoveHeldStrikeIdForAirbase(abUid, strikeId);
            }

            return aborted;
        }

        private static bool ContainsTask(IList<FlightDeckTask> list, PendingLaunchTask target)
        {
            if (list == null || target == null)
                return false;

            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target))
                    return true;
            }
            return false;
        }

        private static bool IsStrikeActiveInPackage(AtoPackageState pkg, int strikeId)
        {
            if (pkg == null || strikeId < 0 || pkg.FinishedStrikeIds.Contains(strikeId))
                return false;

            if (!_strikesById.TryGetValue(strikeId, out AirStrike strike) || strike == null || strike._isFinished)
                return false;

            return true;
        }

        private static int CountActiveMainWings(AtoPackageState pkg)
        {
            if (pkg == null)
                return 0;

            int count = 0;
            for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
            {
                if (IsStrikeActiveInPackage(pkg, pkg.MainWingStrikeIds[i]))
                    count++;
            }
            return count;
        }

        private static AirOpsStrikeTag TryFindStrikeTag(AirStrike strike)
        {
            if (strike == null)
                return null;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag))
                return tag;
            if (HasValidStrikeId(strike) && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId))
                return byId;

            return null;
        }

        private static void RemoveHeldStrikeIdFromAirbaseIndex(int strikeId)
        {
            List<int> emptyKeys = null;
            foreach (KeyValuePair<int, List<int>> kv in _heldStrikeIdsByAirbaseUid)
            {
                List<int> strikeIds = kv.Value;
                strikeIds.Remove(strikeId);
                if (strikeIds.Count == 0)
                {
                    if (emptyKeys == null)
                        emptyKeys = new List<int>(2);
                    emptyKeys.Add(kv.Key);
                }
            }
            if (emptyKeys != null)
            {
                for (int i = 0; i < emptyKeys.Count; i++)
                    _heldStrikeIdsByAirbaseUid.Remove(emptyKeys[i]);
            }
        }

        private static bool ListContainsInt(List<int> list, int value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value)
                    return true;
            }
            return false;
        }

        internal static void MarkScripted(AirStrike strike)
        {
            AirOpsStrikeTag tag = GetOrCreateStrikeTag(strike);
            if (tag != null)
            {
                tag.IsScripted = true;
                tag.IsAtoPlanned = false;
            }
        }

        internal static void MarkAtoPlanned(AirStrike strike, bool requiresTanker, string reason, int requestedSeadAircraft = 0)
        {
            AirOpsStrikeTag tag = GetOrCreateStrikeTag(strike);
            if (tag != null && !tag.IsScripted)
            {
                tag.IsAtoPlanned = true;
                tag.RequiresTanker = requiresTanker;
                tag.RequestedSeadAircraft = requestedSeadAircraft;
                tag.LastPlanReason = reason ?? string.Empty;
            }
        }

        internal static bool TryGetRequestedSeadAircraft(AirStrike strike, out int requestedCount)
        {
            requestedCount = 0;
            if (strike == null || IsScriptedStrike(strike))
                return false;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag) && tag.RequestedSeadAircraft > 0)
            {
                requestedCount = tag.RequestedSeadAircraft;
                return true;
            }
            if (HasValidStrikeId(strike) && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId) && byId.RequestedSeadAircraft > 0)
            {
                requestedCount = byId.RequestedSeadAircraft;
                return true;
            }
            return false;
        }

        internal static bool IsScriptedStrike(AirStrike strike)
        {
            if (strike == null)
                return false;

            if (strike._forceVehicles != null && strike._forceVehicles.Count > 0)
                return true;
            if (strike._forceloadouts != null && strike._forceloadouts.Count > 0)
                return true;
            if (strike._skipReadyUp)
                return true;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag) && tag.IsScripted)
                return true;
            if (HasValidStrikeId(strike) && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId) && byId.IsScripted)
                return true;

            return false;
        }

        public static bool IsAtoPlannedStrike(AirStrike strike)
        {
            if (strike == null || IsScriptedStrike(strike))
                return false;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag))
                return tag.IsAtoPlanned;
            if (HasValidStrikeId(strike) && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId))
                return byId.IsAtoPlanned;

            return false;
        }

        internal static bool StrikeRequiresTanker(AirStrike strike)
        {
            if (strike == null || IsScriptedStrike(strike))
                return false;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag))
                return tag.RequiresTanker;
            if (HasValidStrikeId(strike) && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId))
                return byId.RequiresTanker;

            return false;
        }

        internal static void RegisterPairedLead(LaunchTaskParameters ltp, in PairedSectionMember info)
        {
            if (ltp == null)
                return;
            _pairedByLtp.Remove(ltp);
            _pairedByLtp.Add(ltp, new PairedSectionMemberBox { Info = info });
        }

        internal static bool TryGetPairedLead(LaunchTaskParameters ltp, out PairedSectionMember info)
        {
            if (ltp != null && _pairedByLtp.TryGetValue(ltp, out PairedSectionMemberBox box) && box != null)
            {
                info = box.Info;
                return true;
            }
            info = default;
            return false;
        }

        internal static void RegisterPairedSection(UnitFormation vicFormation, int leadUid, StationRole role, float baseBearingDeg, float baseRangeUnity, float altUnity, bool rotatesWithLeader)
        {
            if (vicFormation == null || vicFormation.Stations == null)
                return;

            var info = new PairedSectionMember
            {
                LeadUid = leadUid,
                Role = role,
                BaseBearingDeg = baseBearingDeg,
                BaseRangeUnity = baseRangeUnity,
                AltUnity = altUnity,
                RotatesWithLeader = rotatesWithLeader
            };

            for (int i = 0; i < vicFormation.Stations.Count; i++)
            {
                ObjectBase member = vicFormation.Stations[i]?.UnitObject;
                if (member != null && !member.IsDestroyed && member.UniqueID != leadUid)
                {
                    _pairedByUnitUid[member.UniqueID] = info;
                }
            }
        }

        internal static bool TryConsumePairedSection(int unitUid, out PairedSectionMember memberInfo)
        {
            if (_pairedByUnitUid.TryGetValue(unitUid, out memberInfo))
            {
                _pairedByUnitUid.Remove(unitUid);
                return true;
            }
            memberInfo = default;
            return false;
        }

        internal static string BuildQaSnapshotJson()
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"active\":");
            sb.Append(AirOpsPlugin.IsActive ? "true" : "false");
            sb.Append(",\"missionTime\":");
            sb.Append(_lastMissionTime.ToString("0.0", CultureInfo.InvariantCulture));
            sb.Append(",\"airbases\":[");
            bool first = true;
            foreach (KeyValuePair<int, AirbaseAirOpsState> kv in _airbases)
            {
                AirbaseAirOpsState s = kv.Value;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"uid\":");
                sb.Append(s.AirbaseUid);
                sb.Append(",\"name\":\"");
                AppendJsonEscaped(sb, s.AirbaseName);
                sb.Append("\",\"alert5Quota\":");
                sb.Append(s.Alert5Quota);
                sb.Append(",\"readyAlert5\":");
                sb.Append(s.ReadyAlert5Count);
                sb.Append(",\"replenishing\":");
                sb.Append(s.ReplenishReadyTimes.Count);
                sb.Append(",\"desiredCap\":");
                sb.Append(s.DesiredCapCount);
                sb.Append(",\"scrubCount\":");
                sb.Append(s.ScrubCount);
                sb.Append(",\"lastStrikeKind\":\"");
                AppendJsonEscaped(sb, s.LastStrikeKind);
                sb.Append("\",\"lastScrubReason\":\"");
                AppendJsonEscaped(sb, s.LastScrubReason);
                sb.Append("\"}");
            }
            sb.Append("],\"packages\":[");
            bool firstPkg = true;
            foreach (KeyValuePair<int, AtoPackageState> kv in _packages)
            {
                AtoPackageState pkg = kv.Value;
                if (!firstPkg)
                    sb.Append(',');
                firstPkg = false;
                sb.Append("{\"packageId\":");
                sb.Append(pkg.PackageId);
                sb.Append(",\"lockedTot\":");
                sb.Append(pkg.LockedTotSec.ToString("0.0", CultureInfo.InvariantCulture));
                sb.Append(",\"activeWings\":");
                sb.Append(CountActiveMainWings(pkg));
                sb.Append(",\"deckAborts\":");
                sb.Append(pkg.DeckAbortCount);
                sb.Append(",\"marshalBailouts\":");
                sb.Append(pkg.MarshalBailoutCount);
                sb.Append(",\"ewAxisCount\":");
                sb.Append(pkg.EwAxisCount);
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void AppendJsonEscaped(StringBuilder sb, string value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\')
                    sb.Append("\\\\");
                else if (c == '"')
                    sb.Append("\\\"");
                else if (c == '\n')
                    sb.Append("\\n");
                else if (c == '\r')
                    sb.Append("\\r");
                else if (c == '\t')
                    sb.Append("\\t");
                else if (c >= ' ')
                    sb.Append(c);
            }
        }
    }
}
