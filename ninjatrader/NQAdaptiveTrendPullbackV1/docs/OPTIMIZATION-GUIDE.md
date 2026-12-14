# Optimization Guide - NQAdaptiveTrendPullbackV1

**Nothing here has been run.** The strategy compiles in NinjaTrader but has never been run in the optimizer, so the optimizer behavior below is untested. Optimization finds parameters that fit the past; it does not show that they will work later. The aim is to reject fragile settings, not to find the single best number.

## Rules
1. Optimize only on the in-sample months. The out-of-sample month stays untouched until the final run (see `BACKTEST-GUIDE.md`).
2. Optimize only the properties marked **Optimize = Y** in `STRATEGY-PROPERTIES.md`. Everything else stays at its default. Fewer free parameters means less overfitting.
3. Prefer a stable plateau (neighbouring values give similar results) over a sharp peak.
4. Include realistic commission and slippage in every optimization run.
5. Record every run you looked at, not only the best one. Report how many combinations were tried.

## Parameters marked for optimization
| Property | Default | Range allowed | Note |
|---|---|---|---|
| `FastEMA` | 9 | 2 to 100 | Must stay below `SlowEMA`. |
| `SlowEMA` | 21 | 3 to 200 | |
| `MinimumADX` | 25 | 5 to 60 | |
| `PullbackWindowBars` | 3 | 1 to 20 | Must not exceed `SwingLookbackBars`. |
| `MinPullbackDepthATR` | 0.75 | 0.1 to 3 | |
| `EntryOffsetATR` | 0.1 | 0 to 1 | |
| `ATRStopMultiplier` | 1.5 | 0.1 to 5.0 | Interacts with `MaximumATRTicks`: a larger multiplier rejects more trades. |
| `MaxStopLossTicks` | 80 | 1 to 80 | Can only be lowered; 80 is a hard cap. |
| `MaxTradesPerDay` | 4 | 1 to 50 | Specification limit is 4. |

Suggested starting point (a proposal for you to adjust, not a validated grid): vary each parameter in 3 to 5 steps around its default, for example `FastEMA` 7 to 13, `SlowEMA` 18 to 30, `MinimumADX` 20 to 30. Keep the total number of combinations small relative to the number of trades available.

## Invalid combinations
The strategy checks its configuration at startup. A combination that breaks a rule (fast EMA not below slow EMA, pullback window above swing lookback, target 2 not above target 1, a time beyond the allowed limit) makes the strategy log "invalid configuration" and **never trade**. Such runs show zero trades. Exclude them from the ranking; they are not "safe" results.

## Walk-forward
Where possible, optimize on months 1 and 2, test on month 3, then optimize on months 2 and 3 and test on month 4 with the earlier choices fixed. A setting that only works in one window is fragile.

## Robustness checks before accepting a parameter set
| Check | Pass idea |
|---|---|
| Neighbouring values | Results degrade gradually, not collapse. |
| Worse costs | Still acceptable with double the slippage. |
| Trade count | Enough trades to say anything (provisional 60). |
| Concentration | Not dependent on a few outliers or a single day. |
| Both directions | Long and short results examined separately. |
| Max drawdown versus the $800 daily loss limit | Drawdown behaviour is understood. |

## What not to do
Do not optimize the session times, the 80-tick cap, the daily limits or the day filters to improve a report, and do not widen anything beyond the specification. Do not choose the best out-of-sample result and call it validated.
