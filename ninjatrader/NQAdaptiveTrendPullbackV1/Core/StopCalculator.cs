// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    public enum EntryOrderType { StopMarket, Limit }

    public struct EntryPlan
    {
        public bool IsLong;
        public EntryOrderType Type;
        /// <summary>Tick-aligned stop trigger price or limit price.</summary>
        public double Price;
    }

    public enum StopRejection { None, InvalidInput, InvalidStructure, StopTooWide }

    public struct StopPlan
    {
        public bool Accepted;
        public StopRejection Reason;
        /// <summary>Initial protective distance, measured from the (actual) fill price.</summary>
        public int StopTicks;
        /// <summary>Stop level implied by the planned entry; informational, the order is placed in ticks from the fill.</summary>
        public double PlannedStopPrice;
    }

    /// <summary>Turns a valid signal into the order to place and the initial stop distance (hard-capped).</summary>
    public static class StopCalculator
    {
        /// <summary>
        /// Stop-market mode uses the signal's breakout price. Limit mode rests a limit inside the signal bar:
        /// long at signal-bar high minus the offset, short at signal-bar low plus the offset.
        /// </summary>
        public static EntryPlan PlanEntry(StrategyConfiguration cfg, SignalResult s, double tickSize)
        {
            EntryPlan p = new EntryPlan();
            p.IsLong = s.IsLong;
            if (cfg.EnableLimitEntries)
            {
                p.Type = EntryOrderType.Limit;
                double off = cfg.LimitOffsetTicks * tickSize;
                p.Price = PriceMath.RoundToTick(s.IsLong ? s.SignalBarHigh - off : s.SignalBarLow + off, tickSize);
            }
            else
            {
                p.Type = EntryOrderType.StopMarket;
                p.Price = s.EntryPrice;
            }
            return p;
        }

        /// <summary>
        /// Required stop = max(ATR stop, structural stop, minimum) when UseATRStop, otherwise MaxStopLossTicks.
        /// A result above MaxStopLossTicks is a rejection; the stop is never silently shrunk.
        /// </summary>
        public static StopPlan Compute(StrategyConfiguration cfg, bool isLong, double entryPrice,
            double structuralStopPrice, double atr, double tickSize)
        {
            if (!(tickSize > 0) || !(atr > 0) || double.IsInfinity(atr) || double.IsNaN(entryPrice)
                || double.IsNaN(structuralStopPrice))
                return Reject(StopRejection.InvalidInput);

            double structural = (isLong ? entryPrice - structuralStopPrice : structuralStopPrice - entryPrice) / tickSize;
            int structuralTicks = CeilTicks(structural);
            if (structuralTicks <= 0) return Reject(StopRejection.InvalidStructure);

            int required;
            if (cfg.UseATRStop)
            {
                int atrTicks = CeilTicks(atr * cfg.ATRStopMultiplier / tickSize);
                required = Math.Max(Math.Max(atrTicks, structuralTicks), cfg.MinStopLossTicks);
            }
            else
            {
                required = cfg.MaxStopLossTicks;
            }
            if (required > cfg.MaxStopLossTicks) return Reject(StopRejection.StopTooWide);

            StopPlan p = new StopPlan();
            p.Accepted = true;
            p.Reason = StopRejection.None;
            p.StopTicks = required;
            p.PlannedStopPrice = PriceMath.StopPrice(entryPrice, isLong, required, tickSize);
            return p;
        }

        // Ceiling with a small tolerance so 24.0000000001 does not become 25.
        private static int CeilTicks(double ticks)
        {
            return (int)Math.Ceiling(ticks - 1e-9);
        }

        private static StopPlan Reject(StopRejection r)
        {
            StopPlan p = new StopPlan();
            p.Accepted = false;
            p.Reason = r;
            return p;
        }
    }
}
