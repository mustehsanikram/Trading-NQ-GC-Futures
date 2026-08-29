# Findings

> **Generated file.** The findings ledger: review findings raised by `/audit`
> against the work in progress, each with a durable ID, severity (P0-P3), and
> status. `/implement` marks repaired findings `fixed`, a later `/audit` pass
> moves them to `closed`, and `/complete` refuses to merge while any P0 or P1
> finding is `open` or `fixed`, then archives resolved findings with the work
> and resets this file.

### F-01 [P1] fixed - Failed requests produce no structured log line

**File:** app/logging.py:37
**Found:** 2026-08-29 by /audit (scope: full; lens: quality, security, performance, tests)
**Why it matters:** `call_next` is awaited outside any `try`, so an exception
propagates before the log call is reached. The requests most worth logging are
the ones that fail, and they are invisible. Observed this session: a server
handled two requests, one 200 and one 500, and emitted exactly one `request`
event. The 500 left only an unstructured traceback. Error responses also carry
no `x-request-id`, so a caller cannot correlate a failure with anything.
Build-plan item 25 reads these logs for alerting.
**Suggested fix:** Wrap `call_next` in `try/except`, emit the event with
`status=500` and the exception type on failure, re-raise, and set the header in
both paths.
**Resolution:** Repaired in `app/logging.py`: `call_next` is now wrapped, a
`request` event with `status=500` and `error_type` is emitted via
`log.exception` before the exception is re-raised, and the success path is
unchanged. Covered by `tests/test_logging.py`, verified meaningful by stashing
the fix and confirming the new test fails against the committed code
(0 events captured) and passes against the repair. Suite: 6 passed.

Residual, deliberately not repaired: `x-request-id` is still absent from
framework-generated 500 responses. Setting it needs a global exception handler
returning its own response, which changes error semantics for every route.
Raised here for the re-review to judge rather than folded into a P1 repair.

**Re-review 2026-08-29 (scope: current; all lenses): stays `fixed`, not closed.**
The original defect is gone and confirmed: a raising handler now emits exactly
one `request` event with `status=500`, and the test fails against the pre-repair
code. However the repair introduced a new defect in the same code path, recorded
as F-07: `log.exception` renders `"exc_info": true` with no traceback, because
the processor chain has no `format_exc_info`. A closing verdict requires that the
repair introduce no new defect, so this entry stays blocked until F-07 is
repaired. Both live on the same two lines; one change clears both.

Reviewer's judgment on the residual above: the missing `x-request-id` on
framework-generated 500 responses is a design decision about error semantics,
not a defect, and does **not** keep this finding open. If it is wanted later it
belongs in its own entry.

### F-02 [P2] open - Connection pool is unbounded relative to the Render plan and never disposed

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
**Resolution:**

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

### F-04 [P2] open - Local Postgres is published on all interfaces with trivial credentials

**File:** docker-compose.yml:11
**Found:** 2026-08-29 by /audit (scope: full; lens: security)
**Why it matters:** `"5432:5432"` binds to `0.0.0.0`, not loopback. Combined
with the committed development credentials, any host on the same network can
reach the database. Harmless while it holds nothing, and this repo is about to
hold trade records.
**Suggested fix:** Change the mapping to `"127.0.0.1:5432:5432"`.
**Resolution:**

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

### F-07 [P2] fixed - Exception logging claims a traceback it does not carry

**File:** app/logging.py:44
**Found:** 2026-08-29 by /audit (scope: current; lens: quality, tests)
**Why it matters:** The F-01 repair uses `log.exception`, but the processor chain
in `configure_logging` has no `structlog.processors.format_exc_info`. The event
dict's `exc_info=True` is serialised by `JSONRenderer` as the literal boolean, so
the emitted line reads `"exc_info": true` and carries no stack trace. Verified by
running the configured logger against a raised exception. This is worse than
silence: a log consumer sees a field asserting exception detail is present when
none is. `log.exception` was chosen precisely to capture the traceback and does
not.
**Suggested fix:** Add `structlog.processors.format_exc_info` to the processor
list ahead of `JSONRenderer`, and assert on the rendered output rather than the
captured event dict so the pipeline itself is covered.
**Resolution:** Repaired in `app/logging.py`: `structlog.processors.format_exc_info` added ahead of `JSONRenderer`, and the chain extracted into `build_processors()` so it can be exercised directly. Verified against the configured logger: the line now carries an `exception` field with the full traceback and no longer carries `exc_info`. Regression-proofed by deleting the processor and confirming `test_rendered_exception_carries_the_traceback` fails, then restoring. Suite: 8 passed.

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
