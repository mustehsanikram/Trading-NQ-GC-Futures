using System;
using NinjaTrader.NinjaScript.NQSuite;
using Xunit;

namespace NQAdaptiveTrendPullbackV1.Tests
{
    public class StopCalculatorTests
    {
        private const double Tick = 0.25;

        [Fact]
        public void AtrStopWinsWhenLargest()
        {
            // ATR 4 x 1.5 = 6 pts = 24 ticks; structural 18 ticks; minimum 20.
            StopPlan p = StopCalculator.Compute(new StrategyConfiguration(), true, 103.5, 99.0, 4.0, Tick);
            Assert.True(p.Accepted);
            Assert.Equal(24, p.StopTicks);
            Assert.Equal(97.5, p.PlannedStopPrice);
        }

        [Fact]
        public void StructuralStopWinsWhenLargest()
        {
            StopPlan p = StopCalculator.Compute(new StrategyConfiguration(), true, 103.5, 90.0, 4.0, Tick);
            Assert.True(p.Accepted);
            Assert.Equal(54, p.StopTicks);
        }

        [Fact]
        public void MinimumStopApplies()
        {
            StopPlan p = StopCalculator.Compute(new StrategyConfiguration(), true, 103.5, 99.0, 2.0, Tick); // ATR 12 ticks
            Assert.Equal(20, p.StopTicks);
        }

        [Fact]
        public void StopWiderThanTheHardCapIsRejectedNotShrunk()
        {
            StopPlan p = StopCalculator.Compute(new StrategyConfiguration(), true, 103.5, 80.0, 4.0, Tick); // 94 ticks
            Assert.False(p.Accepted);
            Assert.Equal(StopRejection.StopTooWide, p.Reason);
            StrategyConfiguration c = new StrategyConfiguration();
            StopPlan atrWide = StopCalculator.Compute(c, true, 103.5, 99.0, 14.0, Tick); // ATR 84 ticks
            Assert.Equal(StopRejection.StopTooWide, atrWide.Reason);
        }

        [Fact]
        public void ExactlyEightyTicksIsAllowed()
        {
            StopPlan p = StopCalculator.Compute(new StrategyConfiguration(), true, 100.0, 80.0, 4.0, Tick); // 80 ticks
            Assert.True(p.Accepted);
            Assert.Equal(80, p.StopTicks);
        }

        [Fact]
        public void AtrStopOffUsesTheMaximum()
        {
            StrategyConfiguration c = new StrategyConfiguration(); c.UseATRStop = false;
            StopPlan p = StopCalculator.Compute(c, true, 103.5, 99.0, 4.0, Tick);
            Assert.Equal(80, p.StopTicks);
            c.MaxStopLossTicks = 60;
            Assert.Equal(60, StopCalculator.Compute(c, true, 103.5, 99.0, 4.0, Tick).StopTicks);
        }

        [Fact]
        public void ShortStopsMirrorLongs()
        {
            StopPlan p = StopCalculator.Compute(new StrategyConfiguration(), false, 96.5, 101.0, 4.0, Tick);
            Assert.Equal(24, p.StopTicks);
            Assert.Equal(102.5, p.PlannedStopPrice);
        }

        [Fact]
        public void StructureOnTheWrongSideIsRejected()
        {
            Assert.Equal(StopRejection.InvalidStructure, StopCalculator.Compute(new StrategyConfiguration(), true, 100.0, 101.0, 4.0, Tick).Reason);
            Assert.Equal(StopRejection.InvalidStructure, StopCalculator.Compute(new StrategyConfiguration(), false, 100.0, 99.0, 4.0, Tick).Reason);
        }

        [Fact]
        public void BadNumbersAreRejected()
        {
            StrategyConfiguration c = new StrategyConfiguration();
            Assert.Equal(StopRejection.InvalidInput, StopCalculator.Compute(c, true, 100, 99, 0, Tick).Reason);
            Assert.Equal(StopRejection.InvalidInput, StopCalculator.Compute(c, true, 100, 99, 4, 0).Reason);
            Assert.Equal(StopRejection.InvalidInput, StopCalculator.Compute(c, true, double.NaN, 99, 4, Tick).Reason);
            Assert.Equal(StopRejection.InvalidInput, StopCalculator.Compute(c, true, 100, double.NaN, 4, Tick).Reason);
        }

