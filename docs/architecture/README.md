# Architecture

The authoritative documented architecture is
[blueprint/context/project-overview.md](../../blueprint/context/project-overview.md):
a six-gate decision service that is the only component permitted to send an order.

## Proposed Target Architecture

![Proposed Target Architecture](diagrams/proposed-target-architecture.png)

A proposed target layout: external data sources, a trading system (orchestration,
data ingestion, strategy engine, execution engine, monitoring, storage, supporting
services), a broker, deployment infrastructure and observability.

### Differences from the documented architecture

The diagram is aspirational and has not been reconciled with the plan:

- It shows a generic ingestion, strategy, execution and monitoring pipeline. It has
  none of the six gates, the regime service, the strategy registry or promotion
  ladder, the kill switch, or prop-account constraints.
- It omits TradingView (signal source), TradersPost (order relay) and Tradovate
  (position source of truth). It lists NinjaTrader and Interactive Brokers as
  example brokers.
- Infrastructure differs. The diagram shows Docker, Kubernetes, AWS/Azure/GCP,
  Prometheus and Grafana. The plan specifies Render, managed Postgres and a
  read-only Vercel dashboard. Docker is used in this repo only for local Postgres.
- "Data Storage" does not name PostgreSQL.
- The Calendar Data source matches planned item 10 (event calendar ingestion).
