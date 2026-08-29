# Trading NQ/GC Futures - Project Overview

<!-- blueprint:source-hash 87f60bcf40d4b681e49115d0c999d48ed5f85950549be28280cb09c37b610dfc -->

> **Generated file. Don't hand-edit.** Re-run `/overview` when `project-plan.md`
> or `build-plan.md` changes materially.

> An autonomous futures trading system for NQ and GC that selects validated
> strategies by market regime, sizes per account, and detects its own edge decay
> statistically rather than through drawdown.

> **Built on five unconfirmed assumptions (A1-A5 in `project-plan.md`).** They were
> recorded as decisions so work could proceed, not confirmed by the operator. A1
> (what exists today) and A2 (Python) are the two that would change the most if
> wrong. Treat them as provisional throughout.

## Problem

Edge decay and alpha decay, with no mechanism to detect either. The current
TradingView to TradersPost to Tradovate path is a signal relay: Pine Script sees
one chart and one bar of memory, alerts are fire-and-forget with no acknowledgment
or retry, and nothing records what happened.

The consequence is that decay is invisible until it appears as a shrinking
account, which is the last and most expensive place to learn about it.

## Users

Single operator (assumption A4), wearing two hats:

| Role | Needs |
|---|---|
| Operator | Set risk budget, review weekly health, approve promotions, intervene on halts |
| Researcher | Register hypotheses, run walk-forward searches, read attribution reports |

