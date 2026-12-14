// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;
using System.Collections.Generic;

namespace NinjaTrader.NinjaScript.NQSuite
{
    /// <summary>
    /// Plain copy of every user-facing parameter of NQAdaptiveTrendPullbackV1 plus the startup
    /// validation rules. The NinjaScript adapter copies its properties into one of these in
    /// State.Configure and refuses to start when <see cref="Validate"/> returns any message.
    /// Units: ticks are instrument ticks, *ATR values are multiples of ATR, times are HHMMSS.
    /// </summary>
    public sealed class StrategyConfiguration
    {
        public const int HardMaxStopTicks = 80;
        public const int HardLastEntryTime = 121500;
        public const int HardForceFlatTime = 130000;

        // 01. General
        public bool EnableLong = true;
        public bool EnableShort = true;
        public bool EnableDebugLogging = false;

        // 02. Position sizing
        public int Target1Quantity = 1;
        public int Target2Quantity = 1;
        public int MaxPositionSize = 2;

        // 03. Stops and targets
        public int Target1Ticks = 40;
        public int Target2Ticks = 60;
        public int MaxStopLossTicks = 80;
        public int MinStopLossTicks = 20;
        public bool UseATRStop = true;
        public double ATRStopMultiplier = 1.5;
        public int SwingStopBufferTicks = 2;

        // 04. Breakeven
        public bool EnableBreakEven = true;
        public bool BreakEvenAfterTarget1 = true;
        public int BreakEvenTriggerTicks = 40;
        public int BreakEvenOffsetTicks = 2;

        // 05. Trailing stop
        public bool EnableTrailingStop = false;
        public int TrailingActivationTicks = 40;
        public int TrailingStopTicks = 20;
        public int TrailingStepTicks = 4;

        // 06. Indicators
        public int FastEMA = 9;
        public int SlowEMA = 21;
        public int ATRPeriod = 14;
        public int ADXPeriod = 14;
        public bool EnableADXFilter = true;
        public double MinimumADX = 25;
        public bool EnableVWAPFilter = true;
        public bool EnableRSIFilter = false;
        public int RSIPeriod = 14;
        public int RSIOverbought = 70;
        public int RSIOversold = 30;

        // 07. Pullback detection
        public int PullbackWindowBars = 3;
        public int SwingLookbackBars = 10;
        public double MinPullbackDepthATR = 0.75;
        public double FastEMAZoneATR = 0.25;
        public double MaxSlowEMAPenetrationATR = 0.5;

        // 08. Entry orders
        public double EntryOffsetATR = 0.1;
        public int EntryOrderValidBars = 2;
        public bool EnableLimitEntries = false;
        public int LimitOffsetTicks = 2;
        public int CooldownBars = 3;

        // 09. Volatility filters
        public bool EnableVolatilityFilter = true;
        public int MinimumATRTicks = 16;
        public int MaximumATRTicks = 120;
        public double MaxSignalBarATR = 1.5;

        // 10. Daily risk limits
        public int MaxTradesPerDay = 4;
        public int MaxLossesPerDay = 2;
        public double DailyLossLimitUSD = 800;
        public double DailyProfitLimitUSD = 0;
        public bool FlattenOnDailyLoss = true;

        // 11. Time and session (HHMMSS in TradingTimeZoneId)
        public int TradingStartTime = 93500;
        public int LastEntryTime = 121500;
        public int ForceFlatTime = 130000;
        public string TradingTimeZoneId = "Eastern Standard Time";
        /// <summary>Zone NinjaTrader stamps bar times in: "Local" or a Windows time zone id.</summary>
        public string DataTimeZoneId = "Local";

        // 12/13. Day filters, index 0 = Monday ... 4 = Friday
        public bool[] BuyDays = new bool[] { true, true, true, true, true };
        public bool[] SellDays = new bool[] { true, true, true, true, true };

        /// <summary>Bars needed before any signal may be evaluated.</summary>
        public int RequiredWarmupBars()
        {
            int m = Math.Max(Math.Max(SlowEMA, ATRPeriod), Math.Max(ADXPeriod, RSIPeriod));
            return Math.Max(m, SwingLookbackBars) + 1;
        }

