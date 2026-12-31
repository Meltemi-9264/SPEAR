using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;

namespace SPEAR.QA
{
    internal sealed class AirOpsEvalPayload
    {
        public string UnitName { get; set; }
        public int? UnitId { get; set; }
        public bool ResetStrikeCooldown { get; set; }
        public bool RunStrikeCheck { get; set; }
        public bool RunCapCheck { get; set; }
        public bool RunAirDefenceCheck { get; set; }
        public int? AssignedCapOverride { get; set; }
        public bool TestLaunchPlayerCap { get; set; }
    }

    internal sealed class AirOpsTestStatePayload
    {
        public string UnitName { get; set; }
        public int? UnitId { get; set; }
        public int? Difficulty { get; set; }
        public string FlightDeckTimingsMode { get; set; }
        public int? DeckParkSlots { get; set; }
        public bool DepleteSams { get; set; }
        public int[] ForcePlotTargetIds { get; set; }
        public string[] ForcePlotTargetNames { get; set; }
        public bool ForcePlotIdentified { get; set; } = true;
        public int? StrikeId { get; set; }
        public bool? MarkRequiredSupportFailed { get; set; }
    }

    internal sealed class AiEfficiencyControlPayload
    {
        public bool EmitSummary { get; set; }
        public bool Reset { get; set; }
        public bool? Enabled { get; set; }
        public bool? LogDecisions { get; set; }
    }

    internal static class AirOpsProbe
    {
        private const float UnityPerNmi = 27.559496f;
        private const float UnityYToFeet = 220.47265625f;

        internal static object RunDetails(UnitQueryPayload payload)
        {
            Assembly asm = ProbeHelpers.FindSpearGameAssembly();
            Type pluginType = asm?.GetType("SPEAR.AirOps.AirOpsPlugin", false);
            Type stateType = asm?.GetType("SPEAR.AirOps.AirOpsRuntimeState", false);
            Type fuelType = asm?.GetType("SPEAR.AirOps.AirOpsFuelAndReachHelper", false);
            Type deckGateType = asm?.GetType("SPEAR.AirOps.AirOpsDeckGateService", false);
            Type csgPatchType = asm?.GetType("SPEAR.AirOps.Patches.CsgPackageAndTotPatch", false);
            Type capPatchType = asm?.GetType("SPEAR.AirOps.Patches.CapAndAlertPatch", false);
            Type tankerPatchType = asm?.GetType("SPEAR.Ai.Patches.AewAndTankerSupportPatch", false);
            Type jamPatchType = asm?.GetType("SPEAR.Ai.Patches.JammerAndStrikeFixesPatch", false);
            Type seadPatchType = asm?.GetType("SPEAR.Ai.Patches.SeadAndEscortPatch", false);
            Type telType = asm?.GetType("SPEAR.Game.AiEfficiencyTelemetry", false);
            Type spearPluginType = asm?.GetType("SPEAR.Game.SpearPlugin", false);
            Type totMathType = asm?.GetType("SPEAR.Core.AirOpsTotAndMarshalMath", false);

            bool active = pluginType != null && ProbeHelpers.GetStaticBool(pluginType, "IsActive");
            string snapshotJson = pluginType?.GetMethod("GetQaSnapshotJson", ProbeHelpers.AnyFlags)?.Invoke(null, null) as string;

            var patchErrors = new List<string>();
            if (pluginType != null && ProbeHelpers.GetStaticMember(pluginType, "PatchErrors") is IEnumerable errs)
            {
                foreach (object e in errs)
                    if (e != null) patchErrors.Add(e.ToString());
            }

            int difficulty = Globals._currentDificulty;
            float operationalCadenceSec = 300f;
            MethodInfo cadenceMi = ProbeHelpers.FindStaticMethod(totMathType, "ComputeOperationalCadenceSec", 1);
            if (cadenceMi != null)
            {
                try
                {
                    if (cadenceMi.Invoke(null, new object[] { difficulty }) is float c)
                        operationalCadenceSec = c;
                }
                catch { }
            }

            string timingsMode = "Unknown";
            float timingsMult = 1f;
            if (Singleton<OptionsManager>.InstanceExists())
            {
                FlightDeckTimingsMode mode = Singleton<OptionsManager>.Instance.FlightDeckTimingsMode;
                timingsMode = mode.ToString();
                if (Globals._multipliers != null && Globals._multipliers.TryGetValue(mode, out float m))
                    timingsMult = m;
            }

            bool saveLoadHooked = false;
            object spearInstance = ProbeHelpers.GetStaticMember(spearPluginType, "_instance");
            if (spearInstance != null)
                saveLoadHooked = ProbeHelpers.GetMember(spearInstance, "_saveLoadHarmony") != null;

            object efficiencyTelemetry = new
            {
                enabled = ProbeHelpers.GetStaticBool(telType, "_enabled"),
                logDecisions = ProbeHelpers.GetStaticBool(telType, "_logDecisions"),
                hasData = ProbeHelpers.GetStaticBool(telType, "_hasData"),
                summaryEmitted = ProbeHelpers.GetStaticBool(telType, "_summaryEmitted"),
                ledgerCount = CountCollection(telType, "_ledgers")
            };

