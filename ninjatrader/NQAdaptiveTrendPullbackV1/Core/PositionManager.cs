// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    public struct StopAmendment
    {
        public bool Amend;
        public double Price;
    }

    /// <summary>
    /// Break-even and trailing-stop decisions for ONE protective stop. Both rules compare against the same
    /// current stop, so they can never fight: a candidate is accepted only if it strictly tightens the stop and
    /// sits on the correct side of the market.
    /// </summary>
    public static class PositionManager
    {
        public static StopAmendment EvaluateBreakEven(bool isLong, double avgEntry, double currentStop,
            double lastPrice, int offsetTicks, double tickSize)
        {
            double be = PriceMath.BreakEvenPrice(avgEntry, isLong, offsetTicks, tickSize);
            return Accept(isLong, currentStop, be, lastPrice, tickSize);
        }

        /// <summary>
        /// Trailing: active once the best price since entry is at least activationTicks in profit. Candidate is
        /// best price minus trailTicks (long), and must beat the current stop by at least stepTicks.
        /// </summary>
        public static StopAmendment EvaluateTrailing(bool isLong, double avgEntry, double bestPrice, double currentStop,
            double lastPrice, int activationTicks, int trailTicks, int stepTicks, double tickSize)
        {
            double profitTicks = (isLong ? bestPrice - avgEntry : avgEntry - bestPrice) / tickSize;
            if (profitTicks + 1e-9 < activationTicks) return None();
            double candidate = PriceMath.RoundToTick(isLong ? bestPrice - trailTicks * tickSize : bestPrice + trailTicks * tickSize, tickSize);
            double gain = (isLong ? candidate - currentStop : currentStop - candidate) / tickSize;
            if (gain + 1e-9 < stepTicks) return None();
            return Accept(isLong, currentStop, candidate, lastPrice, tickSize);
        }

        private static StopAmendment Accept(bool isLong, double currentStop, double candidate, double lastPrice, double tickSize)
        {
            double improvement = (isLong ? candidate - currentStop : currentStop - candidate) / tickSize;
            if (improvement < 0.5) return None(); // not strictly tighter: never loosen, never re-send an equal stop
            bool belowMarket = isLong ? candidate <= lastPrice - tickSize : candidate >= lastPrice + tickSize;
            if (!belowMarket) return None();      // would be at or through the market; keep the existing stop
            StopAmendment a = new StopAmendment();
            a.Amend = true;
            a.Price = candidate;
            return a;
        }

        private static StopAmendment None()
        {
            return new StopAmendment();
        }
    }
}