        /// <summary>True when the given day (Monday=0..Friday=4) allows the direction; weekends never do.</summary>
        public bool IsDayAllowed(DayOfWeek day, bool isLong)
        {
            int i = (int)day - 1;
            if (i < 0 || i > 4) return false;
            return isLong ? BuyDays[i] : SellDays[i];
        }

        /// <summary>Converts HHMMSS to a time of day; false when it is not a valid clock time.</summary>
        public static bool TryParseHhmmss(int hhmmss, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            if (hhmmss < 0 || hhmmss > 235959) return false;
            int h = hhmmss / 10000, m = (hhmmss / 100) % 100, s = hhmmss % 100;
            if (h > 23 || m > 59 || s > 59) return false;
            t = new TimeSpan(h, m, s);
            return true;
        }

        /// <summary>Every violated rule, each naming the offending property. Empty list = valid.</summary>
        public List<string> Validate()
        {
            List<string> e = new List<string>();

            if (!EnableLong && !EnableShort) e.Add("EnableLong/EnableShort: at least one trading direction must be enabled.");
            if (EnableLong && !AnyDay(BuyDays)) e.Add("BuyMonday..BuyFriday: long trading is enabled but no buy day is selected.");
            if (EnableShort && !AnyDay(SellDays)) e.Add("SellMonday..SellFriday: short trading is enabled but no sell day is selected.");

            if (Target1Quantity < 1) e.Add("Target1Quantity must be >= 1.");
            if (Target2Quantity < 0) e.Add("Target2Quantity must be >= 0.");
            if (MaxPositionSize < 1) e.Add("MaxPositionSize must be >= 1.");
            if (Target1Quantity + Target2Quantity > MaxPositionSize)
                e.Add("Target1Quantity + Target2Quantity must be <= MaxPositionSize.");

            if (Target1Ticks <= 0) e.Add("Target1Ticks must be > 0.");
            if (Target2Quantity > 0 && Target2Ticks <= Target1Ticks)
                e.Add("Target2Ticks must be greater than Target1Ticks when Target2Quantity > 0.");
            if (MinStopLossTicks < 1) e.Add("MinStopLossTicks must be >= 1.");
            if (MinStopLossTicks > MaxStopLossTicks) e.Add("MinStopLossTicks must be <= MaxStopLossTicks.");
            if (MaxStopLossTicks > HardMaxStopTicks) e.Add("MaxStopLossTicks must be <= " + HardMaxStopTicks + ".");
            if (ATRStopMultiplier <= 0 || double.IsNaN(ATRStopMultiplier)) e.Add("ATRStopMultiplier must be > 0.");
            if (SwingStopBufferTicks < 0) e.Add("SwingStopBufferTicks must be >= 0.");

            if (BreakEvenOffsetTicks < 0) e.Add("BreakEvenOffsetTicks must be >= 0.");
            if (EnableBreakEven && !BreakEvenAfterTarget1 && BreakEvenTriggerTicks < 1)
                e.Add("BreakEvenTriggerTicks must be >= 1.");
            if (EnableTrailingStop)
            {
                if (TrailingActivationTicks < 1) e.Add("TrailingActivationTicks must be >= 1.");
                if (TrailingStopTicks < 1) e.Add("TrailingStopTicks must be >= 1.");
                if (TrailingStepTicks < 1) e.Add("TrailingStepTicks must be >= 1.");
            }

            if (FastEMA < 2) e.Add("FastEMA must be >= 2.");
            if (FastEMA >= SlowEMA) e.Add("FastEMA must be less than SlowEMA.");
            if (ATRPeriod < 2) e.Add("ATRPeriod must be >= 2.");
            if (ADXPeriod < 2) e.Add("ADXPeriod must be >= 2.");
            if (RSIPeriod < 2) e.Add("RSIPeriod must be >= 2.");
            if (RSIOversold >= RSIOverbought) e.Add("RSIOversold must be less than RSIOverbought.");
            if (double.IsNaN(MinimumADX) || MinimumADX < 0) e.Add("MinimumADX must be >= 0.");

            if (PullbackWindowBars < 1) e.Add("PullbackWindowBars must be >= 1.");
            if (SwingLookbackBars < PullbackWindowBars) e.Add("SwingLookbackBars must be >= PullbackWindowBars.");
            if (MinPullbackDepthATR <= 0 || double.IsNaN(MinPullbackDepthATR)) e.Add("MinPullbackDepthATR must be > 0.");
            if (FastEMAZoneATR < 0 || double.IsNaN(FastEMAZoneATR)) e.Add("FastEMAZoneATR must be >= 0.");
            if (MaxSlowEMAPenetrationATR < 0 || double.IsNaN(MaxSlowEMAPenetrationATR)) e.Add("MaxSlowEMAPenetrationATR must be >= 0.");

            if (EntryOffsetATR < 0 || double.IsNaN(EntryOffsetATR)) e.Add("EntryOffsetATR must be >= 0.");
            if (EntryOrderValidBars < 1) e.Add("EntryOrderValidBars must be >= 1.");
            if (LimitOffsetTicks < 0) e.Add("LimitOffsetTicks must be >= 0.");
            if (CooldownBars < 0) e.Add("CooldownBars must be >= 0.");

            if (MinimumATRTicks >= MaximumATRTicks) e.Add("MinimumATRTicks must be less than MaximumATRTicks.");
            if (MaxSignalBarATR <= 0 || double.IsNaN(MaxSignalBarATR)) e.Add("MaxSignalBarATR must be > 0.");

            if (MaxTradesPerDay < 1) e.Add("MaxTradesPerDay must be >= 1.");
            if (MaxLossesPerDay < 1) e.Add("MaxLossesPerDay must be >= 1.");
            if (DailyLossLimitUSD < 0 || double.IsNaN(DailyLossLimitUSD)) e.Add("DailyLossLimitUSD must be >= 0 (0 = off).");
            if (DailyProfitLimitUSD < 0 || double.IsNaN(DailyProfitLimitUSD)) e.Add("DailyProfitLimitUSD must be >= 0 (0 = off).");

            ValidateTimes(e);
            if (BuyDays == null || BuyDays.Length != 5 || SellDays == null || SellDays.Length != 5)
                e.Add("Day filters must define exactly five weekdays (Monday..Friday).");
            return e;
        }

