# Backtest Guide - NQAdaptiveTrendPullbackV1

**No backtest has been run, no NQ data is in this repository, and no result is claimed.** This guide tells the client how to run one in NinjaTrader's Strategy Analyzer and how to report it in `BACKTEST-REPORT-TEMPLATE.md`. Menu names below follow NinjaTrader 8 as commonly documented; confirm them in your version.

## What a backtest can and cannot tell you
- It shows how the rules would have behaved on historical bars under the fill assumptions you chose. It does not predict future results and does not prove an edge.
- The strategy has about a dozen interacting filters. A few dozen trades are not enough to judge it; see the sample-size note below.

## Data
1. NQ with real exchange data for the full period (four months: three in-sample, one out-of-sample, see below). Do not use a month you have already looked at as the out-of-sample month.
2. Use a continuous contract (for example `NQ ##-##`) with a merge policy you record in the report, or run each contract month separately. State which.
3. Trading hours: the CME US Index Futures RTH or ETH template. Record which. Early-close dates only shorten the session if the template provides them.
4. NinjaTrader's time zone setting must match `DataTimeZoneId`. A mismatch shifts every session time; the realtime clock check does not run on historical data.

## Strategy Analyzer settings
| Setting | Use | Why |
|---|---|---|
| Instrument / period | NQ, the 1, 3 or 5 minute chart series the strategy will use | The strategy reads the chart series; it adds its own 1-minute series for time checks. |
| Time range | Your four months, split as below | |
| Order fill resolution | The highest available (tick or 1-tick). Standard bar-based resolution cannot tell whether a stop or a target was hit first inside a bar. | Needed for honest 40/60-tick targets against stops of 20 to 80 ticks. |
| Slippage | At least 1 tick per fill, more for stops | A stop-market exit usually fills worse than its price. |
| Commission | Your broker's real round-turn commission | The strategy's daily PnL limits ignore commissions; the backtest report includes them. |
| Entries per direction / handling | Leave at the strategy's own settings | The strategy sets them. |
| Start behavior | Leave as is | |
| Account / quantity | Strategy default (1 + 1 contracts) | |

## Splitting the four months
- Months 1 to 3: in-sample (development and optimization).
- Month 4: out-of-sample. Run it once, with the final parameter set, and do not tune on it.
- If you re-tune after looking at month 4, it is no longer out-of-sample; say so in the report.

## Sample size
The provisional minimum is 60 trades for any conclusion. With at most 4 trades a day and strict filters, four months may not reach it. If the count is lower, report it and treat the result as inconclusive, not as good or bad.

## Checks to run on every backtest
1. No trade opened at or after 12:15:00 and none before 09:35:00 (trading time zone).
2. No position open after 13:00 and none overnight.
3. No initial stop wider than 80 ticks. No day with more than 4 trades or 2 losing trades.
4. Every winning leg ends at its target distance from the fill price; breakeven stops appear only after Target 1.
5. Days with zero trades: look at a few and confirm the log reason is plausible (warm-up, volatility, no pullback).
6. Compare a handful of trades by hand against a chart.
7. Check the log for `STOPPED`, `NOT FLAT`, `cannot attribute exit` or `invalid configuration`; each means the run is not trustworthy.

## Historical limits you must record
- Fills are simulated; real stop-market slippage and partial fills differ.
- The session VWAP is bar-based, not trade-based.
- Daily PnL limits exclude commissions.
- Strategy Analyzer processes historical bars with calculated order states; behavior with real orders (cancel and fill races, reconnects) is only seen in simulation or live-sim trading.

## After the backtest
Fill in `BACKTEST-REPORT-TEMPLATE.md` with the numbers from your own run and attach NinjaTrader's performance report. P6 (analysis) needs that report; nothing in this repository can stand in for it.
