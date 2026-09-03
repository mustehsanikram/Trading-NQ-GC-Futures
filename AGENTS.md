# AGENTS.md

Instructions for AI coding agents working in this project.

## What this is

An autonomous decision service for NQ and GC futures trading. It sits between
TradingView signals and order execution, and it is the only component permitted
to send an order. See `blueprint/project-plan.md` for the full plan.

> This is a minimal Commands file, not a full Blueprint overlay. Adapters
> (`.claude/`, `.agents/`) and `coding-standards.md` are not installed here yet.

## Commands

- Install: `uv sync`
- Local database: `docker compose up -d`
- Run service: `uv run uvicorn app.main:app --port 8000`
- Test: `uv run pytest`
- Lint: `uv run ruff check .`
- Format: `uv run ruff format .`
- Migration (add): `uv run alembic revision -m "<name>"`
- Migration (apply): `uv run alembic upgrade head`
- Migration (state): `uv run alembic current`

No combined `Verify` command exists yet. Run `/ci` to create one and set up
automatic checks.

## Testing gate

`uv run pytest` is declared, so **the testing gate is on**. Any step that adds
logic ships a passing test in the same diff.

Tests live in `tests/`, mirroring the source path. `tests/conftest.py` populates
the environment before `app.config` is imported, because that module reads
settings at import and exits when a required variable is missing.

Three traps worth knowing:

- A local `.env` file is read by pydantic-settings and will silently satisfy
  config that a test intends to be absent. Pass `_env_file=None` when asserting
  on missing configuration.
- `app` is imported from the repo root rather than installed, so pytest needs
  `pythonpath = ["."]` (already set in `pyproject.toml`).
- Database-backed tests fail rather than skip when Postgres is unreachable. Set
  `ALLOW_DB_SKIP=1` to run only the tests that need no database. CI must leave it
  unset: skipping silently once meant a green suite that had not run a third of
  itself.

## Conventions

- Python 3.12+, type hints throughout, `ruff` clean before any commit.
- Async all the way down. A handler doing I/O is `async def`.
- Config is read through `app.config.settings`, never `os.environ` directly.
- Never fall back to a default connection string. A missing required variable
  stops the process with the variable named.
- No credentials in any committed file. `render.yaml` and `.env.example` carry
  names only.
