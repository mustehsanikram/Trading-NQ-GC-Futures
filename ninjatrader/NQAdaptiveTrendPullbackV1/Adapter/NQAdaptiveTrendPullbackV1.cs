// NinjaScript adapter. NOT COMPILED: NinjaTrader 8 is not available where this was written.
// Phase P2: entries, protective orders, breakeven/trailing, daily risk. Cutoff cancellation, force-flat and the
// secondary 1-minute series arrive in phase P3, so this version must not be run against a funded account.
// Every decision lives in the NT-free Core classes; this class only translates NinjaTrader events into
// Core calls and Core answers into managed-order calls.
using System;
using NinjaTrader.Cbi;
using NinjaTrader.NinjaScript.Indicators;
using NinjaTrader.NinjaScript.NQSuite;

namespace NinjaTrader.NinjaScript.Strategies
{
    public partial class NQAdaptiveTrendPullbackV1 : Strategy
    {
        // Session VWAP anchor: regular trading hours open, trading-time-zone wall clock (see docs).
        private static readonly TimeSpan VwapAnchor = new TimeSpan(9, 30, 0);
        private static readonly TimeSpan VwapEnd = new TimeSpan(16, 0, 0);

        private const string StopLossName = "Stop loss";       // NinjaTrader's default name for Set-generated stops
        private const string ProfitTargetName = "Profit target"; // and targets
        private const string FlattenName = "Flatten";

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

        private TradeLifecycle lifecycle;
        private RiskManager risk;
        private double tickValue;

        private readonly Order[] entryOrders = new Order[2];
        private int entryBar;
        private int activeStopTicks;
        private readonly double[] currentStop = new double[2];
        private bool breakEvenPending;
        private double bestPrice;
        private int fillBar;
        private int lastClosedBar = int.MinValue;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Name = "NQAdaptiveTrendPullbackV1";
                Description = "NQ intraday trend-continuation pullback strategy (P2: no cutoff/force-flat yet).";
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
                tickValue = TickSize * Instrument.MasterInstrument.PointValue;
                lifecycle = new TradeLifecycle(TickSize, tickValue, cfg.EnableBreakEven && cfg.BreakEvenAfterTarget1);
                risk = new RiskManager(cfg, tickValue);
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

        // ---------------------------------------------------------------- bar processing

        protected override void OnBarUpdate()
        {
            if (!configValid || CurrentBar < 1) return;

            // UNVERIFIED (resolved in P3): NinjaTrader bar times are assumed to be in the computer's local time zone.
            DateTime local = TimeZoneInfo.ConvertTime(Time[0], TimeZoneInfo.Local, tradingZone);
            TimeSpan tod = local.TimeOfDay;
            UpdateVwap(local, tod);

            if (risk.RollDate(local.Date, lifecycle.HasExposure)) lifecycle.UnlockDay();

            if (lifecycle.OpenQuantity > 0)
            {
                if (CurrentBar > fillBar) UpdateBestPrice();
                CheckDailyLimits(Close[0]);
                ManageStops(Close[0]);
            }
            ExpireWorkingEntries();

            if (CurrentBar < cfg.RequiredWarmupBars()) return;
            if (lifecycle.State != TradeState.Idle) return;

            TryEnter(local, tod);
        }

        private void TryEnter(DateTime local, TimeSpan tod)
        {
            RegimeInput ri = new RegimeInput();
            ri.WarmedUp = true;
            ri.InSession = tod >= startTime && tod < lastEntryTime;
            ri.RiskLocked = risk.IsLocked;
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
                Diag(Time[0] + " no-trade: " + regime.Reason);
                return;
            }

            for (int i = 0; i < window.Length; i++)
            {
                window.Open[i] = Open[i]; window.High[i] = High[i]; window.Low[i] = Low[i]; window.Close[i] = Close[i];
                window.FastEma[i] = fastEma[i]; window.SlowEma[i] = slowEma[i];
            }
            double rsiValue = cfg.EnableRSIFilter ? rsi[0] : double.NaN;
            SignalResult s = SignalEngine.Evaluate(cfg, regime.Regime, window, atr[0], rsiValue, TickSize);
            if (!s.IsValid)
            {
                Diag(Time[0] + " " + regime.Regime + " no signal: " + s.Reason);
                return;
            }