Two non-human consumers: the **personal account** (self-imposed risk rules) and
**prop accounts** (each firm's hard constraint set). They receive different sizes,
or no order at all, from the same signal.

## Architecture

**Invert the authority.** TradingView becomes a signal source; a stateful Python
service on Render becomes the only component permitted to send an order.

Six sequential gates between a signal and an order. Each can only reject; none can
resurrect a signal an earlier gate killed. The default at every gate is no trade,
which is what makes "stay flat" the resting behavior rather than an opt-in feature.

| # | Gate | Rejects on |
|---|---|---|
| 1 | Signal intake | Staleness >2s, replayed idempotency key, unknown strategy key |
| 2 | Regime gate | Regime mismatch, unresolved regime, event blackout |
| 3 | Strategy health | Rung = Retired, health below activation floor |
| 4 | Portfolio risk | Heat cap, correlated NQ/GC stack, daily loss limit |
| 5 | Per-account sizing | Size rounds to 0, floor proximity, firm rule violation |
| 6 | Execution/reconcile | Halts on broker-bot position mismatch, heartbeat loss |

The broker is the source of truth for positions, never the service's own memory.

## Features

In build-plan order. Items marked shipped are **assumed**, not verified (A1).

**Assumed working**
- Pine strategies emitting alerts on NQ and GC
- TradingView to TradersPost webhook wiring
- TradersPost to Tradovate routing at fixed contract count

**Foundation** - nothing downstream can detect decay in data never recorded.
1. **Decision service skeleton** - Python on Render with managed Postgres, health check, structured logging. No trading logic.
2. **Trade record schema** - the headline dependency. Every decay mechanism in items 14-17 reads from this table.
3. **Signal intake endpoint** - receives webhooks, persists before processing, rejects stale and replayed signals.

**Safety** - deliberately ahead of strategy sophistication.
4. **Broker reconciliation loop** - poll Tradovate, compare to expected, halt on mismatch.
5. **Per-account risk engine (personal)** - one signal produces a size or a rejection.
6. **Prop account constraints** - trailing floor as live state moving on unrealized equity peak; size against distance-to-floor.
7. **Kill switch framework** - four levels, each triggerable on demand for drills.
8. **Slippage logging** - realized fill vs backtest assumption, bucketed by session hour.

**Decision layer**
9. **Regime service** - five dimensions on a schedule, with hysteresis and minimum dwell time.
10. **Event calendar ingestion** - FOMC, CPI, NFP, PPI blackout as a hard gate.
11. **Strategy registry** - regime affinity, full size, ladder rung; flat when nothing clears the floor.
12. **Promotion ladder** - Candidate through Retired; retired strategies keep logging at zero size.

**Decay defense** - all of it depends on items 2 and 13.
13. **Walk-forward harness** - purged, embargoed CV producing the per-strategy baseline everything else compares against.
14. **Sequential testing** - SPRT or CUSUM on live R multiples, driving automatic demotion with no human in the loop.
15. **Frequency drift alerting** - signal count vs expected, independent of profitability. Earliest available warning.
16. **Crowding metric** - MAE in the first 30-60 seconds after entry, as a monthly series.
17. **Performance attribution** - separate strategy decay from regime mix from execution quality.

**Research loop**
18. **Hypothesis pre-registration** - parameter space and variant count recorded before a search runs.
19. **Deflated Sharpe gate** - discount observed Sharpe by trials actually run.
20. **Parameter plateau check** - reject winners whose neighbors collapse.
21. **Minimum OOS sample enforcement** - in code, so nothing promotes on 30 trades.
22. **Reality gap period** - mandatory live paper trading before real size.

**Observability**
23. **Dashboard** - Vercel, read-only.
24. **Obsidian export** - generated from Postgres, never the reverse.
25. **Alerting** - kill switch fires, reconciliation mismatches, demotions, floor proximity.

## Data model

`trades` is the foundation and is built at item 2, before anything that reads it.
Its shape is a lock: items 8, 14, 15, 16, and 17 all depend on these columns.

### `trades`
- `trade_id` (pk)
- `strategy_key` (fk to `strategies`)
- `strategy_git_sha` (text) - exact code that produced this trade
- `account_id` (fk to `accounts`)
- `regime_label` (text) - regime in force at decision time, not at fill
- `session` (enum) - Asia / London / NY
- `minutes_to_event` (int) - at decision time
- `signal_ts`, `fill_ts` (timestamptz)
- `intended_price`, `filled_price` (numeric)
- `intended_size`, `filled_size` (int) - contracts
- `realized_slippage_ticks` (numeric) - drives item 8
- `r_multiple` (numeric) - drives items 14 and 15
- `mae`, `mfe` (numeric) - MAE drives item 16
- `exit_reason` (enum)

### `strategies`
- `strategy_key` (pk)
- `regime_affinity` (json) - which regime labels this strategy is viable in
- `full_size` (int)
- `ladder_rung` (enum) - Candidate, Paper, LiveSmall, LiveFull, Probation, Retired
- `health_score` (numeric)
- `current_git_sha` (text)

### `signals`
Every signal, **including rejected ones**, and which gate rejected it. Without
this, "why did it not trade today" is unanswerable.
- `signal_id` (pk), `strategy_key`, `received_ts`, `idempotency_key` (unique)
- `rejected_at_gate` (int, nullable) - 1-6, null if it reached execution
- `rejection_reason` (text, nullable)

### `accounts`
- `account_id` (pk), `account_type` (enum: personal, prop)
- `balance`, `equity_peak`, `drawdown_floor` (numeric) - floor moves on unrealized peak
- `constraint_set` (json) - per-firm rules

### `regime_history`
- `interval_start` (pk), `label` (text), `inputs` (json) - the values that produced the label

### `strategy_baselines`
Written by item 13, read by items 14 and 15.
- `strategy_key` (fk), `computed_at`, `expected_mean_r`, `expected_win_rate`, `expected_trades_per_week`, `oos_trade_count`

### `hypotheses`
- `hypothesis_id` (pk), `parameter_space` (json), `variant_count` (int)
- `registered_ts`, `economic_rationale` (text) - required before promotion

## Tech stack

- **Python** - decision service and the statistical core (A2)
- **Render** - always-on service host plus managed Postgres
- **PostgreSQL** - all state; not ephemeral disk
- **TradingView / Pine** - signal generation only
- **TradersPost** - order relay, called only after the service decides
- **Tradovate** - execution and source of truth for positions
- **Vercel** - read-only dashboard, never in the order path
- **Obsidian** - research journal, generated from Postgres
- **Claude** - research loop only, never the order path
- **GitHub** - strategy versioning; SHA recorded on every trade

## Monetization

Not applicable. Personal trading system.

## UI/UX

Backend service plus a read-only operator dashboard. No public interface.

Dashboard priority is what needs attention first: ladder rung per strategy,
current regime, distance-to-floor per account, slippage trend, open positions,
recent halts. State encoded in form as well as number so a problem reads at a
glance.

**Service endpoints** (derived from features, not enumerated in the plans):
- `POST /signals` - TradingView webhook intake (item 3)
- `GET /health` - health check (item 1)
- `GET /state` - regime, ladder rungs, per-account floors, for the dashboard (item 23)

> TODO: endpoint paths are inferred. Confirm at item 1.

## Deployment

| Concern | Value |
|---|---|
| Service host | Render, always-on worker plus web service |
| Database | Render managed PostgreSQL |
| Dashboard host | Vercel |
| Health path | `/health` |
| Background work | Regime computation (item 9), reconciliation loop (item 4), event calendar sync (item 10) |

> TODO: build and start commands undecided; they follow from the Python framework
> choice, which is not yet made.

Env vars by name, derived from the named integrations:
`DATABASE_URL`, `TRADERSPOST_WEBHOOK_URL`, `TRADOVATE_API_KEY`,
`TRADOVATE_ACCOUNT_IDS`, `TRADINGVIEW_WEBHOOK_SECRET`.

> TODO: confirm at item 1. Never commit credentials; Render environment groups.

## Open questions

**1. Exit management has no build item.** `project-plan.md` capability 4 promises
"manage risk and exits automatically," but no item in `build-plan.md` covers exit
logic: stop placement, trailing, profit targets, or time-based exits. Items 5-8
cover sizing, gates, and kill switches, which are not the same thing. `trades`
has an `exit_reason` column with nothing to populate it. **This is a real scope
gap, not a wording problem.** Add an item, or state that exits stay in Pine.

**2. Item 1 is partly a setup chore.** `/overview` expects build items to be
user- or system-visible outcomes, not scaffolding. "Service skeleton with health
check and logging" is largely pre-build setup. Acceptable as the first vertical
slice, but worth knowing it will make a thin `/feature` spec.

**3. `accounts` is needed at item 5, created at item 6.** The personal risk engine
needs the accounts table, but the table's interesting columns (`equity_peak`,
`drawdown_floor`) arrive with prop constraints. Either move the schema into item
2, or accept a migration at item 6.

**4. Rejected-signal logging is implied, never assigned.** The `signals` table and
the "why did it not trade" success criterion depend on every gate writing its
rejection. That behavior is spread across items 3, 9, and 11 without an owner.

**5. Assumptions A1-A5 are unconfirmed.** Recorded as decisions to unblock work.
A1 determines whether the three "assumed working" items are real; A2 determines
the entire codebase.

**6. The repo is not yet a Blueprint project.** No app, no `AGENTS.md`, no
adapters. `/feature` cannot run there until the service is scaffolded and the
Blueprint overlaid.
