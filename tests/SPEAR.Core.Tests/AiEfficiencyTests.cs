using System;
using SPEAR.Core;

internal static class AiEfficiencyTests
{
    public static void RunAll()
    {
        CheckDomainEnumContract();
        CheckEmptyCountersAreUnobserved();
        CheckPartialAxesRenormalizeOverall();
        CheckPerfectCountersScoreNearHundred();
        CheckHighOrderThrashingDropsStability();
        CheckLatencyScoringOperationalAndTactical();
        CheckOperationalCadenceIntegration();
        CheckEconomyAndCoordinationPenalties();
        CheckSurvivalSparseSubcomponents();
        CheckInvalidAndExtremeValuesStayFinite();
        CheckZeroGcAllocations();
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    private static void ExpectAllFinite(in AiEfficiencyScores scores, string context)
    {
        Expect(IsFinite(scores.Responsiveness)
            && IsFinite(scores.Stability)
            && IsFinite(scores.Economy)
            && IsFinite(scores.Coordination)
            && IsFinite(scores.Survival)
            && IsFinite(scores.Overall),
            $"{context}: expected all finite scores, got ({scores.Responsiveness}, {scores.Stability}, {scores.Economy}, {scores.Coordination}, {scores.Survival}, Overall={scores.Overall}).");
    }

    private static void ExpectNear(float actual, float expected, float tolerance, string message)
    {
        Expect(Math.Abs(actual - expected) <= tolerance,
            $"{message} (expected {expected:F3} +/- {tolerance:F3}, got {actual:F3}).");
    }

    private static void CheckDomainEnumContract()
    {
        Expect((int)AiDecisionDomain.OperationalAto == 0
            && (int)AiDecisionDomain.OperationalCap == 1
            && (int)AiDecisionDomain.OperationalTanker == 2
            && (int)AiDecisionDomain.PackageTot == 3
            && (int)AiDecisionDomain.EwPositioning == 4
            && (int)AiDecisionDomain.TacticalDefense == 5,
            "AiDecisionDomain enum values drifted from contract.");
        Expect(AiEfficiencyMath.UnobservedScore == -1f, "UnobservedScore must equal -1f.");

        Console.WriteLine("PASS: AiDecisionDomain enum values and UnobservedScore sentinel");
    }

    private static void CheckEmptyCountersAreUnobserved()
    {
        AiEfficiencyCounters empty = default;
        AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in empty);
        ExpectAllFinite(in scores, "Empty counters");
        Expect(scores.Responsiveness == -1f
            && scores.Stability == -1f
            && scores.Economy == -1f
            && scores.Coordination == -1f
            && scores.Survival == -1f
            && scores.Overall == -1f,
            $"Empty counters must report -1f on all 5 axes and Overall, got ({scores.Responsiveness}, {scores.Stability}, {scores.Economy}, {scores.Coordination}, {scores.Survival}, Overall={scores.Overall}).");

        Console.WriteLine("PASS: Empty counters report -1f across all 5 axes and Overall with zero NaNs");
    }

    private static void CheckPartialAxesRenormalizeOverall()
    {
        // Only Responsiveness (80f) and Stability (50f) observed -> Overall = (80 + 50) / 2 = 65f.
        var counters = default(AiEfficiencyCounters)
            .WithOperationalDecision(actualLatencySec: 120f, targetBudgetSec: 120f) // 100f
            .WithOperationalDecision(actualLatencySec: 216f, targetBudgetSec: 120f) // 1.8x -> 60f
            .WithOrderIssued(isThrashed: false)
            .WithOrderIssued(isThrashed: true); // 1 thrash / 2 committed -> 50f

        float firstOp = AiEfficiencyMath.ScoreLatencySample(120f, 120f, isOperational: true);
        float secondOp = AiEfficiencyMath.ScoreLatencySample(216f, 120f, isOperational: true);
        float expectedResp = (firstOp + secondOp) * 0.5f;
        float expectedOverall = (expectedResp + 50f) * 0.5f;

        AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in counters);
        ExpectAllFinite(in scores, "Partial axes");
        ExpectNear(scores.Responsiveness, expectedResp, 0.01f, "Responsiveness mismatch on partial counters");
        ExpectNear(scores.Stability, 50f, 0.01f, "Stability mismatch on partial counters");
        Expect(scores.Economy == -1f && scores.Coordination == -1f && scores.Survival == -1f,
            "Unobserved Economy/Coordination/Survival axes must remain -1f.");
        ExpectNear(scores.Overall, expectedOverall, 0.01f,
            "Overall must re-normalize strictly across observed axes (never dragged toward 0)");

