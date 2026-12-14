// NinjaScript adapter. NOT COMPILED: NinjaTrader 8 is not available where this was written.
// Phase P1: configuration, indicators, regime and signal evaluation with diagnostics only.
// No orders are submitted in this phase.
using System;
using NinjaTrader.Cbi;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.NinjaScript.NQSuite;

namespace NinjaTrader.NinjaScript.Strategies
{
    /// <summary>
    /// NQ adaptive trend-pullback strategy. All decision logic lives in the NT-free Core classes
    /// (StrategyConfiguration, MarketRegimeDetector, SignalEngine, SessionVwapCalculator); this class only
    /// feeds them completed-bar data from NinjaTrader and reports the result.
    /// </summary>
    public partial class NQAdaptiveTrendPullbackV1 : Strategy
    {
        // Session VWAP anchor: regular trading hours open, America/New_York wall clock (see docs).
        private static readonly TimeSpan VwapAnchor = new TimeSpan(9, 30, 0);
        private static readonly TimeSpan VwapEnd = new TimeSpan(16, 0, 0);

        private StrategyConfiguration cfg;
        private TimeZoneInfo tradingZone;
        private bool configValid;
        private TimeSpan startTime, lastEntryTime;

        private EMA fastEma, slowEma;
        private ATR atr;
        private ADX adx;
        private RSI rsi;
        private SessionVwapCalculator vwap;
        private DateTime vwapDate = DateTime.MinValue;

        private BarWindow window;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name = "NQAdaptiveTrendPullbackV1";
                Description = "NQ intraday trend-continuation pullback strategy (P1: signals only).";
                Calculate = Calculate.OnBarClose;
                EntriesPerDirection = 2;
                EntryHandling = EntryHandling.AllEntries;
                IsExitOnSessionCloseStrategy = false;
                StartBehavior = StartBehavior.WaitUntilFlat;
                BarsRequiredToTrade = 22;
                ApplyPropertyDefaults();
            }
            else if (State == State.Configure)
            {
                Configure();
            }
            else if (State == State.DataLoaded)
            {
                if (!configValid) return;
                fastEma = EMA(cfg.FastEMA);
                slowEma = EMA(cfg.SlowEMA);
                atr = ATR(cfg.ATRPeriod);
                adx = ADX(cfg.ADXPeriod);
                rsi = RSI(cfg.RSIPeriod, 1);
                vwap = new SessionVwapCalculator();
                int n = cfg.SwingLookbackBars + 1;
                window = new BarWindow
                {
                    Open = new double[n], High = new double[n], Low = new double[n],
                    Close = new double[n], FastEma = new double[n], SlowEma = new double[n]
                };
            }
        }

        private void Configure()
        {
            cfg = BuildConfiguration();
            System.Collections.Generic.List<string> errors = cfg.Validate();
            try
            {
                tradingZone = TimeZoneInfo.FindSystemTimeZoneById(cfg.TradingTimeZoneId);
            }
            catch (Exception)
            {
                errors.Add("TradingTimeZoneId: unknown time zone '" + cfg.TradingTimeZoneId + "'.");
            }

            if (errors.Count > 0)
            {
                configValid = false;
                for (int i = 0; i < errors.Count; i++)
                    Log("NQAdaptiveTrendPullbackV1 invalid configuration: " + errors[i], LogLevel.Error);
                return;
            }

            StrategyConfiguration.TryParseHhmmss(cfg.TradingStartTime, out startTime);
            StrategyConfiguration.TryParseHhmmss(cfg.LastEntryTime, out lastEntryTime);
            configValid = true;
        }

        protected override void OnBarUpdate()
        {
            if (!configValid || CurrentBar < 1) return;

            DateTime local = TimeZoneInfo.ConvertTime(Time[0], Bars.TimeZoneInfo, tradingZone);
            TimeSpan tod = local.TimeOfDay;
            UpdateVwap(local, tod);

            if (CurrentBar < cfg.RequiredWarmupBars()) return;

            RegimeInput ri = new RegimeInput();
            ri.WarmedUp = true;
            ri.InSession = tod >= startTime && tod < lastEntryTime;
            ri.RiskLocked = false; // daily risk limits arrive in phase P2
            ri.LongDayAllowed = cfg.IsDayAllowed(local.DayOfWeek, true);
            ri.ShortDayAllowed = cfg.IsDayAllowed(local.DayOfWeek, false);
            ri.Close = Close[0];
            ri.FastEma = fastEma[0]; ri.FastEmaPrev = fastEma[1];
            ri.SlowEma = slowEma[0]; ri.SlowEmaPrev = slowEma[1];
            ri.Adx = adx[0];
            ri.Vwap = vwap.IsValid ? vwap.Value : double.NaN;
            ri.Atr = atr[0];
            ri.TickSize = TickSize;

            RegimeResult regime = MarketRegimeDetector.Classify(cfg, ri);
            if (regime.Regime == Regime.NoTrade)
            {
                if (cfg.EnableDebugLogging) Print(Time[0] + " no-trade: " + regime.Reason);
                return;
            }

            for (int i = 0; i < window.Length; i++)
            {
                window.Open[i] = Open[i]; window.High[i] = High[i]; window.Low[i] = Low[i]; window.Close[i] = Close[i];
                window.FastEma[i] = fastEma[i]; window.SlowEma[i] = slowEma[i];
            }

            double rsiValue = cfg.EnableRSIFilter ? rsi[0] : double.NaN;
            SignalResult s = SignalEngine.Evaluate(cfg, regime.Regime, window, atr[0], rsiValue, TickSize);
            if (cfg.EnableDebugLogging)
            {
                Print(s.IsValid
                    ? Time[0] + " SIGNAL " + (s.IsLong ? "LONG" : "SHORT") + " entry " + s.EntryPrice + " structural stop " + s.StructuralStopPrice + " (no orders in P1)"
                    : Time[0] + " " + regime.Regime + " no signal: " + s.Reason);
            }
        }

        // Bar-based session VWAP: typical price x volume from bars stamped after 09:30 until 16:00 local,
        // reset on the first such bar of each trading date. This is an approximation of trade-level VWAP.
        private void UpdateVwap(DateTime local, TimeSpan tod)
        {
            if (tod <= VwapAnchor || tod > VwapEnd) return;
            if (local.Date != vwapDate)
            {
                vwap.Reset();
                vwapDate = local.Date;
            }
            vwap.Add(High[0], Low[0], Close[0], Volume[0]);
        }
    }
}
