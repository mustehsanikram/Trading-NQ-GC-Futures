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
        pytest.skip(f"local Postgres not reachable: {type(exc).__name__}: {exc}")

    transaction = await connection.begin()
    session = AsyncSession(bind=connection)
    try:
        yield session
    finally:
        await session.close()
        if transaction.is_active:
            await transaction.rollback()
        await connection.close()
        await engine.dispose()
