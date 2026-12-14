# Implementation Status - NQAdaptiveTrendPullbackV1

**Release class: `VALIDATION_BLOCKED`** (P5 of 6 complete). The file compiles in NinjaTrader 8.1.9.3 (see below) but has never been run: no simulation run, no backtest.
No NinjaTrader 8 installation was available, so nothing here has been compiled by NinjaTrader. No backtest has been run; no performance claims are made. **Simulation account only.** The cutoff, force-flat and safeguards exist now (P3) but have never run in NinjaTrader; see `SESSION-AND-SAFETY.md` for the unverified assumptions and the checklist.

## Phase status
| Phase | State |
|---|---|
| P0 Discovery and architecture | Approved |
| P1 Configuration and signal engine | Merged (PR #4) |
| P2 Execution and risk management | Merged (PR #5) |
| P3 Session and safety controls | Merged (PR #6) |
| P4 Testing and review | Merged (PR #7); the NinjaTrader compile is BLOCKED (NinjaTrader 8 not installed) |
| P5 Client delivery (single-file bundle, TXT, remaining docs) | Implemented, awaiting approval gate |
| P6 Backtest evaluation | Blocked: needs the client's Strategy Analyzer report |

## What P2 adds
Pure logic (`Core/`, unit-tested):
- `StopCalculator`: entry plan (stop-market, or limit inside the signal bar) and initial stop = `max(ATR stop, structural stop, minimum)`; anything above `MaxStopLossTicks` is rejected, never shrunk. With `UseATRStop` off the stop is `MaxStopLossTicks`.
- `PositionManager`: breakeven and trailing decisions for one stop. A candidate is accepted only if it strictly tightens the stop, respects the trailing step, and sits at least one tick on the safe side of the market.
- `RiskManager`: max trades, max losing trades, position size, daily loss and profit limits (realized + unrealized), remaining-budget check, cooldown, daily reset that waits until the strategy is flat.
- `TradeLifecycle`: the state machine from the brief (Idle ... ErrorLocked). T1 and T2 are one logical trade; duplicate executions are ignored by id; late fills, cancel/fill races, partial fills, T2-before-T1 ordering, protective rejection and over-large exits are handled.

NinjaScript adapter (`Adapter/`): submits `Long_T1/Long_T2/Short_T1/Short_T2` entries with per-leg stop and target set in ticks from the fill, expires working entries after `EntryOrderValidBars`, applies breakeven (after T1 or after the trigger distance) and trailing, enforces daily limits, flattens on daily loss and on lifecycle errors.

## NinjaTrader's own compile (2026-12-14)
The delivered file was copied to `Documents\NinjaTrader 8\bin\Custom\Strategies` and compiled in the NinjaScript Editor by the user. The compile message itself was not seen; the result is inferred from what NinjaTrader left behind:
- `NinjaTrader.Custom.dll` was rebuilt at 19:09 local time and contains the strategy, its Core classes and `DataTimeZoneId`; NinjaTrader does not update that assembly when a compile fails.
- Loading that assembly: type `NinjaTrader.NinjaScript.Strategies.NQAdaptiveTrendPullbackV1` exists, derives from `Strategy`, and has 66 properties, all marked as NinjaScript properties, in the 13 groups 3, 3, 7, 4, 4, 11, 5, 5, 4, 5, 5, 5, 5.
- Not yet shown: that the strategy loads in a chart or Strategy Analyzer, that its properties dialog and templates work, or anything about its trading behavior.

## Offline compile check (before NinjaTrader's own compile)
NinjaTrader 8.1.9.3 became available on the development machine. `tools/Compile-AgainstNinjaTrader.ps1` compiles the delivered file with the .NET SDK C# compiler against the **real** `NinjaTrader.Core.dll`, `NinjaTrader.Gui.dll` and the installed Custom sources (which define the `Strategy` base class and the EMA, ATR, ADX and RSI indicators): **0 errors, 0 warnings**.
- This is not NinjaTrader's own compile. It does not add NinjaTrader's generated wrapper code and does not run its checks, and three Custom folders that need other packages were left out (`ShareServices`, `@StrategyGenerator`, `@DrawingToolTile`; none is used here). Nothing has been run or imported inside NinjaTrader.
- It replaces my stub classes as the evidence for API names and signatures. It does not show the strategy behaves correctly.
- API facts confirmed from the installed assemblies: `ConnectionStatus` = Disconnected, Disconnecting, ConnectionLost, Connected, Connecting; `Position.Quantity` is an `int`; `Order.Name`, `Order.FromEntrySignal` and `Execution.Order` exist; `Bars.TimeZoneInfo` does not exist (correctly removed); the `SetStopLoss(string, CalculationMode, double, bool)` overload exists.
- Defect found by this check and fixed: `OrderState` also has `AcceptedByRisk`, `TriggerPending`, `ChangePending`, `ChangeSubmitted` and `Suspended`. The cancel logic only handled four states, so a stop entry sitting in `TriggerPending` or `AcceptedByRisk` might not have been cancelled at the cutoff. It now cancels in every live state (`IsCancellable`).
- Still empirical, not answerable from the assemblies: what `FromEntrySignal` holds on stop and target orders, whether a repeat `SetStopLoss` replaces the working stop, the zone and stamping of `Time[0]`.

## What P5 adds
- `src/NQAdaptiveTrendPullbackV1.cs`: the single self-contained file (all Core and Adapter sources, merged usings, ASCII, CRLF).
- `delivery/NQAdaptiveTrendPullbackV1.txt`: byte-identical copy; `delivery/SHA256SUMS.txt`: checksums of both.
- `tools/Build-Delivery.ps1` (`-Check` fails when the files are stale); `.gitattributes` keeps the delivery bytes unchanged by Git.
- `tests/P5Tests.cs` (`DeliveryBundleTests`): the bundle contains every source as tested, the `.txt` equals the `.cs`, checksums match.
- New documents: `STRATEGY-RULES.md`, `ARCHITECTURE.md`, `INSTALLATION-GUIDE.md`, `BACKTEST-GUIDE.md`, `OPTIMIZATION-GUIDE.md`, `BACKTEST-REPORT-TEMPLATE.md`. Together with this file, `STRATEGY-PROPERTIES.md` and `TEST-PLAN.md` they make the nine required documents; `SESSION-AND-SAFETY.md` and `REVIEW-P4.md` are extra.
- The bundle compiles standalone against my NinjaTrader stub classes at the default C# language version and at C# 5 and 6 (0 errors, 0 warnings). That proves self-containment and no use of newer language features. It does not prove the real NinjaTrader compile.

## What P4 added
- Static review: `REVIEW-P4.md` (14 findings, 4 fixed, the rest open and documented) and `TEST-PLAN.md` (automated tests mapped to the brief, plus manual tests M1 to M13 that need NinjaTrader).
- Fixes: unattributable exit fills now lock and flatten instead of being ignored; tick size read from the documented `MasterInstrument.TickSize`; strategy position versus bookkeeping checked every primary bar (`Reconciler`, two consecutive mismatches); human-attention conditions logged at `LogLevel.Alert`.
- Tests: `ReconcilerTests` and `EndToEndTests` (signal, stop, risk gate, lifecycle, breakeven and accounting chained as the adapter chains them).
- API verification: `Order.Name/FromEntrySignal/OrderState`, `OrderAction`, `Execution.Order` (can be null), `Instrument.MasterInstrument.PointValue/TickSize`, `Log(string, LogLevel)` with `Alert`, `Print`. Still undocumented: what `FromEntrySignal` holds for Set-generated stops and targets, and whether a repeat `SetStopLoss` replaces the working stop.

## What P3 added
- `SessionClock` (Core): entry window with exclusive last entry, entry cutoff, flatten-due rule (also true outside the window), early-close handling that keeps the configured last-entry gap.
- `TimeZones` (Core): zone lookup ("Local" or a Windows id), data-zone to trading-zone conversion, and a realtime plausibility check for the data zone.
- Adapter: secondary 1-minute series; cancel at the cutoff; force-flat with a "not flat" error after 2 minutes; once-per-day `SessionIterator` early-close lookup; reconciliation on realtime start and reconnect; connection-loss logging; clock-mismatch lock.
- **New property `DataTimeZoneId`** (default `Local`, group 11). It is NOT in the client brief's property list (now 66 properties instead of 65). Reason: the help guide does not state the zone of `Time[0]`, and the brief forbids assuming chart timestamps are Eastern. Remove it if you prefer to hard-wire the assumption.
- `TradeLifecycle.LockError()` for non-order error locks.

## Verification evidence (what was actually run)
| Check | Result |
|---|---|
| `dotnet test` of `tests/UnitTests.csproj` with `-warnaserror` | 147 passed, 0 failed (P5 added the delivery bundle checks; P3 added window, cutoff and flatten boundaries, early close, DST weeks, another source zone, clock plausibility) |
| Coverage of Core classes | `StopCalculator`, `PositionManager`, `SignalEngine`, `MarketRegimeDetector` 100% line and branch; `TradeLifecycle` 100% line / 97% branch; `RiskManager` 100% / 89%; `StrategyConfiguration` 100% / 80% |
| Order-management scenarios (both targets, both stops, T1 then BE stop, T1 then original stop, T2 before T1, partial entry and target fills, entry expiry, duplicate orders and executions, cancel/fill race, late fill after flatten, protective rejection) | Run against **scripted events through my own state machine**. They validate my bookkeeping, not NinjaTrader's order behavior. |
| Adapter syntax/type check | Compiled against **throwaway stub classes written by me** (not NinjaTrader's assemblies). Catches typos and Core integration errors only. |
| NinjaTrader 8 compile, Strategy Analyzer, template serialization, optimizer | **NOT RUN** |

## NinjaTrader API verification
Source: official help guide pages on `static.ninjatrader.com/support/helpGuides/nt8/`. Added in P3 and confirmed: `AddDataSeries(BarsPeriodType, int)`, `SessionIterator(Bars)`, `GetNextSession(DateTime, bool)`, `ActualSessionEnd`, `Bars.TradingHours.TimeZoneInfo`, `OnConnectionStatusUpdate(ConnectionStatusEventArgs)` (members Status, PriceStatus), `State.Realtime`, `Position.MarketPosition`, `CurrentBars[]`, `ExitLong(barsInProgressIndex, quantity, signalName, fromEntrySignal)`, `StartBehavior.WaitUntilFlat` semantics. Still unresolved: zone of `Time[0]`, bar timestamp start versus end, full `ConnectionStatus` enum, `Position.Quantity` sign.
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
| `Bars.TimeZoneInfo` | **Not documented** in the Bars member list; replaced by the `DataTimeZoneId` property plus a realtime check. |

## Deviations and decisions
1. **Time zone:** resolved by the explicit `DataTimeZoneId` property (default `Local`) plus the realtime check. Whether bar times are in that zone is still unverified.
2. **Stop amendment:** breakeven and trailing call `SetStopLoss(signal, CalculationMode.Price, price, false)` from `OnBarUpdate`/`OnExecutionUpdate`. The docs allow changing a stop from `OnBarUpdate`; they do not say whether this amends the working stop or submits a second one. If it submits a second stop, positions could be double-protected. Verify in simulation before any live use.
3. **Initial stop is set in ticks from the actual fill price** (not as a price). Slippage on entry therefore cannot widen initial risk, so no separate "emergency exit on slippage" path exists. The budget check uses planned risk.
4. **Limit entries (P0 question 7, unanswered):** long limit = signal-bar high minus `LimitOffsetTicks`; short = signal-bar low plus the offset.
5. **Entry price guard:** a rounded stop-entry price that lands on or beyond the last close is moved one tick to the valid side rather than sent as an invalid order.
6. **Daily PnL** is strategy-level, computed from fills, and **excludes commissions**; it is not account PnL.
7. Warm-up uses `max(SlowEMA, ATR, ADX, RSI, SwingLookback) + 1`; raise `BarsRequiredToTrade` if ADX smoothing matters.
8. Invalid configuration only logs errors and disables all logic (no confirmed API to unload the strategy).

## Known limitations
- **Not run anywhere:** the cutoff, force-flat, early-close lookup, reconciliation and connection handling are untested in NinjaTrader; the Core decisions are unit-tested, the wiring is not.
- Best price for trailing and the breakeven trigger comes from completed-bar highs/lows (`Calculate.OnBarClose`), so both react at bar close.
- A late `Cancelled` callback for an old entry order that arrives while a new trade is working could end the new entry's bookkeeping early (orders are matched by signal name). Needs a realtime test.
- Historical-to-realtime order transition: the adapter refreshes its stored order objects in `OnOrderUpdate`, but `GetRealtimeOrder` is not used (not verified).
- Bar-based VWAP is an approximation of trade-level VWAP.
- Open P0 items kept as the brief states them: ATR cap reachability, `UseATRStop=false` meaning an 80-tick stop, inert `BreakEvenTriggerTicks` by default.

## Release blockers
1. P6 (result analysis) needs the client's real Strategy Analyzer report; none exists.
2. No simulation-account run and no chart or Strategy Analyzer load test yet (NinjaTrader's own compile passed; see above).
3. No simulation-account run to confirm order behavior or the unverified session assumptions.
4. No real-data backtest, and none will be fabricated.
