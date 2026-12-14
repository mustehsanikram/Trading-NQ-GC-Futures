using System;
using NinjaTrader.NinjaScript.NQSuite;
using Xunit;

namespace NQAdaptiveTrendPullbackV1.Tests
{
    /// <summary>
    /// Composition tests: the Core pieces are chained in the same order the adapter uses
    /// (regime, signal, entry plan, stop, risk gate, lifecycle, breakeven, risk accounting) over scripted prices.
    /// They check that the pieces agree with each other, not how NinjaTrader behaves.
    /// </summary>
    public class EndToEndTests
    {
        private const double Tick = 0.25, TickValue = 5.0, Atr = 4.0;
        private int _id;
        private string Id() { return "e" + (++_id); }

        private static RegimeInput Bull()
        {
            RegimeInput x = new RegimeInput();
            x.WarmedUp = true; x.InSession = true; x.LongDayAllowed = true; x.ShortDayAllowed = true;
            x.Close = 102.75; x.FastEma = 100.0; x.FastEmaPrev = 99.9; x.SlowEma = 95.0; x.SlowEmaPrev = 94.9;
            x.Adx = 30; x.Vwap = 101.0; x.Atr = Atr; x.TickSize = Tick;
            return x;
        }

        // Runs the entry decision chain on the standard bullish pullback; returns the stop ticks or -1 when rejected.
        private int Decide(StrategyConfiguration cfg, RiskManager risk, out SignalResult signal, out EntryPlan plan)
        {
            RegimeResult regime = MarketRegimeDetector.Classify(cfg, Bull());
            signal = SignalEngine.Evaluate(cfg, regime.Regime, SignalEngineTests.Long(), Atr, 55, Tick);
            plan = new EntryPlan();
            if (!signal.IsValid) return -1;
            plan = StopCalculator.PlanEntry(cfg, signal, Tick);
            StopPlan stop = StopCalculator.Compute(cfg, signal.IsLong, plan.Price, signal.StructuralStopPrice, signal.Atr, Tick);
            if (!stop.Accepted) return -1;
            RiskDecision rd = risk.CheckEntry(cfg.Target1Quantity + cfg.Target2Quantity, 0, stop.StopTicks, 0, int.MaxValue);
            return rd.Allowed ? stop.StopTicks : -1;
        }

        [Fact]
        public void WinnerWithBreakevenFlowsThroughEveryComponent()
        {
            StrategyConfiguration cfg = new StrategyConfiguration();
            RiskManager risk = new RiskManager(cfg, TickValue);
            TradeLifecycle life = new TradeLifecycle(Tick, TickValue, cfg.EnableBreakEven && cfg.BreakEvenAfterTarget1);

            SignalResult s; EntryPlan plan;
            int stopTicks = Decide(cfg, risk, out s, out plan);
            Assert.Equal(24, stopTicks);
            Assert.Equal(EntryOrderType.StopMarket, plan.Type);
            Assert.Equal(103.5, plan.Price);

            Assert.True(life.Begin(true, 1, 1)); life.EntrySubmitted();
            LifecycleResult f1 = life.OnEntryFill(Id(), Leg.T1, true, 1, plan.Price);
            life.OnEntryFill(Id(), Leg.T2, true, 1, plan.Price);
            if (f1.TradeStarted) risk.RecordTradeStarted();
            double stop = PriceMath.StopPrice(life.AverageEntry(Leg.T2), true, stopTicks, Tick);
            Assert.Equal(97.5, stop);

            double target1 = PriceMath.TargetPrice(plan.Price, true, cfg.Target1Ticks, Tick);
            Assert.Equal(113.5, target1);
            LifecycleResult t1 = life.OnExitFill(Id(), Leg.T1, ExitKind.Target, 1, target1);
            Assert.Equal(LifecycleAction.ActivateBreakEven, t1.Action);

            StopAmendment be = PositionManager.EvaluateBreakEven(true, life.AverageEntry(Leg.T2), stop, 112.0, cfg.BreakEvenOffsetTicks, Tick);
            Assert.True(be.Amend);
            Assert.Equal(104.0, be.Price);

            LifecycleResult closed = life.OnExitFill(Id(), Leg.T2, ExitKind.Stop, 1, be.Price);
            Assert.Equal(LifecycleAction.TradeClosed, closed.Action);
            risk.RecordTradeClosed(closed.NetUsd);
            Assert.Equal(210.0, risk.RealizedUsd);
            Assert.Equal(1, risk.TradesToday);
            Assert.False(risk.IsLocked);
        }

        [Fact]
        public void RepeatedLossesEatTheBudgetUntilTheNextEntryIsRefused()
        {
            StrategyConfiguration cfg = new StrategyConfiguration();
            cfg.MaxLossesPerDay = 10; cfg.MaxTradesPerDay = 10; cfg.CooldownBars = 0; // isolate the loss budget
            RiskManager risk = new RiskManager(cfg, TickValue);
            TradeLifecycle life = new TradeLifecycle(Tick, TickValue, true);

            for (int n = 1; n <= 3; n++)
            {
                SignalResult s; EntryPlan plan;
                int stopTicks = Decide(cfg, risk, out s, out plan);
                Assert.Equal(24, stopTicks);
                life.Begin(true, 1, 1); life.EntrySubmitted();
                if (life.OnEntryFill(Id(), Leg.T1, true, 1, plan.Price).TradeStarted) risk.RecordTradeStarted();
                life.OnEntryFill(Id(), Leg.T2, true, 1, plan.Price);
                double stop = PriceMath.StopPrice(plan.Price, true, stopTicks, Tick);
                life.OnExitFill(Id(), Leg.T1, ExitKind.Stop, 1, stop);
                LifecycleResult c = life.OnExitFill(Id(), Leg.T2, ExitKind.Stop, 1, stop);
                Assert.True(c.IsLoss);
                Assert.Equal(-240.0, c.NetUsd);
                risk.RecordTradeClosed(c.NetUsd);
            }
            Assert.Equal(-720.0, risk.RealizedUsd);
            SignalResult s4; EntryPlan p4;
            Assert.Equal(-1, Decide(cfg, risk, out s4, out p4)); // 80 USD left, a 240 USD risk does not fit
            Assert.Equal(RiskReason.InsufficientBudget, risk.CheckEntry(2, 0, 24, 0, int.MaxValue).Reason);
        }

        [Fact]
        public void StopWiderThanTheCapNeverReachesTheLifecycle()
        {
            StrategyConfiguration cfg = new StrategyConfiguration();
            RiskManager risk = new RiskManager(cfg, TickValue);
            BarWindow w = SignalEngineTests.Long();
            w.Low[2] = 82.0; // pullback low far below the entry: structural stop 88 ticks away
            w.SlowEma = new double[] { 95, 95, 82, 95, 95, 95, 95, 95, 95, 95, 95 }; // slow EMA dipped with it, so the pullback is not a slow-EMA break
            SignalResult s = SignalEngine.Evaluate(cfg, Regime.Bullish, w, Atr, 55, Tick);
            Assert.True(s.IsValid);
            StopPlan stop = StopCalculator.Compute(cfg, true, s.EntryPrice, s.StructuralStopPrice, Atr, Tick);
            Assert.False(stop.Accepted);
            Assert.Equal(StopRejection.StopTooWide, stop.Reason);
        }
    }
}