# Fix: Repair the round-2 audit findings

**Type:** Fix
**Fixes:** F-11, F-10, F-03, F-12, F-13, F-15
**Status:** verified

## The problem

Four findings from the second full audit, in the order they were confirmed to
matter. Two are reachable from the internet or hide regressions; two are
coverage.

| ID | Sev | Where | What |
|---|---|---|---|
| F-11 | P2 | `app/security.py:29` | Auth must read the body before any credential check, because TradingView cannot set headers. Nothing caps request size, so an unauthenticated caller can make the one internet-facing endpoint parse an arbitrarily large body, then store it unbounded |
| F-10 | P2 | `tests/conftest.py:47` | With Postgres down the suite reports `30 passed, 17 skipped` and exits 0. Every model, persistence and endpoint test vanishes silently, so a green pipeline can mean the data layer never ran |
| F-03 | P2 | `app/main.py:20` | `_database_reachable` is the one function this project has shipped a proven defect in, and it still has no test |
| F-12 | P3 | `app/signals.py:41` | No rate limiting on `POST /signals` |

## The fix

**Must not break:** the health response shape (`{"status", "checks"}`), which
item 25's alerting reads, and the 202-carrying-a-rejection contract, which
exists because TradingView retries on non-2xx.

F-11 first: it is the only one reachable from the internet. F-10 second, because
until it is fixed CI cannot be trusted to catch a regression in any of the rest.

## Build steps

- [x] **Step 1 - Repair F-11: bound the request body** - `max_signal_body_bytes` in config, checked against `Content-Length` before the body is read and against the actual length after, returning 413. *Done when:* a body over the limit returns 413 without being parsed or stored, a normal alert body still returns 202, and the check runs before authentication so an unauthenticated caller cannot bypass it.

- [x] **Step 2 - Repair F-10: make a missing database fail, not skip** - skip only when `ALLOW_DB_SKIP` is set; otherwise a connection failure fails the test. *Done when:* with Postgres down and the flag unset the suite exits non-zero naming the connection failure, and with the flag set it skips as before.

- [x] **Step 3 - Repair F-03: test the health check** - cover `_database_reachable` on both paths with a stubbed engine, and assert the readiness response shape. *Done when:* tests prove the degraded and healthy shapes without needing a live database, so this coverage survives exactly the condition F-10 exposed.

- [x] **Step 4 - Repair F-12: rate limit the endpoint** - a per-IP limit on `POST /signals`. *Done when:* requests beyond the limit return 429 and the limit is configurable.

## Verify

`uv run pytest` green after every step. `uv run ruff check .` clean. F-11 and
F-12 verified against the running app with real requests, since both are about
what an outside caller can do.

Each finding lands `fixed`, never `closed`; `/audit` re-reviews. Every repair
round in this project so far has introduced a new defect, so that is not a
formality.

## Notes for the AI

- The size guard must run before authentication. Ordering it after would mean the expensive path is the unauthenticated one, which is the whole finding.
- `Content-Length` is absent on chunked requests. Check it when present and check the read length regardless; note the residual rather than pretending it is airtight.
- F-03's tests must not need Postgres. Stub the engine.

- [x] **Step 5 - Repair F-13: assert the rate limit actually refuses** - endpoint tests that exceed the limit and assert 429 with no row written, and that an unauthenticated caller past the limit gets 429 rather than 401. *Done when:* the tests pass, and removing `enforce_rate_limit` from the dependency list makes them fail.

- [x] **Step 6 - Repair F-15: redact every credential-shaped key, not one spelling** - match case-insensitively across the names a webhook body plausibly carries, and replace the value with a placeholder rather than dropping the key, so the forensic record still shows that a credential field arrived. *Done when:* a body carrying `secret`, `Secret`, `passphrase`, `token`, `api_key` or `password` stores none of their values, the surrounding fields are untouched, and a test covers each name.

## Findings

Resolved with this fix. IDs are prefixed with the archive name.

### audit-round-2-repairs/F-02 [P2] closed - Connection pool is unbounded relative to the Render plan and never disposed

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

**Closed 2026-08-31 (scope: full; all lenses).** Re-verified against the live
engine: max_overflow 5, ceiling 10 per instance, and the lifespan shutdown
handler is still in place. No new defect in the repaired path.

### audit-round-2-repairs/F-03 [P2] closed - The one function with a proven defect has no test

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
**Resolution:** Repaired in `tests/test_health.py`: 8 tests covering the reachable path, three failure classes including the OSError the original defect missed, the timeout path, both readiness response shapes, and that liveness ignores the database. The engine is stubbed, so all 8 pass with Postgres stopped, which is exactly when this coverage matters. Proven to catch the original defect by restoring `except SQLAlchemyError` and confirming 4 of 8 fail, then reverting. Suite: 57 passed.

