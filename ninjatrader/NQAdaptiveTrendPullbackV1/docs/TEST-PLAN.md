# Test Plan - NQAdaptiveTrendPullbackV1

"Automated" tests run with `dotnet test` on the NinjaTrader-free Core (142 tests). They check the strategy's decisions and bookkeeping, **not NinjaTrader's behavior**. "Manual" tests need NinjaTrader 8 and have **not been run**.

## Automated (mapped to the brief's test suites)
| Brief scenario | Expected outcome | Test (class.method) |
|---|---|---|
| **SignalEngine** | | |
| Valid bullish / bearish pullback | Valid signal; entry 103.5 / 96.5, structural stop 99.0 / 101.0 | `SignalEngineTests.ValidBullishPullback`, `ValidBearishPullback` |
| Sideways market | No-trade, conflicting trend | `RegimeTests.SidewaysIsConflicting` |
| Low / high volatility | No-trade below 16 / above 120 ATR ticks | `RegimeTests.VolatilityBounds` |
| Insufficient history | No signal | `SignalEngineTests.InsufficientHistoryAndBadInput`, `ConfigurationTests.WarmupCoversTheLongestLookback` |
| Signal candle validation | Rejected on open/EMA/previous-bar/size/RSI failures | `LongConfirmationCandle`, `ShortConfirmationCandle`, `SignalBarSizeIsLimited`, `RsiFilter` |
| **RiskManagement** | | |
| 80-tick stop enforcement | Above 80 rejected, exactly 80 allowed | `StopCalculatorTests.StopWiderThanTheHardCapIsRejectedNotShrunk`, `ExactlyEightyTicksIsAllowed` |
| Excessive structural stop | Rejected, never reaches the lifecycle | `StopCalculatorTests`, `EndToEndTests.StopWiderThanTheCapNeverReachesTheLifecycle` |
| Daily loss breach | Lock and flatten request | `RiskManagerTests.DailyLossBreachLocksAndRequestsFlatten` |
| Max losing trades | Lock after the limit; wins and scratches do not count | `MaxLossesLocksTheDayButWinsAndScratchesDoNot` |
| Max position size | Entry refused | `PositionSizeIsCapped` |
| Daily counter reset | Only on a new date and only when flat | `DailyResetClearsCountersOnlyWhenFlat`, `DailyResetUnlocks` |
| Insufficient remaining budget | Entry refused | `InsufficientBudgetRejectsEntry`, `EndToEndTests.RepeatedLossesEatTheBudgetUntilTheNextEntryIsRefused` |
| **OrderManagement** (scripted events through the state machine) | | |
| Both targets reached | +500 USD, trade closed once | `TradeLifecycleTests.BothTargetsReached` |
| Both contracts stopped | -240 USD, a loss | `BothContractsStopped` |
| T1 reached, T2 at breakeven | Breakeven requested once; +210 USD | `T1ReachedThenT2StoppedAtBreakeven`, `BreakEvenIsRequestedOnlyOnce`, `EndToEndTests.WinnerWithBreakevenFlowsThroughEveryComponent` |
| T1 reached, T2 stopped | +80 USD with breakeven off | `T1ReachedThenT2StoppedAtOriginalStopWhenBreakevenOff` |
| T2 reported before T1 | No breakeven, closes at +500 | `T2ReportedBeforeT1` |
| Partial entry / target fills | Weighted average price; leg stays open | `PartialEntryFillsAverageThePrice`, `PartialTargetFillKeepsTheLegOpen`, `UnfilledLegCancelledLeavesAProtectedPartialPosition` |
| Entry expiration | Idle, no trade counted | `EntryExpiryReturnsToIdleWithoutCountingATrade` |
| Protective order rejection | Error lock, position still tracked and closed | `ProtectiveRejectionErrorLocksAndKeepsTrackingThePosition` |
| Duplicate order / execution | Second begin refused, replayed execution ignored | `DuplicateBeginAndDuplicateExecutionsAreIgnored` |
| Cancel and execution race | Late fill adopted and flattened | `CancelAndFillRaceFillArrivesAfterCancel` |
| **SessionManagement** | | |
| Entry before start rejected | 09:34:59 rejected, 09:35:00 allowed | `SessionClockTests.EntryWindowBoundaries` |
| Entry before / at 12:15 | 12:14:59 allowed, 12:15:00 rejected | `EntryWindowBoundaries` |
| Pending entries cancelled at 12:15 (decision) | Cutoff true from 12:15 | `PendingEntriesAreCancelledFromTheCutoffOn` |
| Positions liquidated at force-flat (decision) | Flatten due from 13:00 and outside the window | `FlattenIsDueAtTheForceFlatTimeAndOutsideTheWindow` |
| Late entry fill after cutoff / after flatten request | Protected, or flattened | `LateFillAfterCutoffStaysProtectedAndManaged`, `LateFillAfterFlattenRequestIsFlattenedToo` |
| DST transition | Same 09:35 ET wall clock in all four DST weeks; non-Eastern chart zone converted | `TimeZoneTests.DstWeeksConvertToTheSameEasternWallClock`, `ChartInAnotherZoneIsConvertedNotAssumedEastern` |
| Early exchange closure | Flat and last entry move earlier; gap preserved | `EarlyCloseMovesFlatAndLastEntryKeepingTheConfiguredGap`, `SessionThatEndsBeforeTheWindowLeavesNoEntries` |
| Weekday long/short filters | Disabled day blocks that direction only; weekends never | `ConfigurationTests.DayFilterMapsWeekdaysAndRejectsWeekends`, `RegimeTests.DirectionAndDayFiltersBlockTheRegime` |
| **Configuration** | | |
| Invalid EMA periods, stop range, session times, sizing | Message names the property | `ConfigurationTests.InvalidSettingNamesTheProperty` and related |
| Property table matches Core | 66 properties, defaults equal Core defaults | `PropertyTableTests` |