            var cleanupCounts = new Dictionary<string, int>
            {
                ["airbases"] = CountCollection(stateType, "_airbases"),
                ["strikeTagsById"] = CountCollection(stateType, "_strikeTagsById"),
                ["strikesById"] = CountCollection(stateType, "_strikesById"),
                ["packages"] = CountCollection(stateType, "_packages"),
                ["heldTasksByStrikeId"] = CountCollection(stateType, "_heldTasksByStrikeId"),
                ["heldStrikeIdsByAirbaseUid"] = CountCollection(stateType, "_heldStrikeIdsByAirbaseUid"),
                ["clusterFirstSeenTimes"] = CountCollection(stateType, "_clusterFirstSeenTimes"),
                ["pairedByUnitUid"] = CountCollection(stateType, "_pairedByUnitUid"),
                ["ammoParamCache"] = CountCollection(fuelType, "_ammoParamCache"),
                ["csgLastDeckBarrierCheck"] = CountCollection(csgPatchType, "_lastDeckBarrierCheck"),
                ["csgLastTransitionCheck"] = CountCollection(csgPatchType, "_lastTransitionCheck"),
                ["csgOutboundRefuelTracks"] = CountCollection(csgPatchType, "_outboundRefuelTracks"),
                ["csgElementArrivalTimes"] = CountCollection(csgPatchType, "_elementArrivalTimeByStrikeId"),
                ["csgTotSampleRecorded"] = CountCollection(csgPatchType, "_totSampleRecordedStrikeIds"),
                ["csgAbortedTailStrikes"] = CountCollection(csgPatchType, "_abortedTailStrikeIds"),
                ["csgLastMarshalHoldLog"] = CountCollection(csgPatchType, "_lastMarshalHoldLogTime"),
                ["capEscalationFirstSeen"] = CountCollection(capPatchType, "_capEscalationFirstSeen"),
                ["forwardTankerAssignments"] = CountCollection(tankerPatchType, "_forwardTankerAssignments"),
                ["pendingForwardTankers"] = CountCollection(tankerPatchType, "_pendingForwardTankers"),
                ["preBingoCheckCache"] = CountCollection(tankerPatchType, "_lastPreBingoCheckTime"),
                ["preBingoOrderCache"] = CountCollection(tankerPatchType, "_lastPreBingoOrderTime"),
                ["jammerUnitAxisIndex"] = CountCollection(jamPatchType, "_unitAxisIndex"),
                ["efficiencyLedgers"] = CountCollection(telType, "_ledgers")
            };

            IDictionary capEscDict = ProbeHelpers.GetStaticMember(capPatchType, "_capEscalationFirstSeen") as IDictionary;
            IDictionary heldByBaseDict = ProbeHelpers.GetStaticMember(stateType, "_heldStrikeIdsByAirbaseUid") as IDictionary;
            IDictionary outboundTracks = ProbeHelpers.GetStaticMember(csgPatchType, "_outboundRefuelTracks") as IDictionary;
            IDictionary elementArrivals = ProbeHelpers.GetStaticMember(csgPatchType, "_elementArrivalTimeByStrikeId") as IDictionary;
            object abortedTailSet = ProbeHelpers.GetStaticMember(csgPatchType, "_abortedTailStrikeIds");
            IDictionary fwdTankerDict = ProbeHelpers.GetStaticMember(tankerPatchType, "_forwardTankerAssignments") as IDictionary;
            MethodInfo readStaticSamMi = ProbeHelpers.FindStaticMethod(seadPatchType, "ReadStaticSamMaxRangeNm", 1);
            MethodInfo nearJokerMi = ProbeHelpers.FindStaticMethod(tankerPatchType, "IsAnyFriendlyCapOrRecoveryNearJoker", 1);

            var airbases = new List<object>();
            var strikes = new List<object>();
            var tankers = new List<object>();
            var taskforceTankerSummary = new List<object>();
            var seenStrikeIds = new HashSet<int>();
            var seenTankerIds = new HashSet<int>();
            var seenTaskforces = new HashSet<Taskforce>();

            ObjectBase targetFilter = null;
            if (payload != null && (payload.UnitId.HasValue || !string.IsNullOrWhiteSpace(payload.UnitName)))
            {
                targetFilter = ProbeHelpers.FindUnit(payload.UnitId, payload.UnitName);
            }

