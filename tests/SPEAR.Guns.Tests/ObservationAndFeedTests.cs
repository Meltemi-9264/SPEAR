using System;
using SPEAR.Guns;

internal static partial class Program
{
    private static void ObservationAndFeedTests()
    {
        static void NearF(float actual, float expected, string name) =>
            Check(Math.Abs(actual - expected) < 1e-5f, $"{name} {actual} vs {expected}");

        // U01: Own round-tracking radar
        {
            var d = GunObservationModel.Classify(
                hasOwnRoundTrackingRadar: true,
                hasOwnRadar: true,
                hasOwnVisual: true,
                hasThirdPartyVisualSpotter: true,
                usesLocalPlotOnly: false,
                targetSpeedKnots: 28f);
            Check(d.Source == GunObservationSource.OwnRoundTrackingRadar, "U01 source");
            Check(d.CanObserve && d.UsesRoundTracking, "U01 flags");
            NearF(d.SpotCeiling, 0.95f, "U01 ceiling");
            NearF(d.BonusScale, 1.0f, "U01 bonus scale");
            NearF(d.RelayDelaySeconds, 0.0f, "U01 relay delay");
        }

        // U02: Own non-round-tracking radar
        {
            var d = GunObservationModel.Classify(false, true, true, true, false, 20f);
            Check(d.Source == GunObservationSource.OwnRadar, "U02 source");
            Check(d.CanObserve && !d.UsesRoundTracking, "U02 flags");
            NearF(d.SpotCeiling, 0.95f, "U02 ceiling");
            NearF(d.BonusScale, 1.0f, "U02 bonus scale");
            NearF(d.RelayDelaySeconds, 0.0f, "U02 relay delay");
        }

        // U03: Own visual / EO / IR
        {
            var d = GunObservationModel.Classify(false, false, true, true, false, 20f);
            Check(d.Source == GunObservationSource.OwnVisual, "U03 source");
            Check(d.CanObserve && !d.UsesRoundTracking, "U03 flags");
            NearF(d.SpotCeiling, 0.95f, "U03 ceiling");
            NearF(d.BonusScale, 1.0f, "U03 bonus scale");
            NearF(d.RelayDelaySeconds, 0.0f, "U03 relay delay");
        }

        // U04: Third-party visual spotter (stationary / slow <= 5 kt)
        {
            var d0 = GunObservationModel.Classify(false, false, false, true, false, 0f);
            var d5 = GunObservationModel.Classify(false, false, false, true, false, 5f);
            Check(d0.Source == GunObservationSource.ThirdPartySpotter && d5.Source == GunObservationSource.ThirdPartySpotter, "U04 source");
            Check(d0.CanObserve && !d0.UsesRoundTracking, "U04 flags");
            NearF(d0.SpotCeiling, 0.85f, "U04 ceiling 0 kt");
            NearF(d5.SpotCeiling, 0.85f, "U04 ceiling 5 kt");
            NearF(d0.BonusScale, 0.5f, "U04 bonus scale");
            NearF(d0.RelayDelaySeconds, 5.0f, "U04 relay delay");
            NearF(GunObservationModel.ApplySpottedSolution(0.80f, 0.15f, in d0), 0.85f, "U04 caps at 0.85");
            NearF(GunObservationModel.ApplySpottedSolution(0.92f, 0.15f, in d0), 0.92f, "U04 does not degrade higher solution");
        }

        // U05: Third-party visual spotter (moving > 5 kt)
        {
            var dMove = GunObservationModel.Classify(false, false, false, true, false, 5.1f);
            var dFast = GunObservationModel.Classify(false, false, false, true, false, 25f);
            Check(dMove.Source == GunObservationSource.ThirdPartySpotter, "U05 source 5.1 kt");
            NearF(dMove.SpotCeiling, 0.65f, "U05 ceiling 5.1 kt");
            NearF(dFast.SpotCeiling, 0.65f, "U05 ceiling 25 kt");
            NearF(dMove.BonusScale, 0.5f, "U05 bonus scale");
            NearF(dMove.RelayDelaySeconds, 5.0f, "U05 relay delay");
            NearF(GunObservationModel.ApplySpottedSolution(0.60f, 0.15f, in dFast), 0.65f, "U05 caps at 0.65");
        }

        // U06: Unobserved (no sensors, no spotter, OR EW UsesLocalPlotOnly=true)
        {
            var dNone = GunObservationModel.Classify(false, false, false, false, false, 15f);
            var dIsolated = GunObservationModel.Classify(false, false, false, true, true, 0f);
            Check(dNone.Source == GunObservationSource.None && !dNone.CanObserve, "U06 none");
            Check(dIsolated.Source == GunObservationSource.None && !dIsolated.CanObserve, "U06 EW isolated");
            NearF(GunObservationModel.ApplySpottedSolution(0.25f, 0.15f, in dNone), 0.25f, "U06 zero bonus");
        }

        // U07: NeedsSpottingFire gate ceiling transitions
        {
            Check(!GunObservationModel.ShouldAllowSpottingGate(GunObservationSource.None, 0f, 0.95f, true), "U07 None disables gate");
            Check(GunObservationModel.ShouldAllowSpottingGate(GunObservationSource.ThirdPartySpotter, 0.63f, 0.65f, true), "U07 below 0.65 allows");
            Check(!GunObservationModel.ShouldAllowSpottingGate(GunObservationSource.ThirdPartySpotter, 0.645f, 0.65f, true), "U07 at 0.65 exits");
            Check(!GunObservationModel.ShouldAllowSpottingGate(GunObservationSource.ThirdPartySpotter, 0.845f, 0.85f, true), "U07 at 0.85 exits");
            Check(!GunObservationModel.ShouldAllowSpottingGate(GunObservationSource.OwnRadar, 0.945f, 0.95f, true), "U07 at 0.95 exits");
            Check(!GunObservationModel.ShouldAllowSpottingGate(GunObservationSource.OwnRadar, 0.2f, 0.95f, false), "U07 native false preserved");
        }

        // U08 & U09: Mid-flight round-tracking loss deferral (own visual vs third-party spotter)
        {
            var ledger = new GunSplashLedger();
            object tgt = new object();
            object dir = new object();
            bool overflow = ledger.Enqueue(tgt, dir, roundTracking: true, fireTime: 0.0, fullTof: 30f);
            Check(!overflow && ledger.Capacity == 256, "U08 capacity 256");
            Check(ledger.TryPeekMeta(tgt, out var pDir, out bool pRt, out double pFt, out float pTof, out bool pDef), "U08 peek valid");
            Check(ReferenceEquals(pDir, dir) && pRt && pFt == 0.0 && Math.Abs(pTof - 30f) < 1e-6f && !pDef, "U08 peek values");

            ledger.MarkHeadDeferred();
            Check(ledger.TryPeekMeta(tgt, out _, out _, out _, out _, out bool pDef2) && pDef2, "U08 deferred once");
            Check(ledger.TryDequeueValid(tgt, out var dqDir, out bool dqRt) && ReferenceEquals(dqDir, dir) && dqRt, "U08 dequeue");

            var spotter = GunObservationModel.Classify(false, false, false, true, false, 0f);
            double deferredTime = pFt + pTof + spotter.RelayDelaySeconds;
            Near(deferredTime, 35.0, "U09 deferred time with third-party relay");
        }

        // U10: 256-slot high-ROF FIFO + overflow flag + A->B->A generation rejection
        {
            var ledger = new GunSplashLedger();
            object tgtA = new object();
            object tgtB = new object();
            for (int i = 0; i < 256; i++)
            {
                bool ov = ledger.Enqueue(tgtA, null, false, i, 10f);
                Check(!ov, "U10 no overflow up to 256");
            }
            bool overflow257 = ledger.Enqueue(tgtA, null, false, 256, 10f);
            Check(overflow257 && ledger.Count == 256, "U10 257th overflows cleanly");
            Check(ledger.TryPeekMeta(tgtA, out _, out _, out double headFt, out _, out _) && headFt == 1.0, "U10 oldest overwritten");
            ledger.BumpGeneration();
            Check(!ledger.TryPeekMeta(tgtA, out _, out _, out _, out _, out _), "U10 A->B->A peek rejected");
            Check(!ledger.TryDequeueValid(tgtB, out _, out _), "U10 B rejected");
        }

        // U11: Light factor clamping (including Workshop OPTIC_SOSUS NV=10.25)
        {
            Near(GunObservationModel.ClampLightFactor(float.NaN), 0.0, "U11 NaN");
            Near(GunObservationModel.ClampLightFactor(float.NegativeInfinity), 0.0, "U11 -Inf");
            Near(GunObservationModel.ClampLightFactor(-0.5f), 0.0, "U11 negative");
            Near(GunObservationModel.ClampLightFactor(0.5f), 0.5, "U11 mid");
            Near(GunObservationModel.ClampLightFactor(10.25f), 1.0, "U11 OPTIC_SOSUS clamp");
            Near(GunObservationModel.ClampLightFactor(float.PositiveInfinity), 1.0, "U11 +Inf");
            Near(GunObservationModel.LocalSolutionLightMultiplier(0f), 0.15, "U11 dark multiplier");
            Near(GunObservationModel.LocalSolutionLightMultiplier(10.25f), 1.0, "U11 bright multiplier");
        }

        // U12: MK45 20->21 continuous hoist transition (zero 60s blackout)
        {
            var hoist = new GunFeedReplenisher();
            int ready = 20;
            int mag = 600;
            int readyAtShot20 = -1;
            double lastFire = -3.0;
            double gap20To21 = -1.0;

            for (int shot = 1; shot <= 25; shot++)
            {
                double t = (shot - 1) * 3.0;
                ready = hoist.Tick(t, available: true, ready, 20, mag);
                Check(ready > 0, $"U12 shot {shot} has ready round");
                if (shot == 21)
                    gap20To21 = t - lastFire;
                ready--;
                mag--;
                lastFire = t;
                if (shot == 20)
                    readyAtShot20 = ready;
            }

            // During 57 s firing, floor(57 / 3.75) = 15 rounds hoisted; 20 + 15 - 20 = 15 ready after shot 20.
            Check(readyAtShot20 >= 15 && readyAtShot20 <= 16, $"U12 ready at shot 20 was {readyAtShot20}");
            Near(gap20To21, 3.0, "U12 shot 20->21 gap");
            Check(mag == 575, "U12 exact magazine conservation");
        }

        // U13: Sustained drum drain (~100 rounds at 20 rpm demand) -> transitions to 16 rpm (3.75 s/rd)
        {
            var hoist = new GunFeedReplenisher();
            int ready = 20;
            int mag = 600;
            double t = 0.0;
            double lastShotTime = -10.0;
            int shots = 0;
            int hoistPacedShots = 0;
            double maxGap = 0.0;

            while (shots < 120 && t < 600.0)
            {
                ready = hoist.Tick(t, available: true, ready, 20, mag);
                if (ready > 0 && t - lastShotTime >= 3.0 - 1e-9)
                {
                    if (shots > 0)
                    {
                        double gap = t - lastShotTime;
                        if (gap > maxGap) maxGap = gap;
                        if (shots >= 105 && Math.Abs(gap - 3.75) < 0.06)
                            hoistPacedShots++;
                    }
                    ready--;
                    mag--;
                    lastShotTime = t;
                    shots++;
                }
                t += 0.05;
            }

            Check(shots == 120, $"U13 fired 120 continuous shots (got {shots})");
            Check(maxGap <= 3.85, $"U13 zero 60 s blackout (maxGap={maxGap:F2})");
            Check(hoistPacedShots >= 10, $"U13 settled at 3.75 s hoist cadence ({hoistPacedShots})");
            Check(mag == 480, "U13 exact magazine conservation");
        }

        // U14: Idle top-up 10 -> 20 in 37.5 s, accumulator zeroes at cap (no banked round)
        {
            var hoist = new GunFeedReplenisher();
            int ready = hoist.Tick(0.0, true, 10, 20, 500);
            Check(ready == 10, "U14 anchor");
            ready = hoist.Tick(37.4, true, ready, 20, 500);
            Check(ready == 19, "U14 19 before 37.5 s");
            ready = hoist.Tick(37.5, true, ready, 20, 500);
            Check(ready == 20 && hoist.AccumulatorSeconds == 0.0, "U14 full at 37.5 s");
            ready = hoist.Tick(137.5, true, ready, 20, 500);
            Check(ready == 20 && hoist.AccumulatorSeconds == 0.0, "U14 no banked round while full");
        }

        // U15: Low-magazine cap (mag=5, ready=5 -> never exceeds mag, ends at 0)
        {
            var hoist = new GunFeedReplenisher();
            int ready = 5;
            int mag = 5;
            for (int i = 0; i < 5; i++)
            {
                ready = hoist.Tick(i * 10.0, true, ready, 20, mag);
                Check(ready <= mag && ready == mag, $"U15 clamped to mag {mag}");
                ready--;
                mag--;
            }
            ready = hoist.Tick(100.0, true, ready, 20, mag);
            Check(ready == 0 && mag == 0, "U15 empty stays 0");
        }

        // U16: Pause, damage/offline, non-finite & backwards missionTime
        {
            var hoist = new GunFeedReplenisher();
            int ready = hoist.Tick(10.0, true, 10, 20, 500);
            ready = hoist.Tick(13.0, true, ready, 20, 500); // +3.0 s accrued
            Check(ready == 10 && hoist.AccumulatorSeconds > 2.9, "U16 accrued 3.0 s");
            ready = hoist.Tick(313.0, false, ready, 20, 500); // disabled 300 s
            Check(ready == 10 && hoist.AccumulatorSeconds == 0.0, "U16 offline resets accumulator");
            ready = hoist.Tick(314.0, true, ready, 20, 500); // resume
            Check(ready == 10, "U16 zero instant rounds on repair");
            ready = hoist.Tick(double.NaN, true, ready, 20, 500);
            Check(ready == 10 && hoist.AccumulatorSeconds == 0.0, "U16 NaN safe");
            ready = hoist.Tick(500.0, true, ready, 20, 500);
            ready = hoist.Tick(400.0, true, ready, 20, 500); // backwards clock
            Check(ready == 10, "U16 backwards time safe");
        }

        // U17: High time compression large dt = 10 s -> +2 rounds, 2.5 s carry
        {
            var hoist = new GunFeedReplenisher();
            int ready = hoist.Tick(0.0, true, 10, 20, 500);
            ready = hoist.Tick(10.0, true, ready, 20, 500);
            Check(ready == 12, $"U17 large dt added 2 rounds (ready={ready})");
            Near(hoist.AccumulatorSeconds, 2.5, "U17 carry 2.5 s");
        }

        // U18: Steady-state 0 B allocation benchmark (10,000 cycles)
        {
            var ledger = new GunSplashLedger();
            var hoist = new GunFeedReplenisher();
            object tgt = new object();
            object dir = new object();
            // Warm up
            for (int i = 0; i < 64; i++)
            {
                var d = GunObservationModel.Classify(true, true, true, false, false, 10f);
                _ = GunObservationModel.ApplySpottedSolution(0.5f, 0.1f, in d);
                _ = ledger.Enqueue(tgt, dir, true, i, 10f);
                _ = ledger.TryDequeueValid(tgt, out _, out _);
                _ = hoist.Tick(i * 0.5, true, 15, 20, 500);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                var d = GunObservationModel.Classify(false, false, false, true, false, 12f);
                _ = GunObservationModel.ShouldAllowSpottingGate(d.Source, 0.5f, d.SpotCeiling, true);
                _ = GunObservationModel.ApplySpottedSolution(0.5f, 0.12f, in d);
                _ = ledger.Enqueue(tgt, dir, false, i, 10f);
                _ = ledger.TryPeekMeta(tgt, out _, out _, out _, out _, out _);
                _ = ledger.TryDequeueValid(tgt, out _, out _);
                _ = hoist.Tick(100.0 + i * 0.1, true, 15, 20, 500);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(alloc == 0, $"U18 zero steady-state allocations (got {alloc} B)");
            Console.WriteLine($"GunObservationModel + GunSplashLedger + GunFeedReplenisher, 10,000 cycles: {alloc} B");
        }
    }
}
