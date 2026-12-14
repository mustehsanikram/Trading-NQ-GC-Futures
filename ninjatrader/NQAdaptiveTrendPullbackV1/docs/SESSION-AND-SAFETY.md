# Session and Safety Behavior (P3)

Status: implemented, compiles in NinjaTrader 8.1.9.3, **never run**. Everything marked UNVERIFIED must be checked on a simulation account before any other use.

## Times
| Rule | Behavior |
|---|---|
| Entry window | `TradingStartTime <= t < LastEntryTime`, start inclusive, end exclusive. An entry evaluated at 12:15:00 is rejected; 12:14:59 is allowed. |
| Entry cutoff | From `LastEntryTime` on (and before the start), working entry orders are cancelled and no new entry starts. |
| Force flat | From `ForceFlatTime` on (and before the start), any strategy position is closed with market exits and working entries are cancelled. Outside the window nothing may stay open, so a stray evening position is also closed. |
| Time zones | Bar times are converted from `DataTimeZoneId` to `TradingTimeZoneId` with `TimeZoneInfo`, so US daylight saving changes are automatic. The data zone is never assumed to be Eastern. |
| Early closes | Once per trading date the strategy asks NinjaTrader's `SessionIterator` for the session end. If it is before the configured flat time, flat becomes one minute before it and the last entry keeps the configured gap (default 45 minutes) before the new flat. A session ending before the start leaves no entry window. |
| Holidays | Only what the trading-hours template provides. There is no calendar inside the strategy. |

## Why a 1-minute secondary series
The chart series may be 5 minutes, so evaluating the cutoff or force-flat only on its bars could be up to 5 minutes late. A secondary 1-minute series (`AddDataSeries(Minute, 1)`) runs the time checks, so with `Calculate.OnBarClose` they act on the first 1-minute bar that closes at or after the configured time. The chart-series bar still makes entry decisions.
The checks use `>=`, so after a data gap the first bar that arrives performs any overdue cancel or flatten.

## Historical versus realtime
- **Historical / Strategy Analyzer:** bars are processed one at a time; orders are simulated from bar data. The 12:15 cancel and 13:00 flatten happen on the 1-minute bar that closes at those times, and flatten fills are simulated at that bar's price. Within one bar a stop and target can both be touched; the result depends on the fill-resolution setting, so use a tick or 1-tick series for any serious test. Per the help guide, the primary series is processed before the secondary on the same timestamp historically, while realtime order is not guaranteed to match.
- **Realtime:** real orders are working at the broker; cancels are requests, and a fill can arrive after the cancel (handled by the lifecycle: such a fill is adopted, protected or flattened). A flatten is a market order with no guaranteed fill time. If the exchange, data feed or broker is unavailable at 13:00, nothing can be guaranteed; the strategy logs an error if it is still not flat two minutes after the request and does not resend (a resend could duplicate exits).
- **Switch from historical to realtime:** NinjaTrader replaces historical orders with realtime ones. The adapter refreshes its stored entry orders in `OnOrderUpdate` and, on entering realtime, checks that the strategy position matches its own bookkeeping.

## Safeguards
- **Time-zone check (realtime):** on the first realtime bar, the bar time must be within 5 minutes of the PC clock in `DataTimeZoneId`. If not, the strategy locks, flattens its own position and logs the reason. It cannot be checked on historical data.
- **Existing positions:** `StartBehavior.WaitUntilFlat` is used. Per the help guide, a non-flat account position is not adopted or adjusted, and the strategy trades virtually until its own position is flat. The strategy only ever exits its own position (by entry signal name or the strategy `Position`), never the account or other strategies.
- **Reconciliation:** on entering realtime and after a reconnect, an untracked strategy position is closed and trading is locked; a tracked position that the platform reports as flat also locks trading.
- **Connection loss:** logged. No bars arrive during an outage, so no cutoff or flatten can run; on reconnect the position is reconciled and the first bar performs any overdue action. This is a limitation, not a protection: use broker-side protection (the managed stop stays working at the broker) and watch the platform.
- **Locks:** daily limits lock until the next trading date; error locks last until the strategy is restarted.
- **Counters** reset only when the new trading date begins and the strategy has no position or working order.

## UNVERIFIED assumptions (check first)
1. Minute-bar timestamps mean the bar END (a bar stamped 12:15:00 closes at 12:15:00). If NinjaTrader stamps the bar start, the cutoff and flatten happen one bar late and an entry at 12:10-12:15 would be allowed.
2. `Time[0]` is in the time zone configured in NinjaTrader (default: PC local). The help guide pages read do not state this; `DataTimeZoneId` exists so it can be set explicitly.
3. `SessionIterator.ActualSessionEnd` reflects early closes in the trading-hours template and uses the same zone as bar times (the guide's pages disagree on the zone).
4. `OnConnectionStatusUpdate` fires for strategies, and only `ConnectionStatus.Connected` and `ConnectionLost` are used because other enum members were not found in the guide.
5. `Position.MarketPosition` reflects only this strategy's position.

## Simulation checklist (client, before anything else)
1. Log `Time[0]` of a 1-minute bar and compare with the clock to settle assumptions 1 and 2.
2. Enable debug logging and confirm the "early session end" log on an early-close date, or confirm none appears on a normal date.
3. With a pending entry, confirm it is cancelled by 12:15 and that no entry is evaluated at 12:15.
4. With an open position, confirm the market exit at 13:00 and that stops and targets are cleaned up.
5. Disconnect and reconnect the data feed with a position open; confirm the reconciliation log.
6. Start the strategy with an existing account position and confirm it does not touch it.
7. Set a wrong `DataTimeZoneId` and confirm the strategy stops with the clock-mismatch error.
