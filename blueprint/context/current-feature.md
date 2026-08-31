# Feature: Signal intake endpoint

**From build-plan:** feature 3
**Status:** in progress

## Goal

Gate 1 of the six-gate decision path. Receive TradingView webhooks, authenticate
them, persist every signal before anything acts on it, and reject stale or
replayed ones. Nothing is routed to a broker here; this feature only records what
arrived and whether it survived the first gate.

The `signals` table matters as much as the endpoint. `project-plan.md` lists
"why did it not trade today, answerable in under a minute" as a success
criterion, and that question is only answerable if rejected signals are stored
alongside accepted ones.

## Decisions

| # | Decision | Rationale |
|---|---|---|
| D1 | **A well-formed, authenticated signal always returns 202**, even when a gate rejects it. Rejection is recorded in the body and the table, not in the status code. | TradingView treats non-2xx as a delivery failure and its retry behaviour is not something we control. A stale signal is not a delivery problem, and retrying it makes it staler. 401 is reserved for auth, 422 for a malformed payload. |
| D2 | **Staleness threshold is configurable, default 2000ms**, and the observed delta is logged on every request. | A fixed 2s window against a third party's clock rejects everything if there is skew. Log the real distribution first, tune second. |
| D3 | **Replay returns 202 with `duplicate: true`** and creates no second row. | Idempotent by contract. A retried webhook is not an error. |
| D4 | **Unknown strategy key is not validated yet.** | The `strategies` registry arrives at item 11. Validating against a table that does not exist would mean inventing it here. Recorded so the gate is added rather than forgotten. |
| D5 | **`signals` carries no FK to `trades`.** | Same reasoning as feature 2, D1: additive migrations, FKs when both referents are stable. |

## In scope

- `Signal` model and migration
- Shared-secret authentication on the webhook route
- `POST /signals`: validate, persist, return 202
- Staleness gate with configurable threshold
- Idempotency gate on a unique key
- Tests for auth, persistence, both gates, and the duplicate path

## Out of scope

- Gates 2 through 6. Regime, strategy health, portfolio risk, sizing, execution.
- Any outbound call to TradersPost or Tradovate.
- Strategy registry validation (D4).
- Rate limiting.

## Build steps

- [x] **Step 1 - Signal model and migration** - `signals` with id, idempotency key (unique), strategy key, symbol, side, payload snapshot, `signal_ts`, `received_ts`, `rejected_at_gate`, `rejection_reason`. *Done when:* `alembic upgrade head` applies, the table reads back from Postgres matching the model, and the migration round-trips down and back up.

- [x] **Step 2 - Webhook authentication** - `TRADINGVIEW_WEBHOOK_SECRET` in config, compared in constant time, as a FastAPI dependency. *Done when:* a request with no secret and a request with a wrong secret both return 401 and persist nothing; a correct secret passes through.

- [x] **Step 3 - Accept and persist** - Pydantic request schema, `POST /signals` writing the row and returning 202 with the signal id. *Done when:* a valid signal returns 202, the row exists in `signals` with `rejected_at_gate` null, and a malformed payload returns 422 without writing.

- [ ] **Step 4 - Staleness gate** - reject when `now - signal_ts` exceeds the configured threshold; record gate 1 and the reason; log the observed delta on every request. *Done when:* a signal timestamped 5s ago returns 202 with the rejection recorded and `rejected_at_gate = 1`, a fresh one is accepted, and both emit the delta in the log line.

- [ ] **Step 5 - Idempotency gate** - unique idempotency key; a replay returns 202 with `duplicate: true` and creates no second row. *Done when:* posting the same key twice yields one row and the second response reports the duplicate.

- [ ] **Step 6 - Tests** - auth, persistence, staleness both sides of the boundary, replay, malformed payload. *Done when:* `uv run pytest` passes with a test per gate outcome.

## Data / contracts

`signals` - read by the dashboard (item 23) and by the "why did it not trade"
path. Rejected rows are the point, not a side effect.

| Column | Type | Note |
|---|---|---|
| `signal_id` | `uuid` PK | app-generated |
| `idempotency_key` | `varchar(128)` unique not null | replay detection (D3) |
| `strategy_key` | `varchar(64)` not null, indexed | no FK yet (D4, D5) |
| `symbol` | `varchar(32)` not null | |
| `side` | `varchar(16)` not null | |
| `payload` | `jsonb` not null | exact body as received, for later forensics |
| `signal_ts` | `timestamptz` not null | as claimed by the sender |
| `received_ts` | `timestamptz` not null | server clock |
| `rejected_at_gate` | `smallint` nullable | 1-6, null if it passed every gate |
| `rejection_reason` | `varchar(200)` nullable | |

Response shape, stable from here:
`{"signal_id": "<uuid>", "accepted": bool, "duplicate": bool, "rejected_at_gate": int|null, "rejection_reason": str|null}`

## Verify

Test gate is on. Steps 2 through 6 add logic and ship tests. Step 1 rides on the
applied-schema readback.

This is also the first endpoint that accepts outside input, so it is the first
place the F-01 failure-logging repair can be proven end-to-end rather than at
unit level: a payload that breaks the handler should now produce a structured
`request` log line with `status: 500` and a traceback.

## Notes for the AI

- Persist before processing. A signal that arrives and is never recorded is the failure this table exists to prevent.
- Compare the secret with `hmac.compare_digest`, never `==`.
- Never log the webhook secret or the full payload at info level.
- `received_ts` comes from the server, never the payload. A sender that lies about its clock must not be able to defeat the staleness gate.