**Closed 2026-09-03 (scope: current; all lenses).** Re-verified: 8 tests pass with Postgres stopped, and 4 of them fail against the restored defect. The stub raises from `connect()` where SQLAlchemy raises on entry; a fidelity gap, not a defect, since the `try` covers both.

### audit-round-2-repairs/F-04 [P2] closed - Local Postgres is published on all interfaces with trivial credentials

**File:** docker-compose.yml:11
**Found:** 2026-08-29 by /audit (scope: full; lens: security)
**Why it matters:** `"5432:5432"` binds to `0.0.0.0`, not loopback. Combined
with the committed development credentials, any host on the same network can
reach the database. Harmless while it holds nothing, and this repo is about to
hold trade records.
**Suggested fix:** Change the mapping to `"127.0.0.1:5432:5432"`.
**Resolution:** Repaired in `docker-compose.yml`: the published port is now bound to loopback. Verified by recreating the container and reading the mapping back as `127.0.0.1:5432->5432/tcp` instead of `0.0.0.0`. App connectivity unaffected: alembic reports head, suite 8 passed. Awaiting `/audit` re-review to close.

**Closed 2026-08-31 (scope: full; all lenses).** Re-verified: the compose file
publishes `127.0.0.1:5432:5432`. Not reachable off the host.

### audit-round-2-repairs/F-10 [P2] closed - The suite reports success while a third of it does not run

**File:** tests/conftest.py:47
**Found:** 2026-08-31 by /audit (scope: full; lens: tests)
**Why it matters:** With Postgres down, `uv run pytest` reports
`30 passed, 17 skipped` and exits 0. Observed this pass: Docker stopped between
runs and the suite went from 47 passing to 30 without failing. The 17 that
vanish are every model constraint, every persistence assertion, and all ten
endpoint tests, so a green run can mean the entire data and HTTP layer was never
executed. The skip was added deliberately so the pure-logic tests stay usable
without Docker, and that is still worth having; the defect is that nothing
distinguishes "no database here, that is fine" from "the database was supposed
to be here".
**Suggested fix:** Gate the skip on an opt-in, for example skip only when
`ALLOW_DB_SKIP` is set, and have CI leave it unset so a missing database fails
the run. Reporting the skip count in the summary is not enough on its own,
because exit code 0 is what a pipeline reads.
**Resolution:** Repaired in `tests/conftest.py`: an unreachable database now calls `pytest.fail` unless `ALLOW_DB_SKIP` is set, and the message names the recovery command. Both branches verified with Postgres stopped, capturing pytest's own exit code rather than a pipeline's: flag unset gives `2 passed, 3 errors` and exit 1; `ALLOW_DB_SKIP=1` gives `2 passed, 3 skipped` and exit 0. Documented in AGENTS.md, including that CI must leave the flag unset. Suite: 49 passed.

**Closed 2026-09-03 (scope: current; all lenses).** Re-verified against pytest's own exit code rather than a pipeline's: exit 1 without the flag, exit 0 with it. No new defect in the repaired path.

### audit-round-2-repairs/F-11 [P2] closed - Unauthenticated request bodies are parsed with no size limit

**File:** app/security.py:29
**Found:** 2026-08-31 by /audit (scope: full; lens: security)
**Why it matters:** The secret can travel in the body, because TradingView
cannot set custom headers, so authentication has to call `request.json()` before
any credential has been checked. Neither Starlette nor this application caps
request size, so an unauthenticated caller can make the service read and parse a
body of arbitrary size on the one endpoint exposed to the internet. The same
value is then stored in a JSONB column with no bound. This is a direct
consequence of the header-or-body design and is not covered by the constant-time
comparison, which only protects the secret itself.
**Suggested fix:** Reject on `Content-Length` above a small ceiling (a
TradingView alert body is well under 8KB) before reading, returning 413, and
apply the same bound to what is persisted.
**Resolution:** Repaired. `max_signal_body_bytes` added to config (default 8192), enforced by `enforce_body_limit` in `app/security.py`, registered ahead of `verify_webhook_secret` in the route dependency list so it runs before any credential check. Content-Length is checked when declared and the read length is checked regardless. Verified by an oversized request carrying no secret returning 413 rather than 401, which is what proves the ordering, with no row written. Residual: chunked requests without a declared length are only caught after Starlette buffers them; every sender this endpoint serves declares a length. Suite: 49 passed.

**Closed 2026-09-03 (scope: current; all lenses).** Re-verified: the guard sits first in the dependency list ahead of authentication, and an oversized unauthenticated request returns 413 rather than 401. The recorded chunked residual stands and is not a regression.

### audit-round-2-repairs/F-12 [P3] closed - No rate limiting on the only internet-facing endpoint

