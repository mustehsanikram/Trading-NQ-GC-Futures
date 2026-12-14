using System;
using System.Collections.Generic;
using NinjaTrader.NinjaScript.NQSuite;
using Xunit;

namespace NQAdaptiveTrendPullbackV1.Tests
{
    public class ConfigurationTests
    {
        [Fact]
        public void DefaultsAreValid()
        {
            Assert.Empty(new StrategyConfiguration().Validate());
        }

        private static List<string> With(Action<StrategyConfiguration> change)
        {
            StrategyConfiguration c = new StrategyConfiguration();
            change(c);
            return c.Validate();
        }

        [Theory]
        [InlineData("FastEMA")]
        [InlineData("MinStopLossTicks")]
        [InlineData("MaxStopLossTicks")]
        [InlineData("TradingStartTime")]
        [InlineData("LastEntryTime")]
        [InlineData("ForceFlatTime")]
        [InlineData("Target2Ticks")]
        [InlineData("MaxPositionSize")]
        [InlineData("MinimumATRTicks")]
        [InlineData("RSIOversold")]
        [InlineData("SwingLookbackBars")]
        [InlineData("EnableLong")]
        public void InvalidSettingNamesTheProperty(string property)
        {
            List<string> errors;
            switch (property)
            {
                case "FastEMA": errors = With(c => c.FastEMA = 21); break;
                case "MinStopLossTicks": errors = With(c => c.MinStopLossTicks = 81); break;
                case "MaxStopLossTicks": errors = With(c => c.MaxStopLossTicks = 81); break;
                case "TradingStartTime": errors = With(c => c.TradingStartTime = 125000); break;
                case "LastEntryTime": errors = With(c => c.LastEntryTime = 121501); break;
                case "ForceFlatTime": errors = With(c => c.ForceFlatTime = 130001); break;
                case "Target2Ticks": errors = With(c => c.Target2Ticks = 40); break;
                case "MaxPositionSize": errors = With(c => c.MaxPositionSize = 1); break;
                case "MinimumATRTicks": errors = With(c => c.MinimumATRTicks = 120); break;
                case "RSIOversold": errors = With(c => c.RSIOversold = 70); break;
                case "SwingLookbackBars": errors = With(c => c.SwingLookbackBars = 2); break;
                default: errors = With(c => { c.EnableLong = false; c.EnableShort = false; }); break;
            }
            Assert.NotEmpty(errors);
            Assert.Contains(errors, m => m.Contains(property));
        }

        [Fact]
        public void Target2TicksIgnoredWhenTarget2Disabled()
        {
            Assert.Empty(With(c => { c.Target2Quantity = 0; c.Target2Ticks = 10; }));
        }

        [Fact]
        public void LastEntryMustBeBeforeForceFlat()
        {
            Assert.Contains(With(c => { c.LastEntryTime = 120000; c.ForceFlatTime = 120000; }), m => m.Contains("before ForceFlatTime"));
        }

        [Theory]
        [InlineData(246000)]
        [InlineData(126000)]
        [InlineData(120060)]
        [InlineData(-1)]
        public void MalformedClockTimesAreRejected(int t)
        {
            Assert.Contains(With(c => c.TradingStartTime = t), m => m.Contains("valid HHMMSS"));
        }

        [Fact]
        public void EnabledDirectionNeedsADay()
        {
            Assert.Contains(With(c => c.BuyDays = new bool[5]), m => m.Contains("no buy day"));
            Assert.Contains(With(c => c.SellDays = new bool[5]), m => m.Contains("no sell day"));
            Assert.Empty(With(c => { c.EnableShort = false; c.SellDays = new bool[5]; }));
        }

        [Fact]
        public void DayFilterMapsWeekdaysAndRejectsWeekends()
        {
            StrategyConfiguration c = new StrategyConfiguration();
            c.BuyDays[2] = false; // Wednesday
            Assert.False(c.IsDayAllowed(DayOfWeek.Wednesday, true));
            Assert.True(c.IsDayAllowed(DayOfWeek.Wednesday, false));
            Assert.True(c.IsDayAllowed(DayOfWeek.Monday, true));
            Assert.False(c.IsDayAllowed(DayOfWeek.Saturday, true));
            Assert.False(c.IsDayAllowed(DayOfWeek.Sunday, false));
        }

