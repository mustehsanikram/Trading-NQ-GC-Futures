# P4 Static Review - NQAdaptiveTrendPullbackV1

Scope: `Core/*.cs`, `Adapter/*.cs`, tests, tools. Method: line-by-line reading of the adapter against the help-guide facts gathered in P1-P4, plus the executable tests. No NinjaTrader compile was possible (not installed), so API-level defects can still exist.

## Findings
| # | Severity | Finding | Status |
|---|---|---|---|
| 1 | High | Exit fills were attributed to a leg through `Order.FromEntrySignal`, which the guide does not define for Set-generated stops and targets. If empty, exits would be silently ignored and the bookkeeping would drift. | **Fixed:** an unattributable stop, target or flatten fill now locks trading and flattens the strategy's own position (fail-safe). First simulation run will show whether the assumption holds (M13). |
| 2 | Medium | `Strategy.TickSize` is not listed on the Strategy member list. | **Fixed:** tick size is read from `Instrument.MasterInstrument.TickSize` (documented) in `State.DataLoaded`. |
| 3 | Medium | Strategy position vs bookkeeping was compared only at realtime start and reconnect, so a missed execution could leave an untracked position for hours. | **Fixed:** `Reconciler` checks every primary bar and acts after two consecutive mismatches (callbacks and bars can interleave). Unit-tested. |
| 4 | Low | Conditions a human must see (not flat, clock mismatch, protective rejection, unattributed exit, untracked position, connection loss) were logged at `Error`. | **Fixed:** use `LogLevel.Alert` (documented, also shows a pop-up). |
| 5 | Medium | Breakeven/trailing amend with `SetStopLoss(signal, Price, price, false)`. The guide allows dynamic changes from `OnBarUpdate` but does not say a repeat call replaces the working stop; it could add a second one. | **Open.** Test M5 in simulation before anything else. |
| 6 | Medium | `SetStopLoss` is also called from `OnExecutionUpdate` for the T1-then-breakeven case; the guide documents `OnBarUpdate` only. | **Open, mitigated:** the amendment is retried on every primary bar until the stop is in place. |
| 7 | Medium | Time zone of `Time[0]` and start-versus-end bar stamping are undocumented in the pages read. | **Open:** `DataTimeZoneId` property, realtime plausibility check, tests M11 and M12. |
| 8 | Medium | A late `Cancelled` callback for an old entry can end a new trade's entry, because orders are matched by signal name. | **Open,** low probability; needs realtime testing. |
| 9 | Medium | An execution whose `Order` is null (the guide says some have none) cannot be attributed. | **Open, mitigated** by the two-bar drift check. |
| 10 | Low | Daily loss limit is evaluated on completed primary bars (`Calculate.OnBarClose`). An intrabar excursion is not seen until the bar closes; per-trade risk is still capped by the stop. | **Open, documented.** |
| 11 | Low | PnL excludes commissions. | **Open, documented.** |
| 12 | Low | `PriceMath.ClampStopTicks` and `IsValidPrice` are not used by the strategy (kept from the earlier scaffold, tested). | **Open;** decide at P5 whether to drop them from the bundle. |
| 13 | Low | NinjaTrader compiles every `.cs` under `bin\Custom`. | **Open:** import only the single bundled file (P5). |
| 14 | Info | CodeQL does not analyze C#. No secrets or TODO markers found by grep; no vulnerable NuGet packages. | n/a |

## Race-condition review (order lifecycle)
| Scenario | Handling | Evidence |
|---|---|---|
| Cancel and fill cross (fill after the order was cancelled) | Fill adopted, position flattened | unit test |
| Duplicate or replayed execution | Ignored by execution id | unit test |
| T2 target reported before T1 | Closes without a breakeven request | unit test |
| Partial entry fill then cancel of the rest | Position kept and protected at the filled size | unit test |
| Fill after a flatten request | Flatten requested again for the new contracts | unit test |
| Exit larger than the held quantity, direction mismatch, fill beyond the ordered quantity | Error lock, tracked position flattened | unit test |
| Protective order rejected | Error lock and flatten (and NinjaTrader's default `StopCancelClose` also stops the strategy) | unit test of the state machine; NinjaTrader side untested |
| Historical to realtime order replacement | Entry order references refreshed in `OnOrderUpdate` | **untested** |
| Connection loss and reconnect | Logged; reconciliation on reconnect; overdue cutoff or flatten acts on the first bar | **untested** |
| Two series closing on the same timestamp | Primary first historically; realtime order not guaranteed. Logic does not depend on the order | by design, **untested** |

## Checks run
| Check | Result |
|---|---|
| `dotnet test -warnaserror` | 142 passed, 0 failed |
| Adapter compiled against my stub classes | 0 errors, 0 warnings (proves only that the code is consistent with those stubs) |
| `dotnet list package --vulnerable` | none |
| grep for TODO/FIXME/secrets | none |
| NinjaTrader 8 compile | **NOT RUN** (not installed: no `Program Files\NinjaTrader 8` or `Documents\NinjaTrader 8`) |
