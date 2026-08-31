"""End-to-end tests for POST /signals.

These go over real HTTP through the ASGI app, so they cover the parts that
calling the handler directly would skip: the auth dependency, request
validation, status codes, and the response contract other items read.

This is also the first endpoint in the project that accepts outside input, which
makes it the first place the failure-logging repair can be exercised against a
real request rather than a constructed one.
"""

import json
from datetime import UTC, datetime, timedelta

import pytest
from sqlalchemy import func, select

from app.config import settings
from app.models import Signal
from app.security import SECRET_HEADER

SECRET = settings.tradingview_webhook_secret


def _body(**overrides) -> dict:
    defaults = {
        "idempotency_key": "api-0001",
        "strategy_key": "NQ-ORB-Fade",
        "symbol": "NQZ5",
        "side": "buy",
        "signal_ts": datetime.now(UTC).isoformat(),
    }
    return {**defaults, **overrides}


async def _row_count(session, key: str) -> int:
    return (
        await session.execute(
            select(func.count()).select_from(Signal).where(Signal.idempotency_key == key)
        )
    ).scalar_one()


async def test_valid_signal_is_accepted_and_stored(client, db_session) -> None:
    response = await client.post("/signals", json=_body(secret=SECRET))

    assert response.status_code == 202
    body = response.json()
    assert body["accepted"] is True
    assert body["duplicate"] is False
    assert body["rejected_at_gate"] is None
    assert await _row_count(db_session, "api-0001") == 1


async def test_secret_in_header_is_accepted(client) -> None:
    response = await client.post(
        "/signals", json=_body(idempotency_key="api-hdr"), headers={SECRET_HEADER: SECRET}
    )

    assert response.status_code == 202


@pytest.mark.parametrize(
    ("label", "payload"),
    [
        ("no secret", {}),
        ("wrong secret", {"secret": "wrong-secret-value-x"}),
    ],
)
async def test_unauthenticated_is_rejected_and_stores_nothing(
    client, db_session, label: str, payload: dict
) -> None:
    response = await client.post("/signals", json=_body(idempotency_key="api-auth", **payload))

    assert response.status_code == 401, label
    assert await _row_count(db_session, "api-auth") == 0, label


@pytest.mark.parametrize(
    ("label", "overrides"),
    [
        ("missing strategy_key", {"strategy_key": None}),
        ("naive timestamp", {"signal_ts": "2026-08-30T01:00:00"}),
        ("empty symbol", {"symbol": ""}),
    ],
)
async def test_malformed_payload_is_422_and_stores_nothing(
    client, db_session, label: str, overrides: dict
) -> None:
    body = _body(idempotency_key="api-bad", secret=SECRET, **overrides)
    if overrides.get("strategy_key") is None:
        body.pop("strategy_key")

    response = await client.post("/signals", json=body)

    assert response.status_code == 422, label
    assert await _row_count(db_session, "api-bad") == 0, label


async def test_stale_signal_is_recorded_as_rejected(client, db_session) -> None:
    """A stale signal is a 202 carrying a rejection, not a delivery error.

    TradingView treats non-2xx as a failed delivery and retries, which would
    make a stale signal staler.
    """
    old = (datetime.now(UTC) - timedelta(seconds=30)).isoformat()

    response = await client.post(
        "/signals", json=_body(idempotency_key="api-stale", secret=SECRET, signal_ts=old)
    )

    assert response.status_code == 202
    body = response.json()
    assert body["accepted"] is False
    assert body["rejected_at_gate"] == 1
    assert "threshold" in body["rejection_reason"]
    # The rejected signal is still stored: that row is the answer to "why did it
    # not trade today".
    assert await _row_count(db_session, "api-stale") == 1


async def test_replay_returns_the_original_and_creates_no_second_row(
    client, db_session
) -> None:
    body = _body(idempotency_key="api-replay", secret=SECRET)

    first = await client.post("/signals", json=body)
    second = await client.post("/signals", json=body)

    assert first.status_code == 202
    assert second.status_code == 202
    assert first.json()["duplicate"] is False
    assert second.json()["duplicate"] is True
    # Same id, so a caller that retried can correlate with the delivery that won.
    assert second.json()["signal_id"] == first.json()["signal_id"]
    assert await _row_count(db_session, "api-replay") == 1


async def test_stored_payload_never_contains_the_secret(client, db_session) -> None:
    """The body is stored verbatim for forensics and the secret travels in it."""
    await client.post(
        "/signals", json=_body(idempotency_key="api-secret", secret=SECRET, note="hello")
    )

    stored = (
        await db_session.execute(
            select(Signal).where(Signal.idempotency_key == "api-secret")
        )
    ).scalar_one()

    assert "secret" not in stored.payload
    assert SECRET not in json.dumps(stored.payload)
    # Everything else survives, including keys the schema does not declare.
    assert stored.payload["note"] == "hello"
