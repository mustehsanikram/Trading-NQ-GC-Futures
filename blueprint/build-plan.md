# Build Plan

Ordered feature list for the autonomous NQ/GC futures system.
The next unchecked item is what `/feature` picks up by default.

> **Drafted without a codebase survey.** The repo is empty and no trading code
> was found locally, so nothing below was verified against an implementation.
> Runtime is Python per assumption A2 in `project-plan.md`.

## Assumed already working

Per assumption A1. Not verified, not tracked as work. If any line is wrong, move
it into the plan below; if something is missing, add it.

- [x] Pine strategies generating alerts on NQ and GC
- [x] TradingView alert to TradersPost webhook wiring
- [x] TradersPost to Tradovate order routing at a fixed contract count

> If those Pine strategies live only in TradingView's cloud editor, they are not
> version controlled and one bad edit loses them. Exporting them into this repo
> is worth doing ahead of item 1.

## Foundation

The system cannot detect decay in data it never recorded. These three come first
regardless of how good the strategies are.

- [x] 1. Python decision service skeleton on Render with managed Postgres. Health check, structured logging, config from environment. No trading logic yet.
- [x] 2. Trade record schema. Every fill stores: strategy key, strategy git SHA, regime label in force, account, intended price, filled price, realized slippage, R multiple, timestamps. This table is the input to every decay mechanism later in this plan.
- [x] 3. Signal intake endpoint. Receives TradingView webhooks, persists before processing, rejects on staleness (>2s) and on replayed idempotency key.

## Safety

Deliberately ahead of strategy sophistication. A clever bot with no reconciliation
loses more than a dumb one with a kill switch.

- [ ] 4. Broker reconciliation loop. Poll Tradovate for actual positions, compare against expected state, halt and notify on mismatch. Broker is the source of truth.
  - [x] 4a. Observe broker positions. Tradovate client, positions table, polling loop. Read-only: records what the broker reports, with no comparison and no halt. Stands alone because it needs nothing this service has not already built.
  - [ ] 4b. Reconcile and halt. Compare observed against expected, model which positions this service is responsible for versus which it merely sees, halt and notify on mismatch. Needs expected state, so it follows order placement (items 5-6).
- [ ] 5. Per-account risk engine, personal account. One signal produces a size or a rejection, evaluated against that account's own state.
- [ ] 6. Prop account constraints. Trailing drawdown floor modeled as live state that moves on unrealized equity peak, daily loss limit, flat-by-time, max contracts. Size against distance-to-floor, never against balance.
- [ ] 7. Kill switch framework at four levels: global, account, strategy, instrument. Each triggerable on demand for drills.
- [ ] 8. Slippage logging and reporting. Realized fill versus backtest assumption, bucketed by session hour, per instrument.

## Decision layer

- [ ] 9. Regime service. Five dimensions computed on a schedule, independent of any signal: trend vs chop, volatility percentile, volatility direction, session, event proximity. Hysteresis and minimum dwell time so labels do not thrash.
- [ ] 10. Event calendar ingestion. FOMC, CPI, NFP, PPI blackout windows as a hard gate.
- [ ] 11. Strategy registry. Each strategy declares regime affinity, full size, and current ladder rung. Selection is registry driven, and flat is the default when nothing clears the activation floor.
- [ ] 12. Promotion ladder. Candidate, Paper, Live small, Live full, Probation, Retired. Retired strategies keep logging signals at zero size.

## Decay defense

Everything here depends on item 2 existing and item 13 producing a baseline.

- [ ] 13. Walk-forward harness. Purged, embargoed cross validation. Produces the out-of-sample expected distribution (mean R, win rate, trade frequency) per strategy that all later monitoring compares against.
- [ ] 14. Sequential testing on live R multiples. SPRT or CUSUM against the item 13 baseline, driving automatic demotion down the ladder. No human in the loop.
- [ ] 15. Trade frequency drift alerting. Signal count per week versus expected, independent of profitability. The earliest available warning.
- [ ] 16. Crowding metric. Maximum adverse excursion in the first 30 to 60 seconds after entry, tracked as a monthly time series per strategy.
- [ ] 17. Performance attribution. Decompose a bad period into strategy decay versus regime mix versus execution quality, using the regime stamp from item 2.

## Research loop

- [ ] 18. Hypothesis pre-registration. Parameter space and variant count recorded before a search runs. Obsidian is the natural home; the registry itself lives in Postgres.
- [ ] 19. Deflated Sharpe ratio gate. Discount observed Sharpe by trials actually run. Hard promotion gate.
- [ ] 20. Parameter plateau check. Reject any winning parameter set whose neighbors collapse.
- [ ] 21. Minimum out-of-sample sample size enforcement, in code, so nothing is promoted on 30 trades.
- [ ] 22. Reality gap period. Mandatory live paper trading for a fixed window before real size.

## Observability

- [ ] 23. Dashboard on Vercel. Strategy health and ladder rung, current regime, per-account distance-to-floor, slippage trend, open positions.
- [ ] 24. Obsidian export. Generated from Postgres, never the reverse. Weekly review note, decision log, per-strategy health summary.
- [ ] 25. Alerting. Kill switch fires, reconciliation mismatches, demotions, floor proximity.

## Deliberately not in scope

See the non-goals section of `project-plan.md`. In short: no ML regime
classifier, no LLM in the order path, no instruments beyond NQ and GC until
these work on two, no discretionary override of an automatic demotion.
