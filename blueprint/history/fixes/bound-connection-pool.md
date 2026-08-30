# Fix: Bound the connection pool and dispose it on shutdown

**Type:** Fix
**Fixes:** F-02
**Status:** verified

## The problem

`app/db.py` set `pool_size=5` but left `max_overflow` at SQLAlchemy's default of
10, allowing 15 connections per instance. The `render.yaml` start command also
runs `alembic upgrade head` on boot, taking another. A `basic-256mb` Postgres
does not have that to spare once a rolling deploy has the old and new instances
alive at the same time.

Nothing disposed the engine either, so an instance held its connections until
the process died rather than releasing them at shutdown.

## The fix

Bound the overflow explicitly from config, and dispose the engine in a FastAPI
lifespan shutdown handler.

**Must not break:** the health response shape, which item 25's alerting reads.

## Build steps

- [x] **Step 1 - Bound the pool and dispose it** - add `db_max_overflow` to config, pass it to `create_async_engine`, dispose the engine in a lifespan shutdown handler. *Done when:* the live engine reports the configured overflow rather than the default 10, and driving the ASGI lifespan to completion emits a shutdown log line with the engine disposed.

## Verify

```
pool_size    : 5
max_overflow : 5 (SQLAlchemy default is 10)
ceiling      : 10 connections per instance
```

Read off the live engine rather than the constant passed in. Shutdown proven by
driving the real ASGI lifespan context, which emitted `engine_disposed`; a hard
process kill would skip the handler and prove nothing.

`uv run pytest` 15 passed. `uv run ruff check .` clean.

## Scope note

This fix was originally specced to clear five findings (F-02, F-03, F-05, F-06,
F-09). Only F-02 was built. The spec was narrowed at completion rather than
archived claiming work that did not happen. The other four remain `open` in the
ledger with their original text and are a candidate for a later `/fix`.
