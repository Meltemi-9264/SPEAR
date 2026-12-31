using System;

namespace SPEAR.Core
{
    public enum AiDecisionDomain
    {
        OperationalAto = 0,
        OperationalCap = 1,
        OperationalTanker = 2,
        PackageTot = 3,
        EwPositioning = 4,
        TacticalDefense = 5
    }

    /// <summary>
    /// Immutable value counters feeding the five AI efficiency scoring axes.
    /// Zero heap allocations; safe to hold per taskforce in fixed structs or arrays.
    /// </summary>
    public readonly struct AiEfficiencyCounters
    {
        public readonly double OperationalLatencyScoreSum;
        public readonly int OperationalLatencySamples;
        public readonly int OperationalWithinBudgetCount;
        public readonly int OperationalStalledCount;
        public readonly int OperationalPrematureCount;

        public readonly double TacticalLatencyScoreSum;
        public readonly int TacticalLatencySamples;

        public readonly int CommittedOrders;
        public readonly int ThrashedOrders;

        public readonly int ViableSortiesLaunched;
        public readonly int SuicideScrubs;
        public readonly int BingoMarshalAborts;
        public readonly int Alert5Violations;

        public readonly double TotErrorSecSum;
        public readonly int TotSamples;
        public readonly int SeadLeadCompliant;
        public readonly int SeadLeadTotal;
        public readonly int JamLeadCompliant;
        public readonly int JamLeadTotal;

        public readonly int EwWezSafeSamples;
        public readonly int EwWezViolatedSamples;
        public readonly int TacticalReactionSuccesses;
        public readonly int TacticalReactionTotal;

        public AiEfficiencyCounters(
            double operationalLatencyScoreSum,
            int operationalLatencySamples,
            int operationalWithinBudgetCount,
            int operationalStalledCount,
            int operationalPrematureCount,
            double tacticalLatencyScoreSum,
            int tacticalLatencySamples,
            int committedOrders,
            int thrashedOrders,
            int viableSortiesLaunched,
            int suicideScrubs,
            int bingoMarshalAborts,
            int alert5Violations,
            double totErrorSecSum,
            int totSamples,
            int seadLeadCompliant,
            int seadLeadTotal,
            int jamLeadCompliant,
            int jamLeadTotal,
            int ewWezSafeSamples,
            int ewWezViolatedSamples,
            int tacticalReactionSuccesses,
            int tacticalReactionTotal)
        {
            OperationalLatencyScoreSum = operationalLatencyScoreSum;
            OperationalLatencySamples = operationalLatencySamples;
            OperationalWithinBudgetCount = operationalWithinBudgetCount;
            OperationalStalledCount = operationalStalledCount;
            OperationalPrematureCount = operationalPrematureCount;
            TacticalLatencyScoreSum = tacticalLatencyScoreSum;
            TacticalLatencySamples = tacticalLatencySamples;
            CommittedOrders = committedOrders;
            ThrashedOrders = thrashedOrders;
            ViableSortiesLaunched = viableSortiesLaunched;
            SuicideScrubs = suicideScrubs;
            BingoMarshalAborts = bingoMarshalAborts;
            Alert5Violations = alert5Violations;
            TotErrorSecSum = totErrorSecSum;
            TotSamples = totSamples;
            SeadLeadCompliant = seadLeadCompliant;
            SeadLeadTotal = seadLeadTotal;
            JamLeadCompliant = jamLeadCompliant;
            JamLeadTotal = jamLeadTotal;
            EwWezSafeSamples = ewWezSafeSamples;
            EwWezViolatedSamples = ewWezViolatedSamples;
            TacticalReactionSuccesses = tacticalReactionSuccesses;
            TacticalReactionTotal = tacticalReactionTotal;
        }

        public AiEfficiencyCounters WithOperationalDecision(float actualLatencySec, int gameDifficulty)
        {
            float targetBudgetSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(gameDifficulty);
            return WithOperationalDecision(actualLatencySec, targetBudgetSec);
        }

        public AiEfficiencyCounters WithOperationalDecision(float actualLatencySec, float targetBudgetSec)
        {
            float sampleScore = AiEfficiencyMath.ScoreLatencySample(actualLatencySec, targetBudgetSec, isOperational: true);
            if (sampleScore < 0f)
                return this;

            double ratio = (double)actualLatencySec / targetBudgetSec;
            int withinBudget = OperationalWithinBudgetCount;
            int stalled = OperationalStalledCount;
            int premature = OperationalPrematureCount;

            if (ratio < AiEfficiencyMath.OperationalPrematureRatio)
                premature++;
            else if (ratio > AiEfficiencyMath.StalledLatencyRatio)
                stalled++;
            else
                withinBudget++;

            return new AiEfficiencyCounters(
                OperationalLatencyScoreSum + sampleScore,
                OperationalLatencySamples + 1,
                withinBudget,
                stalled,
                premature,
                TacticalLatencyScoreSum,
                TacticalLatencySamples,
                CommittedOrders,
                ThrashedOrders,
                ViableSortiesLaunched,
                SuicideScrubs,
                BingoMarshalAborts,
                Alert5Violations,
                TotErrorSecSum,
                TotSamples,
                SeadLeadCompliant,
                SeadLeadTotal,
                JamLeadCompliant,
                JamLeadTotal,
                EwWezSafeSamples,
                EwWezViolatedSamples,
                TacticalReactionSuccesses,
                TacticalReactionTotal);
        }

        public AiEfficiencyCounters WithOrderIssued(bool isThrashed, bool isCommitted = true)
        {
            return new AiEfficiencyCounters(
                OperationalLatencyScoreSum,
                OperationalLatencySamples,
                OperationalWithinBudgetCount,
                OperationalStalledCount,
                OperationalPrematureCount,
                TacticalLatencyScoreSum,
                TacticalLatencySamples,
                CommittedOrders + (isCommitted ? 1 : 0),
                ThrashedOrders + (isThrashed ? 1 : 0),
                ViableSortiesLaunched,
                SuicideScrubs,
                BingoMarshalAborts,
                Alert5Violations,
                TotErrorSecSum,
                TotSamples,
                SeadLeadCompliant,
                SeadLeadTotal,
                JamLeadCompliant,
                JamLeadTotal,
                EwWezSafeSamples,
                EwWezViolatedSamples,
                TacticalReactionSuccesses,
                TacticalReactionTotal);
        }

        public AiEfficiencyCounters WithSortieOutcome(
            bool viableLaunched,
            bool suicideScrub,
            bool bingoMarshalAbort,
            bool alert5Violation)
        {
            return new AiEfficiencyCounters(
                OperationalLatencyScoreSum,
                OperationalLatencySamples,
                OperationalWithinBudgetCount,
                OperationalStalledCount,
                OperationalPrematureCount,
                TacticalLatencyScoreSum,
                TacticalLatencySamples,
                CommittedOrders,
                ThrashedOrders,
                ViableSortiesLaunched + (viableLaunched ? 1 : 0),
                SuicideScrubs + (suicideScrub ? 1 : 0),
                BingoMarshalAborts + (bingoMarshalAbort ? 1 : 0),
                Alert5Violations + (alert5Violation ? 1 : 0),
                TotErrorSecSum,
                TotSamples,
                SeadLeadCompliant,
                SeadLeadTotal,
                JamLeadCompliant,
                JamLeadTotal,
                EwWezSafeSamples,
                EwWezViolatedSamples,
                TacticalReactionSuccesses,
                TacticalReactionTotal);
        }

        public AiEfficiencyCounters WithPackageTotSample(
            float absTotErrorSec,
            bool hasSeadElement = false,
            bool seadLeadCompliant = false,
            bool hasJamElement = false,
            bool jamLeadCompliant = false)
        {
            double totSum = TotErrorSecSum;
            int totCount = TotSamples;
            if (!float.IsNaN(absTotErrorSec) && !float.IsInfinity(absTotErrorSec))
            {
                totSum += Math.Abs((double)absTotErrorSec);
                totCount++;
            }

            return new AiEfficiencyCounters(
                OperationalLatencyScoreSum,
                OperationalLatencySamples,
                OperationalWithinBudgetCount,
                OperationalStalledCount,
                OperationalPrematureCount,
                TacticalLatencyScoreSum,
                TacticalLatencySamples,
                CommittedOrders,
                ThrashedOrders,
                ViableSortiesLaunched,
                SuicideScrubs,
                BingoMarshalAborts,
                Alert5Violations,
                totSum,
                totCount,
                SeadLeadCompliant + (hasSeadElement && seadLeadCompliant ? 1 : 0),
                SeadLeadTotal + (hasSeadElement ? 1 : 0),
                JamLeadCompliant + (hasJamElement && jamLeadCompliant ? 1 : 0),
                JamLeadTotal + (hasJamElement ? 1 : 0),
                EwWezSafeSamples,
                EwWezViolatedSamples,
                TacticalReactionSuccesses,
                TacticalReactionTotal);
        }

        public AiEfficiencyCounters WithEwWezSample(bool isWezSafe)
        {
            return new AiEfficiencyCounters(
                OperationalLatencyScoreSum,
                OperationalLatencySamples,
                OperationalWithinBudgetCount,
                OperationalStalledCount,
                OperationalPrematureCount,
                TacticalLatencyScoreSum,
                TacticalLatencySamples,
                CommittedOrders,
                ThrashedOrders,
                ViableSortiesLaunched,
                SuicideScrubs,
                BingoMarshalAborts,
                Alert5Violations,
                TotErrorSecSum,
                TotSamples,
                SeadLeadCompliant,
                SeadLeadTotal,
                JamLeadCompliant,
                JamLeadTotal,
                EwWezSafeSamples + (isWezSafe ? 1 : 0),
                EwWezViolatedSamples + (isWezSafe ? 0 : 1),
                TacticalReactionSuccesses,
                TacticalReactionTotal);
        }

        public AiEfficiencyCounters WithTacticalReaction(
            bool succeeded,
            float actualLatencySec = -1f,
            float targetBudgetSec = -1f)
        {
            double tacSum = TacticalLatencyScoreSum;
            int tacSamples = TacticalLatencySamples;
            float latencyScore = AiEfficiencyMath.ScoreLatencySample(actualLatencySec, targetBudgetSec, isOperational: false);
            if (latencyScore >= 0f)
            {
                tacSum += latencyScore;
                tacSamples++;
            }

            return new AiEfficiencyCounters(
                OperationalLatencyScoreSum,
                OperationalLatencySamples,
                OperationalWithinBudgetCount,
                OperationalStalledCount,
                OperationalPrematureCount,
                tacSum,
                tacSamples,
                CommittedOrders,
                ThrashedOrders,
                ViableSortiesLaunched,
                SuicideScrubs,
                BingoMarshalAborts,
                Alert5Violations,
                TotErrorSecSum,
                TotSamples,
                SeadLeadCompliant,
                SeadLeadTotal,
                JamLeadCompliant,
                JamLeadTotal,
                EwWezSafeSamples,
                EwWezViolatedSamples,
                TacticalReactionSuccesses + (succeeded ? 1 : 0),
                TacticalReactionTotal + 1);
        }
    }