            ObjectsManager om = Singleton<ObjectsManager>.Instance;
            if (om?._listOfAllObjects != null)
            {
                for (int i = 0; i < om._listOfAllObjects.Count; i++)
                {
                    ObjectBase obj = om._listOfAllObjects[i];
                    if (obj == null || obj.IsDestroyed)
                        continue;

                    if (obj._taskforce != null && seenTaskforces.Add(obj._taskforce))
                    {
                        bool anyNearJoker = false;
                        if (nearJokerMi != null)
                        {
                            try { anyNearJoker = nearJokerMi.Invoke(null, new object[] { obj._taskforce }) is bool nj && nj; } catch { }
                        }
                        taskforceTankerSummary.Add(new
                        {
                            taskforce = obj._taskforce.DisplayName ?? obj._taskforce._nameInMissionFile ?? obj._taskforce.Side.ToString(),
                            isPlayer = obj._taskforce == Globals._playerTaskforce,
                            anyCapOrRecoveryNearJoker = anyNearJoker,
                            pendingForwardTankerCount = CountCollection(tankerPatchType, "_pendingForwardTankers")
                        });
                    }

                    if (obj is Aircraft acTank && acTank._isInFlight &&
                        acTank._obp?._aerialRefuelingEquipment != null &&
                        acTank._obp._aerialRefuelingEquipment.CanTanker &&
                        seenTankerIds.Add(acTank.UniqueID))
                    {
                        float unclaimedKg = 0f;
                        try
                        {
                            var refuelSys = SupplySystem.FindAerialRefuelSystem(acTank);
                            if (refuelSys?.Budget != null)
                                unclaimedKg = refuelSys.Budget.UnclaimedKg;
                        }
                        catch { }

                        object fwdAssign = null;
                        bool isAssignedFwd = false;
                        if (fwdTankerDict != null && fwdTankerDict.Contains(acTank.UniqueID))
                        {
                            object fa = fwdTankerDict[acTank.UniqueID];
                            if (fa != null)
                            {
                                isAssignedFwd = true;
                                fwdAssign = new
                                {
                                    packageId = ProbeHelpers.GetInt(fa, "PackageId"),
                                    homeAirbaseUid = ProbeHelpers.GetInt(fa, "HomeAirbaseUid"),
                                    isLoneTanker = ProbeHelpers.GetBool(fa, "IsLoneTanker"),
                                    hasAftOrbitPos = ProbeHelpers.GetBool(fa, "HasAftOrbitPos")
                                };
                            }
                        }

                        tankers.Add(new
                        {
                            unitId = acTank.UniqueID,
                            name = acTank.DisplayNameShort ?? acTank.name,
                            taskforce = acTank._taskforce?.DisplayName ?? acTank._taskforce?._nameInMissionFile ?? string.Empty,
                            isPlayer = acTank._taskforce == Globals._playerTaskforce,
                            unclaimedFuelKg = Math.Round(unclaimedKg, 1),
                            isTankerRefueling = acTank.IsTankerRefueling,
                            tankerHasInbound = acTank.TankerHasInbound,
                            isAssignedForward = isAssignedFwd,
                            forwardAssignment = fwdAssign,
                            activeWaypointName = acTank.GetNumberOfWaypoints() > 0 ? (acTank.GetCurrentActiveWaypointName() ?? string.Empty) : string.Empty,
                            waypointCount = acTank.GetNumberOfWaypoints(),
                            orderType = acTank.CurrentOrder?.Value?.OrderType.ToString() ?? "None"
                        });
                    }

                    if (obj._obp?._flightDeck == null)
                        continue;
                    if (targetFilter != null && obj != targetFilter)
                        continue;

                    FlightDeck deck = obj._obp._flightDeck;
                    var pending = new List<object>();
                    AppendDeckTasks(deck.FlightDeckTasks, "FlightDeckTasks", pending);
                    AppendDeckTasks(deck._flightDeckTasksToAdd, "FlightDeckTasksToAdd", pending);

                    var capStations = new List<object>();
                    int airborneCap = 0;
                    int airborneIntercept = 0;
                    if (obj.Formation?.Stations != null)
                    {
                        for (int s = 0; s < obj.Formation.Stations.Count; s++)
                        {
                            Station st = obj.Formation.Stations[s];
                            if (st?.UnitObject == null || st.UnitObject.IsDestroyed) continue;
                            if (st.Role != StationRole.CAP && st.Role != StationRole.Intercept) continue;
                            if (st.Role == StationRole.CAP) airborneCap++;
                            if (st.Role == StationRole.Intercept) airborneIntercept++;

                            capStations.Add(new
                            {
                                unitId = st.UnitObject.UniqueID,
                                name = st.UnitObject.DisplayNameShort ?? st.UnitObject.name,
                                role = st.Role.ToString(),
                                isWingman = st.UnitObject.IsFormationWingman,
                                stXNm = Math.Round(st.StationPosition.x / UnityPerNmi, 2),
                                stZNm = Math.Round(st.StationPosition.z / UnityPerNmi, 2),
                                stAltFt = Math.Round(st.StationPosition.y * UnityYToFeet, 0),
                                liveAltFt = Math.Round(st.UnitObject.transform.position.y * UnityYToFeet, 0),
                                order = st.UnitObject.CurrentOrder.Value?.OrderType.ToString() ?? "None"
                            });
                        }
                    }

                    int rollingLaunchPoints = 0;
                    if (deck._launchPoints != null)
                    {
                        for (int lp = 0; lp < deck._launchPoints.Count; lp++)
                        {
                            if (deck._launchPoints[lp] != null && FlightDeck.IsRollingLaunch(deck._launchPoints[lp]))
                                rollingLaunchPoints++;
                        }
                    }

                    object baseStateInfo = ReadAirbaseState(stateType, obj.UniqueID);
                    double nextStrikeTime = 0.0;
                    if (obj._ai != null)
                    {
                        FieldInfo fi = typeof(AI).GetField("_airstrikeAllowedTime", ProbeHelpers.AnyFlags);
                        if (fi != null && fi.GetValue(obj._ai) is double d)
                            nextStrikeTime = Math.Round(d, 1);
                    }

                    double? capEscFirstSeen = null;
                    if (capEscDict != null && capEscDict.Contains(obj.UniqueID) && capEscDict[obj.UniqueID] is double escT)
                        capEscFirstSeen = Math.Round(escT, 1);

                    var heldStrikeIds = new List<int>();
                    if (heldByBaseDict != null && heldByBaseDict.Contains(obj.UniqueID) && heldByBaseDict[obj.UniqueID] is IList heldList)
                    {
                        for (int hi = 0; hi < heldList.Count; hi++)
                            heldStrikeIds.Add(Convert.ToInt32(heldList[hi]));
                    }

                    object gateInfo = null;
                    if (deckGateType != null)
                    {
                        MethodInfo ev = deckGateType.GetMethod("Evaluate", ProbeHelpers.AnyFlags);
                        object snap = ev?.Invoke(null, new object[] { deck });
                        if (snap != null)
                        {
                            gateInfo = new
                            {
                                canLaunchFixedWing = ProbeHelpers.GetMember(snap, "CanLaunchFixedWing"),
                                canLaunchHelicopter = ProbeHelpers.GetMember(snap, "CanLaunchHelicopter"),
                                closureReason = ProbeHelpers.GetMember(snap, "ClosureReason")?.ToString()
                            };
                        }
                    }

                    var plottedHostiles = new List<object>();
                    if (obj._taskforce?.PlottingTable?.LocalVehicles != null)
                    {
                        foreach (KeyValuePair<ObjectBase, Vehicle> kv in obj._taskforce.PlottingTable.LocalVehicles)
                        {
                            ObjectBase k = kv.Key;
                            Vehicle v = kv.Value;
                            if (k == null || k.IsDestroyed || v == null || v.IsDormant.Value) continue;
                            if (obj._taskforce.RelationshipTo(k._taskforce) != RelationsState.Hostile) continue;
                            float distNm = v.KnownUnityPosition.HasValue
                                ? (v.KnownUnityPosition.Value - obj.transform.position).magnitude / UnityPerNmi
                                : -1f;
                            float staticSamNm = 0f;
                            if (readStaticSamMi != null)
                            {
                                try
                                {
                                    if (readStaticSamMi.Invoke(null, new object[] { k }) is float sn)
                                        staticSamNm = sn;
                                }
                                catch { }
                            }
                            int liveSamAmmo = CountRemainingSamAmmo(k);
                            plottedHostiles.Add(new
                            {
                                id = k.UniqueID,
                                name = k.DisplayNameShort ?? k.name,
                                type = k._type.ToString(),
                                isClassified = v.IsClassified,
                                isIdentified = v.Identified.Value,
                                hasKnownPos = v.KnownUnityPosition.HasValue,
                                distNm = Math.Round(distNm, 1),
                                samStaticMaxRangeNm = Math.Round(staticSamNm, 1),
                                liveSamAmmoRemaining = liveSamAmmo
                            });
                        }
                    }

                    int deckParkSlots = deck.DeckParkSlots;
                    int assignedParkSlots = deck.AssignedDeckParkSlots;
                    airbases.Add(new
                    {
                        unitId = obj.UniqueID,
                        name = obj.DisplayNameShort ?? obj.name,
                        ini = obj._obp._objectIniName ?? string.Empty,
                        isPlayer = obj._taskforce == Globals._playerTaskforce,
                        totalLaunchPoints = deck._launchPoints?.Count ?? 0,
                        rollingLaunchPoints,
                        deckParkSlots,
                        assignedDeckParkSlots = assignedParkSlots,
                        freeDeckParkSlots = Math.Max(0, deckParkSlots - assignedParkSlots),
                        groundCrewCount = deck.GroundCrewCount,
                        assignedGroundCrew = deck.AssignedGroundCrew,
                        deckGate = gateInfo,
                        nextStrikeAllowedTime = nextStrikeTime,
                        capEscalationFirstSeenTime = capEscFirstSeen,
                        heldStrikeIds,
                        runtimeState = baseStateInfo,
                        airborneCap,
                        airborneIntercept,
                        pendingTaskCount = pending.Count,
                        pendingTasksToAddCount = deck._flightDeckTasksToAdd?.Count ?? 0,
                        pendingTasks = pending,
                        capStations,
                        plottedHostileCount = plottedHostiles.Count,
                        plottedHostiles
                    });

                    if (obj._taskforce?._airStrikes != null)
                    {
                        for (int a = 0; a < obj._taskforce._airStrikes.Count; a++)
                        {
                            AirStrike s = obj._taskforce._airStrikes[a];
                            if (s == null || !seenStrikeIds.Add(s._id)) continue;

                            strikes.Add(BuildStrikeInfo(s, stateType, outboundTracks, elementArrivals, abortedTailSet));
                        }
                    }
                }
            }

