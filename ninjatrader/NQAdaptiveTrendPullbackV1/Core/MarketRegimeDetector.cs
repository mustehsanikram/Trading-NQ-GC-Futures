// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    public enum Regime { NoTrade, Bullish, Bearish }

    public enum NoTradeReason
    {
        None,
        Warmup,
        InvalidInput,
        OutsideSession,
        RiskLocked,
        LowVolatility,
        HighVolatility,
        ConflictingTrend,
        WeakTrend,
        VwapMismatch,
        VwapUnavailable,
        DirectionDisabled
    }

    /// <summary>Indicator values of the just-completed bar. Slopes are derived from the previous bar's EMAs.</summary>
    public struct RegimeInput
    {
        public bool WarmedUp;
        public bool InSession;
        public bool RiskLocked;
        public bool LongDayAllowed;
        public bool ShortDayAllowed;
        public double Close;
        public double FastEma, FastEmaPrev;
        public double SlowEma, SlowEmaPrev;
        public double Adx;
        /// <summary>NaN when the session VWAP is not yet valid.</summary>
        public double Vwap;
        public double Atr;
        public double TickSize;
    }

    public struct RegimeResult
    {
        public Regime Regime;
        public NoTradeReason Reason;
    }

    /// <summary>
    /// Classifies the market as bullish, bearish or no-trade from completed-bar values only.
    /// The first failing rule is reported so diagnostics can say why a bar was skipped.
    /// </summary>
    public static class MarketRegimeDetector
    {
        public static RegimeResult Classify(StrategyConfiguration cfg, RegimeInput x)
        {
            if (!x.WarmedUp) return No(NoTradeReason.Warmup);
            if (!AllFinite(x)) return No(NoTradeReason.InvalidInput);
            if (!x.InSession) return No(NoTradeReason.OutsideSession);
            if (x.RiskLocked) return No(NoTradeReason.RiskLocked);

            if (cfg.EnableVolatilityFilter)
            {
                double atrTicks = x.Atr / x.TickSize;
                if (atrTicks < cfg.MinimumATRTicks) return No(NoTradeReason.LowVolatility);
                if (atrTicks > cfg.MaximumATRTicks) return No(NoTradeReason.HighVolatility);
            }

            bool bull = x.FastEma > x.SlowEma && x.FastEma > x.FastEmaPrev && x.SlowEma > x.SlowEmaPrev;
            bool bear = x.FastEma < x.SlowEma && x.FastEma < x.FastEmaPrev && x.SlowEma < x.SlowEmaPrev;
            if (!bull && !bear) return No(NoTradeReason.ConflictingTrend);

            if (cfg.EnableADXFilter && x.Adx < cfg.MinimumADX) return No(NoTradeReason.WeakTrend);

            if (cfg.EnableVWAPFilter)
            {
                if (double.IsNaN(x.Vwap)) return No(NoTradeReason.VwapUnavailable);
                if (bull && !(x.Close > x.Vwap)) return No(NoTradeReason.VwapMismatch);
                if (bear && !(x.Close < x.Vwap)) return No(NoTradeReason.VwapMismatch);
            }

            if (bull)
            {
                if (!cfg.EnableLong || !x.LongDayAllowed) return No(NoTradeReason.DirectionDisabled);
                return new RegimeResult { Regime = Regime.Bullish, Reason = NoTradeReason.None };
            }
            if (!cfg.EnableShort || !x.ShortDayAllowed) return No(NoTradeReason.DirectionDisabled);
            return new RegimeResult { Regime = Regime.Bearish, Reason = NoTradeReason.None };
        }

        private static RegimeResult No(NoTradeReason r)
        {
            return new RegimeResult { Regime = Regime.NoTrade, Reason = r };
        }

        // VWAP may legitimately be NaN (not yet valid), so it is checked separately.
        private static bool AllFinite(RegimeInput x)
        {
            return IsFinite(x.Close) && IsFinite(x.FastEma) && IsFinite(x.FastEmaPrev)
                && IsFinite(x.SlowEma) && IsFinite(x.SlowEmaPrev) && IsFinite(x.Adx)
                && IsFinite(x.Atr) && x.Atr > 0 && IsFinite(x.TickSize) && x.TickSize > 0;
        }

        private static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