        // Single observed axis (Economy = 100f from anti-suicide scrubs alone) -> Overall = 100f.
        var scrubOnly = default(AiEfficiencyCounters)
            .WithSortieOutcome(viableLaunched: false, suicideScrub: true, bingoMarshalAbort: false, alert5Violation: false)
            .WithSortieOutcome(viableLaunched: false, suicideScrub: true, bingoMarshalAbort: false, alert5Violation: false);
        AiEfficiencyScores scrubScores = AiEfficiencyMath.ComputeScores(in scrubOnly);
        ExpectAllFinite(in scrubScores, "Single observed axis");
        Expect(scrubScores.Responsiveness == -1f && scrubScores.Stability == -1f
            && scrubScores.Coordination == -1f && scrubScores.Survival == -1f,
            "Non-Economy axes must remain -1f.");
        ExpectNear(scrubScores.Economy, 100f, 0.01f, "Anti-suicide scrubs alone must keep Economy healthy at 100f");
        ExpectNear(scrubScores.Overall, 100f, 0.01f, "Single observed axis Overall must equal that axis");

        Console.WriteLine("PASS: Partial and single observed axes re-normalize Overall without zero drag");
    }

    private static void CheckPerfectCountersScoreNearHundred()
    {
        var counters = default(AiEfficiencyCounters)
            .WithOperationalDecision(actualLatencySec: 120f, targetBudgetSec: 120f)
            .WithOperationalDecision(actualLatencySec: 150f, targetBudgetSec: 300f)
            .WithOrderIssued(isThrashed: false)
            .WithOrderIssued(isThrashed: false)
            .WithOrderIssued(isThrashed: false)
            .WithSortieOutcome(viableLaunched: true, suicideScrub: false, bingoMarshalAbort: false, alert5Violation: false)
            .WithSortieOutcome(viableLaunched: true, suicideScrub: false, bingoMarshalAbort: false, alert5Violation: false)
            .WithSortieOutcome(viableLaunched: false, suicideScrub: true, bingoMarshalAbort: false, alert5Violation: false)
            .WithPackageTotSample(absTotErrorSec: 12f, hasSeadElement: true, seadLeadCompliant: true, hasJamElement: true, jamLeadCompliant: true)
            .WithPackageTotSample(absTotErrorSec: 28f, hasSeadElement: true, seadLeadCompliant: true, hasJamElement: true, jamLeadCompliant: true)
            .WithEwWezSample(isWezSafe: true)
            .WithEwWezSample(isWezSafe: true)
            .WithTacticalReaction(succeeded: true, actualLatencySec: 3f, targetBudgetSec: 10f)
            .WithTacticalReaction(succeeded: true, actualLatencySec: 6f, targetBudgetSec: 10f);

        AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in counters);
        ExpectAllFinite(in scores, "Perfect counters");
        Expect(scores.Responsiveness >= 98f && scores.Stability >= 98f && scores.Economy >= 98f
            && scores.Coordination >= 98f && scores.Survival >= 98f && scores.Overall >= 98f,
            $"Perfect counters must score >= 98f across all axes and Overall, got ({scores.Responsiveness}, {scores.Stability}, {scores.Economy}, {scores.Coordination}, {scores.Survival}, Overall={scores.Overall}).");
        Expect(counters.OperationalWithinBudgetCount == 2
            && counters.OperationalStalledCount == 0
            && counters.OperationalPrematureCount == 0
            && counters.TacticalLatencySamples == 2,
            "Operational/tactical classification counts mismatch for perfect counters.");

        Console.WriteLine("PASS: Perfect operational and tactical counters score >= 98f on all axes");
    }

    private static void CheckHighOrderThrashingDropsStability()
    {
        var counters = default(AiEfficiencyCounters);
        for (int i = 0; i < 25; i++)
            counters = counters.WithOrderIssued(isThrashed: i < 20);

        AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in counters);
        ExpectAllFinite(in scores, "Order thrashing");
        Expect(counters.CommittedOrders == 25 && counters.ThrashedOrders == 20,
            $"Expected 25 committed and 20 thrashed orders, got {counters.CommittedOrders}/{counters.ThrashedOrders}.");
        Expect(scores.Stability < 35f, $"20 thrash events on 25 orders must drop Stability below 35f, got {scores.Stability}.");
        ExpectNear(scores.Stability, 20f, 0.01f, "20/25 thrash ratio should score 20f Stability");

        // Thrash recorded without any committed orders must score 0f (not -1f or NaN).
        var orphanThrash = new AiEfficiencyCounters(
            operationalLatencyScoreSum: 0.0,
            operationalLatencySamples: 0,
            operationalWithinBudgetCount: 0,
            operationalStalledCount: 0,
            operationalPrematureCount: 0,
            tacticalLatencyScoreSum: 0.0,
            tacticalLatencySamples: 0,
            committedOrders: 0,
            thrashedOrders: 3,
            viableSortiesLaunched: 0,
            suicideScrubs: 0,
            bingoMarshalAborts: 0,
            alert5Violations: 0,
            totErrorSecSum: 0.0,
            totSamples: 0,
            seadLeadCompliant: 0,
            seadLeadTotal: 0,
            jamLeadCompliant: 0,
            jamLeadTotal: 0,
            ewWezSafeSamples: 0,
            ewWezViolatedSamples: 0,
            tacticalReactionSuccesses: 0,
            tacticalReactionTotal: 0);
        AiEfficiencyScores orphanScores = AiEfficiencyMath.ComputeScores(in orphanThrash);
        ExpectAllFinite(in orphanScores, "Orphan thrash");
        Expect(orphanScores.Stability == 0f && orphanScores.Overall == 0f,
            "Thrashed orders with 0 committed must report Stability=0f.");

        Console.WriteLine("PASS: High order thrashing drops Stability below 35f (and orphan thrash scores 0f)");
    }

    private static void CheckLatencyScoringOperationalAndTactical()
    {
        // Fast tactical latency (3s vs 10s crew budget) scores 100f.
        ExpectNear(AiEfficiencyMath.ScoreLatencySample(3f, 10f, isOperational: false), 100f, 0.01f,
            "Fast tactical latency 3s/10s must score 100f");
        ExpectNear(AiEfficiencyMath.ScoreLatencySample(0f, 10f, isOperational: false), 100f, 0.01f,
            "Immediate tactical reflex 0s/10s must score 100f");
        Expect(AiEfficiencyMath.ScoreLatencySample(20f, 10f, isOperational: false) < 75f,
            "Slow tactical latency 20s/10s (>1.5x) must penalize below 75f");
        Expect(AiEfficiencyMath.ScoreLatencySample(35f, 10f, isOperational: false) == 0f,
            "Severely stalled tactical latency 35s/10s must clamp to 0f");

        // Operational latency penalizes BOTH stalled (>1.5x) and unrealistically instant (<0.25x).
        float idealOp = AiEfficiencyMath.ScoreLatencySample(120f, 120f, isOperational: true);
        float lowerBoundOp = AiEfficiencyMath.ScoreLatencySample(75f, 300f, isOperational: true);
        float stalledOp = AiEfficiencyMath.ScoreLatencySample(400f, 120f, isOperational: true);
        float instantOp = AiEfficiencyMath.ScoreLatencySample(5f, 300f, isOperational: true);
        float mildOverOp = AiEfficiencyMath.ScoreLatencySample(150f, 120f, isOperational: true);

        ExpectNear(idealOp, 100f, 0.01f, "On-pace operational latency 120s/120s must score 100f");
        ExpectNear(lowerBoundOp, 100f, 0.01f, "0.25x operational latency bound must score 100f");
        Expect(mildOverOp < 100f && mildOverOp > 75f, $"1.25x operational latency should mildly dip, got {mildOverOp}.");
        Expect(stalledOp < 20f, $"Stalled operational latency 400s/120s must heavily penalize, got {stalledOp}.");
        Expect(instantOp < 20f, $"Unrealistically instant operational latency 5s/300s must heavily penalize, got {instantOp}.");

        // Responsiveness integration with stalled and premature counters.
        var stalledCounters = default(AiEfficiencyCounters)
            .WithOperationalDecision(actualLatencySec: 400f, targetBudgetSec: 120f);
        var instantCounters = default(AiEfficiencyCounters)
            .WithOperationalDecision(actualLatencySec: 5f, targetBudgetSec: 300f);
        Expect(stalledCounters.OperationalStalledCount == 1 && stalledCounters.OperationalWithinBudgetCount == 0
            && AiEfficiencyMath.ComputeScores(in stalledCounters).Responsiveness < 20f,
            "Stalled operational sample must increment stalled count and reduce Responsiveness.");
        Expect(instantCounters.OperationalPrematureCount == 1 && instantCounters.OperationalWithinBudgetCount == 0
            && AiEfficiencyMath.ComputeScores(in instantCounters).Responsiveness < 20f,
            "Premature operational sample must increment premature count and reduce Responsiveness.");

        // Invalid budgets or negative/NaN latencies return UnobservedScore.
        Expect(AiEfficiencyMath.ScoreLatencySample(float.NaN, 120f, true) == -1f
            && AiEfficiencyMath.ScoreLatencySample(10f, float.NaN, false) == -1f
            && AiEfficiencyMath.ScoreLatencySample(10f, 0f, true) == -1f
            && AiEfficiencyMath.ScoreLatencySample(10f, -5f, false) == -1f
            && AiEfficiencyMath.ScoreLatencySample(-1f, 10f, false) == -1f
            && AiEfficiencyMath.ScoreLatencySample(float.PositiveInfinity, 10f, true) == -1f,
            "Invalid latency or non-positive budget must return UnobservedScore (-1f).");

        // WithOperationalDecision ignores invalid samples instead of corrupting counters.
        var untouched = default(AiEfficiencyCounters)
            .WithOperationalDecision(float.NaN, 120f)
            .WithOperationalDecision(10f, 0f);
        Expect(untouched.OperationalLatencySamples == 0
            && AiEfficiencyMath.ComputeScores(in untouched).Responsiveness == -1f,
            "Invalid operational sample must not be recorded.");

        Console.WriteLine("PASS: Operational (stalled & premature) and tactical latency scoring");
    }

    private static void CheckOperationalCadenceIntegration()
    {
        float diff4Budget = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(4); // 120s
        float diff2Budget = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(2); // 300s
        float diff0Budget = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(0); // 480s

        var c4 = default(AiEfficiencyCounters).WithOperationalDecision(diff4Budget, gameDifficulty: 4);
        var c2 = default(AiEfficiencyCounters).WithOperationalDecision(diff2Budget * 0.1f, gameDifficulty: 2);
        var c0 = default(AiEfficiencyCounters).WithOperationalDecision(diff0Budget * 2.5f, gameDifficulty: 0);

        ExpectNear(AiEfficiencyMath.ComputeScores(in c4).Responsiveness, 100f, 0.01f,
            "Difficulty 4 on-budget decision must score 100f");
        Expect(c2.OperationalPrematureCount == 1 && AiEfficiencyMath.ComputeScores(in c2).Responsiveness < 50f,
            "Difficulty 2 premature decision (0.1x of 300s) must penalize Responsiveness.");
        Expect(c0.OperationalStalledCount == 1 && AiEfficiencyMath.ComputeScores(in c0).Responsiveness < 30f,
            "Difficulty 0 stalled decision (2.5x of 480s) must penalize Responsiveness.");

        Console.WriteLine("PASS: Difficulty-derived operational cadence integration (Diff 0/2/4)");
    }

    private static void CheckEconomyAndCoordinationPenalties()
    {
        // TOT scoring curve
        ExpectNear(AiEfficiencyMath.ScoreTotErrorSec(30f), 100f, 0.01f, "+30s TOT error must score ~100f");
        ExpectNear(AiEfficiencyMath.ScoreTotErrorSec(-30f), 100f, 0.01f, "-30s TOT error must score ~100f");
        Expect(AiEfficiencyMath.ScoreTotErrorSec(300f) <= 10f && AiEfficiencyMath.ScoreTotErrorSec(-300f) <= 10f,
            "+/-300s TOT error must produce a low score (<= 10f)");
        Expect(AiEfficiencyMath.ScoreTotErrorSec(float.NaN) == -1f
            && AiEfficiencyMath.ScoreTotErrorSec(float.PositiveInfinity) == -1f,
            "Non-finite TOT error must return UnobservedScore (-1f).");

        // Coordination with only TOT observed
        var goodTot = default(AiEfficiencyCounters).WithPackageTotSample(absTotErrorSec: 25f);
        var badTot = default(AiEfficiencyCounters).WithPackageTotSample(absTotErrorSec: 300f);
        ExpectNear(AiEfficiencyMath.ComputeScores(in goodTot).Coordination, 100f, 0.01f,
            "25s TOT error alone must score 100f Coordination");
        Expect(AiEfficiencyMath.ComputeScores(in badTot).Coordination <= 10f,
            "300s TOT error alone must drop Coordination <= 10f");

        // Coordination with SEAD/Jam lead failures reduces score from 100f even when TOT is tight
        var missedLeads = default(AiEfficiencyCounters)
            .WithPackageTotSample(absTotErrorSec: 15f, hasSeadElement: true, seadLeadCompliant: false, hasJamElement: true, jamLeadCompliant: false);
        AiEfficiencyScores missedLeadScores = AiEfficiencyMath.ComputeScores(in missedLeads);
        Expect(missedLeadScores.Coordination > 0f && missedLeadScores.Coordination < 60f,
            $"Missed SEAD & Jam leads must substantially reduce Coordination, got {missedLeadScores.Coordination}.");

        // Economy: viable launches + suicide scrubs stay healthy (100f), while bingo aborts and Alert-5 violations penalize
        var disciplined = default(AiEfficiencyCounters)
            .WithSortieOutcome(viableLaunched: true, suicideScrub: false, bingoMarshalAbort: false, alert5Violation: false)
            .WithSortieOutcome(viableLaunched: true, suicideScrub: false, bingoMarshalAbort: false, alert5Violation: false)
            .WithSortieOutcome(viableLaunched: false, suicideScrub: true, bingoMarshalAbort: false, alert5Violation: false);
        var wasteful = disciplined
            .WithSortieOutcome(viableLaunched: false, suicideScrub: false, bingoMarshalAbort: true, alert5Violation: false)
            .WithSortieOutcome(viableLaunched: false, suicideScrub: false, bingoMarshalAbort: false, alert5Violation: true);

        ExpectNear(AiEfficiencyMath.ComputeScores(in disciplined).Economy, 100f, 0.01f,
            "Viable sorties + anti-suicide scrubs must score 100f Economy");
        float wastefulEcon = AiEfficiencyMath.ComputeScores(in wasteful).Economy;
        Expect(wastefulEcon < 70f && wastefulEcon > 0f,
            $"Bingo abort + Alert-5 violation must penalize Economy, got {wastefulEcon}.");
        ExpectNear(wastefulEcon, 60f, 0.01f, "3 positive / 5 total events should score 60f Economy");

        Console.WriteLine("PASS: TOT errors, SEAD/Jam leads, anti-suicide scrubs, Bingo aborts, and Alert-5 penalties");
    }

    private static void CheckSurvivalSparseSubcomponents()
    {
        // Zero EW flights, only tactical defense reactions (3/4 = 75f)
        var tacOnly = default(AiEfficiencyCounters)
            .WithTacticalReaction(succeeded: true)
            .WithTacticalReaction(succeeded: true)
            .WithTacticalReaction(succeeded: true)
            .WithTacticalReaction(succeeded: false);
        AiEfficiencyScores tacScores = AiEfficiencyMath.ComputeScores(in tacOnly);
        ExpectNear(tacScores.Survival, 75f, 0.01f, "Tactical-only Survival must ignore unobserved EW WEZ samples");
        Expect(tacScores.Responsiveness == -1f, "Tactical reaction without latency must leave Responsiveness unobserved");

        // Zero tactical reactions, only EW WEZ samples (3 safe / 4 total = 75f)
        var ewOnly = default(AiEfficiencyCounters)
            .WithEwWezSample(isWezSafe: true)
            .WithEwWezSample(isWezSafe: true)
            .WithEwWezSample(isWezSafe: true)
            .WithEwWezSample(isWezSafe: false);
        ExpectNear(AiEfficiencyMath.ComputeScores(in ewOnly).Survival, 75f, 0.01f,
            "EW-only Survival must ignore unobserved tactical reactions");

        // Both EW (100f) and tactical (50f) -> 75f
        var both = default(AiEfficiencyCounters)
            .WithEwWezSample(isWezSafe: true)
            .WithTacticalReaction(succeeded: true)
            .WithTacticalReaction(succeeded: false);
        ExpectNear(AiEfficiencyMath.ComputeScores(in both).Survival, 75f, 0.01f,
            "Combined EW (100f) and tactical (50f) Survival must average to 75f");

        Console.WriteLine("PASS: Survival sparse EW WEZ and tactical reaction sub-components");
    }

    private static void CheckInvalidAndExtremeValuesStayFinite()
    {
        var corrupted = new AiEfficiencyCounters(
            operationalLatencyScoreSum: double.NaN,
            operationalLatencySamples: 2,
            operationalWithinBudgetCount: -1,
            operationalStalledCount: -2,
            operationalPrematureCount: -3,
            tacticalLatencyScoreSum: double.PositiveInfinity,
            tacticalLatencySamples: 1,
            committedOrders: -5,
            thrashedOrders: -2,
            viableSortiesLaunched: -4,
            suicideScrubs: -1,
            bingoMarshalAborts: -3,
            alert5Violations: -2,
            totErrorSecSum: double.NaN,
            totSamples: 2,
            seadLeadCompliant: 5,
            seadLeadTotal: 2,
            jamLeadCompliant: -1,
            jamLeadTotal: 2,
            ewWezSafeSamples: 10,
            ewWezViolatedSamples: -3,
            tacticalReactionSuccesses: 10,
            tacticalReactionTotal: 4);
        AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in corrupted);
        ExpectAllFinite(in scores, "Corrupted counters");
        Expect(scores.Responsiveness >= 0f && scores.Responsiveness <= 100f, "Corrupted Responsiveness out of [0,100].");
        Expect(scores.Stability == -1f && scores.Economy == -1f, "Negative-only Stability/Economy must be unobserved.");
        ExpectNear(scores.Coordination, 50f, 0.01f, "NaN TOT error must be excluded so Coordination reflects only SEAD (100f) and Jam (0f)");
        Expect(scores.Survival >= 0f && scores.Survival <= 100f, "Corrupted Survival out of [0,100].");
        Expect(scores.Overall >= 0f && scores.Overall <= 100f, "Corrupted Overall out of [0,100].");

        // Direct injection of non-finite TotErrorSecSum must never award 100f.
        var nanTotOnly = new AiEfficiencyCounters(
            0.0, 0, 0, 0, 0, 0.0, 0, 0, 0, 0, 0, 0, 0,
            totErrorSecSum: double.NaN, totSamples: 2,
            0, 0, 0, 0, 0, 0, 0, 0);
        Expect(AiEfficiencyMath.ComputeScores(in nanTotOnly).Coordination == -1f,
            "double.NaN TotErrorSecSum alone must leave Coordination unobserved (-1f).");

        var negInfTotOnly = new AiEfficiencyCounters(
            0.0, 0, 0, 0, 0, 0.0, 0, 0, 0, 0, 0, 0, 0,
            totErrorSecSum: double.NegativeInfinity, totSamples: 2,
            0, 0, 0, 0, 0, 0, 0, 0);
        Expect(AiEfficiencyMath.ComputeScores(in negInfTotOnly).Coordination == -1f,
            "double.NegativeInfinity TotErrorSecSum alone must leave Coordination unobserved (-1f).");

        var posInfTotOnly = new AiEfficiencyCounters(
            0.0, 0, 0, 0, 0, 0.0, 0, 0, 0, 0, 0, 0, 0,
            totErrorSecSum: double.PositiveInfinity, totSamples: 2,
            0, 0, 0, 0, 0, 0, 0, 0);
        Expect(AiEfficiencyMath.ComputeScores(in posInfTotOnly).Coordination == 0f,
            "double.PositiveInfinity TotErrorSecSum alone must score 0f (never 100f or -1f).");

        var posInfTotWithLeads = new AiEfficiencyCounters(
            0.0, 0, 0, 0, 0, 0.0, 0, 0, 0, 0, 0, 0, 0,
            totErrorSecSum: double.PositiveInfinity, totSamples: 2,
            seadLeadCompliant: 1, seadLeadTotal: 1,
            jamLeadCompliant: 1, jamLeadTotal: 1,
            0, 0, 0, 0);
        ExpectNear(AiEfficiencyMath.ComputeScores(in posInfTotWithLeads).Coordination, 50f, 0.01f,
            "double.PositiveInfinity TotErrorSecSum must contribute 0f with full TOT weight alongside SEAD/Jam (100f each)");

        // Extreme int.MaxValue inputs must not overflow signed int arithmetic.
        var huge = new AiEfficiencyCounters(
            operationalLatencyScoreSum: 0.0,
            operationalLatencySamples: 0,
            operationalWithinBudgetCount: 0,
            operationalStalledCount: 0,
            operationalPrematureCount: 0,
            tacticalLatencyScoreSum: 0.0,
            tacticalLatencySamples: 0,
            committedOrders: int.MaxValue,
            thrashedOrders: int.MaxValue,
            viableSortiesLaunched: int.MaxValue,
            suicideScrubs: int.MaxValue,
            bingoMarshalAborts: int.MaxValue,
            alert5Violations: int.MaxValue,
            totErrorSecSum: 0.0,
            totSamples: 0,
            seadLeadCompliant: int.MaxValue,
            seadLeadTotal: int.MaxValue,
            jamLeadCompliant: int.MaxValue,
            jamLeadTotal: int.MaxValue,
            ewWezSafeSamples: int.MaxValue,
            ewWezViolatedSamples: int.MaxValue,
            tacticalReactionSuccesses: int.MaxValue,
            tacticalReactionTotal: int.MaxValue);
        AiEfficiencyScores hugeScores = AiEfficiencyMath.ComputeScores(in huge);
        ExpectAllFinite(in hugeScores, "int.MaxValue counters");
        ExpectNear(hugeScores.Stability, 0f, 0.01f, "MaxValue thrash / MaxValue committed must be 0f");
        ExpectNear(hugeScores.Economy, 50f, 0.01f, "Equal MaxValue positive/penalty Economy must be 50f");
        ExpectNear(hugeScores.Survival, 75f, 0.01f, "EW 50% + Tactical 100% Survival must be 75f");

        // Invalid huge finite float ratio must stay finite.
        float extremeLatency = AiEfficiencyMath.ScoreLatencySample(float.MaxValue, 1e-30f, isOperational: true);
        Expect(IsFinite(extremeLatency) && extremeLatency == 0f, $"Extreme ratio must clamp to 0f, got {extremeLatency}.");

        // WithPackageTotSample sanitizes NaN TOT error while preserving valid SEAD/Jam flags.
        var nanTot = default(AiEfficiencyCounters)
            .WithPackageTotSample(float.NaN, hasSeadElement: true, seadLeadCompliant: true);
        Expect(nanTot.TotSamples == 0 && nanTot.SeadLeadTotal == 1 && nanTot.SeadLeadCompliant == 1,
            "NaN TOT error must be skipped without discarding valid SEAD lead observation.");

        Console.WriteLine("PASS: NaN/Infinity/negative/int.MaxValue guards produce zero NaNs and stay bounded");
    }

    private static void CheckZeroGcAllocations()
    {
        const int iterations = 100_000;
        RunLoop();
        long before = GC.GetAllocatedBytesForCurrentThread();
        float sink = RunLoop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Expect(IsFinite(sink) && sink > 0f, $"Zero-GC loop returned unexpected sink {sink}.");
        Expect(allocated == 0, $"AI efficiency scoring math allocated {allocated} bytes.");
        Console.WriteLine($"PASS: {iterations:N0} AI efficiency scoring evaluations allocated {allocated} bytes");

        static float RunLoop()
        {
            float sum = 0f;
            var counters = default(AiEfficiencyCounters);
            for (int i = 0; i < iterations; i++)
            {
                counters = default(AiEfficiencyCounters)
                    .WithOperationalDecision(120f + (i & 63), gameDifficulty: 4)
                    .WithOrderIssued(isThrashed: (i & 7) == 0)
                    .WithSortieOutcome(viableLaunched: true, suicideScrub: (i & 3) == 0, bingoMarshalAbort: (i & 15) == 0, alert5Violation: false)
                    .WithPackageTotSample(15f + (i & 31), hasSeadElement: true, seadLeadCompliant: (i & 1) == 0, hasJamElement: true, jamLeadCompliant: true)
                    .WithEwWezSample(isWezSafe: (i & 7) != 0)
                    .WithTacticalReaction(succeeded: (i & 3) != 0, actualLatencySec: 4f, targetBudgetSec: 10f);
                AiEfficiencyScores scores = AiEfficiencyMath.ComputeScores(in counters);
                sum += scores.Overall;
            }
            return sum;
        }
    }
}
