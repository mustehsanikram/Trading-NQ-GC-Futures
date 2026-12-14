// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    public enum SignalReason
    {
        None,
        InvalidInput,
        InsufficientHistory,
        NoSwing,
        PullbackTooShallow,
        NoFastEmaTouch,
        SlowEmaPenetrated,
        SignalBarTooLarge,
        ConfirmationFailed,
        RsiRejected
    }

    /// <summary>
    /// Completed-bar window, NinjaTrader "bars ago" order: index 0 is the just-completed signal
    /// bar, index 1 the bar before it, and so on. Arrays must be the same length.
    /// </summary>
    public sealed class BarWindow
    {
        public double[] Open, High, Low, Close, FastEma, SlowEma;
        public int Length { get { return Close == null ? 0 : Close.Length; } }
    }

    public struct SignalResult
    {
        public bool IsValid;
        public bool IsLong;
        public SignalReason Reason;
        /// <summary>Tick-aligned planned stop-entry price.</summary>
        public double EntryPrice;
        /// <summary>Lowest low (long) / highest high (short) of the pullback.</summary>
        public double PullbackExtreme;
        /// <summary>Pullback extreme pushed beyond by SwingStopBufferTicks; the structural stop level.</summary>
        public double StructuralStopPrice;
        public double SwingExtreme;
        public double Atr;
        public double SignalBarHigh;
        public double SignalBarLow;
    }

    /// <summary>
    /// Trend-continuation pullback detection on completed bars only. The caller supplies the
    /// regime; the engine checks pullback geometry, confirmation candle and RSI.
    /// </summary>
    public static class SignalEngine
    {
        public static SignalResult Evaluate(StrategyConfiguration cfg, Regime regime, BarWindow w,
            double atr, double rsi, double tickSize)
        {
            if (regime == Regime.NoTrade) return Fail(false, SignalReason.InvalidInput);
            bool isLong = regime == Regime.Bullish;
            if (w == null || !(atr > 0) || double.IsInfinity(atr) || !(tickSize > 0)) return Fail(isLong, SignalReason.InvalidInput);

            int L = cfg.SwingLookbackBars, W = cfg.PullbackWindowBars;
            if (w.Length < L + 1 || Shorter(w, w.Length)) return Fail(isLong, SignalReason.InsufficientHistory);
            if (!Finite(w, L)) return Fail(isLong, SignalReason.InvalidInput);

            double s = isLong ? 1.0 : -1.0; // mirror shorts onto the long maths

            // Swing extreme over bars [1..L]; on ties the most recent bar wins (stricter).
            int swingBar = 1;
            double swing = Favor(w, 1, isLong);
            for (int i = 2; i <= L; i++)
            {
                double v = Favor(w, i, isLong);
                if (s * v > s * swing) { swing = v; swingBar = i; }
            }

            // Pullback extreme over bars [1..W]; on ties the most recent bar wins.
            int pbBar = 1;
            double pb = Against(w, 1, isLong);
            for (int i = 2; i <= W; i++)
            {
                double v = Against(w, i, isLong);
                if (s * v < s * pb) { pb = v; pbBar = i; }
            }

            double depth = s * (swing - pb);
            if (swingBar <= pbBar || depth < cfg.MinPullbackDepthATR * atr)
                return Fail(isLong, SignalReason.PullbackTooShallow);

            bool touched = false;
            for (int i = 1; i <= W; i++)
                if (s * (Against(w, i, isLong) - w.FastEma[i]) <= cfg.FastEMAZoneATR * atr) { touched = true; break; }
            if (!touched) return Fail(isLong, SignalReason.NoFastEmaTouch);

            if (s * (pb - w.SlowEma[pbBar]) < -cfg.MaxSlowEMAPenetrationATR * atr)
                return Fail(isLong, SignalReason.SlowEmaPenetrated);

            if (w.High[0] - w.Low[0] > cfg.MaxSignalBarATR * atr) return Fail(isLong, SignalReason.SignalBarTooLarge);

            bool candleOk = isLong
                ? w.Close[0] > w.Open[0] && w.Close[0] > w.FastEma[0] && w.Close[0] > w.High[1]
                : w.Close[0] < w.Open[0] && w.Close[0] < w.FastEma[0] && w.Close[0] < w.Low[1];
            if (!candleOk) return Fail(isLong, SignalReason.ConfirmationFailed);

            if (cfg.EnableRSIFilter)
            {
                bool rsiOk = !double.IsNaN(rsi) && (isLong ? rsi > 50 && rsi < cfg.RSIOverbought
                                                          : rsi < 50 && rsi > cfg.RSIOversold);
                if (!rsiOk) return Fail(isLong, SignalReason.RsiRejected);
            }

            double raw = isLong ? w.High[0] + cfg.EntryOffsetATR * atr : w.Low[0] - cfg.EntryOffsetATR * atr;
            SignalResult r = new SignalResult();
            r.IsValid = true;
            r.IsLong = isLong;
            r.Reason = SignalReason.None;
            r.EntryPrice = PriceMath.RoundToTick(raw, tickSize);
            r.PullbackExtreme = pb;
            r.StructuralStopPrice = PriceMath.RoundToTick(pb - s * cfg.SwingStopBufferTicks * tickSize, tickSize);
            r.SwingExtreme = swing;
            r.Atr = atr;
            r.SignalBarHigh = w.High[0];
            r.SignalBarLow = w.Low[0];
            return r;
        }

        // "Favor" = the trend-side extreme (high for longs); "Against" = the pullback-side extreme.
        private static double Favor(BarWindow w, int i, bool isLong) { return isLong ? w.High[i] : w.Low[i]; }
        private static double Against(BarWindow w, int i, bool isLong) { return isLong ? w.Low[i] : w.High[i]; }

        private static SignalResult Fail(bool isLong, SignalReason r)
        {
            SignalResult x = new SignalResult();
            x.IsLong = isLong;
            x.Reason = r;
            return x;
        }

        private static bool Shorter(BarWindow w, int n)
        {
            return w.Open == null || w.High == null || w.Low == null || w.FastEma == null || w.SlowEma == null
                || w.Open.Length != n || w.High.Length != n || w.Low.Length != n
                || w.FastEma.Length != n || w.SlowEma.Length != n;
        }

        private static bool Finite(BarWindow w, int last)
        {
            for (int i = 0; i <= last; i++)
            {
                if (!F(w.Open[i]) || !F(w.High[i]) || !F(w.Low[i]) || !F(w.Close[i]) || !F(w.FastEma[i]) || !F(w.SlowEma[i]))
                    return false;
            }
            return true;
        }

        private static bool F(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
    }
}