        [Fact]
        public void EntryPlanStopMarketUsesSignalPrice()
        {
            SignalResult s = new SignalResult { IsLong = true, IsValid = true, EntryPrice = 103.5, SignalBarHigh = 103.0, SignalBarLow = 100.25 };
            EntryPlan p = StopCalculator.PlanEntry(new StrategyConfiguration(), s, Tick);
            Assert.Equal(EntryOrderType.StopMarket, p.Type);
            Assert.Equal(103.5, p.Price);
        }

        [Fact]
        public void EntryPlanLimitRestsInsideTheSignalBar()
        {
            StrategyConfiguration c = new StrategyConfiguration(); c.EnableLimitEntries = true;
            SignalResult l = new SignalResult { IsLong = true, IsValid = true, EntryPrice = 103.5, SignalBarHigh = 103.0, SignalBarLow = 100.25 };
            SignalResult s = new SignalResult { IsLong = false, IsValid = true, EntryPrice = 96.5, SignalBarHigh = 99.75, SignalBarLow = 97.0 };
            EntryPlan lp = StopCalculator.PlanEntry(c, l, Tick);
            EntryPlan sp = StopCalculator.PlanEntry(c, s, Tick);
            Assert.Equal(EntryOrderType.Limit, lp.Type);
            Assert.Equal(102.5, lp.Price);
            Assert.Equal(97.5, sp.Price);
        }
    }

    public class PositionManagerTests
    {
        private const double Tick = 0.25;

        [Fact]
        public void BreakEvenMovesLongStopUp()
        {
            StopAmendment a = PositionManager.EvaluateBreakEven(true, 20000, 19994, 20010, 2, Tick);
            Assert.True(a.Amend);
            Assert.Equal(20000.5, a.Price);
        }

        [Fact]
        public void BreakEvenMovesShortStopDown()
        {
            StopAmendment a = PositionManager.EvaluateBreakEven(false, 20000, 20006, 19990, 2, Tick);
            Assert.True(a.Amend);
            Assert.Equal(19999.5, a.Price);
        }

        [Fact]
        public void BreakEvenNeverLoosensOrResends()
        {
            Assert.False(PositionManager.EvaluateBreakEven(true, 20000, 20001, 20010, 2, Tick).Amend);   // already tighter
            Assert.False(PositionManager.EvaluateBreakEven(true, 20000, 20000.5, 20010, 2, Tick).Amend); // identical
            Assert.False(PositionManager.EvaluateBreakEven(false, 20000, 19999, 19990, 2, Tick).Amend);
        }

        [Fact]
        public void BreakEvenSkippedWhenItWouldSitAtOrThroughTheMarket()
        {
            Assert.False(PositionManager.EvaluateBreakEven(true, 20000, 19994, 20000.5, 2, Tick).Amend);
            Assert.False(PositionManager.EvaluateBreakEven(true, 20000, 19994, 20000.25, 2, Tick).Amend);
            Assert.True(PositionManager.EvaluateBreakEven(true, 20000, 19994, 20000.75, 2, Tick).Amend);
            Assert.False(PositionManager.EvaluateBreakEven(false, 20000, 20006, 19999.75, 2, Tick).Amend);
        }

        [Fact]
        public void TrailingWaitsForActivation()
        {
            Assert.False(PositionManager.EvaluateTrailing(true, 20000, 20005, 19994, 20004, 40, 20, 4, Tick).Amend);
            StopAmendment a = PositionManager.EvaluateTrailing(true, 20000, 20015, 19994, 20012, 40, 20, 4, Tick);
            Assert.True(a.Amend);
            Assert.Equal(20010, a.Price);
        }

