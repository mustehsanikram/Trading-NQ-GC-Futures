"""Test environment setup.

`app.config` reads settings at import and exits when a required variable is
missing. That is deliberate for the running service, but it means importing the
module under test needs the environment populated first. conftest runs before
test modules are imported, so this is the place to do it.

The URL points at the local development database from `docker-compose.yml`.
Database-backed tests run inside a transaction that is always rolled back, so
they read and write nothing that survives the test. Tests that only exercise
pure logic never open a connection at all.
"""

import os

import pytest
from sqlalchemy.exc import SQLAlchemyError
from sqlalchemy.ext.asyncio import AsyncSession, create_async_engine
from sqlalchemy.pool import NullPool

os.environ.setdefault("ENV", "local")
os.environ.setdefault("DATABASE_URL", "postgresql+asyncpg://tapp:tapp@localhost:5432/tapp")
os.environ.setdefault("TRADINGVIEW_WEBHOOK_SECRET", "test-secret-at-least-16-chars")
# Tradovate credentials are required config. These are placeholders: no test
# opens a connection to Tradovate, and step 3 onward drives a fake transport.
os.environ.setdefault("TRADOVATE_ENVIRONMENT", "demo")
os.environ.setdefault("TRADOVATE_USERNAME", "test-user")
os.environ.setdefault("TRADOVATE_PASSWORD", "test-password")
os.environ.setdefault("TRADOVATE_APP_ID", "test-app")
os.environ.setdefault("TRADOVATE_CID", "0000")
os.environ.setdefault("TRADOVATE_SECRET", "test-secret")
os.environ.setdefault("TRADOVATE_ACCOUNT_ID", "TEST000000")


@pytest.fixture(autouse=True)
def _reset_rate_limiter():
    """The limiter is a module-level singleton, so without this every request a
    test makes counts against every other test's budget. That would surface much
    later as an unrelated endpoint test failing once the suite grew past the
    limit, which is the worst kind of flake to diagnose."""
    from app import ratelimit

    ratelimit._limiter = ratelimit.FixedWindowLimiter()
    yield


@pytest.fixture
async def db_session():
    """A session bound to a transaction that is always rolled back.

    Each test gets its own engine with `NullPool`, so a connection left broken
    by an expected `IntegrityError` is discarded instead of being handed to the
    next test. Sharing the application engine here made one test's failure look
    like the next test's unreachable database.

    Only connection failures skip. Anything else is a real error and is allowed
    to fail the test, because a fixture that converts bugs into skips hides
    exactly what the suite exists to catch.
    """
    from app.config import settings

    engine = create_async_engine(settings.database_url, poolclass=NullPool)

    try:
        connection = await engine.connect()
    except (OSError, SQLAlchemyError) as exc:
        await engine.dispose()
        # Skipping is opt-in. Silently skipping meant the suite reported success
        # while every model, persistence and endpoint test had vanished, and exit
        # code 0 is what a pipeline reads. A database that was supposed to be
        # there and is not is a failure, not an absence.
        if os.environ.get("ALLOW_DB_SKIP"):
            pytest.skip(f"ALLOW_DB_SKIP set, Postgres not reachable: {type(exc).__name__}")
        pytest.fail(
            f"local Postgres not reachable: {type(exc).__name__}: {exc}\n"
            "Start it with `docker compose up -d`, or set ALLOW_DB_SKIP=1 to run "
            "only the tests that need no database.",
            pytrace=False,
        )

    transaction = await connection.begin()
    # The endpoint under test calls session.commit(). Without a savepoint that
    # would commit this connection's transaction and defeat the rollback, so the
    # test would leave rows behind in the development database.
    # expire_on_commit mirrors the application SessionFactory. Without it the
    # test session expires attributes on commit and a handler reading one back
    # fails in a way production never would, which is a fixture lying about the
    # code under test.
    session = AsyncSession(
        bind=connection,
        join_transaction_mode="create_savepoint",
        expire_on_commit=False,
    )
    try:
        yield session
    finally:
        await session.close()
        if transaction.is_active:
            await transaction.rollback()
        await connection.close()
        await engine.dispose()


@pytest.fixture
async def client(db_session):
    """An HTTP client speaking to the real app over ASGI.

    The session dependency is overridden so requests land in the same rolled-back
    transaction as the rest of the test, rather than writing to the development
    database.
    """
    from httpx import ASGITransport, AsyncClient

    from app.db import get_session
    from app.main import app

    app.dependency_overrides[get_session] = lambda: db_session
    try:
        async with AsyncClient(
            transport=ASGITransport(app=app), base_url="http://testserver"
        ) as http_client:
            yield http_client
    finally:
        app.dependency_overrides.clear()
