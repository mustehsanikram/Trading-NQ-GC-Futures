# Implementation Status - NQAdaptiveTrendPullbackV1

**Release class: `IMPLEMENTED_NOT_COMPILED`** (P2 of 6 complete, pending approval gate).
No NinjaTrader 8 installation was available, so nothing here has been compiled by NinjaTrader. No backtest has been run; no performance claims are made. **Do not run this against any funded account**: the 12:15 cutoff cancellation and 13:00 force-flat are not implemented yet (P3).

## Phase status
| Phase | State |
|---|---|
| P0 Discovery and architecture | Approved |
| P1 Configuration and signal engine | Merged (PR #4) |
| P2 Execution and risk management | Implemented, awaiting approval gate |
| P3 Session and safety controls | Not started |
| P4 Testing and review | Not started |
| P5 Client delivery (single-file bundle, TXT, remaining docs) | Not started |
| P6 Backtest evaluation | Blocked: needs the client's Strategy Analyzer report |

## What P2 adds
Pure logic (`Core/`, unit-tested):
- `StopCalculator`: entry plan (stop-market, or limit inside the signal bar) and initial stop = `max(ATR stop, structural stop, minimum)`; anything above `MaxStopLossTicks` is rejected, never shrunk. With `UseATRStop` off the stop is `MaxStopLossTicks`.
- `PositionManager`: breakeven and trailing decisions for one stop. A candidate is accepted only if it strictly tightens the stop, respects the trailing step, and sits at least one tick on the safe side of the market.
- `RiskManager`: max trades, max losing trades, position size, daily loss and profit limits (realized + unrealized), remaining-budget check, cooldown, daily reset that waits until the strategy is flat.
- `TradeLifecycle`: the state machine from the brief (Idle ... ErrorLocked). T1 and T2 are one logical trade; duplicate executions are ignored by id; late fills, cancel/fill races, partial fills, T2-before-T1 ordering, protective rejection and over-large exits are handled.

NinjaScript adapter (`Adapter/`): submits `Long_T1/Long_T2/Short_T1/Short_T2` entries with per-leg stop and target set in ticks from the fill, expires working entries after `EntryOrderValidBars`, applies breakeven (after T1 or after the trigger distance) and trailing, enforces daily limits, flattens on daily loss and on lifecycle errors.

## Verification evidence (what was actually run)
| Check | Result |
|---|---|
| `dotnet test` of `tests/UnitTests.csproj` with `-warnaserror` | 114 passed, 0 failed |
| Coverage of Core classes | `StopCalculator`, `PositionManager`, `SignalEngine`, `MarketRegimeDetector` 100% line and branch; `TradeLifecycle` 100% line / 97% branch; `RiskManager` 100% / 89%; `StrategyConfiguration` 100% / 80% |
| Order-management scenarios (both targets, both stops, T1 then BE stop, T1 then original stop, T2 before T1, partial entry and target fills, entry expiry, duplicate orders and executions, cancel/fill race, late fill after flatten, protective rejection) | Run against **scripted events through my own state machine**. They validate my bookkeeping, not NinjaTrader's order behavior. |
| Adapter syntax/type check | Compiled against **throwaway stub classes written by me** (not NinjaTrader's assemblies). Catches typos and Core integration errors only. |
| NinjaTrader 8 compile, Strategy Analyzer, template serialization, optimizer | **NOT RUN** |

## NinjaTrader API verification
Source: official help guide pages on `static.ninjatrader.com/support/helpGuides/nt8/`.
| API | Status |
|---|---|
| `EnterLong/ShortStopMarket`, `EnterLong/ShortLimit` incl. advanced overload `(barsInProgressIndex, isLiveUntilCancelled, quantity, price, signalName)` | Confirmed |
| `SetStopLoss(fromEntrySignal, CalculationMode, value, isSimulatedStop)`, `SetProfitTarget(fromEntrySignal, CalculationMode, value)`; `CalculationMode` has `Ticks` and `Price` | Confirmed |
| `ExitLong/ExitShort(signalName, fromEntrySignal)`, `CancelOrder(Order)` | Confirmed |
| `OnOrderUpdate(...)`, `OnExecutionUpdate(Execution, string executionId, double price, int quantity, MarketPosition, string orderId, DateTime)` | Confirmed |
| `Calculate`, `EntriesPerDirection`, `EntryHandling`, `StartBehavior`, `IsExitOnSessionCloseStrategy`, `BarsRequiredToTrade`, `RealtimeErrorHandling` (default `StopCancelClose`), `AddDataSeries(BarsPeriodType, int)` in `State.Configure` | Confirmed |
| Docs: Set methods must be called **before** the entry order; call from `OnBarUpdate` to change a stop dynamically; reset them when flat | Confirmed, followed |
| Docs: orders expire at bar end unless `isLiveUntilCancelled` | Confirmed, followed |
| Docs: market exits (`ExitLong/Short`) are exempt from the managed internal-order rules | As reported by the fetch; read the page before release |
| **Not confirmed**, used from memory: `Order.Name`, `Order.FromEntrySignal`, `OrderState` member names (`Working`, `Accepted`, `PartFilled`, `Submitted`, `Cancelled`, `Rejected`), `LogLevel.Warning`, `Instrument.MasterInstrument.PointValue`, `TimeZoneInfo` of bar timestamps, the NinjaScript attribute namespaces | **Unverified.** First compile on NinjaTrader will show any that are wrong. |
| `Bars.TimeZoneInfo` | **Not documented** in the Bars member list. The P1 code that used it was removed. |

## Deviations and decisions
1. **Time zone (open, P3):** bar timestamps are assumed to be in the computer's local time zone (`TimeZoneInfo.Local`). Unverified. If wrong, every session time is shifted. P3 must confirm this from the docs or add an explicit chart-time-zone property.
2. **Stop amendment:** breakeven and trailing call `SetStopLoss(signal, CalculationMode.Price, price, false)` from `OnBarUpdate`/`OnExecutionUpdate`. The docs allow changing a stop from `OnBarUpdate`; they do not say whether this amends the working stop or submits a second one. If it submits a second stop, positions could be double-protected. Verify in simulation before any live use.
3. **Initial stop is set in ticks from the actual fill price** (not as a price). Slippage on entry therefore cannot widen initial risk, so no separate "emergency exit on slippage" path exists. The budget check uses planned risk.
4. **Limit entries (P0 question 7, unanswered):** long limit = signal-bar high minus `LimitOffsetTicks`; short = signal-bar low plus the offset.
5. **Entry price guard:** a rounded stop-entry price that lands on or beyond the last close is moved one tick to the valid side rather than sent as an invalid order.
6. **Daily PnL** is strategy-level, computed from fills, and **excludes commissions**; it is not account PnL.
7. Warm-up uses `max(SlowEMA, ATR, ADX, RSI, SwingLookback) + 1`; raise `BarsRequiredToTrade` if ADX smoothing matters.
8. Invalid configuration only logs errors and disables all logic (no confirmed API to unload the strategy).

## Known limitations
- **Not implemented (P3):** cancel at `LastEntryTime`, force-flat at `ForceFlatTime`, secondary 1-minute series, early closes and holidays, restart with an existing position, disconnect handling. Until then a position can survive past 13:00.
- Best price for trailing and the breakeven trigger comes from completed-bar highs/lows (`Calculate.OnBarClose`), so both react at bar close.
- A late `Cancelled` callback for an old entry order that arrives while a new trade is working could end the new entry's bookkeeping early (orders are matched by signal name). Needs a realtime test.
- Historical-to-realtime order transition: the adapter refreshes its stored order objects in `OnOrderUpdate`, but `GetRealtimeOrder` is not used (not verified).
- Bar-based VWAP is an approximation of trade-level VWAP.
- Open P0 items kept as the brief states them: ATR cap reachability, `UseATRStop=false` meaning an 80-tick stop, inert `BreakEvenTriggerTicks` by default.

## Release blockers
1. P3 to P5 not implemented.
2. No NinjaTrader compilation.
3. No simulation-account run to confirm order behavior.
4. No real-data backtest, and none will be fabricated.