    public readonly struct AiEfficiencyScores
    {
        public readonly float Responsiveness;
        public readonly float Stability;
        public readonly float Economy;
        public readonly float Coordination;
        public readonly float Survival;
        public readonly float Overall;

        public AiEfficiencyScores(
            float responsiveness,
            float stability,
            float economy,
            float coordination,
            float survival,
            float overall)
        {
            Responsiveness = responsiveness;
            Stability = stability;
            Economy = economy;
            Coordination = coordination;
            Survival = survival;
            Overall = overall;
        }
    }

    /// <summary>
    /// Pure, zero-GC five-axis AI efficiency scoring math. Unobserved axes return
    /// <see cref="UnobservedScore"/> (-1f) and are excluded from the re-normalized Overall weight.
    /// </summary>
    public static class AiEfficiencyMath
    {
        public const float UnobservedScore = -1f;

        public const float ResponsivenessWeight = 0.20f;
        public const float StabilityWeight = 0.20f;
        public const float EconomyWeight = 0.20f;
        public const float CoordinationWeight = 0.20f;
        public const float SurvivalWeight = 0.20f;

        public const double OperationalPrematureRatio = 0.25;
        public const double StalledLatencyRatio = 1.50;

        public const double TotIdealErrorSec = 30.0;
        public const double TotMaxErrorSec = 300.0;

