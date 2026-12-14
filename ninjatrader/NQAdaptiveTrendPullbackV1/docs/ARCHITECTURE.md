# Architecture - NQAdaptiveTrendPullbackV1

## Why two layers
NinjaTrader 8 is not available where this was developed, and a NinjaScript class cannot run outside it. So every decision is made in **Core**, plain C# with no NinjaTrader types, tested with xunit on .NET 8. A thin **Adapter** (the `Strategy` subclass) translates NinjaTrader events into Core calls and Core answers into managed-order calls. The delivered file is the Core and the Adapter concatenated into one self-contained `.cs` by `tools/Build-Delivery.ps1`, so the tested code is the shipped code.

```
 NinjaTrader events                                   managed orders
 OnBarUpdate (chart series, 1-min series)             EnterLong/ShortStopMarket|Limit
 OnOrderUpdate / OnExecutionUpdate        Adapter     SetStopLoss / SetProfitTarget
 OnConnectionStatusUpdate                 (Strategy)  ExitLong / ExitShort / CancelOrder
        |                                    ^
        v                                    |
 +--------------------------- Core (no NinjaTrader types) ---------------------------+
 | StrategyConfiguration -> validation          SessionClock + TimeZones              |
 | MarketRegimeDetector -> SignalEngine -> StopCalculator -> RiskManager              |
 | TradeLifecycle (state machine)   PositionManager (breakeven, trailing)   Reconciler|
 | PriceMath, SessionVwapCalculator (shared with the earlier scaffold)                |
 +------------------------------------------------------------------------------------+
```

## Components
| Component | Responsibility |
|---|---|
| `StrategyConfiguration` | All settings with defaults; `Validate()` returns messages that name the property. An invalid configuration disables trading and logs why. |
| `SessionClock`, `TimeZones` | Entry window, cutoff, force-flat, early-close adjustment, time-zone conversion with DST, realtime clock plausibility check. |
| `MarketRegimeDetector` | Bullish / Bearish / NoTrade with a reason. |
| `SignalEngine` | Pullback and confirmation rules; entry price; structural stop level. |
| `StopCalculator` | Entry order plan and stop distance; rejects (never shrinks) a stop beyond the cap. |
| `RiskManager` | Daily counters, locks, loss and profit limits, risk budget, cooldown, date rollover. |
| `TradeLifecycle` | State machine for one logical trade (two legs): fills, partial fills, exits, duplicates, late fills, errors. Returns what the adapter must do. |
| `PositionManager` | Breakeven and trailing stop candidates; only strictly tighter and valid versus the market. |
| `Reconciler` | Compares the platform's strategy position with the bookkeeping. |
| Adapter | Owns indicators, data series, order calls and logging; contains no decisions. |

## Trade state machine
```
Idle -> SignalDetected -> EntryPending -> PartiallyFilled -> PositionOpen -> Target1Completed
EntryPending --expired / cutoff / rejected--> Idle
PositionOpen | Target1Completed --stops, targets, flatten--> Idle   (trade closed once, win/loss counted once)
any --flatten request (13:00, daily loss)--> ExitPending --flat--> Idle or DailyLocked
any --protective rejection, unattributed exit, drift, bad execution--> ErrorLocked
```
Duplicate executions are ignored by execution id. A fill after a cancel or after a flatten request is adopted and flattened.

## Order approach
Managed approach only (no unmanaged orders). Entry names `Long_T1`, `Long_T2`, `Short_T1`, `Short_T2`. `SetStopLoss` / `SetProfitTarget` are set before each entry; breakeven and trailing amend the stop with `SetStopLoss(signal, Price, price, false)`. `EntriesPerDirection = 2`, `IsExitOnSessionCloseStrategy = false` (the strategy flattens itself), `StartBehavior = WaitUntilFlat`, `RealtimeErrorHandling` left at its default.

## Bar processing
1. Chart-series bar closes: convert the bar time to the trading zone, update VWAP, roll the trading date, reconcile, manage stops and limits, expire old entries, then look for a new signal.
2. 1-minute bar closes: cancel working entries from the cutoff, force-flat from the flatten time, early-close lookup once per day, reconcile.

## Build and delivery
`tools/Generate-Properties.ps1` writes the properties file and `STRATEGY-PROPERTIES.md` from one table. `tools/Build-Delivery.ps1` writes `src/NQAdaptiveTrendPullbackV1.cs`, the byte-identical `delivery/NQAdaptiveTrendPullbackV1.txt` and `delivery/SHA256SUMS.txt`; `-Check` fails if they are stale. `DeliveryBundleTests` verifies in the test suite that the bundle contains every source as tested and that the `.txt` equals the `.cs`.

## Verification boundary
Unit tests cover Core. They do not cover the Adapter, NinjaTrader's order semantics, fill simulation, template serialization or the optimizer. See `TEST-PLAN.md` (manual tests) and `REVIEW-P4.md` (open risks).