## Manual (NOT RUN, need NinjaTrader 8)
| ID | Test | Expected outcome |
|---|---|---|
| M1 | Import the strategy file and compile in NinjaTrader | **Passed 2026-12-14** (NinjaTrader 8.1.9.3): `NinjaTrader.Custom.dll` rebuilt with the strategy, 66 properties in 13 groups. Inferred from the build artifacts; the editor message was not seen. |
| M2 | Save and reload a strategy template | All 66 properties restore to the saved values. |
| M3 | Strategy Analyzer optimization on the approved grid | Properties appear as optimizable; invalid combinations (for example fast >= slow) are rejected by the startup validation. |
| M4 | Historical backtest on NQ with tick or 1-tick fill resolution | No overnight positions, no position after 13:00, no entry at or after 12:15. |
| M5 | Simulation account: enter, hit T1, confirm the T2 stop moves to breakeven exactly once | One working stop on T2, not two. |
| M6 | Simulation account: pending entry at 12:14, check it is cancelled by 12:15 | Order cancelled; no new entry. |
| M7 | Simulation account: open position at 13:00 | Market exit at 13:00; stops and targets cleaned up; flat. |
| M8 | Reject a protective order (for example by an invalid price in a test) | Strategy locks and flattens its own position. |
| M9 | Disconnect and reconnect with a position open | Reconciliation log; overdue cutoff or flatten acts on the first bar. |
| M10 | Start with an existing account position | Strategy does not touch it. |
| M11 | Wrong `DataTimeZoneId` | Strategy stops with the clock-mismatch alert. |
| M12 | Log `Time[0]` of a 1-minute bar against the clock | Settles bar-timestamp and time-zone assumptions. |
| M13 | Check what `Order.FromEntrySignal` holds for stop and target fills | Equals the entry signal name; otherwise the strategy locks on the first exit (fail-safe), which tells you immediately. |
