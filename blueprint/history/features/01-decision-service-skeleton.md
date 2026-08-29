# Feature: Decision service skeleton

**From build-plan:** feature 1
**Status:** verified

## Goal

Stand up the Python service that will eventually be the only component allowed to
send an order, with nothing in it yet but the plumbing: config from environment,
a health endpoint, structured logging, and a database connection with migration
tooling in place.

It matters because everything after it assumes this exists. Item 2 (the trade
record schema) needs working migrations on day one, and retrofitting Alembic onto
tables that already exist is meaningfully worse than starting with it.

## Framework decisions

Not specified in the plans. Chosen here; change them now rather than at item 3.

| Concern | Choice | Why |
|---|---|---|
| Web framework | FastAPI | Async webhook intake, and Pydantic validation is directly reusable for the signal schema at item 3 |
| ORM / migrations | SQLAlchemy 2.0 + Alembic | Explicit migrations, which items 2 and 6 both depend on |
| Dependency management | uv | Fast, lockfile-based, single tool for venv and deps |
| Config | pydantic-settings | Typed config that fails at startup on a missing variable |
| Logging | structlog | JSON lines, so Render's log search is usable |

## In scope

- Project layout, dependency management, lockfile
- Typed configuration loaded from environment, failing loudly when a required variable is absent
- FastAPI app with a liveness health endpoint
- Structured JSON request logging with a request id
- SQLAlchemy engine and session management
- Alembic wired up with an empty baseline migration
- Readiness check that reports database reachability
- `render.yaml` describing the service and its managed Postgres

## Out of scope

- **Actually deploying to Render.** The config is written here; deploying is `/release`'s job and needs separate explicit approval.
- Any trading logic, signal handling, or database tables. Item 2 onward.
- Test runner setup. See Testing below - run `/tests` before item 2.
- Authentication on the endpoints. Item 3 introduces the webhook secret.

## Build loop

Build one step at a time, never the whole feature at once.

1. Plan mode lays out the step before any code.
2. The AI implements just that step.
3. It shows the diff (not full files); you read it and understand it.
4. You approve, then choose whether to commit a checkpoint or roll straight on.
   Checkpoints are optional; `/complete` makes the real feature-level commit at the end.

Never accept a step you haven't read. If a diff is too big to review, the step was too big, so split it.

## Build steps

- [x] **Step 1 - Project skeleton and typed config** - `pyproject.toml` with uv, `app/` package layout, `app/config.py` using pydantic-settings with `DATABASE_URL` and `ENV` required, everything else optional with defaults. *Done when:* `uv run python -c "from app.config import settings; print(settings.env)"` prints the value, and running it with `DATABASE_URL` unset exits non-zero naming the missing variable.

- [x] **Step 2 - FastAPI app and liveness endpoint** - `app/main.py` with the app factory and `GET /health` returning `{"status": "ok"}`. No database involvement yet. *Done when:* `uv run uvicorn app.main:app` serves 200 with that body at `/health`.

- [x] **Step 3 - Structured request logging** - structlog configured for JSON output, middleware emitting one line per request with request id, method, path, status, and duration in ms. *Done when:* a request to `/health` produces a single JSON log line containing all five fields, and two requests carry different request ids.

- [x] **Step 4 - Database engine and session** - SQLAlchemy 2.0 engine built from `DATABASE_URL`, a session dependency for FastAPI, connection pool sized from config. *Done when:* a throwaway script opens a session and executes `SELECT 1` against local Postgres successfully.

- [x] **Step 5 - Alembic baseline** - Alembic initialized, `env.py` reading `DATABASE_URL` from app config rather than `alembic.ini`, one empty baseline revision. *Done when:* `uv run alembic upgrade head` succeeds against an empty database and `uv run alembic current` reports the baseline revision id.

- [x] **Step 6 - Readiness check** - `GET /health` extended to run `SELECT 1`, returning 200 with per-check detail when reachable and 503 when not. Liveness stays at `/health/live` and never touches the database. *Done when:* with Postgres up, `/health` returns 200 and names the database check as passing; with Postgres stopped, it returns 503 identifying the database as the failed check, while `/health/live` still returns 200.

- [x] **Step 7 - Render service configuration** - `render.yaml` declaring the web service, its build and start commands, the managed Postgres instance, `healthCheckPath: /health`, and env vars by name with no values. `.env.example` documenting the same names. *Done when:* `render.yaml` parses as valid YAML, names every variable `app/config.py` requires, and contains no credentials. Deployment itself is not part of this step.

## Files / areas

| Path | Purpose |
|---|---|
| `pyproject.toml`, `uv.lock` | Dependencies |
| `app/__init__.py` | Package marker |
| `app/config.py` | Typed settings, load-bearing for every later item |
| `app/main.py` | App factory, route registration |
| `app/logging.py` | structlog configuration and request middleware |
| `app/db.py` | Engine, session factory, FastAPI session dependency |
| `alembic/`, `alembic.ini` | Migration tooling and baseline revision |
| `render.yaml` | Service and database declaration |
| `.env.example` | Documented variable names, no values |
| `.gitignore` | `.env`, `__pycache__/`, `.venv/` |

## Data / contracts

No tables yet. Two contracts are load-bearing and later items depend on them:

**`Settings` (`app/config.py`)** - every later item reads config through this
object, never `os.environ` directly. Required: `DATABASE_URL`, `ENV`. Optional
with defaults: `LOG_LEVEL`, `DB_POOL_SIZE`. Later items extend it with
`TRADERSPOST_WEBHOOK_URL`, `TRADOVATE_API_KEY`, `TRADINGVIEW_WEBHOOK_SECRET`.

**Session dependency (`app/db.py`)** - the single way request handlers get a
database session. Item 3 onward uses it; a second connection path would break
transactional guarantees later.

**Health response shape** - `{"status": "ok" | "degraded", "checks": {"<name>": "ok" | "fail"}}`.
Render polls `/health`, and item 25's alerting reads the same shape.

## Testing

**No test runner is configured, and no `AGENTS.md` declares a `test` command, so
the testing gate is off for this feature.** Evidence is the observable done-when
on each step: curl output, log lines, and Alembic command output.

That is acceptable for plumbing and not acceptable for what comes next. Items
13-21 are statistical machinery where a silent arithmetic error produces a
plausible wrong number rather than a crash. **Run `/tests` after this feature and
before item 2**, so the trade record schema and everything downstream ships with
coverage.

In-scope logic that will need tests once a runner exists: `app/config.py`
validation behavior, and the health check's degraded path.

## Notes for the AI

- **No `coding-standards.md` exists in this repo yet.** Follow ordinary modern Python conventions: type hints throughout, `ruff` defaults, no bare `except`.
- **Config must fail loudly.** A missing required variable exits at startup with the variable named. Never fall back to a default connection string. Silently connecting to the wrong database is the single most expensive failure mode this project can have, and it is invisible until it has already written to the wrong place.
- **Async all the way down.** Handlers doing I/O are `async def`. Do not mix a sync database driver into an async handler.
- **No credentials in any committed file.** `render.yaml` and `.env.example` carry names only.
- **Alembic reads from app config**, not from `alembic.ini`, so local, Render, and any future environment share one source of truth for the connection string.
- The repo is not yet a Blueprint project: no `AGENTS.md`, no adapters, no `coding-standards.md`. Overlaying the Blueprint here is a separate step and is not part of this feature.
