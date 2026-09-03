# Feature: Observe broker positions

**From build-plan:** feature 4a
**Status:** verified

## Goal

Poll Tradovate and record what it says the account actually holds. Read-only:
this sub-feature makes no comparison, owns no expectation, and never halts.

The point of splitting it out is that it stands alone. Nothing in this service
places orders yet, so there is no expected state to reconcile against, and a
comparison built today would compare the broker against a permanently empty set.
Observation is useful on its own: it is a record of what your existing
TradingView to TradersPost path is actually doing, which nothing currently
captures.

## The one property that matters

**"No positions" and "the client is broken" must never look the same.**

A client that returns an empty list on an auth failure, a timeout, or a schema
change makes the account look flat. Item 4b would then compare flat against flat
and report everything healthy while knowing nothing. That is the precise failure
reconciliation exists to prevent, and it would be invisible.

So every fetch either records a snapshot with a positive result, or records a
failure with a reason. There is no third outcome, and an absent snapshot is
never read as an empty account.

## Decisions

| # | Decision | Rationale |
|---|---|---|
| D1 | **Failure is recorded, not swallowed.** A poll that cannot authenticate, times out, or cannot parse the response writes a failed snapshot with the reason. | See above. This is the whole feature. |
| D2 | **Read-only. No comparison, no halt, no ownership model.** | Those are 4b, and they need expected state that does not exist yet. |
| D3 | **Snapshots are append-only, timestamped, never updated in place.** | A position history is what item 16's crowding metric and item 17's attribution eventually read. Overwriting a current-state row throws that away. |
| D4 | **Credentials are required config**, like the webhook secret: the process does not start without them. | An observer that silently observes nothing is worse than one that refuses to start. |
| D5 | **The Tradovate contract is treated as unverified.** Endpoint paths and response shapes are isolated behind one adapter module and marked as needing confirmation against the live API. | I have no Tradovate credentials and cannot call the real service. Guessing a shape and hiding it across the codebase would make the correction expensive. |

## In scope

- `broker_position_snapshots` and `broker_positions` models and migration
- Tradovate credentials in config, required
- A client module: authenticate, fetch positions, map to the model
- A polling loop on an interval, recording success or failure every cycle
- Tests against a fake client covering success, auth failure, timeout, malformed response, and empty-but-valid

## Out of scope

- Comparison against expected state, ownership, halting, notification. All 4b.
- Placing or cancelling orders.
- Any credential I would have to be given. I will build against the documented
  contract and a fake; confirming it against the live API is yours.

## Build steps

- [x] **Step 1 - Snapshot models and migration** - `broker_position_snapshots` (id, account, fetched_at, status, failure_reason) and `broker_positions` (snapshot fk, symbol, net_quantity, avg_price). *Done when:* `alembic upgrade head` applies, the tables read back from Postgres matching the models, and the migration round-trips down and back up without touching `trades` or `signals`.

- [x] **Step 2 - Tradovate credentials in config** - required settings, absent means the process does not start. *Done when:* omitting a credential exits at startup naming it, as `TRADINGVIEW_WEBHOOK_SECRET` already does.

- [x] **Step 3 - Client behind an adapter** - one module owning authentication, the request, and the mapping, returning either positions or a typed failure. Endpoint paths and response parsing marked `TODO (confirm)` where unverified. *Done when:* a fake transport drives success, auth failure, timeout and malformed response, and every path returns a distinguishable result rather than an empty list.

- [x] **Step 4 - Polling loop** - an interval task recording one snapshot per cycle, success or failure, never skipping a cycle silently. *Done when:* running the loop against the fake writes a snapshot per tick, a failing fetch writes a snapshot with `status = failed` and a reason, and the loop survives a failure to poll again.

- [x] **Step 5 - Tests** - the five client cases, snapshot persistence, and that a failed poll is distinguishable from a flat account. *Done when:* `uv run pytest` passes, and a test asserts that a failed fetch does not produce a snapshot that reads as "no positions".

## Verify

Test gate is on; every step adds logic and ships tests. Steps 3 to 5 run against
a fake transport, so none of this needs Tradovate credentials or network access.

**What cannot be verified here:** that the endpoint paths and response shape
match the live Tradovate API. That needs credentials and a real call. Until then
the adapter is correct against a contract I have written down, not against the
service. This is recorded rather than glossed, because a client that parses the
wrong shape and returns nothing is exactly the failure D1 exists to catch.

## Notes for the AI

- Never return an empty list to mean "could not tell". Return a typed failure.
- Keep every Tradovate-specific detail inside the adapter module. Nothing else imports its shapes.
- The polling loop catches inside the cycle, never around it. One failed poll must not end the loop.
- Do not ask for or accept credentials. Build against the fake.
