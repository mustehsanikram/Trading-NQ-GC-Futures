# Findings

> **Generated file.** The findings ledger: review findings raised by `/audit`
> against the work in progress, each with a durable ID, severity (P0-P3), and
> status. `/implement` marks repaired findings `fixed`, a later `/audit` pass
> moves them to `closed`, and `/complete` refuses to merge while any P0 or P1
> finding is `open` or `fixed`, then archives resolved findings with the work
> and resets this file.

### F-05 [P3] open - Module name shadows the standard library

**File:** app/logging.py:1
**Found:** 2026-08-29 by /audit (scope: full; lens: quality)
**Why it matters:** `app/logging.py` shadows stdlib `logging` inside the package.
Absolute imports mean it works today, and it is a persistent source of confusion
for readers and for any tooling that assumes otherwise.
**Suggested fix:** Rename to `app/log_setup.py`, or accept deliberately.
**Resolution:**

### F-06 [P3] open - Session dependency is never exercised by the suite

**File:** app/db.py:32
**Found:** 2026-08-29 by /audit (scope: full; lens: quality, tests)
**Why it matters:** Corrected 2026-08-31: `get_session` now has a caller
(`app/signals.py:50`), so the "unused" half of this finding is stale. The
coverage half stands and is now sharper: every test overrides the dependency
(`tests/conftest.py:85`), so the real `get_session` generator, including its
cleanup path, is never executed by the suite.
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

### F-14 [P3] open - A fixed window allows twice the limit across its boundary

**File:** app/ratelimit.py:44
**Found:** 2026-09-03 by /audit (scope: current; lens: performance, security)
**Why it matters:** All keys share one `_window_start`, so the counter clears for
everyone at once. Measured: with a limit of 3, three requests are allowed at
t=59.9 and three more at t=60.0, six inside 0.1 seconds. This is inherent to a
fixed window rather than a coding error, and the name says so, but the effective
short-term ceiling is twice the configured number and nothing records that.

A second property from the same design: the key table clears each window, so a
caller flooding at the start of a window can fill the 10,000-key cap before a
legitimate sender's first request arrives, and that sender is then refused until
the next window. Measured: a new key is refused once the table is full. It takes
10,000 distinct sources to reach, at which point a per-process limit is not the
defence anyway.
**Suggested fix:** Either accept both and say so where the limit is configured,
or move to a sliding window keyed per caller with per-key expiry.
**Resolution:**
### F-16 [P3] open - Redaction only walks the top level of the payload

**File:** app/signals.py:44
**Found:** 2026-09-03 by /audit (scope: current; lens: security)
**Why it matters:** `_storable` is a single dict comprehension over top-level
keys, so a credential nested inside an object or a list is stored verbatim.
Measured: `{"secret": ...}` redacts, while `{"config": {"secret": ...}}`,
`{"items": [{"passphrase": ...}]}` and `{"a": {"b": {"token": ...}}}` are all
written to the `payload` column unchanged.

Lower severity than F-15 because the realistic path is flat: webhook
authentication puts its credential at the top level, which is why the top-level
case was the reachable one. `extra="allow"` does accept arbitrary nesting
though, so a relay that wraps its payload would defeat the filter entirely.
**Suggested fix:** Recurse through dicts and lists, applying the same key match
at every level, with a depth cap so a deliberately deep body cannot be used to
exhaust the stack. Cover it with a nested case and a list case.
**Resolution:**

### F-18 [P2] fixed - Nothing in production runs the poller or constructs the client

**File:** app/poller.py:88
**Found:** 2026-09-03 by /audit (scope: full; lens: quality)
**Why it matters:** `run_poller` and `TradovateClient` have no caller outside
their own modules and their tests, and nothing anywhere constructs an
`httpx.AsyncClient` for the adapter to use. Item 4a is merged and its code is
unreachable in a running service: the observer observes nothing.

This is known and was deliberate, because where the loop runs is a decision with
a price: in the web process every Render instance polls and writes duplicate
snapshots, while a separate worker costs another service. Recorded here so the
decision survives in the ledger rather than only in a conversation, and so the
gap is visible to anyone reading the code and reasonably assuming a merged
feature does something.
**Suggested fix:** Pick where it runs, then wire it. Whichever is chosen, the
`httpx.AsyncClient` needs an owner with a lifecycle: nothing currently closes
one, and the app's lifespan handler is the natural place, alongside the engine
disposal already there.
**Resolution:** Repaired. `broker_poller_enabled` added, default false, and the lifespan now starts the loop, owns the `httpx.AsyncClient`, and on shutdown stops the loop, awaits the task and closes the client. Defaulting to off keeps the per-process duplicate-snapshot problem from arriving as a side effect of scaling the web service: switching it on is a deliberate act on one process, and where that process lives stays a deployment choice rather than something baked into the code. Verified by removing the `aclose` call and confirming a test fails. Suite: 116 passed.
### F-19 [P3] fixed - Nothing asserts contract_id reaches the column

**File:** tests/test_poller.py:21
**Found:** 2026-09-03 by /audit (scope: current; lens: tests)
**Why it matters:** The F-17 repair added `broker_positions.contract_id` and
wired it through `build_snapshot`, but every persistence test uses a fixture
whose `contract_id` is `None`, so the write path for the new column is never
exercised. Confirmed by search: outside `tests/test_broker.py`, which covers
parsing only, nothing references it.

Dropping `contract_id=position.contract_id` from `build_snapshot` would leave the
whole suite green, and the column would silently stay null for exactly the
broker shape it was added for.
**Suggested fix:** Give one poller persistence test a position carrying a
contract id and assert it reads back from the column.
**Resolution:** Repaired in `tests/test_poller.py`: a persistence test now uses a position with `contract_id` set and `symbol` None, and asserts both read back. Proven meaningful by dropping `contract_id=position.contract_id` from `build_snapshot` and confirming it fails.

### F-20 [P3] open - An empty string counts as an identifier

**File:** app/broker.py:86
**Found:** 2026-09-03 by /audit (scope: current; lens: quality)
**Why it matters:** The check is `is not None`, so a response carrying
`"symbol": ""` parses to `ObservedPosition(symbol='', contract_id=None)` and
satisfies the database constraint too, since `'' IS NOT NULL`. A position
identified by an empty string is not identified, and it would reconcile against
nothing while looking present.

Marginal: it needs the broker to send an empty string rather than omitting the
field. Recorded because the whole point of F-17 was refusing to name a position
by the wrong value, and an empty name is a variant of the same thing.
**Suggested fix:** Treat blank as absent when parsing, and tighten the constraint
to compare against `''` as well as NULL.
**Resolution:**
