# Strategy Rules - NQAdaptiveTrendPullbackV1

Plain-language statement of what the strategy does, as implemented. No performance is claimed: nothing here has been backtested or run in NinjaTrader. Property names are in `STRATEGY-PROPERTIES.md`.

## Instrument and bars
- NQ futures. Tick 0.25, $5 per tick, $20 per point.
- Decisions are made once per **completed** bar of the chart series (`Calculate.OnBarClose`), 1, 3 or 5 minutes (5 is the intended default). No decision uses an unfinished bar.
- A secondary 1-minute series runs only the time checks (entry cutoff, force-flat).

## Trading window (trading time zone, default Eastern, DST automatic)
- Entries: `TradingStartTime` (09:35:00) up to but **not including** `LastEntryTime` (12:15:00). 12:14:59 is allowed, 12:15:00 is not.
- Working entry orders are cancelled from the last-entry time on.
- Every strategy position is closed from `ForceFlatTime` (13:00:00) on. Nothing is held overnight.
- On an early-close day (only if the trading-hours template reports it): flat = one minute before the session end, last entry keeps the configured gap before it.

## Step 1 - market regime (long case; short is the mirror image)
The bar is classified Bullish, Bearish or NoTrade. All of these must hold for Bullish:
1. Indicators are warmed up (the longest lookback plus one bar) and every value is a finite number.
2. Inside the entry window, the risk manager is not locked, and the direction and weekday are enabled.
3. Volatility filter (if enabled): ATR between `MinimumATRTicks` and `MaximumATRTicks`.
4. Fast EMA above slow EMA, and both rising versus the previous bar.
5. ADX at least `MinimumADX` (if the ADX filter is enabled).
6. Close above the session VWAP (if the VWAP filter is enabled). VWAP is bar-based (typical price x volume, anchored at 09:30 Eastern); it approximates trade-level VWAP and has not been compared with it.

## Step 2 - pullback and confirmation (long)
Looking at the completed bars **before** the signal bar:
1. The swing high is the highest high in the last `SwingLookbackBars`.
2. The pullback low is the lowest low in the last `PullbackWindowBars`. The swing high must be older than the pullback low (a real retracement), and the retracement must be at least `MinPullbackDepthATR` x ATR.
3. Some bar in the pullback window came within `FastEMAZoneATR` x ATR of the fast EMA.
4. The pullback low did not go deeper than `MaxSlowEMAPenetrationATR` x ATR through the slow EMA.
5. Signal bar: closes above its open, above the fast EMA and above the previous bar's high; its range is at most `MaxSignalBarATR` x ATR; and, if the RSI filter is on, RSI is above 50 and below `RSIOverbought`.

## Step 3 - entry order
- Default: a buy **stop-market** at the signal-bar high plus `EntryOffsetATR` x ATR (rounded to the tick). If the price is not beyond the last close it is moved one tick so the order type stays valid.
- Optional (`EnableLimitEntries`): a buy limit at the signal-bar high minus `LimitOffsetTicks`.
- The order lives `EntryOrderValidBars` bars, then is cancelled. Two orders are placed (Target 1 leg and Target 2 leg), 1 contract each by default.
- Shorts use the signal-bar low, subtract instead of add, and sell.

## Step 4 - stop and risk gate
- Stop distance in ticks: with `UseATRStop` the largest of (ATR x `ATRStopMultiplier`), (distance to the pullback extreme plus `SwingStopBufferTicks`) and `MinStopLossTicks`; otherwise `MaxStopLossTicks`.
- **Hard cap:** a stop wider than `MaxStopLossTicks` (never more than 80 ticks) is rejected. The trade is skipped; the stop is never shrunk to fit.
- Before the order is sent the risk manager checks: not locked, trades today, losing trades today, position size, cooldown after the last trade, daily loss and profit limits, and that the planned stop risk (ticks x $5 x contracts) fits the remaining daily loss budget.

## Step 5 - after the fill
- Each leg gets its stop-loss and its profit target (40 and 60 ticks by default) measured from the actual fill price.
- When Target 1 is confirmed filled and breakeven is enabled, the remaining stop moves to the average entry plus `BreakEvenOffsetTicks`, only if that is tighter than the current stop and valid versus the market. Stops are never loosened.
- Optional trailing stop: after `TrailingActivationTicks` of favorable movement the stop trails the best price by `TrailingStopTicks`, in steps of at least `TrailingStepTicks`, never backwards and never through the market.

## Daily limits and locks
- At most `MaxTradesPerDay` trades (Target 1 + Target 2 count as one), `MaxLossesPerDay` losing trades, and a strategy-level loss of `DailyLossLimitUSD` (realized plus unrealized, commissions excluded). At the loss limit the strategy flattens (if `FlattenOnDailyLoss`) and stops for the day.
- An optional profit limit stops trading for the day.
- Counters reset at the start of the next trading date, and only when the strategy is flat.
- Any bookkeeping or order error locks trading until the strategy is restarted and flattens the strategy's own position.

## What the strategy never does
No martingale, no averaging down, no adding to a losing position, no widening of a stop, no overnight position, no orders outside the managed-order approach, no trading of any position it did not open.

## Known contradictions kept exactly as specified
- With the default stop multiplier, an ATR above about 53 ticks always produces a stop wider than 80 ticks and is rejected, so `MaximumATRTicks = 120` has no effect unless the multiplier is lowered.
- `BreakEvenTriggerTicks` only applies when `BreakEvenAfterTarget1` is off, so by default it does nothing.
- `UseATRStop = false` sets the stop to `MaxStopLossTicks` (80 ticks), which is wider, not tighter.
