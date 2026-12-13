# Trading NQ/GC Futures

Autonomous decision service for NQ and GC futures. It sits between TradingView
signals and order execution and is the only component permitted to send an order.

**Proprietary. All rights reserved.** See [LICENSE](LICENSE). This repository is
not open source, and viewing it grants no licence to use the code.

> This software places orders for financial instruments and can lose money.
> Nothing here is financial advice. Use is entirely at your own risk.

## What it does

TradingView is demoted to a signal source. Every signal passes six sequential
gates, each of which can only reject, and the resting state is no trade:

| Gate | Rejects on | Status |
|---|---|---|
| 1 Signal intake | Stale timestamp, replayed delivery, bad secret | Built |
| 2 Regime | Strategy not viable in the current market state | Item 9 |
| 3 Strategy health | Rung is Retired, health below activation floor | Item 11 |
| 4 Portfolio risk | Heat cap, correlated exposure, daily loss limit | Item 7 |
| 5 Per-account sizing | Distance to trailing floor, firm rules | Items 5-6 |
| 6 Execution | Halts on broker/bot position mismatch | Item 4 |

Every signal is recorded, including rejected ones, with the gate that stopped it.
That is what makes "why did it not trade today" answerable.

## Proposed Target Architecture

![Proposed Target Architecture](docs/architecture/diagrams/proposed-target-architecture.png)

This diagram is a proposal, not the documented design. It differs from the
gated decision service described above (see
[docs/architecture/README.md](docs/architecture/README.md) for the differences).

## Status

Foundation complete. See [blueprint/build-plan.md](blueprint/build-plan.md) for
the full roadmap and [blueprint/context/project-overview.md](blueprint/context/project-overview.md)
for the architecture.

## Commands

See [AGENTS.md](AGENTS.md) for the full list.

```bash
uv sync                                    # install
docker compose up -d                       # local Postgres
uv run alembic upgrade head                # migrations
uv run uvicorn app.main:app --port 8000    # run
uv run pytest                              # test
```

Copy `.env.example` to `.env` and fill it in. `TRADINGVIEW_WEBHOOK_SECRET` is
required and the service will not start without it.