            EntryPlan plan = StopCalculator.PlanEntry(cfg, s, TickSize);
            plan.Price = KeepOnTheRightSideOfTheMarket(plan);
            StopPlan stop = StopCalculator.Compute(cfg, s.IsLong, plan.Price, s.StructuralStopPrice, s.Atr, TickSize);
            if (!stop.Accepted)
            {
                Diag(Time[0] + " signal rejected by stop rules: " + stop.Reason);
                return;
            }

            int qty = cfg.Target1Quantity + cfg.Target2Quantity;
            int barsSinceClose = lastClosedBar == int.MinValue ? int.MaxValue : CurrentBar - lastClosedBar;
            RiskDecision rd = risk.CheckEntry(qty, lifecycle.OpenQuantity, stop.StopTicks, lifecycle.UnrealizedUsd(Close[0]), barsSinceClose);
            if (!rd.Allowed)
            {
                Diag(Time[0] + " signal rejected by risk rules: " + rd.Reason);
                return;
            }
            SubmitEntry(s.IsLong, plan, stop.StopTicks);
        }

        // A buy stop must sit above the last close and a sell stop below it; a limit must be on the passive side.
        // Rounded prices can land exactly on the close, so push them one tick away rather than submit an invalid order.
        private double KeepOnTheRightSideOfTheMarket(EntryPlan p)
        {
            double last = Close[0];
            if (p.Type == EntryOrderType.StopMarket)
            {
                if (p.IsLong && p.Price <= last) return PriceMath.RoundToTick(last + TickSize, TickSize);
                if (!p.IsLong && p.Price >= last) return PriceMath.RoundToTick(last - TickSize, TickSize);
            }
            else
            {
                if (p.IsLong && p.Price >= last) return PriceMath.RoundToTick(last - TickSize, TickSize);
                if (!p.IsLong && p.Price <= last) return PriceMath.RoundToTick(last + TickSize, TickSize);
            }
            return p.Price;
        }

        // ---------------------------------------------------------------- order submission

        private static string SignalName(bool isLong, Leg leg)
        {
            return (isLong ? "Long_" : "Short_") + (leg == Leg.T1 ? "T1" : "T2");
        }

        private void SubmitEntry(bool isLong, EntryPlan plan, int stopTicks)
        {
            if (!lifecycle.Begin(isLong, cfg.Target1Quantity, cfg.Target2Quantity)) return;
            activeStopTicks = stopTicks;
            breakEvenPending = false;

            // Managed approach: stop and target levels are set BEFORE the entry order so they attach on fill.
            // Ticks mode measures from the actual fill price, so slippage cannot widen the initial risk.
            ConfigureProtection(SignalName(isLong, Leg.T1), cfg.Target1Ticks, stopTicks);
            if (cfg.Target2Quantity > 0) ConfigureProtection(SignalName(isLong, Leg.T2), cfg.Target2Ticks, stopTicks);

            entryOrders[0] = PlaceEntry(isLong, plan, cfg.Target1Quantity, SignalName(isLong, Leg.T1));
            entryOrders[1] = cfg.Target2Quantity > 0
                ? PlaceEntry(isLong, plan, cfg.Target2Quantity, SignalName(isLong, Leg.T2))
                : null;

            lifecycle.EntrySubmitted();
            entryBar = CurrentBar;
            Diag(Time[0] + " ENTRY " + (isLong ? "LONG" : "SHORT") + " " + plan.Type + " @ " + plan.Price + " stop " + stopTicks + " ticks");
        }

        private void ConfigureProtection(string signal, int targetTicks, int stopTicks)
        {
            SetStopLoss(signal, CalculationMode.Ticks, stopTicks, false);
            SetProfitTarget(signal, CalculationMode.Ticks, targetTicks);
        }

        private Order PlaceEntry(bool isLong, EntryPlan plan, int quantity, string signal)
        {
            // Advanced overload: barsInProgressIndex 0, isLiveUntilCancelled true (orders otherwise expire at bar end).
            if (plan.Type == EntryOrderType.StopMarket)
                return isLong
                    ? EnterLongStopMarket(0, true, quantity, plan.Price, signal)
                    : EnterShortStopMarket(0, true, quantity, plan.Price, signal);
            return isLong
                ? EnterLongLimit(0, true, quantity, plan.Price, signal)
                : EnterShortLimit(0, true, quantity, plan.Price, signal);
        }