        [Fact]
        public void TrailingRespectsTheStep()
        {
            Assert.True(PositionManager.EvaluateTrailing(true, 20000, 20015, 20008.5, 20012, 40, 20, 4, Tick).Amend);
            Assert.False(PositionManager.EvaluateTrailing(true, 20000, 20015, 20009.5, 20012, 40, 20, 4, Tick).Amend);
        }

        [Fact]
        public void TrailingShortMirrors()
        {
            StopAmendment a = PositionManager.EvaluateTrailing(false, 20000, 19985, 20006, 19988, 40, 20, 4, Tick);
            Assert.True(a.Amend);
            Assert.Equal(19990, a.Price);
            Assert.False(PositionManager.EvaluateTrailing(false, 20000, 19995, 20006, 19994, 40, 20, 4, Tick).Amend);
        }

        [Fact]
        public void TrailingNeverMovesBackwardsOrThroughMarket()
        {
            Assert.False(PositionManager.EvaluateTrailing(true, 20000, 20015, 20011, 20012, 40, 20, 4, Tick).Amend); // candidate below stop
            Assert.False(PositionManager.EvaluateTrailing(true, 20000, 20015, 19994, 20009.75, 40, 20, 4, Tick).Amend); // candidate within a tick of market
        }
    }

    public class RiskManagerTests
    {
        private static RiskManager New(Action<StrategyConfiguration> tweak = null)
        {
            StrategyConfiguration c = new StrategyConfiguration();
            if (tweak != null) tweak(c);
            return new RiskManager(c, 5.0);
        }

        private static RiskDecision Check(RiskManager r, int planned = 2, int current = 0, int stopTicks = 24, double unrealized = 0, int bars = int.MaxValue)
        {
            return r.CheckEntry(planned, current, stopTicks, unrealized, bars);
        }

        [Fact]
        public void ConstructorGuards()
        {
            Assert.Throws<ArgumentNullException>(() => new RiskManager(null, 5));
            Assert.Throws<ArgumentException>(() => new RiskManager(new StrategyConfiguration(), 0));
        }

        [Fact]
        public void FreshDayAllowsEntryAndComputesInitialRisk()
        {
            RiskManager r = New();
            Assert.True(Check(r).Allowed);
            Assert.Equal(240.0, r.InitialRiskUsd(24, 2));
        }

        [Fact]
        public void MaxTradesLocksTheDay()
        {
            RiskManager r = New();
            for (int i = 0; i < 4; i++) r.RecordTradeStarted();
            Assert.True(r.IsLocked);
            Assert.Equal(RiskReason.MaxTrades, Check(r).Reason);
        }

        [Fact]
        public void MaxLossesLocksTheDayButWinsAndScratchesDoNot()
        {
            RiskManager r = New();
            r.RecordTradeClosed(200); r.RecordTradeClosed(0); r.RecordTradeClosed(-100);
            Assert.False(r.IsLocked);
            Assert.Equal(1, r.LossesToday);
            r.RecordTradeClosed(-100);
            Assert.Equal(RiskReason.MaxLosses, Check(r).Reason);
        }

        [Fact]
        public void DailyLossBreachLocksAndRequestsFlatten()
        {
            RiskManager r = New();
            r.RecordTradeClosed(-500);
            bool flatten;
            Assert.Equal(RiskReason.None, r.CheckLimits(-299, out flatten));
            Assert.False(flatten);
            Assert.Equal(RiskReason.DailyLoss, r.CheckLimits(-300, out flatten));
            Assert.True(flatten);
            Assert.Equal(RiskReason.DailyLoss, Check(r).Reason);
        }

        [Fact]
        public void FlattenOnDailyLossCanBeDisabled()
        {
            RiskManager r = New(c => c.FlattenOnDailyLoss = false);
            bool flatten;
            Assert.Equal(RiskReason.DailyLoss, r.CheckLimits(-800, out flatten));
            Assert.False(flatten);
        }

        [Fact]
        public void LossLimitOffMeansNoLossLimit()
        {
            RiskManager r = New(c => c.DailyLossLimitUSD = 0);
            r.RecordTradeClosed(-5000);
            Assert.True(Check(r).Allowed);
        }

