# Findings

> **Generated file.** The findings ledger: review findings raised by `/audit`
> against the work in progress, each with a durable ID, severity (P0-P3), and
> status. `/implement` marks repaired findings `fixed`, a later `/audit` pass
> moves them to `closed`, and `/complete` refuses to merge while any P0 or P1
> finding is `open` or `fixed`, then archives resolved findings with the work
> and resets this file.

### F-02 [P2] fixed - Connection pool is unbounded relative to the Render plan and never disposed

**File:** app/db.py:21
**Found:** 2026-08-29 by /audit (scope: full; lens: performance)
**Why it matters:** `pool_size=5` is set but `max_overflow` is left at
SQLAlchemy's default of 10, so each instance can open 15 connections. The
`render.yaml` start command also runs `alembic upgrade head` on boot, taking
another. `basic-256mb` Postgres allows few connections, and nothing disposes the
engine at shutdown, so overlapping instances during a rolling deploy can stack
pools and exhaust the limit.
**Suggested fix:** Set `max_overflow` explicitly from config, and dispose the
engine in a FastAPI lifespan shutdown handler.
**Resolution:** Repaired. `db_max_overflow` added to config (default 5, was SQLAlchemy's implicit 10), passed to `create_async_engine`, so the per-instance ceiling drops from 15 to 10 connections. A FastAPI lifespan handler now disposes the engine on shutdown. Verified by reading the live pool bounds back (pool_size 5, max_overflow 5) and by driving the real ASGI lifespan context to completion, which emitted `engine_disposed`. Covered by `tests/test_db.py`. Suite: 15 passed.

### F-03 [P2] open - The one function with a proven defect has no test

**File:** app/main.py:20
**Found:** 2026-08-29 by /audit (scope: full; lens: tests)
**Why it matters:** `_database_reachable` shipped a real bug this session: it
caught `SQLAlchemyError`, missed `ConnectionRefusedError`, and returned 500
instead of 503. A test command is declared and the gate is on, yet this function
has no coverage and neither does the health response shape, which
`project-overview.md` declares load-bearing for item 25's alerting. The only
tested module is `app/config.py`.
**Suggested fix:** Test that a raising connection yields
`{"status": "degraded", "checks": {"database": "fail"}}` with status 503, and
that the healthy path yields the `ok` shape.
**Resolution:**

### F-04 [P2] fixed - Local Postgres is published on all interfaces with trivial credentials

**File:** docker-compose.yml:11
**Found:** 2026-08-29 by /audit (scope: full; lens: security)
**Why it matters:** `"5432:5432"` binds to `0.0.0.0`, not loopback. Combined
with the committed development credentials, any host on the same network can
reach the database. Harmless while it holds nothing, and this repo is about to
hold trade records.
**Suggested fix:** Change the mapping to `"127.0.0.1:5432:5432"`.
**Resolution:** Repaired in `docker-compose.yml`: the published port is now bound to loopback. Verified by recreating the container and reading the mapping back as `127.0.0.1:5432->5432/tcp` instead of `0.0.0.0`. App connectivity unaffected: alembic reports head, suite 8 passed. Awaiting `/audit` re-review to close.

### F-05 [P3] open - Module name shadows the standard library

**File:** app/logging.py:1
**Found:** 2026-08-29 by /audit (scope: full; lens: quality)
**Why it matters:** `app/logging.py` shadows stdlib `logging` inside the package.
Absolute imports mean it works today, and it is a persistent source of confusion
for readers and for any tooling that assumes otherwise.
**Suggested fix:** Rename to `app/log_setup.py`, or accept deliberately.
**Resolution:**

### F-06 [P3] open - Session dependency is unused and untested

**File:** app/db.py:32
**Found:** 2026-08-29 by /audit (scope: full; lens: quality, tests)
**Why it matters:** `get_session` has no callers. It is deliberate contract-first
groundwork for item 3, and it also means the first real use will be its first
exercise, with any defect surfacing inside another feature's work rather than
here.
**Suggested fix:** Leave it and cover it with the first handler that uses it, or
add a test opening and closing a session against the local database now.
**Resolution:**

### F-08 [P3] fixed - Logging tests bypass the configured processor chain

**File:** tests/test_logging.py:38
**Found:** 2026-08-29 by /audit (scope: current; lens: tests)
**Why it matters:** `structlog.testing.capture_logs` intercepts events before the
configured processors run, so the tests assert on the event dict and never
exercise `configure_logging`'s real rendering path. That is why they pass while
F-07 is live. The choice is defensible for asserting middleware behaviour and it
leaves the JSON output, the field names an operator greps for, and the timestamp
and level processors with no coverage at all.
**Suggested fix:** Keep the `capture_logs` tests for middleware behaviour, and add
one test that runs `configure_logging`, emits through the real chain, and asserts
on parsed JSON output.
**Resolution:** Repaired in `tests/test_logging.py`: added `_render_through_real_chain`, which runs an event through `build_processors()` and parses the rendered JSON. Two tests now assert on operator-visible output (traceback presence, and the event/status/level/timestamp fields). The `capture_logs` tests are kept for middleware behaviour.

**Re-review 2026-08-29: stays `fixed`, not closed.** The chain is now genuinely
exercised, but the repair introduced F-09 in the test it added. Held to the same
rule that kept F-01 open last pass: a repair does not close while it has
introduced a live defect, regardless of severity. Non-blocking at P3; clears when
F-09 is fixed.

### F-09 [P3] open - Test fixture pairs a success status with an error log level

**File:** tests/test_logging.py:65
**Found:** 2026-08-29 by /audit (scope: current; lens: tests)
**Why it matters:** `_render_through_real_chain` hard-codes `method_name` as
`"error"`, so `test_rendered_event_carries_the_fields_an_operator_greps` feeds
`status: 204` through the chain and asserts `level == "error"`. Verified that the
real code logs a 204 through `log.info`, which renders `level: "info"`; only a
failure renders `"error"`. The assertion is true of the chain and false of the
combination it claims to represent, so the suite now encodes a state that cannot
occur in production and would mislead anyone debugging log levels.
**Suggested fix:** Give the helper a `method_name` parameter, pass `"info"` for
the success case and `"error"` for the failure case, and assert the level each
path actually produces.
**Resolution:**