        [Fact]
        public void OptionalGroupsOnlyValidatedWhenEnabled()
        {
            Assert.Empty(With(c => { c.EnableTrailingStop = false; c.TrailingStepTicks = 0; }));
            Assert.Contains(With(c => { c.EnableTrailingStop = true; c.TrailingStepTicks = 0; }), m => m.Contains("TrailingStepTicks"));
            Assert.Contains(With(c => { c.BreakEvenAfterTarget1 = false; c.BreakEvenTriggerTicks = 0; }), m => m.Contains("BreakEvenTriggerTicks"));
        }

        [Fact]
        public void MiscNumericRulesAreEnforced()
        {
            Assert.Contains(With(c => c.ATRStopMultiplier = 0), m => m.Contains("ATRStopMultiplier"));
            Assert.Contains(With(c => c.MaxTradesPerDay = 0), m => m.Contains("MaxTradesPerDay"));
            Assert.Contains(With(c => c.DailyLossLimitUSD = -1), m => m.Contains("DailyLossLimitUSD"));
            Assert.Contains(With(c => c.TradingTimeZoneId = " "), m => m.Contains("TradingTimeZoneId"));
            Assert.Contains(With(c => c.BuyDays = new bool[3]), m => m.Contains("five weekdays"));
            Assert.Contains(With(c => c.EntryOrderValidBars = 0), m => m.Contains("EntryOrderValidBars"));
            Assert.Contains(With(c => c.MinPullbackDepthATR = 0), m => m.Contains("MinPullbackDepthATR"));
        }

        [Fact]
        public void WarmupCoversTheLongestLookback()
        {
            StrategyConfiguration c = new StrategyConfiguration();
            Assert.Equal(22, c.RequiredWarmupBars()); // SlowEMA 21 + 1
            c.SwingLookbackBars = 50;
            Assert.Equal(51, c.RequiredWarmupBars());
        }
    }

    public class RegimeTests
    {
        private static RegimeInput Bull()
        {
            RegimeInput x = new RegimeInput();
            x.WarmedUp = true; x.InSession = true; x.LongDayAllowed = true; x.ShortDayAllowed = true;
            x.Close = 110; x.FastEma = 108; x.FastEmaPrev = 107.5; x.SlowEma = 105; x.SlowEmaPrev = 104.9;
            x.Adx = 30; x.Vwap = 106; x.Atr = 4; x.TickSize = 0.25;
            return x;
        }

        private static RegimeInput Bear()
        {
            RegimeInput x = Bull();
            x.Close = 90; x.FastEma = 92; x.FastEmaPrev = 92.5; x.SlowEma = 95; x.SlowEmaPrev = 95.1; x.Vwap = 94;
            return x;
        }

        private static RegimeResult Run(RegimeInput x) { return MarketRegimeDetector.Classify(new StrategyConfiguration(), x); }

        [Fact]
        public void BullishAndBearishAreRecognised()
        {
            Assert.Equal(Regime.Bullish, Run(Bull()).Regime);
            Assert.Equal(Regime.Bearish, Run(Bear()).Regime);
        }

        [Fact]
        public void SidewaysIsConflicting()
        {
            RegimeInput x = Bull(); x.FastEma = 105; x.SlowEma = 105; // equal
            Assert.Equal(NoTradeReason.ConflictingTrend, Run(x).Reason);
            x = Bull(); x.FastEmaPrev = 109; // fast falling while above slow
            Assert.Equal(NoTradeReason.ConflictingTrend, Run(x).Reason);
        }

        [Fact]
        public void WeakAdxIsRejectedOnlyWhenFilterIsOn()
        {
            RegimeInput x = Bull(); x.Adx = 20;
            Assert.Equal(NoTradeReason.WeakTrend, Run(x).Reason);
            StrategyConfiguration c = new StrategyConfiguration(); c.EnableADXFilter = false;
            Assert.Equal(Regime.Bullish, MarketRegimeDetector.Classify(c, x).Regime);
        }

        [Fact]
        public void VwapFilterRules()
        {
            RegimeInput x = Bull(); x.Close = 105.5; x.Vwap = 106;
            Assert.Equal(NoTradeReason.VwapMismatch, Run(x).Reason);
            x = Bear(); x.Close = 94.5; x.Vwap = 94;
            Assert.Equal(NoTradeReason.VwapMismatch, Run(x).Reason);
            x = Bull(); x.Vwap = double.NaN;
            Assert.Equal(NoTradeReason.VwapUnavailable, Run(x).Reason);
            StrategyConfiguration c = new StrategyConfiguration(); c.EnableVWAPFilter = false;
            Assert.Equal(Regime.Bullish, MarketRegimeDetector.Classify(c, x).Regime);
        }