        private void ValidateTimes(List<string> e)
        {
            TimeSpan start, last, flat;
            bool okStart = TryParseHhmmss(TradingStartTime, out start);
            bool okLast = TryParseHhmmss(LastEntryTime, out last);
            bool okFlat = TryParseHhmmss(ForceFlatTime, out flat);
            if (!okStart) e.Add("TradingStartTime is not a valid HHMMSS time.");
            if (!okLast) e.Add("LastEntryTime is not a valid HHMMSS time.");
            if (!okFlat) e.Add("ForceFlatTime is not a valid HHMMSS time.");
            if (okStart && okLast && TradingStartTime >= LastEntryTime) e.Add("TradingStartTime must be before LastEntryTime.");
            if (okLast && okFlat && LastEntryTime >= ForceFlatTime) e.Add("LastEntryTime must be before ForceFlatTime.");
            if (LastEntryTime > HardLastEntryTime) e.Add("LastEntryTime must be <= " + HardLastEntryTime + ".");
            if (ForceFlatTime > HardForceFlatTime) e.Add("ForceFlatTime must be <= " + HardForceFlatTime + ".");
            if (string.IsNullOrWhiteSpace(TradingTimeZoneId)) e.Add("TradingTimeZoneId must not be empty.");
            if (string.IsNullOrWhiteSpace(DataTimeZoneId)) e.Add("DataTimeZoneId must not be empty.");
        }

        private static bool AnyDay(bool[] days)
        {
            if (days == null) return false;
            for (int i = 0; i < days.Length; i++) if (days[i]) return true;
            return false;
        }
    }
}
