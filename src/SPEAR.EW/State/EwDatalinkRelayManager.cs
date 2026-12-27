#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using SPEAR.CEC;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal struct ActiveRelayRecord
    {
        internal ObjectBase Unit;
        internal EwRelayTier Tier;
        internal int ActivePeerCount, ActiveUplinkCount, MaxLinks;
        internal uint RelayedBandMask;
        internal float TxPowerKw;
        internal double LastActiveTime;
    }

    internal struct RelayHop
    {
        internal ObjectBase A, B, Hub;
        internal long PairKey;
        internal int HubUid;
        internal RelayReason Reason;
        internal float Load;
        internal uint Bands;
        internal double Time;
        internal bool Relief;
        internal bool IsMissile;
        internal bool Missile => IsMissile;
        internal bool Matches(ObjectBase a, ObjectBase b) => (A == a && B == b) || (A == b && B == a);
    }

    internal static class EwDatalinkRelayManager
    {
        private static readonly Dictionary<int, bool> _manualDisabledByUnitId = new(256);
        private static readonly HashSet<int> _covertRelayAllowedByUnitId = new();
        private static readonly List<RelayHop> Links = new(1024);
        private static readonly Dictionary<long, int> _linkIndexByPair = new(256);
        private static readonly Dictionary<int, int> _activeCountByHubUid = new(64);
        private static readonly List<ActiveRelayRecord> Hubs = new(256);
        private static readonly Dictionary<int, int> HubIndex = new(256);
        private static readonly List<ObjectBase> SyncUnits = new(64);
        private static double _lastTime = -1;
        private static double _lastSyncTime = -1;
        private static bool _dirty;
        private static bool _syncDirty;
        private static bool _inSync;
        internal static int RelayTopologyVersion { get; private set; }
        internal static int TotalAntiJamSaves, TotalOthRelayLinks, TotalC2IsolationReliefs, TotalRelayEsmDetections;

        private static long MakeUnorderedPairKey(ObjectBase a, ObjectBase b)
        {
            int idA = !ReferenceEquals(a, null) ? a.UniqueID : 0;
            int idB = !ReferenceEquals(b, null) ? b.UniqueID : 0;
            int lo = idA <= idB ? idA : idB;
            int hi = idA <= idB ? idB : idA;
            return ((long)hi << 32) | (uint)lo;
        }

        private static void IncrementHubCount(int hubUid)
        {
            if (_activeCountByHubUid.TryGetValue(hubUid, out int count))
                _activeCountByHubUid[hubUid] = count + 1;
            else
                _activeCountByHubUid[hubUid] = 1;
        }

        private static void DecrementHubCount(int hubUid)
        {
            if (!_activeCountByHubUid.TryGetValue(hubUid, out int count))
                return;
            if (count <= 1)
                _activeCountByHubUid.Remove(hubUid);
            else
                _activeCountByHubUid[hubUid] = count - 1;
        }

        private static void RemoveLinkAt(int idx)
        {
            int last = Links.Count - 1;
            RelayHop removed = Links[idx];
            if (removed.HubUid != 0)
                DecrementHubCount(removed.HubUid);
            _linkIndexByPair.Remove(removed.PairKey);

            if (idx != last)
            {
                RelayHop moved = Links[last];
                Links[idx] = moved;
                _linkIndexByPair[moved.PairKey] = idx;
            }

            Links.RemoveAt(last);
            if (!removed.IsMissile)
                RelayTopologyVersion++;
            _dirty = true;
        }
        internal static int ActiveRelayedPeerCount { get; private set; }
        internal static int ActiveRelayedUplinkCount { get; private set; }
        internal static int ActiveRelayNodeCount { get { Refresh(); return Hubs.Count; } }

        internal static void Reset()
        {
            _manualDisabledByUnitId.Clear();
            _covertRelayAllowedByUnitId.Clear();
            EwDatalinkManager.ResetMission();
            SyncUnits.Clear();
            Links.Clear();
            _linkIndexByPair.Clear();
            _activeCountByHubUid.Clear();
            RelayTopologyVersion++;
            Hubs.Clear();
            HubIndex.Clear();
            TotalAntiJamSaves = TotalOthRelayLinks = TotalC2IsolationReliefs = TotalRelayEsmDetections = 0;
            ActiveRelayedPeerCount = ActiveRelayedUplinkCount = 0;
            _lastTime = -1;
            _lastSyncTime = -1;
            _syncDirty = false;
            _inSync = false;
            Invalidate();
        }

        private static void Invalidate()
        {
            _dirty = true;
            _syncDirty = true;
            RelayTopologyVersion++;
            EwDatalinkManager.ResetPeerCache();
            if (CecPlugin.IsLoaded) CecCapability.InvalidateRelayChoices();
        }

        internal static void Tick(double now)
        {
            if (now < _lastTime) Reset();
            if (now != _lastTime || _syncDirty)
            {
                _lastTime = now;
                for (int i = Links.Count - 1; i >= 0; i--)
                {
                    var h = Links[i];
                    if (now - h.Time <= 2 && h.A != null && !h.A.IsDestroyed && h.B != null && !h.B.IsDestroyed &&
                        h.Hub != null && h.A._taskforce == h.Hub._taskforce && (h.B._taskforce == h.A._taskforce || (h.Missile && h.B._taskforce == null)) &&
                        CanUnitRelay(h.Hub, h.Bands, out _) && (!h.Missile || IsMidcourse((Missile)h.B))) continue;
                    RemoveLinkAt(i);
                }
            }
            if (!_inSync && (_syncDirty || _lastSyncTime < 0 || now - _lastSyncTime >= 0.75))
                SyncTaskforceRelayLinks(now);
        }

        private static void SyncTaskforceRelayLinks(double now)
        {
            if (_inSync) return;
            _syncDirty = false;
            _lastSyncTime = now;
            if (!EwConfig.EnableMod) return;
            bool needOth = CecPlugin.IsLoaded && CecConfig.RealisticDatalinkHorizon && CecConfig.EnableOthDatalinkRelay;
            bool needAntiJam = EwConfig.EnableDatalinkJamming && EwConfig.EnableAntiJamRelay;
            if (!needOth && !needAntiJam) return;

            _inSync = true;
            try
            {
                SyncTaskforce(Globals._playerTaskforce);
                SyncTaskforce(Globals._enemyTaskforce);
            }
            finally
            {
                _inSync = false;
            }
        }

        private static void SyncTaskforce(Taskforce tf)
        {
            if (tf == null) return;
            SyncUnits.Clear();
            bool hasAnyRelay = false;
            for (int g = 0; g < 3; g++)
            {
                var list = Group(tf, g);
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var u = list[i];
                    if (u == null || u.IsDestroyed || u.transform == null || u.isSubmerged() ||
                        u._obp == null || u._obp._isCivilian || u._type == ObjectBase.ObjectType.Decoy ||
                        u._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                        u._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine) ||
                        (u is Aircraft ac && !ac._isInFlight) || (u is Helicopter helo && !helo._isInFlight))
                        continue;
                    if (CecPlugin.IsLoaded)
                    {
                        if (CecCapability.GetPlatformProfile(u).CecTier == CecTier.Tier0 || CecModuleSimulation.IsOffline(u))
                            continue;
                    }
                    SyncUnits.Add(u);
                    if (!hasAnyRelay && CanUnitRelay(u, 0, out _))
                        hasAnyRelay = true;
                }
            }
            if (!hasAnyRelay || SyncUnits.Count < 2)
            {
                SyncUnits.Clear();
                return;
            }
            for (int i = 0; i < SyncUnits.Count; i++)
            {
                var a = SyncUnits[i];
                for (int j = i + 1; j < SyncUnits.Count; j++)
                {
                    var b = SyncUnits[j];
                    EwDatalinkManager.SyncPeerRelay(a, b, Distance(a, b));
                }
            }
            SyncUnits.Clear();
        }

        internal static bool IsRelayMutedByEmcon(ObjectBase unit) =>
            unit != null && EwUnitStateManager.IsUnitEmconCommanded(unit) && !_covertRelayAllowedByUnitId.Contains(unit.UniqueID);

        internal static bool IsCommsRelayEnabled(ObjectBase unit) =>
            unit != null && !_manualDisabledByUnitId.ContainsKey(unit.UniqueID) && !IsRelayMutedByEmcon(unit);

        internal static bool IsManualRelayDisabled(ObjectBase unit) =>
            unit != null && _manualDisabledByUnitId.ContainsKey(unit.UniqueID);

        internal static void SetCommsRelayEnabled(ObjectBase unit, bool enabled)
        {
            if (unit == null) return;
            int id = unit.UniqueID;
            if (enabled)
            {
                _manualDisabledByUnitId.Remove(id);
                if (EwUnitStateManager.IsUnitEmconCommanded(unit))
                    _covertRelayAllowedByUnitId.Add(id);
            }
            else
            {
                _covertRelayAllowedByUnitId.Remove(id);
                _manualDisabledByUnitId[id] = true;
                for (int i = Links.Count - 1; i >= 0; i--)
                    if (Links[i].Hub == unit) RemoveLinkAt(i);
            }
            Invalidate();
            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        internal static void ToggleCommsRelay(ObjectBase unit)
        {
            if (unit == null) return;
            // Clicking Relay while muted by EMCON enables covert radar-silent relaying without turning radars on.
            if (IsRelayMutedByEmcon(unit) || IsManualRelayDisabled(unit))
                SetCommsRelayEnabled(unit, true);
            else
                SetCommsRelayEnabled(unit, false);
        }

        internal static void PreserveRelayAcrossRadarShutoff(ObjectBase unit)
        {
            if (unit == null) return;
            if (!_manualDisabledByUnitId.ContainsKey(unit.UniqueID) && !IsRelayMutedByEmcon(unit))
                _covertRelayAllowedByUnitId.Add(unit.UniqueID);
        }

        internal static void OnEmconChanged(ObjectBase unit, bool emconOn)
        {
            if (unit == null) return;
            _covertRelayAllowedByUnitId.Remove(unit.UniqueID);
            if (emconOn)
            {
                for (int i = Links.Count - 1; i >= 0; i--)
                    if (Links[i].Hub == unit) RemoveLinkAt(i);
            }
            Invalidate();
            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        internal static void OnExternalStateChanged()
        {
            _dirty = true;
            _syncDirty = true;
            RelayTopologyVersion++;
            EwDatalinkManager.ResetPeerCache();
            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null) return;
            int uid = unit.UniqueID;
            _manualDisabledByUnitId.Remove(uid);
            _covertRelayAllowedByUnitId.Remove(uid);
            EwDatalinkManager.OnUnitDestroyed(uid);
            bool isMissile = unit is Missile;
            int previous = Links.Count;
            for (int i = Links.Count - 1; i >= 0; i--)
            {
                RelayHop h = Links[i];
                if (h.HubUid == uid || ReferenceEquals(h.Hub, unit) || ReferenceEquals(h.A, unit) || ReferenceEquals(h.B, unit))
                {
                    RemoveLinkAt(i);
                }
            }
            if (!isMissile && Links.Count < previous) Invalidate();
        }

        internal static EwRelayTier GetUnitRelayTier(ObjectBase unit)
        {
            if (CecPlugin.IsLoaded) return (EwRelayTier)CecCapability.GetRelayTier(unit);
            if (unit?._obp == null || unit._obp._isCivilian || unit._type == ObjectBase.ObjectType.Decoy ||
                unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine)) return EwRelayTier.None;
            int tier = 2;
            if (CecEwBridge.IsActive) CecEwBridge.TryGetPlatformDatalinkInfo(unit, out _, out tier);
            return (EwRelayTier)CecRelayMath.ClassifyRelayTierFromMetadata(unit is Aircraft, unit is Helicopter,
                unit is Vessel, false, (CecTier)tier, unit._obp._objectIniName);
        }

        internal static bool CanUnitRelay(ObjectBase unit, uint requiredBandMask, out string blockedReason)
        {
            blockedReason = "Unavailable";
            if (unit == null || unit.IsDestroyed || unit.isSubmerged() || unit._taskforce == null ||
                (unit is Aircraft ac && !ac._isInFlight) || (unit is Helicopter helo && !helo._isInFlight) ||
                GetUnitRelayTier(unit) == EwRelayTier.None) return false;
            if (IsRelayMutedByEmcon(unit)) { blockedReason = "EMCON"; return false; }
            if (IsManualRelayDisabled(unit)) { blockedReason = "OFF"; return false; }
            if (CecPlugin.IsLoaded && CecModuleSimulation.BlocksSender(unit)) { blockedReason = "DMG"; return false; }
            var jammers = unit._obp._ecmSystems;
            for (int i = 0; jammers != null && i < jammers.Count; i++)
            {
                var jammer = jammers[i];
                var ep = jammer?._ecm?._ep;
                if (ep?._frequencies == null || !EwUnitStateManager.IsJammerRadiatingNoise(jammer) || EwReceiverModel.InPause(jammer)) continue;
                var profile = EwUnitStateManager.GetOrCreateEcmMeta(ep).Profile;
                for (int j = 0; j < ep._frequencies.Count; j++)
                {
                    var band = ep._frequencies[j];
                    bool active = (requiredBandMask & EwBands.Mask(band)) != 0 &&
                        (!EwConfig.EnableFiniteBandPower || EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(jammer, unit, band, in profile) > 0);
                    if (DatalinkRelayMath.IsCoBandSelfJammingBlocked(active, profile.Architecture))
                    {
                        blockedReason = "Self-jamming";
                        return false;
                    }
                }
            }
            blockedReason = null;
            return true;
        }

        private static void Refresh()
        {
            Tick(GameTime.missionElapsedTime);
            if (!_dirty) return;
            _dirty = false;
            Hubs.Clear();
            HubIndex.Clear();
            ActiveRelayedPeerCount = ActiveRelayedUplinkCount = 0;
            for (int i = 0; i < Links.Count; i++)
            {
                var h = Links[i];
                if (!HubIndex.TryGetValue(h.Hub.UniqueID, out int index))
                {
                    var tier = GetUnitRelayTier(h.Hub);
                    HubIndex[h.Hub.UniqueID] = index = Hubs.Count;
                    Hubs.Add(new ActiveRelayRecord { Unit = h.Hub, Tier = tier,
                        MaxLinks = DatalinkRelayMath.GetMaxConcurrentLinks(tier), TxPowerKw = .125f * (1 + (int)tier) });
                }
                var hub = Hubs[index];
                if (h.Missile) { hub.ActiveUplinkCount++; ActiveRelayedUplinkCount++; }
                else { hub.ActivePeerCount++; ActiveRelayedPeerCount++; }
                hub.RelayedBandMask |= h.Bands;
                hub.LastActiveTime = Math.Max(h.Time, hub.LastActiveTime);
                Hubs[index] = hub;
            }
        }

        internal static bool TryGetRelayHubStatus(ObjectBase unit, out ActiveRelayRecord hub)
        {
            Refresh();
            hub = default;
            if (unit == null || !HubIndex.TryGetValue(unit.UniqueID, out int index)) return false;
            hub = Hubs[index];
            return true;
        }

        internal static int CopyActiveHostileRelays(ObjectBase observer, ActiveRelayRecord[] output)
        {
            Refresh();
            int n = 0;
            var tf = observer?._taskforce;
            if (tf == null || tf.Side == Taskforce.TfType.Neutral) return 0;
            for (int i = 0; i < Hubs.Count && n < output.Length; i++)
            {
                var other = Hubs[i].Unit._taskforce;
                if (other != null && !other.IsCivilian && tf.RelationshipTo(other) == RelationsState.Hostile)
                    output[n++] = Hubs[i];
            }
            return n;
        }

        internal static int CopyRelayHopsForSelectedUnit(ObjectBase selected, RelayHop[] output, MapRelayOverlayMode mode)
        {
            if (mode == MapRelayOverlayMode.Off || selected == null || !selected.IsPlayerObject || selected.IsDestroyed) return 0;
            bool hub = TryGetRelayHubStatus(selected, out _);
            int n = 0, peers = 0, uplinks = 0;
            for (int i = 0; i < Links.Count && n < output.Length; i++)
            {
                var h = Links[i];
                if (h.Hub == null || h.Hub.IsDestroyed || h.A == null || h.B == null || h.A.IsDestroyed || h.B.IsDestroyed ||
                    h.Hub._taskforce != selected._taskforce || (mode == MapRelayOverlayMode.AntiJamOnly && h.Reason != RelayReason.AntiJam)) continue;
                if (hub ? h.Hub != selected : h.A != selected && h.B != selected) continue;
                if (!hub && (h.Missile ? ++uplinks > 2 : ++peers > 4)) continue;
                output[n++] = h;
            }
            return n;
        }

        private static bool Available(ObjectBase a, ObjectBase b, ObjectBase r, uint bands, bool gatewayEndpoint = false)
        {
            if (r == null || r == a || (!gatewayEndpoint && r == b) || !CanUnitRelay(r, bands, out _) || r._taskforce != a._taskforce) return false;
            int used = _activeCountByHubUid.TryGetValue(r.UniqueID, out int hubCount) ? hubCount : 0;
            if (used > 0 && _linkIndexByPair.TryGetValue(MakeUnorderedPairKey(a, b), out int existingIdx) && Links[existingIdx].Hub == r)
                used--;
            return used < DatalinkRelayMath.GetMaxConcurrentLinks(GetUnitRelayTier(r));
        }

        private static void Record(ObjectBase a, ObjectBase b, ObjectBase r, RelayReason reason, float load, uint bands, bool relief = false)
        {
            long pairKey = MakeUnorderedPairKey(a, b);
            int hubUid = !ReferenceEquals(r, null) ? r.UniqueID : 0;
            bool isMissile = b is SeaPower.Missile;
            var hop = new RelayHop
            {
                A = a,
                B = b,
                Hub = r,
                PairKey = pairKey,
                HubUid = hubUid,
                Bands = bands,
                Reason = reason,
                Load = load,
                Relief = relief,
                IsMissile = isMissile,
                Time = GameTime.missionElapsedTime
            };
            _dirty = true;
            if (_linkIndexByPair.TryGetValue(pairKey, out int existingIdx))
            {
                RelayHop prev = Links[existingIdx];
                if (prev.HubUid != hubUid)
                {
                    if (prev.HubUid != 0)
                        DecrementHubCount(prev.HubUid);
                    if (hubUid != 0)
                        IncrementHubCount(hubUid);
                    if (!isMissile || !prev.IsMissile)
                        RelayTopologyVersion++;
                }
                if (relief && !prev.Relief) TotalC2IsolationReliefs++;
                if (prev.Relief && !relief) hop.Relief = true;
                Links[existingIdx] = hop;
                return;
            }

            _linkIndexByPair[pairKey] = Links.Count;
            if (hubUid != 0)
                IncrementHubCount(hubUid);
            Links.Add(hop);
            if (!isMissile)
                RelayTopologyVersion++;
            if (relief) TotalC2IsolationReliefs++;
            else if (reason == RelayReason.Oth) TotalOthRelayLinks++;
            else TotalAntiJamSaves++;
        }

        internal static bool TryGetHop(ObjectBase a, ObjectBase b, out RelayHop hop)
        {
            Tick(GameTime.missionElapsedTime);
            if (a != null && b != null && _linkIndexByPair.TryGetValue(MakeUnorderedPairKey(a, b), out int idx))
            {
                hop = Links[idx];
                return true;
            }
            hop = default;
            return false;
        }

        internal static void Release(ObjectBase a, ObjectBase b)
        {
            if (a == null || b == null) return;
            if (_linkIndexByPair.TryGetValue(MakeUnorderedPairKey(a, b), out int idx) && !Links[idx].Relief)
                RemoveLinkAt(idx);
        }

        private static List<ObjectBase> Group(Taskforce tf, int group) => group == 0 ? tf._taskforceAircraft :
            group == 1 ? tf._taskforceHelicopters : tf._taskforceVessels;

        private static float Distance(ObjectBase a, ObjectBase b)
            => CecCapability.HorizontalDistance(a.transform.position, b.transform.position);

        internal static bool InHorizon(ObjectBase a, ObjectBase b, Vector3 tx) =>
            Distance(a, b) <= RadarCalculator.getRadarHorizon(Mathf.Max(.3f, tx.y),
                Mathf.Max(.3f, b.transform.position.y), false, Utils.TerrainAltForHorizon(a, b));

        private static uint Bands(EwDatalinkFlags flags) => EwDatalinkManager.GetBandMaskForDatalinkFlags(flags,
            DatalinkEwProfile.FromDatalinkStandard(flags, 2).Tier);

        // Only the two endpoints participate in a leg. Never enter the full route resolver here.
        private static float Leg(ObjectBase a, ObjectBase b, ObjectBase relay, out uint bands)
        {
            bands = 0;
            if (a == null || b == null || a == b || a.IsDestroyed || b.IsDestroyed || a.isSubmerged() || b.isSubmerged() ||
                a._taskforce != b._taskforce || (b == relay ? IsRelayMutedByEmcon(b) : b.Emcon.Value) || b._obp == null || b._obp._isCivilian ||
                b._type == ObjectBase.ObjectType.Decoy || b._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                b._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine) ||
                (b is Aircraft ac && !ac._isInFlight) || (b is Helicopter helo && !helo._isInFlight)) return 1;
            EwDatalinkFlags flags = 0;
            float distance = Distance(a, b);
            if (CecPlugin.IsLoaded)
            {
                var tier = CecCapability.ResolveRoute(a, b, out var s1, out var s2, out _, out _, distance, true);
                if (tier == InteractionTier.Incompatible || CecRelayMath.IsSatcom(s1 | s2) ||
                    !CecCapability.ArePlatformsInDirectDatalinkReach(a, b, distance, s1 | s2)) return 1;
                flags = (EwDatalinkFlags)(s1 | s2);
                if ((flags & (EwDatalinkFlags.Madl | EwDatalinkFlags.Ifdl)) != 0 &&
                    !CecCapability.GetPlatformProfile(relay).IsGateway) return 1;
            }
            else
            {
                if (!InHorizon(a, b, a.transform.position)) return 1;
                if (CecEwBridge.IsActive && (!CecEwBridge.TryResolvePairDatalink(a, b, out flags, out var tier, out _) ||
                    tier == EwCecInteractionTier.Incompatible || (flags & EwDatalinkFlags.SatcomUplink) != 0)) return 1;
            }
            bands = Bands(flags);
            return EwDatalinkManager.EvaluateDirectPeerJamLoad(a, b, distance, flags);
        }

        internal static float RouteLoad(ObjectBase a, ObjectBase b, ObjectBase r, DatalinkStandard standard)
        {
            Tick(GameTime.missionElapsedTime);
            if (!EwConfig.EnableMod) return 0;
            var flags = (EwDatalinkFlags)standard;
            if (!Available(a, b, r, Bands(flags))) return 1;
            float x = EwDatalinkManager.EvaluateDirectPeerJamLoad(a, r, Distance(a, r), flags);
            return x >= 1 ? x : Math.Max(x, EwDatalinkManager.EvaluateDirectPeerJamLoad(r, b, Distance(r, b), flags));
        }

        internal static void RecordOth(ObjectBase a, ObjectBase b, ObjectBase r, DatalinkStandard standard)
        {
            if (!EwConfig.EnableMod) return;
            float load = RouteLoad(a, b, r, standard);
            if (load < 1) Record(a, b, r, RelayReason.Oth, load, Bands((EwDatalinkFlags)standard));
        }

        internal static void RecordOthLoad(ObjectBase a, ObjectBase b, ObjectBase r, float load, DatalinkStandard standard)
        {
            if (!EwConfig.EnableMod || load >= 1) return;
            Record(a, b, r, RelayReason.Oth, load, Bands((EwDatalinkFlags)standard));
        }

        private static bool Better(ObjectBase a, ObjectBase b, ObjectBase r, float load, ref float bestScore, ObjectBase best)
        {
            float score = DatalinkRelayMath.ComputeCandidateScore(load, GetUnitRelayTier(r),
                (Distance(a, r) + Distance(r, b)) / EscortAndSurgeMath.UnityPerNmi);
            if (!CecRelayMath.Prefer(score, r.UniqueID, bestScore, best?.UniqueID ?? int.MaxValue)) return false;
            bestScore = score;
            return true;
        }

        internal static bool TryFindAntiJamPeerRelay(ObjectBase a, ObjectBase b, EwDatalinkFlags flags,
            out ObjectBase best, out float load)
        {
            best = null;
            load = 1;
            var tf = a._taskforce;
            if (tf == null || b._taskforce != tf || !EwConfig.EnableAntiJamRelay) return false;
            float score = float.PositiveInfinity;
            uint bands = Bands(flags);
            for (int g = 0; g < 3; g++)
            {
                var units = Group(tf, g);
                for (int i = 0; units != null && i < units.Count; i++)
                {
                    var r = units[i];
                    if (!Available(a, b, r, bands)) continue;
                    if (CecPlugin.IsLoaded && !CecCapability.SupportsRelay(a, b, r, (DatalinkStandard)flags)) continue;
                    if (!CecPlugin.IsLoaded && (flags & (EwDatalinkFlags.Ifdl | EwDatalinkFlags.Madl)) != 0) continue;
                    float candidate;
                    if (CecPlugin.IsLoaded)
                    {
                        if (!CecCapability.ArePlatformsInDirectDatalinkReach(a, r, Distance(a, r), (DatalinkStandard)flags) ||
                            !CecCapability.ArePlatformsInDirectDatalinkReach(r, b, Distance(r, b), (DatalinkStandard)flags)) continue;
                        candidate = RouteLoad(a, b, r, (DatalinkStandard)flags);
                    }
                    else candidate = Math.Max(Leg(a, r, r, out _), Leg(r, b, r, out _));
                    if (candidate >= 1 || !Better(a, b, r, candidate, ref score, best)) continue;
                    best = r;
                    load = candidate;
                }
            }
            return best != null;
        }

        internal static void RecordAntiJam(ObjectBase a, ObjectBase b, ObjectBase r, float load, EwDatalinkFlags flags)
            => Record(a, b, r, RelayReason.AntiJam, load, Bands(flags));

        internal static bool IsMidcourse(Missile missile)
        {
            var ap = missile?._ap;
            if (ap?._midCourseCorrection == null) return false;
            var type = ap._guidanceType;
            return DatalinkRelayMath.IsMissileEligibleForRelay(ap._midCourseCorrection.AllowsLauncherGuidance,
                type == AmmunitionParameters.GuidanceType.None && ap._midCourseCorrection.IsRadioCommand,
                missile._seeker is ActiveRadarSeeker ars && ars.isActive(),
                type != AmmunitionParameters.GuidanceType.ActiveRadarHoming &&
                type != AmmunitionParameters.GuidanceType.SemiActiveRadarHoming && type != AmmunitionParameters.GuidanceType.None);
        }

        internal static bool TryFindMissileUplinkRelay(ObjectBase guider, Missile missile, in DatalinkEwProfile profile,
            uint mask, float directLoad, bool oth, out float load, bool forceRescue = false)
        {
            load = directLoad;
            var tf = guider._taskforce;
            if (tf == null || (missile._taskforce != null && missile._taskforce != tf) || !IsMidcourse(missile) || !EwConfig.EnableAntiJamRelay ||
                (CecPlugin.IsLoaded && CecModuleSimulation.BlocksSender(guider))) return false;
            float score = float.PositiveInfinity;
            ObjectBase best = null;
            uint bestBands = 0;
            for (int g = 0; g < 3; g++)
            {
                var units = Group(tf, g);
                for (int i = 0; units != null && i < units.Count; i++)
                {
                    var r = units[i];
                    if (!Available(guider, missile, r, mask) || !InHorizon(r, missile, r.transform.position)) continue;
                    float first = Leg(guider, r, r, out uint bands);
                    if (first >= 1 || !CanUnitRelay(r, bands, out _)) continue;
                    if (CecPlugin.IsLoaded)
                    {
                        var relayProfile = CecCapability.GetPlatformProfile(r);
                        var senderLinks = CecCapability.GetPlatformProfile(guider).Datalinks;
                        var common = senderLinks & relayProfile.Datalinks & ~DatalinkStandard.SatcomUplink;
                        if (common == 0 || (!relayProfile.IsGateway &&
                            (common & ~(DatalinkStandard.Madl | DatalinkStandard.Ifdl)) == 0)) continue;
                    }
                    var tx = r.transform.position;
                    var rx = missile.transform.position;
                    float second = EwDatalinkManager.ComputeReceiverBandJamLoad(rx, tx, tf, in profile,
                        Vector3.Distance(tx, rx) * (float)(EwPhysicsMath.UnityToMeters / 1000.0), mask);
                    float candidate = DatalinkRelayMath.ComputeRelayedMissileEffectiveLoad(first, second);
                    if (candidate >= 1 || (!oth && !forceRescue && candidate >= directLoad) || !Better(guider, missile, r, candidate, ref score, best)) continue;
                    best = r;
                    load = candidate;
                    bestBands = bands | mask;
                }
            }
            if (best == null) return false;
            Record(guider, missile, best, oth ? RelayReason.Oth : RelayReason.AntiJam, load, bestBands);
            return true;
        }

        internal static bool TryFindC2IsolationReliefRelay(ObjectBase victim, Func<ObjectBase, bool> isolated, out ObjectBase reliefRelay)
        {
            reliefRelay = null;
            var tf = victim._taskforce;
            if (!EwConfig.EnableAntiJamRelay || tf == null || (CecPlugin.IsLoaded && CecModuleSimulation.IsOffline(victim))) return false;
            for (int g = 0; g < 3; g++)
            {
                var units = Group(tf, g);
                for (int i = 0; units != null && i < units.Count; i++)
                {
                    var r = units[i];
                    if (r == victim || !CanUnitRelay(r, 0, out _) || isolated(r)) continue;
                    float first = Leg(victim, r, r, out uint bands);
                    if (first >= 1 || !CanUnitRelay(r, bands, out _)) continue;
                    if (GetUnitRelayTier(r) == EwRelayTier.TierA_DedicatedAirGateway && Available(victim, r, r, bands, true))
                    {
                        Record(victim, r, r, RelayReason.AntiJam, first, bands, relief: true);
                        reliefRelay = r;
                        return true;
                    }
                    for (int k = 0; k < 3; k++)
                    {
                        var peers = Group(tf, k);
                        for (int j = 0; peers != null && j < peers.Count; j++)
                        {
                            var peer = peers[j];
                            if (peer == null || peer == victim || peer == r || isolated(peer)) continue;
                            float second = Leg(r, peer, r, out uint otherBands);
                            if (second >= 1 || !Available(victim, peer, r, bands | otherBands)) continue;
                            Record(victim, peer, r, RelayReason.AntiJam, Math.Max(first, second), bands | otherBands, relief: true);
                            reliefRelay = r;
                            return true;
                        }
                    }
                }
            }
            return false;
        }
    }
}