            var packages = ReadPackages(stateType);

            return new
            {
                active,
                missionTime = Math.Round(GameTime.missionElapsedTime, 1),
                difficulty,
                operationalCadenceSec = Math.Round(operationalCadenceSec, 1),
                flightDeckTimingsMode = timingsMode,
                flightDeckTimingsMultiplier = timingsMult,
                saveLoadLifecycleHooked = saveLoadHooked,
                aiEfficiencyTelemetry = efficiencyTelemetry,
                patchErrors,
                cleanupCounts,
                snapshotJson,
                packages,
                airbases,
                strikes,
                tankers,
                taskforceTankerSummary
            };
        }

        internal static object RunEval(AirOpsEvalPayload payload)
        {
            if (payload == null)
                return new { ok = false, error = "Missing payload" };

            ObjectBase unit = ProbeHelpers.FindUnit(payload.UnitId, payload.UnitName);
            if (unit == null)
                return new { ok = false, error = $"Unit not found: {payload.UnitName ?? payload.UnitId?.ToString()}" };
            if (unit._ai == null || unit._obp?._flightDeck == null)
                return new { ok = false, error = "Unit has no AI or FlightDeck" };

            var actions = new List<string>();
            if (payload.ResetStrikeCooldown)
            {
                FieldInfo fi = typeof(AI).GetField("_airstrikeAllowedTime", ProbeHelpers.AnyFlags);
                fi?.SetValue(unit._ai, 0.0);
                actions.Add("reset_airstrike_cooldown");
            }

            if (payload.RunStrikeCheck)
            {
                MethodInfo mi = typeof(AI).GetMethod("CheckAirstrikeLaunch", ProbeHelpers.AnyFlags);
                mi?.Invoke(unit._ai, null);
                actions.Add("check_airstrike_launch");
            }

            int capResult = -1;
            if (payload.RunCapCheck)
            {
                MethodInfo mi = typeof(AI).GetMethod("CheckCAPLaunch", ProbeHelpers.AnyFlags);
                object r = mi?.Invoke(unit._ai, null);
                if (r is int i) capResult = i;
                actions.Add($"check_cap_launch({capResult})");
            }

            if (payload.RunAirDefenceCheck)
            {
                int assigned = payload.AssignedCapOverride ?? Math.Max(0, capResult);
                MethodInfo mi = typeof(AI).GetMethod("MaintainAirDefence", ProbeHelpers.AnyFlags);
                mi?.Invoke(unit._ai, new object[] { assigned });
                actions.Add($"maintain_air_defence({assigned})");
            }

            bool playerCapLaunched = false;
            if (payload.TestLaunchPlayerCap)
            {
                playerCapLaunched = unit.FlightDeckLaunchCAP(ObjectBaseParameters.UnitRoles.Fighter);
                actions.Add($"player_cap_launch({playerCapLaunched})");
            }

            return new
            {
                ok = true,
                unitId = unit.UniqueID,
                name = unit.DisplayNameShort ?? unit.name,
                actions,
                capResult,
                playerCapLaunched
            };
        }

        internal static object RunSetTestState(AirOpsTestStatePayload payload)
        {
            if (payload == null)
                return new { ok = false, error = "Missing payload" };

            var actions = new List<string>();
            Assembly asm = ProbeHelpers.FindSpearGameAssembly();
            Type stateType = asm?.GetType("SPEAR.AirOps.AirOpsRuntimeState", false);

            if (payload.Difficulty.HasValue)
            {
                int d = Math.Max(0, Math.Min(4, payload.Difficulty.Value));
                Globals._currentDificulty = d;
                actions.Add($"difficulty={d}");
            }

            if (!string.IsNullOrWhiteSpace(payload.FlightDeckTimingsMode) && Singleton<OptionsManager>.InstanceExists())
            {
                if (Enum.TryParse(payload.FlightDeckTimingsMode.Trim(), ignoreCase: true, out FlightDeckTimingsMode parsed))
                {
                    Singleton<OptionsManager>.Instance.FlightDeckTimingsMode = parsed;
                    actions.Add($"flightDeckTimingsMode={parsed}");
                }
                else
                {
                    return new { ok = false, error = $"Invalid FlightDeckTimingsMode '{payload.FlightDeckTimingsMode}'" };
                }
            }

