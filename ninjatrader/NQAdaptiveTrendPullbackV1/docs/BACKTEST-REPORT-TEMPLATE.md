# Backtest Report Template - NQAdaptiveTrendPullbackV1

Fill in from **your own** Strategy Analyzer run. Leave a field blank rather than guess. Nothing in this repository provides results.

## 1. Run identification
| Item | Value |
|---|---|
| Date of run | |
| Run by | |
| Strategy file SHA-256 (from `delivery/SHA256SUMS.txt`) | |
| NinjaTrader version | |
| Compiled without errors (yes/no, attach the error list if no) | |
| Chart series (minutes) | |
| Instrument / contract handling (continuous merge policy or single contracts) | |
| Trading hours template | |
| NinjaTrader time zone / `DataTimeZoneId` / `TradingTimeZoneId` | |
| Data provider | |

## 2. Periods
| Period | From | To | Used for |
|---|---|---|---|
| In-sample | | | optimization |
| Out-of-sample | | | one final run |

## 3. Assumptions
| Item | Value |
|---|---|
| Order fill resolution | |
| Slippage (ticks per fill) | |
| Commission (per round turn) | |
| Properties changed from default (name = value) | |
| Number of optimization combinations tried | |

## 4. Results (copy from NinjaTrader's performance report)
| Metric | In-sample | Out-of-sample |
|---|---|---|
| Total trades | | |
| Net profit (after commission and slippage) | | |
| Profit factor | | |
| Win rate | | |
| Average win / average loss | | |
| Max drawdown | | |
| Longest losing streak | | |
| Long trades / short trades | | |
| Days with no trade | | |

## 5. Rule checks (see `BACKTEST-GUIDE.md`)
| Check | Pass / Fail | Notes |
|---|---|---|
| No entry before 09:35:00 or at/after 12:15:00 | | |
| No position after 13:00, none overnight | | |
| No stop wider than 80 ticks | | |
| No day over 4 trades / 2 losing trades / $800 loss | | |
| Targets and breakeven behave as specified | | |
| Log free of `STOPPED`, `NOT FLAT`, `cannot attribute exit`, `invalid configuration` | | |

## 6. Observations
Free text: notable days, unexpected behavior, differences between historical and simulation-account behavior.

## 7. Limitations acknowledged
- [ ] Fills are simulated; real slippage may differ.
- [ ] Session VWAP is bar-based.
- [ ] Daily PnL limits exclude commissions.
- [ ] Sample size is below the provisional 60-trade minimum (if applicable).
- [ ] Out-of-sample month was not used for tuning.

## 8. Sign-off
| Role | Name | Date |
|---|---|---|
| Run by | | |
| Reviewed by | | |
