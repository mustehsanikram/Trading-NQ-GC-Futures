"""Tests for the readiness check.

Repairs F-03. `_database_reachable` is the one function this project has shipped
a proven defect in: it caught `SQLAlchemyError`, missed `ConnectionRefusedError`,
and returned 500 instead of 503 when the database was simply down.

The engine is stubbed rather than exercised, so this coverage holds when Postgres
is not running, which is precisely when a health check matters most.
"""

import asyncio

import pytest
from httpx import ASGITransport, AsyncClient
from sqlalchemy.exc import SQLAlchemyError

from app import main
from app.main import _database_reachable, app


class _FakeConnection:
    def __init__(self, delay: float = 0.0) -> None:
        self._delay = delay

    async def __aenter__(self) -> "_FakeConnection":
        if self._delay:
            await asyncio.sleep(self._delay)
        return self

    async def __aexit__(self, *_: object) -> bool:
        return False

    async def execute(self, *_: object) -> None:
        return None


class _FakeEngine:
    """Stands in for the async engine. `connect()` returns a context manager, so
    a connection failure surfaces on entry, the way the real one does."""

    def __init__(self, error: Exception | None = None, delay: float = 0.0) -> None:
        self._error = error
        self._delay = delay

    def connect(self) -> _FakeConnection:
        if self._error is not None:
            raise self._error
        return _FakeConnection(self._delay)


async def test_reachable_when_the_query_succeeds(monkeypatch) -> None:
    monkeypatch.setattr(main, "engine", _FakeEngine())

    assert await _database_reachable() is True


@pytest.mark.parametrize(
    ("label", "error"),
    [
        # The original defect: an OSError never touches SQLAlchemy's hierarchy,
        # so catching SQLAlchemyError alone let it escape as a 500.
        ("connection refused", ConnectionRefusedError("refused")),
        ("sqlalchemy error", SQLAlchemyError("boom")),
        ("unexpected error", RuntimeError("something else entirely")),
    ],
)
async def test_unreachable_for_any_failure(monkeypatch, label: str, error: Exception) -> None:
    monkeypatch.setattr(main, "engine", _FakeEngine(error=error))

    assert await _database_reachable() is False, label


async def test_a_hanging_database_is_unreachable_rather_than_hanging(monkeypatch) -> None:
    """An unreachable host hangs instead of refusing.

    Without its own deadline the check would hang, and Render reads a hanging
    health check as a dead service.
    """
    monkeypatch.setattr(main, "_DATABASE_CHECK_TIMEOUT_SECONDS", 0.05)
    monkeypatch.setattr(main, "engine", _FakeEngine(delay=1.0))

    assert await _database_reachable() is False


async def _get(path: str) -> tuple[int, dict]:
    async with AsyncClient(
        transport=ASGITransport(app=app), base_url="http://testserver"
    ) as client:
        response = await client.get(path)
    return response.status_code, response.json()


async def test_readiness_reports_ok_shape_when_healthy(monkeypatch) -> None:
    monkeypatch.setattr(main, "engine", _FakeEngine())

    code, body = await _get("/health")

    # This shape is a contract: item 25's alerting reads it.
    assert code == 200
    assert body == {"status": "ok", "checks": {"database": "ok"}}


async def test_readiness_reports_degraded_shape_when_database_is_down(monkeypatch) -> None:
    monkeypatch.setattr(main, "engine", _FakeEngine(error=ConnectionRefusedError("refused")))

    code, body = await _get("/health")

    assert code == 503
    assert body == {"status": "degraded", "checks": {"database": "fail"}}


async def test_liveness_ignores_the_database(monkeypatch) -> None:
    """Liveness must not touch the database.

    Render restarts a container that fails its health check, and restarting the
    service does not fix a database outage.
    """
    monkeypatch.setattr(main, "engine", _FakeEngine(error=ConnectionRefusedError("refused")))

    code, body = await _get("/health/live")

    assert code == 200
    assert body == {"status": "ok"}