            ObjectBase unit = null;
            if (payload.UnitId.HasValue || !string.IsNullOrWhiteSpace(payload.UnitName))
            {
                unit = ProbeHelpers.FindUnitOrThrow(payload.UnitId, payload.UnitName, "set_airops_test_state unit");
            }

            if (payload.DeckParkSlots.HasValue)
            {
                if (unit?._obp?._flightDeck == null)
                    return new { ok = false, error = "DeckParkSlots requires a unit with a FlightDeck" };
                int slots = Math.Max(1, payload.DeckParkSlots.Value);
                unit._obp._flightDeck.DeckParkSlots = slots;
                actions.Add($"deckParkSlots({unit.DisplayNameShort})={slots}");
            }

            int samsRemoved = 0;
            if (payload.DepleteSams)
            {
                if (unit == null)
                    return new { ok = false, error = "DepleteSams requires UnitId or UnitName" };
                samsRemoved = DepleteUnitSams(unit);
                actions.Add($"depleteSams({unit.DisplayNameShort})={samsRemoved}");
            }

            int plottedCount = 0;
            if (unit?._taskforce?.PlottingTable != null &&
                ((payload.ForcePlotTargetIds != null && payload.ForcePlotTargetIds.Length > 0) ||
                 (payload.ForcePlotTargetNames != null && payload.ForcePlotTargetNames.Length > 0)))
            {
                if (payload.ForcePlotTargetIds != null)
                {
                    for (int i = 0; i < payload.ForcePlotTargetIds.Length; i++)
                    {
                        ObjectBase tgt = ProbeHelpers.FindUnit(payload.ForcePlotTargetIds[i], null);
                        if (tgt != null && ForcePlotTargetOnTable(unit._taskforce, tgt, payload.ForcePlotIdentified))
                            plottedCount++;
                    }
                }
                if (payload.ForcePlotTargetNames != null)
                {
                    for (int i = 0; i < payload.ForcePlotTargetNames.Length; i++)
                    {
                        ObjectBase tgt = ProbeHelpers.FindUnit(null, payload.ForcePlotTargetNames[i]);
                        if (tgt != null && ForcePlotTargetOnTable(unit._taskforce, tgt, payload.ForcePlotIdentified))
                            plottedCount++;
                    }
                }
                actions.Add($"forcePlotted={plottedCount}");
            }

            if (payload.StrikeId.HasValue && payload.MarkRequiredSupportFailed.HasValue && stateType != null)
            {
                IDictionary tagDict = ProbeHelpers.GetStaticMember(stateType, "_strikeTagsById") as IDictionary;
                if (tagDict != null && tagDict.Contains(payload.StrikeId.Value))
                {
                    object tag = tagDict[payload.StrikeId.Value];
                    FieldInfo fi = tag?.GetType().GetField("RequiredSupportFailed", ProbeHelpers.AnyFlags);
                    fi?.SetValue(tag, payload.MarkRequiredSupportFailed.Value);
                    actions.Add($"strike#{payload.StrikeId.Value}.RequiredSupportFailed={payload.MarkRequiredSupportFailed.Value}");
                }
                else
                {
                    return new { ok = false, error = $"Strike tag not found for strikeId={payload.StrikeId.Value}" };
                }
            }

            return new
            {
                ok = true,
                difficulty = Globals._currentDificulty,
                flightDeckTimingsMode = Singleton<OptionsManager>.InstanceExists()
                    ? Singleton<OptionsManager>.Instance.FlightDeckTimingsMode.ToString()
                    : "Unknown",
                samsRemoved,
                plottedCount,
                actions
            };
        }

        internal static object RunControlEfficiencyTelemetry(AiEfficiencyControlPayload payload)
        {
            Assembly asm = ProbeHelpers.FindSpearGameAssembly();
            Type telType = asm?.GetType("SPEAR.Game.AiEfficiencyTelemetry", false);
            if (telType == null)
                return new { ok = false, error = "SPEAR.Game.AiEfficiencyTelemetry not found" };

            var actions = new List<string>();
            if (payload != null && (payload.Enabled.HasValue || payload.LogDecisions.HasValue))
            {
                object logger = ProbeHelpers.GetStaticMember(telType, "_logger");
                bool enabled = payload.Enabled ?? ProbeHelpers.GetStaticBool(telType, "_enabled");
                bool logDecisions = payload.LogDecisions ?? ProbeHelpers.GetStaticBool(telType, "_logDecisions");
                MethodInfo cfgMi = ProbeHelpers.FindStaticMethod(telType, "Configure", 3);
                cfgMi?.Invoke(null, new[] { logger, enabled, logDecisions });
                actions.Add($"configure(enabled={enabled},logDecisions={logDecisions})");
            }

            if (payload != null && payload.EmitSummary)
            {
                telType.GetMethod("EmitMissionSummary", ProbeHelpers.AnyFlags)?.Invoke(null, null);
                actions.Add("emit_summary");
            }

            if (payload != null && payload.Reset)
            {
                telType.GetMethod("Reset", ProbeHelpers.AnyFlags)?.Invoke(null, null);
                actions.Add("reset");
            }

            return new
            {
                ok = true,
                actions,
                enabled = ProbeHelpers.GetStaticBool(telType, "_enabled"),
                logDecisions = ProbeHelpers.GetStaticBool(telType, "_logDecisions"),
                hasData = ProbeHelpers.GetStaticBool(telType, "_hasData"),
                summaryEmitted = ProbeHelpers.GetStaticBool(telType, "_summaryEmitted"),
                ledgerCount = CountCollection(telType, "_ledgers")
            };
        }