        private void ExpireWorkingEntries()
        {
            if (!lifecycle.HasWorkingEntry || CurrentBar - entryBar < cfg.EntryOrderValidBars) return;
            CancelWorkingEntries();
        }

        private void CancelWorkingEntries()
        {
            for (int i = 0; i < 2; i++)
            {
                Order o = entryOrders[i];
                if (o != null && (o.OrderState == OrderState.Working || o.OrderState == OrderState.Accepted
                                  || o.OrderState == OrderState.PartFilled || o.OrderState == OrderState.Submitted))
                    CancelOrder(o);
            }
        }

        private void FlattenAll(string reason)
        {
            Log("NQAdaptiveTrendPullbackV1 flattening: " + reason, LogLevel.Warning);
            CancelWorkingEntries();
            lifecycle.RequestFlatten();
            for (int i = 0; i < 2; i++)
            {
                Leg leg = i == 0 ? Leg.T1 : Leg.T2;
                if (lifecycle.OpenQuantityOf(leg) == 0) continue;
                string signal = SignalName(lifecycle.IsLong, leg);
                if (lifecycle.IsLong) ExitLong(FlattenName, signal);
                else ExitShort(FlattenName, signal);
            }
        }

        // ---------------------------------------------------------------- order and execution callbacks

        protected override void OnOrderUpdate(Order order, double limitPrice, double stopPrice, int quantity,
            int filled, double averageFillPrice, OrderState orderState, DateTime time, ErrorCode error, string comment)
        {
            if (!configValid || order == null) return;

            // Keep the latest order object: NinjaTrader replaces historical orders with new ones at the
            // historical-to-realtime transition, and cancelling a stale reference can disable the strategy.
            Leg entryLeg;
            bool entryIsLong;
            if (TryParseEntrySignal(order.Name, out entryLeg, out entryIsLong)) entryOrders[(int)entryLeg] = order;

            bool ended = orderState == OrderState.Cancelled || orderState == OrderState.Rejected;
            if (!ended) return;

            if (order.Name == StopLossName || order.Name == ProfitTargetName)
            {
                // Only a REJECTED protective order is an emergency; a cancelled one is the normal OCO cleanup.
                if (orderState == OrderState.Rejected) ProtectiveRejected(order.Name + " rejected: " + comment);
                return;
            }

            Leg leg;
            bool isLong;
            if (!TryParseEntrySignal(order.Name, out leg, out isLong)) return;
            if (orderState == OrderState.Rejected) Log("NQAdaptiveTrendPullbackV1 entry rejected: " + comment, LogLevel.Warning);
            LifecycleResult r = lifecycle.OnEntryEnded(leg);
            if (r.Accepted) Apply(r, Close[0]);
        }

        protected override void OnExecutionUpdate(Execution execution, string executionId, double price, int quantity,
            MarketPosition marketPosition, string orderId, DateTime time)
        {
            if (!configValid || execution == null || execution.Order == null) return;
            Order o = execution.Order;

            Leg leg;
            bool isLong;
            if (TryParseEntrySignal(o.Name, out leg, out isLong))
            {
                OnEntryExecution(executionId, leg, isLong, quantity, price);
                return;
            }
            if (!TryParseEntrySignal(o.FromEntrySignal, out leg, out isLong)) return;

            ExitKind kind = o.Name == ProfitTargetName ? ExitKind.Target
                          : o.Name == StopLossName ? ExitKind.Stop : ExitKind.Flatten;
            LifecycleResult r = lifecycle.OnExitFill(executionId, leg, kind, quantity, price);
            if (!r.Accepted) return;
            Apply(r, price);
        }

        private void OnEntryExecution(string executionId, Leg leg, bool isLong, int quantity, double price)
        {
            LifecycleResult r = lifecycle.OnEntryFill(executionId, leg, isLong, quantity, price);
            if (!r.Accepted) return;
            if (r.TradeStarted)
            {
                risk.RecordTradeStarted();
                fillBar = CurrentBar;
                bestPrice = price;
            }
            currentStop[(int)leg] = PriceMath.StopPrice(lifecycle.AverageEntry(leg), isLong, activeStopTicks, TickSize);
            Apply(r, price);
        }