        [Fact]
        public void VolatilityBounds()
        {
            RegimeInput x = Bull(); x.Atr = 3.75; // 15 ticks < 16
            Assert.Equal(NoTradeReason.LowVolatility, Run(x).Reason);
            x.Atr = 4.0; // exactly 16 ticks is allowed
            Assert.Equal(Regime.Bullish, Run(x).Regime);
            x.Atr = 30.25; // 121 ticks
            Assert.Equal(NoTradeReason.HighVolatility, Run(x).Reason);
            StrategyConfiguration c = new StrategyConfiguration(); c.EnableVolatilityFilter = false;
            Assert.Equal(Regime.Bullish, MarketRegimeDetector.Classify(c, x).Regime);
        }

        [Fact]
        public void GatesAreReportedInPriorityOrder()
        {
            RegimeInput x = Bull(); x.WarmedUp = false; x.InSession = false; x.RiskLocked = true;
            Assert.Equal(NoTradeReason.Warmup, Run(x).Reason);
            x.WarmedUp = true;
            Assert.Equal(NoTradeReason.OutsideSession, Run(x).Reason);
            x.InSession = true;
            Assert.Equal(NoTradeReason.RiskLocked, Run(x).Reason);
        }

        [Fact]
        public void InvalidNumbersAreRejected()
        {
            RegimeInput x = Bull(); x.Adx = double.NaN;
            Assert.Equal(NoTradeReason.InvalidInput, Run(x).Reason);
            x = Bull(); x.Atr = 0;
            Assert.Equal(NoTradeReason.InvalidInput, Run(x).Reason);
            x = Bull(); x.TickSize = 0;
            Assert.Equal(NoTradeReason.InvalidInput, Run(x).Reason);
        }

        [Fact]
        public void DirectionAndDayFiltersBlockTheRegime()
        {
            StrategyConfiguration c = new StrategyConfiguration(); c.EnableLong = false;
            Assert.Equal(NoTradeReason.DirectionDisabled, MarketRegimeDetector.Classify(c, Bull()).Reason);
            RegimeInput x = Bear(); x.ShortDayAllowed = false;
            Assert.Equal(NoTradeReason.DirectionDisabled, Run(x).Reason);
            x = Bull(); x.LongDayAllowed = false;
            Assert.Equal(NoTradeReason.DirectionDisabled, Run(x).Reason);
            c = new StrategyConfiguration(); c.EnableShort = false;
            Assert.Equal(NoTradeReason.DirectionDisabled, MarketRegimeDetector.Classify(c, Bear()).Reason);
        }
    }

    public class SignalEngineTests
    {
        private const double Tick = 0.25;
        private const double Atr = 4.0;

        // Bars-ago order, index 0 = signal bar. Fast EMA 100, slow EMA 95, swing high 106 at bar 5,
        // pullback low 99.5 at bar 2.
        internal static BarWindow Long()
        {
            BarWindow w = new BarWindow();
            w.Open = new double[]  { 100.5, 100.5, 101.5, 102.0, 103.5, 104.0, 103.0, 103.0, 103.0, 103.0, 103.0 };
            w.High = new double[]  { 103.0, 102.0, 102.5, 103.5, 105.0, 106.0, 104.0, 104.0, 104.0, 104.0, 104.0 };
            w.Low = new double[]   { 100.25, 100.0, 99.5, 100.5, 102.0, 103.0, 101.0, 101.0, 101.0, 101.0, 101.0 };
            w.Close = new double[] { 102.75, 101.0, 101.0, 102.0, 104.5, 105.0, 103.0, 103.0, 103.0, 103.0, 103.0 };
            w.FastEma = Fill(100.0, 11);
            w.SlowEma = Fill(95.0, 11);
            return w;
        }

        // Mirror around 100 so the short case is exactly the long case upside down.
        internal static BarWindow Short()
        {
            BarWindow l = Long(), w = new BarWindow();
            int n = l.Length;
            w.Open = new double[n]; w.High = new double[n]; w.Low = new double[n]; w.Close = new double[n];
            w.FastEma = new double[n]; w.SlowEma = new double[n];
            for (int i = 0; i < n; i++)
            {
                w.Open[i] = 200 - l.Open[i];
                w.High[i] = 200 - l.Low[i];
                w.Low[i] = 200 - l.High[i];
                w.Close[i] = 200 - l.Close[i];
                w.FastEma[i] = 200 - l.FastEma[i];
                w.SlowEma[i] = 200 - l.SlowEma[i];
            }
            return w;
        }

