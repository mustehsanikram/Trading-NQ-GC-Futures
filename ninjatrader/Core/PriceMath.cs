// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    /// <summary>
    /// Tick arithmetic. Prices are double (the NinjaScript convention), so every result is
    /// snapped to the tick grid with RoundToTick; compare prices with a tolerance of tickSize/2,
    /// never with ==.
    /// </summary>
    public static class PriceMath
    {
        private static void CheckTick(double tickSize)
        {
            if (double.IsNaN(tickSize) || double.IsInfinity(tickSize) || tickSize <= 0)
                throw new ArgumentException("tickSize must be a finite number > 0");
        }

        private static void CheckTicks(int ticks)
        {
            if (ticks < 0) throw new ArgumentException("tick count must be >= 0");
        }

        public static double RoundToTick(double price, double tickSize)
        {
            CheckTick(tickSize);
            if (double.IsNaN(price) || double.IsInfinity(price)) throw new ArgumentException("price must be finite");
            return Math.Round(price / tickSize, MidpointRounding.AwayFromZero) * tickSize;
        }

        /// <summary>Target price from the ACTUAL fill price. Long: +ticks, short: -ticks.</summary>
        public static double TargetPrice(double fillPrice, bool isLong, int ticks, double tickSize)
        {
            CheckTicks(ticks);
            double d = ticks * tickSize;
            return RoundToTick(isLong ? fillPrice + d : fillPrice - d, tickSize);
        }

        public static double StopPrice(double fillPrice, bool isLong, int ticks, double tickSize)
        {
            CheckTicks(ticks);
            double d = ticks * tickSize;
            return RoundToTick(isLong ? fillPrice - d : fillPrice + d, tickSize);
        }

        /// <summary>Break-even stop: fill price +/- offset ticks in the profitable direction.</summary>
        public static double BreakEvenPrice(double fillPrice, bool isLong, int offsetTicks, double tickSize)
        {
            CheckTicks(offsetTicks);
            double d = offsetTicks * tickSize;
            return RoundToTick(isLong ? fillPrice + d : fillPrice - d, tickSize);
        }

        /// <summary>True when newStop is at least as protective as oldStop (never widen).</summary>
        public static bool IsStopTighter(double oldStop, double newStop, bool isLong)
        {
            return isLong ? newStop >= oldStop : newStop <= oldStop;
        }

        public static int ClampStopTicks(int ticks, int min, int max)
        {
            if (min > max) throw new ArgumentException("min must be <= max");
            return Math.Max(min, Math.Min(max, ticks));
        }

        public static bool IsValidPrice(double p)
        {
            return !double.IsNaN(p) && !double.IsInfinity(p) && p > 0;
        }
    }
}