        [Fact]
        public void InsufficientBudgetRejectsEntry()
        {
            RiskManager r = New();
            r.RecordTradeClosed(-600); // 200 left, trade risks 240
            Assert.Equal(RiskReason.InsufficientBudget, Check(r).Reason);
            Assert.True(Check(r, stopTicks: 20).Allowed); // 200 risk fits exactly
        }

        [Fact]
        public void UnrealizedLossCountsAgainstTheBudget()
        {
            RiskManager r = New();
            Assert.Equal(RiskReason.InsufficientBudget, Check(r, unrealized: -600).Reason);
        }

        [Fact]
        public void ProfitLimitLocksWithoutFlatten()
        {
            RiskManager r = New(c => c.DailyProfitLimitUSD = 500);
            bool flatten;
            Assert.Equal(RiskReason.None, r.CheckLimits(499, out flatten));
            Assert.Equal(RiskReason.DailyProfit, r.CheckLimits(500, out flatten));
            Assert.False(flatten);
            Assert.True(r.IsLocked);
        }

        [Fact]
        public void PositionSizeIsCapped()
        {
            RiskManager r = New();
            Assert.Equal(RiskReason.PositionSize, Check(r, planned: 2, current: 1).Reason);
            Assert.True(Check(r, planned: 1, current: 1).Allowed);
        }

        [Fact]
        public void CooldownBlocksEntriesUntilElapsed()
        {
            RiskManager r = New();
            Assert.Equal(RiskReason.Cooldown, Check(r, bars: 2).Reason);
            Assert.True(Check(r, bars: 3).Allowed);
        }

        [Fact]
        public void DailyResetClearsCountersOnlyWhenFlat()
        {
            RiskManager r = New();
            DateTime d1 = new DateTime(2026, 3, 9);
            Assert.False(r.RollDate(d1, false)); // first date, nothing to reset
            r.RecordTradeStarted(); r.RecordTradeClosed(-100);
            Assert.False(r.RollDate(d1.AddHours(10), false)); // same date
            Assert.False(r.RollDate(d1.AddDays(1), true));    // position still open: no reset
            Assert.Equal(1, r.TradesToday);
            Assert.Equal(d1, r.TradingDate);
            Assert.True(r.RollDate(d1.AddDays(1), false));
            Assert.Equal(0, r.TradesToday);
            Assert.Equal(0, r.LossesToday);
            Assert.Equal(0.0, r.RealizedUsd);
        }

        [Fact]
        public void DailyResetUnlocks()
        {
            RiskManager r = New();
            r.RollDate(new DateTime(2026, 3, 9), false);
            bool f;
            r.CheckLimits(-900, out f);
            Assert.True(r.IsLocked);
            r.RollDate(new DateTime(2026, 3, 10), false);
            Assert.False(r.IsLocked);
            Assert.True(Check(r).Allowed);
        }
    }

    /// <summary>
    /// Order-management scenarios driven through the lifecycle state machine with scripted events. This tests
    /// OUR bookkeeping against NinjaTrader-style event sequences; it does not exercise NinjaTrader itself.
    /// </summary>
    public class TradeLifecycleTests
    {
        private const double Tick = 0.25, TickValue = 5.0;
        private int _id;

        private string Id() { return "x" + (++_id); }

        private static TradeLifecycle New(bool beAfterT1 = true)
        {
            return new TradeLifecycle(Tick, TickValue, beAfterT1);
        }

        // Long, T1 and T2 one contract each, both filled at 20000.
        private TradeLifecycle Open(bool beAfterT1 = true)
        {
            TradeLifecycle t = New(beAfterT1);
            Assert.True(t.Begin(true, 1, 1));
            Assert.True(t.EntrySubmitted());
            Assert.Equal(TradeState.EntryPending, t.State);
            LifecycleResult a = t.OnEntryFill(Id(), Leg.T1, true, 1, 20000);
            Assert.True(a.Accepted); Assert.True(a.TradeStarted);
            Assert.Equal(TradeState.PartiallyFilled, t.State);
            LifecycleResult b = t.OnEntryFill(Id(), Leg.T2, true, 1, 20000);
            Assert.False(b.TradeStarted);
            Assert.Equal(TradeState.PositionOpen, t.State);
            return t;
        }

