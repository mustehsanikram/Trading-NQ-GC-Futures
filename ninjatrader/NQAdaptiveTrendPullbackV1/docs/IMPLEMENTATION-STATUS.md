# Implementation Status - NQAdaptiveTrendPullbackV1

**Release class: `IMPLEMENTED_NOT_COMPILED`** (P1 of 6 complete, pending approval gate).
No NinjaTrader 8 installation was available, so nothing here has been compiled by NinjaTrader. No backtest has been run; no performance claims are made.

## Phase status
| Phase | State |
|---|---|
| P0 Discovery and architecture | Approved |
| P1 Configuration and signal engine | Implemented, awaiting approval gate |
| P2 Execution and risk management | Not started (no orders are submitted by this code) |
| P3 Session and safety controls | Not started (only a simple entry-window check exists) |
| P4 Testing and review | Not started |
| P5 Client delivery (bundle, TXT, remaining docs) | Not started |
| P6 Backtest evaluation | Blocked: needs the client's Strategy Analyzer report |

## What P1 delivers
- `Core/StrategyConfiguration.cs`: all 65 parameters from the brief with defaults, plus `Validate()` returning one message per violated rule, each naming the property.
- `Core/MarketRegimeDetector.cs`: bullish / bearish / no-trade classification with the first failing reason.
- `Core/SignalEngine.cs`: long and short pullback detection, confirmation candle, RSI filter, tick-aligned entry price and structural stop level.
- `Adapter/NQAdaptiveTrendPullbackV1.Properties.cs`: the 65 NinjaScript properties (generated from `tools/Generate-Properties.ps1`, which also generates `STRATEGY-PROPERTIES.md`).
- `Adapter/NQAdaptiveTrendPullbackV1.cs`: lifecycle, indicator creation, bar-based session VWAP, and a diagnostics-only `OnBarUpdate`.
- Reused from the earlier merged scaffold: `PriceMath`, `SessionVwapCalculator`.

## Verification evidence (what was actually run)
| Check | Result |
|---|---|
| `dotnet test` of `tests/UnitTests.csproj` with `-warnaserror` | 56 passed, 0 failed |
| Coverage of P1 Core classes | `MarketRegimeDetector` 100% line/branch, `SignalEngine` 100% / 100%, `StrategyConfiguration` 100% / 80% |
| Generated property defaults equal Core defaults; every Core parameter has a property | Checked by `PropertyTableTests` |
| Adapter syntax/type check | Compiled against **throwaway stub classes written by me** (not NinjaTrader's assemblies). This only catches typos and Core integration errors. It proves nothing about the NinjaTrader API. |
| NinjaTrader 8 compile | **NOT RUN** |
| Strategy Analyzer, template serialization, optimizer | **NOT RUN** |

## NinjaTrader API verification (partial)
Source: official help guide pages on `static.ninjatrader.com/support/helpGuides/nt8/`. Fetch budget ended early, so most APIs remain unconfirmed.
| API | Status |
|---|---|
| `EnterLongStopMarket`, `EnterLongLimit` (overloads with quantity, price, signal name; advanced overload with `barsInProgressIndex`, `isLiveUntilCancelled`) | Confirmed from docs |
| `CancelOrder(Order)` | Confirmed; the doc says cancellation is a request, not a guarantee |
| `OnOrderUpdate(Order, double limitPrice, double stopPrice, int quantity, int filled, double averageFillPrice, OrderState, DateTime, ErrorCode, string comment)` | Confirmed; the doc says `OnExecutionUpdate` fires after it and is preferred for fill-driven logic |
| Docs: orders expire at bar end unless `isLiveUntilCancelled` is true | Confirmed; matters for the entry-validity design in P2 |
| `EnterShort*`, `SetStopLoss`, `SetProfitTarget`, `ExitLong/Short`, `OnExecutionUpdate`, `AddDataSeries`, `Bars.TimeZoneInfo`, `Calculate`, `EntriesPerDirection`, `EntryHandling`, `StartBehavior`, `IsExitOnSessionCloseStrategy`, `RealtimeErrorHandling`, `BarsRequiredToTrade`, `EMA/ATR/ADX/RSI` signatures, `[NinjaScriptProperty]`/`[Range]`/`[Display]`, managed-approach state rules | **Not confirmed.** Used in the adapter from memory; must be checked in the next fetch session or by the client's compile. |

## Deviations from the approved P0 plan
1. The brief defines **65** properties, not the "~85" written in P0.
2. Warm-up uses the P0 formula `max(SlowEMA, ATR, ADX, RSI, SwingLookback) + 1`. ADX smooths over roughly twice its period, so early ADX values are less reliable; `BarsRequiredToTrade` is 22 by default. Raise it if this matters.
3. P0 questions that were not answered use these defaults: files under `ninjatrader/NQAdaptiveTrendPullbackV1/`; session VWAP anchored at 09:30 America/New_York wall clock (the brief says "configured session boundary" without naming one); the earlier S01 scaffold is left untouched; limit-entry semantics are deferred to P2.
4. Invalid configuration cannot unload a strategy through any API confirmed here, so the adapter logs each error and takes no action on every bar (`configValid == false`). Whether NinjaTrader should also be told to stop is open for P2.

## Known limitations (P1)
- No orders, stops, targets, breakeven, trailing, daily risk limits, cutoff cancellation or force-flat exist yet. Those properties exist but are not consumed until P2/P3, so the strategy must not be released.
- `InSession` is a plain time-of-day comparison. Early closes, holidays and the 13:00 flatten come in P3 with a secondary 1-minute series.
- `Bars.TimeZoneInfo` and the assumption that minute-bar timestamps mark the bar end are from memory and unconfirmed.
- Bar-based VWAP is an approximation of trade-level VWAP.
- Open contradictions from P0 section 12 (ATR cap reachability, `UseATRStop=false` meaning an 80-tick stop, inert `BreakEvenTriggerTicks` by default) are implemented exactly as the brief states.

## Release blockers
1. P2 to P5 not implemented.
2. No NinjaTrader compilation.
3. No real-data backtest, and none will be fabricated.