        private const double TotSubWeight = 0.50;
        private const double SupportLeadSubWeight = 0.25;

        public static float ScoreOperationalDecisionLatency(float actualLatencySec, int gameDifficulty)
        {
            float targetBudgetSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(gameDifficulty);
            return ScoreLatencySample(actualLatencySec, targetBudgetSec, isOperational: true);
        }

        /// <summary>
        /// Scores a single trigger-to-order latency sample against its reference budget in [0, 100].
        /// Operational samples penalize both stalled (&gt; 1.5x) and unrealistically instant (&lt; 0.25x) orders;
        /// tactical samples reward fast reflexes (&lt;= 1.0x) and penalize slow responses (&gt; 1.5x).
        /// Non-finite/negative latencies or non-positive budgets return <see cref="UnobservedScore"/>.
        /// </summary>
        public static float ScoreLatencySample(float actualLatencySec, float targetBudgetSec, bool isOperational)
        {
            if (!IsFinite(actualLatencySec) || !IsFinite(targetBudgetSec) || actualLatencySec < 0f || targetBudgetSec <= 0f)
                return UnobservedScore;

            double ratio = (double)actualLatencySec / targetBudgetSec;
            if (!IsFinite(ratio))
                return 0f;

            if (isOperational && ratio < OperationalPrematureRatio)
                return ClampScore(100.0 * (ratio / OperationalPrematureRatio));

            if (ratio <= 1.0)
                return 100f;

            if (ratio <= StalledLatencyRatio)
                return ClampScore(100.0 - (ratio - 1.0) * 50.0);

            return ClampScore(75.0 - (ratio - StalledLatencyRatio) * 50.0);
        }