        [Fact]
        public void BothTargetsReached()
        {
            TradeLifecycle t = Open();
            LifecycleResult r1 = t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010);
            Assert.Equal(LifecycleAction.ActivateBreakEven, r1.Action);
            Assert.Equal(TradeState.Target1Completed, t.State);
            LifecycleResult r2 = t.OnExitFill(Id(), Leg.T2, ExitKind.Target, 1, 20015);
            Assert.Equal(LifecycleAction.TradeClosed, r2.Action);
            Assert.Equal(500.0, r2.NetUsd); // 200 + 300
            Assert.True(r2.IsWin);
            Assert.Equal(TradeState.Idle, t.State);
        }

        [Fact]
        public void BothContractsStopped()
        {
            TradeLifecycle t = Open();
            LifecycleResult a = t.OnExitFill(Id(), Leg.T1, ExitKind.Stop, 1, 19994);
            Assert.Equal(LifecycleAction.None, a.Action); // a stop never triggers breakeven
            LifecycleResult b = t.OnExitFill(Id(), Leg.T2, ExitKind.Stop, 1, 19994);
            Assert.Equal(LifecycleAction.TradeClosed, b.Action);
            Assert.Equal(-240.0, b.NetUsd);
            Assert.True(b.IsLoss);
        }

        [Fact]
        public void T1ReachedThenT2StoppedAtBreakeven()
        {
            TradeLifecycle t = Open();
            t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010);
            LifecycleResult r = t.OnExitFill(Id(), Leg.T2, ExitKind.Stop, 1, 20000.5);
            Assert.Equal(210.0, r.NetUsd); // +200 and +2 ticks
            Assert.True(r.IsWin);
        }

        [Fact]
        public void T1ReachedThenT2StoppedAtOriginalStopWhenBreakevenOff()
        {
            TradeLifecycle t = Open(beAfterT1: false);
            LifecycleResult a = t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010);
            Assert.Equal(LifecycleAction.None, a.Action);
            LifecycleResult r = t.OnExitFill(Id(), Leg.T2, ExitKind.Stop, 1, 19994);
            Assert.Equal(80.0, r.NetUsd); // +200 - 120
        }

        [Fact]
        public void T2ReportedBeforeT1()
        {
            TradeLifecycle t = Open();
            LifecycleResult a = t.OnExitFill(Id(), Leg.T2, ExitKind.Target, 1, 20015);
            Assert.Equal(LifecycleAction.None, a.Action);
            LifecycleResult b = t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010);
            Assert.Equal(LifecycleAction.TradeClosed, b.Action); // nothing left to move to breakeven
            Assert.Equal(500.0, b.NetUsd);
        }

        [Fact]
        public void BreakEvenIsRequestedOnlyOnce()
        {
            TradeLifecycle t = New();
            t.Begin(true, 2, 1); t.EntrySubmitted();
            t.OnEntryFill(Id(), Leg.T1, true, 2, 20000);
            t.OnEntryFill(Id(), Leg.T2, true, 1, 20000);
            Assert.Equal(LifecycleAction.None, t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010).Action); // partial target
            Assert.Equal(LifecycleAction.ActivateBreakEven, t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010).Action);
            Assert.Equal(LifecycleAction.TradeClosed, t.OnExitFill(Id(), Leg.T2, ExitKind.Stop, 1, 20000).Action);
        }

        [Fact]
        public void PartialEntryFillsAverageThePrice()
        {
            TradeLifecycle t = New();
            t.Begin(true, 3, 0); t.EntrySubmitted();
            t.OnEntryFill(Id(), Leg.T1, true, 1, 20000);
            Assert.Equal(TradeState.PartiallyFilled, t.State);
            t.OnEntryFill(Id(), Leg.T1, true, 2, 20000.75);
            Assert.Equal(TradeState.PositionOpen, t.State);
            Assert.Equal(20000.5, t.AverageEntry(Leg.T1), 6);
            Assert.Equal(3, t.OpenQuantity);
        }

        [Fact]
        public void UnfilledLegCancelledLeavesAProtectedPartialPosition()
        {
            TradeLifecycle t = New();
            t.Begin(true, 1, 1); t.EntrySubmitted();
            t.OnEntryFill(Id(), Leg.T1, true, 1, 20000);
            Assert.Equal(TradeState.PartiallyFilled, t.State);
            t.OnEntryEnded(Leg.T2);
            Assert.Equal(TradeState.PositionOpen, t.State);
            Assert.False(t.HasWorkingEntry);
            Assert.Equal(1, t.OpenQuantity);
        }

        [Fact]
        public void PartialTargetFillKeepsTheLegOpen()
        {
            TradeLifecycle t = New();
            t.Begin(true, 2, 0); t.EntrySubmitted();
            t.OnEntryFill(Id(), Leg.T1, true, 2, 20000);
            LifecycleResult a = t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010);
            Assert.Equal(LifecycleAction.None, a.Action);
            Assert.Equal(1, t.OpenQuantityOf(Leg.T1));
            Assert.Equal(TradeState.PositionOpen, t.State);
            LifecycleResult b = t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010);
            Assert.Equal(LifecycleAction.TradeClosed, b.Action);
            Assert.Equal(400.0, b.NetUsd);
        }

        [Fact]
        public void EntryExpiryReturnsToIdleWithoutCountingATrade()
        {
            TradeLifecycle t = New();
            t.Begin(true, 1, 1); t.EntrySubmitted();
            LifecycleResult a = t.OnEntryEnded(Leg.T1);
            Assert.True(a.Accepted);
            Assert.Equal(TradeState.EntryPending, t.State); // T2 entry still working
            t.OnEntryEnded(Leg.T2);
            Assert.Equal(TradeState.Idle, t.State);
            Assert.False(t.HasExposure);
        }

        [Fact]
        public void DuplicateBeginAndDuplicateExecutionsAreIgnored()
        {
            TradeLifecycle t = New();
            Assert.True(t.Begin(true, 1, 1));
            Assert.False(t.Begin(true, 1, 1)); // no second entry campaign while one is active
            t.EntrySubmitted();
            Assert.False(t.EntrySubmitted());
            Assert.True(t.OnEntryFill("e1", Leg.T1, true, 1, 20000).Accepted);
            Assert.False(t.OnEntryFill("e1", Leg.T1, true, 1, 20000).Accepted); // replayed execution
            Assert.Equal(1, t.OpenQuantity);
            t.OnEntryFill("e2", Leg.T2, true, 1, 20000);
            Assert.True(t.OnExitFill("x1", Leg.T1, ExitKind.Target, 1, 20010).Accepted);
            Assert.False(t.OnExitFill("x1", Leg.T1, ExitKind.Target, 1, 20010).Accepted);
            Assert.Equal(1, t.OpenQuantity);
        }

        [Fact]
        public void InvalidEventsAreRejected()
        {
            TradeLifecycle t = New();
            t.Begin(true, 1, 0); t.EntrySubmitted();
            Assert.False(t.OnEntryFill("", Leg.T1, true, 1, 20000).Accepted);
            Assert.False(t.OnEntryFill("a", Leg.T1, true, 0, 20000).Accepted);
            Assert.False(t.OnEntryFill("b", Leg.T1, true, 1, double.NaN).Accepted);
            Assert.False(t.OnExitFill("c", Leg.T1, ExitKind.Stop, 1, 0).Accepted);
            Assert.False(New().Begin(true, 0, 1));
            Assert.False(New().Begin(true, 1, -1));
            Assert.Throws<ArgumentException>(() => new TradeLifecycle(0, 5, true));
        }

        [Fact]
        public void CancelAndFillRaceFillArrivesAfterCancel()
        {
            TradeLifecycle t = New();
            t.Begin(true, 1, 1); t.EntrySubmitted();
            t.OnAllEntriesEnded();
            Assert.Equal(TradeState.Idle, t.State);
            LifecycleResult r = t.OnEntryFill(Id(), Leg.T1, true, 1, 20000);
            Assert.True(r.TradeStarted);
            Assert.Equal(LifecycleAction.FlattenNow, r.Action);
            Assert.Equal(TradeState.ExitPending, t.State);
            LifecycleResult c = t.OnExitFill(Id(), Leg.T1, ExitKind.Flatten, 1, 19999);
            Assert.Equal(LifecycleAction.TradeClosed, c.Action);
            Assert.Equal(-20.0, c.NetUsd);
        }

        [Fact]
        public void LateFillAfterFlattenRequestIsFlattenedToo()
        {
            TradeLifecycle t = New();
            t.Begin(true, 1, 1); t.EntrySubmitted();
            t.OnEntryFill(Id(), Leg.T1, true, 1, 20000);
            Assert.True(t.RequestFlatten());
            Assert.Equal(TradeState.ExitPending, t.State);
            LifecycleResult late = t.OnEntryFill(Id(), Leg.T2, true, 1, 20001);
            Assert.Equal(LifecycleAction.FlattenNow, late.Action);
            Assert.Equal(2, t.OpenQuantity);
        }

        [Fact]
        public void LateFillAfterCutoffStaysProtectedAndManaged()
        {
            // Cutoff cancels one leg while the other leg keeps its fill; position continues normally.
            TradeLifecycle t = New();
            t.Begin(true, 1, 1); t.EntrySubmitted();
            t.OnEntryEnded(Leg.T2);
            LifecycleResult f = t.OnEntryFill(Id(), Leg.T1, true, 1, 20000);
            Assert.Equal(LifecycleAction.None, f.Action);
            Assert.Equal(TradeState.PositionOpen, t.State);
        }

        [Fact]
        public void FlattenPaths()
        {
            TradeLifecycle t = New();
            Assert.False(t.RequestFlatten()); // nothing to do when idle
            t.Begin(true, 1, 0); t.EntrySubmitted();
            Assert.True(t.RequestFlatten());   // working entry only
            t.OnAllEntriesEnded();
            Assert.Equal(TradeState.Idle, t.State);

            t.Begin(false, 1, 0); t.EntrySubmitted();
            t.OnEntryFill(Id(), Leg.T1, false, 1, 20000);
            Assert.True(t.RequestFlatten());
            LifecycleResult r = t.OnExitFill(Id(), Leg.T1, ExitKind.Flatten, 1, 20001);
            Assert.Equal(-20.0, r.NetUsd); // short loses when exit is higher
            Assert.Equal(TradeState.Idle, t.State);
        }

        [Fact]
        public void ShortTradePnlMirrors()
        {
            TradeLifecycle t = New();
            t.Begin(false, 1, 1); t.EntrySubmitted();
            t.OnEntryFill(Id(), Leg.T1, false, 1, 20000);
            t.OnEntryFill(Id(), Leg.T2, false, 1, 20000);
            t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 19990);
            LifecycleResult r = t.OnExitFill(Id(), Leg.T2, ExitKind.Target, 1, 19985);
            Assert.Equal(500.0, r.NetUsd);
        }

        [Fact]
        public void ProtectiveRejectionErrorLocksAndKeepsTrackingThePosition()
        {
            TradeLifecycle t = Open();
            LifecycleResult r = t.OnProtectiveRejected();
            Assert.Equal(LifecycleAction.ErrorLock, r.Action);
            Assert.True(t.IsErrorLocked);
            Assert.Equal(TradeState.ExitPending, t.State);
            t.OnExitFill(Id(), Leg.T1, ExitKind.Flatten, 1, 20000);
            LifecycleResult c = t.OnExitFill(Id(), Leg.T2, ExitKind.Flatten, 1, 20000);
            Assert.Equal(LifecycleAction.TradeClosed, c.Action);
            Assert.Equal(TradeState.ErrorLocked, t.State);
            Assert.False(t.Begin(true, 1, 1));
        }

        [Fact]
        public void LockErrorStopsTradingForAnyReason()
        {
            TradeLifecycle t = New();
            Assert.Equal(LifecycleAction.ErrorLock, t.LockError().Action);
            Assert.Equal(TradeState.ErrorLocked, t.State);
            Assert.False(t.Begin(true, 1, 1));
        }

        [Fact]
        public void ErrorLockWhileIdleBlocksNewTrades()
        {
            TradeLifecycle t = New();
            t.OnProtectiveRejected();
            Assert.Equal(TradeState.ErrorLocked, t.State);
            Assert.False(t.Begin(true, 1, 1));
        }

        [Fact]
        public void OverlargeExitOrDirectionMismatchErrorLocks()
        {
            TradeLifecycle t = Open();
            Assert.Equal(LifecycleAction.ErrorLock, t.OnExitFill(Id(), Leg.T1, ExitKind.Stop, 2, 19994).Action);
            TradeLifecycle u = Open();
            Assert.Equal(LifecycleAction.ErrorLock, u.OnEntryFill(Id(), Leg.T1, false, 1, 20000).Action);
        }

        [Fact]
        public void FillBeyondTheOrderedQuantityErrorLocks()
        {
            TradeLifecycle t = New();
            t.Begin(true, 1, 0); t.EntrySubmitted();
            LifecycleResult r = t.OnEntryFill(Id(), Leg.T1, true, 2, 20000);
            Assert.Equal(LifecycleAction.ErrorLock, r.Action);
            Assert.True(r.TradeStarted);
            Assert.Equal(2, t.OpenQuantity); // tracked so the adapter can flatten it
        }

        [Fact]
        public void DailyLockBlocksNewTradesButNotTheOpenOne()
        {
            TradeLifecycle t = Open();
            t.LockDay();
            Assert.Equal(TradeState.PositionOpen, t.State);
            t.OnExitFill(Id(), Leg.T1, ExitKind.Stop, 1, 19994);
            t.OnExitFill(Id(), Leg.T2, ExitKind.Stop, 1, 19994);
            Assert.Equal(TradeState.DailyLocked, t.State);
            Assert.False(t.Begin(true, 1, 1));
            t.UnlockDay();
            Assert.Equal(TradeState.Idle, t.State);
            Assert.True(t.Begin(true, 1, 1));
        }

        [Fact]
        public void UnrealizedPnlUsesHeldContractsOnly()
        {
            TradeLifecycle t = Open();
            Assert.Equal(200.0, t.UnrealizedUsd(20005)); // 2 contracts x 20 ticks x $5
            t.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, 20010);
            Assert.Equal(100.0, t.UnrealizedUsd(20005));
            Assert.Equal(0.0, New().UnrealizedUsd(20005));
            TradeLifecycle s = New();
            s.Begin(false, 1, 0); s.EntrySubmitted(); s.OnEntryFill(Id(), Leg.T1, false, 1, 20000);
            Assert.Equal(-100.0, s.UnrealizedUsd(20005));
        }

        [Fact]
        public void AbandonedSignalReturnsToIdle()
        {
            TradeLifecycle t = New();
            t.Begin(true, 1, 1);
            Assert.Equal(TradeState.SignalDetected, t.State);
            t.AbandonSignal();
            Assert.Equal(TradeState.Idle, t.State);
            t.EntrySubmitted(); // ignored, nothing to submit
            Assert.Equal(TradeState.Idle, t.State);
        }

        [Fact]
        public void EntryEndedWhenIdleIsIgnoredAndExposureFlagTracksActivity()
        {
            TradeLifecycle t = New();
            Assert.False(t.OnEntryEnded(Leg.T1).Accepted);
            Assert.False(t.OnAllEntriesEnded().Accepted);
            Assert.False(t.HasExposure);
            t.Begin(true, 1, 0);
            Assert.True(t.HasExposure);
        }
    }
}
