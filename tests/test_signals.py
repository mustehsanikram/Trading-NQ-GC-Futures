"""Tests for the signal record.

A replayed webhook that creates a second row becomes a second position
downstream. The unique constraint is the only thing standing between a retried
delivery and a doubled trade, so it is tested against the real database rather
than assumed from the model definition.
"""

from datetime import UTC, datetime

import pytest
from sqlalchemy import select
from sqlalchemy.exc import IntegrityError

from app.models import Signal

NOW = datetime(2026, 8, 30, 12, 0, 0, tzinfo=UTC)


def _signal(**overrides) -> Signal:
    defaults = dict(
        idempotency_key="sig-0001",
        strategy_key="NQ-ORB-Fade",
        symbol="NQZ5",
        side="buy",
        payload={"strategy_key": "NQ-ORB-Fade", "pine_note": "orb fade long"},
        signal_ts=NOW,
        received_ts=NOW,
    )
    return Signal(**{**defaults, **overrides})


async def test_replayed_idempotency_key_is_rejected(db_session) -> None:
    db_session.add(_signal(idempotency_key="sig-replay"))
    await db_session.flush()

    db_session.add(_signal(idempotency_key="sig-replay"))

    with pytest.raises(IntegrityError):
        await db_session.flush()


async def test_rejected_signal_is_still_stored(db_session) -> None:
    """The rejected row is the point, not a side effect.

    "Why did it not trade today" is only answerable if the gate that stopped a
    signal is recorded next to the ones that passed.
    """
    db_session.add(
        _signal(
            idempotency_key="sig-rejected",
            rejected_at_gate=1,
            rejection_reason="stale by 7892ms, threshold 2000ms",
        )
    )
    await db_session.flush()
    db_session.expunge_all()

    stored = (
        await db_session.execute(
            select(Signal).where(Signal.idempotency_key == "sig-rejected")
        )
    ).scalar_one()

    assert stored.rejected_at_gate == 1
    assert "7892ms" in stored.rejection_reason


async def test_payload_round_trips_as_json(db_session) -> None:
    """The stored body is read back by a human doing forensics on a bad signal."""
    body = {"strategy_key": "NQ-ORB-Fade", "nested": {"tf": "5m"}, "n": 3}
    db_session.add(_signal(idempotency_key="sig-json", payload=body))
    await db_session.flush()
    db_session.expunge_all()

    stored = (
        await db_session.execute(
            select(Signal).where(Signal.idempotency_key == "sig-json")
        )
    ).scalar_one()

    assert stored.payload == body
    assert stored.payload["nested"]["tf"] == "5m"


async def test_accepted_signal_records_no_gate(db_session) -> None:
    db_session.add(_signal(idempotency_key="sig-clean"))
    await db_session.flush()
    db_session.expunge_all()

    stored = (
        await db_session.execute(
            select(Signal).where(Signal.idempotency_key == "sig-clean")
        )
    ).scalar_one()

    assert stored.rejected_at_gate is None
    assert stored.rejection_reason is None
