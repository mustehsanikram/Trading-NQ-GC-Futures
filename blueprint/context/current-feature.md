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