        private void Apply(LifecycleResult r, double referencePrice)
        {
            switch (r.Action)
            {
                case LifecycleAction.ActivateBreakEven:
                    breakEvenPending = true;
                    ManageStops(referencePrice); // retried every bar until the stop is in place
                    break;
                case LifecycleAction.FlattenNow:
                    FlattenAll("late or unexpected fill");
                    break;
                case LifecycleAction.ErrorLock:
                    FlattenAll("position bookkeeping error");
                    break;
                case LifecycleAction.TradeClosed:
                    risk.RecordTradeClosed(r.NetUsd);
                    lastClosedBar = CurrentBar;
                    breakEvenPending = false;
                    Diag("trade closed, net " + r.NetUsd + " USD (before commissions)");
                    break;
            }
        }

        private void ProtectiveRejected(string reason)
        {
            Log("NQAdaptiveTrendPullbackV1 PROTECTIVE ORDER PROBLEM: " + reason, LogLevel.Error);
            LifecycleResult r = lifecycle.OnProtectiveRejected();
            Apply(r, Close[0]);
        }

        // ---------------------------------------------------------------- stops and daily limits

        private void UpdateBestPrice()
        {
            bestPrice = lifecycle.IsLong ? Math.Max(bestPrice, High[0]) : Math.Min(bestPrice, Low[0]);
        }

        private void ManageStops(double lastPrice)
        {
            if (lifecycle.OpenQuantity == 0) return;
            bool isLong = lifecycle.IsLong;
            bool allAtBreakEven = true;
            for (int i = 0; i < 2; i++)
            {
                Leg leg = i == 0 ? Leg.T1 : Leg.T2;
                if (lifecycle.OpenQuantityOf(leg) == 0) continue;
                double avg = lifecycle.AverageEntry(leg);

                if (cfg.EnableBreakEven)
                {
                    double favorable = (isLong ? bestPrice - avg : avg - bestPrice) / TickSize;
                    bool triggered = breakEvenPending || (!cfg.BreakEvenAfterTarget1 && favorable + 1e-9 >= cfg.BreakEvenTriggerTicks);
                    if (triggered)
                    {
                        StopAmendment a = PositionManager.EvaluateBreakEven(isLong, avg, currentStop[i], lastPrice, cfg.BreakEvenOffsetTicks, TickSize);
                        if (a.Amend) AmendStop(isLong, leg, a.Price);
                        double be = PriceMath.BreakEvenPrice(avg, isLong, cfg.BreakEvenOffsetTicks, TickSize);
                        if (!PriceMath.IsStopTighter(be, currentStop[i], isLong)) allAtBreakEven = false;
                    }
                }
                if (cfg.EnableTrailingStop)
                {
                    StopAmendment t = PositionManager.EvaluateTrailing(isLong, avg, bestPrice, currentStop[i], lastPrice,
                        cfg.TrailingActivationTicks, cfg.TrailingStopTicks, cfg.TrailingStepTicks, TickSize);
                    if (t.Amend) AmendStop(isLong, leg, t.Price);
                }
            }
            if (breakEvenPending && allAtBreakEven) breakEvenPending = false;
        }

        private void AmendStop(bool isLong, Leg leg, double price)
        {
            SetStopLoss(SignalName(isLong, leg), CalculationMode.Price, price, false);
            currentStop[(int)leg] = price;
            Diag("stop " + SignalName(isLong, leg) + " -> " + price);
        }

        private void CheckDailyLimits(double lastPrice)
        {
            bool flatten;
            RiskReason breach = risk.CheckLimits(lifecycle.UnrealizedUsd(lastPrice), out flatten);
            if (breach != RiskReason.DailyLoss && breach != RiskReason.DailyProfit) return;
            lifecycle.LockDay();
            CancelWorkingEntries();
            if (flatten && lifecycle.State != TradeState.ExitPending) FlattenAll("daily loss limit reached");
        }

        // ---------------------------------------------------------------- helpers

        private void Diag(string message)
        {
            if (cfg.EnableDebugLogging) Print(message);
        }

        private static bool TryParseEntrySignal(string name, out Leg leg, out bool isLong)
        {
            leg = Leg.T1;
            isLong = true;
            if (string.IsNullOrEmpty(name)) return false;
            switch (name)
            {
                case "Long_T1": leg = Leg.T1; isLong = true; return true;
                case "Long_T2": leg = Leg.T2; isLong = true; return true;
                case "Short_T1": leg = Leg.T1; isLong = false; return true;
                case "Short_T2": leg = Leg.T2; isLong = false; return true;
            }
            return false;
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