        private static double[] Fill(double v, int n)
        {
            double[] a = new double[n];
            for (int i = 0; i < n; i++) a[i] = v;
            return a;
        }

        private static SignalResult Eval(Regime r, BarWindow w, Action<StrategyConfiguration> tweak = null, double rsi = 55)
        {
            StrategyConfiguration c = new StrategyConfiguration();
            if (tweak != null) tweak(c);
            return SignalEngine.Evaluate(c, r, w, Atr, rsi, Tick);
        }

        [Fact]
        public void ValidBullishPullback()
        {
            SignalResult s = Eval(Regime.Bullish, Long());
            Assert.True(s.IsValid);
            Assert.True(s.IsLong);
            Assert.Equal(103.5, s.EntryPrice);          // 103.0 high + 0.1*4 ATR = 103.4 -> 103.5
            Assert.Equal(99.5, s.PullbackExtreme);
            Assert.Equal(99.0, s.StructuralStopPrice);  // minus 2 ticks
            Assert.Equal(106.0, s.SwingExtreme);
        }

        [Fact]
        public void ValidBearishPullback()
        {
            SignalResult s = Eval(Regime.Bearish, Short());
            Assert.True(s.IsValid);
            Assert.False(s.IsLong);
            Assert.Equal(96.5, s.EntryPrice);           // 97.0 low - 0.4 = 96.6 -> 96.5
            Assert.Equal(100.5, s.PullbackExtreme);
            Assert.Equal(101.0, s.StructuralStopPrice);
            Assert.Equal(94.0, s.SwingExtreme);
        }

        [Fact]
        public void NoTradeRegimeNeverSignals()
        {
            SignalResult s = Eval(Regime.NoTrade, Long());
            Assert.False(s.IsValid);
            Assert.Equal(SignalReason.InvalidInput, s.Reason);
        }

        [Fact]
        public void InsufficientHistoryAndBadInput()
        {
            BarWindow w = Long();
            BarWindow shortW = new BarWindow
            {
                Open = Trim(w.Open), High = Trim(w.High), Low = Trim(w.Low),
                Close = Trim(w.Close), FastEma = Trim(w.FastEma), SlowEma = Trim(w.SlowEma)
            };
            Assert.Equal(SignalReason.InsufficientHistory, Eval(Regime.Bullish, shortW).Reason);
            Assert.Equal(SignalReason.InsufficientHistory, Eval(Regime.Bullish, new BarWindow()).Reason);
            BarWindow ragged = Long(); ragged.High = Trim(ragged.High);
            Assert.Equal(SignalReason.InsufficientHistory, Eval(Regime.Bullish, ragged).Reason);
            BarWindow nan = Long(); nan.Low[3] = double.NaN;
            Assert.Equal(SignalReason.InvalidInput, Eval(Regime.Bullish, nan).Reason);
            Assert.Equal(SignalReason.InvalidInput, Eval(Regime.Bullish, null).Reason);
            Assert.Equal(SignalReason.InvalidInput, SignalEngine.Evaluate(new StrategyConfiguration(), Regime.Bullish, Long(), 0, 55, Tick).Reason);
        }

        private static double[] Trim(double[] a)
        {
            double[] r = new double[a.Length - 1];
            Array.Copy(a, r, r.Length);
            return r;
        }

        [Fact]
        public void ShallowPullbackIsRejected()
        {
            Assert.Equal(SignalReason.PullbackTooShallow, Eval(Regime.Bullish, Long(), c => c.MinPullbackDepthATR = 2.0).Reason);
        }

        [Fact]
        public void SwingNewerThanPullbackIsNotARetrace()
        {
            // Highest high is the most recent bar of the window, so price has not retraced from it.
            BarWindow w = Long();
            w.High[1] = 107.0;
            Assert.Equal(SignalReason.PullbackTooShallow, Eval(Regime.Bullish, w).Reason);
        }