        private static void AppendDeckTasks(IList<FlightDeckTask> list, string queueSource, List<object> output)
        {
            if (list == null) return;
            for (int t = 0; t < list.Count; t++)
            {
                FlightDeckTask task = list[t];
                if (task == null) continue;
                var plt = task as PendingLaunchTask;
                string loadoutName = string.Empty;
                int li = plt != null ? plt._loadoutIndex : (task._ltp != null ? task._ltp._loadoutIndex : -1);
                if (li >= 0 && task.VehicleType?.Loadouts != null && li < task.VehicleType.Loadouts.Count)
                    loadoutName = task.VehicleType.Loadouts[li]?.Name ?? string.Empty;

                output.Add(new
                {
                    uid = task._uid.ToString(),
                    queueSource,
                    taskType = task.GetType().Name,
                    taskState = task._stateMachine?.CurrentStateName ?? string.Empty,
                    missionType = task._ltp != null ? task._ltp._missionType.ToString() : "None",
                    launchCount = plt != null ? plt.LaunchCount : 1,
                    launchAllowed = plt != null ? (bool?)plt.launchAllowed : null,
                    assignedDeckSpots = plt != null ? (int?)plt.AssignedDeckSpots : null,
                    assignedGroundCrew = plt != null ? (int?)plt.AssignedGroundCrew : null,
                    durationSec = Math.Round(task._duration, 1),
                    vehicleType = task.VehicleType?._fileName ?? string.Empty,
                    loadout = loadoutName,
                    airStrikeId = task._ltp?._airStrike?._id ?? -1,
                    isCancelled = task._isCancelled,
                    isRtb = task._isRTB,
                    queueIndex = t
                });
            }
        }

        private static object BuildStrikeInfo(
            AirStrike s,
            Type stateType,
            IDictionary outboundTracks,
            IDictionary elementArrivals,
            object abortedTailSet)
        {
            bool isScripted = InvokeStaticBool(stateType, "IsScriptedStrike", s);
            bool isAto = InvokeStaticBool(stateType, "IsAtoPlannedStrike", s);
            bool reqTanker = InvokeStaticBool(stateType, "StrikeRequiresTanker", s);

            var targetIds = new List<int>();
            if (s._initialTargets != null)
            {
                for (int ti = 0; ti < s._initialTargets.Count; ti++)
                    if (s._initialTargets[ti] != null) targetIds.Add(s._initialTargets[ti].UniqueID);
            }

            var supportingIds = new List<int>();
            if (s._supportingAirstrikes != null)
            {
                for (int si = 0; si < s._supportingAirstrikes.Count; si++)
                    if (s._supportingAirstrikes[si] != null) supportingIds.Add(s._supportingAirstrikes[si]._id);
            }

            var baseIds = new List<int>();
            if (s._participatingAirBases != null)
            {
                for (int bi = 0; bi < s._participatingAirBases.Count; bi++)
                    if (s._participatingAirBases[bi] != null) baseIds.Add(s._participatingAirBases[bi].UniqueID);
            }

            object tagObj = FindStrikeTag(stateType, s);
            object tagInfo = null;
            if (tagObj != null)
            {
                tagInfo = new
                {
                    packageId = ProbeHelpers.GetInt(tagObj, "PackageId"),
                    isPackageLead = ProbeHelpers.GetBool(tagObj, "IsPackageLead"),
                    elementKind = ProbeHelpers.GetString(tagObj, "ElementKind"),
                    assignedBearingOffsetDeg = ProbeHelpers.GetInt(tagObj, "AssignedBearingOffsetDeg"),
                    hasAssignedBearingOffset = ProbeHelpers.GetBool(tagObj, "HasAssignedBearingOffset"),
                    needsOutboundRefuelLeg = ProbeHelpers.GetBool(tagObj, "NeedsOutboundRefuelLeg"),
                    outboundRefuelCompleted = ProbeHelpers.GetBool(tagObj, "OutboundRefuelCompleted"),
                    lockedTotSec = Math.Round(ProbeHelpers.GetDouble(tagObj, "LockedTotSec"), 1),
                    scheduledDeckReleaseSec = Math.Round(ProbeHelpers.GetDouble(tagObj, "ScheduledDeckReleaseSec"), 1),
                    scheduledPushTimeSec = Math.Round(ProbeHelpers.GetDouble(tagObj, "ScheduledPushTimeSec"), 1),
                    maxHoldDeadlineSec = Math.Round(ProbeHelpers.GetDouble(tagObj, "MaxHoldDeadlineSec"), 1),
                    plannedWeaponFlightSec = Math.Round(ProbeHelpers.GetFloat(tagObj, "PlannedWeaponFlightSec"), 1),
                    deckReleased = ProbeHelpers.GetBool(tagObj, "DeckReleased"),
                    plannedSamTier = ProbeHelpers.GetString(tagObj, "PlannedSamTier"),
                    requiredSupportFailed = ProbeHelpers.GetBool(tagObj, "RequiredSupportFailed"),
                    requestedJamAircraft = ProbeHelpers.GetInt(tagObj, "RequestedJamAircraft"),
                    requestedSeadAircraft = ProbeHelpers.GetInt(tagObj, "RequestedSeadAircraft"),
                    isMultiAxisPackage = ProbeHelpers.GetBool(tagObj, "IsMultiAxisPackage"),
                    assignedTankerUid = ProbeHelpers.GetInt(tagObj, "AssignedTankerUid"),
                    lastPlanReason = ProbeHelpers.GetString(tagObj, "LastPlanReason")
                };
            }

            object refuelTrack = null;
            if (outboundTracks != null && outboundTracks.Contains(s._id))
            {
                object tr = outboundTracks[s._id];
                if (tr != null)
                {
                    refuelTrack = new
                    {
                        startSec = Math.Round(ProbeHelpers.GetDouble(tr, "StartSec"), 1),
                        nearTankerStartSec = Math.Round(ProbeHelpers.GetDouble(tr, "NearTankerStartSec"), 1),
                        startedAnyRefuel = ProbeHelpers.GetBool(tr, "StartedAnyRefuel"),
                        tankerUid = ProbeHelpers.GetInt(tr, "TankerUid")
                    };
                }
            }

            double? elementArrivalSec = null;
            if (elementArrivals != null && elementArrivals.Contains(s._id) && elementArrivals[s._id] is double arrSec)
                elementArrivalSec = Math.Round(arrSec, 1);

            bool isTailAborted = false;
            if (abortedTailSet is HashSet<int> tailSet)
                isTailAborted = tailSet.Contains(s._id);

