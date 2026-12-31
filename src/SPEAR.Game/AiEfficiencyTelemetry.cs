using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx.Logging;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.Game
{
    /// <summary>
    /// Shared read-only runtime telemetry ledger, operational [AI-DECISION] logger,
    /// mission-end [AI-EFFICIENCY] scorecard emitter, and MCP JSON probe.
    /// Strictly observational: never mutates Taskforce, ObjectBase, AirStrike, FlightDeck, or AI state.
    /// Main-thread only.
    /// </summary>
    public static class AiEfficiencyTelemetry
    {
        private const int RingCapacity = 64;
        private const double ThrashWindowSec = 15.0;
        private const int OrderPruneThreshold = 256;
        private const int MaxTrackedOrderUnits = 1024;

        private struct DecisionEntry
        {
            public double TimeSec;
            public string ActorName;
            public AiDecisionDomain Domain;
            public string DecisionCode;
            public double LatencySec;
            public double TargetBudgetSec;
            public int Difficulty;
            public string Reason;
        }

        private sealed class TaskforceLedger
        {
            public readonly string Name;
            public readonly string Side;
            public AiEfficiencyCounters Counters;
            public readonly DecisionEntry[] Ring = new DecisionEntry[RingCapacity];
            public int RingHead;
            public int RingCount;
            public readonly Dictionary<int, double> LastOrderTimeByUnit = new Dictionary<int, double>(256);
            public double LastOrderPruneTime = -1.0;

            public TaskforceLedger(string name, string side)
            {
                Name = name;
                Side = side;
            }

            public void PushDecision(in DecisionEntry entry)
            {
                Ring[RingHead] = entry;
                RingHead = (RingHead + 1) % RingCapacity;
                if (RingCount < RingCapacity)
                    RingCount++;
            }

            public void Clear()
            {
                Array.Clear(Ring, 0, Ring.Length);
                RingHead = 0;
                RingCount = 0;
                LastOrderTimeByUnit.Clear();
                LastOrderPruneTime = -1.0;
                Counters = default;
            }
        }

        private static readonly Dictionary<Taskforce, TaskforceLedger> _ledgers =
            new Dictionary<Taskforce, TaskforceLedger>(8);
        private static readonly List<TaskforceLedger> _ledgerList = new List<TaskforceLedger>(8);
        private static readonly List<int> _pruneKeysScratch = new List<int>(64);
        private static readonly StringBuilder _logScratch = new StringBuilder(256);

        private static ManualLogSource? _logger;
        private static bool _enabled;
        private static bool _logDecisions;
        private static bool _hasData;
        private static bool _summaryEmitted;
        private static double _lastMissionTime = -1.0;

        public static bool IsEnabled => _enabled;

        public static void Configure(ManualLogSource? logger, bool enabled, bool logDecisions)
        {
            _logger = logger;
            _enabled = enabled;
            _logDecisions = logDecisions;
        }

        public static void Reset()
        {
            for (int i = 0; i < _ledgerList.Count; i++)
                _ledgerList[i].Clear();

            _ledgers.Clear();
            _ledgerList.Clear();
            _pruneKeysScratch.Clear();
            _hasData = false;
            _summaryEmitted = false;
            _lastMissionTime = -1.0;
        }

        public static void SyncMissionClockWithoutReset(double now)
        {
            if (IsFinite(now) && now >= 0.0)
                _lastMissionTime = now;
        }

        public static void RecordOperationalDecision(
            Taskforce? tf,
            string? actorName,
            AiDecisionDomain domain,
            string? decisionCode,
            double actualLatencySec,
            double targetBudgetSec,
            int difficulty,
            string? reason)
        {
            if (!_enabled || tf == null)
                return;

            double now = CheckMissionClockRewind();
            TaskforceLedger ledger = GetOrCreateLedger(tf);
            string safeActor = string.IsNullOrEmpty(actorName) ? "Unknown" : actorName!;
            string safeCode = string.IsNullOrEmpty(decisionCode) ? "UNKNOWN" : decisionCode!;
            string safeReason = reason ?? string.Empty;

            ledger.Counters = ledger.Counters.WithOperationalDecision(
                (float)actualLatencySec,
                (float)targetBudgetSec);

            var entry = new DecisionEntry
            {
                TimeSec = now,
                ActorName = safeActor,
                Domain = domain,
                DecisionCode = safeCode,
                LatencySec = actualLatencySec,
                TargetBudgetSec = targetBudgetSec,
                Difficulty = difficulty,
                Reason = safeReason
            };
            ledger.PushDecision(in entry);
            _hasData = true;

            if (!_logDecisions || _logger == null)
                return;

            _logScratch.Clear();
            _logScratch.Append("[AI-DECISION][T=");
            AppendClockHms(_logScratch, now);
            _logScratch.Append("][");
            _logScratch.Append(ledger.Name);
            _logScratch.Append("][");
            _logScratch.Append(safeActor);
            _logScratch.Append("][");
            _logScratch.Append(FormatDomain(domain));
            _logScratch.Append("] ");
            _logScratch.Append(safeCode);
            _logScratch.Append(" (latency=");
            AppendSecondsOrNa(_logScratch, actualLatencySec);
            _logScratch.Append(" / target=");
            AppendSecondsOrNa(_logScratch, targetBudgetSec);
            _logScratch.Append(" @ Diff=");
            _logScratch.Append(difficulty.ToString(CultureInfo.InvariantCulture));
            _logScratch.Append(") | Reason: ");
            _logScratch.Append(safeReason);
            _logger.LogInfo(_logScratch.ToString());
        }

        public static void RecordOrderIssued(
            Taskforce? tf,
            int unitUid,
            double nowSec,
            bool isReplacementOrCancel)
        {
            if (!_enabled || tf == null)
                return;

            CheckMissionClockRewind();
            TaskforceLedger ledger = GetOrCreateLedger(tf);

            bool isThrashed = false;
            if (IsFinite(nowSec) && nowSec >= 0.0)
            {
                if (ledger.LastOrderTimeByUnit.TryGetValue(unitUid, out double prevOrderTime))
                {
                    if (isReplacementOrCancel
                        && IsFinite(prevOrderTime)
                        && nowSec >= prevOrderTime
                        && (nowSec - prevOrderTime) <= ThrashWindowSec)
                    {
                        isThrashed = true;
                    }

                    if (!IsFinite(prevOrderTime) || nowSec >= prevOrderTime)
                        ledger.LastOrderTimeByUnit[unitUid] = nowSec;
                }
                else
                {
                    PruneStaleOrdersIfNeeded(ledger, nowSec);
                    if (ledger.LastOrderTimeByUnit.Count < MaxTrackedOrderUnits)
                        ledger.LastOrderTimeByUnit[unitUid] = nowSec;
                }
            }

            bool isCommitted = !isReplacementOrCancel;
            if (!isCommitted && !isThrashed)
                return;

            ledger.Counters = ledger.Counters.WithOrderIssued(isThrashed, isCommitted);
            _hasData = true;
        }

        public static void RecordSortieOutcome(
            Taskforce? tf,
            bool viableLaunched,
            bool suicideScrubbed,
            bool bingoOrMarshalAbort,
            bool alert5Violation)
        {
            if (!_enabled || tf == null)
                return;
            if (!viableLaunched && !suicideScrubbed && !bingoOrMarshalAbort && !alert5Violation)
                return;

            CheckMissionClockRewind();
            TaskforceLedger ledger = GetOrCreateLedger(tf);
            ledger.Counters = ledger.Counters.WithSortieOutcome(
                viableLaunched,
                suicideScrubbed,
                bingoOrMarshalAbort,
                alert5Violation);
            _hasData = true;
        }

        public static void RecordPackageTotSample(
            Taskforce? tf,
            float totErrorSec,
            bool seadLeadCompliant,
            bool jamLeadCompliant)
        {
            RecordPackageTotSample(
                tf,
                totErrorSec,
                hasSeadElement: true,
                seadLeadCompliant: seadLeadCompliant,
                hasJamElement: true,
                jamLeadCompliant: jamLeadCompliant);
        }

        public static void RecordPackageTotSample(
            Taskforce? tf,
            float totErrorSec,
            bool hasSeadElement,
            bool seadLeadCompliant,
            bool hasJamElement,
            bool jamLeadCompliant)
        {
            if (!_enabled || tf == null)
                return;
            if (!IsFinite(totErrorSec) && !hasSeadElement && !hasJamElement)
                return;

            CheckMissionClockRewind();
            TaskforceLedger ledger = GetOrCreateLedger(tf);
            ledger.Counters = ledger.Counters.WithPackageTotSample(
                totErrorSec,
                hasSeadElement: hasSeadElement,
                seadLeadCompliant: seadLeadCompliant,
                hasJamElement: hasJamElement,
                jamLeadCompliant: jamLeadCompliant);
            _hasData = true;
        }

        public static void RecordEwWezSample(Taskforce? tf, bool outsideWez)
        {
            if (!_enabled || tf == null)
                return;

            CheckMissionClockRewind();
            TaskforceLedger ledger = GetOrCreateLedger(tf);
            ledger.Counters = ledger.Counters.WithEwWezSample(outsideWez);
            _hasData = true;
        }

        public static void RecordTacticalReaction(
            Taskforce? tf,
            float latencySec,
            float crewBudgetSec,
            bool succeeded)
        {
            if (!_enabled || tf == null)
                return;

            double now = CheckMissionClockRewind();
            TaskforceLedger ledger = GetOrCreateLedger(tf);
            ledger.Counters = ledger.Counters.WithTacticalReaction(succeeded, latencySec, crewBudgetSec);
            _hasData = true;

            if (!_logDecisions || _logger == null)
                return;

            _logScratch.Clear();
            _logScratch.Append("[AI-TACTICAL][T=");
            AppendClockHms(_logScratch, now);
            _logScratch.Append("][");
            _logScratch.Append(ledger.Name);
            _logScratch.Append("][");
            _logScratch.Append(FormatDomain(AiDecisionDomain.TacticalDefense));
            _logScratch.Append("] latency=");
            AppendSecondsOrNa(_logScratch, latencySec);
            _logScratch.Append(" / budget=");
            AppendSecondsOrNa(_logScratch, crewBudgetSec);
            _logScratch.Append(" | succeeded=");
            _logScratch.Append(succeeded ? "true" : "false");
            _logger.LogDebug(_logScratch.ToString());
        }

        public static void EmitMissionSummary()
        {
            if (!_hasData || _summaryEmitted || _logger == null || _ledgerList.Count == 0)
                return;

            _summaryEmitted = true;
            double summaryTime = _lastMissionTime >= 0.0 ? _lastMissionTime : ReadMissionTime();

            for (int i = 0; i < _ledgerList.Count; i++)
            {
                TaskforceLedger ledger = _ledgerList[i];
                AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in ledger.Counters);

                _logScratch.Clear();
                _logScratch.Append("[AI-EFFICIENCY][");
                _logScratch.Append(ledger.Name);
                _logScratch.Append("][Summary @ T=");
                AppendClockHms(_logScratch, summaryTime);
                _logScratch.Append("] Overall: ");
                AppendScoreSummary(_logScratch, scores.Overall);
                _logScratch.Append(" | Responsiveness: ");
                AppendScoreSummary(_logScratch, scores.Responsiveness);
                _logScratch.Append(" | Stability: ");
                AppendScoreSummary(_logScratch, scores.Stability);
                _logScratch.Append(" | Economy: ");
                AppendScoreSummary(_logScratch, scores.Economy);
                _logScratch.Append(" | Coordination: ");
                AppendScoreSummary(_logScratch, scores.Coordination);
                _logScratch.Append(" | Survival: ");
                AppendScoreSummary(_logScratch, scores.Survival);
                _logger.LogInfo(_logScratch.ToString());
            }
        }

        /// <summary>
        /// Reflection-callable probe for SeaPowerAgyMCP invoke_mod_probe.
        /// Returns per-taskforce scores, raw counters, and recent [AI-DECISION] entries as valid JSON.
        /// </summary>
        public static string GetReportJson()
        {
            var sb = new StringBuilder(1024);
            sb.Append("{\"enabled\":");
            sb.Append(_enabled ? "true" : "false");
            sb.Append(",\"logDecisions\":");
            sb.Append(_logDecisions ? "true" : "false");
            sb.Append(",\"hasData\":");
            sb.Append(_hasData ? "true" : "false");
            sb.Append(",\"summaryEmitted\":");
            sb.Append(_summaryEmitted ? "true" : "false");
            sb.Append(",\"missionTime\":");
            AppendJsonDouble(sb, _lastMissionTime >= 0.0 ? _lastMissionTime : 0.0);
            sb.Append(",\"taskforces\":[");

            for (int i = 0; i < _ledgerList.Count; i++)
            {
                if (i > 0)
                    sb.Append(',');

                TaskforceLedger ledger = _ledgerList[i];
                AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in ledger.Counters);
                ref readonly AiEfficiencyCounters c = ref ledger.Counters;

                sb.Append("{\"name\":\"");
                AppendJsonEscaped(sb, ledger.Name);
                sb.Append("\",\"side\":\"");
                AppendJsonEscaped(sb, ledger.Side);
                sb.Append("\",\"scores\":{\"overall\":");
                AppendJsonScore(sb, scores.Overall);
                sb.Append(",\"responsiveness\":");
                AppendJsonScore(sb, scores.Responsiveness);
                sb.Append(",\"stability\":");
                AppendJsonScore(sb, scores.Stability);
                sb.Append(",\"economy\":");
                AppendJsonScore(sb, scores.Economy);
                sb.Append(",\"coordination\":");
                AppendJsonScore(sb, scores.Coordination);
                sb.Append(",\"survival\":");
                AppendJsonScore(sb, scores.Survival);
                sb.Append("},\"counters\":{\"operationalLatencyScoreSum\":");
                AppendJsonDouble(sb, c.OperationalLatencyScoreSum);
                sb.Append(",\"operationalLatencySamples\":");
                sb.Append(c.OperationalLatencySamples);
                sb.Append(",\"operationalWithinBudgetCount\":");
                sb.Append(c.OperationalWithinBudgetCount);
                sb.Append(",\"operationalStalledCount\":");
                sb.Append(c.OperationalStalledCount);
                sb.Append(",\"operationalPrematureCount\":");
                sb.Append(c.OperationalPrematureCount);
                sb.Append(",\"tacticalLatencyScoreSum\":");
                AppendJsonDouble(sb, c.TacticalLatencyScoreSum);
                sb.Append(",\"tacticalLatencySamples\":");
                sb.Append(c.TacticalLatencySamples);
                sb.Append(",\"committedOrders\":");
                sb.Append(c.CommittedOrders);
                sb.Append(",\"thrashedOrders\":");
                sb.Append(c.ThrashedOrders);
                sb.Append(",\"viableSortiesLaunched\":");
                sb.Append(c.ViableSortiesLaunched);
                sb.Append(",\"suicideScrubs\":");
                sb.Append(c.SuicideScrubs);
                sb.Append(",\"bingoMarshalAborts\":");
                sb.Append(c.BingoMarshalAborts);
                sb.Append(",\"alert5Violations\":");
                sb.Append(c.Alert5Violations);
                sb.Append(",\"totErrorSecSum\":");
                AppendJsonDouble(sb, c.TotErrorSecSum);
                sb.Append(",\"totSamples\":");
                sb.Append(c.TotSamples);
                sb.Append(",\"seadLeadCompliant\":");
                sb.Append(c.SeadLeadCompliant);
                sb.Append(",\"seadLeadTotal\":");
                sb.Append(c.SeadLeadTotal);
                sb.Append(",\"jamLeadCompliant\":");
                sb.Append(c.JamLeadCompliant);
                sb.Append(",\"jamLeadTotal\":");
                sb.Append(c.JamLeadTotal);
                sb.Append(",\"ewWezSafeSamples\":");
                sb.Append(c.EwWezSafeSamples);
                sb.Append(",\"ewWezViolatedSamples\":");
                sb.Append(c.EwWezViolatedSamples);
                sb.Append(",\"tacticalReactionSuccesses\":");
                sb.Append(c.TacticalReactionSuccesses);
                sb.Append(",\"tacticalReactionTotal\":");
                sb.Append(c.TacticalReactionTotal);
                sb.Append("},\"recentDecisions\":[");

                int count = ledger.RingCount;
                int start = count < RingCapacity ? 0 : ledger.RingHead;
                for (int j = 0; j < count; j++)
                {
                    if (j > 0)
                        sb.Append(',');

                    int idx = (start + j) % RingCapacity;
                    ref readonly DecisionEntry entry = ref ledger.Ring[idx];
                    sb.Append("{\"timeSec\":");
                    AppendJsonDouble(sb, entry.TimeSec);
                    sb.Append(",\"actor\":\"");
                    AppendJsonEscaped(sb, entry.ActorName);
                    sb.Append("\",\"domain\":\"");
                    sb.Append(FormatDomain(entry.Domain));
                    sb.Append("\",\"decisionCode\":\"");
                    AppendJsonEscaped(sb, entry.DecisionCode);
                    sb.Append("\",\"latencySec\":");
                    AppendJsonDouble(sb, entry.LatencySec);
                    sb.Append(",\"targetBudgetSec\":");
                    AppendJsonDouble(sb, entry.TargetBudgetSec);
                    sb.Append(",\"difficulty\":");
                    sb.Append(entry.Difficulty);
                    sb.Append(",\"reason\":\"");
                    AppendJsonEscaped(sb, entry.Reason);
                    sb.Append("\"}");
                }

                sb.Append("]}");
            }

            sb.Append("]}");
            return sb.ToString();
        }

        private static double CheckMissionClockRewind()
        {
            double now = ReadMissionTime();
            if (_hasData && _lastMissionTime >= 0.0 && now < _lastMissionTime)
            {
                EmitMissionSummary();
                Reset();
            }

            _lastMissionTime = now;
            return now;
        }

        private static double ReadMissionTime()
        {
            double raw = GameTime.missionElapsedTime;
            return IsFinite(raw) && raw >= 0.0 ? raw : 0.0;
        }

        private static TaskforceLedger GetOrCreateLedger(Taskforce tf)
        {
            if (_ledgers.TryGetValue(tf, out TaskforceLedger? existing))
                return existing;

            string side = tf.Side.ToString();
            string name = tf.DisplayName;
            if (string.IsNullOrWhiteSpace(name))
                name = !string.IsNullOrWhiteSpace(tf._nameInMissionFile) ? tf._nameInMissionFile : side;

            var ledger = new TaskforceLedger(name, side);
            _ledgers[tf] = ledger;
            _ledgerList.Add(ledger);
            return ledger;
        }

        private static void PruneStaleOrdersIfNeeded(TaskforceLedger ledger, double nowSec)
        {
            if (ledger.LastOrderTimeByUnit.Count < OrderPruneThreshold)
                return;
            if (ledger.LastOrderPruneTime >= 0.0 && (nowSec - ledger.LastOrderPruneTime) < ThrashWindowSec)
                return;

            ledger.LastOrderPruneTime = nowSec;
            _pruneKeysScratch.Clear();
            double cutoff = nowSec - ThrashWindowSec;
            foreach (KeyValuePair<int, double> kv in ledger.LastOrderTimeByUnit)
            {
                if (!IsFinite(kv.Value) || kv.Value < cutoff)
                    _pruneKeysScratch.Add(kv.Key);
            }

            for (int i = 0; i < _pruneKeysScratch.Count; i++)
                ledger.LastOrderTimeByUnit.Remove(_pruneKeysScratch[i]);
            _pruneKeysScratch.Clear();
        }

        private static string FormatDomain(AiDecisionDomain domain)
        {
            switch (domain)
            {
                case AiDecisionDomain.OperationalAto:
                    return "OperationalAto";
                case AiDecisionDomain.OperationalCap:
                    return "OperationalCap";
                case AiDecisionDomain.OperationalTanker:
                    return "OperationalTanker";
                case AiDecisionDomain.PackageTot:
                    return "PackageTot";
                case AiDecisionDomain.EwPositioning:
                    return "EwPositioning";
                case AiDecisionDomain.TacticalDefense:
                    return "TacticalDefense";
                default:
                    return "Unknown";
            }
        }

        private static void AppendClockHms(StringBuilder sb, double timeSec)
        {
            long totalSec = IsFinite(timeSec) && timeSec > 0.0 ? (long)Math.Floor(timeSec) : 0L;
            long hours = totalSec / 3600L;
            long mins = (totalSec / 60L) % 60L;
            long secs = totalSec % 60L;
            AppendTwoDigits(sb, hours);
            sb.Append(':');
            AppendTwoDigits(sb, mins);
            sb.Append(':');
            AppendTwoDigits(sb, secs);
        }

        private static void AppendTwoDigits(StringBuilder sb, long value)
        {
            if (value < 10L)
                sb.Append('0');
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendSecondsOrNa(StringBuilder sb, double value)
        {
            if (!IsFinite(value))
            {
                sb.Append("N/A");
                return;
            }

            sb.Append(value.ToString("0.0", CultureInfo.InvariantCulture));
            sb.Append('s');
        }

        private static void AppendScoreSummary(StringBuilder sb, float score)
        {
            if (!IsFinite(score) || score < 0f)
            {
                sb.Append("N/A");
                return;
            }

            int rounded = (int)Math.Round(score, MidpointRounding.AwayFromZero);
            if (rounded < 0)
                rounded = 0;
            else if (rounded > 100)
                rounded = 100;

            sb.Append(rounded.ToString(CultureInfo.InvariantCulture));
            sb.Append("/100");
        }

        private static void AppendJsonScore(StringBuilder sb, float score)
        {
            if (!IsFinite(score) || score < 0f)
            {
                sb.Append("null");
                return;
            }

            sb.Append(score.ToString("0.0", CultureInfo.InvariantCulture));
        }

        private static void AppendJsonDouble(StringBuilder sb, double value)
        {
            if (!IsFinite(value))
            {
                sb.Append("null");
                return;
            }

            sb.Append(value.ToString("0.##", CultureInfo.InvariantCulture));
        }

        private static void AppendJsonEscaped(StringBuilder sb, string? value)
        {
            if (string.IsNullOrEmpty(value))
                return;

            for (int i = 0; i < value!.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\b':
                        sb.Append("\\b");
                        break;
                    case '\f':
                        sb.Append("\\f");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < ' ')
                        {
                            sb.Append("\\u");
                            sb.Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
