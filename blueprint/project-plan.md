# Project Plan

Autonomous futures trading system for NQ and GC, running across a personal
account and prop firm accounts.

## Standing assumptions

Discovery did not resolve these. They are recorded as decisions so work can
proceed, and each is cheap to reverse. Correct any line here and the rest of the
plan follows.

| # | Assumption | If wrong |
|---|---|---|
| A1 | Today's flow is TradingView alert to TradersPost to Tradovate, with a fixed contract count. Nothing writes to a database you own, nothing declines a trade, both account types get identical orders. | Items already built get checked off in the build plan. Nothing is removed. |
| A2 | Runtime is Python. Chosen for the statistical core: walk-forward, SPRT, deflated Sharpe, and purged cross-validation all have mature libraries. | TypeScript is the alternative. Reversing this before item 1 is free, after item 3 is expensive. |
| A3 | Decay is the primary pain. Reliability problems (dropped webhooks, positions out of sync) are secondary. | If reliability is actually worse, items 3 and 4 move ahead of everything else. |
| A4 | Single operator. No other users, no multi-tenancy, no auth beyond protecting the endpoints. | Adds a user model and permissions layer, currently out of scope. |
| A5 | Prop firm rule sheets are not yet known. The constraint model is built generically and configured per account. | Specific firm quirks may need dedicated handling at item 6. |

## The problem

Edge decay and alpha decay, with no mechanism to detect either.

The current setup can route an order but cannot make a decision. Pine Script sees
one chart and one bar of memory. It cannot know that a strategy has been degrading
for three weeks, that an account is close to a trailing drawdown floor, or that
fills have quietly gotten worse. Alerts are fire and forget, with no
acknowledgment and no retry.

The consequence is that decay is invisible until it shows up as a shrinking
account, which is the last and most expensive place to learn about it.

## Users

| User | How they use it |
|---|---|
| Operator | Sets risk budget, reviews weekly health, approves promotions, intervenes on halts |
| Researcher (same person) | Registers hypotheses, runs walk-forward searches, reads attribution reports |
| Personal account | Receives sized orders under self-imposed risk rules |
| Prop accounts | Receive sized orders under each firm's hard constraint set |

## What it must do

1. **Identify current market regime** from a small set of interrogable variables, not a black box.
2. **Select a validated strategy** appropriate to that regime, from a registry with live health scores.
3. **Stay flat when no edge exists.** Flat is the resting state, not an exception.
4. **Manage risk and exits automatically**, per account, against each account's own constraints.
5. **Adapt without overfitting**, through walk-forward validation and multiple-testing correction.
6. **Auto-seek edges** through a search pipeline with pre-registration and hard promotion gates.
7. **Fight decay** by detecting it statistically, before the equity curve reveals it.

## Core architectural decision

**Invert the authority.** TradingView stops being the decision-maker and becomes
one signal source. A stateful Python service on Render becomes the only thing
permitted to send an order. Every capability above requires memory of what
happened last month, which a relay does not have.

Six sequential gates between a signal and an order, each able only to reject:

1. Signal intake, rejecting stale and replayed signals
2. Regime gate, rejecting strategies not viable in the current state
3. Strategy health gate, rejecting retired and below-floor strategies
4. Portfolio risk gate, rejecting on heat caps and correlated exposure
5. Per-account sizing, rejecting on firm constraints and floor proximity
6. Execution and reconcile, halting on broker mismatch

The default at every gate is no trade, which is what makes "stay flat" the resting
behavior rather than a feature someone has to remember to enable.

## Data model

The trade record is the foundation. Every decay mechanism reads from it, so it is
built before any of them.

**`trades`**

| Field group | Contents |
|---|---|
| Identity | trade id, strategy key, strategy git SHA, account id |
| Context | regime label in force, session, minutes to next event at decision time |
| Intent | signal timestamp, intended price, intended size |
| Execution | fill timestamp, filled price, filled size, realized slippage in ticks |
| Outcome | R multiple, MAE, MFE, exit reason |

**Supporting tables**

| Table | Purpose |
|---|---|
| `strategies` | Registry: regime affinity, full size, ladder rung, health score, current git SHA |
| `signals` | Every signal including rejected ones, and which gate rejected it |
| `regime_history` | Label per interval with the inputs that produced it |
| `accounts` | Per-account state: type, balance, equity peak, drawdown floor, constraint set |
| `hypotheses` | Pre-registration: parameter space, variant count, registered timestamp, economic rationale |
| `strategy_baselines` | Out-of-sample expected distribution per strategy, from walk-forward |

Rejected signals are logged deliberately. Without them you cannot audit whether
the gates are too strict, and "why did it not trade today" becomes unanswerable.

## Tech

| Concern | Choice | Note |
|---|---|---|
| Language | Python | Assumption A2 |
| Signal generation | TradingView / Pine | Demoted to signal source only |
| Decision service | Render, always on | The only component allowed to send orders |
| Database | Managed Postgres on Render | Not ephemeral disk |
| Order relay | TradersPost | Called only after the service has decided |
| Execution and truth | Tradovate | Source of truth for positions, polled on a loop |
| Dashboard | Vercel | Read only, never in the order path |
| Research journal | Obsidian | Generated from Postgres, never the reverse |
| Research assistance | Claude | Research loop only, never the order path |
| Version control | GitHub | Strategy git SHA recorded on every trade |

## Risk approach

**One signal, many risk engines.** The strategy layer emits an intent. Each
account independently evaluates it against its own constraints and state, and
produces a size or a rejection. Prop rules never leak into strategy logic, and one
account's halt never silently affects another.

The constraint that ends accounts: many prop firms trail maximum drawdown against
the **unrealized** equity peak. A trade running to +$1,500 that closes at +$200
permanently raises the floor. Sizing must use distance-to-floor as live state, not
account balance.

Kill switches at four levels, each triggerable on demand so they can be drilled:

| Level | Fires on |
|---|---|
| Global | Heartbeat loss, stale market data, broker/bot position mismatch |
| Account | Daily loss limit, floor proximity, firm rule breach risk |
| Strategy | Consecutive losses beyond backtest worst run, sequential test breach |
| Instrument | Spread widening, volume collapse, limit-move conditions |

## Monetization

Not applicable. Personal trading system.

## UI/UX

Backend service plus a read-only operator dashboard. No public interface.

Dashboard priority is what needs attention first: ladder rung per strategy,
current regime, distance-to-floor per account, slippage trend, open positions,
recent halts. State encoded in form as well as number, so a problem reads at a
glance rather than requiring arithmetic.

## Explicit non-goals

- Machine learning regime classification. Uninterrogable, and you cannot tell when it starts being wrong.
- An LLM anywhere in the execution path. Latency and nondeterminism with no upside.
- Instruments beyond NQ and GC until the system works on two.
- Discretionary override of an automatic demotion. A retired strategy re-enters at Paper and climbs the ladder like anything new.
- Multi-user support, per A4.

## How success is judged

Not by P&L, which is too noisy over any horizon short enough to act on. By whether
the system does what it claims:

1. Every trade carries a regime label, a strategy SHA, and a realized slippage figure.
2. A strategy whose live performance breaks from its baseline is demoted without anyone deciding to demote it.
3. Distance-to-floor is never breached on any prop account.
4. The bot's position and the broker's position never silently disagree.
5. "Why did it not trade today" is answerable from the signals table in under a minute.