            return new
            {
                id = s._id,
                type = s._type.ToString(),
                state = s.StateMachine?.CurrentStateName ?? string.Empty,
                isFinished = s._isFinished,
                retreating = s._retreating,
                isSupporting = s._isSupportingAirstrike,
                parentAirStrikeId = s._parentAirStrike != null ? (int?)s._parentAirStrike._id : null,
                supportingAirstrikeIds = supportingIds,
                participatingAirBaseIds = baseIds,
                isScripted,
                isAtoPlanned = isAto,
                requiresTanker = reqTanker,
                actualBearingOffsetDeg = s._airstrikeBearingOffset,
                waitForSupportTimeLimit = Math.Round(s._airstrikeWaitForSupportTimeLimit, 1),
                attackAircraft = s._attackAircraft?.Count ?? 0,
                attackAircraftToLaunch = s._attackAircraftToLaunch,
                escortFighters = s._escortFighters?.Count ?? 0,
                escortFightersToLaunch = s._escortFightersToLaunch,
                airstrikeRadiusNm = Math.Round(s._airstrikeRadius / UnityPerNmi, 1),
                targetIds,
                tag = tagInfo,
                outboundRefuelTrack = refuelTrack,
                elementArrivalSec,
                isTailAborted,
                attackUnits = BuildStrikeUnitSnapshots(s._attackAircraft),
                escortUnits = BuildStrikeUnitSnapshots(s._escortFighters)
            };
        }

        private static List<object> BuildStrikeUnitSnapshots(List<ObjectBase> units)
        {
            var list = new List<object>();
            if (units == null) return list;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase u = units[i];
                if (u == null) continue;
                Aircraft ac = u as Aircraft;
                float curFuel = ac?.Ap != null ? ac.Ap._currentFuelMass : 0f;
                float maxFuel = ac?.Ap != null ? ac.Ap._maxFuel : 0f;
                list.Add(new
                {
                    unitId = u.UniqueID,
                    name = u.DisplayNameShort ?? u.name,
                    isDestroyed = u.IsDestroyed,
                    isInFlight = ac != null && ac._isInFlight,
                    state = u.StateMachine?.CurrentStateName ?? string.Empty,
                    unlimitedFuel = ac != null && ac._unlimitedFuel,
                    currentFuelKg = Math.Round(curFuel, 1),
                    maxFuelKg = Math.Round(maxFuel, 1),
                    fuelFraction = maxFuel > 0f ? Math.Round(curFuel / maxFuel, 3) : 0.0,
                    orderType = u.CurrentOrder?.Value?.OrderType.ToString() ?? "None",
                    orderTargetId = u.CurrentOrder?.Value?.TargetUnit?.UniqueID,
                    activeWaypointName = u.GetNumberOfWaypoints() > 0 ? (u.GetCurrentActiveWaypointName() ?? string.Empty) : string.Empty,
                    waypointCount = u.GetNumberOfWaypoints(),
                    formationName = u.Formation?.Name ?? string.Empty,
                    formationDisbanded = u.Formation != null && u.Formation._isDisbanded,
                    isFormationLeader = u.Formation?.LeaderStation != null && ReferenceEquals(u.Formation.LeaderStation.UnitObject, u),
                    isFormationWingman = u.IsFormationWingman
                });
            }
            return list;
        }

        private static List<object> ReadPackages(Type stateType)
        {
            var list = new List<object>();
            if (stateType == null) return list;
            if (!(ProbeHelpers.GetStaticMember(stateType, "_packages") is IDictionary dict))
                return list;

            foreach (DictionaryEntry de in dict)
            {
                object pkg = de.Value;
                if (pkg == null) continue;
                list.Add(new
                {
                    packageId = ProbeHelpers.GetInt(pkg, "PackageId"),
                    taskforceId = ProbeHelpers.GetInt(pkg, "TaskforceId"),
                    lockedTotSec = Math.Round(ProbeHelpers.GetDouble(pkg, "LockedTotSec"), 1),
                    createdTimeSec = Math.Round(ProbeHelpers.GetDouble(pkg, "CreatedTimeSec"), 1),
                    samTier = ProbeHelpers.GetString(pkg, "SamTier"),
                    mainWingStrikeIds = CopyIntEnumerable(ProbeHelpers.GetMember(pkg, "MainWingStrikeIds")),
                    supportStrikeIds = CopyIntEnumerable(ProbeHelpers.GetMember(pkg, "SupportStrikeIds")),
                    targetClusterUids = CopyIntEnumerable(ProbeHelpers.GetMember(pkg, "TargetClusterUids")),
                    finishedStrikeIds = CopyIntEnumerable(ProbeHelpers.GetMember(pkg, "FinishedStrikeIds")),
                    forwardTankerUid = ProbeHelpers.GetInt(pkg, "ForwardTankerUid"),
                    usedLoneTankerForward = ProbeHelpers.GetBool(pkg, "UsedLoneTankerForward"),
                    ewAxisCount = ProbeHelpers.GetInt(pkg, "EwAxisCount"),
                    deckAbortCount = ProbeHelpers.GetInt(pkg, "DeckAbortCount"),
                    marshalBailoutCount = ProbeHelpers.GetInt(pkg, "MarshalBailoutCount")
                });
            }
            return list;
        }

        private static object FindStrikeTag(Type stateType, AirStrike strike)
        {
            if (stateType == null || strike == null) return null;
            IDictionary byId = ProbeHelpers.GetStaticMember(stateType, "_strikeTagsById") as IDictionary;
            if (byId != null && byId.Contains(strike._id))
                return byId[strike._id];

            object cwt = ProbeHelpers.GetStaticMember(stateType, "_strikeTags");
            if (cwt != null)
            {
                MethodInfo tryGet = cwt.GetType().GetMethod("TryGetValue", ProbeHelpers.AnyFlags);
                if (tryGet != null)
                {
                    object[] args = new object[] { strike, null };
                    if (tryGet.Invoke(cwt, args) is bool ok && ok)
                        return args[1];
                }
            }
            return null;
        }