        /// <summary>
        /// Scores absolute TOT arrival error: &lt;= 30 s maps to 100, &gt;= 300 s maps to 0.
        /// Non-finite inputs return <see cref="UnobservedScore"/>.
        /// </summary>
        public static float ScoreTotErrorSec(float totErrorSec)
        {
            if (!IsFinite(totErrorSec))
                return UnobservedScore;

            return ScoreTotErrorDouble(Math.Abs((double)totErrorSec));
        }

        public static AiEfficiencyScores ComputeScores(in AiEfficiencyCounters counters)
        {
            float responsiveness = ComputeResponsiveness(in counters);
            float stability = ComputeStability(in counters);
            float economy = ComputeEconomy(in counters);
            float coordination = ComputeCoordination(in counters);
            float survival = ComputeSurvival(in counters);

            double weightedSum = 0.0;
            double weightTotal = 0.0;
            AccumulateWeighted(responsiveness, ResponsivenessWeight, ref weightedSum, ref weightTotal);
            AccumulateWeighted(stability, StabilityWeight, ref weightedSum, ref weightTotal);
            AccumulateWeighted(economy, EconomyWeight, ref weightedSum, ref weightTotal);
            AccumulateWeighted(coordination, CoordinationWeight, ref weightedSum, ref weightTotal);
            AccumulateWeighted(survival, SurvivalWeight, ref weightedSum, ref weightTotal);

            float overall = weightTotal > 0.0
                ? ClampScore(weightedSum / weightTotal)
                : UnobservedScore;

            return new AiEfficiencyScores(responsiveness, stability, economy, coordination, survival, overall);
        }

        private static float ComputeResponsiveness(in AiEfficiencyCounters counters)
        {
            int opSamples = SanitizeNonNegInt(counters.OperationalLatencySamples);
            int tacSamples = SanitizeNonNegInt(counters.TacticalLatencySamples);
            double totalSamples = (double)opSamples + tacSamples;
            if (totalSamples <= 0.0)
                return UnobservedScore;

            double opSum = opSamples > 0 ? SanitizeNonNegDouble(counters.OperationalLatencyScoreSum) : 0.0;
            double tacSum = tacSamples > 0 ? SanitizeNonNegDouble(counters.TacticalLatencyScoreSum) : 0.0;
            return ClampScore((opSum + tacSum) / totalSamples);
        }

        private static float ComputeStability(in AiEfficiencyCounters counters)
        {
            int committed = SanitizeNonNegInt(counters.CommittedOrders);
            int thrashed = SanitizeNonNegInt(counters.ThrashedOrders);
            if (committed == 0 && thrashed == 0)
                return UnobservedScore;
            if (committed == 0)
                return 0f;

            double thrashRatio = (double)thrashed / committed;
            return ClampScore(100.0 * (1.0 - thrashRatio));
        }

