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

    # The invariant is the value, not the key: the key is kept as a placeholder
    # so the record still shows a credential field arrived.
    assert SECRET not in json.dumps(stored.payload)
    assert stored.payload["secret"] == "[redacted]"
    # Everything else survives, including keys the schema does not declare.
    assert stored.payload["note"] == "hello"


async def test_oversized_body_is_rejected_before_authentication(client, db_session) -> None:
    """Repairs F-11.

    The guard has to run before the credential check, because authentication is
    what reads the body. Sending no secret at all proves the ordering: a 413
    rather than a 401 means the size guard ran first, so an unauthenticated
    caller cannot make the service parse an unbounded body.
    """
    oversized = _body(idempotency_key="api-big", padding="x" * (settings.max_signal_body_bytes + 1))

    response = await client.post("/signals", json=oversized)

    assert response.status_code == 413
    assert str(settings.max_signal_body_bytes) in response.json()["detail"]
    assert await _row_count(db_session, "api-big") == 0


async def test_normal_alert_body_is_unaffected(client) -> None:
    """A real TradingView alert body is far below the limit."""
    response = await client.post(
        "/signals",
        json=_body(idempotency_key="api-normal", secret=SECRET, pine_note="orb fade long"),
    )

    assert response.status_code == 202


async def test_requests_beyond_the_limit_are_refused(client, db_session, monkeypatch) -> None:
    """Repairs F-13.

    Without this, dropping `enforce_rate_limit` from the dependency list leaves
    the whole suite green.
    """
    monkeypatch.setattr(settings, "signal_rate_limit_per_minute", 2)

    codes = []
    for n in range(4):
        response = await client.post(
            "/signals", json=_body(idempotency_key=f"api-rl-{n}", secret=SECRET)
        )
        codes.append(response.status_code)

    assert codes == [202, 202, 429, 429]
    assert await _row_count(db_session, "api-rl-2") == 0
    assert await _row_count(db_session, "api-rl-3") == 0


async def test_limiter_runs_before_authentication(client, monkeypatch) -> None:
    """Ordering, proven the same way F-11's guard is.

    A caller past the limit must get 429 rather than 401. The reverse ordering
    would mean the cheapest rejection ran last, so a flood of unauthenticated
    requests would still pay for a body read and a comparison.
    """
    monkeypatch.setattr(settings, "signal_rate_limit_per_minute", 1)

    first = await client.post("/signals", json=_body(idempotency_key="api-ord-0"))
    second = await client.post("/signals", json=_body(idempotency_key="api-ord-1"))

    # Neither carries a secret: the first is refused by auth, the second by the
    # limiter, which only happens if the limiter is ahead of it.
    assert first.status_code == 401
    assert second.status_code == 429


@pytest.mark.parametrize(
    "field",
    ["secret", "Secret", "SECRET", "passphrase", "password", "token", "api_key", "apiKey"],
)
async def test_no_credential_shaped_field_is_stored(client, db_session, field: str) -> None:
    """Repairs F-15.

    Filtering one exact lowercase key left `Secret`, `passphrase` and `apiKey`
    written into Postgres in plaintext. A relay that authenticates by header and
    carries a passphrase in the body, which TradersPost setups commonly do, hit
    that path on every single signal.
    """
    key = f"api-cred-{field}"
    # Authenticated by header, with the credential in the body: exactly the
    # combination that made this reachable.
    await client.post(
        "/signals",
        json=_body(**{"idempotency_key": key, field: "super-secret-value"}),
        headers={SECRET_HEADER: SECRET},
    )

    stored = (
        await db_session.execute(select(Signal).where(Signal.idempotency_key == key))
    ).scalar_one()

    assert "super-secret-value" not in json.dumps(stored.payload), field
    assert stored.payload[field] == "[redacted]", field