        private static int CountRemainingSamAmmo(ObjectBase unit)
        {
            if (unit?.AmmunitionAmountDictionary == null) return 0;
            int total = 0;
            foreach (KeyValuePair<string, int> kv in unit.AmmunitionAmountDictionary)
            {
                if (kv.Value <= 0) continue;
                AmmunitionParameters ap = unit.getAmmunitionByName(kv.Key)?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                if (ap._targetType == Ammunition.Target.AAW ||
                    (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW))
                {
                    total += kv.Value;
                }
            }
            return total;
        }

        private static int DepleteUnitSams(ObjectBase unit)
        {
            if (unit?.AmmunitionAmountDictionary == null) return 0;
            int removed = 0;
            var keys = new List<string>();
            foreach (KeyValuePair<string, int> kv in unit.AmmunitionAmountDictionary)
            {
                if (kv.Value <= 0) continue;
                AmmunitionParameters ap = unit.getAmmunitionByName(kv.Key)?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                if (ap._targetType == Ammunition.Target.AAW ||
                    (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW))
                {
                    keys.Add(kv.Key);
                    removed += kv.Value;
                }
            }
            for (int i = 0; i < keys.Count; i++)
                unit.AmmunitionAmountDictionary[keys[i]] = 0;
            return removed;
        }

        private static bool ForcePlotTargetOnTable(Taskforce tf, ObjectBase target, bool identified)
        {
            if (tf?.PlottingTable == null || target == null || target.IsDestroyed)
                return false;

            Vehicle veh = tf.PlottingTable.VehicleForObject(target);
            if (veh == null)
            {
                veh = new Vehicle
                {
                    ReportingSide = tf,
                    Table = tf.PlottingTable,
                    Object = target,
                    Id = 90000 + (target.UniqueID & 0x3FFF)
                };
                tf.PlottingTable.LocalVehicles[target] = veh;
                tf.PlottingTable.Vehicles.Add(veh);
            }

            FieldInfo detField = typeof(Vehicle).GetField("DetectedPosition", ProbeHelpers.AnyFlags);
            FieldInfo extField = typeof(Vehicle).GetField("ExtrapolatedPosition", ProbeHelpers.AnyFlags);
            FieldInfo selfField = typeof(Vehicle).GetField("_isSelfCached", ProbeHelpers.AnyFlags);
            GeoPosition geo = target.getGeoPosition();
            object tuple = MakeVehiclePositionEstimateTuple(detField, geo);
            if (tuple != null)
            {
                detField?.SetValue(veh, tuple);
                extField?.SetValue(veh, tuple);
            }
            selfField?.SetValue(veh, true);
            veh.Position.Value = geo;
            veh.IsDormant.Value = false;
            veh.UnitTaskforce.Value = target._taskforce;
            veh.Identified.Value = identified;
            PropertyInfo isClassifiedProp = typeof(Vehicle).GetProperty("IsClassified", ProbeHelpers.AnyFlags);
            if (isClassifiedProp != null && isClassifiedProp.CanWrite)
                isClassifiedProp.SetValue(veh, true);
            return true;
        }

        private static object MakeVehiclePositionEstimateTuple(FieldInfo backingField, GeoPosition geo)
        {
            if (backingField == null)
                return null;
            Type nullableType = backingField.FieldType;
            Type tupleType = Nullable.GetUnderlyingType(nullableType) ?? nullableType;
            Type[] args = tupleType.GetGenericArguments();
            if (args.Length != 3)
                return null;
            object eig = Activator.CreateInstance(args[1]);
            object ent = Activator.CreateInstance(args[2]);
            return Activator.CreateInstance(tupleType, geo, eig, ent);
        }

        private static object ReadAirbaseState(Type stateType, int unitId)
        {
            if (stateType == null) return null;
            FieldInfo fi = stateType.GetField("_airbases", ProbeHelpers.AnyFlags);
            if (!(fi?.GetValue(null) is IDictionary dict) || !dict.Contains(unitId))
                return null;

            object s = dict[unitId];
            if (s == null) return null;
            int replenishing = 0;
            if (ProbeHelpers.GetMember(s, "ReplenishReadyTimes") is IList lst)
                replenishing = lst.Count;

            return new
            {
                initialized = ProbeHelpers.GetMember(s, "Initialized"),
                alert5Quota = ProbeHelpers.GetInt(s, "Alert5Quota"),
                readyAlert5 = ProbeHelpers.GetInt(s, "ReadyAlert5Count"),
                replenishing,
                desiredCap = ProbeHelpers.GetInt(s, "DesiredCapCount"),
                scrubCount = ProbeHelpers.GetInt(s, "ScrubCount"),
                lastScrubReason = ProbeHelpers.GetMember(s, "LastScrubReason")?.ToString() ?? string.Empty,
                lastStrikeKind = ProbeHelpers.GetMember(s, "LastStrikeKind")?.ToString() ?? string.Empty,
                lastTankerRequestTime = Math.Round(ProbeHelpers.GetDouble(s, "LastTankerRequestTime"), 1),
                lastCapPostureUpdateTime = Math.Round(ProbeHelpers.GetDouble(s, "LastCapPostureUpdateTime"), 1)
            };
        }

        private static List<int> CopyIntEnumerable(object maybeEnum)
        {
            var list = new List<int>();
            if (maybeEnum is IEnumerable en)
            {
                foreach (object item in en)
                {
                    if (item != null)
                        list.Add(Convert.ToInt32(item));
                }
            }
            return list;
        }

        private static int CountCollection(Type type, string fieldName)
        {
            if (type == null) return -1;
            FieldInfo fi = type.GetField(fieldName, ProbeHelpers.AnyFlags);
            object val = fi?.GetValue(null);
            if (val == null) return -1;
            if (val is ICollection col)
                return col.Count;
            PropertyInfo countProp = val.GetType().GetProperty("Count", ProbeHelpers.AnyFlags);
            if (countProp != null && countProp.GetValue(val) is int c)
                return c;
            return -1;
        }

        private static bool InvokeStaticBool(Type type, string methodName, object arg)
        {
            if (type == null || arg == null) return false;
            MethodInfo mi = type.GetMethod(methodName, ProbeHelpers.AnyFlags);
            return mi?.Invoke(null, new[] { arg }) is bool b && b;
        }
    }
}
