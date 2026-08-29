# Fix: Failed requests produce no structured log line

**Type:** Fix
**Repairs:** F-01 [P1]
**Status:** verified

## Goal

`log_requests` awaits `call_next` outside any `try`, so an exception propagates
before the log call is reached. Requests that fail emit no structured log line at
all, which means the requests most worth seeing are the only ones invisible.

Observed: a server in this session handled two requests, one 200 and one 500, and
emitted exactly one `request` event.

## In scope

- Log a `request` event when the handler raises, with status 500 and the exception type
- Preserve the existing success path and the re-raise, so framework error handling is unchanged
- A unit test proving a raising handler still produces a log line

## Out of scope

- **`x-request-id` on framework-generated 500 responses.** Setting it would need a
  global exception handler returning its own response, changing error semantics for
  every route. Recorded as residual on F-01 rather than folded in here.
- F-02, F-03, F-04, F-05, F-06. Separate findings, none of them merge blockers.

## Build steps

- [x] **Step 1 - Log failures and test it** - wrap `call_next` in `try/except`, emit the event with `status=500` and `error_type` before re-raising, and add a unit test driving the middleware directly with a raising handler. *Done when:* `uv run pytest` passes with a test asserting a `status: 500` log line is emitted and the original exception still propagates.

## Files / areas

- `app/logging.py` - the middleware
- `tests/test_logging.py` - new

## Testing

Test gate is on (`uv run pytest` declared in `AGENTS.md`). This step adds logic,
so it ships a test in the same diff. The middleware is driven directly with a
constructed request rather than over HTTP, so no HTTP client dependency is added.

## Notes for the AI

- Re-raise after logging. Swallowing the exception would turn a 500 into a silent success.
- Emit the same event name and field set as the success path, so one log query covers both.

- [x] **Step 2 - Repair F-07 and F-08: traceback survives the JSON pipeline** - add `structlog.processors.format_exc_info` ahead of `JSONRenderer`, extract the processor list so it can be exercised directly, and add a test asserting on rendered JSON rather than the captured event dict. *Done when:* a logged exception renders an `exception` field containing the traceback text, and a test drives the real processor chain to prove it.

## Findings

Resolved with this fix. IDs are prefixed with the archive name.

### log-failed-requests/F-01 [P1] closed - Failed requests produce no structured log line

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

**Closed 2026-08-29 (scope: current; all lenses).** Re-verified against the
repaired code: a raising handler emits exactly one `request` event with
`status=500`. The defect this repair had itself introduced (F-07) is repaired
and closed in the same pass, so the repaired path now carries no live defect.
Suite: 8 passed, ruff clean.

### log-failed-requests/F-07 [P2] closed - Exception logging claims a traceback it does not carry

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

**Closed 2026-08-29 (scope: current; all lenses).** Re-verified: the configured
logger now renders an `exception` field containing the traceback and no longer
emits `exc_info`. The repair is confined to `app/logging.py` and introduced no
defect there. A separate fixture-realism issue in the accompanying test is
recorded as F-09, in a different file, and does not hold this entry open.

