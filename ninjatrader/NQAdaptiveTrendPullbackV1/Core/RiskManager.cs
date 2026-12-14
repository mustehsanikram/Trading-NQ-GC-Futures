// Pure logic, no NinjaTrader references. Conservative C# so NT8 compiles it.
using System;

namespace NinjaTrader.NinjaScript.NQSuite
{
    public enum RiskReason
    {
        None,
        DayLocked,
        MaxTrades,
        MaxLosses,
        DailyLoss,
        DailyProfit,
        PositionSize,
        InsufficientBudget,
        Cooldown
    }

    public struct RiskDecision
    {
        public bool Allowed;
        public RiskReason Reason;
    }

    /// <summary>
    /// Strategy-level daily risk accounting. T1 and T2 are one logical trade: it is counted when its first
    /// execution arrives and classified (win/loss) only when everything is closed. PnL here is strategy-level,
    /// computed from fills and EXCLUDES commissions; it is not account PnL.
    /// </summary>
    public sealed class RiskManager
    {
        private readonly StrategyConfiguration _cfg;
        private readonly double _tickValue;

        public bool HasDate { get; private set; }
        public DateTime TradingDate { get; private set; }
        public int TradesToday { get; private set; }
        public int LossesToday { get; private set; }
        public double RealizedUsd { get; private set; }
        public bool IsLocked { get; private set; }
        public RiskReason LockReason { get; private set; }

        public RiskManager(StrategyConfiguration cfg, double tickValueUsd)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            if (!(tickValueUsd > 0)) throw new ArgumentException("tickValueUsd must be > 0");
            _cfg = cfg;
            _tickValue = tickValueUsd;
        }

        /// <summary>
        /// Call once per bar with the trading date. Counters reset only when the date changes AND the strategy
        /// has no open position or working order; otherwise the old day stays in force until reconciled.
        /// Returns true when a reset happened.
        /// </summary>
        public bool RollDate(DateTime tradingDate, bool hasExposure)
        {
            DateTime d = tradingDate.Date;
            if (!HasDate) { HasDate = true; TradingDate = d; return false; }
            if (d == TradingDate) return false;
            if (hasExposure) return false;
            TradingDate = d;
            TradesToday = 0;
            LossesToday = 0;
            RealizedUsd = 0;
            IsLocked = false;
            LockReason = RiskReason.None;
            return true;
        }

        public double InitialRiskUsd(int stopTicks, int quantity)
        {
            return stopTicks * _tickValue * quantity;
        }

        public RiskDecision CheckEntry(int plannedQuantity, int currentQuantity, int stopTicks,
            double unrealizedUsd, int barsSinceTradeClosed)
        {
            if (IsLocked) return Deny(LockReason == RiskReason.None ? RiskReason.DayLocked : LockReason);
            if (TradesToday >= _cfg.MaxTradesPerDay) return Deny(RiskReason.MaxTrades);
            if (LossesToday >= _cfg.MaxLossesPerDay) return Deny(RiskReason.MaxLosses);
            if (currentQuantity + plannedQuantity > _cfg.MaxPositionSize) return Deny(RiskReason.PositionSize);
            if (barsSinceTradeClosed < _cfg.CooldownBars) return Deny(RiskReason.Cooldown);

            bool flatten;
            RiskReason breach = CheckLimits(unrealizedUsd, out flatten);
            if (breach != RiskReason.None) return Deny(breach);

            if (_cfg.DailyLossLimitUSD > 0)
            {
                double remaining = _cfg.DailyLossLimitUSD + RealizedUsd + unrealizedUsd;
                if (InitialRiskUsd(stopTicks, plannedQuantity) > remaining) return Deny(RiskReason.InsufficientBudget);
            }
            RiskDecision ok = new RiskDecision();
            ok.Allowed = true;
            return ok;
        }

        /// <summary>
        /// Evaluates the daily loss and profit limits on realized + unrealized PnL. A breach locks entries until the
        /// next trading date. <paramref name="flattenRequired"/> is true only for the loss limit when
        /// FlattenOnDailyLoss is set.
        /// </summary>
        public RiskReason CheckLimits(double unrealizedUsd, out bool flattenRequired)
        {
            flattenRequired = false;
            double pnl = RealizedUsd + unrealizedUsd;
            if (_cfg.DailyLossLimitUSD > 0 && pnl <= -_cfg.DailyLossLimitUSD)
            {
                Lock(RiskReason.DailyLoss);
                flattenRequired = _cfg.FlattenOnDailyLoss;
                return RiskReason.DailyLoss;
            }
            if (_cfg.DailyProfitLimitUSD > 0 && pnl >= _cfg.DailyProfitLimitUSD)
            {
                Lock(RiskReason.DailyProfit);
                return RiskReason.DailyProfit;
            }
            return IsLocked ? LockReason : RiskReason.None;
        }

        public void RecordTradeStarted()
        {
            TradesToday++;
            if (TradesToday >= _cfg.MaxTradesPerDay) Lock(RiskReason.MaxTrades);
        }

        public void RecordTradeClosed(double netUsd)
        {
            RealizedUsd += netUsd;
            if (netUsd < 0)
            {
                LossesToday++;
                if (LossesToday >= _cfg.MaxLossesPerDay) Lock(RiskReason.MaxLosses);
            }
        }

        private void Lock(RiskReason reason)
        {
            if (IsLocked) return; // keep the first reason
            IsLocked = true;
            LockReason = reason;
        }

        private static RiskDecision Deny(RiskReason r)
        {
            RiskDecision d = new RiskDecision();
            d.Allowed = false;
            d.Reason = r;
            return d;
        }
    }
}