        [Fact]
        public void PullbackMustTouchFastEmaZone()
        {
            BarWindow w = Long();
            for (int i = 1; i <= 3; i++) { w.Low[i] += 3; w.High[i] += 3; w.Close[i] += 3; w.Open[i] += 3; }
            // lows now 103/102.5/103.5, zone limit is 101
            Assert.Equal(SignalReason.NoFastEmaTouch, Eval(Regime.Bullish, w).Reason);
        }

        [Fact]
        public void SlowEmaPenetrationIsLimited()
        {
            BarWindow w = Long();
            w.Low[2] = 92.0; // below slow EMA 95 by 3 > 0.5*4
            Assert.Equal(SignalReason.SlowEmaPenetrated, Eval(Regime.Bullish, w).Reason);
            Assert.True(Eval(Regime.Bullish, w, c => c.MaxSlowEMAPenetrationATR = 1.0).IsValid);
        }

        [Fact]
        public void SignalBarSizeIsLimited()
        {
            BarWindow w = Long();
            w.High[0] = 107.0; // range 6.75 > 1.5*4
            w.Close[0] = 106.5;
            Assert.Equal(SignalReason.SignalBarTooLarge, Eval(Regime.Bullish, w).Reason);
        }

        [Theory]
        [InlineData("closeBelowOpen")]
        [InlineData("closeBelowFastEma")]
        [InlineData("closeBelowPrevHigh")]
        public void LongConfirmationCandle(string failure)
        {
            BarWindow w = Long();
            if (failure == "closeBelowOpen") { w.Open[0] = 102.9; w.Close[0] = 102.8; w.Close[0] = 102.0; w.High[1] = 101.0; }
            if (failure == "closeBelowFastEma") { w.FastEma[0] = 103.0; }
            if (failure == "closeBelowPrevHigh") { w.High[1] = 102.75; }
            Assert.Equal(SignalReason.ConfirmationFailed, Eval(Regime.Bullish, w).Reason);
        }

        [Fact]
        public void ShortConfirmationCandle()
        {
            BarWindow w = Short();
            w.Close[0] = w.Open[0] + 0.25; // closes above open
            Assert.Equal(SignalReason.ConfirmationFailed, Eval(Regime.Bearish, w).Reason);
            w = Short(); w.Low[1] = 97.0; // close 97.25 not below previous low 97.0
            Assert.Equal(SignalReason.ConfirmationFailed, Eval(Regime.Bearish, w).Reason);
        }

        [Theory]
        [InlineData(true, 50.0, false)]
        [InlineData(true, 50.5, true)]
        [InlineData(true, 70.0, false)]
        [InlineData(true, double.NaN, false)]
        [InlineData(false, 50.0, false)]
        [InlineData(false, 49.5, true)]
        [InlineData(false, 30.0, false)]
        public void RsiFilter(bool isLong, double rsi, bool expectValid)
        {
            SignalResult s = isLong
                ? Eval(Regime.Bullish, Long(), c => c.EnableRSIFilter = true, rsi)
                : Eval(Regime.Bearish, Short(), c => c.EnableRSIFilter = true, rsi);
            Assert.Equal(expectValid, s.IsValid);
            if (!expectValid) Assert.Equal(SignalReason.RsiRejected, s.Reason);
        }

        [Fact]
        public void RsiIgnoredWhenFilterOff()
        {
            Assert.True(Eval(Regime.Bullish, Long(), null, 10).IsValid);
        }

        [Fact]
        public void SignalDoesNotUseTheFutureOrChangeWithOlderBars()
        {
            // Only bars [0..SwingLookbackBars] matter; extra older bars must not alter the result.
            BarWindow w = Long();
            SignalResult a = Eval(Regime.Bullish, w);
            BarWindow longer = new BarWindow();
            longer.Open = Extend(w.Open); longer.High = Extend(w.High); longer.Low = Extend(w.Low);
            longer.Close = Extend(w.Close); longer.FastEma = Extend(w.FastEma); longer.SlowEma = Extend(w.SlowEma);
            SignalResult b = Eval(Regime.Bullish, longer);
            Assert.Equal(a.EntryPrice, b.EntryPrice);
            Assert.Equal(a.StructuralStopPrice, b.StructuralStopPrice);
        }

        private static double[] Extend(double[] a)
        {
            double[] r = new double[a.Length + 3];
            Array.Copy(a, r, a.Length);
            for (int i = a.Length; i < r.Length; i++) r[i] = 500; // far-away garbage
            return r;
        }
    }
}
