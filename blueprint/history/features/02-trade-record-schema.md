# Feature: Trade record schema

**From build-plan:** feature 2
**Status:** verified

## Goal

Create the `trades` table. Every decay mechanism in the plan reads from it:
slippage reporting (item 8), sequential testing (14), frequency drift (15),
crowding (16), and attribution (17). Nothing downstream can detect decay in data
that was never recorded, so this table's shape is load-bearing and is being
locked now.

## Decisions

Not settled by the plans. Stated so a wrong one costs a review, not a migration.

| # | Decision | Rationale |
|---|---|---|
| D1 | **No foreign keys yet.** `strategy_key` and `account_id` are plain indexed columns. | `strategies` arrives at item 11, `accounts` at item 5/6. Creating stub tables now would invent scope; FKs get added when the referents exist. Migrations stay additive. |
| D2 | **`exit_reason` is nullable and nothing populates it yet.** | Open question 1 in `project-overview.md`: exit management has no build item. The column exists because every decay metric needs it; it stays empty until exits are owned. |
| D3 | **`broker_fill_id` unique, not null.** Addition beyond the item's listed fields. | Without it the same broker fill can be recorded twice, and every metric downstream silently doubles. Reconciliation (item 4) needs it too. |
| D4 | **Enums stored as `varchar` with Python-side validation**, not native PG enums. | Native enums need a migration to add a value. `exit_reason` will gain values as exits are built. |
| D5 | **`trade_id` is a UUID generated app-side.** | A trade can be identified before the database round-trip, which matters when the write and the outbound event share a transaction later. |

## In scope

- `Trade` model with the full column set, indexes, and the uniqueness constraint
- `ExitReason` and `MarketSession` Python enums
- One Alembic migration creating the table
- Tests for the model's constraints and enum handling

## Out of scope

- The six supporting tables (`strategies`, `signals`, `accounts`, `regime_history`, `strategy_baselines`, `hypotheses`). Each belongs to its own later item.
- Any code that writes a trade. Item 3 onward.
- Exit logic. See D2 and open question 1.

## Build steps

- [x] **Step 1 - Enums and the Trade model** - `app/models.py` with declarative `Base`, `ExitReason`, `MarketSession`, and `Trade` carrying identity, context, intent, execution, and outcome columns with explicit types. No migration yet. *Done when:* the model imports, `Trade.__table__.columns` lists every column in the Data section below with the stated type, and `ruff` passes.

- [x] **Step 2 - Migration** - autogenerate against the model, review the generated DDL by hand, apply to local Postgres. *Done when:* `alembic upgrade head` succeeds, `alembic current` reports the new revision, and the table's columns and indexes read back from Postgres matching the model.

- [x] **Step 3 - Tests** - constraint and enum coverage. *Done when:* `uv run pytest` passes with tests proving a duplicate `broker_fill_id` is rejected and an invalid enum value is rejected.

## Data / contracts

`trades` - locked here, read by items 8 and 14 through 17.

| Column | Type | Note |
|---|---|---|
| `trade_id` | `uuid` PK | app-generated (D5) |
| `broker_fill_id` | `varchar(64)` unique not null | idempotency (D3) |
| `strategy_key` | `varchar(64)` not null, indexed | no FK yet (D1) |
| `strategy_git_sha` | `varchar(40)` not null | exact code that produced the trade |
| `account_id` | `varchar(64)` not null, indexed | no FK yet (D1) |
| `regime_label` | `varchar(64)` not null | in force at decision time, not at fill |
| `session` | `varchar(16)` not null | `MarketSession` |
| `minutes_to_event` | `integer` nullable | null when no event is scheduled |
| `signal_ts` | `timestamptz` not null, indexed | |
| `fill_ts` | `timestamptz` not null | |
| `symbol` | `varchar(32)` not null | |
| `intended_price` | `numeric(18,4)` not null | |
| `filled_price` | `numeric(18,4)` not null | |
| `intended_size` | `integer` not null | contracts |
| `filled_size` | `integer` not null | contracts |
| `realized_slippage_ticks` | `numeric(10,4)` not null | drives item 8 |
| `r_multiple` | `numeric(10,4)` nullable | null until the position closes |
| `mae` / `mfe` | `numeric(18,4)` nullable | MAE drives item 16 |
| `exit_reason` | `varchar(32)` nullable | `ExitReason`, unpopulated (D2) |

## Testing

Test gate is on. Steps 1 and 3 add logic and ship tests. Step 2 is a migration
and rides on the applied-schema readback rather than a unit test.

## Notes for the AI

- Explicit `HasColumnType`-equivalent on every decimal: no implicit precision.
- Money and prices are `Decimal`, never `float`.
- The model is the source of truth; the migration is generated from it and then read by hand before applying.