**File:** app/signals.py:41
**Found:** 2026-08-31 by /audit (scope: full; lens: security)
**Why it matters:** Rate limiting was deferred by the feature spec, which is a
reasonable scope call, but deferred is not resolved and the ledger is where it
survives. Unbounded request volume against `POST /signals` costs a database
round trip per authenticated call and a body parse per unauthenticated one, and
it pairs with F-11 to make the endpoint cheap to abuse. Brute-forcing the secret
itself is not the concern at 16 or more characters.
**Suggested fix:** A per-IP limit at the edge or in middleware, chosen after
F-11, since a size cap removes the larger of the two costs.
**Resolution:** Repaired in `app/ratelimit.py`: a fixed-window limiter, `signal_rate_limit_per_minute` default 60, registered first in the dependency chain so a flood is rejected by a dict lookup before any body read or comparison. Keyed on the direct peer and deliberately not on `X-Forwarded-For`, which a caller can spoof; behind a proxy that makes the limit effectively global, which suits an endpoint with one legitimate sender. The key table is capped so address rotation cannot grow memory without bound. Verified end to end with the limit set to 3: requests 1-3 returned 202, 4-5 returned 429, and 3 rows were written. Suite: 61 passed.

Residual, recorded not implied away: the limiter is per process, so with multiple Render instances the effective ceiling is the limit times the instance count. Real protection against one noisy sender, none against a distributed one. A shared store or an edge limit is the next step if that matters.

**Closed 2026-09-03 (scope: current; all lenses).** The limiter behaves as specified and the per-process residual stands. Two properties found during re-review are recorded as F-13 and F-14 rather than held against this entry: a repair that merely lacks coverage is not the same as one that shipped a wrong assertion, which is what keeps F-08 open.

### audit-round-2-repairs/F-13 [P2] closed - No test asserts a rate-limited request is ever refused

**File:** tests/test_ratelimit.py:1
**Found:** 2026-09-03 by /audit (scope: current; lens: tests)
**Why it matters:** `FixedWindowLimiter` is well covered, but `enforce_rate_limit`
is not, and nothing in the suite asserts a 429. Confirmed by search: no test
references 429 or the dependency. The limiter's wiring, including its position
ahead of the body guard and authentication, was proven once by hand and is not
protected by anything. Dropping it from the dependency list, or reordering it
behind authentication, leaves all 61 tests green. This is the same class of gap
as F-03, which is what made that one worth fixing.
**Suggested fix:** One endpoint test that sets the limit low, exceeds it, and
asserts 429 with no row written; the autouse reset fixture already isolates it.
**Resolution:** Repaired in `tests/test_signals_api.py`: two tests. The first sets the limit to 2 and asserts `[202, 202, 429, 429]` with no row written for the refused pair. The second sets it to 1 and sends two requests carrying no secret, asserting 401 then 429, which is what pins the limiter ahead of authentication rather than merely present. Proven meaningful by removing `Depends(enforce_rate_limit)` from the dependency list and confirming both fail, then restoring. Suite: 63 passed.

**Closed 2026-09-03 (scope: current; all lenses).** Re-verified: the suite now contains assertions on 429, and the ordering test pins the limiter ahead of authentication rather than merely present. The repair introduced no new defect; the redaction gap found in the same pass is recorded as F-15 and predates this round.

### audit-round-2-repairs/F-15 [P2] closed - Payload redaction matches one exact key, so other credentials are stored

**File:** app/signals.py:33
**Found:** 2026-09-03 by /audit (scope: current; lens: security)
**Why it matters:** `_NEVER_STORED` is `{"secret"}`, matched exactly and
case-sensitively, while the body is stored verbatim by design. Measured:
`{"secret": ...}` is stripped, but `{"Secret": ...}`, `{"SECRET": ...}`,
`{"passphrase": ...}` and `{"apiKey": ...}` are all written to the `payload`
column unchanged.

The reachable path is realistic rather than theoretical. A relay that can set
headers authenticates that way, and TradersPost configurations commonly carry a
`passphrase` field in the body. That combination writes a live credential into
Postgres in plaintext on every signal, and unlike a leaked log line it persists
for as long as the row does.
**Suggested fix:** Match case-insensitively and widen the set to the credential
names a webhook body plausibly carries (`secret`, `passphrase`, `token`,
`api_key`, `apikey`, `password`), with a test per name. Redacting to a
placeholder rather than dropping the key would also keep the forensic record
honest about what arrived.
**Resolution:** Repaired in `app/signals.py`: `_NEVER_STORED` widened to secret, passphrase, password, token, api_key, apikey, auth and authorization, matched case-insensitively, and the value replaced with `[redacted]` rather than the key dropped, so the record still shows a credential field arrived. Covered by a parametrised test per name asserting the value never reaches the column. Proven meaningful by restoring the narrow case-sensitive filter and confirming 7 of 8 cases fail, then reverting. Suite: 71 passed.

**Closed 2026-09-03 (scope: current; all lenses).** Re-verified: all eight spellings redact at the top level, surrounding fields are untouched, and the narrow filter restored makes 7 of 8 cases fail. The repair does exactly what this entry asked. Nested credentials are a separate gap recorded as F-16; this entry did not cover them, so it does not stay open for them.