        private static float ComputeEconomy(in AiEfficiencyCounters counters)
        {
            double positive = (double)SanitizeNonNegInt(counters.ViableSortiesLaunched)
                + SanitizeNonNegInt(counters.SuicideScrubs);
            double penalty = (double)SanitizeNonNegInt(counters.BingoMarshalAborts)
                + SanitizeNonNegInt(counters.Alert5Violations);
            double total = positive + penalty;
            if (total <= 0.0)
                return UnobservedScore;

            return ClampScore(100.0 * (positive / total));
        }

        private static float ComputeCoordination(in AiEfficiencyCounters counters)
        {
            double weightedSum = 0.0;
            double weightTotal = 0.0;

            int totSamples = SanitizeNonNegInt(counters.TotSamples);
            if (totSamples > 0)
            {
                double totErrSum = counters.TotErrorSecSum;
                if (double.IsPositiveInfinity(totErrSum))
                {
                    weightTotal += TotSubWeight;
                }
                else if (!double.IsNaN(totErrSum) && !double.IsNegativeInfinity(totErrSum))
                {
                    double meanAbsErrSec = Math.Max(0.0, totErrSum) / totSamples;
                    weightedSum += ScoreTotErrorDouble(meanAbsErrSec) * TotSubWeight;
                    weightTotal += TotSubWeight;
                }
            }

            int seadTotal = SanitizeNonNegInt(counters.SeadLeadTotal);
            if (seadTotal > 0)
            {
                int seadCompliant = Math.Clamp(SanitizeNonNegInt(counters.SeadLeadCompliant), 0, seadTotal);
                weightedSum += (100.0 * seadCompliant / seadTotal) * SupportLeadSubWeight;
                weightTotal += SupportLeadSubWeight;
            }

            int jamTotal = SanitizeNonNegInt(counters.JamLeadTotal);
            if (jamTotal > 0)
            {
                int jamCompliant = Math.Clamp(SanitizeNonNegInt(counters.JamLeadCompliant), 0, jamTotal);
                weightedSum += (100.0 * jamCompliant / jamTotal) * SupportLeadSubWeight;
                weightTotal += SupportLeadSubWeight;
            }

            return weightTotal > 0.0 ? ClampScore(weightedSum / weightTotal) : UnobservedScore;
        }

        private static float ComputeSurvival(in AiEfficiencyCounters counters)
        {
            double subSum = 0.0;
            int subCount = 0;

            int ewSafe = SanitizeNonNegInt(counters.EwWezSafeSamples);
            int ewViolated = SanitizeNonNegInt(counters.EwWezViolatedSamples);
            double ewTotal = (double)ewSafe + ewViolated;
            if (ewTotal > 0.0)
            {
                subSum += 100.0 * (ewSafe / ewTotal);
                subCount++;
            }

            int tacTotal = SanitizeNonNegInt(counters.TacticalReactionTotal);
            if (tacTotal > 0)
            {
                int tacSuccess = Math.Clamp(SanitizeNonNegInt(counters.TacticalReactionSuccesses), 0, tacTotal);
                subSum += 100.0 * tacSuccess / tacTotal;
                subCount++;
            }

            return subCount > 0 ? ClampScore(subSum / subCount) : UnobservedScore;
        }

        private static float ScoreTotErrorDouble(double absErrSec)
        {
            if (!IsFinite(absErrSec))
                return UnobservedScore;
            if (absErrSec <= TotIdealErrorSec)
                return 100f;
            if (absErrSec >= TotMaxErrorSec)
                return 0f;

            return ClampScore(100.0 * (TotMaxErrorSec - absErrSec) / (TotMaxErrorSec - TotIdealErrorSec));
        }

        private static void AccumulateWeighted(float score, float weight, ref double weightedSum, ref double weightTotal)
        {
            if (score < 0f || !IsFinite(score))
                return;

            weightedSum += (double)score * weight;
            weightTotal += weight;
        }

        private static float ClampScore(double value)
        {
            if (!IsFinite(value))
                return 0f;

            return (float)Math.Clamp(value, 0.0, 100.0);
        }

        private static int SanitizeNonNegInt(int value)
        {
            return value > 0 ? value : 0;
        }

        private static double SanitizeNonNegDouble(double value)
        {
            return IsFinite(value) && value > 0.0 ? value : 0.0;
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
